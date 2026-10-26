using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace LyricParticleLive
{
    // AI Director quality (Phase C1B), Unity-independent: decides, for every section, the motion / energy / depth / colour / particle emphasis that
    // LyricMoodDirector then turns into direction/1 operations and accent ranges. Pure functions of the document and the lyric lines (deterministic),
    // and every decision records a reason with its source:
    //   [AI指定]  the value was written in the JSON         [AIの解釈→規則]  derived by a fixed rule from the AI's reading (emotion, mood)
    //   [事実]    checked against the project's lyric lines   [変化規則]     automatic variation of a repeated section
    // With none of the C1B fields the result is exactly the C1A result.
    public static class LyricMoodResolver
    {
        public const float DifferentiatedEnergy = .05f, DifferentiatedDepth = .2f, ContrastLyricGap = .4f;
        public const float VariationEnergy = .08f, VariationDepth = .25f, VariationWhite = .2f;
        public const int GatherStyle = 2, DustStyle = 0, FlashStyle = 3;

        static string N(float x) { return x.ToString("0.##", CultureInfo.InvariantCulture); }
        static string Sec(float s) { return s.ToString("0.##", CultureInfo.InvariantCulture) + "秒"; }

        static int Polarity(string id)
        {
            switch (id) { case "bright": case "hopeful": case "joyful": return 1; case "dark": case "tense": case "sad": case "anxious": case "angry": return -1; default: return 0; }
        }

        // Motion from the lyric's emotion when the AI gave none. Intensity thresholds are fixed numbers, not text analysis.
        public static string MotionForEmotion(string emotion, float intensity, string kind)
        {
            switch (emotion)
            {
                case "sad": return intensity < .6f ? (kind == "outro" ? "afterglow" : "hush") : "float";
                case "anxious": case "angry": return "tension";
                case "hopeful": return intensity >= .7f ? "bloom" : "float";
                case "joyful": return intensity >= .6f ? "bloom" : "float";
                case "serene": return kind == "outro" ? "afterglow" : "hush";
                default: return null;
            }
        }

        public static void Resolve(MoodPlan plan, IList<MoodTarget> targets, List<MoodSection> sorted, Dictionary<MoodSection, MoodSectionRow> rows)
        {
            foreach (var s in sorted) Base(rows[s], s);
            Repeats(plan, targets, sorted, rows);
        }

        // ---- per section: AI value or rule from the AI's reading ----------------------------------------------------------------------
        static void Base(MoodSectionRow row, MoodSection s)
        {
            bool lyric = (s.LyricEmotion != null && s.LyricEmotion != "neutral") || s.HasLyricIntensity;
            float li = s.HasLyricIntensity ? s.LyricIntensity : s.Energy;
            row.ProfileEnergy = lyric ? li : s.Energy;
            row.HasDepth = s.HasDepth; row.Depth = s.Depth; row.Color = s.Color; row.Variation = 0;
            row.Emphasize = new List<int>(s.Particles.Emphasize);

            if (s.Motion != null) { row.Motion = s.Motion; row.MotionFromAi = true; row.Reasons.Add("動き: " + s.Motion + " [AI指定]"); }
            else
            {
                string byLyric = s.LyricEmotion == null ? null : MotionForEmotion(s.LyricEmotion, li, s.Kind);
                if (byLyric != null)
                {
                    row.Motion = byLyric;
                    row.Reasons.Add("動き: " + byLyric + " [AIの解釈→規則] 歌詞の感情 " + s.LyricEmotion + "（強さ " + N(li) + (s.HasLyricIntensity ? "" : "＝energy") + "）から決定");
                }
                else
                {
                    row.Motion = LyricMoodMotion.DefaultMotion(s);
                    row.Reasons.Add("動き: " + row.Motion + " [AIの解釈→規則] " + (s.IsCalm ? "静かな区間" : "kind=" + (s.Kind ?? "未指定") + "・energy " + N(s.Energy)) + "から既定規則で決定");
                }
            }
            if (lyric && row.ProfileEnergy != s.Energy) row.Reasons.Add("動きの強さ: " + N(row.ProfileEnergy) + " [AIの解釈] 歌詞の強さ（曲全体の energy は " + N(s.Energy) + "）");
            if (s.HasDepth) row.Reasons.Add("奥行き: " + N(s.Depth) + "（offset.z " + N(s.Depth * LyricMoodMotion.DepthRange) + "m）[AI指定]");
            if (s.Color != null) row.Reasons.Add("色: 行の色を指定 [AI指定]");

            // contrast between the music and what the lyric says
            int pm = s.MusicMood == null ? 0 : Polarity(s.MusicMood), pl = s.LyricEmotion == null ? 0 : Polarity(s.LyricEmotion);
            if (pm * pl == -1)
            {
                row.Contrast = "曲調 " + s.MusicMood + " × 歌詞 " + s.LyricEmotion;
                row.Reasons.Add("対比: " + row.Contrast + " [AIの解釈→規則] 文字の動きは歌詞の感情に合わせ、粒子は曲調（energy " + N(s.Energy) + "）に合わせます");
                if (row.Emphasize.Count == 0 && s.Particles.Accent != false)
                {
                    row.Emphasize.Add(DustStyle); row.Emphasize.Add(FlashStyle);
                    row.Reasons.Add("粒子: 対比のため、アクセントは柔らかい Dust / Flash に限定 [AIの解釈→規則]");
                }
            }
            else if (s.HasLyricIntensity && li - s.Energy >= ContrastLyricGap)
            {
                row.Contrast = "曲は穏やか（energy " + N(s.Energy) + "）だが歌詞の感情は強い（" + N(li) + "）";
                row.Reasons.Add("対比: " + row.Contrast + " [AIの解釈→規則] 感情は文字の動きで表現し、粒子は増やしません");
                if (s.Particles.Accent != true) row.SuppressAccent = true;
            }
        }

        // ---- repeated sections (choruses) -----------------------------------------------------------------------------------------------
        internal static string GroupKey(MoodSection s)
        {
            if (!string.IsNullOrEmpty(s.Group)) return "group:" + s.Group;
            if (s.Kind == "chorus" || s.Kind == "climax") return "kind:" + s.Kind;
            return null;
        }

        static string Name(MoodSection s) { return s.Group ?? (s.Kind == "climax" ? "クライマックス" : "サビ"); }

        // Lyric lines (per target) whose start lies in the section: the same rule the director uses to hand lines to a section.
        static List<string> LinesIn(IList<MoodTarget> targets, MoodSection s)
        {
            var list = new List<string>();
            for (int ti = 0; ti < targets.Count; ti++)
                foreach (var l in targets[ti].Song.lines)
                {
                    float t = l.start + targets[ti].TimeOffset;
                    if (t >= s.Start && t < s.End && !string.IsNullOrEmpty(l.text)) list.Add(ti + "|" + l.text);
                }
            return list;
        }

        // share of this section's lines that also occur in the reference section (-1 = no lines to compare)
        static float Match(List<string> reference, List<string> other, out int matched)
        {
            var pool = new List<string>(reference); matched = 0;
            foreach (string t in other) if (pool.Remove(t)) matched++;
            int total = Math.Max(reference.Count, other.Count);
            return total == 0 ? -1 : matched / (float)total;
        }

        static bool SameColor(float[] a, float[] b)
        {
            if (a == null || b == null) return a == b;
            for (int i = 0; i < 4; i++) if (Math.Abs(a[i] - b[i]) > .02f) return false;
            return true;
        }

        static void Repeats(MoodPlan plan, IList<MoodTarget> targets, List<MoodSection> sorted, Dictionary<MoodSection, MoodSectionRow> rows)
        {
            foreach (var group in sorted.Where(s => GroupKey(s) != null).GroupBy(GroupKey))
            {
                var list = group.OrderBy(s => s.Start).ToList();
                if (list.Count < 2) continue;
                var first = list[0]; var firstRow = rows[first]; var firstLines = LinesIn(targets, first);
                firstRow.Reasons.Add("繰り返し: " + Name(first) + " 1回目（" + list.Count + " 回のうちの基準）[事実: 区間の並び]");
                for (int k = 1; k < list.Count; k++)
                {
                    var s = list[k]; var row = rows[s];
                    int matched; float ratio = Match(firstLines, LinesIn(targets, s), out matched);
                    string evidence = ratio < 0 ? "比較できる歌詞行なし" : "歌詞 " + matched + "/" + Math.Max(firstLines.Count, LinesIn(targets, s).Count) + " 行が1回目と一致";
                    row.Reasons.Add("繰り返し: " + Name(s) + " " + (k + 1) + "回目（" + Sec(s.Start) + "〜）[事実: " + evidence + "]");
                    if (s.IsCalm) { row.Reasons.Add("変化: 静かな区間のため自動の変化は付けません"); continue; }

                    bool differentiated = Math.Abs(s.Energy - first.Energy) >= DifferentiatedEnergy || Math.Abs(row.ProfileEnergy - firstRow.ProfileEnergy) >= DifferentiatedEnergy || row.Motion != firstRow.Motion
                        || row.HasDepth != firstRow.HasDepth || (row.HasDepth && Math.Abs(row.Depth - firstRow.Depth) >= DifferentiatedDepth) || !SameColor(row.Color, firstRow.Color);
                    if (differentiated) { row.Reasons.Add("変化: AIが1回目と差を付けて指定済みのため、自動の変化は付けません [AI指定]"); continue; }

                    int cap = ratio >= .5f ? LyricMoodMotion.MaxVariation : 1;
                    int level = Math.Min(k, cap);
                    row.Variation = level;
                    row.ProfileEnergy = Math.Min(1f, row.ProfileEnergy + VariationEnergy * level);
                    float depth = Math.Min(1f, (row.HasDepth ? row.Depth : 0f) + VariationDepth * level);
                    row.HasDepth = true; row.Depth = depth;
                    if (row.Color != null)
                    {
                        var c = new float[4];
                        for (int i = 0; i < 3; i++) c[i] = row.Color[i] + (1f - row.Color[i]) * Math.Min(1f, VariationWhite * level);
                        c[3] = row.Color[3]; row.Color = c;
                    }
                    if (row.Emphasize.Count > 0 && !row.Emphasize.Contains(GatherStyle)) row.Emphasize.Add(GatherStyle);
                    row.Reasons.Add("変化: 1回目と同じ指定だったため、規則で差を付けました [変化規則] 強さ +" + N(VariationEnergy * level) + "、奥行き " + N(depth) + "（手前へ）、らせん・散る距離を拡大" + (row.Color != null ? "、色を明るく" : "") + (row.Emphasize.Contains(GatherStyle) && s.Particles.Emphasize.Count > 0 ? "、粒子に Gather を追加" : ""));
                    if (ratio < .5f)
                        row.Reasons.Add("不確実: 歌詞が1回目と大きく異なる（" + evidence + "）ため、同じサビの繰り返しとは断定できません。変化は1段階に抑えました [AIの解釈]");
                }
            }
        }
    }
}
