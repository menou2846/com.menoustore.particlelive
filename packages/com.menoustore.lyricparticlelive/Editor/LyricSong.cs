using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace LyricParticleLive
{
    [Serializable]
    public class LyricLine
    {
        public string text = "ここに歌詞";
        public float start, end = 4;
        public List<LyricCharacter> characters = new List<LyricCharacter>();
        public bool customStyle;
        public CharacterStyle style=new CharacterStyle();
        public bool customFont;
        public bool useWindowsFont=true;
        public string windowsFont="Yu Gothic";
        public Font font;
        public float spacing=.02f,stagger=.045f;
        public int staggerOrder; // 0 = first character first, 1 = last character first
        // Manual finishing nudge recorded on top of the AI direction (AI Director step 4), in seconds.
        // The nudge is already baked into style.delay / style.endOffset (and the custom characters' styles); these two values only
        // remember how much was added, so the AI-applied timing (= current - nudge) can be restored. line.start / line.end never move.
        public float manualAppearShift, manualExitShift;
        // Manual finishing of motion / look / particles (AI Director 手動仕上げ), per field: the value the field had before its
        // first manual edit (= the AI-applied baseline). The edited value itself lives in style / spacing / stagger as before,
        // so the builder, preview and export read it unchanged. Empty in older assets (= nothing edited by hand).
        public List<LyricManualEdit> manualEdits = new List<LyricManualEdit>();
        // True when a manual edit (not the AI) switched this line from the common settings to its own style; resetting every
        // manual edit then lets the line follow the common settings again (only if that looks exactly the same).
        public bool manualFrozeStyle;

        public void SyncCharacters()
        {
            if (characters == null) characters = new List<LyricCharacter>();
            string target = text ?? "";
            string previous = string.Concat(characters.ConvertAll(c => c.character));
            if (previous == target) return;
            // Longest common subsequence retains settings on unchanged characters after insertion/deletion.
            int[,] match = new int[previous.Length + 1, target.Length + 1];
            for (int a = previous.Length - 1; a >= 0; a--)
                for (int b = target.Length - 1; b >= 0; b--)
                    match[a,b] = previous[a] == target[b] ? 1 + match[a+1,b+1] : Math.Max(match[a+1,b],match[a,b+1]);
            var updated = new List<LyricCharacter>(); int x = 0, y = 0;
            while (y < target.Length)
            {
                if (x < previous.Length && previous[x] == target[y]) { updated.Add(characters[x]); x++; y++; }
                else if (x < previous.Length && match[x+1,y] > match[x,y+1]) x++;
                else { updated.Add(new LyricCharacter { character = target[y].ToString() }); y++; }
            }
            characters = updated;
        }
    }

    [Serializable]
    public class LyricCharacter
    {
        public string character;
        public bool custom;
        public CharacterStyle style = new CharacterStyle();
    }

    [Serializable]
    public class CharacterStyle
    {
        public static readonly string[] EntranceNames={"下から浮かぶ","左から流れる","回転して現れる","その場でフェード","奥からズーム","上から降りる","右から流れる","バウンドして登場","3Dでバラバラから集合","縦に伸ばして登場","横に伸ばして登場","歪みを戻して登場","3D回転で登場","ネオン点灯","指定した方向から飛来（3D・GPU出力）"};
        public static readonly string[] ExitNames={"粒子に散る","フェードアウト","小さく消える","上へ抜ける","下へ落ちる","回転しながら縮小","奥へ遠ざかる","右へ流れる","左へ流れる","指定方向へ"};
        public float height = .22f;
        public Vector2 proportions = Vector2.one;
        public Vector3 offset, rotation, move;
        public float delay, endOffset, enter = .35f, scatterTime = .8f, scatterDistance = .65f, drift = .04f;
        public int entrance;
        public int exit;
        public bool assembleOnEnter,scatterWithExit=true;
        public Vector3 exitDirection=new Vector3(0,1,0);
        public int path;
        public Vector3 curveA=new Vector3(0,.5f,.5f),curveB=new Vector3(0,.5f,-.5f),pathRotation;
        public float radius=.4f,turns=1,entryDistance=1,jitter,frequency=8,glitch,warp;
        public float pathStrength=1; // orbit scale for the helix path only
        // Motion Engine 2.0 (3.0). GPU lyric output only: the old per-glyph output ignores these. Every default = the previous behaviour.
        public Vector3 entryOffset=new Vector3(-2,0,0); // entrance "flyIn" (LyricMotion.EntranceFly): where the glyph starts, relative to its rest position (m)
        public Vector3 entrySpin; // flyIn: extra rotation at the start, gone when it arrives (degrees)
        public float entryScale=1; // flyIn: size factor at the start (1 = none)
        public int enterEase,exitEase; // LyricMotion.EnterEaseIds / ExitEaseIds. 0 = the previous curve
        public float pulseAt,pulseTime,pulseScale=1.2f; // short emphasis while the line is held: seconds after the glyph appeared / length (0 = off) / peak size factor
        public float exitStagger; // seconds between the characters' exits, in the stagger order (line style only). 0 = all leave together
        public bool background;
        public Color backgroundColor=new Color(.03f,.08f,.16f,.85f);
        public Color color = new Color(.4f,.85f,1);
        public float brightness = 1.5f;
        public CharacterStyle Copy() { return (CharacterStyle)MemberwiseClone(); }
    }

    public class LyricSong : ScriptableObject
    {
        public AudioClip music;
        public UnityEngine.Object previewProfile;
        public Font font;
        public bool useWindowsFont;
        public string windowsFont = "Yu Gothic";
        public int bakeFPS = 30;
        public float fbxThickness;
        public bool previewThick;
        public int fbxQuality=64;
        public float bpm = 120, beatOffset, beatsPerLine = 4;
        public float height = .22f, spacing = .02f, enter = .35f, stagger = .045f, scatterTime = .8f;
        public int staggerOrder;
        public float scatterDistance = .65f, drift = .04f, brightness = 1.5f;
        public int divisions = 8, entrance;
        public int exit;
        public bool assembleOnEnter,scatterWithExit=true;
        public Vector3 exitDirection=new Vector3(0,1,0);
        public int layout;
        public float layoutRadius=1;
        public Vector3 layoutRotation;
        public Color color = new Color(.4f, .85f, 1);
        public Vector3 position = new Vector3(0, 1.6f, .8f);
        public Vector3 rotation = new Vector3(0, 180, 0);
        public bool includeMusic = true;
        public List<LyricLine> lines = new List<LyricLine>();

        public float Duration
        {
            get
            {
                float duration = music ? music.length : 1;
                foreach (var l in lines) duration = Mathf.Max(duration, l.end + scatterTime + .05f);
                foreach(var l in lines)if(l.customStyle)duration=Mathf.Max(duration,l.end+l.style.endOffset+l.style.scatterTime+.05f+LyricMotion.ExitSpread(l.style.exitStagger,(l.text??"").Length));
                foreach (var l in lines)
                    if (l.characters != null) foreach (var c in l.characters)
                        if (c.custom) duration = Mathf.Max(duration,l.end+c.style.endOffset+c.style.scatterTime+.05f);
                return duration;
            }
        }

        public void Validate()
        {
            if (lines.Exists(l=>!l.customFont) && !useWindowsFont && !font) throw new InvalidOperationException("Windowsフォントを選択するか、TTF/OTFフォントを指定してください。");
            if (lines.Exists(l=>!l.customFont) && !useWindowsFont && font && !font.dynamic) throw new InvalidOperationException("フォントの Import Settings の Character を Dynamic にしてください。");
            if (lines.Count == 0) throw new InvalidOperationException("歌詞を入力してください。");
            if (!(height > 0) || !(enter > 0) || !(scatterTime > 0) || divisions < 2 || divisions > 16)
                throw new InvalidOperationException("文字サイズ・出現時間・散る時間は正の値、分割数は2〜16にしてください。");
            int chars = 0;
            foreach (var l in lines)
            {
                if (string.IsNullOrWhiteSpace(l.text) || float.IsNaN(l.start) || float.IsInfinity(l.start) ||
                    float.IsNaN(l.end) || float.IsInfinity(l.end) || l.start < 0 || l.end <= l.start)
                    throw new InvalidOperationException("各行に歌詞と、0以上の開始時刻・開始より後の終了時刻を指定してください。");
                if (l.text.IndexOfAny(new[] { '\r', '\n', '\t' }) >= 0)
                    throw new InvalidOperationException("一つの行には改行・タブを含めないでください。");
                chars += l.text.Length;
            }
            if ((long)chars * divisions * divisions * 4 > 2000000)
                throw new InvalidOperationException("頂点数が200万を超えます。分割数を下げるか、曲を分けてください。");
        }

        public CharacterStyle DefaultStyle()
        {
            return new CharacterStyle { height=height, enter=enter, scatterTime=scatterTime,
                scatterDistance=scatterDistance, drift=drift, entrance=entrance, exit=exit, assembleOnEnter=assembleOnEnter,scatterWithExit=scatterWithExit,exitDirection=exitDirection, color=color, brightness=brightness };
        }
        public CharacterStyle LineStyle(LyricLine line) { return line.customStyle?line.style.Copy():DefaultStyle(); }
        // ---------- manual timing nudge (AI Director "4 手動仕上げ") ----------
        // Effective appearance / exit time of the line's first character in song time (stagger between characters is kept as is).
        public float LineAppearTime(LyricLine line) { return line.start + LineStyle(line).delay; }
        public float LineExitTime(LyricLine line) { return line.end + LineStyle(line).endOffset; }

        // Same start/end rule as LyricTimelineBuilder.Build, evaluated with an extra shift on every character of the line.
        public bool LineTimingValid(LyricLine line, float appearShift, float exitShift)
        {
            string text = line.text ?? "";
            if (text.Length == 0) return true;
            var lineStyle = LineStyle(line);
            float lineStagger = line.customStyle ? line.stagger : stagger;
            int order = line.customStyle ? line.staggerOrder : staggerOrder;
            float gap = Mathf.Min(lineStagger, Mathf.Max(0, line.end - line.start - lineStyle.enter) / Mathf.Max(1, text.Length - 1));
            for (int ci = 0; ci < text.Length; ci++)
            {
                if (char.IsWhiteSpace(text[ci])) continue;
                var s = line.characters != null && ci < line.characters.Count && line.characters[ci].custom ? line.characters[ci].style : lineStyle;
                float start = line.start + LyricMotion.StaggerSlot(ci, text.Length, order) * gap + s.delay + appearShift;
                float end = line.end + s.endOffset + exitShift;
                if (start < 0 || end <= start) return false;
            }
            return true;
        }

        // Moves only the line's appearance / exit timing: style.delay / style.endOffset of the line and of its custom characters.
        // Lyric text, start/end and every other style field (entrance, exit, colour, motion, layout...) are kept.
        // A line that still follows the common settings is first frozen exactly like the lyric editor / direction apply do.
        public void ShiftLineTiming(int index, float appearShift, float exitShift)
        {
            if (index < 0 || index >= lines.Count) throw new ArgumentOutOfRangeException(nameof(index));
            if (float.IsNaN(appearShift) || float.IsInfinity(appearShift) || float.IsNaN(exitShift) || float.IsInfinity(exitShift))
                throw new InvalidOperationException("調整値が数値ではありません。");
            if (appearShift == 0 && exitShift == 0) return;
            var line = lines[index];
            if (!LineTimingValid(line, appearShift, exitShift))
                throw new InvalidOperationException("この調整では文字の登場が0秒未満、または退場が登場以前になります。");
            if (!line.customStyle)
            {
                line.spacing = spacing; line.stagger = stagger; line.staggerOrder = staggerOrder;
                line.style = LineStyle(line);
                line.customStyle = true;
            }
            line.style.delay += appearShift; line.style.endOffset += exitShift;
            if (line.characters != null)
                foreach (var c in line.characters)
                    if (c.custom) { c.style.delay += appearShift; c.style.endOffset += exitShift; }
            line.manualAppearShift = Tidy(line.manualAppearShift + appearShift);
            line.manualExitShift = Tidy(line.manualExitShift + exitShift);
        }

        // Back to the timing the AI (or the last direction apply) set: removes exactly the recorded nudge.
        public void ResetLineTiming(int index)
        {
            if (index < 0 || index >= lines.Count) throw new ArgumentOutOfRangeException(nameof(index));
            var line = lines[index];
            float appear = line.manualAppearShift, exit = line.manualExitShift;
            ShiftLineTiming(index, -appear, -exit);
            line.manualAppearShift = 0; line.manualExitShift = 0;
        }

        // ---------- "start + duration" views (UI only; nothing new is stored) ----------
        // Singing (lyric) timing: start / end stay the stored fields; duration = end - start.
        public const float MinLineDuration = .01f;
        static float Round3(float v) { return (float)Math.Round(v, 3); }
        public static float LineDuration(LyricLine line) { return line.end - line.start; }
        // Moves the line to a new start keeping its duration (end follows).
        public static void MoveLine(LyricLine line, float start)
        {
            if (float.IsNaN(start) || float.IsInfinity(start)) throw new InvalidOperationException("開始時刻が数値ではありません。");
            float duration = Mathf.Max(MinLineDuration, line.end - line.start);
            line.start = Round3(Mathf.Max(0f, start));
            line.end = Round3(line.start + duration);
        }
        // Changes the duration keeping the start (end = start + duration, never shorter than MinLineDuration).
        public static void SetLineDuration(LyricLine line, float duration)
        {
            if (float.IsNaN(duration) || float.IsInfinity(duration)) throw new InvalidOperationException("時間が数値ではありません。");
            line.end = Round3(line.start + Mathf.Max(MinLineDuration, duration));
        }

        // Direction timing, as LyricTimelineBuilder evaluates it for the line's first character:
        // appear = start + delay (entrance animation starts), exit = end + endOffset (exit / scatter starts),
        // vanish = exit + scatterTime (fully gone). "表示時間" = exit - appear (entrance included, scatter excluded).
        public float LineDisplayDuration(LyricLine line) { return LineExitTime(line) - LineAppearTime(line); }
        public float LineVanishTime(LyricLine line) { return LineExitTime(line) + LineStyle(line).scatterTime; }
        // Direction start moves the whole direction (display duration kept): the same nudge on appear and exit.
        public void MoveLineDirection(int index, float appearTime)
        {
            if (index < 0 || index >= lines.Count) throw new ArgumentOutOfRangeException(nameof(index));
            float d = appearTime - LineAppearTime(lines[index]);
            ShiftLineTiming(index, d, d);
        }
        // Display duration keeps the direction start: only the exit nudge changes.
        public void SetLineDisplayDuration(int index, float duration)
        {
            if (index < 0 || index >= lines.Count) throw new ArgumentOutOfRangeException(nameof(index));
            if (float.IsNaN(duration) || float.IsInfinity(duration) || duration <= 0f) throw new InvalidOperationException("表示時間は0秒より長くしてください。");
            var line = lines[index];
            ShiftLineTiming(index, 0f, LineAppearTime(line) + duration - LineExitTime(line));
        }

        static float Tidy(float v) { return Mathf.Abs(v) < 1e-5f ? 0f : (float)Math.Round(v, 5); }

        public void RecordLineTime(int index,float target,bool shiftFollowing)
        {
            if(index<0||index>=lines.Count)throw new ArgumentOutOfRangeException(nameof(index));
            if(target<0||float.IsNaN(target)||float.IsInfinity(target))throw new InvalidOperationException("記録時刻は0以上にしてください。");
            if(index>0 && target<=lines[index-1].start)throw new InvalidOperationException("前の行より後の時刻で記録してください。");
            float delta=target-lines[index].start;
            if(shiftFollowing)
            {
                for(int i=index;i<lines.Count;i++)if(lines[i].start+delta<0)throw new InvalidOperationException("後続の開始時刻が0未満になります。");
                for(int i=index;i<lines.Count;i++){lines[i].start+=delta;lines[i].end+=delta;}
            }
            else {float duration=lines[index].end-lines[index].start;lines[index].start=target;lines[index].end=target+duration;}
            if(index>0)lines[index-1].end=target;
        }

        // LRC / TXT export (AI Director 素材 → 歌詞・タイミング), the reverse of ParsePasted. Only the singing start is written
        // (no end, no direction delay / appear time); lines in start order, equal starts in line order. timeOffset = 0 writes the
        // times saved in the song; the track's Performance offset may be passed to write the times on the show's clock.
        // Nothing is corrected silently: a line that cannot be written is left out and named in `warnings`.
        public static string ToLrc(IList<LyricLine> lines, float timeOffset, List<string> warnings)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var e in ExportOrder(lines, timeOffset, warnings, true)) sb.Append(LrcStamp(e.Value)).Append(e.Key).Append('\n');
            return sb.ToString();
        }

        public static string ToText(IList<LyricLine> lines, List<string> warnings)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var e in ExportOrder(lines, 0, warnings, false)) sb.Append(e.Key).Append('\n');
            return sb.ToString();
        }

        public static string LrcStamp(float seconds)
        {
            long cs = (long)Math.Round(seconds * 100.0, MidpointRounding.AwayFromZero);
            return "[" + (cs / 6000).ToString("00", CultureInfo.InvariantCulture) + ":" + (cs % 6000 / 100).ToString("00", CultureInfo.InvariantCulture) + "." + (cs % 100).ToString("00", CultureInfo.InvariantCulture) + "]";
        }

        static List<KeyValuePair<string, float>> ExportOrder(IList<LyricLine> lines, float timeOffset, List<string> warnings, bool timed)
        {
            var rows = new List<KeyValuePair<string, float>>();
            var order = new List<int>();
            bool reordered = false;
            for (int i = 0; lines != null && i < lines.Count; i++)
            {
                var l = lines[i];
                string text = l == null || l.text == null ? "" : l.text.Replace("\r", "").Trim();
                if (text.Length == 0) { if (warnings != null) warnings.Add((i + 1) + "行目: 歌詞が空のため書き出しません。"); continue; }
                if (text.Contains("\n")) { text = Regex.Replace(text, @"\s*\n\s*", " "); if (warnings != null) warnings.Add((i + 1) + "行目: 行内の改行を空白にして1行で書き出します。"); }
                float t = l.start + timeOffset;
                if (timed && (float.IsNaN(t) || float.IsInfinity(t) || t < 0)) { if (warnings != null) warnings.Add((i + 1) + "行目「" + text + "」: 開始時刻 " + t + " 秒は書き出せないため除外します（補正していません）。"); continue; }
                if (rows.Count > 0 && !float.IsNaN(l.start) && l.start < rows[rows.Count - 1].Value - timeOffset) reordered = true;
                rows.Add(new KeyValuePair<string, float>(text, t)); order.Add(rows.Count - 1);
            }
            if (reordered && warnings != null) warnings.Add("行の並びと開始時刻の順が違う箇所があります。開始時刻順に並べて書き出します（同時刻は元の行順）。");
            // stable: start time, then the original line order
            order.Sort((a, b) => { int c = rows[a].Value.CompareTo(rows[b].Value); return c != 0 ? c : a.CompareTo(b); });
            var sorted = new List<KeyValuePair<string, float>>();
            foreach (int i in order) sorted.Add(rows[i]);
            return sorted;
        }

        // Pasted lyrics (AI Director 素材 → 歌詞・タイミング): one LyricLine per non-blank line, in paste order, any language.
        // An LRC stamp [mm:ss.xx] is the only timing taken as given. Lines without one get a provisional slot (ProvisionalLineSeconds each)
        // starting at startAt, i.e. after the existing lines, so nothing overlaps; they are meant to be placed on the waveform timeline.
        public const float ProvisionalLineSeconds = 3f;
        public static List<LyricLine> ParsePasted(string input, float startAt)
        {
            var result = new List<LyricLine>();
            if (string.IsNullOrEmpty(input)) return result;
            var stamp = new Regex(@"\[(\d+):(\d{2}(?:\.\d+)?)\]");
            float cursor = Mathf.Max(0f, startAt);
            foreach (string raw in input.Replace("\r", "").Split('\n'))
            {
                string value = raw.Replace("\t", " ").Trim();
                if (value.Length == 0) continue;
                var matches = stamp.Matches(value);
                string words = matches.Count > 0 ? stamp.Replace(value, "").Trim() : value;
                if (words.Length == 0) continue;
                if (matches.Count == 0) { result.Add(new LyricLine { text = words, start = cursor, end = cursor + ProvisionalLineSeconds }); cursor += ProvisionalLineSeconds; continue; }
                foreach (Match m in matches)
                {
                    float time = int.Parse(m.Groups[1].Value) * 60 + float.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                    result.Add(new LyricLine { text = words, start = time, end = time + ProvisionalLineSeconds });
                    cursor = Mathf.Max(cursor, time + ProvisionalLineSeconds);
                }
            }
            // A stamped line ends where the next stamped line starts (as LRC means), when that comes first.
            for (int i = 0; i < result.Count - 1; i++)
                if (result[i + 1].start > result[i].start && result[i + 1].start < result[i].end) result[i].end = result[i + 1].start;
            foreach (var line in result) line.SyncCharacters();
            return result;
        }

        public static List<LyricLine> Parse(string input, float bpm, float offset, float beats)
        {
            var result = new List<LyricLine>();
            float step = 60 / Mathf.Max(1, bpm) * Mathf.Max(.25f, beats);
            var stamp = new Regex(@"\[(\d+):(\d{2}(?:\.\d+)?)\]");
            bool timed = stamp.IsMatch(input);
            foreach (string raw in input.Replace("\r", "").Split('\n'))
            {
                string value = raw.Trim();
                if (value.Length == 0) continue;
                var matches = stamp.Matches(value);
                if (matches.Count > 0)
                {
                    string words = stamp.Replace(value, "").Trim();
                    if (words.Length == 0) continue;
                    foreach (Match m in matches)
                    {
                        float time = int.Parse(m.Groups[1].Value) * 60 + float.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                        result.Add(new LyricLine { text = words, start = time, end = time + step });
                    }
                }
                else if (!timed) result.Add(new LyricLine { text = value, start = Mathf.Max(0, offset + result.Count * step), end = Mathf.Max(0, offset + result.Count * step) + step });
            }
            result.Sort((a, b) => a.start.CompareTo(b.start));
            if (timed)
                for (int i = 0; i < result.Count - 1; i++)
                    if (result[i + 1].start > result[i].start) result[i].end = result[i + 1].start;
            return result;
        }
    }
}



