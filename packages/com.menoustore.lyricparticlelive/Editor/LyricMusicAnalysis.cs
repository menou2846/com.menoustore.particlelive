using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using UnityEngine;

namespace LyricParticleLive
{
    // One stretch of the song with a similar acoustic energy (relative to the whole song). Acoustic description only:
    // it never says "chorus", "emotional", "cool"... (those need the lyrics, the user and the AI).
    public sealed class MusicSegment
    {
        public float Start, End;
        public int Level;      // 0 = 比較的静か, 1 = 中程度, 2 = 高エネルギー (energy normalised to this song: < 0.3 / < 0.65 / above)
        public int Trend;      // -1 = 徐々に下降, 0 = ほぼ一定, 1 = 徐々に上昇
        public int Jump;       // -1 = 急に落ち着く / 1 = 急に強まる at the start, 0 = none
        public float Energy;   // mean normalised energy 0..1
    }

    public sealed class MusicChange { public float Time; public int Direction; public float Amount; }

    public sealed class MusicAnalysis
    {
        public float Window, Duration, Offset;   // Offset: clip time 0 on the performance timeline (music track timeOffset)
        public float[] Energy, Peak;             // per window, normalised to this song (0..1)
        public float[] Smooth;                   // Energy smoothed over a few seconds (trend)
        public float PeakDb, RmsDb;              // loudest window peak / RMS of the whole clip in dBFS
        public string Source;                    // how the samples were read (shown to the user)
        public bool Approximate;                 // true when only the peak envelope was readable (not RMS)
        public readonly List<MusicSegment> Segments = new List<MusicSegment>();
        public readonly List<MusicChange> Changes = new List<MusicChange>();
    }

    // Light, Unity-Editor-free analysis of an audio clip's loudness over time, as a hint for the external AI.
    // Input: interleaved samples (any channel count) or a peak envelope. Nothing is written back to the clip.
    public static class LyricMusicAnalysis
    {
        public const float DefaultWindow = .5f, SmoothSeconds = 4f, MinSegmentSeconds = 8f, JumpSeconds = 2f;
        public const int MaxSegments = 16, MaxChanges = 8;
        public const float QuietLevel = .3f, HighLevel = .65f;
        public static readonly string[] LevelNames = { "比較的静か", "中程度", "高エネルギー" };

        // Streaming accumulator: feed interleaved chunks, then Finish.
        public sealed class Accumulator
        {
            readonly int channels, framesPerWindow;
            readonly float window;
            readonly List<float> rms = new List<float>(), peak = new List<float>();
            double sum, total; float max; int frames; long allFrames; double allSum; float allPeak;

            public Accumulator(int channels, int frequency, float window = DefaultWindow)
            {
                if (channels < 1 || frequency < 1) throw new InvalidOperationException("音源のチャンネル数またはサンプリング周波数が不正です。");
                this.channels = channels; this.window = Mathf.Clamp(window, .25f, 2f);
                framesPerWindow = Mathf.Max(1, Mathf.RoundToInt(frequency * this.window));
            }

            public void Add(float[] interleaved, int frameCount)
            {
                for (int f = 0; f < frameCount; f++)
                {
                    double s2 = 0;
                    for (int c = 0; c < channels; c++)
                    {
                        float v = interleaved[f * channels + c];
                        if (float.IsNaN(v) || float.IsInfinity(v)) v = 0;
                        s2 += v * v;
                        float a = Math.Abs(v);
                        if (a > max) max = a;
                    }
                    sum += s2 / channels; frames++;
                    if (frames >= framesPerWindow) Flush();
                }
            }

            void Flush()
            {
                if (frames == 0) return;
                rms.Add((float)Math.Sqrt(sum / frames)); peak.Add(max);
                allSum += sum; allFrames += frames; if (max > allPeak) allPeak = max;
                sum = 0; max = 0; frames = 0;
            }

            public MusicAnalysis Finish(string source)
            {
                // A trailing partial window shorter than a quarter window is dropped (it would read as a fake drop).
                if (frames >= framesPerWindow / 4) Flush();
                var a = Build(rms.ToArray(), peak.ToArray(), window, source, false);
                a.RmsDb = Db(allFrames > 0 ? (float)Math.Sqrt(allSum / allFrames) : 0);
                a.PeakDb = Db(allPeak);
                return a;
            }
        }

        public static MusicAnalysis FromSamples(float[] interleaved, int channels, int frequency, float window = DefaultWindow)
        {
            var acc = new Accumulator(channels, frequency, window);
            acc.Add(interleaved, interleaved.Length / channels);
            return acc.Finish("音声サンプル");
        }

        // Fallback when the samples cannot be read without changing the import settings: Unity's cached peak envelope.
        // Mean |peak| per window is used as the energy (an approximation of loudness, not RMS).
        public static MusicAnalysis FromEnvelope(float[] envelope, float duration, string source, float window = DefaultWindow)
        {
            if (envelope == null || envelope.Length == 0 || duration <= 0) throw new InvalidOperationException("波形データがありません。");
            window = Mathf.Clamp(window, .25f, 2f);
            int count = Mathf.Max(1, Mathf.CeilToInt(duration / window));
            var mean = new float[count]; var max = new float[count];
            for (int w = 0; w < count; w++)
            {
                int a = (int)((long)w * envelope.Length / count), b = Math.Max(a + 1, (int)((long)(w + 1) * envelope.Length / count));
                double s = 0; float m = 0;
                for (int i = a; i < b && i < envelope.Length; i++) { float v = Math.Abs(envelope[i]); s += v; if (v > m) m = v; }
                mean[w] = (float)(s / Math.Max(1, b - a)); max[w] = m;
            }
            var r = Build(mean, max, window, source, true);
            r.PeakDb = Db(max.Length > 0 ? max.Max() : 0); r.RmsDb = float.NaN;
            return r;
        }

        static float Db(float v) { return v <= 1e-6f ? -120f : 20f * (float)Math.Log10(v); }

        static MusicAnalysis Build(float[] energy, float[] peak, float window, string source, bool approximate)
        {
            var r = new MusicAnalysis { Window = window, Duration = energy.Length * window, Source = source, Approximate = approximate };
            // Normalise to this song: the 95th percentile = 1, so one loud click does not flatten everything else.
            float reference = Percentile(energy, .95f), peakRef = peak.Length > 0 ? peak.Max() : 0;
            r.Energy = energy.Select(v => reference > 1e-6f ? Mathf.Clamp01(v / reference) : 0f).ToArray();
            r.Peak = peak.Select(v => peakRef > 1e-6f ? Mathf.Clamp01(v / peakRef) : 0f).ToArray();
            r.Smooth = MovingAverage(r.Energy, Mathf.Max(1, Mathf.RoundToInt(SmoothSeconds / window)));
            if (reference <= 1e-6f) return r;   // silent clip: no segments
            FindChanges(r);
            FindSegments(r);
            return r;
        }

        static float Percentile(float[] v, float q)
        {
            if (v.Length == 0) return 0;
            var s = v.OrderBy(x => x).ToArray();
            return s[Mathf.Clamp(Mathf.RoundToInt(q * (s.Length - 1)), 0, s.Length - 1)];
        }

        static float[] MovingAverage(float[] v, int width)
        {
            var o = new float[v.Length];
            int half = width / 2;
            for (int i = 0; i < v.Length; i++)
            {
                int a = Math.Max(0, i - half), b = Math.Min(v.Length - 1, i + half);
                float s = 0; for (int k = a; k <= b; k++) s += v[k];
                o[i] = s / (b - a + 1);
            }
            return o;
        }

        // Sudden change candidates: mean energy over JumpSeconds after vs before a window boundary.
        static void FindChanges(MusicAnalysis r)
        {
            int n = Math.Max(1, Mathf.RoundToInt(JumpSeconds / r.Window));
            var cand = new List<MusicChange>();
            for (int i = n; i + n <= r.Energy.Length; i++)
            {
                float before = 0, after = 0;
                for (int k = 0; k < n; k++) { before += r.Energy[i - 1 - k]; after += r.Energy[i + k]; }
                float d = (after - before) / n;
                if (Math.Abs(d) >= .3f) cand.Add(new MusicChange { Time = i * r.Window, Direction = Math.Sign(d), Amount = Math.Abs(d) });
            }
            // Strongest first, at least 4 s apart.
            foreach (var c in cand.OrderByDescending(c => c.Amount))
            {
                if (r.Changes.Count >= MaxChanges) break;
                if (r.Changes.All(x => Math.Abs(x.Time - c.Time) >= 4f)) r.Changes.Add(c);
            }
            r.Changes.Sort((a, b) => a.Time.CompareTo(b.Time));
        }

        static void FindSegments(MusicAnalysis r)
        {
            int count = r.Smooth.Length;
            if (count == 0) return;
            // Levels on the energy normalised to this song (its loud part = 1): quiet < 0.3 <= middle < 0.65 <= high.
            Func<float, int> level = v => v >= HighLevel ? 2 : v >= QuietLevel ? 1 : 0;
            var runs = new List<int[]>();   // {startWindow, endWindowExclusive, level}
            for (int i = 0; i < count; i++)
            {
                int l = level(r.Smooth[i]);
                if (runs.Count > 0 && runs[runs.Count - 1][2] == l) runs[runs.Count - 1][1] = i + 1;
                else runs.Add(new[] { i, i + 1, l });
            }
            // Merge short runs into the neighbour with the closest energy until every run is long enough (and not too many).
            int minWindows = Math.Max(1, Mathf.RoundToInt(MinSegmentSeconds / r.Window));
            while (runs.Count > 1)
            {
                int shortest = -1;
                for (int k = 0; k < runs.Count; k++)
                    if (shortest < 0 || runs[k][1] - runs[k][0] < runs[shortest][1] - runs[shortest][0]) shortest = k;
                if (runs[shortest][1] - runs[shortest][0] >= minWindows && runs.Count <= MaxSegments) break;
                int into = shortest == 0 ? 1 : shortest == runs.Count - 1 ? shortest - 1
                    : Math.Abs(Mean(r.Smooth, runs[shortest - 1]) - Mean(r.Smooth, runs[shortest])) <= Math.Abs(Mean(r.Smooth, runs[shortest + 1]) - Mean(r.Smooth, runs[shortest])) ? shortest - 1 : shortest + 1;
                runs[into][0] = Math.Min(runs[into][0], runs[shortest][0]);
                runs[into][1] = Math.Max(runs[into][1], runs[shortest][1]);
                runs.RemoveAt(shortest);
                // neighbours with the same level become one run
                for (int k = runs.Count - 1; k > 0; k--)
                    if (runs[k][2] == runs[k - 1][2]) { runs[k - 1][1] = runs[k][1]; runs.RemoveAt(k); }
            }
            foreach (var run in runs)
            {
                // The label follows the merged section's own mean (a merged-in transition must not decide it).
                var seg = new MusicSegment { Start = run[0] * r.Window, End = Math.Min(r.Duration, run[1] * r.Window), Level = level(Mean(r.Smooth, run)), Energy = Mean(r.Energy, run) };
                // Trend inside the run: smoothed energy near the end vs near the start.
                int edge = Math.Max(1, (run[1] - run[0]) / 4);
                float a = Mean(r.Smooth, new[] { run[0], run[0] + edge }), b = Mean(r.Smooth, new[] { run[1] - edge, run[1] });
                seg.Trend = b - a > .15f ? 1 : a - b > .15f ? -1 : 0;
                var jump = r.Changes.FirstOrDefault(c => Math.Abs(c.Time - seg.Start) <= 2f);
                if (jump != null && seg.Start > 0) seg.Jump = jump.Direction;
                r.Segments.Add(seg);
            }
        }

        static float Mean(float[] v, int[] run)
        {
            int a = Math.Max(0, run[0]), b = Math.Min(v.Length, run[1]);
            if (b <= a) return 0;
            float s = 0; for (int i = a; i < b; i++) s += v[i];
            return s / (b - a);
        }

        // ---------- text ----------

        public static string Describe(MusicSegment s)
        {
            string text = LevelNames[Mathf.Clamp(s.Level, 0, 2)];
            if (s.Trend > 0) text = s.Level == 2 ? "高エネルギー（さらに上昇）" : "徐々にエネルギーが上昇（" + text + "）";
            else if (s.Trend < 0) text = s.Level == 0 ? "比較的静か（さらに下降）" : "徐々にエネルギーが下降（" + text + "）";
            if (s.Jump < 0) text = "急に落ち着く → " + text;
            else if (s.Jump > 0) text = "急に強まる → " + text;
            return text;
        }

        public static string Clock(float seconds)
        {
            seconds = Math.Max(0, seconds);
            int m = (int)(seconds / 60); int sec = (int)Math.Floor(seconds - m * 60);
            return m.ToString("00", CultureInfo.InvariantCulture) + ":" + sec.ToString("00", CultureInfo.InvariantCulture);
        }

        // Short per-section summary for the AI prompt, on the performance timeline (lyric start / end use the same clock).
        public static string PromptSummary(MusicAnalysis a)
        {
            if (a == null) return "";
            var c = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            sb.Append("- 方法: ").Append(a.Source).Append("。").Append(a.Window.ToString("0.##", c)).Append("秒ごとの")
              .Append(a.Approximate ? "ピーク包絡（RMSではない近似）" : "RMS音量").Append("を曲内で正規化（0〜1、曲の上位5%を1）。\n");
            if (Math.Abs(a.Offset) > 1e-3f) sb.Append("- 時刻は歌詞の start / end と同じ曲全体の時間軸（音源の0秒 = ").Append(a.Offset.ToString("0.###", c)).Append("秒）。\n");
            if (a.Segments.Count == 0) { sb.Append("- 音量がほぼ無音のため区間を判定できませんでした。\n"); return sb.ToString(); }
            sb.Append("- 区間（音響的な特徴のみ。サビや感情を示すものではありません）:\n");
            foreach (var s in a.Segments)
                sb.Append("  - ").Append((s.Start + a.Offset).ToString("0.0", c)).Append("〜").Append((s.End + a.Offset).ToString("0.0", c))
                  .Append("秒: ").Append(Describe(s)).Append("（平均 ").Append(s.Energy.ToString("0.00", c)).Append("）\n");
            if (a.Changes.Count > 0)
            {
                sb.Append("- 急な音量変化の候補: ");
                sb.Append(string.Join(", ", a.Changes.Select(x => (x.Time + a.Offset).ToString("0.0", c) + "秒" + (x.Direction > 0 ? "↑" : "↓")).ToArray()));
                sb.Append("\n");
            }
            return sb.ToString();
        }
    }
}
