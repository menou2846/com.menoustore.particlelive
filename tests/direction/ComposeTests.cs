using System;
using System.Collections.Generic;
using System.Linq;
using LyricParticleLive;
using UnityEngine;

// AI Director V2 Phase 2: mood/1 + show/1 composition (explicit values win), the exact change list with sources, the readable preview,
// and the transactional apply (nothing partial on any failure, stale plans refused). The window itself needs Unity and is not covered here.
static class ComposeTests
{
    sealed class Fake
    {
        public readonly List<UnityEngine.Object> Created = new List<UnityEngine.Object>(), Deleted = new List<UnityEngine.Object>(), Undo = new List<UnityEngine.Object>(), Dirty = new List<UnityEngine.Object>();
        public string FailStep, FailCreate;
        public ShowApplyHooks Hooks()
        {
            return new ShowApplyHooks
            {
                RecordUndo = os => Undo.AddRange(os),
                CreateAsset = (o, kind) => { if (kind == FailCreate) return false; Created.Add(o); return true; },
                DeleteAsset = o => Deleted.Add(o),
                SetDirty = o => Dirty.Add(o),
                Step = s => { if (FailStep != null && s == FailStep) throw new InvalidOperationException("injected failure at " + s); }
            };
        }
    }

    const string Mood = "\"mood\":{\"sections\":[{\"start\":0,\"end\":8,\"energy\":0.9,\"kind\":\"chorus\",\"motion\":\"bloom\"}]}";
    static string WithMood(string json) { return ShowTests.V(json, "\"tracks\":[", Mood + ",\"tracks\":["); }

    static ShowCompositePlan Plan(ShowTests.Rig r, string json, bool mood = true, HashSet<int> selected = null)
    {
        var t = r.Targets; t.SelectedTracks = selected;
        return LyricShowCompose.Plan(t, ShowTests.Doc(json), mood, json);
    }
    static ShowApplyResult Apply(ShowTests.Rig r, ShowCompositePlan p, Fake f, HashSet<int> selected = null)
    {
        var t = r.Targets; t.SelectedTracks = selected;
        return LyricShowCompose.Apply(p, t, f.Hooks());
    }
    static string Export(LyricSong s) { return LyricDirectionPlanner.Export(s); }
    static JsonObject LineStyle(LyricSong s, int line)
    {
        var root = (JsonObject)LyricJsonReader.Parse(Export(s));
        foreach (JsonObject l in (List<object>)root["lines"]) if ((int)(double)l["index"] == line && l.Contains("style")) return (JsonObject)l["style"];
        return new JsonObject();
    }

    public static void Run()
    {
        FullApply();
        MoodPriority();
        Reapply();
        Failures();
        Selection();
        PreviewTests();
        EchoTests();
    }

    // 2.1 Echo Typography through show/1: parse -> plan (clone) -> apply. Omitted = keep, [] = remove, only the named line changes.
    static void EchoTests()
    {
        const string head = "{\"schema\":\"lyricparticlelive.show/1\",\"typography\":{\"lines\":[";
        string echo2 = head + "{\"track\":0,\"line\":1,\"text\":\"Shine on us\",\"echo\":[{\"offset\":[1.2,0.75,2.2],\"scale\":1.6,\"delay\":0.35,\"alpha\":0.2},{\"offset\":[-1.5,1.9,4.5],\"alpha\":0.1}]}]}}";
        var parsed = LyricShowSchema.Parse(echo2);
        T.Ok(parsed.Ok && parsed.Doc.TypographyLines[0].Echo.Count == 2, "echo json: typography.lines[].echo parses (" + string.Join(" | ", parsed.Errors.ToArray()) + ")");
        T.Ok(!LyricShowSchema.Parse(echo2.Replace("\"alpha\":0.2", "\"alpha\":0.9")).Ok && !LyricShowSchema.Parse(echo2.Replace("\"delay\":0.35", "\"blink\":1")).Ok
             && !LyricShowSchema.Parse(echo2.Replace("\"alpha\":0.1}]", "\"alpha\":0.1},{},{},{}]")).Ok, "echo json: alpha range, unknown keys and more than 3 copies are refused");

        var rig = ShowTests.MakeRig();
        rig.Typo.lines.Add(new LyricLineLayout { trackIndex = 1, lineIndex = 0, preset = LyricLayoutPreset.Left, echoEnabled = true, echoes = new List<LyricEchoCopy> { LyricEchoCopy.Default(0) } });   // a manual echo elsewhere
        string other = Program.Dump(rig.Typo.Find(1, 0)), stateBefore = rig.State();
        var p = Plan(rig, echo2, false);
        var line = p.Show.Typography.Find(0, 1);
        T.Ok(p.Show.Errors.Count == 0 && line.HasEcho && line.echoes.Count == 2 && Math.Abs(line.echoes[1].scale - LyricEchoCopy.Default(1).scale) < 1e-4f && Math.Abs(line.echoes[1].alpha - .1f) < 1e-4f, "echo plan: copies with defaults for omitted fields");
        T.Ok(p.Show.Changes.Any(c => c.Area == "typography" && c.Field == "echo") && rig.State() == stateBefore, "echo plan: a diff row, and the proposal stays apart from the live settings");
        var res = Apply(rig, p, new Fake());
        T.Ok(res.Applied && rig.Typo.Find(0, 1).HasEcho && Program.Dump(rig.Typo.Find(1, 0)) == other && rig.Typo.Find(0, 1).preset == LyricLayoutPreset.Default, "echo apply: only the named line gets the echo; the other line's manual echo is kept");

        var keep = Plan(rig, head + "{\"track\":0,\"line\":1,\"text\":\"Shine on us\",\"scale\":1.1}]}}", false);
        T.Ok(keep.Show.Typography.Find(0, 1).echoes.Count == 2 && !keep.Show.Changes.Any(c => c.Field == "echo"), "echo plan: a line without \"echo\" keeps its copies");
        var rm = Plan(rig, head + "{\"track\":0,\"line\":1,\"text\":\"Shine on us\",\"echo\":[]}]}}", false);
        var rl = rm.Show.Typography.Find(0, 1);
        T.Ok(!rl.HasEcho && rl.echoes.Count == 0 && rm.Show.Typography.Find(1, 0).HasEcho, "echo plan: \"echo\": [] removes only that line's echo");
        var copy = rig.Typo.Clone();
        T.Ok(Program.Dump(copy) == Program.Dump(rig.Typo) && !ReferenceEquals(copy.Find(0, 1).echoes[0], rig.Typo.Find(0, 1).echoes[0]), "echo: typography Clone deep-copies the copies");
    }

    static void FullApply()
    {
        var rig = ShowTests.MakeRig(); string json = ShowTests.Valid(rig);
        string enBefore = Export(rig.En), jaBefore = Export(rig.Ja);
        var plan = Plan(rig, json);
        T.Ok(plan.Errors.Count == 0 && plan.CanApply && plan.Mood == null, "compose: the reference show plans (" + string.Join(" | ", plan.Errors.ToArray()) + ")");
        T.Ok(plan.Count("direction") > 0 && plan.Count("typography") > 0 && plan.Count("visual") > 0 && plan.Count("particles") > 0 && plan.Count("spatialFx") > 0, "compose: the change list covers all five areas");
        var f = new Fake(); var res = Apply(rig, plan, f);
        T.Ok(res.Applied && res.Errors.Count == 0 && new[] { "direction", "particles", "typography", "visual", "spatialFx" }.All(a => res.Areas.Contains(a)), "compose: one apply reaches Direction / Typography / Visual / Particle Fusion / Spatial FX (" + string.Join(" | ", res.Errors.ToArray()) + ")");
        T.Ok(f.Undo.Contains(rig.En) && f.Undo.Contains(rig.Ja) && f.Undo.Contains(rig.Typo) && f.Undo.Contains(rig.Vis) && f.Undo.Contains(rig.Fusion) && f.Undo.Contains(rig.Spatial), "compose: every object that changes is handed to Undo before it is changed");
        T.Ok(f.Created.Count == 0 && f.Dirty.Count >= 6, "compose: no asset is created when the settings exist; the changed ones are marked dirty");

        // EN and JA keep different directions; nothing of another area is lost
        string en = Export(rig.En), ja = Export(rig.Ja);
        T.Ok(en != enBefore && ja != jaBefore && en.Contains("assemble3D") && en.Contains("helix") && !en.Contains("fadeIn") && ja.Contains("fadeIn") && ja.Contains("fadeOut") && !ja.Contains("assemble3D") && !ja.Contains("helix"), "compose: EN and JA keep their own, different directions");
        T.Ok(Math.Abs(LineStyle(rig.En, 1).Contains("radius") ? (double)LineStyle(rig.En, 1)["radius"] - 0.5 : 9) < 1e-6 && Math.Abs((double)LineStyle(rig.Ja, 0)["radius"] - 0.5) > 1e-6, "compose: EN's helix radius is on EN only");
        T.Ok(rig.Typo.Find(0, 1).preset == LyricLayoutPreset.Diagonal && rig.Typo.Find(0, 1).emphasis.Count == 1 && rig.Typo.Find(1, 0).preset == LyricLayoutPreset.VerticalLeft && rig.Typo.Find(1, 0).positionOverride && Math.Abs(rig.Typo.stage.avatarHeight - 1.7f) < 1e-4f, "compose: typography of both tracks (EN diagonal, JA vertical) and the stage");
        T.Ok(rig.Vis.Find(0, 1).glow == 1.5f && rig.Vis.Find(0, 1).chars.Count == 1 && rig.Vis.Find(1, 0) == null, "compose: visual of EN only, per-character value");
        T.Ok(rig.Fusion.layers.First(l => l.name == rig.Layer0).count == 7 && rig.Fusion.budgetPreset == LyricParticleBudgetPreset.Balanced && rig.Fusion.accents.Count == 1, "compose: particle layer value, budget and accent");
        T.Ok(rig.Spatial.events.Count == 3 && rig.Spatial.events.Any(e => e.label == "hand") && rig.Spatial.events.Any(e => e.label == "circle" && e.radius == 2.2f), "compose: spatial events (hand-made one kept)");
        T.Ok(rig.Typo.performance == rig.Perf && rig.Vis.performance == rig.Perf, "compose: references to other assets are never replaced by the apply");

        // settings that don't exist yet are created (and only then)
        var bare = ShowTests.MakeRig(); bare.Typo = null; bare.Vis = null; bare.Spatial = null;
        var bp = Plan(bare, ShowTests.Valid(bare)); var bf = new Fake(); var br = Apply(bare, bp, bf);
        T.Ok(br.Applied && bf.Created.Count == 3 && bf.Created.OfType<LyricTypographySettings>().Count() == 1 && bf.Created.OfType<LyricVisualSettings>().Count() == 1 && bf.Created.OfType<LyricSpatialFxSettings>().Count() == 1, "compose: missing Typography / Visual / Spatial settings are created through the hook");
        T.Ok(bf.Created.OfType<LyricVisualSettings>().First().typography == bf.Created.OfType<LyricTypographySettings>().First() && bf.Created.OfType<LyricTypographySettings>().First().performance == bare.Perf, "compose: a created Visual setting is linked to the created Typography setting");
        var nohook = ShowTests.MakeRig(); nohook.Typo = null;
        var nh = LyricShowCompose.Apply(Plan(nohook, ShowTests.Valid(nohook)), nohook.Targets, new ShowApplyHooks());
        T.Ok(!nh.Applied && nh.Errors.Count == 1, "compose: without a way to create assets the apply refuses (and changes nothing)");
    }

    static void MoodPriority()
    {
        // mood/1 alone
        var m = ShowTests.MakeRig();
        string moodOnly = "{\"schema\":\"lyricparticlelive.show/1\"," + Mood + "}";
        var mp = Plan(m, moodOnly);
        T.Ok(mp.Errors.Count == 0 && mp.Mood != null && mp.CanApply && mp.Changes.All(c => c.Source == "mood") && mp.Count("direction") > 0, "mood: a show document with only a mood section applies the mood policy (" + string.Join(" | ", mp.Errors.ToArray()) + ")");
        var mf = new Fake(); T.Ok(Apply(m, mp, mf).Applied, "mood: mood-only apply");
        var moodStyle = LineStyle(m.En, 1);
        T.Ok(moodStyle.Keys.Count > 0, "mood: the policy gave EN line 2 some direction values");

        // mood + explicit show values on the same line: the explicit value wins, the rest of the mood policy stays
        var r = ShowTests.MakeRig();
        string both = "{\"schema\":\"lyricparticlelive.show/1\"," + Mood + ",\"tracks\":[{\"track\":0,\"direction\":{\"lines\":[{\"index\":1,\"text\":\"Shine on us\",\"style\":{\"entrance\":\"fadeIn\",\"turns\":2.5}}]}}],"
            + "\"particles\":{\"accents\":[{\"start\":4,\"end\":8,\"hdrBoost\":3}]}}";
        var bp = Plan(r, both);
        T.Ok(bp.Errors.Count == 0 && bp.CanApply, "mood: mood + explicit plans (" + string.Join(" | ", bp.Errors.ToArray()) + ")");
        var entrance = bp.Changes.FirstOrDefault(c => c.Area == "direction" && c.Field == "entrance" && c.Scope.Contains("トラック0") && c.Scope.Contains("index 1"));
        T.Ok(entrance != null && (entrance.Source == "override" || entrance.Source == "explicit"), "mood: the entrance change is attributed to the explicit value");
        T.Ok(bp.Changes.Any(c => c.Area == "direction" && c.Source == "mood"), "mood: values only the mood policy set stay marked as mood");
        var br = Apply(r, bp, new Fake());
        T.Ok(br.Applied, "mood: mood + explicit apply (" + string.Join(" | ", br.Errors.ToArray()) + ")");
        var style = LineStyle(r.En, 1);
        T.Ok((string)style["entrance"] == "fadeIn" && Math.Abs((double)style["turns"] - 2.5) < 1e-6, "mood: the explicit entrance / turns beat the mood values");
        bool rest = true;
        foreach (string k in moodStyle.Keys) if (k != "entrance" && k != "turns" && (!style.Contains(k) || LyricJsonWriter.Write(style[k]) != LyricJsonWriter.Write(moodStyle[k]))) rest = false;
        T.Ok(rest, "mood: every other value the mood policy set is kept (not reset by the explicit block)");
        T.Ok((string)moodStyle["entrance"] != "fadeIn" ? bp.Overrides.Any(o => o.Contains("entrance")) && entrance.Source == "override" : true, "mood: replacing a mood value is listed as an override");

        // particles: the mood accents / thinning and the explicit accent are all there; the explicit hdrBoost is the written one
        T.Ok(r.Fusion.accents.Any(a => Math.Abs(a.start - 4) < 1e-4f && Math.Abs(a.end - 8) < 1e-4f && Math.Abs(a.hdrBoost - 3) < 1e-4f), "mood: the explicit accent value is used exactly");

        // applying mood and show one after the other equals the merged document
        var fresh = ShowTests.MakeRig();
        var moodPlan = LyricMoodDirector.Plan(LyricShowCompose.MoodTargets(fresh.Perf, null), fresh.Fusion, ShowTests.Doc("{\"schema\":\"lyricparticlelive.show/1\"," + Mood + "}").Mood);
        var moodDoc = moodPlan.Targets[0].Doc; var showDoc = ShowTests.Doc(both).Tracks[0].Direction;
        var seq1 = UnityEngine.Object.Instantiate(fresh.En); var seq2 = UnityEngine.Object.Instantiate(fresh.En);
        LyricDirectionPlanner.ApplyChecked(seq1, moodDoc, null); LyricDirectionPlanner.ApplyChecked(seq1, showDoc, null);
        LyricDirectionPlanner.ApplyChecked(seq2, LyricShowPlanner.MergeDirection(moodDoc, showDoc), null);
        T.Ok(Program.Dump(seq1) == Program.Dump(seq2), "mood: applying mood then show equals applying the merged document");

        // the mood switch
        var off = Plan(ShowTests.MakeRig(), both, false);
        T.Ok(off.Mood == null && off.Errors.Count == 0 && off.Changes.All(c => c.Source == "explicit") && off.Unapplied.Any(u => u.What.Contains("mood") && u.Why.Contains("OFF")), "mood: switched off, the mood section is reported as not applied");
    }

    static void Reapply()
    {
        foreach (bool mood in new[] { false, true })
        {
            var r = ShowTests.MakeRig();
            string json = mood ? WithMood(ShowTests.Valid(r)) : ShowTests.Valid(r);
            var p = Plan(r, json, mood);
            T.Ok(p.Errors.Count == 0 && p.CanApply && Apply(r, p, new Fake()).Applied, "reapply: first apply (mood " + mood + ") " + string.Join(" | ", p.Errors.ToArray()));
            var again = Plan(r, json, mood);
            T.Ok(again.Errors.Count == 0 && again.Changes.Count == 0 && !again.CanApply, "reapply: planning the same document after applying has no changes (mood " + mood + ", " + again.Changes.Count + ": " + string.Join(", ", again.Changes.Take(3).Select(c => c.Area + "/" + c.Field).ToArray()) + ")");
            string state = r.State();
            var second = Apply(r, again, new Fake());
            T.Ok(!second.Applied && r.State() == state, "reapply: applying a plan without changes does nothing (mood " + mood + ")");
        }
    }

    static void Failures()
    {
        string good = ShowTests.Valid(ShowTests.MakeRig());
        // invalid data never reaches the objects
        foreach (var bad in new[] {
            ShowTests.V(good, "\"text\":\"Shine on us\",\"preset\"", "\"text\":\"Shine on U\",\"preset\""),
            ShowTests.V(good, "{\"track\":1,\"line\":0,\"text\":\"こんにちは世界\",\"preset\"", "{\"track\":9,\"line\":0,\"text\":\"こんにちは世界\",\"preset\""),
            ShowTests.V(good, "\"index\":0,\"char\":\"S\",\"scale\":1.8", "\"index\":0,\"char\":\"X\",\"scale\":1.8") })
        {
            var r = ShowTests.MakeRig(); string before = r.State();
            var p = Plan(r, bad); var res = Apply(r, p, new Fake());
            T.Ok(p.Errors.Count > 0 && !p.CanApply && p.Changes.Count == 0 && !res.Applied && r.State() == before, "failure: invalid reference / lyric mismatch is refused, nothing changes");
        }

        // a failure in the middle of the apply restores everything
        foreach (string step in new[] { "particles", "typography", "visual", "spatialFx", "done" })
        {
            var r = ShowTests.MakeRig(); string json = ShowTests.Valid(r); string before = r.State(); string enBefore = Export(r.En);
            var p = Plan(r, json); var f = new Fake { FailStep = step };
            var res = Apply(r, p, f);
            T.Ok(p.CanApply && !res.Applied && res.Errors.Count == 1 && res.Errors[0].Contains("元に戻"), "failure: injected failure at '" + step + "' is reported");
            T.Ok(r.State() == before && Export(r.En) == enBefore, "failure: after a failure at '" + step + "' every object is exactly as before (songs, typography, visual, fusion, spatial)");
        }
        {   // the first step (a song's direction) failing
            var r = ShowTests.MakeRig(); string before = r.State(); var p = Plan(r, good); var f = new Fake { FailStep = "direction:ja" };
            var res = Apply(r, p, f);
            T.Ok(!res.Applied && r.State() == before, "failure: a failure after the first song changed restores that song as well");
        }
        {   // created assets are removed again
            var r = ShowTests.MakeRig(); r.Typo = null; r.Vis = null; r.Spatial = null; string before = r.State();
            var p = Plan(r, ShowTests.Valid(r)); var f = new Fake { FailStep = "spatialFx" };
            var res = Apply(r, p, f);
            T.Ok(!res.Applied && f.Created.Count == 2 && f.Deleted.Count == 2 && f.Created.All(c => f.Deleted.Contains(c)) && r.State() == before, "failure: assets created before the failure are deleted again, existing data restored");
            var r2 = ShowTests.MakeRig(); r2.Typo = null; r2.Vis = null; r2.Spatial = null; string before2 = r2.State();
            var f2 = new Fake { FailCreate = "spatialFx" };
            var res2 = Apply(r2, Plan(r2, ShowTests.Valid(r2)), f2);
            T.Ok(!res2.Applied && f2.Created.Count == 2 && f2.Deleted.Count == 2 && r2.State() == before2, "failure: an asset that cannot be created undoes the whole apply");
        }

        // stale plans: lyrics / tracks / settings / input changed after the preview
        Action<string, Action<ShowTests.Rig>> stale = (name, change) =>
        {
            var r = ShowTests.MakeRig(); var p = Plan(r, good);
            change(r); string before = r.State();
            var res = Apply(r, p, new Fake());
            T.Ok(!res.Applied && res.Errors.Count == 1 && res.Errors[0].Contains("もう一度検証") && r.State() == before, "stale: " + name + " after the preview is refused and changes nothing");
        };
        stale("a lyric changed", r => r.En.lines[0].text = "Hello there");
        stale("a line time changed", r => r.En.lines[1].end = 9);
        stale("a track was disabled", r => r.Perf.tracks[1].enabled = false);
        stale("a track offset changed", r => r.Perf.tracks[1].timeOffset = 2);
        stale("the fusion setting changed", r => r.Fusion.regionPadding = .3f);
        stale("the typography setting changed", r => r.Typo.lines.Add(new LyricLineLayout { trackIndex = 0, lineIndex = 0, preset = LyricLayoutPreset.Left }));
        stale("a spatial event was added", r => r.Spatial.events.Add(new LyricSpatialFxEvent { label = "x", start = 0, duration = 1 }));
        {
            var r = ShowTests.MakeRig(); var p = Plan(r, good); var t = r.Targets; var res = LyricShowCompose.Apply(p, t, new ShowApplyHooks());
            var r2 = ShowTests.MakeRig(); var p2 = Plan(r2, good); var t2 = r2.Targets; t2.SelectedTracks = new HashSet<int> { 0 };
            var res2 = LyricShowCompose.Apply(p2, t2, new ShowApplyHooks());
            T.Ok(res.Applied && !res2.Applied, "stale: the selection of target tracks is part of what was previewed");
        }
        T.Ok(!LyricShowCompose.Apply(null, null, null).Applied && !LyricShowCompose.Apply(new ShowCompositePlan(), ShowTests.MakeRig().Targets, null).Applied, "failure: no plan / an empty plan is refused");

        // sharing one LyricSong between tracks is stated, never silently merged
        var shared = ShowTests.MakeRig(); shared.Perf.Add(shared.En, LyricTrackRole.Other);
        var sp = Plan(shared, "{\"schema\":\"lyricparticlelive.show/1\"," + Mood + "}");
        T.Ok(!sp.CanApply && sp.Errors.Any(e => e.Contains("mood:") && e.Contains("同じ歌詞プロジェクト")), "failure: the same LyricSong in two tracks is refused for the mood policy");
        string twoDirs = ShowTests.V(ShowTests.Valid(shared), "{\"track\":1,\"direction\"", "{\"track\":2,\"direction\"").Replace("\"index\":0,\"text\":\"こんにちは世界\"", "\"index\":0,\"text\":\"Hello World\"");
        var sp2 = Plan(shared, twoDirs, false);
        T.Ok(!sp2.CanApply && sp2.Errors.Any(e => e.Contains("同じLyricSong")), "failure: the same LyricSong in two tracks is refused for explicit directions");
    }

    static void Selection()
    {
        var r = ShowTests.MakeRig(); string json = ShowTests.Valid(r); string jaBefore = Export(r.Ja);
        var sel = new HashSet<int> { 0 };
        var p = Plan(r, WithMood(json), true, sel);
        T.Ok(p.Errors.Count == 0 && p.CanApply && p.Warnings.Any(w => w.Contains("適用対象に選ばれていない")), "selection: items for an unselected track are skipped with a warning (" + string.Join(" | ", p.Errors.ToArray()) + ")");
        T.Ok(p.Changes.All(c => !c.Scope.Contains("トラック1")) && p.Changes.Any(c => c.Scope.Contains("トラック0")), "selection: the change list has no entry for the unselected track");
        var res = Apply(r, p, new Fake(), sel);
        T.Ok(res.Applied && Export(r.Ja) == jaBefore && Export(r.En).Contains("assemble3D") && r.Typo.Find(1, 0) == null && r.Typo.Find(0, 1) != null, "selection: the unselected track's lyrics project and settings are untouched");
        T.Ok(r.Spatial.events.Count == 3, "selection: events anchored to the selected track are applied");
        var none = Plan(ShowTests.MakeRig(), json, true, new HashSet<int>());
        T.Ok(!none.CanApply && none.Errors.Count == 1, "selection: no track selected is an error");
        // a re-plan with the same selection is stable
        var again = Plan(r, WithMood(json), true, sel);
        T.Ok(again.Errors.Count == 0 && again.Changes.Count == 0, "selection: re-planning with the same selection has no changes (" + again.Changes.Count + ")");
    }

    static void PreviewTests()
    {
        var r = ShowTests.MakeRig();
        string json = ShowTests.V(WithMood(ShowTests.Valid(r)), "\"notes\":\"n\"", "\"notes\":\"秘密のメモXYZ\"");
        var p = Plan(r, json);
        var pv = LyricShowPreview.Build(p, r.Targets);
        T.Ok(p.CanApply && pv.AiNotes == "秘密のメモXYZ", "preview: the AI's own text is kept apart");
        Func<ShowPreviewRow, string> txt = row => row.Text;
        var all = pv.Timeline.Concat(pv.Global).ToList();
        T.Ok(!all.Any(row => txt(row).Contains("XYZ")), "preview: the AI's prose never appears as if it were a setting");
        T.Ok(p.Unapplied.Any(u => u.What.Contains("XYZ") && u.Why.Contains("設定値ではありません")), "preview: the AI's prose is listed under 'not applied as values'");
        var ty = pv.Timeline.FirstOrDefault(x => x.Area == "typography" && x.Track == "en");
        T.Ok(ty != null && ty.HasTime && Math.Abs(ty.Start - 4) < 1e-4f && Math.Abs(ty.End - 8) < 1e-4f && ty.Text.Contains("斜め") && ty.Text.Contains("右寄り") && ty.Text.Contains("手前") && ty.Text.Contains("「S」×1.8"), "preview: typography row has the time range and the planned layout in words (" + (ty == null ? "none" : ty.Text) + ")");
        var ja = pv.Timeline.FirstOrDefault(x => x.Area == "typography" && x.Track == "ja");
        T.Ok(ja != null && Math.Abs(ja.Start - 0.5f) < 1e-4f && ja.Text.Contains("縦書き"), "preview: the JA track's time includes its offset");
        var dir = pv.Timeline.FirstOrDefault(x => x.Area == "direction" && x.Track == "en" && x.Text.Contains("Shine"));
        T.Ok(dir != null && dir.Text.Contains("半径 0.5") && dir.Text.Contains("回転数 1.5") && dir.Text.Contains("helix"), "preview: direction row names the helix radius / turns (" + (dir == null ? "none" : dir.Text) + ")");
        T.Ok(pv.Global.Any(x => x.Area == "direction" && x.Text.Contains("時間差 0.06")), "preview: track-wide direction defaults are listed as global");
        var acc = pv.Timeline.FirstOrDefault(x => x.Area == "particles" && x.Text.Contains("×2.5"));
        T.Ok(acc != null && acc.Start == 4 && acc.End == 8, "preview: the accent range is a timeline row");
        T.Ok(pv.Timeline.Any(x => x.Area == "spatialFx" && x.Text.Contains("魔法陣") && Math.Abs(x.Start - 3.5f) < 1e-4f && Math.Abs(x.End - 7.5f) < 1e-4f), "preview: a line-anchored spatial event is shown at its resolved time (matchLineLength)");
        T.Ok(pv.Timeline.Any(x => x.Area == "visual" && x.Text.Contains("Glow 1.5") && x.Text.Contains("「S」")), "preview: visual row shows the line and character values");
        T.Ok(pv.Timeline.Any(x => x.Area == "mood" && x.Source == "mood" && x.Start == 0 && x.End == 8), "preview: the mood policy section is a timeline row");
        T.Ok(pv.Global.Any(x => x.Area == "particles" && x.Text.Contains("balanced")) && pv.Global.Any(x => x.Text.Contains("レイヤー「" + r.Layer0 + "」") && x.Text.Contains("粒数 7")), "preview: budget and layer values are listed");
        for (int i = 1; i < pv.Timeline.Count; i++) if (pv.Timeline[i].Start < pv.Timeline[i - 1].Start) { T.Ok(false, "preview: timeline sorted"); break; }

        // not applied is never shown as applied
        var s = ShowTests.MakeRig();
        string moodSug = "{\"schema\":\"lyricparticlelive.show/1\",\"mood\":{\"sections\":[{\"start\":0,\"end\":8,\"energy\":0.5,\"motion\":\"none\"}],\"suggestions\":[{\"effect\":\"ripple\",\"start\":1,\"end\":3},{\"effect\":\"blackout\",\"start\":4,\"end\":5}]},\"typography\":{\"lines\":[{\"track\":0,\"line\":0,\"text\":\"Hello World\",\"preset\":\"left\"}]}}";
        var sp = Plan(s, moodSug);
        T.Ok(sp.Errors.Count == 0 && sp.Unapplied.Any(u => u.What.Contains("ripple") && u.Why.Contains("spatialFx")) && sp.Unapplied.Any(u => u.What.Contains("blackout") && u.Why.Contains("適用されません")), "preview: mood suggestions that are not applied are listed as not applied (" + string.Join(" | ", sp.Errors.ToArray()) + ")");
        var res = Apply(s, sp, new Fake());
        T.Ok(res.Applied && s.Spatial.events.Count == 1, "preview: and the apply really did not create them");

        // digest sanity
        var d1 = Plan(ShowTests.MakeRig(), ShowTests.Valid(ShowTests.MakeRig())).Digest; var d2 = Plan(ShowTests.MakeRig(), ShowTests.Valid(ShowTests.MakeRig())).Digest;
        T.Ok(!string.IsNullOrEmpty(d1) && d1 == d2, "digest: the same state gives the same digest");
    }
}
