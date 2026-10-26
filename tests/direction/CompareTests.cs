using System;
using System.Collections.Generic;
using System.Linq;
using LyricParticleLive;
using UnityEngine;

// Phase C1D: Before / After comparison of two mood/1 documents (read only). Unity-independent parts only; the window, Undo stack and rendering are NOT covered.
static class CompareTests
{
    sealed class Demo { public LyricPerformance performance; public LyricSong en, ja; public LyricParticleFusionSettings settings; public List<MoodTarget> targets; }

    static Demo Make()
    {
        var d = new Demo();
        d.performance = LyricMoodDemoData.CreateLong("Yu Gothic", out d.en, out d.ja);
        d.settings = LyricParticleFusionSettings.CreateDefault();
        d.targets = LyricMoodDirector.TargetsFrom(d.performance);
        return d;
    }
    static string State(Demo d) { return Program.Dump(d.en) + "|" + Program.Dump(d.ja) + "|" + Program.Dump(d.settings); }
    static MoodDoc Doc(string json) { var r = LyricMoodSchema.Parse(json); if (!r.Ok) throw new Exception(string.Join("|", r.Errors.ToArray())); return r.Doc; }
    static MoodCompare Cmp(Demo d, string before, string after) { return LyricMoodComparer.Compare(before, after, d.targets, d.settings, d.performance); }
    static string B { get { return LyricMoodDemoData.LongDemoJson; } }
    static string A { get { return LyricMoodDemoData.LongDemoJsonRevised; } }
    static bool Has(MoodCompare c, MoodFindingChange ch, string id) { return c.Findings.Any(f => f.Change == ch && f.Finding.Id == id); }
    static MoodSectionDelta Sec(MoodCompare c, string id) { return c.Sections.FirstOrDefault(s => s.Id == id); }
    static string Sections(params string[] s) { return "{\"schema\":\"lyricparticlelive.mood/1\",\"sections\":[" + string.Join(",", s) + "]}"; }
    static string S(string id, float a, float b, string rest) { return "{" + (id == null ? "" : "\"id\":\"" + id + "\",") + "\"start\":" + a.ToString(System.Globalization.CultureInfo.InvariantCulture) + ",\"end\":" + b.ToString(System.Globalization.CultureInfo.InvariantCulture) + "," + rest + "}"; }

    static void DemoTests()
    {
        var d = Make();
        var c = Cmp(d, B, A);
        T.Ok(c.Before.Valid && c.After.Valid && c.Comparable, "compare: the first draft and the improved answer of the 3:54 demo are both valid and comparable");
        T.Ok(c.BeforeNotices == 6 && c.AfterNotices == 4, "compare: notices 6 -> 4 (" + c.BeforeNotices + " -> " + c.AfterNotices + ")");
        T.Ok(c.Count(MoodFindingChange.Resolved) == 3 && c.Count(MoodFindingChange.New) == 1 && c.Count(MoodFindingChange.Continuing) == 3, "compare: resolved 3 / new 1 / continuing 3");
        T.Ok(Has(c, MoodFindingChange.Resolved, "quiet-accent") && Has(c, MoodFindingChange.Resolved, "motion-run") && Has(c, MoodFindingChange.Resolved, "suggestions-many"), "compare: resolved = quiet accent in verse A, 70s float run, many suggestions");
        T.Ok(c.Findings.Any(f => f.Change == MoodFindingChange.New && f.Finding.Id == "quiet-accent" && f.Finding.Start == 120), "compare: new = a particle accent in the quiet interlude (120-150s)");
        T.Ok(Has(c, MoodFindingChange.Continuing, "key-cluster") && Has(c, MoodFindingChange.Continuing, "accent-coverage") && Has(c, MoodFindingChange.Continuing, "scale-large"), "compare: remaining = strong key lines in chorus 1, accent coverage, particle system count");
        var cl = c.Findings.First(f => f.Finding.Id == "key-cluster");
        T.Ok(cl.AfterFinding != null && cl.Finding.Title != cl.AfterFinding.Title && c.Format().Contains(cl.AfterFinding.Title), "compare: a continuing notice shows how the After review states it (4 lines -> 3 lines)");

        // sections
        T.Ok(c.Sections.Count == 8 && c.StructureChanges == 0 && c.ChangedSections == 3, "sections: 8 paired by id and range; 3 changed, none restructured");
        var va = Sec(c, "verseA"); var vb = Sec(c, "verseB"); var ic = Sec(c, "interlude");
        T.Ok(va.Status == MoodSectionStatus.Changed && va.Changes.Any(x => x.StartsWith("motion float") && x.Contains("hush")) && va.Changes.Any(x => x.StartsWith("粒子アクセント") && x.EndsWith("なし")), "sections: verse A motion float -> hush and its accent is gone");
        T.Ok(vb.Changes.Any(x => x.StartsWith("motion float") && x.Contains("tension")) && vb.Changes.Any(x => x.StartsWith("energy 0.5 → 0.55")) && vb.Changes.Any(x => x.StartsWith("depth - → 0.2")), "sections: verse B motion, energy and depth changes");
        T.Ok(ic.Status == MoodSectionStatus.Changed && ic.Changes.Any(x => x.StartsWith("粒子アクセント なし")), "sections: the interlude gained a particle accent");
        T.Ok(Sec(c, "chorus1").Status == MoodSectionStatus.Same && Sec(c, "chorus2").Status == MoodSectionStatus.Same && Sec(c, "climax").Status == MoodSectionStatus.Same, "sections: untouched sections are reported as unchanged");

        // fusion forecast
        T.Ok(c.Before.Scale.Available && c.After.Scale.Available && c.Before.Scale.Preset == LyricParticleBudgetPreset.Full && c.After.Scale.Preset == LyricParticleBudgetPreset.Balanced, "scale: Full -> Balanced is forecast for the two documents");
        T.Ok(c.After.Scale.ParticleSystems < c.Before.Scale.ParticleSystems && c.After.Scale.Bursts < c.Before.Scale.Bursts && c.After.Scale.EventsOmitted > c.Before.Scale.EventsOmitted, "scale: Particle System / Burst fall and omitted events rise with Balanced");
        T.Ok(c.Format().Contains("Particle System 260 → 186"), "scale: the difference line is printed");

        // lyric changes
        T.Ok(c.Targets.Count == 2 && c.Targets.All(t => t.BeforeChanges > 0 && t.AfterChanges > 0 && t.DifferentLines > 0 && t.DifferentLines <= 30), "lyric: both tracks have change counts for Before and After, and some lines differ");
        T.Ok(c.BeforeTotalChanges == c.Before.Plan.TotalChanges && c.AfterTotalChanges == c.After.Plan.TotalChanges && c.AfterFusionChanges != c.BeforeFusionChanges, "lyric: totals come from the plans themselves (fusion changes differ)");
        var t0 = c.Targets[0];
        T.Ok(c.Targets.All(t => t.DifferentLines == t0.DifferentLines), "lyric: EN and JA tracks differ on the same number of lines (same sections)");
    }

    static void DeterminismTests()
    {
        var a = Cmp(Make(), B, A).Format();
        var b = Cmp(Make(), B, A).Format();
        T.Ok(a == b && a.Length > 500, "determinism: two runs on fresh projects give identical text");
        var d = Make();
        T.Ok(Cmp(d, B, A).Format() == Cmp(d, B, A).Format() && Cmp(d, B, A).Format() == a, "determinism: repeated comparison on one project gives identical text");
        var s1 = Cmp(d, B, A).Sections.Select(x => x.Id + x.Status).ToArray(); var s2 = Cmp(d, B, A).Sections.Select(x => x.Id + x.Status).ToArray();
        T.Ok(s1.SequenceEqual(s2), "determinism: section order is stable");
        T.Ok(!a.Contains("計画の計算時間") && !a.Contains(" ms"), "determinism: no measured time in the text");
    }

    static void SameAndSwapTests()
    {
        var d = Make();
        var same = Cmp(d, B, B);
        T.Ok(same.Comparable && same.Count(MoodFindingChange.Resolved) == 0 && same.Count(MoodFindingChange.New) == 0 && same.Count(MoodFindingChange.Continuing) == same.BeforeNotices && same.Sections.All(x => x.Status == MoodSectionStatus.Same), "same: identical documents show nothing resolved or new, and no section change");
        T.Ok(same.Targets.All(t => t.DifferentLines == 0), "same: no line differs");
        var swapped = Cmp(d, A, B);
        T.Ok(swapped.Count(MoodFindingChange.Resolved) == 1 && swapped.Count(MoodFindingChange.New) == 3, "swap: reversing Before and After reverses resolved / new");
    }

    static void InvalidTests()
    {
        var d = Make(); var state = State(d);
        var badBefore = Cmp(d, "{ not json", A);
        T.Ok(!badBefore.Before.Valid && badBefore.After.Valid && !badBefore.Comparable && badBefore.Before.Errors.Count > 0 && badBefore.Findings.Count == 0 && badBefore.Sections.Count == 0, "invalid: a broken Before is reported alone; nothing is compared");
        var badAfter = Cmp(d, B, "{\"schema\":\"other/9\",\"sections\":[]}");
        T.Ok(badAfter.Before.Valid && !badAfter.After.Valid && !badAfter.Comparable && badAfter.After.Errors.Count > 0, "invalid: a wrong schema id in After is refused on its own");
        var both = Cmp(d, "", null);
        T.Ok(!both.Before.Valid && !both.After.Valid && both.Before.Errors.Count == 1 && both.After.Errors.Count == 1 && both.Format().Contains("比較できません"), "invalid: empty / null JSON on both sides is reported, no exception");
        var past = Cmp(d, B, A.Replace("\"end\": 234", "\"end\": 500"));
        T.Ok(past.Before.Valid && !past.After.Valid && !past.Comparable && past.After.Errors.Count > 0, "invalid: a section beyond the song end is an After error (plan validation), not compared");
        var wrongLine = Cmp(d, B, A.Replace("Rise above the sky, line 4", "Some other words"));
        T.Ok(!wrongLine.After.Valid && !wrongLine.Comparable, "invalid: a key line whose text does not match the project lyric is refused");
        var noTargets = LyricMoodComparer.Compare(B, A, new List<MoodTarget>(), d.settings, d.performance);
        T.Ok(!noTargets.Comparable && noTargets.Before.Errors.Count > 0 && noTargets.After.Errors.Count > 0, "invalid: no target tracks -> both sides refused");
        var nullTargets = LyricMoodComparer.Compare(B, A, null, null, null);
        T.Ok(!nullTargets.Comparable, "invalid: null targets are refused without an exception");
        T.Ok(Cmp(d, "```json\n" + B + "\n```", A).Comparable, "invalid: a fenced code block is accepted like in the normal window (ExtractJson)");
        T.Ok(State(d) == state, "invalid: none of these changed the project");
        var noScale = LyricMoodComparer.Compare(B, A, d.targets, null, null);
        T.Ok(noScale.Comparable && !noScale.Before.Scale.Available && noScale.Format().Contains("予測なし"), "scale: without settings / performance the forecast is left out and the rest still compares");
    }

    static void StructureTests()
    {
        var d = Make(); var state = State(d);
        string before = Sections(S("a", 0, 60, "\"energy\":0.4,\"motion\":\"float\""), S("b", 60, 120, "\"energy\":0.8,\"kind\":\"chorus\""), S("c", 120, 234, "\"energy\":0.2,\"motion\":\"hush\""));
        // 1. a renamed id with the same range: not assumed to be the same section
        var renamed = Cmp(d, before, before.Replace("\"id\":\"b\"", "\"id\":\"b2\""));
        T.Ok(renamed.Comparable && Sec(renamed, "b").Status == MoodSectionStatus.StructureChange && Sec(renamed, "b2").Status == MoodSectionStatus.StructureChange && renamed.StructureChanges == 2, "structure: a renamed id is a structure change on both sides (not guessed to be the same)");
        T.Ok(Sec(renamed, "b").Changes.Any(x => x.Contains("同一扱いしません")) && renamed.Format().Contains("構造変更"), "structure: the text says it is not treated as the same");
        T.Ok(Sec(renamed, "a").Status == MoodSectionStatus.Same && Sec(renamed, "c").Status == MoodSectionStatus.Same, "structure: the untouched sections are still compared normally");
        // 2. a moved boundary with the same id
        var moved = Cmp(d, before, Sections(S("a", 0, 70, "\"energy\":0.4,\"motion\":\"float\""), S("b", 70, 120, "\"energy\":0.8,\"kind\":\"chorus\""), S("c", 120, 234, "\"energy\":0.2,\"motion\":\"hush\"")));
        T.Ok(Sec(moved, "a").Status == MoodSectionStatus.StructureChange && Sec(moved, "b").Status == MoodSectionStatus.StructureChange && Sec(moved, "c").Status == MoodSectionStatus.Same, "structure: a moved boundary marks only the two sections whose range changed");
        T.Ok(Sec(moved, "a").Changes.Any(x => x.Contains("0〜60秒") && x.Contains("0〜70秒")) && !Sec(moved, "a").Changes.Any(x => x.StartsWith("motion") || x.StartsWith("energy")), "structure: no value comparison is made for a section whose range moved");
        // 3. added / removed sections
        var split = Cmp(d, before, Sections(S("a", 0, 60, "\"energy\":0.4,\"motion\":\"float\""), S("b", 60, 120, "\"energy\":0.8,\"kind\":\"chorus\""), S("c1", 120, 180, "\"energy\":0.2,\"motion\":\"hush\""), S("c2", 180, 234, "\"energy\":0.2,\"motion\":\"hush\"")));
        T.Ok(Sec(split, "c").Status == MoodSectionStatus.StructureChange && Sec(split, "c1").Status == MoodSectionStatus.StructureChange && Sec(split, "c2").Status == MoodSectionStatus.StructureChange && split.StructureChanges == 3, "structure: splitting a section is one removed + two added, never 'changed'");
        // 4. no ids at all
        var noId = Cmp(d, Sections(S(null, 0, 120, "\"energy\":0.4"), S(null, 120, 234, "\"energy\":0.2")), Sections(S(null, 0, 120, "\"energy\":0.4"), S(null, 120, 234, "\"energy\":0.2")));
        T.Ok(noId.Comparable && noId.Sections.Count == 4 && noId.Sections.All(x => x.Status == MoodSectionStatus.StructureChange), "structure: sections without an id cannot be paired, even when their range is identical");
        // 5. notices in a restructured area are flagged, not matched
        var flagged = Cmp(d, Sections(S("a", 0, 234, "\"energy\":0.35,\"motion\":\"float\",\"particles\":{\"accent\":true}")), Sections(S("x", 0, 234, "\"energy\":0.35,\"motion\":\"float\",\"particles\":{\"accent\":true}")));
        T.Ok(flagged.Findings.Any(f => f.Change == MoodFindingChange.Resolved && f.TouchesStructureChange) && flagged.Findings.Any(f => f.Change == MoodFindingChange.New && f.TouchesStructureChange), "structure: a notice inside a restructured section is flagged as not necessarily the same notice");
        T.Ok(flagged.Format().Contains("対応する注意かどうかは判断していません"), "structure: the flag is explained in the text");
        T.Ok(State(d) == state, "structure: nothing in the project changed");
    }

    static void VerdictTests()
    {
        var d = Make();
        var c = Cmp(d, B, A);
        string text = c.Format();
        string[] claims = { "向上しました", "改善しました", "良くなりました", "品質が上がり", "おすすめ", "推奨" };
        T.Ok(!claims.Any(x => text.Contains(x) || c.Summary.Contains(x)), "verdict: no text claims that the result improved");
        T.Ok(c.Summary.Contains("向上したとは判定しません") && c.Summary.Contains("良し悪しの判定ではありません"), "verdict: the summary says fewer notices is not a quality verdict");
        T.Ok(c.AfterNotices < c.BeforeNotices && text.Contains("件数は減りましたが"), "verdict: when notices fall, the text warns that a flatter plan also lowers the count");
        // a plan made quiet and flat has fewer notices than the draft but nothing is said to be better
        string flat = Sections(S("only", 0, 234, "\"energy\":0.3,\"calm\":true,\"motion\":\"hush\""));
        var f = Cmp(d, B, flat);
        T.Ok(f.Comparable && f.AfterNotices < f.BeforeNotices && f.Summary.Contains("向上したとは判定しません") && !claims.Any(x => f.Format().Contains(x)), "verdict: a single quiet section lowers the notice count, and is still not called better");
        T.Ok(f.StructureChanges == 9, "verdict: replacing 8 sections with 1 is reported as structure changes (9 entries)");
        var more = Cmp(d, A, B);
        T.Ok(more.AfterNotices > more.BeforeNotices && more.Summary.Contains("良し悪しの判定ではありません"), "verdict: more notices is not called worse either");
        var none = Cmp(d, B, B);
        T.Ok(none.Summary.Contains("向上したとは判定しません"), "verdict: the same disclaimer is shown when nothing differs");
    }

    static void ReadOnlyTests()
    {
        var d = Make(); var state = State(d);
        Cmp(d, B, A); Cmp(d, A, B); Cmp(d, B, "{ bad"); Cmp(d, "", "");
        T.Ok(State(d) == state, "read only: comparing (valid, swapped, invalid, empty) changes neither song nor the Particle Fusion settings");
        T.Ok(d.settings.budgetPreset == LyricParticleBudgetPreset.Full, "read only: the real settings stay on Full even though the After document asks for Balanced");
        var c = Cmp(d, B, A);
        T.Ok(c.After.Plan.CanApply && c.After.Plan.FusionChanged && State(d) == state, "read only: the After plan is only a plan; the project is untouched");
        string dir = "../../packages/com.menoustore.lyricparticlelive/Editor/";
        string src = System.IO.File.ReadAllText(dir + "LyricMoodCompare.cs");
        string[] forbidden = { "UnityEditor", "ApplyChecked", "Undo.", "SetDirty", "AssetDatabase", "File.Write", "WriteAllText", "CreateAsset", "RecordObject", "EditorUtility", "MonoBehaviour", "UnityEngine.Random", "DateTime", "Stopwatch" };
        T.Ok(!forbidden.Any(x => src.Contains(x)), "read only: the comparer source contains no editor, apply, undo, save, file-write, time or random API");
        T.Ok(System.IO.File.Exists(dir + "LyricMoodCompare.cs.meta") && !System.IO.File.ReadAllText(dir + "LyricMoodCompare.cs.meta").Contains("6ea62a8215b9477e886120372e3e33fa"), "read only: the new script has its own .meta with a new GUID");
        // the fusion forecast uses a clone: the real settings object is never the forecast target
        T.Ok(src.Contains("settings.Clone()") && src.Contains("DestroyImmediate(after)"), "read only: the forecast works on a clone that is destroyed afterwards");
        // the window applies only through the existing path
        string win = System.IO.File.ReadAllText(dir + "LyricMoodWindow.cs");
        T.Ok(win.Contains("LyricMoodComparer.Compare") && System.Text.RegularExpressions.Regex.Matches(win, "LyricMoodDirector\\.ApplyChecked").Count == 1, "window: the comparison calls the comparer, and ApplyChecked is still called from exactly one place (the existing apply button)");
    }

    static void ApplyPathTests()
    {
        // Apply the After document through the normal path: one Undo hook, exact restore, then a no-op. The comparison never made that call.
        var d = Make(); var state = State(d); int hook = 0;
        var backups = new Dictionary<UnityEngine.Object, UnityEngine.Object>();
        var c = Cmp(d, B, A);
        var applied = LyricMoodDirector.ApplyChecked(d.targets, d.settings, Doc(A), p =>
        {
            hook++;
            foreach (var s in p.ChangedSongs) backups[s] = UnityEngine.Object.Instantiate(s);
            if (p.FusionChanged) backups[d.settings] = UnityEngine.Object.Instantiate(d.settings);
        });
        T.Ok(applied.CanApply && hook == 1 && applied.TotalChanges == c.AfterTotalChanges && d.settings.budgetPreset == LyricParticleBudgetPreset.Balanced, "apply: the After document applies through the existing path with the number of changes the comparison showed (" + c.AfterTotalChanges + ")");
        var after = Cmp(d, B, A);
        T.Ok(after.Comparable && after.AfterTotalChanges == 0 && after.Targets.All(t => t.AfterChanges == 0), "apply: after applying, the After document has no remaining changes (no-op)");
        var second = LyricMoodDirector.ApplyChecked(d.targets, d.settings, Doc(A), p => hook++);
        T.Ok(!second.CanApply && hook == 1, "apply: applying the same After again is a no-op and records nothing");
        foreach (var kv in backups) RestoreFields(kv.Value, kv.Key);
        T.Ok(State(d) == state, "apply: restoring the recorded objects (Undo) returns the exact original state");
        T.Ok(Cmp(d, B, A).Format() == c.Format(), "apply: after Undo the comparison is identical to the first one");

        // unselected track is protected: the comparison only covers the selected one, and the apply leaves the other alone
        var u = Make(); u.targets.RemoveAt(1); var jaBefore = Program.Dump(u.ja);
        var uc = Cmp(u, B, A);
        T.Ok(uc.Comparable && uc.Targets.Count == 1 && uc.Targets[0].Target == "Original_EN", "protection: only the selected track appears in the lyric change comparison");
        LyricMoodDirector.ApplyChecked(u.targets, u.settings, Doc(A), null);
        T.Ok(Program.Dump(u.ja) == jaBefore, "protection: applying the After with one track unselected leaves the other track unchanged");
        T.Ok(uc.Sections.Count == 8, "protection: the section comparison does not depend on the track selection");
    }

    // copies serialized fields back (same helper idea as the Undo tests of C1A)
    static void RestoreFields(object from, object to)
    {
        foreach (var f in from.GetType().GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)) f.SetValue(to, f.GetValue(from));
    }

    public static void Run()
    {
        if (Environment.GetEnvironmentVariable("MOOD_DEBUG") != null) Dump();
        DemoTests();
        DeterminismTests();
        SameAndSwapTests();
        InvalidTests();
        StructureTests();
        VerdictTests();
        ReadOnlyTests();
        ApplyPathTests();
    }

    static void Dump()
    {
        var d = Make();
        Console.WriteLine(Cmp(d, B, A).Format());
    }
}
