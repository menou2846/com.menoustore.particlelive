using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEngine;

namespace LyricParticleLive
{
    // AI Director 3.0 Phase 1, Unity-independent: line locks and "re-propose only these lines".
    //
    // A PROTECTED line is a locked line, or (while a re-proposal is limited to chosen lines) every line outside that choice.
    // Two layers keep a protected line as it is, and both run inside LyricShowCompose.Plan, so the diff, the proposal preview, the export
    // preflight and the apply all see the same already-guarded plan (the apply itself is unchanged):
    //   1. Filter: removes from the parsed show/1 document everything that addresses a protected line, and the shared settings that reach one
    //      (direction.common, typography.stage, particle layers, mood). Every removed item is listed as rejected; the rest still applies.
    //   2. Verify: builds the state the apply would produce on copies and compares, per protected line, its stored values AND the glyphs the
    //      GPU export lays out for it (LyricGpuLayout, the same path as the Prefab). Any difference refuses the whole plan. This catches
    //      what no per-item rule can see, e.g. another line's "layered" / "alternate" placement moving a locked line.
    // Locks are kept outside the Song / Performance assets (AI Director draft); a lock is (track, line) plus the lyric text it was made for.
    [Serializable]
    public sealed class LyricLineLock { public int track, line; public string text = ""; public float start; }

    public sealed class ShowGuard
    {
        public readonly HashSet<long> Locked = new HashSet<long>();
        public HashSet<long> Scope;                                        // null = the whole show may change (except locked lines)
        public bool Direction = true, Typography = true, Visual = true;    // limited re-proposal: the areas it may change
        public readonly List<string> Broken = new List<string>();          // locks that no longer match the lyrics: nothing can be planned until resolved
        public string Instruction = "", Concept = "";                      // prompt only (not part of the plan)

        public static long Key(int track, int line) { return ((long)track << 32) | (uint)line; }
        public static int TrackOf(long key) { return (int)(key >> 32); }
        public static int LineOf(long key) { return (int)(key & 0xffffffff); }
        public bool Active { get { return Locked.Count > 0 || Scope != null || Broken.Count > 0; } }
        public bool IsLocked(int track, int line) { return Locked.Contains(Key(track, line)); }
        public bool Protected(int track, int line) { long k = Key(track, line); return Locked.Contains(k) || Scope != null && !Scope.Contains(k); }
        public string Why(int track, int line) { return IsLocked(track, line) ? "ロック中の行です" : "今回の再提案の対象外の行です"; }
        internal string Kind { get { return Scope != null ? "再提案の対象外の行" : "ロック中の行"; } }

        // Part of LyricStateDigest: a plan made under other locks / another scope must be validated again.
        public string Signature()
        {
            Func<IEnumerable<long>, string> list = s => string.Join(",", s.OrderBy(x => x).Select(x => x.ToString(CultureInfo.InvariantCulture)).ToArray());
            return "guard{" + list(Locked) + "|" + (Scope == null ? "all" : list(Scope)) + "|" + Direction + Typography + Visual + "|" + Broken.Count + "}";
        }
    }

    public static class LyricShowGuard
    {
        static LyricSong SongOf(LyricPerformance perf, int track)
        {
            if (perf == null || track < 0 || track >= perf.tracks.Count || perf.tracks[track] == null) return null;
            var s = perf.tracks[track].song;
            return s ? s : null;
        }

        static string Preview(string s) { s = s ?? ""; return s.Length > 14 ? s.Substring(0, 14) + "…" : s; }
        public static string Label(LyricPerformance perf, int track, int line)
        {
            var s = SongOf(perf, track);
            return "トラック" + track + " 行" + line + (s != null && line >= 0 && line < s.lines.Count ? "「" + Preview(s.lines[line].text) + "」" : "");
        }

        // ---------- locks vs. the current lyrics ----------
        // A lock follows its line when lines were inserted / removed (same track, same text; the start time breaks a tie). A lock whose line
        // cannot be identified any more is returned as broken and stays in the list untouched, so the user decides. Duplicates are dropped.
        public static List<string> Reconcile(LyricPerformance perf, List<LyricLineLock> locks)
        {
            var broken = new List<string>();
            if (perf == null || locks == null) return broken;
            var seen = new HashSet<string>();
            locks.RemoveAll(k => k == null || !seen.Add(k.track + ":" + k.line + ":" + k.text));
            Func<LyricLineLock, LyricLine> at = k => { var s = SongOf(perf, k.track); return s != null && k.line >= 0 && k.line < s.lines.Count ? s.lines[k.line] : null; };
            Func<LyricLineLock, bool> ok = k => { var l = at(k); return l != null && string.Equals(l.text ?? "", k.text ?? "", StringComparison.Ordinal); };
            var used = new HashSet<long>();
            foreach (var k in locks) if (ok(k)) used.Add(ShowGuard.Key(k.track, k.line));
            foreach (var k in locks)
            {
                if (ok(k)) { k.start = at(k).start; continue; }
                var s = SongOf(perf, k.track);
                var candidates = new List<int>();
                if (s != null) for (int i = 0; i < s.lines.Count; i++) if (string.Equals(s.lines[i].text ?? "", k.text ?? "", StringComparison.Ordinal) && !used.Contains(ShowGuard.Key(k.track, i))) candidates.Add(i);
                if (candidates.Count > 1) candidates = candidates.Where(i => Math.Abs(s.lines[i].start - k.start) < 1e-3f).ToList();
                if (candidates.Count == 1) { k.line = candidates[0]; k.start = s.lines[k.line].start; used.Add(ShowGuard.Key(k.track, k.line)); }
                else broken.Add("トラック" + k.track + " 行" + k.line + "「" + Preview(k.text) + "」: 歌詞が変更されたか行が移動したため、ロックした行を特定できません。");
            }
            return broken;
        }

        public static ShowGuard Build(LyricPerformance perf, List<LyricLineLock> locks, List<LyricLineLock> scope)
        {
            var g = new ShowGuard();
            if (locks != null) { g.Broken.AddRange(Reconcile(perf, locks)); foreach (var k in locks) if (SongOf(perf, k.track) != null && k.line < SongOf(perf, k.track).lines.Count && SongOf(perf, k.track).lines[k.line].text == k.text) g.Locked.Add(ShowGuard.Key(k.track, k.line)); }
            if (scope != null)
            {
                foreach (string b in Reconcile(perf, scope)) g.Broken.Add("再提案の対象 " + b);
                g.Scope = new HashSet<long>(scope.Where(k => SongOf(perf, k.track) != null && k.line < SongOf(perf, k.track).lines.Count && SongOf(perf, k.track).lines[k.line].text == k.text).Select(k => ShowGuard.Key(k.track, k.line)));
            }
            return g;
        }

        // The lines a limited re-proposal may really change: chosen, existing, and not locked. In track / line order.
        public static List<long> Editable(LyricPerformance perf, ShowGuard g)
        {
            var list = new List<long>();
            if (g == null || g.Scope == null) return list;
            foreach (long k in g.Scope.OrderBy(x => x))
            {
                var s = SongOf(perf, ShowGuard.TrackOf(k));
                if (s != null && ShowGuard.LineOf(k) < s.lines.Count && !g.Locked.Contains(k)) list.Add(k);
            }
            return list;
        }

        static bool AnyProtected(LyricPerformance perf, ShowGuard g)
        {
            for (int ti = 0; ti < perf.tracks.Count; ti++)
            {
                var s = SongOf(perf, ti);
                if (s != null) for (int li = 0; li < s.lines.Count; li++) if (g.Protected(ti, li)) return true;
            }
            return false;
        }

        // Tracks whose common direction settings cannot change: a protected line there still follows them (a line with its own style does not).
        public static List<int> CommonFrozenTracks(LyricPerformance perf, ShowGuard g)
        {
            var list = new List<int>();
            for (int ti = 0; ti < perf.tracks.Count; ti++)
            {
                var s = SongOf(perf, ti);
                if (s != null) for (int li = 0; li < s.lines.Count; li++) if (g.Protected(ti, li) && !s.lines[li].customStyle) { list.Add(ti); break; }
            }
            return list;
        }

        // ---------- layer 1: remove what addresses a protected line ----------
        public static void Filter(ShowTargets t, ShowDoc doc, List<ShowUnapplied> rejected)
        {
            var g = t.Guard; var perf = t.Performance;
            bool scoped = g.Scope != null, any = AnyProtected(perf, g);
            Action<string, string> reject = (what, why) => rejected.Add(new ShowUnapplied { What = "拒否: " + what, Why = why });
            Func<ShowOpSet, string> names = ops => string.Join(", ", ops.Select(o => o.Name).ToArray());

            var frozen = CommonFrozenTracks(perf, g);
            foreach (var b in doc.Tracks)
            {
                var d = b.Direction;
                if (d == null) continue;
                if (scoped && !g.Direction)
                {
                    if (d.Common.Count > 0 || d.Lines.Count > 0) reject("tracks（トラック" + b.Track + "の動き）", "今回の再提案では「動き」は対象外です");
                    d.Common.Clear(); d.Lines.Clear();
                    continue;
                }
                foreach (var l in d.Lines.ToList())
                    if (g.Protected(b.Track, l.Index)) { reject("動き " + Label(perf, b.Track, l.Index), g.Why(b.Track, l.Index)); d.Lines.Remove(l); }
                if (d.Common.Count > 0 && frozen.Contains(b.Track))
                {
                    reject("動き トラック" + b.Track + " の共通設定 direction.common（" + string.Join(", ", d.Common.Select(o => o.Field.Name).ToArray()) + "）", g.Kind + "がこの共通設定に従っているため、変更すると保護された行の演出が変わります");
                    d.Common.Clear();
                }
            }
            doc.Tracks.RemoveAll(b => b.Direction != null && b.Direction.Common.Count == 0 && b.Direction.Lines.Count == 0);

            if (doc.HasTypography)
            {
                if (scoped && !g.Typography)
                {
                    if (doc.Stage.Count > 0 || doc.TypographyLines.Count > 0) reject("typography（配置）", "今回の再提案では「配置」は対象外です");
                    doc.Stage.Clear(); doc.TypographyLines.Clear();
                }
                foreach (var e in doc.TypographyLines.ToList())
                    if (g.Protected(e.Track, e.Line)) { reject("配置 " + Label(perf, e.Track, e.Line), g.Why(e.Track, e.Line)); doc.TypographyLines.Remove(e); }
                if (doc.Stage.Count > 0 && any)
                {
                    reject("配置 typography.stage（" + names(doc.Stage) + "）", "ステージ設定は全行の配置に影響します。" + g.Kind + "があるため変更できません");
                    doc.Stage.Clear();
                }
                if (doc.Stage.Count == 0 && doc.TypographyLines.Count == 0) doc.HasTypography = false;
            }
            if (doc.HasVisual)
            {
                if (scoped && !g.Visual)
                {
                    if (doc.VisualLines.Count > 0) reject("visual（見た目・発光）", "今回の再提案では「見た目」は対象外です");
                    doc.VisualLines.Clear();
                }
                foreach (var e in doc.VisualLines.ToList())
                    if (g.Protected(e.Track, e.Line)) { reject("見た目 " + Label(perf, e.Track, e.Line), g.Why(e.Track, e.Line)); doc.VisualLines.Remove(e); }
                if (doc.VisualLines.Count == 0) doc.HasVisual = false;
            }
            if (doc.HasParticles && any)
            {
                var p = doc.Particles;
                if (p.Budget != null || p.InkDensity >= 0 || p.EnsureLooks.Count > 0 || p.Layers.Count > 0)
                {
                    reject("粒子 particles の budget / inkDensity / ensureLooks / layers", "粒子レイヤーの設定は複数の行に影響します。" + g.Kind + "があるため変更できません（accents は保護された行と重ならない時間だけ適用します）");
                    p.Budget = null; p.InkDensity = -1; p.EnsureLooks.Clear(); p.Layers.Clear();
                }
                var windows = new List<KeyValuePair<long, Vector2>>();   // the time each protected line is on stage (appear .. fully gone), performance seconds
                for (int ti = 0; ti < perf.tracks.Count; ti++)
                {
                    var s = SongOf(perf, ti);
                    if (s == null) continue;
                    float off = perf.tracks[ti].timeOffset;
                    for (int li = 0; li < s.lines.Count; li++)
                        if (g.Protected(ti, li)) windows.Add(new KeyValuePair<long, Vector2>(ShowGuard.Key(ti, li), new Vector2(Math.Min(s.lines[li].start, s.LineAppearTime(s.lines[li])) + off, Math.Max(s.lines[li].end, s.LineVanishTime(s.lines[li])) + off)));
                }
                foreach (var a in p.Accents.ToList())
                {
                    var hit = windows.Where(w => a.Start < w.Value.y && a.End > w.Value.x).ToList();
                    if (hit.Count == 0) continue;
                    reject("粒子 アクセント " + a.Start.ToString("0.###", CultureInfo.InvariantCulture) + "〜" + a.End.ToString("0.###", CultureInfo.InvariantCulture) + "秒",
                        "表示時間が重なる保護された行があります（" + Label(perf, ShowGuard.TrackOf(hit[0].Key), ShowGuard.LineOf(hit[0].Key)) + (hit.Count > 1 ? " ほか" + (hit.Count - 1) + "行" : "") + "）");
                    p.Accents.Remove(a);
                }
                if (p.IsEmpty) doc.HasParticles = false;
            }
            if (doc.HasSpatial && !scoped)
            {
                foreach (var e in doc.Spatial.ToList())
                {
                    ShowOp anchor = e.Ops.Get("anchor"), tr = e.Ops.Get("track"), ln = e.Ops.Get("line");
                    if (anchor == null || tr == null || ln == null || (LyricSpatialFxAnchor)anchor.EnumIndex == LyricSpatialFxAnchor.Absolute || !g.Protected((int)tr.Number, (int)ln.Number)) continue;
                    reject("Spatial FX " + Label(perf, (int)tr.Number, (int)ln.Number) + " のイベント", g.Why((int)tr.Number, (int)ln.Number) + "（この行の既存のイベントはそのまま残します）");
                    doc.Spatial.Remove(e);
                }
            }
            if (doc.HasSpatial && scoped)
            {
                reject("spatialFx（Spatial FX）", "行を限定した再提案では変更できません（spatialFx は書かれていない既存のAIイベントを削除するため）");
                doc.Spatial.Clear(); doc.HasSpatial = false;
            }
        }

        // ---------- layer 2: the result must leave every protected line exactly as it is ----------
        sealed class ConstFonts : ILyricGpuFontSource
        {
            // Fixed metrics: only differences between two layouts of the same lyrics matter here, never the real glyph shapes.
            public bool TryGet(int planTrack, int line, char c, out LyricGpuGlyphMetrics m)
            {
                bool space = char.IsWhiteSpace(c);
                m = new LyricGpuGlyphMetrics { advance = space ? 20 : 40, minX = 3, maxX = 37, minY = -6, maxY = 38, hasImage = !space };
                return true;
            }
        }

        static readonly HashSet<string> GlyphSkip = new HashSet<string> { "planTrack", "group", "idInGroup", "metrics" };   // bookkeeping that other lines may shift

        static void Dump(StringBuilder sb, object v, int depth, HashSet<string> skip)
        {
            if (v == null) { sb.Append("null;"); return; }
            var t = v.GetType();
            if (t.IsPrimitive || t == typeof(string) || t.IsEnum) { sb.Append(Convert.ToString(v, CultureInfo.InvariantCulture)).Append(';'); return; }
            var uo = v as UnityEngine.Object;
            if (uo != null) { sb.Append("ref:").Append(uo ? uo.name : "").Append(';'); return; }
            if (depth > 10) { sb.Append("deep;"); return; }
            var list = v as IList;
            if (list != null) { sb.Append('['); foreach (var e in list) Dump(sb, e, depth + 1, skip); sb.Append(']'); return; }
            sb.Append('{');
            foreach (var f in t.GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                if (skip != null && skip.Contains(f.Name)) continue;
                sb.Append(f.Name).Append('='); Dump(sb, f.GetValue(v), depth + 1, skip);
            }
            sb.Append('}');
        }

        static readonly HashSet<string> SongSkip = new HashSet<string> { "lines" };

        // Per protected line: [0] its stored values (resolved against the song's common settings), [1] its glyphs in the GPU layout.
        // gpu = false when the layout could not be built (then only the stored values are compared).
        static Dictionary<long, string[]> Fingerprints(LyricPerformance perf, LyricTypographySettings typo, LyricVisualSettings vis, ShowGuard g, out bool gpu, out string gpuError)
        {
            var data = new Dictionary<long, StringBuilder[]>();
            for (int ti = 0; ti < perf.tracks.Count; ti++)
            {
                var s = SongOf(perf, ti);
                if (s == null) continue;
                for (int li = 0; li < s.lines.Count; li++)
                {
                    if (!g.Protected(ti, li)) continue;
                    var l = s.lines[li]; var sb = new StringBuilder();
                    Dump(sb, l, 0, null); Dump(sb, s.LineStyle(l), 0, null);
                    if (!l.customStyle) foreach (var f in typeof(LyricSong).GetFields(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)) if (!SongSkip.Contains(f.Name)) { sb.Append(f.Name).Append('='); Dump(sb, f.GetValue(s), 1, null); }
                    sb.Append("|typo:"); Dump(sb, typo ? typo.Find(ti, li) : null, 0, null);
                    sb.Append("|vis:"); Dump(sb, vis ? vis.Find(ti, li) : null, 0, null);
                    data[ShowGuard.Key(ti, li)] = new[] { sb, new StringBuilder() };
                }
            }
            gpu = false; gpuError = null;
            try
            {
                var plan = LyricPerformanceExportPlan.Create(perf);
                if (plan.IsValid)
                {
                    var layout = LyricGpuLayout.Build(plan, new ConstFonts(), LyricShowExportPlan.GpuOptions(new ShowExportInput { Performance = perf, Typography = typo, Visual = vis }));
                    foreach (var glyph in layout.glyphs)
                    {
                        StringBuilder[] sbs;
                        if (data.TryGetValue(ShowGuard.Key(plan.tracks[glyph.planTrack].trackIndex, glyph.line), out sbs)) Dump(sbs[1], glyph, 0, GlyphSkip);
                    }
                    gpu = true;
                }
                else gpuError = string.Join(" / ", plan.errors.ToArray());
            }
            catch (Exception ex) { gpuError = ex.GetBaseException().Message; }
            return data.ToDictionary(kv => kv.Key, kv => new[] { kv.Value[0].ToString(), kv.Value[1].ToString() });
        }

        public static void Verify(ShowTargets live, ShowCompositePlan plan)
        {
            var g = live.Guard; var perf = live.Performance;
            if (!AnyProtected(perf, g)) return;
            var junk = new List<UnityEngine.Object>();
            try
            {
                // The state the apply would produce, on copies (same steps as LyricShowCompose.Apply).
                var after = UnityEngine.Object.Instantiate(perf); after.hideFlags = HideFlags.HideAndDontSave; junk.Add(after);
                var clones = new Dictionary<LyricSong, LyricSong>();
                for (int i = 0; i < perf.tracks.Count; i++)
                {
                    if (perf.tracks[i] == null || after.tracks[i] == null) continue;
                    var song = perf.tracks[i].song;
                    after.tracks[i].song = song;
                    DirectionDoc d;
                    if (!song || !plan.Show.MergedDirections.TryGetValue(song, out d) || !plan.Directions.Any(x => x.Song == song && x.Plan.Changes.Count > 0)) continue;
                    LyricSong c;
                    if (!clones.TryGetValue(song, out c))
                    {
                        c = UnityEngine.Object.Instantiate(song); c.name = song.name; c.hideFlags = HideFlags.HideAndDontSave; junk.Add(c); clones[song] = c;
                        LyricDirectionPlanner.ApplyChecked(c, d, null);
                    }
                    after.tracks[i].song = c;
                }
                var typoAfter = plan.Show.Typography != null && plan.Changes.Any(c => c.Area == "typography") ? plan.Show.Typography : live.Typography;
                var visAfter = plan.Show.Visual != null && plan.Changes.Any(c => c.Area == "visual") ? plan.Show.Visual : live.Visual;

                bool gpuA, gpuB; string errA, errB;
                var a = Fingerprints(perf, live.Typography, live.Visual, g, out gpuA, out errA);
                var b = Fingerprints(after, typoAfter, visAfter, g, out gpuB, out errB);
                if (gpuA && !gpuB) plan.Errors.Add("保護された行の照合: 適用後の状態でGPU歌詞のレイアウトを作れません（" + errB + "）。");
                else if (!gpuA) plan.Warnings.Add("保護された行の照合: 現在の状態でGPU歌詞のレイアウトを作れないため、保存されている設定値だけを照合しました（" + errA + "）。");
                var changed = new List<string>();
                foreach (var kv in a.OrderBy(x => x.Key))
                {
                    string[] v;
                    bool values = !b.TryGetValue(kv.Key, out v) || v[0] != kv.Value[0], output = v != null && gpuA && gpuB && v[1] != kv.Value[1];
                    if (values || output) changed.Add(Label(perf, ShowGuard.TrackOf(kv.Key), ShowGuard.LineOf(kv.Key)) + (values ? "（設定値）" : "（出力される配置・動き・見た目）"));
                }
                if (changed.Count > 0)
                    plan.Errors.Add("保護された行（" + g.Kind + "）の演出が変わるため、適用できません: " + string.Join("、", changed.Take(8).ToArray()) + (changed.Count > 8 ? " ほか" + (changed.Count - 8) + "行" : "")
                        + "。他の行の配置（layered / alternate など）や、設定アセットの新規作成が影響している可能性があります。該当の指定を外すか、ロック・対象範囲を見直してください。");

                // Spatial FX events that hang on a protected line: the same set before and after.
                if (plan.Show.SpatialEvents != null && plan.Changes.Any(c => c.Area == "spatialFx"))
                {
                    Func<IEnumerable<LyricSpatialFxEvent>, List<string>> anchored = evs => evs.Where(e => e != null && e.anchor != LyricSpatialFxAnchor.Absolute && g.Protected(e.trackIndex, e.lineIndex))
                        .Select(e => { var sb = new StringBuilder(); Dump(sb, e, 0, null); return sb.ToString(); }).OrderBy(x => x, StringComparer.Ordinal).ToList();
                    var was = anchored(live.Spatial != null ? live.Spatial.events : new List<LyricSpatialFxEvent>());
                    if (!was.SequenceEqual(anchored(plan.Show.SpatialEvents)))
                        plan.Errors.Add("spatialFx: " + g.Kind + "に付いた Spatial FX イベントが追加・変更・削除されるため、適用できません。その行のイベントは現在の内容のまま書くか、spatialFx 節を外してください。");
                }
            }
            catch (Exception ex) { plan.Errors.Add("保護された行の照合で内部エラー: " + ex.GetBaseException().Message); }
            finally { foreach (var o in junk) if (o) UnityEngine.Object.DestroyImmediate(o); }
        }
    }
}
