using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LyricParticleLive;
using UnityEngine;

// 3.0 Motion Engine 2.0: free 3D fly-in, easing, the mid-hold pulse, staggered exits. CPU reference (LyricGpuEval) + layout + data texels + schema / planner / guard.
// The shader is only checked as text here (same functions and constants); what it draws is checked in Unity.
static class MotionEngineTests
{
    sealed class Fonts : ILyricGpuFontSource
    {
        public bool TryGet(int planTrack, int line, char c, out LyricGpuGlyphMetrics m)
        {
            bool space = char.IsWhiteSpace(c);
            m = new LyricGpuGlyphMetrics { advance = space ? 20 : 40, minX = 3, maxX = 37, minY = -6, maxY = 38, hasImage = !space };
            return true;
        }
    }
    static bool Near(float a, float b, float eps = 1e-4f) { return Math.Abs(a - b) < eps; }
    static bool Near(Vector3 a, Vector3 b, float eps = 1e-4f) { return (a - b).magnitude < eps; }
    static LyricGpuLayoutResult Layout(LyricPerformance p, LyricTypographySettings typo = null) { return LyricGpuLayout.Build(LyricPerformanceExportPlan.Create(p), new Fonts(), new LyricGpuBuildOptions { typography = typo }); }

    static LyricPerformance Perf(out LyricSong song)
    {
        song = ScriptableObject.CreateInstance<LyricSong>(); song.name = "s"; song.useWindowsFont = true; song.stagger = .1f; song.enter = .5f; song.scatterTime = 1; song.drift = 0;
        song.lines.Add(new LyricLine { text = "ABCDE", start = 1, end = 6 });
        song.lines.Add(new LyricLine { text = "plain", start = 7, end = 10 });
        foreach (var l in song.lines) l.SyncCharacters();
        var perf = ScriptableObject.CreateInstance<LyricPerformance>(); perf.Add(song, LyricTrackRole.Original);
        return perf;
    }
    static void Own(LyricSong s, int line) { var l = s.lines[line]; l.style = s.LineStyle(l); l.spacing = s.spacing; l.stagger = s.stagger; l.staggerOrder = s.staggerOrder; l.customStyle = true; }

    public static void Run()
    {
        Easing();
        FlyIn();
        PulseAndExit();
        Texels();
        Schema();
        ShaderText();
        ReadableGlyphs();
    }

    // 3.0 Phase D: sharp, readable glyph bodies (edge sharpness + a brightness limit of the stroke body) and the atlas resolution option.
    static void ReadableGlyphs()
    {
        var plain = new LyricGpuVisual { style = 1 };
        var v = new LyricGpuVisual { style = 3, sharpness = .7f, bodyLimit = 1f };
        float w = LyricGlowEval.PackStyle(v); float f = (w - 3) * 256;
        T.Ok(LyricGlowEval.PackStyle(plain) == 1 && LyricGlowEval.PackStyle(new LyricGpuVisual()) == 0 && Mathf.FloorToInt(w + .0005f) == 3 && Mathf.RoundToInt(f) == Mathf.RoundToInt(.7f * 15) * 16 + 4 && Near(LyricGlowEval.BodyCap(v), 1) && LyricGlowEval.BodyCap(plain) == 0,
            "readable: the style word is the plain style id without the new values, and carries sharpness / limit otherwise (" + w + ")");
        var white = new Color(1.5f, 1.5f, 1.5f, 1); var s = new LyricGlowState { glow = 0, coreGain = 2, flash = 0, env = 1, emit = 0 };
        var hot = LyricGlowEval.Compose(new LyricGpuVisual { style = 1 }, white, s, 1, 0, 0, 0);
        var capped = LyricGlowEval.Compose(new LyricGpuVisual { style = 1, bodyLimit = 1 }, white, s, 1, 0, 0, 0);
        var tinted = LyricGlowEval.Compose(new LyricGpuVisual { style = 1, bodyLimit = 1 }, new Color(1.2f, .6f, .3f, 1), s, 1, 0, 0, 0);
        T.Ok(hot.r > 2.5f && Near(capped.r, 1) && Near(capped.g, 1) && Near(tinted.r, 1) && Near(tinted.g, .5f) && Near(tinted.b, .25f), "readable: bodyLimit caps the stroke body at the limit and keeps its hue (" + hot.r + " -> " + capped.r + ")");
        var dim = LyricGlowEval.Compose(new LyricGpuVisual { style = 1, bodyLimit = 2 }, new Color(.5f, .5f, .5f, 1), new LyricGlowState { coreGain = 1, env = 1 }, 1, 0, 0, 0);
        T.Ok(Near(dim.r, .5f), "readable: a body below the limit is not changed");

        const string json = "{\"schema\":\"lyricparticlelive.show/1\",\"visual\":{\"lines\":[{\"track\":0,\"line\":1,\"text\":\"Shine on us\",\"style\":\"glow\",\"sharpness\":0.7,\"bodyLimit\":1,\"glow\":0.6}]}}";
        var rig = ShowTests.MakeRig();
        var plan = LyricShowCompose.Plan(rig.Targets, ShowTests.Doc(json), false, json);
        var res = LyricShowCompose.Apply(plan, rig.Targets, new ShowApplyHooks { CreateAsset = (o, k) => true });
        var line = rig.Vis.Find(0, 1);
        T.Ok(plan.Errors.Count == 0 && plan.Changes.Any(c => c.Field == "sharpness") && plan.Changes.Any(c => c.Field == "bodyLimit") && res.Applied && Near(line.sharpness, .7f) && Near(line.bodyLimit, 1) && !line.IsDefault && rig.Vis.Validate().Count == 0,
            "readable: sharpness / bodyLimit go through show/1 -> plan -> apply (" + string.Join(" | ", plan.Errors.ToArray()) + ")");
        T.Ok(!LyricShowSchema.Parse(json.Replace("\"sharpness\":0.7", "\"sharpness\":1.5")).Ok && !LyricShowSchema.Parse(json.Replace("\"bodyLimit\":1", "\"bodyLimit\":9")).Ok, "readable: out-of-range values are refused");
        var gl = LyricGpuLayout.Build(LyricPerformanceExportPlan.Create(rig.Perf), new Fonts(), new LyricGpuBuildOptions { visual = rig.Vis });
        var g = gl.glyphs.First(x => x.planTrack == 0 && x.line == 1); var other = gl.glyphs.First(x => x.planTrack == 0 && x.line == 0);
        int stride = gl.groups[0].TexelsPerGlyph * 4;
        T.Ok(Near(gl.groups[0].texels[g.idInGroup * stride + 13 * 4 + 3], LyricGlowEval.PackStyle(g.visual), 1e-6f) && g.visual.sharpness > 0 && gl.groups[0].texels[other.idInGroup * stride + 13 * 4 + 3] == 0, "readable: written to texel 13.w; a line without the values keeps the plain style id");

        var set = ScriptableObject.CreateInstance<LyricVisualSettings>();
        T.Ok(set.GlyphPixels == 64 && new Func<int>(() => { set.glyphPixels = 128; return set.Clone().GlyphPixels; })() == 128 && new Func<int>(() => { set.glyphPixels = 9999; return set.GlyphPixels; })() == LyricVisualSettings.MaxGlyphPixels, "resolution: 0 = 64 px (the previous atlas), kept by Clone, clamped");
        string sh = File.ReadAllText("../../packages/com.menoustore.lyricparticlelive/Shaders/GpuLyric.shader");
        T.Ok(sh.Contains("floor((styleRaw - styleId) * 256)") && sh.Contains("fwidth(cover)") && sh.Contains("bool outlined = styleId > 1.5") && sh.Contains("bodyCap / max(max(body.r"), "readable shader: decodes the style word, sharpens by the screen-space derivative, limits the body");
        string prompt = LyricShowPrompt.Build(ShowTests.MakeRig().Targets, new MoodPromptRequest { Impression = "x" }).Text;
        T.Ok(prompt.Contains("- sharpness : 数値 0〜1") && prompt.Contains("- bodyLimit : 数値 0〜3.75") && prompt.Contains("読みやすい文字（曲名・演者名"), "readable prompt: the fields and the three looks are explained");
    }

    static void Easing()
    {
        bool ends = true, legacy = true, mono = true;
        for (int id = 0; id < LyricMotion.EnterEaseNames.Length; id++)
        {
            ends &= Near(LyricMotion.EnterEase(id, 0), 0) && Near(LyricMotion.EnterEase(id, 1), 1);
            if (id <= 4) for (int k = 1; k <= 20; k++) mono &= LyricMotion.EnterEase(id, k / 20f) >= LyricMotion.EnterEase(id, (k - 1) / 20f) - 1e-6f;
        }
        for (int k = 0; k <= 20; k++) legacy &= Near(LyricMotion.EnterEase(0, k / 20f), 1 - Mathf.Pow(1 - k / 20f, 3), 1e-6f) && Near(LyricMotion.EnterEase(2, k / 20f), LyricMotion.EnterEase(0, k / 20f), 1e-6f) && Near(LyricMotion.ExitEase(0, k / 20f), k / 20f, 1e-7f);
        float over = 0, bounceMin = 1; for (int k = 0; k <= 200; k++) { over = Math.Max(over, LyricMotion.EnterEase(5, k / 200f)); if (k > 45) bounceMin = Math.Min(bounceMin, LyricMotion.EnterEase(6, k / 200f)); }
        T.Ok(ends && mono && legacy, "ease: every curve runs 0 -> exactly 1, the plain ones never go back, id 0 is the old cubic / linear");
        T.Ok(over > 1.05f && over < 1.15f && bounceMin > .7f && bounceMin < .95f, "ease: overshoot passes the rest by about 10 %, the bounce is light (" + over + " / " + bounceMin + ")");
        for (int id = 0; id < LyricMotion.ExitEaseNames.Length; id++) ends &= Near(LyricMotion.ExitEase(id, 0), 0) && Near(LyricMotion.ExitEase(id, 1), 1);
        T.Ok(ends && LyricDirectionSchema.EnterEaseIds.Length == LyricMotion.EnterEaseNames.Length && LyricDirectionSchema.ExitEaseIds.Length == LyricMotion.ExitEaseNames.Length && LyricDirectionSchema.StaggerOrderIds.Length == LyricMotion.StaggerOrderNames.Length,
            "ease: exit curves end at 1; schema ids and UI names have the same length");
        int[] c5 = Enumerable.Range(0, 5).Select(i => LyricMotion.StaggerSlot(i, 5, 2)).ToArray(), e5 = Enumerable.Range(0, 5).Select(i => LyricMotion.StaggerSlot(i, 5, 3)).ToArray(), c4 = Enumerable.Range(0, 4).Select(i => LyricMotion.StaggerSlot(i, 4, 2)).ToArray();
        T.Ok(c5.SequenceEqual(new[] { 2, 1, 0, 1, 2 }) && e5.SequenceEqual(new[] { 0, 1, 2, 1, 0 }) && c4.SequenceEqual(new[] { 1, 0, 0, 1 }) && LyricMotion.StaggerSlot(1, 5, 0) == 1 && LyricMotion.StaggerSlot(1, 5, 1) == 3, "stagger: from the centre / from the edges, old orders unchanged");
    }

    static void FlyIn()
    {
        LyricSong song; var perf = Perf(out song);
        string before = Program.Dump(Layout(perf).glyphs.Select(g => g.Clone()).ToList());
        Own(song, 0);
        var st = song.lines[0].style; st.entrance = LyricMotion.EntranceFly; st.entryOffset = new Vector3(-4, 1, 2); st.entrySpin = new Vector3(0, 0, 60); st.entryScale = .4f; st.enter = .8f;
        var r = Layout(perf);
        var a = r.glyphs.First(g => g.line == 0 && g.character == 0); var e = r.glyphs.First(g => g.line == 0 && g.character == 4);
        var p0 = LyricGpuEval.Evaluate(a, a.start); var p1 = LyricGpuEval.Evaluate(a, a.start + .8f); var hold = LyricGpuEval.Evaluate(a, a.start + 2.5f);
        T.Ok(Near(p0.position, a.rest + new Vector3(-4, 1, 2)) && Near(p0.scale, .4f) && Near(p0.euler.z, a.rotation.z + 60) && Near(p0.opacity, 0), "flyIn: starts at rest + entryOffset, small, turned, invisible");
        T.Ok(Near(p1.position, a.rest) && Near(p1.scale, 1) && Near(p1.euler, a.rotation) && Near(p1.opacity, 1) && Near(hold.position, a.rest) && Near(hold.scale, 1), "flyIn: stops exactly at the rest position after `enter` and does not move while held");
        var ea = LyricGpuEval.Evaluate(a, a.start + .2f); var ee = LyricGpuEval.Evaluate(e, e.start + .2f);
        T.Ok(Near(ea.position - a.rest, ee.position - e.rest) && Near(e.start - a.start, .4f), "flyIn: every character of the line uses the same offset (the line keeps its shape), staggered in time");
        bool stops = true;
        for (int id = 0; id < LyricMotion.EnterEaseNames.Length; id++) { st.enterEase = id; var g = Layout(perf).glyphs.First(x => x.line == 0 && x.character == 2); stops &= Near(LyricGpuEval.Evaluate(g, g.start + .8f).position, g.rest) && Near(LyricGpuEval.Evaluate(g, g.start + 3f).position, g.rest); }
        st.enterEase = 5; var og = Layout(perf).glyphs.First(x => x.line == 0 && x.character == 0);
        float past = 0; for (int k = 0; k <= 40; k++) { var dv = LyricGpuEval.Evaluate(og, og.start + .8f * k / 40f).position - og.rest; var nv = new Vector3(4, -1, -2).normalized; past = Math.Max(past, dv.x * nv.x + dv.y * nv.y + dv.z * nv.z); }
        T.Ok(stops && past > .2f && past < .7f, "flyIn: with every easing the glyph is at rest when the entrance ends; overshoot passes it by a little (" + past + " m)");
        st.enterEase = 0;
        T.Ok(Program.Dump(r.glyphs.Where(g => g.line == 1).Select(g => g.Clone()).ToList()) == Program.Dump(Layout(perf).glyphs.Where(g => g.line == 1).Select(g => g.Clone()).ToList()) && before.Length > 0 && r.glyphs.Where(g => g.line == 1).All(g => !g.UsesMotion2),
            "flyIn: a line that does not use it is laid out as before");
        // bounds contain the start position
        var grp = r.groups[0]; var startPos = a.trackOffset + (a.rest + a.entryOffset) * a.trackScale;
        T.Ok(startPos.x > grp.boundsMin.x && startPos.x < grp.boundsMax.x && startPos.y < grp.boundsMax.y && startPos.z < grp.boundsMax.z, "flyIn: the mesh bounds contain the far start position (no culling while it flies in)");
        // typography turns the motion with the line
        var typo = ScriptableObject.CreateInstance<LyricTypographySettings>(); typo.performance = perf;
        typo.lines.Add(new LyricLineLayout { trackIndex = 0, lineIndex = 0, rotationOverride = true, rotation = new Vector3(0, 0, 90), positionOverride = true, position = new Vector3(0, 1.5f, 1) });
        var tg = Layout(perf, typo).glyphs.First(g => g.line == 0 && g.character == 0);
        T.Ok(Near(tg.entryOffset.magnitude, new Vector3(-4, 1, 2).magnitude, 1e-3f) && !Near(tg.entryOffset, new Vector3(-4, 1, 2), .1f), "flyIn: a rotated typography line turns the fly-in direction with it (same length)");
    }

    static void PulseAndExit()
    {
        LyricSong song; var perf = Perf(out song); Own(song, 0);
        var st = song.lines[0].style; st.pulseAt = 1.5f; st.pulseTime = .6f; st.pulseScale = 1.3f; st.exitStagger = .2f; st.exit = 9; st.exitDirection = new Vector3(3, 0, 0); st.exitEase = 1;
        float plainDuration = Perf(out song).tracks[0].song.Duration;
        var r = Layout(perf); var a = r.glyphs.First(g => g.line == 0 && g.character == 0); var e = r.glyphs.First(g => g.line == 0 && g.character == 4);
        T.Ok(Near(a.pulseStart, a.start + 1.5f) && Near(LyricGpuEval.Evaluate(a, a.pulseStart + .3f).scale, 1.3f) && Near(LyricGpuEval.Evaluate(a, a.pulseStart).scale, 1) && Near(LyricGpuEval.Evaluate(a, a.pulseStart + .6f).scale, 1) && Near(LyricGpuEval.Evaluate(a, a.pulseStart + 2).scale, 1),
            "pulse: grows to pulseScale once and is back to 1 afterwards");
        T.Ok(Near(e.pulseStart - a.pulseStart, .4f) && Near(LyricGpuEval.Evaluate(a, a.pulseStart + .3f).position, a.rest), "pulse: follows the stagger of the line, the position does not move");
        st.pulseAt = 0; var early = Layout(perf).glyphs.First(g => g.line == 0 && g.character == 0);
        T.Ok(Near(early.pulseStart, early.start + early.enter), "pulse: never starts before the entrance has finished");
        st.pulseAt = 1.5f;
        T.Ok(Near(a.end, 6) && Near(e.end, 6.8f) && Near(LyricGpuEval.Evaluate(e, 6.5f).scatter, 0) && LyricGpuEval.Evaluate(a, 6.5f).scatter > 0, "exitStagger: the characters leave one after another (first 6.0 s, last 6.8 s)");
        var half = LyricGpuEval.Evaluate(a, a.end + .5f);
        T.Ok(Near(half.position.x - a.rest.x, 3 * .25f) && Near(LyricGpuEval.Evaluate(a, a.end + 1).position.x - a.rest.x, 3), "exitEase: easeIn leaves slowly first (quarter of the way at half time) and reaches the full exitDirection");
        var perfD = perf; T.Ok(Near(perfD.tracks[0].song.Duration, Math.Max(plainDuration, 6 + 1 + .05f + .8f)) || perfD.tracks[0].song.Duration >= 7.85f - 1e-4f, "exitStagger: the song length covers the last character's exit");
        st.exitStagger = 1; song = perf.tracks[0].song; song.lines[0].text = new string('A', 31); song.lines[0].SyncCharacters();
        var longLine = Layout(perf).glyphs.Where(g => g.line == 0).ToList();
        T.Ok(Near(longLine.Max(g => g.end) - longLine.Min(g => g.end), LyricMotion.MaxExitSpread, 1e-3f), "exitStagger: a long line is capped at " + LyricMotion.MaxExitSpread + " s in total");
    }

    static void Texels()
    {
        LyricSong song; var perf = Perf(out song);
        var plain = Layout(perf).groups[0];
        T.Ok(plain.TexelsPerGlyph == LyricGpuFormat.TexelsPerGlyph && !plain.HasMotion2 && plain.texels.Length == plain.glyphs.Count * 12 * 4, "texels: without Motion 2.0 the data texture is 12 wide, as before");
        Own(song, 0); var st = song.lines[0].style; st.entrance = LyricMotion.EntranceFly; st.entryOffset = new Vector3(1, 2, 3); st.entrySpin = new Vector3(10, 20, 30); st.entryScale = .5f; st.enterEase = 5; st.exitEase = 3; st.pulseAt = 1; st.pulseTime = .5f; st.pulseScale = 1.25f;
        var grp = Layout(perf).groups[0]; int w = grp.TexelsPerGlyph;
        T.Ok(w == 16 && grp.BaseTexels == 12 && grp.texels.Length == grp.glyphs.Count * 16 * 4, "texels: a group that uses Motion 2.0 is 12 + 4 wide");
        var g = grp.glyphs.First(x => x.line == 0 && x.character == 1); int o = g.idInGroup * w * 4; var d = grp.texels;
        T.Ok(d[o + 12 * 4] == 1 && d[o + 12 * 4 + 1] == 2 && d[o + 12 * 4 + 2] == 3 && d[o + 12 * 4 + 3] == 5 + 8 * 3 && Near(d[o + 13 * 4], g.pulseStart) && d[o + 13 * 4 + 1] == .5f && d[o + 13 * 4 + 2] == 1.25f && d[o + 14 * 4] == 10 && d[o + 14 * 4 + 3] == .5f && d[o + 3 * 4 + 3] == LyricMotion.EntranceFly,
            "texels: entryOffset + ease pack, pulse, spin + scale are written after the legacy texels; texel 3 carries entrance id 14");
        var plainGlyph = grp.glyphs.First(x => x.line == 1); int po = plainGlyph.idInGroup * w * 4;
        T.Ok(d[po + 12 * 4 + 3] == 0 && d[po + 13 * 4 + 1] == 0 && d[po + 14 * 4 + 3] == 1, "texels: a glyph without Motion 2.0 in the same group gets the neutral values");
        var legacyRow = new float[48]; LyricGpuLayout.WriteTexels(g, legacyRow, 0);
        T.Ok(legacyRow.SequenceEqual(d.Skip(o).Take(48)), "texels: the first 12 texels of the row are the unchanged legacy writer");
        int[] bases = { LyricGpuFormat.TexelsPerGlyph, LyricGpuFormat.TexelsPerGlyphVisual, LyricGpuFormat.TexelsPerGlyphDust, LyricGpuFormat.TexelsPerGlyphBoost };
        T.Ok(bases.All(b => !bases.Contains(b + LyricGpuFormat.MotionTexels)) && bases.Select(b => b + LyricGpuFormat.MotionTexels).All(x => x > 21.5f || x == 16), "texels: no width with Motion 2.0 equals a width without it (the shader tells them apart by the width)");
    }

    static void Schema()
    {
        const string head = "{\"schema\":\"lyricparticlelive.show/1\",\"tracks\":[{\"track\":0,\"direction\":{\"lines\":[{\"index\":1,\"text\":\"Shine on us\",\"style\":{";
        string fly = head + "\"entrance\":\"flyIn\",\"entryOffset\":[-4,0.5,2],\"enter\":0.9,\"enterEase\":\"overshoot\",\"entryScale\":0.6,\"entrySpin\":[0,0,45],\"pulseAt\":1.2,\"pulseTime\":0.5,\"pulseScale\":1.25,\"exit\":\"directional\",\"exitDirection\":[3,0.8,0],\"exitEase\":\"easeIn\",\"exitStagger\":0.04,\"staggerOrder\":\"fromCenter\"},"
            + "\"characters\":[{\"index\":0,\"char\":\"S\",\"style\":{\"pulseScale\":1.4,\"entryOffset\":[0,3,0]}}]}]}}]}";
        var parsed = LyricShowSchema.Parse(fly);
        T.Ok(parsed.Ok, "schema: the new motion fields parse in show/1 (" + string.Join(" | ", parsed.Errors.ToArray()) + ")");
        T.Ok(!LyricShowSchema.Parse(fly.Replace("[-4,0.5,2]", "[-40,0,0]")).Ok && !LyricShowSchema.Parse(fly.Replace("\"overshoot\"", "\"elastic\"")).Ok && !LyricShowSchema.Parse(fly.Replace("\"pulseScale\":1.25", "\"pulseScale\":5")).Ok
             && !LyricShowSchema.Parse(fly.Replace("\"pulseScale\":1.4", "\"exitStagger\":0.1")).Ok && !LyricShowSchema.Parse(head.Replace("\"lines\":[", "\"common\":{\"enterEase\":\"linear\"},\"lines\":[") + "\"enter\":1}}]}}]}").Ok,
            "schema: out-of-range distance, unknown easing, too large a pulse, exitStagger on a character and the new fields in common are refused");
        var rig = ShowTests.MakeRig(); string state = rig.State();
        var plan = LyricShowCompose.Plan(rig.Targets, parsed.Doc, false, fly);
        T.Ok(plan.Errors.Count == 0 && plan.CanApply && plan.Changes.Any(c => c.Field == "entryOffset") && plan.Changes.Any(c => c.Field == "enterEase" && c.After == "overshoot") && plan.Changes.Any(c => c.Field == "exitStagger") && rig.State() == state, "plan: the new values are in the diff, nothing is changed yet (" + string.Join(" | ", plan.Errors.ToArray()) + ")");
        var res = LyricShowCompose.Apply(plan, rig.Targets, new ShowApplyHooks { CreateAsset = (o, k) => true });
        var st = rig.En.lines[1].style;
        T.Ok(res.Applied && st.entrance == LyricMotion.EntranceFly && Near(st.entryOffset, new Vector3(-4, .5f, 2)) && st.enterEase == 5 && st.exitEase == 1 && Near(st.exitStagger, .04f) && rig.En.lines[1].staggerOrder == 2 && rig.En.lines[1].characters[0].custom && Near(rig.En.lines[1].characters[0].style.entryOffset, new Vector3(0, 3, 0)) && Near(rig.En.lines[1].characters[0].style.pulseScale, 1.4f),
            "apply: line and character values are stored on the song");
        var again = LyricShowCompose.Plan(rig.Targets, LyricShowSchema.Parse(fly).Doc, false, fly);
        var rt = LyricDirectionSchema.Parse(LyricDirectionPlanner.Export(rig.En));
        T.Ok(again.Changes.Count == 0 && rt.Ok && LyricDirectionPlanner.Plan(rig.En, rt.Doc).Changes.Count == 0, "apply: applying again changes nothing; the export round-trips (" + string.Join(" | ", rt.Errors.ToArray()) + ")");
        var gl = LyricGpuLayout.Build(LyricPerformanceExportPlan.Create(rig.Perf), new Fonts(), new LyricGpuBuildOptions { typography = rig.Typo, visual = rig.Vis });
        var g0 = gl.glyphs.First(g => g.planTrack == 0 && g.line == 1 && g.character == 0); var g1 = gl.glyphs.First(g => g.planTrack == 0 && g.line == 1 && g.character == 1);
        T.Ok(g0.entrance == LyricMotion.EntranceFly && g1.entrance == LyricMotion.EntranceFly && Near(g0.pulseScale, 1.4f) && Near(g1.pulseScale, 1.25f) && !Near(g0.entryOffset, g1.entryOffset) && gl.groups[0].HasMotion2, "apply -> GPU layout: the line flies in, the character keeps its own direction and pulse");

        // comfort warnings
        var fast = LyricShowCompose.Plan(ShowTests.MakeRig().Targets, LyricShowSchema.Parse(head + "\"entrance\":\"flyIn\",\"entryOffset\":[10,0,0],\"enter\":0.2}}]}}]}").Doc, false, "f");
        var unused = LyricShowCompose.Plan(ShowTests.MakeRig().Targets, LyricShowSchema.Parse(head + "\"entrance\":\"fadeIn\",\"entryOffset\":[2,0,0]}}]}}]}").Doc, false, "u");
        var blink = LyricShowCompose.Plan(ShowTests.MakeRig().Targets, LyricShowSchema.Parse(head + "\"pulseAt\":1,\"pulseTime\":0.05,\"pulseScale\":1.5}}]}}]}").Doc, false, "b");
        T.Ok(fast.Errors.Count == 0 && fast.Warnings.Any(w => w.Contains("速すぎます")) && unused.Warnings.Any(w => w.Contains("flyIn のときだけ")) && blink.Warnings.Any(w => w.Contains("pulseTime が短すぎます")) && !plan.Warnings.Any(w => w.Contains("速すぎます")),
            "plan: too fast a fly-in, unused fly-in values and a blink-like pulse are warned about (never silently changed)");

        // line lock still protects: the same answer under a lock on that line
        var rl = ShowTests.MakeRig(); var t = rl.Targets; var ll = rl.En.lines[1];
        t.Guard = LyricShowGuard.Build(rl.Perf, new List<LyricLineLock> { new LyricLineLock { track = 0, line = 1, text = ll.text, start = ll.start } }, null);
        var lockedPlan = LyricShowCompose.Plan(t, LyricShowSchema.Parse(fly).Doc, false, fly);
        T.Ok(lockedPlan.Errors.Count == 0 && lockedPlan.Changes.Count == 0 && lockedPlan.Rejected.Count == 1, "lock: the new motion cannot reach a locked line either");

        var prompt = LyricShowPrompt.Build(ShowTests.MakeRig().Targets, new MoodPromptRequest { Impression = "x" }).Text;
        T.Ok(prompt.Contains("- flyIn: 【自由な3D飛来】") && prompt.Contains("entryOffset : [x, y, z] 各 -12〜12（行・文字）") && prompt.Contains("enterEase : ID文字列: auto | easeIn | easeOut | easeInOut | linear | overshoot | bounce（行・文字）") && prompt.Contains("exitStagger : 数値 0〜1（行）") && prompt.Contains("Motion Engine 2.0") && prompt.Contains("fromCenter"),
            "prompt: the AI is told exactly the ids and ranges the importer accepts");
    }

    static void ShaderText()
    {
        string s = File.ReadAllText("../../packages/com.menoustore.lyricparticlelive/Shaders/GpuLyric.shader");
        T.Ok(s.Contains("float EnterEase(int id, float t)") && s.Contains("float ExitEase(int id, float t)") && s.Contains("2.70158") && s.Contains("1.70158") && s.Contains("7.853981633974483") && s.Contains("entrance == " + LyricMotion.EntranceFly + ")"),
            "shader: the same easing functions / constants and the fly-in entrance id as the CPU reference");
        T.Ok(s.Contains("dataW > 21.5 || abs(dataW - 16) < .5") && s.Contains("dataW - " + LyricGpuFormat.MotionTexels) && s.Contains("VisData(id, baseW)") && s.Contains("VisData(id, baseW + 1)") && s.Contains("VisData(id, baseW + 2)"),
            "shader: reads the Motion 2.0 texels after the base width, and only for the widths that carry them");
    }
}
