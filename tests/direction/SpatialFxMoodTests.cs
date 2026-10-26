using System;
using System.Collections.Generic;
using System.Linq;
using LyricParticleLive;
using UnityEngine;

// Phase D2: AI Director (mood/1 suggestions) -> Spatial FX events. Unity-independent: conversion, defaults vs AI values, preview (read only), diff,
// all-or-nothing apply, protection of hand-made events, regression of the C1 plan / compare. The window and Undo itself need Unity and are not covered.
static class SpatialFxMoodTests
{
    const string Head = "{\"schema\":\"lyricparticlelive.mood/1\",\"sections\":[{\"start\":0,\"end\":4,\"energy\":0.5,\"motion\":\"none\"}]";
    static bool Near(float a, float b) { return Math.Abs(a - b) < 1e-4f; }

    static MoodDoc Doc(string suggestions)
    {
        var r = LyricMoodSchema.Parse(Head + ",\"suggestions\":[" + suggestions + "]}");
        if (!r.Ok) throw new Exception("test JSON invalid: " + string.Join(" / ", r.Errors.ToArray()));
        return r.Doc;
    }
    static string S(string effect, float start, float end, string note = null)
    {
        var c = System.Globalization.CultureInfo.InvariantCulture;
        return "{\"effect\":\"" + effect + "\",\"start\":" + start.ToString(c) + ",\"end\":" + end.ToString(c) + (note != null ? ",\"note\":\"" + note + "\"" : "") + "}";
    }
    static LyricSpatialFxSettings Settings(params LyricSpatialFxEvent[] events)
    {
        var s = ScriptableObject.CreateInstance<LyricSpatialFxSettings>();
        s.events.AddRange(events);
        return s;
    }
    static LyricSpatialFxEvent Manual(float start = 1, float duration = 2) { return new LyricSpatialFxEvent { label = "manual", type = LyricSpatialFxType.Ripple, start = start, duration = duration, count = 3, motion = .5f, expansion = .9f }; }
    static MoodSpatialFxPlan Plan(MoodDoc d, LyricSpatialFxSettings s, float duration = 100, bool stale = false) { return LyricMoodSpatialFx.Plan(d, s, null, duration, stale); }
    static string Snap(LyricSpatialFxSettings s) { return s.songDuration + "|" + string.Join(";", s.events.Select(e => e.aiKey + "," + e.label + "," + e.type + "," + e.start + "," + e.duration + "," + e.position.x + "," + e.position.y + "," + e.position.z + "," + e.radius + "," + e.color.r).ToArray()); }

    public static void Run()
    {
        ConversionTests();
        PreviewApplyTests();
        ProtectionTests();
        RegressionTests();
    }

    static void ConversionTests()
    {
        var s = Settings();
        var p = Plan(Doc(S("ripple", 12, 16, "余韻で波紋")), s);
        T.Ok(p.CanApply && p.Rows.Count == 1 && p.Rows[0].Change == MoodSpatialFxChange.Add, "d2: a ripple suggestion becomes an Add");
        var e = p.Rows[0].Event;
        T.Ok(e.type == LyricSpatialFxType.Ripple && Near(e.start, 12) && Near(e.duration, 4) && e.anchor == LyricSpatialFxAnchor.Absolute, "d2: ripple time and duration come from start / end");
        var d = LyricMoodSpatialFx.Defaults(LyricSpatialFxType.Ripple);
        T.Ok(e.position.y == d.position.y && e.rotation.x == 90 && e.radius == d.radius && e.count == 3 && e.color.b == d.color.b, "d2: ripple uses the explicit default look (floor, X=90)");
        T.Ok(p.Rows[0].Note == "余韻で波紋", "d2: the AI's note is kept as the AI's own text");

        var c = Plan(Doc(S("magicCircle", 8, 12)), s).Rows[0].Event;
        T.Ok(c.type == LyricSpatialFxType.MagicCircle && Near(c.start, 8) && Near(c.duration, 4) && c.count == 6 && c.rotation.x == 0 && c.position.y > 1, "d2: magic circle converts with its own defaults (upright)");

        var multi = Plan(Doc(S("ripple", 2, 4) + "," + S("magicCircle", 5, 9) + "," + S("ripple", 20, 22)), s);
        T.Ok(multi.CanApply && multi.Rows.Count == 3 && multi.Result.Count == 3 && multi.Suggestions == 3, "d2: several suggestions");
        var same = Plan(Doc(S("ripple", 3, 5) + "," + S("magicCircle", 3, 6) + "," + S("ripple", 3, 4)), s);
        T.Ok(same.CanApply && same.Rows.Select(r => r.Key).Distinct().Count() == 3, "d2: events at the same time get distinct keys");
        T.Ok(same.Warnings.Any(w => w.Contains("同じ種類・同じ開始時刻")), "d2: same type + same start is warned about (identical default placement)");
        T.Ok(Plan(Doc(S("ripple", 3, 5) + "," + S("magicCircle", 3, 6)), s).Warnings.All(w => !w.Contains("同じ種類")), "d2: different types at the same time are fine");

        // AI values vs defaults: the row says exactly which fields are AI-specified
        var row = multi.Rows[0];
        T.Ok(row.AiFields.SequenceEqual(LyricMoodSpatialFx.AiFieldNames) && row.DefaultFields.SequenceEqual(LyricMoodSpatialFx.DefaultFieldNames), "d2: AI-specified and default fields are listed separately");
        T.Ok(row.DefaultFields.Contains("位置") && row.DefaultFields.Contains("色") && !row.AiFields.Contains("位置") && !row.AiFields.Contains("色"), "d2: position / colour are never presented as AI values");
        T.Ok(row.Event.aiKey == row.Key && row.Key.StartsWith("ripple|2|"), "d2: the event carries the key of its suggestion");

        // deterministic
        var again = Plan(Doc(S("ripple", 2, 4) + "," + S("magicCircle", 5, 9) + "," + S("ripple", 20, 22)), Settings());
        T.Ok(Snap(Settings(multi.Result.ToArray())) == Snap(Settings(again.Result.ToArray())), "d2: same input gives the same events");

        // rejections
        T.Ok(Plan(Doc(S("ripple", 90, 120)), s, 100).Errors.Any(m => m.Contains("曲の長さ")), "d2: end beyond the song is rejected");
        T.Ok(Plan(Doc(S("ripple", 100, 101)), s, 100).Errors.Any(m => m.Contains("以降")), "d2: start at / after the song end is rejected");
        T.Ok(Plan(Doc(S("ripple", 5, 5.05f)), s).Errors.Any(m => m.Contains("長さ")), "d2: too short is rejected");
        T.Ok(Plan(Doc(S("ripple", 5, 80)), s).Errors.Any(m => m.Contains("長さ")), "d2: too long is rejected");
        T.Ok(Plan(Doc("{\"effect\":\"ripple\"}"), s).Errors.Any(m => m.Contains("start")), "d2: a suggestion without a time is rejected");
        T.Ok(!LyricMoodSchema.Parse(Head + ",\"suggestions\":[{\"effect\":\"ripple\",\"start\":5,\"end\":3}]}").Ok, "d2: end before start is already rejected by mood/1");
        T.Ok(!LyricMoodSchema.Parse(Head + ",\"suggestions\":[{\"effect\":\"ripple\",\"start\":\"x\",\"end\":3}]}").Ok, "d2: a non-numeric time is rejected by mood/1");
        var ignored = Plan(Doc(S("trail", 1, 3) + "," + S("blackout", 1, 3) + "," + S("laserShow", 1, 3)), s);
        T.Ok(ignored.Suggestions == 0 && ignored.Rows.Count == 0 && !ignored.CanApply && ignored.Errors.Count == 0, "d2: trail / blackout / unknown ids are not converted and not errors");
        var mixed = Plan(Doc(S("ripple", 2, 4) + "," + S("trail", 6, 8)), s);
        T.Ok(mixed.Rows.Count == 1 && mixed.Rows[0].Event.type == LyricSpatialFxType.Ripple, "d2: only ripple / magicCircle are taken from a mixed list");
        T.Ok(!Plan(null, s).CanApply && Plan(null, s).Errors.Count == 1, "d2: no document = nothing to do");
        var none = Plan(Doc(S("ripple", 2, 4)), null);
        T.Ok(!none.CanApply && none.Errors.Any(m => m.Contains("Spatial FX設定")), "d2: no settings asset = preview with an error, no apply");
        T.Ok(none.Rows.Count == 1, "d2: the preview still lists the proposal without a settings asset");
    }

    static void PreviewApplyTests()
    {
        var doc = Doc(S("ripple", 2, 4) + "," + S("magicCircle", 6, 10));
        var s = Settings(Manual());
        string before = Snap(s);
        var preview = Plan(doc, s);
        Plan(doc, s); Plan(doc, s, 100, true);
        T.Ok(Snap(s) == before && s.events.Count == 1, "d2: previewing (planning) never changes the settings");
        T.Ok(preview.Count(MoodSpatialFxChange.Add) == 2 && preview.Changes == 2 && preview.Result.Count == 3, "d2: diff counts: 2 adds on top of the manual event");
        T.Ok(preview.Result[0] == s.events[0] && preview.Result.Skip(1).All(e => !string.IsNullOrEmpty(e.aiKey)), "d2: the preview result keeps the manual event first, then the new events");

        // apply
        int recorded = 0;
        var applied = LyricMoodSpatialFx.ApplyChecked(doc, s, null, 100, false, delegate (LyricSpatialFxSettings x) { recorded++; T.Ok(Snap(x) == before, "d2: Undo is recorded BEFORE the mutation"); });
        T.Ok(applied.CanApply && recorded == 1 && s.events.Count == 3, "d2: apply adds the events (Undo hook called once)");
        var afterApply = Snap(s);
        T.Ok(s.events[0].label == "manual" && s.events[0].aiKey == "", "d2: the manual event is untouched");

        // Undo / Redo as Unity does it: a snapshot of the serialized state is restored. The apply replaces the list in one step, so state == snapshot.
        var undoState = before; var redoState = afterApply;
        T.Ok(undoState != redoState && s.events.Count == 3, "d2: undo / redo states differ (the apply is a single recordable step)");

        // no-op: the same document again
        string snap = Snap(s); int hook = 0;
        var again = LyricMoodSpatialFx.ApplyChecked(doc, s, null, 100, false, delegate { hook++; });
        T.Ok(!again.CanApply && again.Changes == 0 && hook == 0 && Snap(s) == snap, "d2: applying the same document again is a no-op (no duplicates, no Undo step)");
        T.Ok(again.Rows.All(r => r.Change == MoodSpatialFxChange.Unchanged) && again.Rows.Count == 2 && s.events.Count == 3, "d2: repeat shows 'unchanged' rows");
        T.Ok(again.Errors.Count == 0, "d2: a no-op is not an error");

        // user edits survive a re-apply
        s.events[1].position = new Vector3(5, 6, 7); s.events[1].radius = 3; s.events[1].color = new Color(1, 0, 0);
        var keep = LyricMoodSpatialFx.ApplyChecked(doc, s, null, 100, false, null);
        T.Ok(!keep.CanApply && s.events[1].position.x == 5 && s.events[1].radius == 3 && s.events[1].color.r == 1, "d2: position / radius / colour edited by hand survive a re-apply");

        // changed length -> Update of time and duration only
        var changed = Doc(S("ripple", 2, 5) + "," + S("magicCircle", 6, 10));
        var up = Plan(changed, s);
        T.Ok(up.Count(MoodSpatialFxChange.Update) == 1 && up.Count(MoodSpatialFxChange.Add) == 0 && up.Count(MoodSpatialFxChange.Unchanged) == 1, "d2: a changed end updates the event instead of adding another");
        var upRow = up.Rows.First(r => r.Change == MoodSpatialFxChange.Update);
        T.Ok(Near(upRow.Event.duration, 3) && upRow.Event.position.x == 5 && upRow.Event.radius == 3 && upRow.Existing.duration == 2, "d2: update changes duration only; the old event object is not mutated by the preview");
        LyricMoodSpatialFx.ApplyChecked(changed, s, null, 100, false, null);
        T.Ok(s.events.Count == 3 && Near(s.events[1].duration, 3) && s.events[1].position.x == 5, "d2: applied update keeps the hand-edited placement");

        // a moved start is a new key: add (the old one stays unless removal is requested)
        var moved = Doc(S("ripple", 3, 5) + "," + S("magicCircle", 6, 10));
        var mp = Plan(moved, s);
        T.Ok(mp.Count(MoodSpatialFxChange.Add) == 1 && mp.Count(MoodSpatialFxChange.Remove) == 0 && mp.Warnings.Any(w => w.Contains("今回の提案にありません")), "d2: a moved start adds a new event and warns about the old AI event, which stays");
        var mr = Plan(moved, s, 100, true);
        T.Ok(mr.Count(MoodSpatialFxChange.Add) == 1 && mr.Count(MoodSpatialFxChange.Remove) == 1 && mr.Result.Count == 3, "d2: with removal enabled the stale AI event is removed");
        T.Ok(mr.Result.Any(e => e.label == "manual"), "d2: removal never takes the manual event");
        T.Ok(s.events.Count == 3, "d2: preview of a removal does not remove");
    }

    static void ProtectionTests()
    {
        // manual events are never removed, changed or reused, even with the same time as a suggestion
        var manual = Manual(2, 2);
        var s = Settings(manual);
        var p = Plan(Doc(S("ripple", 2, 4)), s, 100, true);
        T.Ok(p.Count(MoodSpatialFxChange.Add) == 1 && p.Count(MoodSpatialFxChange.Remove) == 0 && p.Result.Contains(manual), "d2: a manual event at the same time is neither merged nor removed");
        LyricMoodSpatialFx.ApplyChecked(Doc(S("ripple", 2, 4)), s, null, 100, true, null);
        T.Ok(s.events.Count == 2 && s.events[0] == manual && manual.label == "manual" && manual.aiKey == "" && manual.duration == 2, "d2: after apply the manual event is the same untouched object");
        // a line-anchored AI event (user moved it onto a lyric line) keeps its timing
        s.events[1].anchor = LyricSpatialFxAnchor.LineStart; s.events[1].trackIndex = 0; s.events[1].lineIndex = 0;
        var anchored = Plan(Doc(S("ripple", 2, 9)), s);
        T.Ok(anchored.Rows.Count == 1 && anchored.Rows[0].Change == MoodSpatialFxChange.Unchanged && !anchored.CanApply, "d2: an event the user re-anchored to a lyric line keeps its time");

        // all-or-nothing: one bad suggestion blocks the whole apply
        var s2 = Settings(Manual()); string before = Snap(s2); int hook = 0;
        var bad = Doc(S("ripple", 2, 4) + "," + S("magicCircle", 90, 130));
        var r = LyricMoodSpatialFx.ApplyChecked(bad, s2, null, 100, false, delegate { hook++; });
        T.Ok(!r.CanApply && r.Errors.Count == 1 && hook == 0 && Snap(s2) == before && r.Result == null, "d2: one invalid suggestion = nothing applied, no Undo step");
        // an invalid existing manual event also blocks (the resulting settings could not be exported)
        var s3 = Settings(new LyricSpatialFxEvent { start = 1, duration = -1 });
        var r3 = LyricMoodSpatialFx.ApplyChecked(Doc(S("ripple", 2, 4)), s3, null, 100, false, null);
        T.Ok(!r3.CanApply && r3.Errors.Any(m => m.Contains("出力できません")) && s3.events.Count == 1, "d2: a settings asset that would be invalid after the apply is not changed");
        // event count limit
        var many = new List<LyricSpatialFxEvent>();
        for (int i = 0; i < LyricSpatialFxParams.MaxEvents; i++) many.Add(Manual(i * .5f, .4f));
        var s4 = Settings(many.ToArray());
        var r4 = LyricMoodSpatialFx.ApplyChecked(Doc(S("ripple", 70, 71)), s4, null, 100, false, null);
        T.Ok(!r4.CanApply && s4.events.Count == LyricSpatialFxParams.MaxEvents, "d2: exceeding the event limit applies nothing");
        // the song length of the settings asset is respected
        var s5 = Settings(); s5.songDuration = 10;
        T.Ok(!Plan(Doc(S("ripple", 8, 12)), s5, 100).CanApply, "d2: events must also end inside the settings' own song length");
    }

    static void RegressionTests()
    {
        // EN / JA performance with a time offset on the second track: the D2 apply works on the settings only and leaves lyric data alone.
        LyricSong en, ja;
        var perf = LyricGpuDemoData.Create("Yu Gothic", out en, out ja);
        perf.tracks[1].timeOffset = .5f;
        string lyrics = Program.Dump(en) + Program.Dump(ja) + perf.tracks[0].timeOffset + "/" + perf.tracks[1].timeOffset;
        var targets = LyricMoodDirector.TargetsFrom(perf);
        var doc = Doc(S("ripple", 1, 3) + "," + S("magicCircle", 4, 8));
        var s = Settings(Manual());
        var applied = LyricMoodSpatialFx.ApplyChecked(doc, s, perf, 0, false, null);
        T.Ok(applied.CanApply && s.events.Count == 3, "d2 coexist: apply with a performance (duration from the performance)");
        T.Ok(Program.Dump(en) + Program.Dump(ja) + perf.tracks[0].timeOffset + "/" + perf.tracks[1].timeOffset == lyrics, "d2 coexist: EN / JA songs and track offsets are unchanged");
        var pEnd = Plan(Doc(S("ripple", 1, 60)), Settings(), perf.Duration);
        T.Ok(!pEnd.CanApply && pEnd.Errors.Count >= 1, "d2 coexist: ends beyond the EN/JA performance length are rejected");
        var exportPlan = s.Plan(perf);
        T.Ok(exportPlan.IsValid && exportPlan.renderers == 1 && exportPlan.particleSystems == 0, "d2 coexist: the applied settings still export as 1 renderer / 0 particle systems");

        // the mood plan (C1A-C1D) is unchanged by D2: suggestions are still listed as unapplied, no lyric / fusion changes from them
        var onlySug = LyricMoodSchema.Parse(Head + ",\"suggestions\":[" + S("magicCircle", 1, 3) + "," + S("ripple", 1, 3) + "]}").Doc;
        var mp = LyricMoodDirector.Plan(targets, null, onlySug);
        T.Ok(mp.Unapplied.Count == 2 && mp.Unapplied.All(u => u.Status.Contains("適用されません")), "d2 regress: the mood plan still reports ripple / magicCircle as not applied");
        string state = Program.Dump(en) + Program.Dump(ja);
        LyricMoodDirector.ApplyChecked(targets, null, onlySug, null);
        T.Ok(Program.Dump(en) + Program.Dump(ja) == state, "d2 regress: the mood apply does not turn suggestions into Spatial FX");
        T.Ok(LyricMoodSchema.FutureEffectIds.SequenceEqual(new[] { "magicCircle", "trail", "ripple" }) && LyricMoodSchema.ScreenEffectIds.SequenceEqual(new[] { "blackout", "mask", "screenSplit", "viewTakeover" }), "d2 regress: mood/1 effect id tables unchanged");

        // C1D before / after comparison still works on the long demos, and D2 does not influence it
        LyricSong len, lja;
        var longPerf = LyricMoodDemoData.CreateLong("Yu Gothic", out len, out lja);
        var longTargets = LyricMoodDirector.TargetsFrom(longPerf);
        var cmp1 = LyricMoodComparer.Compare(LyricMoodDemoData.LongDemoJson, LyricMoodDemoData.LongDemoJsonRevised, longTargets, null, longPerf);
        var before = Program.Dump(len) + Program.Dump(lja);
        var longDoc = LyricMoodSchema.Parse(LyricMoodDemoData.LongDemoJson).Doc;
        var longPlan = LyricMoodDirector.Plan(longTargets, null, longDoc);
        var ls = Settings();
        var lp = LyricMoodSpatialFx.ApplyChecked(longDoc, ls, longPerf, longPlan.Duration, false, null);
        T.Ok(lp.Suggestions >= 2 && lp.CanApply && ls.events.Count == lp.Suggestions, "d2 regress: the long demo's ripple / magicCircle suggestions convert (" + lp.Suggestions + ")");
        T.Ok(Program.Dump(len) + Program.Dump(lja) == before, "d2 regress: the long demo songs are unchanged by the Spatial FX apply");
        var cmp2 = LyricMoodComparer.Compare(LyricMoodDemoData.LongDemoJson, LyricMoodDemoData.LongDemoJsonRevised, longTargets, null, longPerf);
        T.Ok(cmp1 != null && cmp2 != null && cmp1.Findings.Count == cmp2.Findings.Count && cmp1.Sections.Count == cmp2.Sections.Count, "d2 regress: the C1D Before / After comparison is unaffected");
        T.Ok(LyricMoodSchema.Parse(LyricMoodDemoData.LongDemoJson).Ok && LyricMoodSchema.Parse(LyricMoodDemoData.LongDemoJsonRevised).Ok, "d2 regress: the C1D demo documents still parse");
    }
}
