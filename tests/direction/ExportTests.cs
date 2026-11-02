using System;
using System.Collections.Generic;
using System.Linq;
using LyricParticleLive;
using UnityEngine;

// Multi-track export planning (Unity-independent half): track selection, naming, time axis, curve shifting, paths, safety.
// The Unity half (LyricPerformanceExporter: assets / prefab / clip files) cannot run under Mono and is NOT covered here.
static class ExportTests
{
    static bool Near(float a, float b) { return Math.Abs(a - b) <= 1e-4f; }

    static LyricSong Song(string name, params float[] startEnd)
    {
        var s = ScriptableObject.CreateInstance<LyricSong>(); s.name = name; s.useWindowsFont = true;
        for (int i = 0; i + 1 < startEnd.Length; i += 2) s.lines.Add(new LyricLine { text = name + i + " x", start = startEnd[i], end = startEnd[i + 1] });
        return s;
    }

    static ClipKey K(float t, float v) { return new ClipKey(t, v); }
    static string Dump(List<ClipKey> k) { return string.Join(";", k.Select(x => x.time.ToString("0.###") + "=" + x.value.ToString("0.###")).ToArray()); }

    public static void Run()
    {
        var en = Song("en", 0, 4, 4, 8, 8, 12);
        var ja = Song("ja", 1, 5, 6, 11);
        var p = ScriptableObject.CreateInstance<LyricPerformance>();

        // 0 tracks / null performance
        T.Ok(!LyricPerformanceExportPlan.Create(null).IsValid, "export: null performance invalid");
        T.Ok(!LyricPerformanceExportPlan.Create(p).IsValid, "export: zero tracks invalid");

        // 1 track
        var t0 = p.Add(en, LyricTrackRole.Original);
        var plan = LyricPerformanceExportPlan.Create(p);
        T.Ok(plan.IsValid && plan.tracks.Count == 1 && plan.tracks[0].objectName == "Original_EN", "export: 1 track, Original_EN");
        T.Ok(Near(plan.duration, en.Duration), "export: 1 track duration = song duration");

        // 2 tracks, different line counts
        var t1 = p.Add(ja, LyricTrackRole.Translation);
        plan = LyricPerformanceExportPlan.Create(p);
        T.Ok(plan.IsValid && plan.tracks.Count == 2, "export: 2 tracks");
        T.Ok(plan.tracks[0].objectName == "Original_EN" && plan.tracks[1].objectName == "Translation_JA", "export: names Original_EN / Translation_JA");
        T.Ok(en.lines.Count == 3 && ja.lines.Count == 2, "export: independent line counts untouched");
        T.Ok(plan.tracks[0].glyphEstimate != plan.tracks[1].glyphEstimate && plan.estimatedGlyphs == plan.tracks[0].glyphEstimate + plan.tracks[1].glyphEstimate, "export: glyph estimate per track (whitespace excluded)");
        T.Ok(plan.tracks[0].glyphEstimate == 3 * 4 && plan.tracks[1].glyphEstimate == 2 * 4, "export: glyph estimate excludes whitespace (\"en0 x\" = 4 glyphs)");

        // Offset / position / scale are carried to the plan
        t1.timeOffset = 2.5f; t1.positionOffset = new Vector3(.1f, -.4f, .2f); t1.scale = .7f;
        plan = LyricPerformanceExportPlan.Create(p);
        var pj = plan.tracks[1];
        T.Ok(Near(pj.timeOffset, 2.5f) && Near(pj.scale, .7f) && Near(pj.positionOffset.x, .1f) && Near(pj.positionOffset.y, -.4f) && Near(pj.positionOffset.z, .2f), "export: offset / position / scale carried");
        T.Ok(Near(plan.duration, Math.Max(en.Duration, 2.5f + ja.Duration)), "export: duration = max(offset + song duration)");
        // end of the shared clip: the later-ending track defines it
        t1.timeOffset = 20; plan = LyricPerformanceExportPlan.Create(p);
        T.Ok(Near(plan.duration, 20 + ja.Duration), "export: late track extends the clip");
        t1.timeOffset = -2; plan = LyricPerformanceExportPlan.Create(p);
        T.Ok(Near(plan.duration, Math.Max(en.Duration, ja.Duration - 2)), "export: negative offset shortens only that track");
        t1.timeOffset = 0;

        // 3 tracks, same role/language twice -> unique names; Other role uses sanitized track name
        var t2 = p.Add(en, LyricTrackRole.Other); t2.name = "Romaji / 読み";
        var t3 = p.Add(ja, LyricTrackRole.Translation);
        plan = LyricPerformanceExportPlan.Create(p);
        var names = plan.tracks.Select(x => x.objectName).ToList();
        T.Ok(plan.tracks.Count == 4 && names.Distinct(StringComparer.OrdinalIgnoreCase).Count() == 4, "export: all object names unique: " + string.Join(",", names.ToArray()));
        T.Ok(names[2] == "Romaji_読み" && names[3] == "Translation_JA_2", "export: sanitized + numbered names");
        T.Ok(names.All(n => n.IndexOf('/') < 0 && n.IndexOf('\\') < 0 && n.Length > 0), "export: names are valid path segments");
        p.Remove(3);

        // Disabled track excluded, even without a song; PreviewVisible is irrelevant
        t2.enabled = false; t2.song = null;
        plan = LyricPerformanceExportPlan.Create(p);
        T.Ok(plan.IsValid && plan.tracks.Count == 2 && plan.skipped.Count == 1, "export: disabled track (no song) skipped without error");
        t0.previewVisible = false;
        plan = LyricPerformanceExportPlan.Create(p);
        T.Ok(plan.tracks.Count == 2 && plan.tracks[0].track == t0, "export: preview-hidden track is still exported");
        t0.previewVisible = true;
        t2.enabled = true;
        plan = LyricPerformanceExportPlan.Create(p);
        T.Ok(!plan.IsValid && plan.errors.Count >= 1, "export: enabled track without song is an error");
        p.Remove(2);
        t0.enabled = false; t1.enabled = false;
        T.Ok(!LyricPerformanceExportPlan.Create(p).IsValid, "export: all tracks disabled invalid");
        t0.enabled = true; t1.enabled = true;

        // Invalid values
        t1.scale = 0; T.Ok(!LyricPerformanceExportPlan.Create(p).IsValid, "export: scale 0 rejected"); t1.scale = 1;
        t1.timeOffset = float.NaN; T.Ok(!LyricPerformanceExportPlan.Create(p).IsValid, "export: NaN offset rejected"); t1.timeOffset = 0;
        t1.positionOffset = new Vector3(float.PositiveInfinity, 0, 0); T.Ok(!LyricPerformanceExportPlan.Create(p).IsValid, "export: infinite position rejected"); t1.positionOffset = new Vector3(0, 0, 0);
        T.Ok(LyricPerformanceExportPlan.Create(p).IsValid, "export: valid again");

        // Too many tracks
        var big = ScriptableObject.CreateInstance<LyricPerformance>();
        for (int i = 0; i < LyricPerformanceExportPlan.MaxTracks + 1; i++) big.Add(en, LyricTrackRole.Other);
        T.Ok(!LyricPerformanceExportPlan.Create(big).IsValid, "export: track cap enforced");
        var many = ScriptableObject.CreateInstance<LyricPerformance>();
        for (int i = 0; i < LyricPerformanceExportPlan.MaxTracks; i++) many.Add(en, LyricTrackRole.Other);
        var manyPlan = LyricPerformanceExportPlan.Create(many);
        T.Ok(manyPlan.IsValid && manyPlan.tracks.Select(x => x.objectName).Distinct(StringComparer.OrdinalIgnoreCase).Count() == LyricPerformanceExportPlan.MaxTracks, "export: max tracks with identical names stay unique");

        // Same song in two tracks keeps independent plans
        var dup = ScriptableObject.CreateInstance<LyricPerformance>();
        var da = dup.Add(en, LyricTrackRole.Other); var db = dup.Add(en, LyricTrackRole.Other); db.timeOffset = 1; db.name = da.name;
        var dp = LyricPerformanceExportPlan.Create(dup);
        T.Ok(dp.tracks[0].objectName != dp.tracks[1].objectName && Near(dp.tracks[1].timeOffset, 1), "export: same song twice -> distinct objects");

        // Planning never mutates the performance or the songs
        string before = Program.Dump(p) + Program.Dump(en) + Program.Dump(ja);
        LyricPerformanceExportPlan.Create(p); LyricPerformanceExportPlan.Create(p);
        T.Ok(before == Program.Dump(p) + Program.Dump(en) + Program.Dump(ja), "export: plan does not modify Performance / LyricSong");

        // Naming helpers
        T.Ok(LyricExportNaming.Sanitize("a/b\\c", "x") == "a_b_c", "naming: slashes replaced");
        T.Ok(LyricExportNaming.Sanitize("   ", "fb") == "fb" && LyricExportNaming.Sanitize(null, "fb") == "fb" && LyricExportNaming.Sanitize("///", "fb") == "fb", "naming: empty -> fallback");
        T.Ok(LyricExportNaming.Sanitize(new string('a', 100), "x").Length <= 40, "naming: length capped");
        var used = new List<string>();
        T.Ok(LyricExportNaming.Unique("A", used) == "A" && LyricExportNaming.Unique("a", used) == "a_2" && LyricExportNaming.Unique("A", used) == "A_3", "naming: case-insensitive unique");
        var used2 = new List<string> { "T_2" };
        T.Ok(LyricExportNaming.Unique("T", used2) == "T" && LyricExportNaming.Unique("T", used2) == "T_3", "naming: numbered suffix skips existing");

        // Clip remap: positive offset
        var linear = new List<ClipKey> { K(0, 0), K(2, 4), K(4, 4) };
        T.Ok(Dump(LyricClipRemap.Shift(linear, 3, false)) == "3=0;5=4;7=4", "remap: positive offset shifts every key");
        T.Ok(Dump(LyricClipRemap.Shift(linear, 0, false)) == Dump(linear), "remap: zero offset identity");
        // negative offset: cut inside a segment (linear / stepped)
        T.Ok(Dump(LyricClipRemap.Shift(linear, -1, false)) == "0=2;1=4;3=4", "remap: negative offset linear cut value");
        var step = new List<ClipKey> { K(0, 0), K(2, 1), K(4, 0) };
        T.Ok(Dump(LyricClipRemap.Shift(step, -1, true)) == "0=0;1=1;3=0", "remap: negative offset stepped keeps previous value");
        T.Ok(Dump(LyricClipRemap.Shift(step, -3, true)) == "0=1;1=0", "remap: stepped cut while visible stays visible");
        T.Ok(Dump(LyricClipRemap.Shift(linear, -2, false)) == "0=4;2=4", "remap: key exactly at cut becomes time 0");
        T.Ok(Dump(LyricClipRemap.Shift(linear, -10, false)) == "0=4", "remap: track fully before 0 collapses to its final value (hidden)");
        T.Ok(LyricClipRemap.Shift(new List<ClipKey>(), 2, false).Count == 0 && LyricClipRemap.Shift(null, 2, false).Count == 0, "remap: empty input");
        // start / end of song: the last key stays at offset + song duration (no residual beyond the end)
        var shifted = LyricClipRemap.Shift(linear, 2.5f, false);
        T.Ok(Near(shifted.Last().time, 2.5f + 4) && Near(shifted.First().time, 2.5f), "remap: song start/end on the shared axis");
        T.Ok(shifted.Zip(shifted.Skip(1), (a, b) => b.time > a.time).All(x => x), "remap: key times stay strictly increasing");
        var cutKeys = LyricClipRemap.Shift(linear, -1, false);
        T.Ok(cutKeys.Zip(cutKeys.Skip(1), (a, b) => b.time > a.time).All(x => x) && cutKeys.All(k => k.time >= 0), "remap: cut keys increasing and non-negative");

        // Binding paths: prefixed per track, so the same song-local paths never collide
        string[] local = { "Visual", "Visual/Line_000/Char_000_0041", "Visual/Line_001/Char_000_0042" };
        var all = new List<string>();
        foreach (var tp in plan.tracks) foreach (var l in local) all.Add(LyricClipRemap.Path(tp.objectName, l));
        T.Ok(all.Count == all.Distinct().Count(), "paths: identical song-local paths do not collide across tracks");
        T.Ok(LyricClipRemap.Path("Original_EN", "Visual/Line_000/Char_000_0041") == "Original_EN/Visual/Line_000/Char_000_0041", "paths: prefix format");
        T.Ok(LyricClipRemap.Path("Original_EN", "") == "Original_EN", "paths: empty local path");
        T.Ok(plan.tracks.All(tp => all.Any(a => a.StartsWith(tp.objectName + "/", StringComparison.Ordinal))), "paths: every track has curves under its own object");

        // Output folder safety
        T.Ok(LyricExportPaths.NormalizeFolder("Assets/LyricLiveGenerated/") == "Assets/LyricLiveGenerated" && LyricExportPaths.NormalizeFolder("Assets") == "Assets", "folder: Assets paths accepted");
        T.Ok(LyricExportPaths.NormalizeFolder("Assets\\Out\\X") == "Assets/Out/X", "folder: backslashes normalised");
        foreach (var bad in new[] { "", null, "Packages/x", "Assets/../Library", "AssetsX/y", "C:/Assets/x", "/etc", "../Assets" })
        {
            bool threw = false; try { LyricExportPaths.NormalizeFolder(bad); } catch (InvalidOperationException) { threw = true; }
            T.Ok(threw, "folder: rejected '" + bad + "'");
        }

        // Existing single-song surface unchanged
        var fields = typeof(LyricSong).GetFields().Select(f => f.Name).ToArray();
        T.Ok(!fields.Contains("export") && !fields.Contains("tracks"), "export: no export fields leaked into LyricSong");
        var trackFields = typeof(LyricTrack).GetFields().Select(f => f.Name).OrderBy(x => x).ToArray();
        T.Ok(string.Join(",", trackFields) == "displayName,enabled,language,listColor,listHidden,name,positionOffset,previewVisible,role,scale,singer,song,timeOffset", "export: LyricTrack serialized fields (2.0 adds display-only list fields)");
        var displayOnly = typeof(LyricTrack).GetFields().Where(f => f.IsDefined(typeof(LyricDisplayOnlyAttribute), false)).Select(f => f.Name).OrderBy(x => x).ToArray();
        T.Ok(string.Join(",", displayOnly) == "displayName,listColor,listHidden,singer", "export: only the new list fields are display-only");
        var plain = new LyricTrack();
        T.Ok(plain.displayName == "" && plain.singer == "" && plain.listColor.a == 0 && !plain.listHidden, "export: new track fields default to the previous behaviour");
        plain.name = "Lead"; T.Ok(plain.DisplayLabel == "Lead", "export: empty display name falls back to the track name");
        plain.displayName = " Vocal A "; T.Ok(plain.DisplayLabel == "Vocal A" && plain.name == "Lead", "export: display name does not change the track (export) name");
        var digestPerf = ScriptableObject.CreateInstance<LyricPerformance>();
        digestPerf.tracks.Add(new LyricTrack { name = "Lead" });
        var digestTargets = new ShowTargets { Performance = digestPerf };
        string d0 = LyricStateDigest.Of(digestTargets, "k");
        digestPerf.tracks[0].displayName = "Vocal A"; digestPerf.tracks[0].singer = "A"; digestPerf.tracks[0].listColor = new Color(1, 0, 0, 1); digestPerf.tracks[0].listHidden = true;
        T.Ok(LyricStateDigest.Of(digestTargets, "k") == d0, "export: display-only track fields do not make a validated plan stale");
        digestPerf.tracks[0].name = "Lead2";
        T.Ok(LyricStateDigest.Of(digestTargets, "k") != d0, "export: the real track name still does");
    }
}
