using System;
using System.Collections.Generic;
using System.Linq;
using LyricParticleLive;
using UnityEngine;

// AI Director 3.0 Phase 1: line locks and "re-propose only these lines" (LyricShowGuard), through the real plan + apply.
// The rig has two tracks with the same line indexes (en / ja), so a mixed-up track shows immediately.
static class GuardTests
{
    static LyricLineLock L(ShowTests.Rig r, int track, int line)
    {
        var l = r.Perf.tracks[track].song.lines[line];
        return new LyricLineLock { track = track, line = line, text = l.text, start = l.start };
    }
    static ShowTargets Targets(ShowTests.Rig r, List<LyricLineLock> locks, List<LyricLineLock> scope = null)
    {
        var t = r.Targets; t.Guard = LyricShowGuard.Build(r.Perf, locks, scope);
        return t;
    }
    static ShowCompositePlan Plan(ShowTargets t, string json, bool mood = false) { return LyricShowCompose.Plan(t, ShowTests.Doc(json), mood, json); }
    static string Line(ShowTests.Rig r, int track, int line)
    {
        var s = r.Perf.tracks[track].song; var l = s.lines[line];
        return Program.Dump(l) + "|" + Program.Dump(s.LineStyle(l)) + "|" + (l.customStyle ? l.stagger : s.stagger) + "|" + Program.Dump(r.Typo.Find(track, line)) + "|" + Program.Dump(r.Vis.Find(track, line));
    }
    static bool Rejected(ShowCompositePlan p, string contains) { return p.Rejected.Any(x => x.What.Contains(contains)); }
    static string Errs(ShowCompositePlan p) { return string.Join(" | ", p.Errors.ToArray()); }
    sealed class Hooks
    {
        public readonly List<UnityEngine.Object> Undo = new List<UnityEngine.Object>();
        public string Fail;
        public ShowApplyHooks Get() { return new ShowApplyHooks { RecordUndo = os => Undo.AddRange(os), CreateAsset = (o, k) => true, Step = s => { if (s == Fail) throw new InvalidOperationException("injected"); } }; }
    }

    public static void Run()
    {
        Locked();
        OtherTrack();
        Common();
        CrossLine();
        Scoped();
        StaleAndUndo();
        Reconcile();
        Prompt();
    }

    // A locked line: every item for it and every shared setting that reaches it is refused; the rest of the same answer still applies.
    static void Locked()
    {
        var r = ShowTests.MakeRig(); string json = ShowTests.Valid(r);
        r.Spatial.events.Add(new LyricSpatialFxEvent { label = "old ai", aiKey = LyricShowPlanner.SpatialKeyPrefix + "old", anchor = LyricSpatialFxAnchor.LineStart, trackIndex = 0, lineIndex = 1, duration = 1 });
        var t = Targets(r, new List<LyricLineLock> { L(r, 0, 1) });
        string locked = Line(r, 0, 1), fusion = Program.Dump(r.Fusion), stage = Program.Dump(r.Typo.stage); float stagger = r.En.stagger;
        var p = Plan(t, json);
        T.Ok(p.Errors.Count == 0 && p.Guarded && p.CanApply, "lock: the answer is still usable (" + Errs(p) + ")");
        T.Ok(Rejected(p, "動き トラック0 行1") && Rejected(p, "配置 トラック0 行1") && Rejected(p, "見た目 トラック0 行1") && Rejected(p, "direction.common") && Rejected(p, "typography.stage")
             && Rejected(p, "budget / inkDensity") && Rejected(p, "アクセント 4〜8") && Rejected(p, "Spatial FX トラック0 行1"), "lock: line items, common, stage, particle layers, the overlapping accent and the line's Spatial FX are refused (" + string.Join(" / ", p.Rejected.Select(x => x.What).ToArray()) + ")");
        T.Ok(p.Rejected.All(x => p.Unapplied.Contains(x)) && p.Warnings.Any(w => w.Contains("拒否")), "lock: refused items are listed as unapplied, with a warning");
        T.Ok(!p.Changes.Any(c => c.Scope.Contains("Shine on us") || c.Area == "particles" || c.Scope == "ステージ") && p.Changes.Any(c => c.Area == "direction" && c.Scope.Contains("こんにちは世界")) && p.Changes.Any(c => c.Area == "typography" && c.Scope.Contains("こんにちは世界")),
            "lock: the diff has no row for the locked line or the shared settings, and keeps the other track's line");
        var h = new Hooks(); var res = LyricShowCompose.Apply(p, t, h.Get());
        T.Ok(res.Applied && Line(r, 0, 1) == locked && Program.Dump(r.Fusion) == fusion && Program.Dump(r.Typo.stage) == stage && r.En.stagger == stagger, "lock apply: the locked line, the particle settings, the stage and the common stagger are unchanged");
        T.Ok(r.Ja.lines[0].customStyle && r.Typo.Find(1, 0) != null && r.Typo.Find(1, 0).preset == LyricLayoutPreset.VerticalLeft, "lock apply: the unlocked line got its motion and placement");
        T.Ok(r.Spatial.events.Any(e => e.label == "old ai") && r.Spatial.events.Any(e => e.type == LyricSpatialFxType.Ripple && e.anchor == LyricSpatialFxAnchor.Absolute && !string.IsNullOrEmpty(e.aiKey)) && !r.Spatial.events.Any(e => e.label == "circle"),
            "lock apply: the locked line keeps its own Spatial FX event, gets no new one, and the absolute event is added");

        // mood/1 would write a policy onto every line: not applied while a line is protected
        var r2 = ShowTests.MakeRig();
        string mood = ShowTests.V(ShowTests.Valid(r2), "\"tracks\":[", "\"mood\":{\"sections\":[{\"start\":0,\"end\":8,\"energy\":0.9,\"kind\":\"chorus\",\"motion\":\"bloom\"}]},\"tracks\":[");
        var pm = Plan(Targets(r2, new List<LyricLineLock> { L(r2, 0, 1) }), mood, true);
        T.Ok(pm.Errors.Count == 0 && pm.Mood == null && !pm.UseMood && pm.Unapplied.Any(u => u.What.StartsWith("mood") && u.Why.Contains("ロック")), "lock: mood/1 is not applied and says why (" + Errs(pm) + ")");

        // no lock = exactly the old behaviour (same digest, nothing refused)
        var r3 = ShowTests.MakeRig(); var plain = r3.Targets; var empty = Targets(r3, new List<LyricLineLock>());
        var p3 = Plan(empty, ShowTests.Valid(r3));
        T.Ok(LyricStateDigest.Of(plain, "k") == LyricStateDigest.Of(empty, "k") && !p3.Guarded && p3.Rejected.Count == 0 && p3.Changes.Any(c => c.Scope.Contains("Shine on us")), "no lock: the plan and its digest are the same as without a guard");
    }

    // Same line index on the other track: only the locked track's line is protected.
    static void OtherTrack()
    {
        var r = ShowTests.MakeRig();
        var t = Targets(r, new List<LyricLineLock> { L(r, 1, 1) });
        string locked = Line(r, 1, 1), other = Line(r, 0, 1);
        var p = Plan(t, ShowTests.Valid(r));
        T.Ok(p.Errors.Count == 0 && !p.Rejected.Any(x => x.What.Contains("行1") && x.What.Contains("トラック0")) && !Rejected(p, "direction.common") && Rejected(p, "typography.stage"),
            "tracks: track 1 line 1 locked does not refuse track 0 line 1, nor track 0's common settings (" + Errs(p) + " / " + string.Join(" / ", p.Rejected.Select(x => x.What).ToArray()) + ")");
        var res = LyricShowCompose.Apply(p, t, new Hooks().Get());
        T.Ok(res.Applied && Line(r, 1, 1) == locked && Line(r, 0, 1) != other && r.En.lines[1].customStyle && Math.Abs(r.En.stagger - .06f) < 1e-5f && r.Vis.Find(0, 1) != null, "tracks: track 0 line 1 changed (motion, look, common), track 1 line 1 did not");
    }

    // direction.common: refused while a locked line still follows it; allowed once every locked line of the track has its own style.
    static void Common()
    {
        const string head = "{\"schema\":\"lyricparticlelive.show/1\",\"tracks\":[{\"track\":0,\"direction\":{";
        string common = head + "\"common\":{\"stagger\":0.09}}}]}";
        var r = ShowTests.MakeRig();
        var p = Plan(Targets(r, new List<LyricLineLock> { L(r, 0, 0) }), common);
        T.Ok(p.Errors.Count == 0 && Rejected(p, "direction.common") && p.Changes.Count == 0 && !p.CanApply, "common: refused when a locked line follows the common settings (" + Errs(p) + ")");

        string own = head + "\"lines\":[{\"index\":0,\"text\":\"Hello World\",\"style\":{\"entrance\":\"fadeIn\",\"enter\":0.7}}]}}]}";
        var first = Plan(r.Targets, own); LyricShowCompose.Apply(first, r.Targets, new Hooks().Get());
        var t = Targets(r, new List<LyricLineLock> { L(r, 0, 0) });
        string locked = Line(r, 0, 0), follower = Line(r, 0, 1);
        var p2 = Plan(t, common);
        T.Ok(r.En.lines[0].customStyle && p2.Errors.Count == 0 && p2.Rejected.Count == 0 && p2.CanApply, "common: allowed when the locked line has its own style (" + Errs(p2) + ")");
        var res = LyricShowCompose.Apply(p2, t, new Hooks().Get());
        T.Ok(res.Applied && Line(r, 0, 0) == locked && Line(r, 0, 1) != follower && Math.Abs(r.En.stagger - .09f) < 1e-5f, "common apply: the locked line keeps its values, the unlocked line follows the new common value");
    }

    // The effective result is checked, not only the items: another line's placement that moves a locked line refuses the plan.
    static void CrossLine()
    {
        var r = ShowTests.MakeRig();
        r.Typo.lines.Add(new LyricLineLayout { trackIndex = 0, lineIndex = 0, preset = LyricLayoutPreset.Layered });
        string before = r.State();
        const string head = "{\"schema\":\"lyricparticlelive.show/1\",\"typography\":{\"lines\":[";
        string layered = head + "{\"track\":1,\"line\":0,\"text\":\"こんにちは世界\",\"preset\":\"layered\"}]}}";
        var free = Plan(r.Targets, layered);
        T.Ok(free.Errors.Count == 0 && free.CanApply, "cross-line: without a lock the layered pair is a normal change (" + Errs(free) + ")");
        var p = Plan(Targets(r, new List<LyricLineLock> { L(r, 0, 0) }), layered);
        T.Ok(p.Rejected.Count == 0 && p.Errors.Any(e => e.Contains("保護された行") && e.Contains("トラック0 行0")) && !p.CanApply && p.Changes.Count == 0 && r.State() == before,
            "cross-line: the answer never names the locked line, but stacking another line with it moves it -> refused, nothing changed (" + Errs(p) + ")");
        string apart = head + "{\"track\":1,\"line\":1,\"text\":\"光の向こうへ\",\"preset\":\"left\"}]}}";
        var ok = Plan(Targets(r, new List<LyricLineLock> { L(r, 0, 0) }), apart);
        T.Ok(ok.Errors.Count == 0 && ok.CanApply, "cross-line: a placement that does not touch the locked line passes (" + Errs(ok) + ")");
    }

    // Re-propose only chosen lines: everything else in the answer is refused; the areas can be narrowed too.
    static void Scoped()
    {
        var r = ShowTests.MakeRig(); string json = ShowTests.Valid(r);
        var t = Targets(r, new List<LyricLineLock>(), new List<LyricLineLock> { L(r, 0, 1) });
        string ja0 = Line(r, 1, 0), ja1 = Line(r, 1, 1), en0 = Line(r, 0, 0), en1 = Line(r, 0, 1), fusion = Program.Dump(r.Fusion), spatial = Program.Dump(r.Spatial), stage = Program.Dump(r.Typo.stage);
        var p = Plan(t, json);
        T.Ok(p.Errors.Count == 0 && p.CanApply && Rejected(p, "動き トラック1 行0") && Rejected(p, "配置 トラック1 行0") && Rejected(p, "direction.common") && Rejected(p, "typography.stage") && Rejected(p, "budget / inkDensity") && Rejected(p, "spatialFx"),
            "scope: items outside the chosen line and all shared settings are refused (" + Errs(p) + " / " + string.Join(" / ", p.Rejected.Select(x => x.What).ToArray()) + ")");
        T.Ok(p.Changes.Count > 0 && p.Changes.All(c => c.Scope.Contains("Shine on us") || c.Scope.Contains("行 2")) && p.Count("direction") > 0 && p.Count("typography") > 0 && p.Count("visual") > 0 && p.Count("particles") == 0 && p.Count("spatialFx") == 0,
            "scope: every diff row is for the chosen line (" + string.Join(" / ", p.Changes.Select(c => c.Area + ":" + c.Scope).Distinct().ToArray()) + ")");
        var res = LyricShowCompose.Apply(p, t, new Hooks().Get());
        T.Ok(res.Applied && Line(r, 1, 0) == ja0 && Line(r, 1, 1) == ja1 && Line(r, 0, 0) == en0 && Line(r, 0, 1) != en1 && Program.Dump(r.Fusion) == fusion && Program.Dump(r.Spatial) == spatial && Program.Dump(r.Typo.stage) == stage,
            "scope apply: only the chosen line changed");

        var r2 = ShowTests.MakeRig();
        var t2 = Targets(r2, new List<LyricLineLock>(), new List<LyricLineLock> { L(r2, 0, 1) }); t2.Guard.Direction = false; t2.Guard.Typography = false;
        var p2 = Plan(t2, ShowTests.Valid(r2));
        T.Ok(p2.Errors.Count == 0 && p2.Changes.Count > 0 && p2.Changes.All(c => c.Area == "visual") && Rejected(p2, "tracks（トラック0の動き）") && Rejected(p2, "typography（配置）"), "scope areas: only the look of the chosen line is planned (" + Errs(p2) + ")");

        var r3 = ShowTests.MakeRig();
        var t3 = Targets(r3, new List<LyricLineLock> { L(r3, 0, 1) }, new List<LyricLineLock> { L(r3, 0, 1) });
        var p3 = Plan(t3, ShowTests.Valid(r3));
        T.Ok(p3.Errors.Count == 0 && p3.Changes.Count == 0 && !p3.CanApply && Rejected(p3, "動き トラック0 行1"), "scope + lock: a locked line stays locked even when it is chosen");
    }

    // A plan belongs to the locks it was made under; the apply records Undo for what it touches and restores everything on a failure.
    static void StaleAndUndo()
    {
        var r = ShowTests.MakeRig(); string json = ShowTests.Valid(r);
        var t = Targets(r, new List<LyricLineLock> { L(r, 0, 1) });
        var p = Plan(t, json); string before = r.State();
        var other = LyricShowCompose.Apply(p, Targets(r, new List<LyricLineLock> { L(r, 0, 1), L(r, 1, 0) }), new Hooks().Get());
        var none = LyricShowCompose.Apply(p, r.Targets, new Hooks().Get());
        T.Ok(!other.Applied && !none.Applied && r.State() == before, "stale: a plan is refused when the locks changed after validation (nothing applied)");
        var fail = new Hooks { Fail = "typography" }; var broken = LyricShowCompose.Apply(p, t, fail.Get());
        T.Ok(!broken.Applied && r.State() == before, "undo: a failure in the middle restores every object");
        var h = new Hooks(); var res = LyricShowCompose.Apply(p, t, h.Get());
        T.Ok(res.Applied && h.Undo.Contains(r.Ja) && h.Undo.Contains(r.Typo) && !h.Undo.Contains(r.En) && !h.Undo.Contains(r.Fusion) && !h.Undo.Contains(r.Vis),
            "undo: recorded for exactly the objects the guarded apply touches (the locked track's song, the look and the particle settings are not among them)");
    }

    // Locks are (track, line) + the lyric text: they follow an inserted line, and a lock that cannot be identified blocks planning.
    static void Reconcile()
    {
        var r = ShowTests.MakeRig();
        var locks = new List<LyricLineLock> { L(r, 0, 1), L(r, 0, 1) };
        var inserted = new LyricLine { text = "New first line", start = 0, end = 1 }; inserted.SyncCharacters();
        r.En.lines.Insert(0, inserted);
        var broken = LyricShowGuard.Reconcile(r.Perf, locks);
        T.Ok(broken.Count == 0 && locks.Count == 1 && locks[0].line == 2 && locks[0].track == 0, "reconcile: the lock follows its line after an insert, duplicates are dropped");
        var g = LyricShowGuard.Build(r.Perf, locks, null);
        T.Ok(g.IsLocked(0, 2) && !g.IsLocked(0, 1) && !g.IsLocked(1, 2) && !g.Protected(1, 1), "reconcile: the guard protects the moved line of that track only");
        r.En.lines[2].text = "Shine on me"; r.En.lines[2].SyncCharacters();
        var t = r.Targets; t.Guard = LyricShowGuard.Build(r.Perf, locks, null);
        T.Ok(t.Guard.Broken.Count == 1 && !t.Guard.IsLocked(0, 2) && locks.Count == 1, "reconcile: a changed lyric makes the lock unresolved (kept for the user, not silently dropped)");
        var p = LyricShowCompose.Plan(t, ShowTests.Doc("{\"schema\":\"lyricparticlelive.show/1\",\"visual\":{\"lines\":[{\"track\":1,\"line\":0,\"text\":\"こんにちは世界\",\"glow\":1.2}]}}"), false, "k");
        T.Ok(p.Errors.Any(e => e.Contains("行ロックの不整合")) && !p.CanApply, "reconcile: nothing can be planned while a lock is unresolved");
        var same = new List<LyricLineLock> { new LyricLineLock { track = 1, line = 5, text = "光の向こうへ", start = 4 } };
        T.Ok(LyricShowGuard.Reconcile(r.Perf, same).Count == 0 && same[0].line == 1, "reconcile: an out-of-range index is found again by its text");
    }

    static void Prompt()
    {
        var r = ShowTests.MakeRig();
        var t = Targets(r, new List<LyricLineLock> { L(r, 1, 1) }, new List<LyricLineLock> { L(r, 0, 1), L(r, 1, 1) });
        t.Guard.Instruction = "もっと大胆な登場に"; t.Guard.Concept = "静かな導入から光のサビへ";
        var pr = LyricShowPrompt.Build(t, new MoodPromptRequest { Impression = "x" });
        T.Ok(pr.Ok && pr.Text.Contains("選択した行だけの再提案") && pr.Text.Contains("もっと大胆な登場に") && pr.Text.Contains("静かな導入から光のサビへ") && pr.Text.Contains("\"targets\"") && pr.Text.Contains("ロック済みの行（変更禁止）") && pr.Text.Contains("track 1 / line 1「光の向こうへ」")
             && !pr.Text.Contains("## 曲全体の演出構成"), "prompt: the limited re-proposal names its lines, the instruction, the concept and the locked line (" + string.Join(" | ", pr.Errors.ToArray()) + ")");
        int at = pr.Text.IndexOf("\"targets\"", StringComparison.Ordinal);
        string block = pr.Text.Substring(at, pr.Text.IndexOf("```", at, StringComparison.Ordinal) - at);
        T.Ok(block.Contains("Shine on us") && !block.Contains("光の向こうへ") && block.Contains("\"entrance\""), "prompt: the target list has the editable line with its current values, not the locked one");

        // the generated example obeys the rules it explains
        var ex = LyricJsonWriter.Write(LyricShowPrompt.Example(t, r.Perf, new List<int> { 0, 1 }, t.Guard));
        var p = Plan(t, ex);
        T.Ok(p.Errors.Count == 0 && p.Rejected.Count == 0 && p.CanApply, "prompt: the example passes the guard without a refused item (" + Errs(p) + " / " + string.Join(" / ", p.Rejected.Select(x => x.What).ToArray()) + ")");

        var lockedOnly = Targets(r, new List<LyricLineLock> { L(r, 0, 0) });
        var pl = LyricShowPrompt.Build(lockedOnly, new MoodPromptRequest { Impression = "x" });
        T.Ok(pl.Ok && pl.Text.Contains("ロック済みの行（変更禁止）") && pl.Text.Contains("track 0 / line 0「Hello World」") && pl.Text.Contains("common を変更できないトラック") && pl.Text.Contains("## 曲全体の演出構成") && !pl.Text.Contains("選択した行だけの再提案"),
            "prompt: with locks only, the whole-show prompt lists the locked lines and the frozen common settings");
        var pe = Plan(lockedOnly, LyricJsonWriter.Write(LyricShowPrompt.Example(lockedOnly, r.Perf, new List<int> { 0, 1 }, lockedOnly.Guard)));
        T.Ok(pe.Errors.Count == 0 && pe.Rejected.Count == 0, "prompt: the whole-show example avoids the locked line (" + Errs(pe) + ")");

        var nothing = Targets(r, new List<LyricLineLock> { L(r, 0, 1) }, new List<LyricLineLock> { L(r, 0, 1) });
        T.Ok(!LyricShowPrompt.Build(nothing, new MoodPromptRequest()).Ok, "prompt: no editable line -> an error instead of a prompt");
        var plain = LyricShowPrompt.Build(r.Targets, new MoodPromptRequest { Impression = "x" });
        var inactive = Targets(r, new List<LyricLineLock>());
        T.Ok(plain.Ok && LyricShowPrompt.Build(inactive, new MoodPromptRequest { Impression = "x" }).Text == plain.Text, "prompt: without locks the prompt is unchanged");
    }
}
