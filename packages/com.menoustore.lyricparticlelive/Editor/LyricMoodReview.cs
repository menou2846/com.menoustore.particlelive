using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace LyricParticleLive
{
    // Song-wide quality review of a mood plan (Phase C1C), Unity-independent. ADVICE ONLY: nothing here is an error, nothing blocks an apply, and
    // an intentionally quiet, repeated or strong passage is never rejected - findings say what to look at and how it could be changed.
    // It builds on the finished MoodPlan (so JSON / lyric / range validation, the resolved motion and the reasons are reused, not redone) and is
    // a pure function of its inputs: the same plan always gives the same findings in the same order.

    public enum MoodFindingSeverity { Info = 0, Notice = 1 }

    public sealed class MoodFinding
    {
        public string Id;                   // stable id of the check
        public MoodFindingSeverity Severity;
        public string Title, Detail, Suggestion;
        public string Request;              // one-line instruction used by the fix-request prompt
        public float Start = -1, End = -1;  // seconds, or -1 when the finding is about the whole song
        public readonly List<int> Sections = new List<int>();
    }

    public sealed class MoodReviewRow
    {
        public int Index;
        public MoodSectionRow Row;
        public string Time, Kind, Label, MusicMood, LyricEmotion, Motion, Energy, Depth, Accent, Variation, Lines;
        public readonly List<string> Notes = new List<string>();
        public bool HasNotice;
    }

    public sealed class MoodReview
    {
        public bool Skipped; public string SkipReason;
        public readonly List<MoodFinding> Findings = new List<MoodFinding>();
        public readonly List<MoodReviewRow> Rows = new List<MoodReviewRow>();
        public string ArcText, ScaleText;
        public int NoticeCount { get { return Findings.Count(f => f.Severity == MoodFindingSeverity.Notice); } }
        public int InfoCount { get { return Findings.Count(f => f.Severity == MoodFindingSeverity.Info); } }

        // Plain-text timeline (also useful to paste next to a prompt).
        public string FormatTable(bool noticesOnly = false)
        {
            var sb = new StringBuilder();
            sb.Append("# | 時間 | 構成 | 曲調 | 歌詞の感情 | motion | energy | depth | 粒子 | 変化 | 行 | 注意\n");
            foreach (var r in Rows)
            {
                if (noticesOnly && !r.HasNotice) continue;
                sb.Append(r.Index + 1).Append(" | ").Append(r.Time).Append(" | ").Append(r.Kind).Append(" | ").Append(r.MusicMood).Append(" | ").Append(r.LyricEmotion).Append(" | ")
                  .Append(r.Motion).Append(" | ").Append(r.Energy).Append(" | ").Append(r.Depth).Append(" | ").Append(r.Accent).Append(" | ").Append(r.Variation).Append(" | ").Append(r.Lines).Append(" | ")
                  .Append(string.Join(" / ", r.Notes.ToArray())).Append('\n');
            }
            return sb.ToString();
        }
    }

    public static class LyricMoodReviewer
    {
        // Thresholds are plain numbers so the behaviour is predictable and testable.
        public const float LongRunSeconds = 60, DominantShare = .7f, DominantMinSeconds = 120, FlatRange = .25f, QuietAccentEnergy = .4f,
            AccentCoverage = .5f, LongSongSeconds = 120, KeyConcentrationShare = .25f;
        public const int ManySuggestions = 4, KeyConcentrationMin = 3, ArcMinSections = 4;
        static readonly string[] QuietMotions = { "hush", "afterglow", "none" };
        static readonly string[] LyricKinds = { "verse", "preChorus", "chorus", "bridge", "climax" };

        static string N(float x) { return x.ToString("0.##", CultureInfo.InvariantCulture); }
        static string Sec(float s) { return N(s) + "秒"; }
        static string Range(float a, float b) { return N(a) + "〜" + N(b) + "秒"; }

        static MoodSection Find(List<MoodSection> sorted, float t)
        {
            foreach (var s in sorted) if (t >= s.Start && t < s.End) return s;
            return null;
        }

        sealed class Ctx
        {
            public MoodPlan plan; public MoodReview review; public List<MoodSectionRow> rows; public IList<MoodTarget> targets;
            public void Add(MoodFinding f, params MoodSectionRow[] on)
            {
                foreach (var r in on) { int i = rows.IndexOf(r); if (i >= 0 && !f.Sections.Contains(i)) f.Sections.Add(i); }
                review.Findings.Add(f);
            }
        }

        static MoodFinding F(string id, MoodFindingSeverity sev, string title, string detail, string suggestion, string request, float start = -1, float end = -1)
        {
            return new MoodFinding { Id = id, Severity = sev, Title = title, Detail = detail, Suggestion = suggestion, Request = request, Start = start, End = end };
        }

        const string IfIntended = "意図した表現であれば、このままで問題ありません。";

        // `performance` is optional; with it (and a settings asset) the output size is forecast from the lyric timing (calculated, not measured).
        public static MoodReview Run(MoodPlan plan, IList<MoodTarget> targets, LyricParticleFusionSettings settings, LyricPerformance performance)
        {
            var review = new MoodReview();
            if (plan == null || plan.Doc == null) { review.Skipped = true; review.SkipReason = "プランがありません。"; return review; }
            if (plan.Errors.Count > 0) { review.Skipped = true; review.SkipReason = "検証エラーが残っているため、レビューできません。先にエラーを解消してください。"; return review; }
            var c = new Ctx { plan = plan, review = review, rows = plan.Sections, targets = targets };
            Arc(c); QuietAccent(c); MotionRuns(c); Choruses(c); Contrast(c); LineGaps(c); KeyLines(c); Unapplied(c); Scale(c, settings, performance);
            if (plan.Warnings.Count > 0)
                review.Findings.Add(F("validation", MoodFindingSeverity.Info, "検証の警告があります（" + plan.Warnings.Count + "件）", "プレビューの警告欄を確認してください（重複して再掲はしません）。", null, null));

            review.Findings.Sort(delegate (MoodFinding a, MoodFinding b)
            {
                int k = ((int)b.Severity).CompareTo((int)a.Severity);
                if (k != 0) return k;
                k = a.Start.CompareTo(b.Start);
                return k != 0 ? k : string.CompareOrdinal(a.Id, b.Id);
            });
            BuildRows(c);
            return review;
        }

        // ---- checks --------------------------------------------------------------------------------------------------------------------

        static void Arc(Ctx c)
        {
            var rows = c.rows;
            if (rows.Count == 0) return;
            var peak = rows.OrderByDescending(r => r.Section.Energy).ThenBy(r => r.Section.Start).First();
            var low = rows.OrderBy(r => r.Section.Energy).ThenBy(r => r.Section.Start).First();
            c.review.ArcText = "強弱: 最小 " + N(low.Section.Energy) + "（" + Range(low.Section.Start, low.Section.End) + "）→ 最大 " + N(peak.Section.Energy) + "（" + Range(peak.Section.Start, peak.Section.End) + "）";
            if (rows.Count >= ArcMinSections && peak.Section.Energy - low.Section.Energy < FlatRange)
                c.Add(F("arc-flat", MoodFindingSeverity.Notice, "曲全体の強弱がほぼ一定です",
                    "energy の幅が " + N(peak.Section.Energy - low.Section.Energy) + "（" + N(low.Section.Energy) + "〜" + N(peak.Section.Energy) + "）しかありません。",
                    "静かな区間とサビ・クライマックスの energy の差を大きくすると、起伏が見えます。" + IfIntended,
                    "曲全体の energy の起伏を大きくしてください（静かな区間は下げ、サビ・クライマックスは上げる）。"));
        }

        static void QuietAccent(Ctx c)
        {
            foreach (var r in c.rows)
                if (r.Accent && r.Section.Energy < QuietAccentEnergy)
                    c.Add(F("quiet-accent", MoodFindingSeverity.Notice, "静かな区間に粒子アクセントがあります（" + Range(r.Section.Start, r.Section.End) + "）",
                        "energy " + N(r.Section.Energy) + " の区間に、粒子アクセントが付いています。",
                        "静けさを保つなら particles.accent を false にします。" + IfIntended,
                        "区間 " + Range(r.Section.Start, r.Section.End) + " の粒子アクセントを控えめにしてください（particles.accent を false にする、または emphasize を dust のみにする）。", r.Section.Start, r.Section.End), r);
            // accents covering most of the song stop being accents
            double covered = 0; float last = -1;
            var ranges = new List<float[]>();
            foreach (var r in c.rows) if (r.Accent) ranges.Add(new[] { r.Section.Start, Math.Min(r.Section.End, c.plan.Duration) });
            foreach (var k in c.plan.KeyLines) if (k.Applied) ranges.Add(new[] { k.Start, Math.Min(k.End, c.plan.Duration) });
            foreach (var rg in ranges.OrderBy(x => x[0]))
            {
                float s = Math.Max(rg[0], last);
                if (rg[1] > s) { covered += rg[1] - s; last = rg[1]; }
            }
            if (c.plan.Duration > 0 && covered / c.plan.Duration > AccentCoverage)
                c.Add(F("accent-coverage", MoodFindingSeverity.Notice, "粒子アクセントが曲の過半を占めています",
                    "アクセント範囲の合計は曲の " + Math.Round(covered / c.plan.Duration * 100) + "% です。アクセントは間引きを解除するため、占める割合が大きいとプリセットの効果が薄れます。",
                    "アクセントをサビ・見せ場に絞ると、静かな部分との対比が出ます。" + IfIntended,
                    "粒子アクセントを曲の見せ場（サビ・クライマックス）に絞り、他の区間は間引きに任せてください。"));
        }

        static void MotionRuns(Ctx c)
        {
            var rows = c.rows;
            int i = 0;
            while (i < rows.Count)
            {
                int j = i;
                while (j + 1 < rows.Count && rows[j + 1].Motion == rows[i].Motion) j++;
                float len = rows[j].Section.End - rows[i].Section.Start;
                if (rows[i].Motion != "none" && len > LongRunSeconds)
                {
                    bool quiet = Array.IndexOf(QuietMotions, rows[i].Motion) >= 0;
                    c.Add(F("motion-run", quiet ? MoodFindingSeverity.Info : MoodFindingSeverity.Notice,
                        "同じ動き「" + rows[i].Motion + "」が" + Sec(len) + "続きます（" + Range(rows[i].Section.Start, rows[j].Section.End) + "）",
                        (j - i + 1) + " 区間にわたって同じ motion です。" + (quiet ? "静かな動きの連続は、意図した静寂かもしれません。" : ""),
                        quiet ? IfIntended : "区間ごとに motion か depth を変えると単調さを避けられます。" + IfIntended,
                        "区間 " + Range(rows[i].Section.Start, rows[j].Section.End) + " は motion「" + rows[i].Motion + "」が続いています。歌詞の感情に合わせて、一部の区間の motion または depth を変えてください。",
                        rows[i].Section.Start, rows[j].Section.End), rows.Skip(i).Take(j - i + 1).ToArray());
                }
                i = j + 1;
            }
            double total = rows.Sum(r => r.Section.End - r.Section.Start);
            if (total >= DominantMinSeconds)
                foreach (var g in rows.Where(r => Array.IndexOf(QuietMotions, r.Motion) < 0).GroupBy(r => r.Motion))
                {
                    double share = g.Sum(r => r.Section.End - r.Section.Start) / total;
                    if (share > DominantShare)
                        c.Add(F("motion-dominant", MoodFindingSeverity.Notice, "動き「" + g.Key + "」が曲の " + Math.Round(share * 100) + "% を占めます",
                            "区間の合計時間のほとんどが同じ motion です。", "区間の性格に合わせて motion を使い分けると、変化が出ます。" + IfIntended,
                            "motion「" + g.Key + "」に偏っています。区間の感情に合わせて、他の motion（hush / float / tension / bloom / afterglow）も使ってください。"), g.ToArray());
                }
        }

        static string Signature(MoodSectionRow r)
        {
            return r.Motion + "|" + Math.Round(r.ProfileEnergy, 2) + "|" + (r.HasDepth ? Math.Round(r.Depth, 2).ToString(CultureInfo.InvariantCulture) : "-") + "|"
                + (r.Color == null ? "-" : string.Join(",", r.Color.Select(x => Math.Round(x, 2).ToString(CultureInfo.InvariantCulture)).ToArray()));
        }

        static void Choruses(Ctx c)
        {
            foreach (var g in c.rows.Where(r => LyricMoodResolver.GroupKey(r.Section) != null).GroupBy(r => LyricMoodResolver.GroupKey(r.Section)))
            {
                var list = g.OrderBy(r => r.Section.Start).ToList();
                if (list.Count < 2) continue;
                for (int k = 1; k < list.Count; k++)
                {
                    var r = list[k];
                    string where = (k + 1) + "回目（" + Range(r.Section.Start, r.Section.End) + "）";
                    if (r.Variation > 0)
                        c.Add(F("repeat-varied", MoodFindingSeverity.Info, "繰り返し " + where + " は規則で変化を付けています",
                            "1回目と同じ指定だったため、強さ・奥行き・動きの大きさを規則で変えています。", "AI側で変化を指定したい場合は、energy / depth / color / motion に差を付けてください。", null, r.Section.Start, r.Section.End), r);
                    else if (Signature(r) == Signature(list[0]))
                        c.Add(F("repeat-flat", MoodFindingSeverity.Notice, "繰り返し " + where + " が1回目と同じ演出です",
                            "motion・強さ・奥行き・色が1回目と同じで、自動の変化も付いていません" + (r.Section.IsCalm ? "（静かな区間のため）。" : "。"),
                            "2回目に奥行き・強さ・粒子のレイヤーなどで変化を付けると、単調さを避けられます。" + IfIntended,
                            "繰り返しの区間 " + Range(r.Section.Start, r.Section.End) + "（" + (k + 1) + "回目）に、1回目との空間的な変化（depth を手前へ、energy を上げる、motion を変える、particles.emphasize を変える）を付けてください。", r.Section.Start, r.Section.End), r);
                }
            }
        }

        static void Contrast(Ctx c)
        {
            int declared = c.rows.Count(r => r.Section.MusicMood != null || r.Section.LyricEmotion != null);
            int used = c.rows.Count(r => r.Contrast != null);
            if (declared == 0 && c.rows.Count >= ArcMinSections)
                c.Add(F("contrast-unspecified", MoodFindingSeverity.Info, "曲調・歌詞の感情が指定されていません",
                    "どの区間にも musicMood / lyricEmotion がないため、曲調と歌詞の対比（明るい曲で切ない歌詞など）を演出に使えません。",
                    "対比がある曲では、区間ごとに musicMood と lyricEmotion を別々に書くと、動きと粒子に反映されます。",
                    "各区間に musicMood（曲調）と lyricEmotion（歌詞が表す感情）、lyricIntensity を追加してください。曲調と歌詞の感情が食い違う区間は、両方を別々に書いてください。"));
            else if (used > 0)
                c.Add(F("contrast-used", MoodFindingSeverity.Info, "曲調と歌詞の対比を " + used + " 区間で活用しています", string.Join(" / ", c.rows.Where(r => r.Contrast != null).Select(r => Range(r.Section.Start, r.Section.End) + " " + r.Contrast).ToArray()), null, null), c.rows.Where(r => r.Contrast != null).ToArray());
        }

        static void LineGaps(Ctx c)
        {
            var sorted = c.rows.Select(r => r.Section).ToList();
            for (int ti = 0; ti < c.targets.Count; ti++)
            {
                var t = c.targets[ti]; var missing = new List<string>(); float first = -1, last = -1;
                for (int li = 0; li < t.Song.lines.Count; li++)
                {
                    var line = t.Song.lines[li];
                    if (string.IsNullOrEmpty(line.text)) continue;
                    float st = line.start + t.TimeOffset;
                    if (Find(sorted, st) != null) continue;
                    if (missing.Count < 5) missing.Add("行 " + (li + 1) + "（" + Sec(st) + "）");
                    else if (missing.Count == 5) missing.Add("…");
                    if (first < 0) first = st; last = st;
                }
                if (missing.Count > 0)
                    c.Add(F("line-gap", MoodFindingSeverity.Notice, "区間に入っていない歌詞行があります（" + t.Label + "）",
                        string.Join("、", missing.ToArray()) + " は、どの区間にも含まれないため演出が変わりません。", "区間の start / end を広げるか、区間を追加してください。",
                        "トラック「" + t.Label + "」の歌詞行のうち、" + string.Join("、", missing.ToArray()) + " がどの区間にも含まれていません。区間の範囲を調整して、すべての歌詞行をいずれかの区間に含めてください。", first, last));
            }
            foreach (var r in c.rows)
                if (r.LinesPerTarget.Sum() == 0)
                {
                    bool lyricKind = r.Section.Kind != null && Array.IndexOf(LyricKinds, r.Section.Kind) >= 0;
                    c.Add(F("section-empty", lyricKind ? MoodFindingSeverity.Notice : MoodFindingSeverity.Info, "歌詞のない区間です（" + Range(r.Section.Start, r.Section.End) + (r.Section.Kind == null ? "" : "・" + r.Section.Kind) + "）",
                        "この区間で始まる歌詞行がありません。" + (lyricKind ? "歌のある区間として指定されています。" : "間奏・イントロなどのインストゥルメンタルなら問題ありません。"),
                        lyricKind ? "区間の時刻が歌詞とずれていないか確認してください。" : null,
                        lyricKind ? "区間 " + Range(r.Section.Start, r.Section.End) + "（" + r.Section.Kind + "）に歌詞行がありません。区間の時刻を歌詞の時刻に合わせてください。" : null, r.Section.Start, r.Section.End), r);
                }
        }

        static void KeyLines(Ctx c)
        {
            var strong = c.plan.KeyLines.Where(k => k.KeyLine.Emphasis == "strong").ToList();
            int lines = c.targets[0].Song.lines.Count;
            var sorted = c.rows.Select(r => r.Section).ToList();
            if (strong.Count >= KeyConcentrationMin && strong.Count >= KeyConcentrationShare * lines)
                c.Add(F("key-many", MoodFindingSeverity.Notice, "強調する歌詞行が多すぎます（" + strong.Count + " / " + lines + " 行）",
                    "強調（bloom と粒子アクセント）が多いと、本当に見せたい行が埋もれます。", "最も重要な数行に絞ってください。" + IfIntended,
                    "keyLines の強調（emphasis: strong）を、曲の中で最も重要な数行に絞ってください。"));
            foreach (var g in strong.GroupBy(k => { var s = Find(sorted, k.Start); return s == null ? -1 : sorted.IndexOf(s); }))
                if (g.Key >= 0 && g.Count() >= KeyConcentrationMin)
                    c.Add(F("key-cluster", MoodFindingSeverity.Notice, "強調行が1つの区間に集中しています（" + Range(sorted[g.Key].Start, sorted[g.Key].End) + "に " + g.Count() + " 行）",
                        "同じ区間の強調が重なると、区間内の差が出ません。", "区間内でも最も重要な行だけを strong にしてください。" + IfIntended,
                        "区間 " + Range(sorted[g.Key].Start, sorted[g.Key].End) + " の強調行を、最も重要な行だけにしてください。", sorted[g.Key].Start, sorted[g.Key].End), c.rows[g.Key]);
            if (lines >= 8 && strong.Count == 0 && c.rows.Any(r => r.Section.Kind == "chorus" || r.Section.Kind == "climax"))
                c.Add(F("key-none", MoodFindingSeverity.Info, "強調する歌詞行がありません",
                    "サビ・クライマックスがありますが、keyLines で強調された行がありません。", "曲の中心となる歌詞行があれば、keyLines に emphasis: strong で指定できます。",
                    "曲の中心となる歌詞行（サビの決め台詞など）を、keyLines に emphasis: strong で1〜3行指定してください。"));
        }

        static void Unapplied(Ctx c)
        {
            int unknown = c.plan.Unapplied.Count(u => u.Status.Contains("未対応のID"));
            if (c.plan.Unapplied.Count >= ManySuggestions)
                c.Add(F("suggestions-many", MoodFindingSeverity.Notice, "適用されない提案が多数あります（" + c.plan.Unapplied.Count + " 件）",
                    "suggestions の演出は未実装または特殊演出で、適用されません。", "実際に反映したい内容は、motion・depth・particles など対応済みの項目で書いてください。",
                    "suggestions にある未実装の演出（適用されません）は減らし、対応済みの項目（motion / depth / color / particles / fusion）で表現できるものはそちらに書き換えてください。"));
            if (unknown > 0)
                c.Add(F("suggestions-unknown", MoodFindingSeverity.Info, "未知の演出IDの提案があります（" + unknown + " 件）", "使えるIDは magicCircle / trail / ripple / blackout / mask / screenSplit / viewTakeover です。それ以外は表示のみです。", null, null));
        }

        static void Scale(Ctx c, LyricParticleFusionSettings settings, LyricPerformance performance)
        {
            if (settings == null || performance == null)
            {
                c.review.ScaleText = "出力規模の予測は、LyricPerformance と Particle Fusion設定の両方を指定したときだけ行います。";
                return;
            }
            LyricParticleFusionSettings after = null;
            try
            {
                after = settings.Clone();
                if (c.plan.Fusion != null && c.plan.FusionChanged) LyricMoodDirector.ApplyFusion(after, c.plan.Fusion, null);
                var f = LyricFusionForecaster.Forecast(performance, after, null);
                // the plan's own calculation time is dropped: it is a measurement and would make the review differ between runs
                c.review.ScaleText = "適用後の設定（" + after.budgetPreset + "）での予測（算出値・未実測。歌詞の動きの変更は含みません）\n"
                    + string.Join("\n", f.Format().Split('\n').Where(l => !l.StartsWith("計画の計算時間", StringComparison.Ordinal)).ToArray());
                if (!f.valid && !f.limitsExceeded) { c.review.ScaleText += "\n予測できませんでした。"; return; }
                string numbers = "Particle System " + f.particleSystems + " / Burst " + f.bursts + " / 省略 " + f.eventsOmitted;
                if (f.limitsExceeded)
                    c.review.Findings.Add(F("scale-limit", MoodFindingSeverity.Notice, "出力規模が上限を超えます（" + after.budgetPreset + "）", numbers + "。この設定のままでは出力できません。", "Balanced / Light にするか、アクセント範囲を絞ってください。",
                        "VRChat向けに Particle Fusion の規模を下げてください（fusion.budget を light か balanced にする、粒子アクセントを見せ場に絞る）。"));
                else if (f.particleSystems > after.softMaxParticleSystems)
                    c.review.Findings.Add(F("scale-large", MoodFindingSeverity.Notice, "Particle System が目安（" + after.softMaxParticleSystems + "）を超えます（" + f.particleSystems + "）", numbers + "。",
                        "Light 中心にすると減ります。アクセント範囲も影響します。" + IfIntended,
                        "VRChat向けに Particle Fusion を Light 中心に調整してください（fusion.budget を light にし、粒子アクセントは見せ場だけに絞る）。"));
                else if (after.budgetPreset == LyricParticleBudgetPreset.Full && c.plan.Duration >= LongSongSeconds)
                    c.review.Findings.Add(F("scale-full-long", MoodFindingSeverity.Notice, "長い曲（" + Sec(c.plan.Duration) + "）で Full のままです", numbers + "。目安内ですが、曲が長いほど増えます。", "Balanced / Light を検討してください。" + IfIntended,
                        "曲が長いため、fusion.budget を balanced か light にすることを検討してください。"));
                else c.review.Findings.Add(F("scale-ok", MoodFindingSeverity.Info, "出力規模の予測", numbers + "（算出値・未実測）。", null, null));
            }
            catch (Exception ex) { c.review.ScaleText = "出力規模を予測できませんでした: " + ex.Message; }
            finally { if (after != null) UnityEngine.Object.DestroyImmediate(after); }
        }

        // ---- timeline rows -------------------------------------------------------------------------------------------------------------

        static void BuildRows(Ctx c)
        {
            for (int i = 0; i < c.rows.Count; i++)
            {
                var r = c.rows[i]; var s = r.Section;
                var row = new MoodReviewRow
                {
                    Index = i, Row = r, Time = Range(s.Start, s.End), Kind = (s.Kind ?? "-") + (string.IsNullOrEmpty(s.Label) ? "" : " " + s.Label), MusicMood = s.MusicMood ?? "-", LyricEmotion = s.LyricEmotion ?? "-",
                    Motion = r.Motion + (r.MotionFromAi ? "(AI)" : ""), Energy = N(s.Energy) + (r.ProfileEnergy != s.Energy ? "→" + N(r.ProfileEnergy) : "") + (s.IsCalm ? " 静" : ""),
                    Depth = r.HasDepth ? N(r.Depth) : "-", Accent = r.Accent ? (r.AccentLayers.Count == 0 ? "あり" : string.Join("+", r.AccentLayers.ToArray())) : "なし",
                    Variation = r.Variation > 0 ? "Lv" + r.Variation : "-", Lines = string.Join("/", r.LinesPerTarget.Select(n => n.ToString()).ToArray())
                };
                foreach (var f in c.review.Findings)
                    if (f.Sections.Contains(i)) { row.Notes.Add(f.Title); if (f.Severity == MoodFindingSeverity.Notice) row.HasNotice = true; }
                c.review.Rows.Add(row);
            }
        }
    }
}
