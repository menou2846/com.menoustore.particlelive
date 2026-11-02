using System;
using System.Linq;
using LyricParticleLive;
using UnityEngine;

// AI Director step 4 manual finishing: only the line's delay / endOffset move, start/end and other fields stay, the nudge is recorded and reversible.
static class LineTimingTests
{
    public static void Run()
    {
        var s = Program.MakeSong();
        var before = Program.Dump(s.lines[0]);
        float appear0 = s.LineAppearTime(s.lines[0]), exit0 = s.LineExitTime(s.lines[0]);
        s.ShiftLineTiming(0, .05f, -.05f);
        var l = s.lines[0];
        T.Ok(l.start == 0 && l.end == 4 && l.text == "光の向こうへ", "timing: lyric start/end/text unchanged");
        T.Ok(Mathf.Abs(s.LineAppearTime(l) - appear0 - .05f) < 1e-5f && Mathf.Abs(s.LineExitTime(l) - exit0 + .05f) < 1e-5f, "timing: appear/exit shifted by the nudge");
        T.Ok(l.manualAppearShift == .05f && l.manualExitShift == -.05f, "timing: nudge recorded");
        var resolved = s.DefaultStyle(); resolved.delay = l.style.delay; resolved.endOffset = l.style.endOffset;
        T.Ok(Program.Dump(resolved) == Program.Dump(l.style), "timing: entrance/exit/colour/motion kept (only delay/endOffset differ)");
        s.ResetLineTiming(0);
        T.Ok(Mathf.Abs(s.LineAppearTime(l) - appear0) < 1e-5f && Mathf.Abs(s.LineExitTime(l) - exit0) < 1e-5f && l.manualAppearShift == 0 && l.manualExitShift == 0, "timing: reset returns to the AI-applied value");

        // custom characters move with the line, keeping their own differences
        var c = s.lines[2].characters[1].style; float cd = c.delay;
        s.ShiftLineTiming(2, .1f, 0f);
        T.Ok(Mathf.Abs(c.delay - cd - .1f) < 1e-5f, "timing: custom character shifted with its line");
        T.Ok(Program.Dump(s.lines[1]) == Program.Dump(Program.MakeSong().lines[1]), "timing: other lines untouched");

        // invalid: appearance before 0 is rejected without changing anything
        string snapshot = Program.Dump(s);
        bool threw = false;
        try { s.ShiftLineTiming(0, -1f, 0f); } catch (InvalidOperationException) { threw = true; }
        T.Ok(threw && Program.Dump(s) == snapshot, "timing: negative start rejected, nothing changed");
        threw = false;
        try { s.ShiftLineTiming(1, 0f, -10f); } catch (InvalidOperationException) { threw = true; }
        T.Ok(threw && Program.Dump(s) == snapshot, "timing: exit before appear rejected, nothing changed");

        // a new AI delay becomes the baseline: the appear nudge is forgotten, the exit nudge stays
        var s2 = Program.MakeSong();
        s2.ShiftLineTiming(0, .05f, .1f);
        var r = LyricDirectionSchema.Parse("{\"schema\":\"lyricparticlelive.direction/1\",\"lines\":[{\"index\":0,\"text\":\"光の向こうへ\",\"style\":{\"delay\":0.3}}]}");
        T.Ok(r.Ok, "timing: direction doc parses");
        var applied = LyricDirectionPlanner.ApplyChecked(s2, r.Doc, null);
        T.Ok(applied.Errors.Count == 0 && s2.lines[0].style.delay == .3f && s2.lines[0].manualAppearShift == 0 && s2.lines[0].manualExitShift == .1f, "timing: AI re-apply resets only the side it changed");
    }
}
