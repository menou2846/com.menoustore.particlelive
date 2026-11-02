using System;
using System.Linq;
using LyricParticleLive;
using UnityEngine;

// AI Director 手動仕上げ Phase 2: per-field edits of motion / look / particles on top of the AI direction.
static class ManualStyleTests
{
    static string Resolved(LyricSong s, LyricLine l, string except = null)
    {
        var st = s.LineStyle(l);
        string dump = string.Join(";", typeof(CharacterStyle).GetFields().Where(f => f.Name != except).Select(f => f.Name + "=" + Program.Dump(f.GetValue(st))).ToArray());
        return dump + "|" + (l.customStyle ? l.spacing : s.spacing) + "|" + (l.customStyle ? l.stagger : s.stagger) + "|" + (l.customStyle ? l.staggerOrder : s.staggerOrder);
    }

    public static void Run()
    {
        // a line that follows the common settings: one field changes, every other resolved value stays
        var s = Program.MakeSong();
        string common = Program.Dump(s.DefaultStyle());
        string others = Resolved(s, s.lines[0], "color");
        string line1 = Program.Dump(s.lines[1]), line2 = Program.Dump(s.lines[2]);
        LyricManualStyle.Set(s, 0, "color", new Color(0, 1, 0, 1));
        var l = s.lines[0];
        T.Ok(s.LineStyle(l).color == new Color(0, 1, 0, 1), "manual style: edit reaches the line (what the builder reads)");
        T.Ok(Resolved(s, l, "color") == others, "manual style: every other resolved field unchanged by the freeze");
        T.Ok(Program.Dump(s.lines[1]) == line1 && Program.Dump(s.lines[2]) == line2 && Program.Dump(s.DefaultStyle()) == common, "manual style: other lines and common settings untouched");
        T.Ok(l.start == 0 && l.end == 4 && l.manualAppearShift == 0 && l.manualExitShift == 0, "manual style: singing timing and timing nudge untouched");
        T.Ok(LyricManualStyle.IsEdited(l, "color") && (Color)LyricManualStyle.Baseline(s, l, "color") == new Color(1, 0, 0), "manual style: AI baseline recorded");
        LyricManualStyle.Set(s, 0, "color", new Color(0, 0, 1, 1));
        T.Ok((Color)LyricManualStyle.Baseline(s, l, "color") == new Color(1, 0, 0) && LyricManualStyle.EditedCount(l) == 1, "manual style: baseline kept over repeated edits");
        LyricManualStyle.Reset(s, 0, "color");
        T.Ok(!l.customStyle && LyricManualStyle.EditedCount(l) == 0 && Resolved(s, l) == Resolved(Program.MakeSong(), Program.MakeSong().lines[0]), "manual style: reset returns to the AI value and the line follows the common settings again");

        // back at the AI value by hand = not edited any more
        LyricManualStyle.Set(s, 0, "brightness", 4f);
        LyricManualStyle.Set(s, 0, "brightness", 2.5f);
        T.Ok(LyricManualStyle.EditedCount(l) == 0 && !l.customStyle, "manual style: typing the AI value back clears the record");

        // a line with its own (AI) style: only the field changes; per-character styles are left alone; reset only that field
        var l2 = s.lines[2];
        string charStyle = Program.Dump(l2.characters[1].style);
        string rest2 = Resolved(s, l2, "height");
        LyricManualStyle.Set(s, 2, "height", .5f);
        LyricManualStyle.Set(s, 2, "glitch", .9f);
        T.Ok(l2.style.height == .5f && l2.style.glitch == .9f && Program.Dump(l2.characters[1].style) == charStyle, "manual style: AI line edited, custom character untouched");
        LyricManualStyle.Reset(s, 2, "height");
        T.Ok(l2.style.height == s.height && l2.style.glitch == .9f && LyricManualStyle.IsEdited(l2, "glitch") && !LyricManualStyle.IsEdited(l2, "height"), "manual style: per-field reset keeps the other edit");
        LyricManualStyle.ResetMany(s, 2, new[] { "glitch" });
        T.Ok(Resolved(s, l2) == Resolved(Program.MakeSong(), Program.MakeSong().lines[2]) && l2.customStyle, "manual style: reset of an AI line restores the AI values and keeps its own style");

        // layout fields (spacing / stagger / order) live on the line
        LyricManualStyle.Set(s, 1, "staggerOrder", 1);
        T.Ok(s.lines[1].customStyle && s.lines[1].staggerOrder == 1 && s.lines[1].stagger == s.stagger, "manual style: stagger order edited on the line, stagger frozen at the common value");
        LyricManualStyle.ResetMany(s, 1);
        T.Ok(!s.lines[1].customStyle, "manual style: reset all lets the line follow the common settings again");

        // validation: AI ranges, enums, timing fields are not editable here
        string snap = Program.Dump(s);
        LyricManualStyle.Set(s, 1, "height", 1000f);
        T.Ok(s.LineStyle(s.lines[1]).height == 10f, "manual style: value clamped to the direction range");
        LyricManualStyle.ResetMany(s, 1);
        T.Ok(Program.Dump(s) == snap, "manual style: reset after a clamped edit restores the song exactly");
        bool threw = false;
        try { LyricManualStyle.Set(s, 1, "entrance", 99); } catch (InvalidOperationException) { threw = true; }
        T.Ok(threw && Program.Dump(s) == snap, "manual style: unknown motion rejected, nothing changed");
        threw = false;
        try { LyricManualStyle.Set(s, 1, "delay", 1f); } catch (ArgumentException) { threw = true; }
        T.Ok(threw && Program.Dump(s) == snap, "manual style: delay / endOffset stay with the timing tab");

        // timing nudge and style edits coexist; resetting the style keeps the nudge (and the line's own style)
        var s3 = Program.MakeSong();
        s3.ShiftLineTiming(0, .1f, 0f);
        LyricManualStyle.Set(s3, 0, "scatterDistance", 2f);
        LyricManualStyle.ResetMany(s3, 0);
        T.Ok(s3.lines[0].manualAppearShift == .1f && s3.lines[0].customStyle && s3.LineStyle(s3.lines[0]).scatterDistance == .9f, "manual style: reset keeps the timing nudge");

        // AI re-apply: a field the AI specifies becomes the new baseline; other manual edits stay
        var s4 = Program.MakeSong();
        LyricManualStyle.Set(s4, 0, "color", new Color(0, 1, 0, 1));
        LyricManualStyle.Set(s4, 0, "height", .4f);
        var r = LyricDirectionSchema.Parse("{\"schema\":\"lyricparticlelive.direction/1\",\"lines\":[{\"index\":0,\"text\":\"光の向こうへ\",\"style\":{\"color\":[1,1,0,1]}}]}");
        var applied = LyricDirectionPlanner.ApplyChecked(s4, r.Doc, null);
        var l4 = s4.lines[0];
        T.Ok(applied.Errors.Count == 0 && l4.style.color == new Color(1, 1, 0, 1) && !LyricManualStyle.IsEdited(l4, "color"), "manual style: AI re-apply makes its value the new baseline");
        T.Ok(l4.style.height == .4f && LyricManualStyle.IsEdited(l4, "height") && (float)LyricManualStyle.Baseline(s4, l4, "height") == .31f, "manual style: AI re-apply keeps the other manual edit and its baseline");

        // what the builder evaluates (same Evaluate as preview and clip export) uses the edited value
        var s5 = Program.MakeSong();
        LyricManualStyle.Set(s5, 0, "height", .5f);
        var glyph = new LyricGlyph { style = s5.LineStyle(s5.lines[0]), restPosition = Vector3.zero, start = 0, end = 4 };
        var pose = LegacyTimeline.Evaluate(glyph, 2f);
        T.Ok(Mathf.Abs(pose.scale.y - .5f) < 1e-4f, "manual style: Evaluate (preview / export) uses the edited size");

        CharacterOverrides();
    }

    // Old per-character styles (LyricCharacter.custom) win over a newly applied line direction; clearing them keeps the line.
    static void CharacterOverrides()
    {
        var s = Program.MakeSong();
        var l = s.lines[0];   // "光の向こうへ": give the first character an old "assemble from particles" override, like H / A
        l.characters[0].custom = true; l.characters[0].style = s.LineStyle(l); l.characters[0].style.entrance = 8; l.characters[0].style.assembleOnEnter = true; l.characters[0].style.scatterDistance = 3f;
        var r = LyricDirectionSchema.Parse("{\"schema\":\"lyricparticlelive.direction/1\",\"lines\":[{\"index\":0,\"text\":\"光の向こうへ\",\"style\":{\"entrance\":\"fadeIn\",\"assembleOnEnter\":false}}]}");
        T.Ok(LyricDirectionPlanner.ApplyChecked(s, r.Doc, null).Errors.Count == 0 && l.style.entrance == 3, "char overrides: AI line direction applied");
        T.Ok(l.characters[0].custom && l.characters[0].style.entrance == 8, "char overrides: the old per-character style still wins (the reported problem)");
        s.ShiftLineTiming(0, .1f, -.1f);
        var found = LyricManualStyle.CharacterOverrides(s, l);
        T.Ok(found.Count == 1 && found[0].Index == 0 && found[0].Char == "光" && found[0].Fields.Contains("entrance") && found[0].Fields.Contains("assembleOnEnter") && found[0].Fields.Contains("scatterDistance"),
            "char overrides: listed with the fields that differ from the line");
        string lineStyle = Program.Dump(l.style), other = Program.Dump(s.lines[2]);
        float appear = s.LineAppearTime(l), exit = s.LineExitTime(l);
        int cleared = LyricManualStyle.ClearCharacterStyles(s, 0);
        T.Ok(cleared == 1 && LyricManualStyle.CharacterOverrideCount(l) == 0 && l.characters.Count == l.text.Length && l.characters[0].character == "光", "char overrides: cleared, characters stay in sync with the text");
        T.Ok(Program.Dump(l.style) == lineStyle && l.customStyle && l.start == 0 && l.end == 4 && s.LineAppearTime(l) == appear && s.LineExitTime(l) == exit && l.manualAppearShift == .1f,
            "char overrides: line direction, lyric timing and timing nudge kept");
        T.Ok(Program.Dump(s.lines[2]) == other, "char overrides: other lines untouched");
        var glyph = new LyricGlyph { style = s.LineStyle(l), restPosition = Vector3.zero, start = 0, end = 4 };
        T.Ok(LegacyTimeline.Evaluate(glyph, .05f).scatter == 0f, "char overrides: the first character now evaluates with the line (no particle assembly)");
        T.Ok(LyricManualStyle.ClearCharacterStyles(s, 1) == 0, "char overrides: a line without overrides is a no-op");
    }
}
