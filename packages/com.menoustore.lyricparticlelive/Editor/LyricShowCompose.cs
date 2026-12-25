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
    // AI Director V2 (Phase 2), Unity-independent: composes mood/1 (policy) and the explicit show/1 values into ONE plan, and applies it as one transaction.
    //
    // Order: mood/1 first, then the explicit show/1 values on top. The explicit value always wins; a value the AI did not write keeps what the mood
    // policy (or the current setting) gave it. Nothing is re-implemented: the mood side is LyricMoodDirector.Plan, the explicit side is LyricShowPlanner,
    // and the song directions are applied through LyricDirectionPlanner.ApplyChecked with the two documents merged (the later value per field wins).
    //
    // Apply never leaves a partial result: everything is planned on clones first; a state digest taken at plan time must still match at apply time;
    // the real objects are snapshotted, restored on any failure, and assets created by the apply are deleted again.
    public sealed class ShowCompositePlan
    {
        public ShowDoc Doc;
        public ShowPlan Show;
        public MoodPlan Mood;                            // null = the document has no mood section, or it was switched off
        public bool UseMood;
        public readonly List<string> Errors = new List<string>(), Warnings = new List<string>();
        public readonly List<ShowChange> Changes = new List<ShowChange>();   // exact list, against the CURRENT settings, with the source of every value
        public readonly List<string> Overrides = new List<string>();         // explicit values that replace a mood/1 value
        public readonly List<ShowUnapplied> Unapplied = new List<ShowUnapplied>();
        public readonly List<ShowUnapplied> Rejected = new List<ShowUnapplied>();   // 3.0: items refused because they reach a locked / out-of-scope line (also listed in Unapplied)
        public bool Guarded;                             // planned under line locks or a limited re-proposal (mood/1 is not applied then)
        public readonly List<ShowDirectionPlan> Directions = new List<ShowDirectionPlan>();
        public LyricParticleFusionSettings FinalFusion;  // the particle settings after mood/1 and show/1 (a clone; null when nothing changes)
        public string Digest;                            // of the inputs at plan time (apply refuses when it changed)
        public string InputKey;
        public bool CanApply { get { return Errors.Count == 0 && Changes.Count > 0; } }
        public int Count(string area) { return Changes.Count(c => c.Area == area); }
    }

    // A thing the AI wrote that this apply does NOT turn into settings. Shown separately so it is never mistaken for an applied value.
    public sealed class ShowUnapplied { public string What, Why; }

    public sealed class ShowApplyHooks
    {
        public Action<UnityEngine.Object[]> RecordUndo;                     // before anything is changed
        public Func<UnityEngine.Object, string, bool> CreateAsset;          // persist a new settings object (kind: typography | visual | spatialFx); false = failed
        public Action<UnityEngine.Object> DeleteAsset;                      // undo of CreateAsset
        public Action<UnityEngine.Object> SetDirty;                         // after a successful apply
        public Action<string> Step;                                         // progress / test seam; may throw to simulate a failure
    }

    public sealed class ShowApplyResult
    {
        public bool Applied;
        public readonly List<string> Errors = new List<string>();
        public readonly List<string> Areas = new List<string>();
        public readonly List<UnityEngine.Object> Created = new List<UnityEngine.Object>();
        public int Changes;
    }

    // Order-insensitive digest of everything a plan depends on (field dump of the objects, references only by name).
    public static class LyricStateDigest
    {
        public static string Of(ShowTargets t, string inputKey)
        {
            var sb = new StringBuilder();
            sb.Append(inputKey).Append('\u0001');
            if (t.SelectedTracks != null) sb.Append(string.Join(",", t.SelectedTracks.OrderBy(x => x).Select(x => x.ToString()).ToArray()));
            Dump(sb, t.Performance, 0);
            if (t.Performance != null) foreach (var tr in t.Performance.tracks) if (tr != null && tr.song) Dump(sb, tr.song, 0);
            Dump(sb, t.Typography, 0); Dump(sb, t.Visual, 0); Dump(sb, t.Fusion, 0); Dump(sb, t.Spatial, 0);
            if (t.Guard != null && t.Guard.Active) sb.Append(t.Guard.Signature());   // other locks / another scope = another plan
            ulong h = 14695981039346656037UL;   // FNV-1a
            foreach (char c in sb.ToString()) { h ^= c; h *= 1099511628211UL; }
            return h.ToString("x16", CultureInfo.InvariantCulture) + ":" + sb.Length;
        }

        static void Dump(StringBuilder sb, object v, int depth)
        {
            if (v == null) { sb.Append("null;"); return; }
            var t = v.GetType();
            if (t.IsPrimitive || t == typeof(string) || t.IsEnum) { sb.Append(Convert.ToString(v, CultureInfo.InvariantCulture)).Append(';'); return; }
            var uo = v as UnityEngine.Object;
            if (uo != null && depth > 0) { sb.Append("ref:").Append(uo.name).Append(';'); return; }
            if (depth > 14) { sb.Append("deep;"); return; }
            var list = v as IList;
            if (list != null) { sb.Append('['); foreach (var e in list) Dump(sb, e, depth + 1); sb.Append(']'); return; }
            sb.Append('{');
            foreach (var f in t.GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                // Display-only list settings (track label / singer / colour) do not change any plan: renaming must not force revalidation.
                if (f.IsDefined(typeof(LyricDisplayOnlyAttribute), false)) continue;
                sb.Append(f.Name).Append('='); Dump(sb, f.GetValue(v), depth + 1);
            }
            sb.Append('}');
        }
    }

    public static class LyricShowCompose
    {
        // ---------- plan ----------
        public static List<MoodTarget> MoodTargets(LyricPerformance performance, HashSet<int> selected)
        {
            var list = new List<MoodTarget>();
            if (performance == null) return list;
            for (int i = 0; i < performance.tracks.Count; i++)
            {
                var t = performance.tracks[i];
                if (t != null && t.enabled && t.song && (selected == null || selected.Contains(i)))
                    list.Add(new MoodTarget { Label = string.IsNullOrEmpty(t.name) ? t.song.name : t.name, Song = t.song, TimeOffset = t.timeOffset });
            }
            return list;
        }

        public static ShowCompositePlan Plan(ShowTargets live, ShowDoc doc, bool useMood, string inputKey)
        {
            var plan = new ShowCompositePlan { Doc = doc, UseMood = useMood && doc != null && doc.Mood != null, InputKey = inputKey ?? "" };
            if (doc == null) { plan.Errors.Add("検証済みの統合演出JSONがありません。"); return plan; }
            if (live == null || live.Performance == null) { plan.Errors.Add("LyricPerformance（曲・トラック構成）を指定してください。"); return plan; }
            plan.Digest = LyricStateDigest.Of(live, plan.InputKey);
            if (live.SelectedTracks != null && live.SelectedTracks.Count == 0) { plan.Errors.Add("適用対象のトラックが選ばれていません。"); return plan; }

            // 0. line locks / limited re-proposal: drop what reaches a protected line before anything is planned (the document is this plan's own)
            var guard = live.Guard != null && live.Guard.Active ? live.Guard : null;
            if (guard != null)
            {
                foreach (string b in guard.Broken) plan.Errors.Add("行ロックの不整合: " + b + " 「手動仕上げ」の行一覧で、このロックを解除するか付け直してください。");
                if (plan.Errors.Count > 0) return plan;
                plan.Guarded = true;
                plan.UseMood = false;   // mood/1 writes a policy onto every line and the shared particle settings
                LyricShowGuard.Filter(live, doc, plan.Rejected);
            }

            // 1. mood/1 (policy) on the real state
            var shadow = new ShowTargets
            {
                Performance = live.Performance, Typography = live.Typography, Visual = live.Visual, Fusion = live.Fusion, Spatial = live.Spatial,
                SelectedTracks = live.SelectedTracks, OriginalFusion = live.Fusion, Guard = live.Guard
            };
            var moodDocs = new Dictionary<LyricSong, DirectionDoc>();
            LyricParticleFusionSettings moodFusion = null;
            if (plan.UseMood)
            {
                var targets = MoodTargets(live.Performance, live.SelectedTracks);
                var mood = LyricMoodDirector.Plan(targets, live.Fusion, doc.Mood);
                plan.Mood = mood;
                foreach (string e in mood.Errors) plan.Errors.Add("mood: " + e);
                foreach (string w in mood.Warnings) plan.Warnings.Add("mood: " + w);
                if (mood.Errors.Count > 0) return plan;
                foreach (var tp in mood.Targets) if (tp.Doc != null) moodDocs[tp.Target.Song] = tp.Doc;
                if (mood.FusionChanged && live.Fusion != null && mood.Fusion != null)
                {
                    moodFusion = live.Fusion.Clone();
                    LyricMoodDirector.ApplyFusion(moodFusion, mood.Fusion, null);
                    shadow.Fusion = moodFusion;
                }
                else if (mood.FusionChanged) plan.Errors.Add("mood: Particle Fusion設定が指定されていないため、粒子の方針を適用できません。");
                shadow.BaseDirections = moodDocs;
            }
            if (plan.Errors.Count > 0) return plan;

            // 2. the explicit show/1 values on top of the mood result
            var show = LyricShowPlanner.Plan(shadow, doc);
            plan.Show = show;
            foreach (string e in show.Errors) plan.Errors.Add(e);
            foreach (string w in show.Warnings) plan.Warnings.Add(w);
            if (plan.Errors.Count > 0) return plan;
            foreach (var d in show.Directions) plan.Directions.Add(d);

            // 3. exact change list with the source of every value
            foreach (var c in show.Changes) plan.Changes.Add(c);
            if (plan.Mood != null)
            {
                foreach (var tp in plan.Mood.Targets)
                {
                    if (!tp.HasChanges || show.MergedDirections.ContainsKey(tp.Target.Song)) continue;   // the show planner already planned this song (merged)
                    var dp = LyricDirectionPlanner.Plan(tp.Target.Song, tp.Doc);
                    foreach (string e in dp.Errors) plan.Errors.Add("mood: " + e);
                    foreach (var c in dp.Changes) plan.Changes.Add(new ShowChange { Area = "direction", Scope = tp.Target.Label + " " + c.Scope, Field = c.Field, Before = c.Before, After = c.After, Source = "mood" });
                    show.MergedDirections[tp.Target.Song] = tp.Doc;
                    plan.Directions.Add(new ShowDirectionPlan { Label = tp.Target.Label, Song = tp.Target.Song, Plan = dp });
                }
                ClassifyDirections(plan);
                if (show.Fusion == null && moodFusion != null)
                {
                    foreach (var c in plan.Mood.FusionChanges) plan.Changes.Add(new ShowChange { Area = "particles", Scope = c.Scope, Field = c.Field, Before = c.Before, After = c.After, Source = "mood" });
                    plan.FinalFusion = moodFusion;
                }
                else if (show.Fusion != null) ClassifyFusion(plan);
            }
            if (show.Fusion != null) plan.FinalFusion = show.Fusion;
            if (plan.Errors.Count > 0) { plan.Changes.Clear(); return plan; }
            if (guard != null)
            {
                LyricShowGuard.Verify(live, plan);
                if (plan.Errors.Count > 0) { plan.Changes.Clear(); return plan; }
            }

            AddUnapplied(plan);
            if (plan.Changes.Count == 0) plan.Warnings.Add("現在の設定との差はありません。適用する変更がありません。");
            return plan;
        }

        // A show/1 direction value that differs from what mood/1 alone gives is "explicit" (or an override of the mood value).
        static void ClassifyDirections(ShowCompositePlan plan)
        {
            foreach (var sdp in plan.Show.Directions)
            {
                var moodPlan = plan.Mood.Targets.FirstOrDefault(t => t.Target.Song == sdp.Song);
                var m = moodPlan == null || moodPlan.Plan == null ? new List<DirectionChange>() : moodPlan.Plan.Changes;
                foreach (var c in sdp.Plan.Changes)
                {
                    var row = plan.Changes.FirstOrDefault(x => x.Area == "direction" && x.Scope == sdp.Label + " " + c.Scope && x.Field == c.Field);
                    if (row == null) continue;
                    var mc = m.FirstOrDefault(x => x.Scope == c.Scope && x.Field == c.Field);
                    if (mc == null) row.Source = "explicit";
                    else if (mc.After == c.After) row.Source = "mood";
                    else
                    {
                        row.Source = "override";
                        plan.Overrides.Add(sdp.Label + " " + c.Scope + " › " + c.Field + ": mood/1 の値（" + mc.After + "）を明示指定（" + c.After + "）で上書き");
                    }
                }
            }
        }

        static string LayerOf(string scope)
        {
            int a = scope.IndexOf('「'), b = scope.LastIndexOf('」');
            return a >= 0 && b > a ? scope.Substring(a + 1, b - a - 1) : "";
        }

        static void ClassifyFusion(ShowCompositePlan plan)
        {
            var p = plan.Doc.Particles;
            var explicitKeys = new HashSet<string>();
            foreach (var l in p.Layers) foreach (var op in l.Ops) explicitKeys.Add(l.Layer + "|" + op.Name);
            if (p.Budget != null) explicitKeys.Add("|budgetPreset");
            var moodKeys = new HashSet<string>(plan.Mood.FusionChanges.Select(c => LayerOf(c.Scope) + "|" + c.Field));
            foreach (var c in plan.Changes.Where(x => x.Area == "particles"))
            {
                string key = LayerOf(c.Scope) + "|" + c.Field;
                bool isExplicit = explicitKeys.Contains(key) || c.Field.Contains("アクセント") || c.Scope.StartsWith("アクセント", StringComparison.Ordinal) && p.Accents.Count > 0;
                if (!isExplicit) c.Source = "mood";
                else if (moodKeys.Contains(key)) { c.Source = "override"; plan.Overrides.Add("粒子 " + c.Scope + " › " + c.Field + ": mood/1 の方針を明示指定（" + c.After + "）で上書き"); }
            }
        }

        static void AddUnapplied(ShowCompositePlan plan)
        {
            var doc = plan.Doc;
            if (!string.IsNullOrEmpty(doc.Notes)) plan.Unapplied.Add(new ShowUnapplied { What = "notes（AIの説明）: " + doc.Notes, Why = "説明文です。設定値ではありません（適用される値は「差分」を確認してください）" });
            foreach (var r in plan.Rejected) plan.Unapplied.Add(r);
            if (plan.Rejected.Count > 0) plan.Warnings.Add("行ロック・再提案の対象範囲により、" + plan.Rejected.Count + " 件の指定を拒否しました（「警告・未反映」に一覧があります）。それ以外の指定だけを適用します。");
            if (doc.Mood != null && !plan.UseMood) plan.Unapplied.Add(new ShowUnapplied { What = "mood（曲・歌詞の分析）全体", Why = plan.Guarded ? "ロック中の行、または行を限定した再提案があるため適用しません（moodの方針は全行と粒子の共通設定を書き換えます）" : "「moodの方針も適用」がOFFのため適用しません" });
            if (plan.Mood != null)
            {
                foreach (var u in plan.Mood.Unapplied) plan.Unapplied.Add(new ShowUnapplied { What = "mood.suggestions: " + u.Effect + (u.HasRange ? " " + u.Start.ToString("0.###", CultureInfo.InvariantCulture) + "〜" + u.End.ToString("0.###", CultureInfo.InvariantCulture) + "秒" : "") + (string.IsNullOrEmpty(u.Note) ? "" : "「" + u.Note + "」"), Why = u.Status });
                foreach (var s in doc.Mood.Suggestions)
                    if (LyricMoodSpatialFx.IsSpatialFxId(s.Effect)) plan.Unapplied.Add(new ShowUnapplied { What = "mood.suggestions: " + s.Effect + (s.HasRange ? " " + s.Start.ToString("0.###", CultureInfo.InvariantCulture) + "〜" + s.End.ToString("0.###", CultureInfo.InvariantCulture) + "秒" : ""), Why = "統合適用の対象外です。Spatial FX は show/1 の spatialFx に具体値で指定してください（mood/1 単独の画面では適用できます）" });
                foreach (var k in plan.Mood.KeyLines.Where(k => !k.Applied)) plan.Unapplied.Add(new ShowUnapplied { What = "mood.keyLines: " + (k.KeyLine.Text ?? ""), Why = string.IsNullOrEmpty(k.Note) ? "粒子のアクセントになりませんでした" : k.Note });
            }
            if (plan.Show.Count("direction") == 0 && plan.Doc.Tracks.Count > 0) plan.Unapplied.Add(new ShowUnapplied { What = "tracks[].direction", Why = "現在の設定と同じ値のため、変更はありません" });
        }

        // ---------- apply ----------
        // Copies the public serialised state of `from` onto `to`, except references to other Unity objects (those are never replaced).
        internal static void CopyState(object from, object to)
        {
            foreach (var f in from.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                if (typeof(UnityEngine.Object).IsAssignableFrom(f.FieldType)) continue;
                f.SetValue(to, f.GetValue(from));
            }
        }

        static T Snapshot<T>(T o) where T : UnityEngine.Object { return UnityEngine.Object.Instantiate(o); }

        public static ShowApplyResult Apply(ShowCompositePlan plan, ShowTargets live, ShowApplyHooks hooks)
        {
            var result = new ShowApplyResult();
            if (hooks == null) hooks = new ShowApplyHooks();
            if (plan == null || !plan.CanApply) { result.Errors.Add("適用できる検証済みのプランがありません。"); return result; }
            if (live == null || live.Performance == null) { result.Errors.Add("LyricPerformanceが指定されていません。"); return result; }
            if (LyricStateDigest.Of(live, plan.InputKey) != plan.Digest)
            { result.Errors.Add("検証後に歌詞・トラック・設定、または入力が変わりました。もう一度検証してください。何も変更していません。"); return result; }

            var changedSongs = plan.Show.MergedDirections.Where(kv => plan.Directions.Any(d => d.Song == kv.Key && d.Plan.Changes.Count > 0)).ToList();
            bool fusion = plan.FinalFusion != null && live.Fusion != null && plan.Changes.Any(c => c.Area == "particles");
            bool typo = plan.Show.Typography != null && plan.Changes.Any(c => c.Area == "typography");
            bool vis = plan.Show.Visual != null && plan.Changes.Any(c => c.Area == "visual");
            bool spatial = plan.Show.SpatialEvents != null && plan.Changes.Any(c => c.Area == "spatialFx");
            if (plan.Changes.Any(c => c.Area == "particles") && live.Fusion == null) { result.Errors.Add("Particle Fusion設定がありません。"); return result; }

            var touched = new List<UnityEngine.Object>();
            foreach (var kv in changedSongs) touched.Add(kv.Key);
            if (fusion) touched.Add(live.Fusion);
            if (typo && live.Typography) touched.Add(live.Typography);
            if (vis && live.Visual) touched.Add(live.Visual);
            if (spatial && live.Spatial) touched.Add(live.Spatial);

            var snapshots = new List<KeyValuePair<UnityEngine.Object, UnityEngine.Object>>();
            var created = new List<UnityEngine.Object>();
            try
            {
                foreach (var o in touched) snapshots.Add(new KeyValuePair<UnityEngine.Object, UnityEngine.Object>(o, Snapshot(o)));
                if (hooks.RecordUndo != null) hooks.RecordUndo(touched.ToArray());

                foreach (var kv in changedSongs)
                {
                    Step(hooks, "direction:" + kv.Key.name);
                    var applied = LyricDirectionPlanner.ApplyChecked(kv.Key, kv.Value, null);
                    if (!applied.CanApply) throw new InvalidOperationException("「" + kv.Key.name + "」の演出を適用できませんでした: " + string.Join(" / ", applied.Errors.ToArray()));
                }
                if (changedSongs.Count > 0) result.Areas.Add("direction");
                if (fusion) { Step(hooks, "particles"); CopyState(plan.FinalFusion, live.Fusion); result.Areas.Add("particles"); }

                LyricTypographySettings typoTarget = live.Typography;
                if (typo)
                {
                    Step(hooks, "typography");
                    if (typoTarget) CopyState(plan.Show.Typography, typoTarget);
                    else { typoTarget = plan.Show.Typography; Persist(hooks, typoTarget, "typography", created); }
                    result.Areas.Add("typography");
                }
                if (vis)
                {
                    Step(hooks, "visual");
                    var visTarget = live.Visual;
                    if (visTarget) CopyState(plan.Show.Visual, visTarget);   // an existing Visual setting keeps its own companion link (it is not part of the plan)
                    else
                    {
                        visTarget = plan.Show.Visual;
                        if (visTarget.typography == null && typoTarget) visTarget.typography = typoTarget;
                        Persist(hooks, visTarget, "visual", created);
                    }
                    result.Areas.Add("visual");
                }
                if (spatial)
                {
                    Step(hooks, "spatialFx");
                    if (live.Spatial) live.Spatial.events = new List<LyricSpatialFxEvent>(plan.Show.SpatialEvents);
                    else
                    {
                        var created2 = ScriptableObject.CreateInstance<LyricSpatialFxSettings>();
                        created2.name = "SpatialFxSettings"; created2.events = new List<LyricSpatialFxEvent>(plan.Show.SpatialEvents);
                        Persist(hooks, created2, "spatialFx", created);
                    }
                    result.Areas.Add("spatialFx");
                }
                Step(hooks, "done");
            }
            catch (Exception ex)
            {
                foreach (var kv in snapshots) CopyState(kv.Value, kv.Key);                 // existing objects: back to the snapshot
                for (int i = created.Count - 1; i >= 0; i--) { try { if (hooks.DeleteAsset != null) hooks.DeleteAsset(created[i]); } catch { } }
                result.Errors.Add("適用に失敗したため、すべて元に戻しました: " + ex.GetBaseException().Message);
                result.Areas.Clear();
                return result;
            }
            result.Applied = true; result.Changes = plan.Changes.Count; result.Created.AddRange(created);
            if (hooks.SetDirty != null) { foreach (var o in touched) hooks.SetDirty(o); foreach (var o in created) hooks.SetDirty(o); }
            return result;
        }

        static void Step(ShowApplyHooks h, string name) { if (h.Step != null) h.Step(name); }

        static void Persist(ShowApplyHooks h, UnityEngine.Object o, string kind, List<UnityEngine.Object> created)
        {
            if (h.CreateAsset == null) throw new InvalidOperationException("設定アセットを作成できません（" + kind + "）。設定アセットを指定してください。");
            if (!h.CreateAsset(o, kind)) throw new InvalidOperationException("設定アセット（" + kind + "）の作成に失敗しました。");
            created.Add(o);
        }
    }
}
