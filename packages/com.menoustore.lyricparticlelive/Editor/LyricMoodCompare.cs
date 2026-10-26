using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace LyricParticleLive
{
    // Before / After comparison of two lyricparticlelive.mood/1 documents (Phase C1D), Unity-independent and READ ONLY.
    // Each side is validated on its own through the normal importer, the normal plan and the C1C review; nothing is applied and no asset or setting is
    // modified (the forecast uses a throw-away clone of the settings, exactly like the review). Applying the After document stays with the existing
    // Preview / Diff / apply / Undo path of the window.
    //
    // Sections are paired ONLY by an identical, non-empty section id AND an identical time range. Anything else (a missing / new / renamed id, a moved
    // boundary, no id at all) is reported as a structure change and never assumed to be "the same section".
    // The comparison states differences; it never decides that the After is better. Fewer notices is not a quality verdict.

    public sealed class MoodCompareSide
    {
        public string Name;                                         // "Before" / "After"
        public bool Valid;                                          // parsed, planned without errors and reviewed
        public readonly List<string> Errors = new List<string>();
        public MoodParseResult Parsed;
        public MoodPlan Plan;
        public MoodReview Review;
        public MoodScaleNumbers Scale;
    }

    public sealed class MoodScaleNumbers
    {
        public bool Available, LimitsExceeded;
        public string Note;
        public LyricParticleBudgetPreset Preset;
        public int ParticleSystems, Bursts, EventsOmitted, EventsUsed, RendererTotal, AnimationBindings, PeakParticles, MaxParticlesSum;
    }

    public enum MoodFindingChange { Resolved = 0, New = 1, Continuing = 2 }

    public sealed class MoodFindingDelta
    {
        public MoodFindingChange Change;
        public MoodFinding Finding;                                 // the Before finding (Resolved / Continuing) or the After finding (New)
        public MoodFinding AfterFinding;                            // Continuing only: the same notice as the After review states it (its numbers can differ)
        public bool TouchesStructureChange;                         // some of its sections could not be paired between Before and After
    }

    public enum MoodSectionStatus { Same = 0, Changed = 1, StructureChange = 2 }

    public sealed class MoodSectionDelta
    {
        public MoodSectionStatus Status;
        public string Id, Time, Label;
        public float Start;
        public readonly List<string> Changes = new List<string>();  // what differs (Changed) or why the pair is unclear (StructureChange)
    }

    public sealed class MoodTargetDelta
    {
        public string Target;
        public int BeforeChanges, AfterChanges, BeforeLines, AfterLines, DifferentLines;
    }

    public sealed class MoodCompare
    {
        public MoodCompareSide Before = new MoodCompareSide { Name = "Before" }, After = new MoodCompareSide { Name = "After" };
        public bool Comparable { get { return Before.Valid && After.Valid; } }
        public readonly List<MoodFindingDelta> Findings = new List<MoodFindingDelta>();
        public readonly List<MoodSectionDelta> Sections = new List<MoodSectionDelta>();
        public readonly List<MoodTargetDelta> Targets = new List<MoodTargetDelta>();
        public readonly List<string> Observations = new List<string>();
        public int BeforeNotices, AfterNotices, BeforeInfos, AfterInfos;
        public int BeforeFusionChanges, AfterFusionChanges, BeforeTotalChanges, AfterTotalChanges;

        public int Count(MoodFindingChange c) { return Findings.Count(f => f.Change == c); }
        public int StructureChanges { get { return Sections.Count(s => s.Status == MoodSectionStatus.StructureChange); } }
        public int ChangedSections { get { return Sections.Count(s => s.Status == MoodSectionStatus.Changed); } }

        public string Summary
        {
            get
            {
                if (!Comparable) return "比較できません（Before / After の両方が検証を通る必要があります）。";
                var sb = new StringBuilder();
                sb.Append("注意 ").Append(BeforeNotices).Append(" → ").Append(AfterNotices).Append("件（解消 ").Append(Count(MoodFindingChange.Resolved)).Append(" / 新規 ")
                  .Append(Count(MoodFindingChange.New)).Append(" / 継続 ").Append(Count(MoodFindingChange.Continuing)).Append("）。");
                sb.Append("区間の変更 ").Append(ChangedSections).Append(" / 構造変更 ").Append(StructureChanges).Append("。");
                sb.Append("注意の件数は助言の数であり、演出の良し悪しの判定ではありません。件数が減っても、演出が向上したとは判定しません。");
                return sb.ToString();
            }
        }

        // Plain text (deterministic: the same inputs always give the same text).
        public string Format()
        {
            var sb = new StringBuilder();
            sb.Append("【Before / After の比較（読み取り専用・何も変更しません）】\n");
            foreach (var side in new[] { Before, After })
            {
                if (side.Valid) continue;
                sb.Append(side.Name).Append(" は検証を通りません（").Append(side.Errors.Count).Append("件）:\n");
                foreach (var e in side.Errors) sb.Append("  ").Append(e).Append('\n');
            }
            if (!Comparable) { sb.Append(Summary).Append('\n'); return sb.ToString(); }
            sb.Append(Summary).Append('\n');

            sb.Append("\n■ 品質レビューの注意\n");
            foreach (var kv in new[] { new KeyValuePair<MoodFindingChange, string>(MoodFindingChange.Resolved, "解消"), new KeyValuePair<MoodFindingChange, string>(MoodFindingChange.Continuing, "継続"), new KeyValuePair<MoodFindingChange, string>(MoodFindingChange.New, "新規") })
            {
                var list = Findings.Where(f => f.Change == kv.Key).ToList();
                sb.Append(kv.Value).Append(" ").Append(list.Count).Append("件\n");
                foreach (var d in list)
                    sb.Append("  ・").Append(d.Finding.Title).Append(d.AfterFinding != null && d.AfterFinding.Title != d.Finding.Title ? "  →  " + d.AfterFinding.Title : "").Append(d.TouchesStructureChange ? "  ※構造変更した区間を含むため、対応する注意かどうかは判断していません" : "").Append('\n');
            }
            sb.Append("参考（Info）: ").Append(BeforeInfos).Append(" → ").Append(AfterInfos).Append("件\n");

            sb.Append("\n■ 区間ごとの変化\n");
            foreach (var s in Sections)
            {
                if (s.Status == MoodSectionStatus.Same) { sb.Append("  = ").Append(s.Time).Append(" ").Append(s.Label).Append(" 変更なし\n"); continue; }
                sb.Append(s.Status == MoodSectionStatus.StructureChange ? "  ! 構造変更 " : "  ~ ").Append(s.Time).Append(" ").Append(s.Label).Append('\n');
                foreach (var c in s.Changes) sb.Append("      ").Append(c).Append('\n');
            }

            sb.Append("\n■ Particle Fusion の規模予測（算出値・未実測。現在の設定に各JSONを適用した場合）\n");
            sb.Append(ScaleLine("Before", Before.Scale)).Append('\n').Append(ScaleLine("After ", After.Scale)).Append('\n');
            if (Before.Scale != null && After.Scale != null && Before.Scale.Available && After.Scale.Available)
            {
                var b = Before.Scale; var a = After.Scale;
                sb.Append("  差: Particle System ").Append(Diff(b.ParticleSystems, a.ParticleSystems)).Append(" / Burst ").Append(Diff(b.Bursts, a.Bursts))
                  .Append(" / 省略 ").Append(Diff(b.EventsOmitted, a.EventsOmitted)).Append(" / Renderer ").Append(Diff(b.RendererTotal, a.RendererTotal))
                  .Append(" / 最大同時粒子 ").Append(Diff(b.PeakParticles, a.PeakParticles)).Append('\n');
            }

            sb.Append("\n■ 歌詞の演出変更数（現在のプロジェクトとの差分）\n");
            foreach (var t in Targets)
                sb.Append("  ").Append(t.Target).Append(": 変更 ").Append(t.BeforeChanges).Append(" → ").Append(t.AfterChanges).Append("件 / 対象行 ").Append(t.BeforeLines).Append(" → ").Append(t.AfterLines)
                  .Append(" / Before と After で演出が異なる行 ").Append(t.DifferentLines).Append('\n');
            sb.Append("  Particle Fusion設定の変更: ").Append(BeforeFusionChanges).Append(" → ").Append(AfterFusionChanges).Append("件 / 合計 ").Append(BeforeTotalChanges).Append(" → ").Append(AfterTotalChanges).Append("件\n");

            if (Observations.Count > 0)
            {
                sb.Append("\n■ 観察（事実の並記のみ・良し悪しは判定しません）\n");
                foreach (var o in Observations) sb.Append("  ・").Append(o).Append('\n');
            }
            return sb.ToString();
        }

        static string Diff(int b, int a) { return b + " → " + a + " (" + (a - b >= 0 ? "+" : "") + (a - b) + ")"; }

        static string ScaleLine(string name, MoodScaleNumbers s)
        {
            if (s == null || !s.Available) return "  " + name + ": " + (s == null || s.Note == null ? "予測なし" : s.Note);
            return "  " + name + ": " + s.Preset + " / Particle System " + s.ParticleSystems + " / Burst " + s.Bursts + " / 省略 " + s.EventsOmitted + " / 使用 " + s.EventsUsed + " / Renderer " + s.RendererTotal
                + " / Binding " + s.AnimationBindings + " / 最大同時粒子 " + s.PeakParticles + (s.LimitsExceeded ? " ※上限超過（この設定のままでは出力不可）" : "");
        }
    }

    public static class LyricMoodComparer
    {
        static string N(float x) { return x.ToString("0.##", CultureInfo.InvariantCulture); }
        static string Range(float a, float b) { return N(a) + "〜" + N(b) + "秒"; }

        // READ ONLY. `performance` / `settings` are optional (without them the size forecast is left out).
        public static MoodCompare Compare(string beforeJson, string afterJson, IList<MoodTarget> targets, LyricParticleFusionSettings settings, LyricPerformance performance)
        {
            var result = new MoodCompare();
            Build(result.Before, beforeJson, targets, settings, performance);
            Build(result.After, afterJson, targets, settings, performance);
            if (!result.Comparable) return result;

            result.BeforeNotices = result.Before.Review.NoticeCount; result.AfterNotices = result.After.Review.NoticeCount;
            result.BeforeInfos = result.Before.Review.InfoCount; result.AfterInfos = result.After.Review.InfoCount;
            CompareSections(result);
            CompareFindings(result);
            CompareLyric(result);
            Observe(result);
            return result;
        }

        static void Build(MoodCompareSide side, string json, IList<MoodTarget> targets, LyricParticleFusionSettings settings, LyricPerformance performance)
        {
            if (string.IsNullOrWhiteSpace(json)) { side.Errors.Add(side.Name + " のJSONが空です。"); return; }
            side.Parsed = LyricMoodSchema.Parse(LyricDirectionPrompt.ExtractJson(json));
            if (!side.Parsed.Ok) { side.Errors.AddRange(side.Parsed.Errors); return; }
            side.Plan = LyricMoodDirector.Plan(targets, settings, side.Parsed.Doc);
            if (side.Plan.Errors.Count > 0) { side.Errors.AddRange(side.Plan.Errors); return; }
            side.Review = LyricMoodReviewer.Run(side.Plan, targets, settings, performance);
            if (side.Review.Skipped) { side.Errors.Add(side.Review.SkipReason); return; }
            side.Scale = Forecast(side.Plan, settings, performance);
            side.Valid = true;
        }

        // Same calculation as the review's size forecast, as numbers. Uses a clone of the settings; the real asset is never touched.
        static MoodScaleNumbers Forecast(MoodPlan plan, LyricParticleFusionSettings settings, LyricPerformance performance)
        {
            var n = new MoodScaleNumbers();
            if (settings == null || performance == null) { n.Note = "予測なし（LyricPerformance と Particle Fusion設定の両方が必要です）"; return n; }
            LyricParticleFusionSettings after = null;
            try
            {
                after = settings.Clone();
                if (plan.Fusion != null && plan.FusionChanged) LyricMoodDirector.ApplyFusion(after, plan.Fusion, null);
                var f = LyricFusionForecaster.Forecast(performance, after, null);
                if (!f.valid && !f.limitsExceeded) { n.Note = "予測できませんでした"; return n; }
                n.Available = true; n.LimitsExceeded = f.limitsExceeded; n.Preset = after.budgetPreset;
                n.ParticleSystems = f.particleSystems; n.Bursts = f.bursts; n.EventsOmitted = f.eventsOmitted; n.EventsUsed = f.eventsUsed;
                n.RendererTotal = f.rendererTotal; n.AnimationBindings = f.animationBindings; n.PeakParticles = f.peakParticles; n.MaxParticlesSum = f.maxParticlesSum;
            }
            catch (Exception ex) { n.Available = false; n.Note = "予測できませんでした: " + ex.Message; }
            finally { if (after != null) UnityEngine.Object.DestroyImmediate(after); }
            return n;
        }

        // ---- sections ------------------------------------------------------------------------------------------------------------------

        static bool SameTime(MoodSection a, MoodSection b) { return Math.Abs(a.Start - b.Start) < 1e-4f && Math.Abs(a.End - b.End) < 1e-4f; }

        static void CompareSections(MoodCompare r)
        {
            var bRows = r.Before.Plan.Sections; var aRows = r.After.Plan.Sections;
            var bReview = r.Before.Review; var aReview = r.After.Review;
            var pairedAfter = new HashSet<int>();
            var deltas = new List<MoodSectionDelta>();
            for (int i = 0; i < bRows.Count; i++)
            {
                var b = bRows[i]; string id = b.Section.Id;
                int j = -1;
                if (!string.IsNullOrEmpty(id))
                    for (int k = 0; k < aRows.Count; k++) if (aRows[k].Section.Id == id) { j = k; break; }
                var d = new MoodSectionDelta { Id = id, Time = Range(b.Section.Start, b.Section.End), Label = Name(b.Section), Start = b.Section.Start };
                if (string.IsNullOrEmpty(id))
                {
                    d.Status = MoodSectionStatus.StructureChange;
                    d.Changes.Add("Before の区間に id がないため、After と対応付けません（同一扱いしません）");
                }
                else if (j < 0)
                {
                    d.Status = MoodSectionStatus.StructureChange;
                    d.Changes.Add("Before にだけある区間 id「" + id + "」です（After にはありません）");
                    var sameTime = aRows.FirstOrDefault(x => SameTime(x.Section, b.Section));
                    if (sameTime != null) d.Changes.Add("同じ時間範囲の区間が After にありますが id が異なる（" + (sameTime.Section.Id ?? "なし") + "）ため、同一扱いしません");
                }
                else if (!SameTime(b.Section, aRows[j].Section))
                {
                    pairedAfter.Add(j);
                    d.Status = MoodSectionStatus.StructureChange;
                    d.Changes.Add("時間範囲が変わりました: " + Range(b.Section.Start, b.Section.End) + " → " + Range(aRows[j].Section.Start, aRows[j].Section.End) + "（同じ id でも範囲が違うため、値の比較をしません）");
                }
                else
                {
                    pairedAfter.Add(j);
                    DiffRow(d, b, aRows[j], RepeatState(bReview, i), RepeatState(aReview, j));
                    d.Status = d.Changes.Count == 0 ? MoodSectionStatus.Same : MoodSectionStatus.Changed;
                }
                deltas.Add(d);
            }
            for (int j = 0; j < aRows.Count; j++)
            {
                if (pairedAfter.Contains(j)) continue;
                var a = aRows[j]; string id = a.Section.Id;
                // an After section that a Before section already claimed by id with a different range is reported on the Before side
                bool claimed = !string.IsNullOrEmpty(id) && bRows.Any(x => x.Section.Id == id);
                if (claimed) continue;
                var d = new MoodSectionDelta { Status = MoodSectionStatus.StructureChange, Id = id, Time = Range(a.Section.Start, a.Section.End), Label = Name(a.Section), Start = a.Section.Start };
                d.Changes.Add(string.IsNullOrEmpty(id) ? "After の区間に id がないため、Before と対応付けません（同一扱いしません）" : "After にだけある区間 id「" + id + "」です（Before にはありません）");
                deltas.Add(d);
            }
            deltas.Sort(delegate (MoodSectionDelta x, MoodSectionDelta y)
            {
                int c = x.Start.CompareTo(y.Start);
                if (c != 0) return c;
                c = string.CompareOrdinal(x.Id ?? "", y.Id ?? "");
                return c != 0 ? c : string.CompareOrdinal(x.Time, y.Time);
            });
            r.Sections.AddRange(deltas);
        }

        static string Name(MoodSection s)
        {
            return (string.IsNullOrEmpty(s.Id) ? "(idなし)" : s.Id) + (string.IsNullOrEmpty(s.Kind) ? "" : " [" + s.Kind + "]");
        }

        static string Hex(float[] c)
        {
            if (c == null) return "なし";
            return "#" + string.Join("", c.Take(3).Select(x => ((int)Math.Round(Math.Max(0, Math.Min(1, x)) * 255)).ToString("X2")).ToArray()) + (c.Length > 3 ? "/a" + N((float)Math.Round(c[3], 2)) : "");
        }

        static string ColorKey(float[] c) { return c == null ? "-" : string.Join(",", c.Select(x => Math.Round(x, 2).ToString(CultureInfo.InvariantCulture)).ToArray()); }

        static string RepeatState(MoodReview review, int rowIndex)
        {
            var row = review.Rows[rowIndex].Row;
            if (row.Variation > 0) return "規則で変化 Lv" + row.Variation;
            foreach (var f in review.Findings)
                if (f.Id == "repeat-flat" && f.Sections.Contains(rowIndex)) return "1回目と同じ演出";
            return "-";
        }

        static void DiffRow(MoodSectionDelta d, MoodSectionRow b, MoodSectionRow a, string bRepeat, string aRepeat)
        {
            if (b.Motion != a.Motion || b.MotionFromAi != a.MotionFromAi)
                d.Changes.Add("motion " + b.Motion + (b.MotionFromAi ? "(AI)" : "") + " → " + a.Motion + (a.MotionFromAi ? "(AI)" : ""));
            if (Math.Round(b.ProfileEnergy, 2) != Math.Round(a.ProfileEnergy, 2) || Math.Round(b.Section.Energy, 2) != Math.Round(a.Section.Energy, 2))
                d.Changes.Add("energy " + N(b.Section.Energy) + (b.ProfileEnergy != b.Section.Energy ? "→" + N(b.ProfileEnergy) : "") + " → " + N(a.Section.Energy) + (a.ProfileEnergy != a.Section.Energy ? "→" + N(a.ProfileEnergy) : ""));
            if (b.HasDepth != a.HasDepth || (b.HasDepth && Math.Round(b.Depth, 2) != Math.Round(a.Depth, 2)))
                d.Changes.Add("depth " + (b.HasDepth ? N(b.Depth) : "-") + " → " + (a.HasDepth ? N(a.Depth) : "-"));
            if (ColorKey(b.Color) != ColorKey(a.Color))
                d.Changes.Add("色 " + Hex(b.Color) + " → " + Hex(a.Color));
            string bAcc = AccentText(b), aAcc = AccentText(a);
            if (bAcc != aAcc) d.Changes.Add("粒子アクセント " + bAcc + " → " + aAcc);
            if (bRepeat != aRepeat) d.Changes.Add("繰り返し " + bRepeat + " → " + aRepeat);
            string bl = string.Join("/", b.LinesPerTarget.Select(x => x.ToString()).ToArray()), al = string.Join("/", a.LinesPerTarget.Select(x => x.ToString()).ToArray());
            if (bl != al) d.Changes.Add("対象の歌詞行数 " + bl + " → " + al);
        }

        static string AccentText(MoodSectionRow r) { return r.Accent ? (r.AccentLayers.Count == 0 ? "あり" : string.Join("+", r.AccentLayers.ToArray())) : "なし"; }

        // ---- findings ------------------------------------------------------------------------------------------------------------------

        // Identity of a notice: its check id and its time range (whole-song checks have none). The second notice with the same key gets the next
        // occurrence number, so the pairing does not depend on anything but the order, which the reviewer already makes deterministic.
        static Dictionary<string, MoodFinding> Keyed(MoodReview review)
        {
            var map = new Dictionary<string, MoodFinding>();
            foreach (var f in review.Findings.Where(x => x.Severity == MoodFindingSeverity.Notice))
            {
                string key = f.Id + "|" + N(f.Start) + "|" + N(f.End); int n = 0;
                while (map.ContainsKey(key + "#" + n)) n++;
                map[key + "#" + n] = f;
            }
            return map;
        }

        static void CompareFindings(MoodCompare r)
        {
            var before = Keyed(r.Before.Review); var after = Keyed(r.After.Review);
            var bStructure = StructureSections(r, r.Before); var aStructure = StructureSections(r, r.After);
            // A notice that touches a section without a counterpart is never matched, even if its check id and range happen to be equal:
            // that would assume the two sections are the same one.
            var matched = new HashSet<string>();
            foreach (var kv in before)
            {
                MoodFinding other;
                bool kept = after.TryGetValue(kv.Key, out other) && !Touches(kv.Value, bStructure) && !Touches(other, aStructure);
                if (kept) matched.Add(kv.Key);
                r.Findings.Add(new MoodFindingDelta { Change = kept ? MoodFindingChange.Continuing : MoodFindingChange.Resolved, Finding = kv.Value, AfterFinding = kept ? other : null, TouchesStructureChange = !kept && Touches(kv.Value, bStructure) });
            }
            foreach (var kv in after)
                if (!matched.Contains(kv.Key))
                    r.Findings.Add(new MoodFindingDelta { Change = MoodFindingChange.New, Finding = kv.Value, TouchesStructureChange = Touches(kv.Value, aStructure) });
            r.Findings.Sort(delegate (MoodFindingDelta x, MoodFindingDelta y)
            {
                int c = x.Finding.Start.CompareTo(y.Finding.Start);
                if (c != 0) return c;
                c = string.CompareOrdinal(x.Finding.Id, y.Finding.Id);
                return c != 0 ? c : ((int)x.Change).CompareTo((int)y.Change);
            });
        }

        // Row indexes (of one side) whose section has a structure-change entry: i.e. sections the other side cannot be paired with.
        static HashSet<int> StructureSections(MoodCompare r, MoodCompareSide side)
        {
            var set = new HashSet<int>();
            var rows = side.Plan.Sections;
            var other = side == r.Before ? r.After.Plan.Sections : r.Before.Plan.Sections;
            for (int i = 0; i < rows.Count; i++)
            {
                var s = rows[i].Section;
                if (string.IsNullOrEmpty(s.Id)) { set.Add(i); continue; }
                var o = other.FirstOrDefault(x => x.Section.Id == s.Id);
                if (o == null || !SameTime(s, o.Section)) set.Add(i);
            }
            return set;
        }

        static bool Touches(MoodFinding f, HashSet<int> structure) { return f.Sections.Any(structure.Contains); }

        // ---- lyric changes -------------------------------------------------------------------------------------------------------------

        static Dictionary<string, string> LineSignatures(MoodTargetPlan t)
        {
            var map = new Dictionary<string, List<string>>();
            if (t.Plan != null)
                foreach (var c in t.Plan.Changes)
                {
                    List<string> l;
                    if (!map.TryGetValue(c.Scope, out l)) map[c.Scope] = l = new List<string>();
                    l.Add(c.Field + "=" + c.After);
                }
            return map.ToDictionary(kv => kv.Key, kv => string.Join(";", kv.Value.OrderBy(x => x, StringComparer.Ordinal).ToArray()));
        }

        static void CompareLyric(MoodCompare r)
        {
            var bp = r.Before.Plan; var ap = r.After.Plan;
            for (int i = 0; i < bp.Targets.Count && i < ap.Targets.Count; i++)
            {
                var bt = bp.Targets[i]; var at = ap.Targets[i];
                var bs = LineSignatures(bt); var asg = LineSignatures(at);
                int different = 0;
                foreach (var kv in bs) { string o; if (!asg.TryGetValue(kv.Key, out o) || o != kv.Value) different++; }
                foreach (var kv in asg) if (!bs.ContainsKey(kv.Key)) different++;
                r.Targets.Add(new MoodTargetDelta
                {
                    Target = bt.Target.Label, BeforeChanges = bt.Plan == null ? 0 : bt.Plan.Changes.Count, AfterChanges = at.Plan == null ? 0 : at.Plan.Changes.Count,
                    BeforeLines = bt.LinesTouched, AfterLines = at.LinesTouched, DifferentLines = different
                });
            }
            r.BeforeFusionChanges = bp.FusionChanges.Count; r.AfterFusionChanges = ap.FusionChanges.Count;
            r.BeforeTotalChanges = bp.TotalChanges; r.AfterTotalChanges = ap.TotalChanges;
        }

        // ---- observations --------------------------------------------------------------------------------------------------------------

        static void Observe(MoodCompare r)
        {
            var b = r.Before.Plan; var a = r.After.Plan;
            if (b.Sections.Count > 0 && a.Sections.Count > 0)
            {
                r.Observations.Add("energy の幅 " + N(b.Sections.Min(x => x.Section.Energy)) + "〜" + N(b.Sections.Max(x => x.Section.Energy)) + " → " + N(a.Sections.Min(x => x.Section.Energy)) + "〜" + N(a.Sections.Max(x => x.Section.Energy)));
                r.Observations.Add("使われる motion の種類 " + b.Sections.Select(x => x.Motion).Distinct().Count() + " → " + a.Sections.Select(x => x.Motion).Distinct().Count());
                r.Observations.Add("粒子アクセントのある区間 " + b.Sections.Count(x => x.Accent) + " → " + a.Sections.Count(x => x.Accent) + " / 区間数 " + b.Sections.Count + " → " + a.Sections.Count);
            }
            r.Observations.Add("強調する歌詞行（strong） " + b.KeyLines.Count(k => k.KeyLine.Emphasis == "strong") + " → " + a.KeyLines.Count(k => k.KeyLine.Emphasis == "strong") + " / 適用されない提案 " + b.Unapplied.Count + " → " + a.Unapplied.Count);
            if (r.AfterNotices < r.BeforeNotices)
                r.Observations.Add("注意の件数は減りましたが、注意に出ない形（例: すべて静かにする・変化を減らす）でも件数は減ります。演出の意図に合うかは、時間軸の一覧と区間ごとの変化で確認してください。");
        }
    }
}
