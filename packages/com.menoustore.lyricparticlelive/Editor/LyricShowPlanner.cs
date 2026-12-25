using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace LyricParticleLive
{
    // AI Director V2 (Phase 1), Unity-independent half 2/3: turns a parsed show document into PLANNED values for the existing settings.
    // Nothing is applied: the planner reads the target assets, builds merged clones (current values + only what the AI specified), runs the existing
    // Validate()/Plan() of each feature on the clones, and lists every difference. A later phase applies the clones in one step with Undo; this phase
    // never mutates a target (the tests compare the targets before and after).
    public sealed class ShowTargets
    {
        public LyricPerformance Performance;
        public LyricTypographySettings Typography;       // null = the planned typography starts from the default (a new asset will be needed)
        public LyricVisualSettings Visual;               // null = likewise
        public LyricParticleFusionSettings Fusion;       // required when the document has a particles section
        public LyricSpatialFxSettings Spatial;           // null = likewise
        // Phase 2 (all optional; used by LyricShowCompose):
        public HashSet<int> SelectedTracks;              // null = every track. Items for other tracks are skipped with a warning, never applied
        public Dictionary<LyricSong, DirectionDoc> BaseDirections;   // direction/1 documents applied BEFORE the show's own (mood/1); the explicit ones are merged on top
        public LyricParticleFusionSettings OriginalFusion;           // Fusion above already contains the mood/1 changes; differences are listed against this
        public ShowGuard Guard;                                      // 3.0: line locks / limited re-proposal (LyricShowGuard). null or inactive = no restriction
    }

    public sealed class ShowChange
    {
        public string Area, Scope, Field, Before, After;     // Area: direction | typography | visual | particles | spatialFx
        public string Source = "explicit";                   // Phase 2: explicit (show/1) | mood (mood/1 only) | override (show/1 replaced a mood/1 value)
    }

    public sealed class ShowDirectionPlan { public int Track; public string Label; public LyricSong Song; public DirectionPlan Plan; }

    public sealed class ShowPlan
    {
        public ShowDoc Doc;
        public readonly List<string> Errors = new List<string>(), Warnings = new List<string>();
        public readonly List<ShowChange> Changes = new List<ShowChange>();
        public readonly List<ShowDirectionPlan> Directions = new List<ShowDirectionPlan>();
        public readonly Dictionary<LyricSong, DirectionDoc> MergedDirections = new Dictionary<LyricSong, DirectionDoc>();   // the document each song is applied with (mood/1 first, show/1 on top)
        public LyricTypographySettings Typography;       // planned values (a clone; the target is untouched). null when the document has no typography section
        public LyricVisualSettings Visual;
        public LyricParticleFusionSettings Fusion;
        public List<LyricSpatialFxEvent> SpatialEvents;  // the whole event list after applying
        public MoodDoc Mood;                             // parsed and kept; composing it with the explicit blocks is a later phase
        public bool CanApply { get { return Errors.Count == 0 && Changes.Count > 0; } }
        public int Count(string area) { return Changes.Count(c => c.Area == area); }
    }

    public static class LyricShowPlanner
    {
        public const string SpatialKeyPrefix = "show:";
        const float Eps = 1e-4f;

        sealed class TrackRef { public int Index, PlanIndex; public LyricTrack Track; }

        public static ShowPlan Plan(ShowTargets t, ShowDoc doc)
        {
            var plan = new ShowPlan { Doc = doc };
            if (doc == null) { plan.Errors.Add("検証済みの統合演出JSONがありません。"); return plan; }
            if (t == null || t.Performance == null) { plan.Errors.Add("LyricPerformance（曲・トラック構成）を指定してください。"); return plan; }
            foreach (string e in t.Performance.Validate()) plan.Errors.Add("LyricPerformance: " + e);
            if (plan.Errors.Count > 0) return plan;
            plan.Mood = doc.Mood;
            foreach (string w in doc.MoodWarnings) plan.Warnings.Add(w);

            var tracks = new Dictionary<int, TrackRef>();
            int planIndex = 0;
            for (int i = 0; i < t.Performance.tracks.Count; i++)
            {
                var tr = t.Performance.tracks[i];
                if (tr == null || !tr.song) continue;
                tracks[i] = new TrackRef { Index = i, Track = tr, PlanIndex = tr.enabled ? planIndex : -1 };
                if (tr.enabled) planIndex++;
            }
            float duration = t.Performance.Duration;

            mask = t.SelectedTracks;
            try
            {
                PlanDirections(plan, t, doc, tracks);
                if (doc.HasTypography) PlanTypography(plan, t, doc, tracks);
                if (doc.HasVisual) PlanVisual(plan, t, doc, tracks);
                if (doc.HasParticles) PlanParticles(plan, t, doc, tracks, duration);
                if (doc.HasSpatial) PlanSpatial(plan, t, doc, tracks, duration);
            }
            catch (Exception ex) { plan.Errors.Add("内部エラー: " + ex.Message); }
            finally { mask = null; }
            if (plan.Errors.Count > 0) plan.Changes.Clear();
            return plan;
        }

        // ---------- shared checks ----------
        static string TrackLabel(TrackRef r) { return "トラック" + r.Index + "「" + r.Track.name + "」"; }
        static string Preview(string s) { s = s ?? ""; return s.Length > 12 ? s.Substring(0, 12) + "…" : s; }

        [ThreadStatic] static HashSet<int> mask;

        static TrackRef Track(ShowPlan plan, Dictionary<int, TrackRef> tracks, int index, string path)
        {
            TrackRef r;
            if (!tracks.TryGetValue(index, out r)) { plan.Errors.Add(path + ": トラック " + index + " は存在しないか、LyricSongがありません（有効なトラック: " + (tracks.Count == 0 ? "なし" : string.Join(", ", tracks.Keys.Select(k => k.ToString()).ToArray())) + "）。"); return null; }
            if (mask != null && !mask.Contains(index)) { plan.Warnings.Add(path + ": " + TrackLabel(r) + " は適用対象に選ばれていないため、この指定は適用しません。"); return null; }
            if (!r.Track.enabled) plan.Warnings.Add(path + ": " + TrackLabel(r) + " は無効です。設定は保存されますが出力されません。");
            return r;
        }

        // The track's line, matched by index AND exact lyric text. Returns null (with an error) otherwise.
        static LyricLine Line(ShowPlan plan, Dictionary<int, TrackRef> tracks, int track, int line, string text, string path, out TrackRef r)
        {
            r = Track(plan, tracks, track, path);
            if (r == null) return null;
            var lines = r.Track.song.lines;
            if (line < 0 || line >= lines.Count) { plan.Errors.Add(path + ": " + TrackLabel(r) + " には行 index 0〜" + (lines.Count - 1) + " しかありません（" + line + "）。"); return null; }
            var l = lines[line];
            if (text != null && !string.Equals(l.text ?? "", text, StringComparison.Ordinal))
            { plan.Errors.Add(path + ": 歌詞が一致しません。現在「" + Preview(l.text) + "」/ JSON「" + Preview(text) + "」"); return null; }
            return l;
        }

        static bool CharOk(ShowPlan plan, LyricLine line, int index, string ch, string path)
        {
            string text = line.text ?? "";
            if (index >= text.Length) { plan.Errors.Add(path + ": 文字 index " + index + " は範囲外です（0〜" + (text.Length - 1) + "）。"); return false; }
            if (text[index].ToString() != ch) { plan.Errors.Add(path + ": 文字が一致しません。現在「" + text[index] + "」/ JSON「" + ch + "」"); return false; }
            return true;
        }

        // ---------- formatting / diff ----------
        static string F(float v) { return v.ToString("0.###", CultureInfo.InvariantCulture); }

        internal static string Format(object v)
        {
            if (v == null) return "—";
            if (v is float) return F((float)v);
            if (v is bool) return (bool)v ? "true" : "false";
            if (v is Vector3) { var p = (Vector3)v; return "(" + F(p.x) + ", " + F(p.y) + ", " + F(p.z) + ")"; }
            if (v is Color) { var c = (Color)v; return "(" + F(c.r) + ", " + F(c.g) + ", " + F(c.b) + ", " + F(c.a) + ")"; }
            if (v is UnityEngine.Object) return ((UnityEngine.Object)v).name;
            return Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        static void DiffFields(ShowPlan plan, string area, string scope, object before, object after)
        {
            foreach (var f in after.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                if (typeof(IList).IsAssignableFrom(f.FieldType) || f.FieldType.IsClass && f.FieldType != typeof(string) && !typeof(UnityEngine.Object).IsAssignableFrom(f.FieldType)) continue;
                string a = Format(f.GetValue(before)), b = Format(f.GetValue(after));
                if (a != b) plan.Changes.Add(new ShowChange { Area = area, Scope = scope, Field = f.Name, Before = a, After = b });
            }
        }

        // ---------- applying one op to a settings object ----------
        static void Set(object target, string field, ShowOp op)
        {
            var fi = target.GetType().GetField(field);
            if (fi == null) throw new InvalidOperationException(target.GetType().Name + " に項目 " + field + " がありません。");
            var type = fi.FieldType; object value;
            if (type == typeof(float)) value = op.Numbers[0];
            else if (type == typeof(int)) value = (int)op.Numbers[0];
            else if (type == typeof(bool)) value = op.Bool;
            else if (type == typeof(Vector3)) value = new Vector3(op.Numbers[0], op.Numbers[1], op.Numbers[2]);
            else if (type == typeof(Color)) value = new Color(op.Numbers[0], op.Numbers[1], op.Numbers[2], op.Numbers[3]);
            else if (type.IsEnum) value = Enum.ToObject(type, op.EnumIndex);
            else throw new InvalidOperationException("未対応の型: " + type.Name);
            fi.SetValue(target, value);
        }

        // `over` on top of `under`: per field the later value wins, everything else of both is kept (applying them one after the other gives the same result).
        public static DirectionDoc MergeDirection(DirectionDoc under, DirectionDoc over)
        {
            var d = new DirectionDoc { Notes = over.Notes ?? under.Notes, InfoLineCount = over.InfoLineCount >= 0 ? over.InfoLineCount : under.InfoLineCount };
            d.Common = MergeOps(under.Common, over.Common);
            var lines = new Dictionary<int, DirectionLine>();
            foreach (var src in new[] { under, over })
                foreach (var l in src.Lines)
                {
                    DirectionLine m;
                    if (!lines.TryGetValue(l.Index, out m)) { m = new DirectionLine { Index = l.Index, Text = l.Text }; lines[l.Index] = m; d.Lines.Add(m); }
                    m.Ops = MergeOps(m.Ops, l.Ops);
                    foreach (var c in l.Chars)
                    {
                        var mc = m.Chars.FirstOrDefault(x => x.Index == c.Index);
                        if (mc == null) { mc = new DirectionChar { Index = c.Index, Char = c.Char }; m.Chars.Add(mc); }
                        mc.Ops = MergeOps(mc.Ops, c.Ops);
                    }
                }
            return d;
        }

        static List<DirectionOp> MergeOps(List<DirectionOp> under, List<DirectionOp> over)
        {
            var result = new List<DirectionOp>();
            foreach (var o in under) if (!over.Any(x => x.Field.Name == o.Field.Name)) result.Add(o);
            result.AddRange(over);
            return result;
        }

        // ---------- direction/1 per track ----------
        static void PlanDirections(ShowPlan plan, ShowTargets t, ShowDoc doc, Dictionary<int, TrackRef> tracks)
        {
            var songs = new Dictionary<LyricSong, int>();
            for (int n = 0; n < doc.Tracks.Count; n++)
            {
                var b = doc.Tracks[n]; string path = "tracks[" + n + "]";
                var r = Track(plan, tracks, b.Track, path);
                if (r == null) continue;
                if (b.Name != null && b.Name != r.Track.name) { plan.Errors.Add(path + ".name: トラック名が一致しません。現在「" + r.Track.name + "」/ JSON「" + b.Name + "」"); continue; }
                int other;
                if (songs.TryGetValue(r.Track.song, out other)) { plan.Errors.Add(path + ": トラック " + other + " と同じLyricSongです。演出は曲に保存されるため、別々には指定できません。"); continue; }
                songs[r.Track.song] = b.Track;
                DirectionDoc baseDoc = null;
                if (t.BaseDirections != null) t.BaseDirections.TryGetValue(r.Track.song, out baseDoc);
                var dp = LyricDirectionPlanner.Plan(r.Track.song, baseDoc == null ? b.Direction : MergeDirection(baseDoc, b.Direction));
                plan.MergedDirections[r.Track.song] = dp.Doc;
                foreach (string e in dp.Errors) plan.Errors.Add(path + ".direction: " + e);
                foreach (string w in dp.Warnings) plan.Warnings.Add(path + ".direction: " + w);
                plan.Directions.Add(new ShowDirectionPlan { Track = b.Track, Label = TrackLabel(r), Song = r.Track.song, Plan = dp });
                foreach (var c in dp.Changes) plan.Changes.Add(new ShowChange { Area = "direction", Scope = TrackLabel(r) + " " + c.Scope, Field = c.Field, Before = c.Before, After = c.After });
            }
        }

        // ---------- D3A typography ----------
        static void PlanTypography(ShowPlan plan, ShowTargets t, ShowDoc doc, Dictionary<int, TrackRef> tracks)
        {
            var baseS = t.Typography;
            var s = baseS != null ? baseS.Clone() : ScriptableObject.CreateInstance<LyricTypographySettings>();
            if (baseS == null) { s.name = "TypographySettings"; s.performance = t.Performance; plan.Warnings.Add("typography: Typography設定が未指定です。適用時に新規作成が必要です（現在値は既定として比較します）。"); }
            plan.Typography = s;
            var orig = baseS ?? s.Clone();
            var stageBefore = orig.stage;
            foreach (var op in doc.Stage) Set(s.stage, op.Name, op);
            DiffFields(plan, "typography", "ステージ", stageBefore, s.stage);

            for (int n = 0; n < doc.TypographyLines.Count; n++)
            {
                var e = doc.TypographyLines[n]; string path = "typography.lines[" + n + "]";
                TrackRef r; var line = Line(plan, tracks, e.Track, e.Line, e.Text, path, out r);
                if (line == null) continue;
                var cur = s.Find(e.Track, e.Line);
                var before = cur != null ? cur.Copy() : new LyricLineLayout { trackIndex = e.Track, lineIndex = e.Line };
                if (cur == null) { cur = new LyricLineLayout { trackIndex = e.Track, lineIndex = e.Line }; s.lines.Add(cur); }
                foreach (var op in e.Ops)
                {
                    switch (op.Name)
                    {
                        case "scaleAbsolute": cur.scaleOverride = op.Bool; break;
                        case "position": cur.positionOverride = true; Set(cur, "position", op); break;
                        case "rotation": cur.rotationOverride = true; Set(cur, "rotation", op); break;
                        case "charSpacing": cur.spacingOverride = true; cur.charSpacing = op.Number; break;
                        default: Set(cur, op.Name, op); break;
                    }
                }
                string scope = TrackLabel(r) + " 行" + e.Line + "「" + Preview(line.text) + "」";
                foreach (var ch in e.Chars)
                {
                    string cp = path + ".emphasis[" + ch.Index + "]";
                    if (!CharOk(plan, line, ch.Index, ch.Char, cp)) continue;
                    var em = cur.emphasis.FirstOrDefault(x => x != null && x.index == ch.Index);
                    float was = em != null ? em.scale : 1;
                    if (em == null) { em = new LyricCharEmphasis { index = ch.Index }; cur.emphasis.Add(em); }
                    var sc = ch.Ops.Get("scale"); if (sc != null) em.scale = sc.Number;
                    if (Math.Abs(was - em.scale) > Eps) plan.Changes.Add(new ShowChange { Area = "typography", Scope = scope + " 文字" + ch.Index + "「" + ch.Char + "」", Field = "emphasis.scale", Before = F(was), After = F(em.scale) });
                    if (em.scale > LyricTypographyParams.SoftEmphasis) plan.Warnings.Add(cp + ": 拡大率 " + F(em.scale) + " は大きめです（" + LyricTypographyParams.SoftEmphasis + "超）。");
                }
                if (e.Echo != null)
                {
                    // replaces the line's copies; an omitted field keeps the quiet default of that slot. [] = remove (off, no copies).
                    cur.echoes = new List<LyricEchoCopy>();
                    for (int k = 0; k < e.Echo.Count; k++)
                    {
                        var copy = LyricEchoCopy.Default(k);
                        foreach (var op in e.Echo[k]) Set(copy, op.Name, op);
                        cur.echoes.Add(copy);
                    }
                    cur.echoEnabled = cur.echoes.Count > 0;
                    if (before.EchoText != cur.EchoText) plan.Changes.Add(new ShowChange { Area = "typography", Scope = scope, Field = "echo", Before = before.EchoText, After = cur.EchoText });
                }
                DiffFields(plan, "typography", scope, before, cur);
            }
            foreach (string e in s.Validate()) plan.Errors.Add("typography: " + e);
        }

        // ---------- D3B visual / HDR ----------
        static void PlanVisual(ShowPlan plan, ShowTargets t, ShowDoc doc, Dictionary<int, TrackRef> tracks)
        {
            var baseS = t.Visual;
            var s = baseS != null ? baseS.Clone() : ScriptableObject.CreateInstance<LyricVisualSettings>();
            if (baseS == null) { s.name = "VisualSettings"; s.performance = t.Performance; s.typography = t.Typography; plan.Warnings.Add("visual: Visual設定が未指定です。適用時に新規作成が必要です（現在値は既定として比較します）。"); }
            plan.Visual = s;

            for (int n = 0; n < doc.VisualLines.Count; n++)
            {
                var e = doc.VisualLines[n]; string path = "visual.lines[" + n + "]";
                TrackRef r; var line = Line(plan, tracks, e.Track, e.Line, e.Text, path, out r);
                if (line == null) continue;
                var cur = s.Find(e.Track, e.Line);
                var before = cur != null ? cur.Copy() : LyricVisualSettings.NewLine(e.Track, e.Line);
                if (cur == null) { cur = LyricVisualSettings.NewLine(e.Track, e.Line); s.lines.Add(cur); }
                foreach (var op in e.Ops)
                {
                    switch (op.Name)
                    {
                        case "color": cur.hasColor = true; Set(cur, "color", op); break;
                        case "outlineColor": cur.hasOutlineColor = true; Set(cur, "outlineColor", op); break;
                        default: Set(cur, op.Name, op); break;
                    }
                }
                string scope = TrackLabel(r) + " 行" + e.Line + "「" + Preview(line.text) + "」";
                foreach (var ch in e.Chars)
                {
                    string cp = path + ".characters[" + ch.Index + "]";
                    if (!CharOk(plan, line, ch.Index, ch.Char, cp)) continue;
                    var cv = cur.chars.FirstOrDefault(x => x != null && x.index == ch.Index);
                    var was = cv != null ? cv.Copy() : new LyricCharVisual { index = ch.Index };
                    if (cv == null) { cv = new LyricCharVisual { index = ch.Index }; cur.chars.Add(cv); }
                    foreach (var op in ch.Ops)
                    {
                        if (op.Name == "color") { cv.hasColor = true; Set(cv, "color", op); }
                        else if (op.Name == "style") { cv.hasStyle = true; Set(cv, "style", op); }
                        else Set(cv, op.Name, op);
                    }
                    DiffFields(plan, "visual", scope + " 文字" + ch.Index + "「" + ch.Char + "」", was, cv);
                }
                DiffFields(plan, "visual", scope, before, cur);
            }
            foreach (string e in s.Validate()) plan.Errors.Add("visual: " + e);
        }

        // ---------- Particle Fusion ----------
        static void PlanParticles(ShowPlan plan, ShowTargets t, ShowDoc doc, Dictionary<int, TrackRef> tracks, float duration)
        {
            var p = doc.Particles;
            if (t.Fusion == null) { plan.Errors.Add("particles: Particle Fusion設定を指定してください（レイヤー名の照合に必要です）。"); return; }
            var orig = t.Fusion;
            var s = orig.Clone();
            plan.Fusion = s;

            if (p.InkDensity >= 0)
            {
                plan.Warnings.Add("particles.inkDensity: 現在のレイヤーを Ink Live レイヤー（" + LyricShowFields.DensityIds[p.InkDensity] + "）に置き換えます。以降の layers の指定は置き換え後のレイヤーに対して適用します。");
                LyricParticleHdrPresets.ApplyInkDensity(s, (LyricParticleHdrPresets.Density)p.InkDensity);
            }
            foreach (string look in p.EnsureLooks)
            {
                var layers = look == "appearDust" ? LyricParticlePresets.AppearDust() : look == "scatterSparks" ? LyricParticlePresets.ScatterSparks() : LyricParticlePresets.RebuildGlow();
                foreach (var l in layers) if (!s.layers.Any(x => x != null && x.name == l.name)) s.layers.Add(l);
            }
            if (p.Budget != null) LyricParticleBudgets.Apply(s, p.Budget == "light" ? LyricParticleBudgetPreset.Light : p.Budget == "balanced" ? LyricParticleBudgetPreset.Balanced : LyricParticleBudgetPreset.Full);

            for (int n = 0; n < p.Layers.Count; n++)
            {
                var tune = p.Layers[n]; string path = "particles.layers[" + n + "]";
                var layer = s.layers.FirstOrDefault(l => l != null && l.name == tune.Layer);
                if (layer == null) { plan.Errors.Add(path + ".layer: レイヤー「" + tune.Layer + "」がありません。使用可能: " + string.Join(", ", s.layers.Where(l => l != null).Select(l => l.name).ToArray())); continue; }
                foreach (var op in tune.Ops)
                {
                    if (op.Name == "track")
                    {
                        int show = (int)op.Number;
                        if (show < 0) { layer.track = -1; continue; }
                        TrackRef r = Track(plan, tracks, show, path + ".track");
                        if (r == null) continue;
                        if (r.PlanIndex < 0) { plan.Errors.Add(path + ".track: " + TrackLabel(r) + " は無効なトラックのため、粒子の対象にできません。"); continue; }
                        layer.track = r.PlanIndex;
                    }
                    else Set(layer, op.Name, op);
                }
                if (layer.colorMode == LyricParticleColorMode.FollowLyric && tune.Ops.Has("color"))
                    plan.Warnings.Add(path + ": レイヤー「" + layer.name + "」は followLyric のため、color は使われません（粒子の色は元の歌詞文字の色になります）。");
                if (layer.inkPerGlyph && layer.shape != LyricParticleShape.InkMesh && tune.Ops.Has("inkPerGlyph"))
                    plan.Warnings.Add(path + ": inkPerGlyph は InkMesh 形状でのみ有効です。レイヤー「" + layer.name + "」では発生位置は変わりません。");
            }
            foreach (var a in p.Accents)
            {
                string path = "particles.accents[" + F(a.Start) + "〜" + F(a.End) + "]";
                if (!string.IsNullOrEmpty(a.Layer) && !s.layers.Any(l => l != null && l.name == a.Layer)) { plan.Errors.Add(path + ".layer: レイヤー「" + a.Layer + "」がありません。"); continue; }
                if (duration > 0 && a.Start >= duration) { plan.Errors.Add(path + ": 開始が曲の長さ（" + F(duration) + "秒）以降です。"); continue; }
                if (duration > 0 && a.End > duration + .001f) plan.Warnings.Add(path + ": 終了が曲の長さ（" + F(duration) + "秒）を超えています。");
                var same = s.accents.FirstOrDefault(x => x != null && Math.Abs(x.start - a.Start) < Eps && Math.Abs(x.end - a.End) < Eps && (x.layer ?? "") == (a.Layer ?? ""));
                if (same == null) same = LyricParticleBudgets.AddAccent(s, a.Start, a.End, a.Layer);
                same.hdrBoost = a.HdrBoost;
            }
            foreach (string e in s.Validate()) plan.Errors.Add("particles: " + e);

            // differences
            if (t.OriginalFusion != null) orig = t.OriginalFusion;
            DiffFields(plan, "particles", "全体", orig, s);
            foreach (var l in s.layers)
            {
                if (l == null) continue;
                var was = orig.layers.FirstOrDefault(x => x != null && x.name == l.name);
                if (was == null) plan.Changes.Add(new ShowChange { Area = "particles", Scope = "レイヤー「" + l.name + "」", Field = "（追加）", Before = "—", After = "style " + l.style + " / count " + l.count });
                else DiffFields(plan, "particles", "レイヤー「" + l.name + "」", was, l);
            }
            foreach (var l in orig.layers)
                if (l != null && !s.layers.Any(x => x != null && x.name == l.name)) plan.Changes.Add(new ShowChange { Area = "particles", Scope = "レイヤー「" + l.name + "」", Field = "（削除）", Before = "style " + l.style + " / count " + l.count, After = "—" });
            foreach (var a in s.accents)
            {
                if (a == null) continue;
                var was = orig.accents.FirstOrDefault(x => x != null && Math.Abs(x.start - a.start) < Eps && Math.Abs(x.end - a.end) < Eps && (x.layer ?? "") == (a.layer ?? ""));
                string scope = "アクセント " + F(a.start) + "〜" + F(a.end) + "秒" + (string.IsNullOrEmpty(a.layer) ? "（全レイヤー）" : "「" + a.layer + "」");
                if (was == null) plan.Changes.Add(new ShowChange { Area = "particles", Scope = scope, Field = "（追加）", Before = "—", After = "hdrBoost " + F(a.hdrBoost) });
                else if (Math.Abs(was.hdrBoost - a.hdrBoost) > Eps) plan.Changes.Add(new ShowChange { Area = "particles", Scope = scope, Field = "hdrBoost", Before = F(was.hdrBoost), After = F(a.hdrBoost) });
            }
        }

        // ---------- Spatial FX ----------
        static void PlanSpatial(ShowPlan plan, ShowTargets t, ShowDoc doc, Dictionary<int, TrackRef> tracks, float duration)
        {
            var existing = t.Spatial != null ? t.Spatial.events : new List<LyricSpatialFxEvent>();
            if (t.Spatial == null) plan.Warnings.Add("spatialFx: Spatial FX設定が未指定です。適用時に新規作成が必要です。");
            var result = new List<LyricSpatialFxEvent>();
            var fresh = new List<LyricSpatialFxEvent>();
            var keys = new HashSet<string>(); var skipped = new HashSet<string>(); var ordinals = new Dictionary<string, int>();
            for (int n = 0; n < doc.Spatial.Count; n++)
            {
                var e = doc.Spatial[n]; string path = "spatialFx.events[" + n + "]";
                var type = (LyricSpatialFxType)e.Ops.Get("effect").EnumIndex;
                var ev = LyricMoodSpatialFx.Defaults(type);   // only the fields the AI left out come from here
                var anchor = e.Ops.Get("anchor");
                ev.anchor = anchor == null ? LyricSpatialFxAnchor.Absolute : (LyricSpatialFxAnchor)anchor.EnumIndex;
                bool ok = true;
                foreach (var op in e.Ops)
                {
                    switch (op.Name)
                    {
                        case "effect": case "anchor": break;
                        case "track": ev.trackIndex = (int)op.Number; break;
                        case "line": ev.lineIndex = (int)op.Number; break;
                        default: Set(ev, op.Name, op); break;
                    }
                }
                string group = LyricSpatialFxParams.IdOf(type) + "|" + ev.anchor + "|" + ev.trackIndex + ":" + ev.lineIndex + "|" + F(ev.start);
                int ord; ordinals.TryGetValue(group, out ord); ordinals[group] = ord + 1;
                ev.aiKey = SpatialKeyPrefix + group + "|#" + ord;
                if (ev.anchor != LyricSpatialFxAnchor.Absolute)
                {
                    TrackRef r; ok = Line(plan, tracks, ev.trackIndex, ev.lineIndex, null, path, out r) != null;
                    if (!ok && mask != null && !mask.Contains(ev.trackIndex)) skipped.Add(ev.aiKey);   // not selected: an earlier event of this key stays as it is
                }
                if (!ok) continue;
                ev.label = string.IsNullOrEmpty(e.Label) ? "AI演出 " + LyricSpatialFxParams.IdOf(type) + " " + F(ev.start) + "秒" : e.Label;
                keys.Add(ev.aiKey); fresh.Add(ev);
            }
            if (plan.Errors.Count > 0) return;

            foreach (var ex in existing)
            {
                if (ex != null && !string.IsNullOrEmpty(ex.aiKey) && ex.aiKey.StartsWith(SpatialKeyPrefix, StringComparison.Ordinal))
                {
                    if (skipped.Contains(ex.aiKey)) { result.Add(ex); continue; }
                    // 3.0: an event on a locked / out-of-scope line stays exactly as it is (the guard already removed the document's entries for that line)
                    if (t.Guard != null && t.Guard.Active && ex.anchor != LyricSpatialFxAnchor.Absolute && t.Guard.Protected(ex.trackIndex, ex.lineIndex)) { result.Add(ex); continue; }
                    if (keys.Contains(ex.aiKey)) continue;   // replaced below
                    plan.Changes.Add(new ShowChange { Area = "spatialFx", Scope = "「" + ex.label + "」", Field = "（削除）", Before = LyricMoodSpatialFx.Describe(ex), After = "—" });
                    continue;                                 // an earlier show document's event that this one no longer lists
                }
                result.Add(ex);
            }
            foreach (var ev in fresh) result.Add(ev);
            // The whole resulting list must be a valid D1 plan (ranges, count limit, line references, ends inside the song).
            var check = LyricSpatialFxPlanner.Plan(result, t.Performance, t.Spatial != null ? t.Spatial.songDuration : 0);
            if (result.Count > 0)
            {
                foreach (string e in check.errors) plan.Errors.Add("spatialFx: " + e);
                foreach (string w in check.warnings) plan.Warnings.Add("spatialFx: " + w);
            }
            foreach (var ev in fresh)
            {
                var was = existing.FirstOrDefault(x => x != null && x.aiKey == ev.aiKey);
                var r = check.events.FirstOrDefault(x => x.ev == ev);
                // The times the exporter will really use (line anchors / matchLineLength resolved against the tracks), not the raw relative values.
                string resolved = r == null ? "" : " ／ 出力時刻 " + F(r.start) + "〜" + F(r.End) + "秒" + (ev.anchor == LyricSpatialFxAnchor.Absolute ? "" : "（行基準" + (ev.matchLineLength ? "・行の長さ " + F(r.duration) + "秒に合わせる" : "") + "）");
                if (was == null) plan.Changes.Add(new ShowChange { Area = "spatialFx", Scope = "「" + ev.label + "」", Field = "（追加）", Before = "—", After = LyricMoodSpatialFx.Describe(ev) + resolved });
                else
                {
                    DiffFields(plan, "spatialFx", "「" + ev.label + "」", was, ev);
                    if (r != null && ev.anchor != LyricSpatialFxAnchor.Absolute && plan.Changes.Any(c => c.Area == "spatialFx" && c.Scope == "「" + ev.label + "」"))
                        plan.Changes.Add(new ShowChange { Area = "spatialFx", Scope = "「" + ev.label + "」", Field = "（出力時刻）", Before = "—", After = F(r.start) + "〜" + F(r.End) + "秒" });
                }
            }
            plan.SpatialEvents = result;
        }
    }
}
