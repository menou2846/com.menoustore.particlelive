using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace LyricParticleLive
{
    // Music & Lyrics AI Director (Phase C1A), half 2/3b: validate -> preview -> diff -> all-or-nothing apply for a mood document.
    // The lyric part is NOT re-implemented: it is converted to ordinary DirectionDocs and planned / diffed / applied by LyricDirectionPlanner
    // (its text matching, self-check, timing check and Undo contract stay in force). The particle part only touches the fields of
    // LyricParticleFusionSettings that the existing settings API owns (budget preset, layer values, accent ranges), checked by a snapshot diff.
    // Control Track, GPU lyric output, BPM / beat offset, lyric text, times and fonts are never written.

    public sealed class MoodTarget
    {
        public string Label;          // shown in the preview; also matches keyLines[].track
        public LyricSong Song;
        public float TimeOffset;      // LyricTrack.timeOffset: performance time = song time + TimeOffset
    }

    public sealed class MoodSectionRow
    {
        public MoodSection Section;
        public string Motion;                         // resolved motion id
        public bool MotionFromAi;
        // C1B: the values that are actually used (AI value, or the result of a fixed rule), and why.
        public float ProfileEnergy;
        public bool HasDepth; public float Depth;
        public float[] Color;
        public int Variation;                         // repeat variation level of a chorus (0 = none)
        public string Contrast;                       // music mood vs lyric emotion, or null
        public bool SuppressAccent;
        public List<int> Emphasize = new List<int>();
        public readonly List<string> Reasons = new List<string>();
        public bool Accent;                           // an accent range is (or would be) added
        public string AccentNote;
        public readonly List<string> AccentLayers = new List<string>();
        public readonly List<int> LinesPerTarget = new List<int>();
    }

    public sealed class MoodKeyLineRow { public MoodKeyLine KeyLine; public string Target; public float Start, End; public bool Applied; public string Note; }

    public sealed class MoodUnapplied { public string Effect, Status, Note; public bool HasRange; public float Start, End; }

    public sealed class MoodTargetPlan
    {
        public MoodTarget Target;
        public DirectionDoc Doc;
        public DirectionPlan Plan;
        public int LinesTouched;
        public bool HasChanges { get { return Plan != null && Plan.Changes.Count > 0; } }
    }

    public sealed class MoodPlan
    {
        public MoodDoc Doc;
        public float Duration;
        public readonly List<string> Errors = new List<string>();
        public readonly List<string> Warnings = new List<string>();
        public readonly List<string> FactLines = new List<string>();            // objective data (checked against the project)
        public readonly List<string> InterpretationLines = new List<string>();  // the AI's reading (never a fact)
        public readonly List<MoodSectionRow> Sections = new List<MoodSectionRow>();
        public readonly List<MoodKeyLineRow> KeyLines = new List<MoodKeyLineRow>();
        public readonly List<MoodTargetPlan> Targets = new List<MoodTargetPlan>();
        public readonly List<DirectionChange> FusionChanges = new List<DirectionChange>();
        public readonly List<MoodUnapplied> Unapplied = new List<MoodUnapplied>();
        // What the existing settings cannot express, so the preview never implies it (shown as information, not as a warning).
        public readonly List<string> Limits = new List<string> {
            "粒子の色・粒子数などの値は、区間ごとには変えられません（Particle Fusion設定は曲全体で共通）。区間ごとの差は、間引き（Balanced / Light）・アクセント範囲・レイヤーの選択で表現します。",
            "区間ごとの文字の動き・色・奥行きは、行ごとの演出（direction/1）として適用します。" };
        public LyricParticleFusionSettings Settings;
        internal FusionSpec Fusion;

        public int LyricChangeCount { get { return Targets.Sum(t => t.Plan == null ? 0 : t.Plan.Changes.Count); } }
        public int TotalChanges { get { return LyricChangeCount + FusionChanges.Count; } }
        public bool CanApply { get { return Errors.Count == 0 && TotalChanges > 0; } }
        // What an Undo recording must cover before ApplyChecked mutates anything.
        public IEnumerable<LyricSong> ChangedSongs { get { return Targets.Where(t => t.HasChanges).Select(t => t.Target.Song); } }
        public bool FusionChanged { get { return FusionChanges.Count > 0; } }
    }

    internal sealed class AccentSpec { public float Start, End; public string Layer = ""; public MoodSection Section; }

    internal sealed class FusionSpec
    {
        public MoodFusion Fusion;
        public List<AccentSpec> Accents = new List<AccentSpec>();
    }

    public static class LyricMoodDirector
    {
        const float EndTolerance = .001f;
        const int MaxAccents = 64;

        // The enabled tracks of a performance as targets (label = track name, offset = track time offset). Disabled tracks are left out and never touched.
        public static List<MoodTarget> TargetsFrom(LyricPerformance performance)
        {
            var list = new List<MoodTarget>();
            if (performance == null) return list;
            foreach (var t in performance.tracks)
                if (t != null && t.enabled && t.song) list.Add(new MoodTarget { Label = string.IsNullOrEmpty(t.name) ? t.song.name : t.name, Song = t.song, TimeOffset = t.timeOffset });
            return list;
        }

        // ---------- plan ----------

        public static MoodPlan Plan(IList<MoodTarget> targets, LyricParticleFusionSettings settings, MoodDoc doc)
        {
            var plan = new MoodPlan { Doc = doc, Settings = settings };
            if (doc == null) { plan.Errors.Add("検証済みの分析JSONがありません。"); return plan; }
            if (targets == null || targets.Count == 0) { plan.Errors.Add("適用対象の歌詞プロジェクトがありません。"); return plan; }
            var seen = new List<LyricSong>();
            foreach (var t in targets)
            {
                if (t == null || t.Song == null) { plan.Errors.Add("適用対象に空の歌詞プロジェクトが含まれています。"); return plan; }
                if (float.IsNaN(t.TimeOffset) || float.IsInfinity(t.TimeOffset)) { plan.Errors.Add("「" + t.Label + "」の時刻オフセットが不正です。"); return plan; }
                if (seen.Contains(t.Song)) { plan.Errors.Add("同じ歌詞プロジェクト「" + t.Song.name + "」が複数のトラックに含まれています。1つずつ指定してください。"); return plan; }
                seen.Add(t.Song);
            }
            if (settings != null)
            {
                var problems = settings.Validate();
                if (problems.Count > 0) { plan.Errors.Add("Particle Fusion設定が現在すでに不正です: " + problems[0]); return plan; }
            }

            plan.Duration = targets.Max(t => t.TimeOffset + t.Song.Duration);
            CheckFacts(plan, targets, doc);
            CheckSectionRanges(plan, doc);
            if (plan.Errors.Count > 0) return plan;

            var sections = doc.Sections.OrderBy(s => s.Start).ToList();
            var rows = new Dictionary<MoodSection, MoodSectionRow>();
            foreach (var s in sections)
            {
                var row = new MoodSectionRow { Section = s };
                rows[s] = row; plan.Sections.Add(row);
            }
            LyricMoodResolver.Resolve(plan, targets, sections, rows);

            var strong = ResolveKeyLines(plan, targets, doc, sections);
            if (plan.Errors.Count > 0) return plan;

            var spec = new FusionSpec { Fusion = doc.Fusion };
            BuildLyricPlans(plan, targets, sections, rows, strong);
            BuildAccents(plan, targets, spec, rows, strong);
            plan.Fusion = spec;
            if (plan.Errors.Count == 0) BuildFusionPlan(plan, settings, spec);
            AddReadouts(plan, targets, doc);
            if (plan.Errors.Count > 0) { plan.FusionChanges.Clear(); foreach (var t in plan.Targets) if (t.Plan != null) t.Plan.Changes.Clear(); }
            else if (plan.TotalChanges == 0) plan.Warnings.Add("現在の設定との差がありません（変更なし）。");
            return plan;
        }

        // Validates, then (only if everything is valid and something changes) runs beforeMutate and mutates. Never partially applies.
        public static MoodPlan ApplyChecked(IList<MoodTarget> targets, LyricParticleFusionSettings settings, MoodDoc doc, Action<MoodPlan> beforeMutate)
        {
            var plan = Plan(targets, settings, doc);
            if (!plan.CanApply) return plan;
            if (beforeMutate != null) beforeMutate(plan);
            foreach (var tp in plan.Targets)
            {
                if (!tp.HasChanges) continue;
                var applied = LyricDirectionPlanner.ApplyChecked(tp.Target.Song, tp.Doc, null);
                if (!applied.CanApply) throw new InvalidOperationException("内部エラー: 検証済みの歌詞演出を適用できませんでした（" + tp.Target.Label + "）。Undoで戻してください。");
            }
            if (plan.FusionChanged && settings != null) ApplyFusion(settings, plan.Fusion, null);
            return plan;
        }

        // ---------- facts ----------

        static void CheckFacts(MoodPlan plan, IList<MoodTarget> targets, MoodDoc doc)
        {
            var f = doc.Facts;
            var primary = targets[0];
            plan.FactLines.Add("長さ（プロジェクト）: " + Sec(plan.Duration));
            if (f.HasDuration)
            {
                bool match = Math.Abs(f.Duration - plan.Duration) <= 1f;
                plan.FactLines.Add("長さ（JSON）: " + Sec(f.Duration) + (match ? "（一致）" : "（プロジェクトと異なります）"));
                if (!match) plan.Warnings.Add("facts.duration（" + Sec(f.Duration) + "）がプロジェクトの長さ（" + Sec(plan.Duration) + "）と1秒以上異なります。時刻は秒で照合されるため、区間の位置を確認してください。");
            }
            plan.FactLines.Add("行数（プロジェクト）: " + primary.Label + " " + primary.Song.lines.Count + " 行");
            if (f.LineCount >= 0 && f.LineCount != primary.Song.lines.Count)
                plan.Warnings.Add("facts.lineCount（" + f.LineCount + "）が現在の行数（" + primary.Song.lines.Count + "）と異なります。行はindexと歌詞で照合します。");
            if (f.HasBpm)
            {
                bool same = Math.Abs(f.Bpm - primary.Song.bpm) <= .5f;
                plan.FactLines.Add("BPM（JSON・根拠: " + f.BpmEvidence + "）: " + f.Bpm.ToString("0.###", CultureInfo.InvariantCulture) + " / プロジェクトの入力値: " + primary.Song.bpm.ToString("0.###", CultureInfo.InvariantCulture));
                if (!same) plan.Warnings.Add("JSONのBPM（" + f.Bpm.ToString("0.###", CultureInfo.InvariantCulture) + "）は現在のBPM設定（" + primary.Song.bpm.ToString("0.###", CultureInfo.InvariantCulture) + "）と異なります。BPM・拍位置は自動では変更しません。");
            }
            else plan.FactLines.Add("BPM: 根拠のある値なし（BPM・拍位置は変更しません。区間は秒で指定されています）");
        }

        static string Sec(float s) { return s.ToString("0.###", CultureInfo.InvariantCulture) + "秒"; }

        static void CheckSectionRanges(MoodPlan plan, MoodDoc doc)
        {
            foreach (var s in doc.Sections)
            {
                string name = "区間 " + Sec(s.Start) + "〜" + Sec(s.End);
                if (s.Start >= plan.Duration) plan.Errors.Add(name + ": 曲の長さ（" + Sec(plan.Duration) + "）の外です。");
                else if (s.End > plan.Duration + EndTolerance) plan.Errors.Add(name + ": 終了が曲の長さ（" + Sec(plan.Duration) + "）を超えています。");
            }
            foreach (var s in doc.Suggestions)
                if (s.HasRange && s.Start >= plan.Duration) plan.Errors.Add("提案「" + s.Effect + "」の時刻 " + Sec(s.Start) + " が曲の長さの外です。");
        }

        // ---------- key lines ----------

        static string Preview(string s) { s = s ?? ""; return s.Length > 12 ? s.Substring(0, 12) + "…" : s; }

        // Returns the strong key lines as "targetIndex|lineIndex" -> row. Errors reject the whole document.
        static Dictionary<string, MoodKeyLineRow> ResolveKeyLines(MoodPlan plan, IList<MoodTarget> targets, MoodDoc doc, List<MoodSection> sections)
        {
            var strong = new Dictionary<string, MoodKeyLineRow>();
            foreach (var k in doc.KeyLines)
            {
                int ti = 0;
                if (k.Track != null)
                {
                    ti = -1;
                    for (int i = 0; i < targets.Count; i++) if (targets[i].Label == k.Track) { ti = i; break; }
                    if (ti < 0) { plan.Errors.Add("重要行 index " + k.Index + ": トラック「" + k.Track + "」が適用対象にありません（" + string.Join(" / ", targets.Select(t => t.Label).ToArray()) + "）。"); continue; }
                }
                var song = targets[ti].Song;
                if (k.Index >= song.lines.Count) { plan.Errors.Add("重要行 index " + k.Index + ": 「" + targets[ti].Label + "」には行 index 0〜" + (song.lines.Count - 1) + " しかありません。"); continue; }
                var line = song.lines[k.Index];
                if (!string.Equals(line.text ?? "", k.Text, StringComparison.Ordinal))
                { plan.Errors.Add("重要行 index " + k.Index + ": 歌詞が一致しません。現在「" + Preview(line.text) + "」/ JSON「" + Preview(k.Text) + "」"); continue; }
                var row = new MoodKeyLineRow { KeyLine = k, Target = targets[ti].Label, Start = line.start + targets[ti].TimeOffset, End = line.end + targets[ti].TimeOffset };
                plan.KeyLines.Add(row);
                if (k.Emphasis == "strong")
                {
                    row.Applied = true; row.Note = "強調（bloom）と、この行の時間範囲のアクセント";
                    strong[ti + "|" + k.Index] = row;
                    var sec = Find(sections, row.Start);
                    if (sec != null && sec.IsCalm) plan.Warnings.Add("重要行 index " + k.Index + "「" + Preview(line.text) + "」は静かな区間（" + Sec(sec.Start) + "〜）にありますが、強調として適用されます。意図したものか確認してください。");
                    if (sec == null) plan.Warnings.Add("重要行 index " + k.Index + "「" + Preview(line.text) + "」はどの区間にも含まれませんが、強調として適用されます。");
                }
                else row.Note = "参考情報（変更なし）";
            }
            return strong;
        }

        static MoodSection Find(List<MoodSection> sorted, float t)
        {
            for (int i = 0; i < sorted.Count; i++)
                if (t >= sorted[i].Start && t < sorted[i].End) return sorted[i];
            return null;
        }

        // ---------- lyric motion (-> direction/1) ----------

        static void BuildLyricPlans(MoodPlan plan, IList<MoodTarget> targets, List<MoodSection> sections, Dictionary<MoodSection, MoodSectionRow> rows, Dictionary<string, MoodKeyLineRow> strong)
        {
            foreach (var r in plan.Sections) r.LinesPerTarget.Clear();
            for (int ti = 0; ti < targets.Count; ti++)
            {
                var t = targets[ti]; var song = t.Song;
                var tp = new MoodTargetPlan { Target = t, Doc = new DirectionDoc { Notes = "AI Director (mood/1)" } };
                var counts = new Dictionary<MoodSection, int>();
                foreach (var s in sections) counts[s] = 0;
                int outside = 0;
                for (int li = 0; li < song.lines.Count; li++)
                {
                    var line = song.lines[li];
                    if (string.IsNullOrEmpty(line.text)) continue;
                    var s = Find(sections, line.start + t.TimeOffset);
                    MoodKeyLineRow key; bool isStrong = strong.TryGetValue(ti + "|" + li, out key);
                    if (s == null && !isStrong) { outside++; continue; }
                    var r = s == null ? null : rows[s];
                    string motion = isStrong ? "bloom" : r.Motion;
                    float energy = isStrong ? Math.Max(r == null ? 0f : r.ProfileEnergy, .8f) : r.ProfileEnergy;
                    bool hasDepth = r != null && r.HasDepth;
                    var ops = LyricMoodMotion.Profile(motion, energy, song.LineStyle(line), hasDepth, hasDepth ? r.Depth : 0, r == null ? null : r.Color, isStrong ? 0 : r.Variation);
                    if (s != null) counts[s]++;
                    if (ops.Count == 0) continue;
                    var dl = new DirectionLine { Index = li, Text = line.text }; dl.Ops.AddRange(ops);
                    tp.Doc.Lines.Add(dl);
                }
                foreach (var s in sections) rows[s].LinesPerTarget.Add(counts[s]);
                tp.LinesTouched = tp.Doc.Lines.Count;
                if (outside > 0) plan.Warnings.Add("「" + t.Label + "」: " + outside + " 行はどの区間にも含まれないため変更しません。");
                if (tp.Doc.Lines.Count > 0)
                {
                    tp.Plan = LyricDirectionPlanner.Plan(song, tp.Doc);
                    foreach (string e in tp.Plan.Errors) plan.Errors.Add("[" + t.Label + "] " + e);
                    int follow = 0;
                    foreach (string w in tp.Plan.Warnings)
                    {
                        if (w.Contains("追従しなくなります")) follow++;
                        else plan.Warnings.Add("[" + t.Label + "] " + w);
                    }
                    if (follow > 0) plan.Warnings.Add("[" + t.Label + "] " + follow + " 行が行個別設定になり、以降は共通設定の変更に追従しなくなります（未指定の項目は現在値のまま）。");
                }
                plan.Targets.Add(tp);
            }
        }

        // ---------- accents ----------

        static void BuildAccents(MoodPlan plan, IList<MoodTarget> targets, FusionSpec spec, Dictionary<MoodSection, MoodSectionRow> rows, Dictionary<string, MoodKeyLineRow> strong)
        {
            foreach (var row in plan.Sections)
            {
                var s = row.Section;
                bool wanted = s.Particles.Accent.HasValue ? s.Particles.Accent.Value : (!s.IsCalm && (s.Kind == "chorus" || s.Kind == "climax" || s.Energy >= LyricMoodSchema.AccentEnergy));
                if (wanted && s.IsCalm)
                {
                    wanted = false;
                    row.AccentNote = "静かな区間のためアクセントは付けません（粒子は現在の間引き設定のまま）";
                    row.Reasons.Add("粒子: 静かな区間のためアクセントなし。粒子の量は間引き設定（Balanced / Light）で抑えます [AIの解釈→規則]");
                    if (s.Particles.Accent == true) plan.Warnings.Add("区間 " + Sec(s.Start) + "〜" + Sec(s.End) + ": 静かな区間（calm）にはアクセントを付けません。");
                }
                if (wanted && row.SuppressAccent)
                {
                    wanted = false; row.AccentNote = "感情は文字の動きで表現し、粒子は現在の間引き設定のまま（曲が穏やかなため）";
                }
                if (!wanted)
                {
                    if (row.AccentNote == null) row.AccentNote = s.IsCalm ? "静かな区間: 粒子を抑える（現在の間引き設定のまま）" : "アクセントなし";
                    if (!row.Reasons.Any(r => r.StartsWith("粒子:", StringComparison.Ordinal)))
                        row.Reasons.Add("粒子: アクセントなし（" + (s.IsCalm ? "静かな区間" : s.Particles.Accent == false ? "AI指定" : "energy・kind が基準未満") + "）。量は間引き設定に従います");
                    continue;
                }
                row.Accent = true;
                row.Reasons.Add("粒子: アクセント範囲 " + Sec(s.Start) + "〜" + Sec(Math.Min(s.End, plan.Duration)) + "（" + (row.Emphasize.Count == 0 ? "全レイヤー" : string.Join(", ", row.Emphasize.Select(i => LyricMoodSchema.StyleIds[i]).ToArray())) + "）"
                    + (s.Particles.Accent == true ? " [AI指定]" : " [AIの解釈→規則] " + (s.Kind == "chorus" || s.Kind == "climax" ? "kind=" + s.Kind : "energy " + N(s.Energy) + " ≥ " + N(LyricMoodSchema.AccentEnergy))));
                if (row.Emphasize.Count == 0) spec.Accents.Add(new AccentSpec { Start = s.Start, End = Math.Min(s.End, plan.Duration), Layer = "", Section = s });
                else foreach (int style in row.Emphasize) spec.Accents.Add(new AccentSpec { Start = s.Start, End = Math.Min(s.End, plan.Duration), Layer = "style:" + style, Section = s });
            }
            foreach (var kv in strong)
            {
                var k = kv.Value;
                spec.Accents.Add(new AccentSpec { Start = k.Start, End = Math.Min(k.End, plan.Duration), Layer = "" });
            }
            if (spec.Accents.Count > MaxAccents) plan.Errors.Add("アクセント範囲が多すぎます（" + spec.Accents.Count + " 件 / 上限 " + MaxAccents + "）。区間や強調行を減らしてください。");
            foreach (var a in spec.Accents)
                if (!(a.Start >= 0) || !(a.End > a.Start)) plan.Errors.Add("アクセント範囲が不正です（" + Sec(a.Start) + "〜" + Sec(a.End) + "）。");
        }

        // ---------- particle fusion ----------

        static List<LyricParticleLayer> Look(string id)
        {
            switch (id)
            {
                case "appearDust": return LyricParticlePresets.AppearDust();
                case "scatterSparks": return LyricParticlePresets.ScatterSparks();
                default: return LyricParticlePresets.RebuildGlow();
            }
        }

        static LyricParticleBudgetPreset Budget(string id)
        {
            return id == "light" ? LyricParticleBudgetPreset.Light : id == "balanced" ? LyricParticleBudgetPreset.Balanced : LyricParticleBudgetPreset.Full;
        }

        // The single mutation routine, used on a clone for planning and on the real settings when applying.
        internal static void ApplyFusion(LyricParticleFusionSettings s, FusionSpec spec, List<string> warnings)
        {
            var f = spec.Fusion;
            foreach (string id in f.EnsureLooks)
                foreach (var layer in Look(id))
                    if (!s.layers.Any(l => l != null && l.name == layer.name)) s.layers.Add(layer);
            if (f.Budget != null) LyricParticleBudgets.Apply(s, Budget(f.Budget));
            foreach (var t in f.Layers)
            {
                var targets = s.layers.Where(l => l != null && (int)l.style == t.Style).ToList();
                if (targets.Count == 0 && warnings != null) warnings.Add("Particle Fusion: スタイル「" + LyricMoodSchema.StyleIds[t.Style] + "」のレイヤーがないため、その調整は適用されません。");
                foreach (var l in targets)
                {
                    if (t.Color != null) l.color = new Color(t.Color[0], t.Color[1], t.Color[2], t.Color[3]);
                    if (t.HasBrightness) l.brightness = t.Brightness;
                    if (t.HasSize) l.size = t.Size;
                    if (t.HasLifetime) l.lifetime = t.Lifetime;
                    if (t.HasSpeed) l.speed = t.Speed;
                    if (t.HasCount) l.count = t.Count;
                }
            }
            foreach (var a in spec.Accents)
            {
                if (a.Layer.StartsWith("style:", StringComparison.Ordinal))
                {
                    int style = int.Parse(a.Layer.Substring(6), CultureInfo.InvariantCulture);
                    var layers = s.layers.Where(l => l != null && (int)l.style == style).ToList();
                    if (layers.Count == 0 && warnings != null) warnings.Add("Particle Fusion: アクセント " + Sec(a.Start) + "〜" + Sec(a.End) + " のスタイル「" + LyricMoodSchema.StyleIds[style] + "」のレイヤーがないため、そのアクセントは追加されません。");
                    foreach (var l in layers) AddAccent(s, a.Start, a.End, l.name);
                }
                else AddAccent(s, a.Start, a.End, a.Layer);
            }
        }

        static void AddAccent(LyricParticleFusionSettings s, float start, float end, string layer)
        {
            if (s.accents.Any(x => x != null && x.start == start && x.end == end && (x.layer ?? "") == layer)) return;
            LyricParticleBudgets.AddAccent(s, start, end, layer);
        }

        static void BuildFusionPlan(MoodPlan plan, LyricParticleFusionSettings settings, FusionSpec spec)
        {
            bool wantsFusion = !spec.Fusion.IsEmpty || spec.Accents.Count > 0;
            if (!wantsFusion) return;
            if (settings == null)
            {
                plan.Warnings.Add("Particle Fusion設定が未指定のため、粒子の提案（プリセット・アクセント）は表示のみで適用されません。");
                spec.Fusion = new MoodFusion(); spec.Accents.Clear();
                return;
            }
            LyricParticleFusionSettings clone = null;
            try
            {
                clone = settings.Clone();
                var warnings = new List<string>();
                ApplyFusion(clone, spec, warnings);
                plan.Warnings.AddRange(warnings.Distinct());
                var problems = clone.Validate();
                foreach (string p in problems) plan.Errors.Add("Particle Fusion設定: " + p);
                var before = Snapshot(settings); var after = Snapshot(clone);
                CollectChanges(plan, before, after, spec);
                foreach (var row in plan.Sections)
                    if (row.Accent)
                        foreach (var a in spec.Accents)
                            if (a.Section == row.Section)
                            {
                                if (a.Layer == "") { if (!row.AccentLayers.Contains("全レイヤー")) row.AccentLayers.Add("全レイヤー"); }
                                else foreach (var l in clone.layers.Where(l => l != null && a.Layer == "style:" + (int)l.style)) if (!row.AccentLayers.Contains(l.name)) row.AccentLayers.Add(l.name);
                            }
                if (spec.Fusion.Budget == "full" && plan.Sections.Any(r => r.Section.IsCalm && r.Motion != "none"))
                    plan.Warnings.Add("Particle Fusion: Fullでは静かな区間でも全イベントの粒子が出ます。静かな区間の粒子を抑えるには Balanced / Light を選んでください。");
            }
            catch (Exception ex) { plan.Errors.Add("Particle Fusion内部エラー: " + ex.Message); }
            finally { if (clone != null) UnityEngine.Object.DestroyImmediate(clone); }
        }

        // ---------- snapshot diff of the settings asset ----------

        static string N(float x) { return x.ToString("0.######", CultureInfo.InvariantCulture); }

        static string Fmt(object v)
        {
            if (v is float) return N((float)v);
            if (v is Color) { var c = (Color)v; return "[" + N(c.r) + ", " + N(c.g) + ", " + N(c.b) + ", " + N(c.a) + "]"; }
            if (v is bool) return (bool)v ? "true" : "false";
            return Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        static void Fields(object o, string prefix, Dictionary<string, string> map, params string[] skip)
        {
            foreach (var f in o.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                if (f.FieldType.IsGenericType || Array.IndexOf(skip, f.Name) >= 0) continue;
                map[prefix + f.Name] = Fmt(f.GetValue(o));
            }
        }

        // Keys: "G|field" (settings), "L|name#n|field" (layer), "T|layer" (thinning), "A|start|end|layer" (accent).
        static Dictionary<string, string> Snapshot(LyricParticleFusionSettings s)
        {
            var map = new Dictionary<string, string>();
            Fields(s, "G|", map, "name", "hideFlags", "destroyed");
            var occurrence = new Dictionary<string, int>();
            foreach (var l in s.layers)
            {
                if (l == null) continue;
                int n; occurrence.TryGetValue(l.name, out n); occurrence[l.name] = n + 1;
                string key = l.name + "#" + n;
                map["L|" + key + "|(存在)"] = "あり";
                Fields(l, "L|" + key + "|", map);
            }
            foreach (var t in s.thinning)
                if (t != null) map["T|" + t.layer] = "keepEvery=" + t.keepEvery + ", minSpacing=" + N(t.minSpacing) + ", maxPerLine=" + t.maxPerLine + ", countScale=" + N(t.countScale);
            foreach (var a in s.accents)
                if (a != null) map["A|" + N(a.start) + "|" + N(a.end) + "|" + (a.layer ?? "")] = "あり";
            return map;
        }

        static void CollectChanges(MoodPlan plan, Dictionary<string, string> before, Dictionary<string, string> after, FusionSpec spec)
        {
            var f = spec.Fusion;
            var keys = before.Keys.Union(after.Keys).OrderBy(k => k, StringComparer.Ordinal).ToList();
            var addedLayers = new HashSet<string>(after.Keys.Where(k => k.StartsWith("L|", StringComparison.Ordinal) && k.EndsWith("|(存在)", StringComparison.Ordinal) && !before.ContainsKey(k)).Select(k => k.Split('|')[1]));
            foreach (string key in keys)
            {
                string b, a; before.TryGetValue(key, out b); after.TryGetValue(key, out a);
                if (b == a) continue;
                string[] p = key.Split('|');
                string scope, field, from = b ?? "なし", to = a ?? "なし"; bool allowed;
                if (p[0] == "G")
                {
                    allowed = f.Budget != null && (p[1] == "budgetPreset" || p[1] == "grouping" || p[1] == "mergeIdleGap");
                    scope = "Particle Fusion › 全体"; field = p[1];
                }
                else if (p[0] == "T")
                {
                    allowed = f.Budget != null;
                    scope = "Particle Fusion › 間引き「" + p[1] + "」"; field = "設定";
                }
                else if (p[0] == "A")
                {
                    allowed = spec.Accents.Count > 0 && b == null;
                    scope = "Particle Fusion › アクセント範囲"; field = "追加";
                    from = "—"; to = p[1] + "〜" + p[2] + "秒 / " + (p[3].Length == 0 ? "全レイヤー" : "レイヤー「" + p[3] + "」");
                }
                else
                {
                    string layer = p[1].Substring(0, p[1].LastIndexOf('#'));
                    bool added = addedLayers.Contains(p[1]);
                    scope = "Particle Fusion › レイヤー「" + layer + "」"; field = p[2];
                    allowed = added || (b != null && a != null && IsTuned(p[2], f));
                    if (added && p[2] == "(存在)") { field = "(追加)"; from = "—"; to = "ルック「" + layer + "」を追加"; }
                    else if (added) continue; // the added layer is one change row
                }
                if (!allowed) { plan.Errors.Add("整合性エラー: 指定されていない設定「" + key.Replace('|', ' ') + "」が変わります。適用を中止しました。"); continue; }
                plan.FusionChanges.Add(new DirectionChange { Scope = scope, Field = field, Before = from, After = to });
            }
        }

        static bool IsTuned(string field, MoodFusion f)
        {
            foreach (var t in f.Layers)
            {
                if (field == "color" && t.Color != null) return true;
                if (field == "brightness" && t.HasBrightness) return true;
                if (field == "size" && t.HasSize) return true;
                if (field == "lifetime" && t.HasLifetime) return true;
                if (field == "speed" && t.HasSpeed) return true;
                if (field == "count" && t.HasCount) return true;
            }
            return false;
        }

        // ---------- display / suggestions ----------

        static void AddReadouts(MoodPlan plan, IList<MoodTarget> targets, MoodDoc doc)
        {
            var it = doc.Interpretation;
            Action<string, string> add = delegate (string label, string value) { if (!string.IsNullOrEmpty(value)) plan.InterpretationLines.Add(label + ": " + value); };
            add("全体の雰囲気", it.Overall); add("ジャンル・質感", string.Join(" / ", new[] { it.Genre, it.Texture }.Where(x => !string.IsNullOrEmpty(x)).ToArray()));
            add("テーマ", it.Theme); add("物語", it.Story);
            if (it.HasIntensity) add("感情の強さ（AI推定）", N(it.Intensity));
            if (it.HasConfidence) add("AIの確信度（自己申告）", N(it.Confidence));
            if (it.Wishes.Count > 0) add("演出の希望", string.Join(" / ", it.Wishes.ToArray()));
            if (it.Avoid.Count > 0) add("避けたい表現", string.Join(" / ", it.Avoid.ToArray()));
            if (!string.IsNullOrEmpty(doc.Source.Name)) plan.FactLines.Add("分析元（申告）: " + doc.Source.Name + "（" + doc.Source.Kind + "）。内容の正確さは確認できません");

            // "avoid" words that match a known id are checked against what this plan actually uses.
            var used = new HashSet<string>(plan.Sections.Select(r => r.Motion.ToLowerInvariant()));
            foreach (var s in doc.Fusion.Layers) used.Add(LyricMoodSchema.StyleIds[s.Style]);
            foreach (string a in it.Avoid)
                if (used.Contains(a.Trim().ToLowerInvariant())) plan.Warnings.Add("避けたい表現「" + a + "」に挙げられた演出が、このプランで使われています。");

            double screenTotal = 0; int screenCount = 0;
            foreach (var s in doc.Suggestions)
            {
                if (it.Avoid.Any(a => string.Equals(a.Trim(), s.Effect, StringComparison.OrdinalIgnoreCase)))
                    plan.Warnings.Add("避けたい表現「" + s.Effect + "」が提案に含まれています（提案は適用されません）。");
                var u = new MoodUnapplied { Effect = s.Effect, Note = s.Note, HasRange = s.HasRange, Start = s.Start, End = s.End };
                if (Array.IndexOf(LyricMoodSchema.ScreenEffectIds, s.Effect) >= 0)
                {
                    u.Status = "特殊演出（未実装・適用されません）"; screenCount++;
                    screenTotal += s.HasRange ? s.End - s.Start : 0;
                }
                else if (Array.IndexOf(LyricMoodSchema.FutureEffectIds, s.Effect) >= 0) u.Status = "将来の演出（未実装・適用されません）";
                else u.Status = "未対応のID（適用されません）";
                plan.Unapplied.Add(u);
            }
            if (screenCount > 2 || (plan.Duration > 0 && screenTotal / plan.Duration > .1))
                plan.Warnings.Add("視界ジャック・暗転・マスクなどの特殊演出の提案が多すぎます（" + screenCount + " 件）。このツールの主役は空間リリックと粒子です。控えめにしてください（いずれも適用されません）。");
        }
    }
}
