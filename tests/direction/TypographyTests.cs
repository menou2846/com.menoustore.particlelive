using System;
using System.Collections.Generic;
using System.Linq;
using LyricParticleLive;
using UnityEngine;

// Phase D3A Typography Layout: Unity-independent. Placement of whole lines around the stage centre (live space), vertical flow, overlap modes,
// manual overrides, compatibility of the GPU lyric layout. Shader compilation, real rendering and VRChat are NOT covered here (no Unity).
static class TypographyTests
{
    sealed class Fake : ILyricGpuFontSource
    {
        public bool TryGet(int t, int l, char c, out LyricGpuGlyphMetrics m)
        {
            m = new LyricGpuGlyphMetrics { advance = 40, minX = 3, maxX = 37, minY = -6, maxY = 38, hasImage = !char.IsWhiteSpace(c) };
            return true;
        }
    }

    static bool Near(float a, float b, float tol = 1e-3f) { return Math.Abs(a - b) <= tol * Math.Max(1, Math.Max(Math.Abs(a), Math.Abs(b))); }
    static bool Near(Vector3 a, Vector3 b, float tol = 1e-3f) { return Near(a.x, b.x, tol) && Near(a.y, b.y, tol) && Near(a.z, b.z, tol); }

    static LyricSong NewSong(params string[] texts)
    {
        var song = ScriptableObject.CreateInstance<LyricSong>();
        song.useWindowsFont = true; song.includeMusic = false; song.divisions = 4; song.height = .2f;
        float t = 0;
        foreach (var text in texts)
        {
            var line = new LyricLine { text = text, start = t, end = t + 3, customStyle = true, style = song.DefaultStyle(), spacing = song.spacing, stagger = .05f };
            line.SyncCharacters(); song.lines.Add(line); t += 4;
        }
        return song;
    }

    static LyricPerformance Perf(LyricSong en, LyricSong ja = null, float jaOffset = 0)
    {
        var p = ScriptableObject.CreateInstance<LyricPerformance>();
        var a = p.Add(en, LyricTrackRole.Original); a.positionOffset = Vector3.zero; a.scale = 1;
        if (ja) { var b = p.Add(ja, LyricTrackRole.Translation); b.positionOffset = Vector3.zero; b.scale = 1; b.timeOffset = jaOffset; }
        return p;
    }

    static LyricGpuLayoutResult Build(LyricPerformance perf, LyricTypographySettings s, LyricGpuGrouping grouping = LyricGpuGrouping.Single)
    {
        var plan = LyricPerformanceExportPlan.Create(perf);
        return LyricGpuLayout.Build(plan, new Fake(), new LyricGpuBuildOptions { typography = s, grouping = grouping });
    }

    static LyricTypographySettings Settings(params LyricLineLayout[] lines)
    {
        var s = ScriptableObject.CreateInstance<LyricTypographySettings>();
        s.lines.AddRange(lines);
        return s;
    }

    static LyricLineLayout L(int track, int line, LyricLayoutPreset preset) { return new LyricLineLayout { trackIndex = track, lineIndex = line, preset = preset }; }

    // Glyph centre in live space: the lyric root sits at the first song's stage (position / rotation), world = offset + scale * local.
    static Vector3 Live(LyricPerformance perf, LyricGpuGlyph g)
    {
        var stage = perf.tracks[0].song;
        var root = g.trackOffset + g.rest * g.trackScale;
        return stage.position + LyricMat3.FromEuler(stage.rotation).Apply(root);
    }
    static List<Vector3> Line(LyricPerformance perf, LyricGpuLayoutResult r, int track, int line) { return r.glyphs.Where(g => g.planTrack == track && g.line == line).OrderBy(g => g.character).Select(g => Live(perf, g)).ToList(); }
    static Vector3 Mean(List<Vector3> v) { var s = Vector3.zero; foreach (var p in v) s = s + p; return s * (1f / v.Count); }
    static string Dump(LyricGpuLayoutResult r) { return string.Join("|", r.glyphs.Select(g => Program.Dump(g)).ToArray()) + "#" + string.Join("#", r.groups.Select(g => string.Join(",", g.texels.Select(f => f.ToString("R")).ToArray())).ToArray()); }

    public static void Run()
    {
        MathTests();
        CompatTests();
        PresetTests();
        OverrideTests();
        EmphasisAndFlowTests();
        MotionAndTimeTests();
        ValidationTests();
        DemoAndDirectorTests();
    }

    static void MathTests()
    {
        foreach (var e in new[] { new Vector3(0, 0, 0), new Vector3(30, 45, 60), new Vector3(-20, 170, 15), new Vector3(0, 180, 18), new Vector3(80, -30, 100) })
        {
            var m = LyricMat3.FromEuler(e);
            foreach (var v in new[] { new Vector3(1, 0, 0), new Vector3(0, 1, 0), new Vector3(.3f, -.7f, .5f) })
                T.Ok(Near(m.Apply(v), LyricGpuEval.RotateEuler(e, v)), "typo math: FromEuler matches the shader's RotateEuler " + e.x + "," + e.y + "," + e.z);
            var back = LyricMat3.FromEuler(m.ToEuler());
            T.Ok(Near(back.Apply(new Vector3(.3f, -.7f, .5f)), m.Apply(new Vector3(.3f, -.7f, .5f))), "typo math: ToEuler round trip " + e.x + "," + e.y + "," + e.z);
            var t = m.Transpose() * m;
            T.Ok(Near(t.Apply(new Vector3(1, 2, 3)), new Vector3(1, 2, 3)), "typo math: transpose is the inverse");
        }
        var a = LyricMat3.FromEuler(new Vector3(10, 20, 30)); var b = LyricMat3.FromEuler(new Vector3(-5, 40, 12));
        var v3 = new Vector3(.2f, .4f, -.6f);
        T.Ok(Near((a * b).Apply(v3), a.Apply(b.Apply(v3))), "typo math: matrix product composes rotations");
        var lock90 = LyricMat3.FromEuler(new Vector3(90, 0, 0)).ToEuler(); T.Ok(Near(lock90.x, 90) && !float.IsNaN(lock90.y + lock90.z), "typo math: gimbal lock (x = 90) gives a finite result");
    }

    static void CompatTests()
    {
        // without typography, with empty settings and with Default-only settings the glyph data is identical
        LyricSong en, ja;
        var perf = LyricGpuDemoData.Create("Yu Gothic", out en, out ja);
        string legacy = Dump(Build(perf, null));
        T.Ok(legacy == Dump(Build(perf, Settings())), "typo compat: empty settings = the legacy layout, glyph data and texels identical");
        var defaults = Settings(); for (int t = 0; t < 2; t++) for (int l = 0; l < 2; l++) defaults.lines.Add(L(t, l, LyricLayoutPreset.Default));
        T.Ok(legacy == Dump(Build(perf, defaults)), "typo compat: Default-only settings = the legacy layout");
        var demo = Build(perf, null);
        T.Ok(demo.glyphs.Count == en.lines.Sum(x => x.text.Count(c => !char.IsWhiteSpace(c))) + ja.lines.Sum(x => x.text.Count(c => !char.IsWhiteSpace(c))), "typo compat: the existing GPU demo glyph count is unchanged");
        T.Ok(Dump(Build(perf, null)) == legacy, "typo compat: the legacy layout is deterministic");

        // the same lines with a layout: same glyph count, same groups (1 Renderer / 1 Material), no extra data
        var s = Settings(L(0, 0, LyricLayoutPreset.TopCenter), L(1, 1, LyricLayoutPreset.VerticalLeft), L(0, 1, LyricLayoutPreset.BackgroundGiant));
        var laid = Build(perf, s);
        T.Ok(laid.glyphs.Count == demo.glyphs.Count && laid.groups.Count == 1 && demo.groups.Count == 1, "typo compat: same glyphs, still ONE group (1 Renderer / 1 Material)");
        T.Ok(laid.groups[0].VertexCount == demo.groups[0].VertexCount && laid.groups[0].texels.Length == demo.groups[0].texels.Length, "typo compat: same mesh and data texture size");
        T.Ok(Build(perf, s, LyricGpuGrouping.PerTrack).groups.Count == 2, "typo compat: grouping options still decide the Renderer count");
        T.Ok(Dump(Build(perf, s)) == Dump(laid), "typo: deterministic");
        // lines without an entry are untouched, even when other lines are laid out
        var untouched = laid.glyphs.Where(g => !(g.planTrack == 0 && (g.line == 0 || g.line == 1)) && !(g.planTrack == 1 && g.line == 1)).Select(g => Program.Dump(g)).ToArray();
        var original = demo.glyphs.Where(g => !(g.planTrack == 0 && (g.line == 0 || g.line == 1)) && !(g.planTrack == 1 && g.line == 1)).Select(g => Program.Dump(g)).ToArray();
        T.Ok(untouched.Length > 0 && untouched.SequenceEqual(original), "typo compat: lines without a layout entry keep identical glyph data");
        // timing is never touched
        T.Ok(laid.glyphs.Zip(demo.glyphs, (a, b) => a.start == b.start && a.end == b.end && a.enter == b.enter && a.scatterTime == b.scatterTime && a.rebuildSeconds == b.rebuildSeconds).All(x => x), "typo compat: start / end / enter / scatter times are unchanged");
        T.Ok(laid.glyphs.Zip(demo.glyphs, (a, b) => a.entrance == b.entrance && a.exit == b.exit && a.path == b.path && a.color.r == b.color.r).All(x => x), "typo compat: entrance / exit / path / colour are unchanged");
        T.Ok(laid.duration == demo.duration, "typo compat: output duration unchanged");
        // the library data model itself is not modified
        string before = Program.Dump(en) + Program.Dump(ja) + Program.Dump(perf.tracks[0].timeOffset);
        Build(perf, s);
        T.Ok(Program.Dump(en) + Program.Dump(ja) + Program.Dump(perf.tracks[0].timeOffset) == before, "typo compat: LyricSong / LyricPerformance are not modified");
    }

    static float Dist(LyricPerformance perf, LyricAvatarOverlap o) { var q = Settings(L(0, 1, LyricLayoutPreset.Left)); q.lines[0].overlap = o; return Math.Abs(Mean(Line(perf, Build(perf, q), 0, 1)).x); }
    static float TopY(LyricPerformance perf, LyricAvatarOverlap o) { var q = Settings(L(0, 0, LyricLayoutPreset.TopCenter)); q.lines[0].overlap = o; return Mean(Line(perf, Build(perf, q), 0, 0)).y; }
    static float ZOf(LyricPerformance perf, LyricDepthLayer d) { var q = Settings(L(0, 0, LyricLayoutPreset.TopCenter)); q.lines[0].depth = d; return Mean(Line(perf, Build(perf, q), 0, 0)).z; }
    static bool Rejects(LyricPerformance perf, Action<LyricLineLayout> edit, string contains)
    {
        var l = L(0, 0, LyricLayoutPreset.TopCenter); edit(l);
        var s = Settings(l);
        bool v = s.Validate().Any(e => e.Contains(contains));
        bool threw = false;
        try { Build(perf, s); } catch (InvalidOperationException ex) { threw = ex.Message.Contains(contains); }
        return v && threw;
    }

    static bool RejectsBuild(LyricPerformance perf, Action<LyricLineLayout> edit, string contains)
    {
        var l = L(0, 0, LyricLayoutPreset.TopCenter); edit(l);
        try { Build(perf, Settings(l)); } catch (InvalidOperationException ex) { return ex.Message.Contains(contains); }
        return false;
    }

    static void PresetTests()
    {
        var song = NewSong("HELLO", "WORLD", "MORE", "LEFT", "RIGHT", "THIRD");
        var perf = Perf(song);
        var st = new LyricStageComposition();
        var s = Settings(L(0, 0, LyricLayoutPreset.TopCenter), L(0, 1, LyricLayoutPreset.Left), L(0, 2, LyricLayoutPreset.Right));
        s.stage = st;
        var r = Build(perf, s);
        var top = Line(perf, r, 0, 0); var left = Line(perf, r, 0, 1); var right = Line(perf, r, 0, 2);
        T.Ok(top.All(p => p.y > st.center.y + st.avatarHeight), "typo top: every glyph is above the avatar's head");
        T.Ok(Near(Mean(top).x, st.center.x) && Near(Mean(top).z, st.center.z + st.midDistance), "typo top: centred on the stage, on the mid layer");
        T.Ok(top.Zip(top.Skip(1), (a, b) => a.x > b.x).All(x => x), "typo top: reads left to right for the audience (world -X)");
        T.Ok(left.All(p => p.x > st.center.x + st.avatarRadius), "typo left: clear of the avatar on the screen-left side (+X)");
        T.Ok(right.All(p => p.x < st.center.x - st.avatarRadius), "typo right: clear of the avatar on the screen-right side (-X)");
        T.Ok(Near(Mean(Line(perf, Build(perf, Settings(L(0, 1, LyricLayoutPreset.Right))), 0, 1)).x, -Mean(left).x), "typo left / right: mirror images");
        T.Ok(left.Zip(left.Skip(1), (a, b) => a.x > b.x).All(x => x), "typo left: text still reads left to right");

        // stage centre moves everything
        var moved = Settings(L(0, 0, LyricLayoutPreset.TopCenter)); moved.stage = new LyricStageComposition { center = new Vector3(2, 0, -1) };
        var mt = Line(perf, Build(perf, moved), 0, 0);
        T.Ok(Near(Mean(mt).x, 2) && Near(Mean(mt).z, -1 + st.midDistance), "typo stage: moving the stage centre moves the composition");
        var tall = Settings(L(0, 0, LyricLayoutPreset.TopCenter)); tall.stage = new LyricStageComposition { avatarHeight = 2.2f };
        T.Ok(Mean(Line(perf, Build(perf, tall), 0, 0)).y > Mean(top).y + .5f, "typo stage: a taller avatar lifts the overhead line");

        // alternate: deterministic L, R, L ... with a manual side that does not reshuffle the others
        var alt = Settings(L(0, 2, LyricLayoutPreset.Alternate), L(0, 3, LyricLayoutPreset.Alternate), L(0, 4, LyricLayoutPreset.Alternate));
        var ar = Build(perf, alt);
        float x0 = Mean(Line(perf, ar, 0, 2)).x, x1 = Mean(Line(perf, ar, 0, 3)).x, x2 = Mean(Line(perf, ar, 0, 4)).x;
        T.Ok(x0 > 0 && x1 < 0 && x2 > 0, "typo alternate: left, right, left in line order");
        alt.lines[1].side = LyricSide.Left;
        var ar2 = Build(perf, alt);
        T.Ok(Mean(Line(perf, ar2, 0, 3)).x > 0 && Mean(Line(perf, ar2, 0, 2)).x > 0 && Mean(Line(perf, ar2, 0, 4)).x > 0, "typo alternate: a manual side overrides that line only");
        alt.lines[1].side = LyricSide.Auto; alt.lines[0].side = LyricSide.Right;
        var ar3 = Build(perf, alt);
        T.Ok(Mean(Line(perf, ar3, 0, 2)).x < 0 && Mean(Line(perf, ar3, 0, 3)).x < 0 && Mean(Line(perf, ar3, 0, 4)).x > 0, "typo alternate: flipping line 1 does not reshuffle lines 2 and 3");
        T.Ok(Dump(ar) == Dump(Build(perf, Settings(L(0, 2, LyricLayoutPreset.Alternate), L(0, 3, LyricLayoutPreset.Alternate), L(0, 4, LyricLayoutPreset.Alternate)))), "typo alternate: deterministic");

        // vertical writing: one column, characters stacked downwards, not a rotated horizontal line
        var vs = Settings(L(0, 0, LyricLayoutPreset.VerticalLeft), L(0, 1, LyricLayoutPreset.VerticalRight));
        var vr = Build(perf, vs);
        var vl = Line(perf, vr, 0, 0); var vrr = Line(perf, vr, 0, 1);
        T.Ok(vl.All(p => Near(p.x, vl[0].x)) && vl.Zip(vl.Skip(1), (a, b) => a.y > b.y).All(x => x), "typo vertical: one column, characters go downwards");
        T.Ok(Near(vl[0].y - vl[1].y, vl[1].y - vl[2].y), "typo vertical: even cell steps");
        T.Ok(vl[0].x > st.avatarRadius && vrr[0].x < -st.avatarRadius, "typo vertical: left / right of the avatar");
        var gv = vr.glyphs.First(g => g.line == 0);
        T.Ok(Near(gv.rotation, new Vector3(0, 0, 0)), "typo vertical: the characters themselves are not rotated (upright, stacked)");
        T.Ok(Near(gv.scale, new Vector3(.2f, .2f, .2f)), "typo vertical: character size unchanged");
        var hz = Line(perf, Build(perf, Settings(L(0, 0, LyricLayoutPreset.Left))), 0, 0);
        T.Ok(Math.Abs(hz[0].y - hz[1].y) < 1e-4f && Math.Abs(vl[0].x - vl[1].x) < 1e-4f, "typo vertical: horizontal keeps y constant, vertical keeps x constant");
        T.Ok(Build(perf, vs).warnings.Any(w => w.Contains("縦書きV1")), "typo vertical: Latin letters trigger the V1 limitation warning");
        var jp = NewSong("星屑の夜に"); var jr = Build(Perf(jp), Settings(L(0, 0, LyricLayoutPreset.VerticalLeft)));
        T.Ok(!jr.warnings.Any(w => w.Contains("縦書きV1")), "typo vertical: plain Japanese kana / kanji need no warning");
        var jp2 = NewSong("ひかり、とー"); T.Ok(Build(Perf(jp2), Settings(L(0, 0, LyricLayoutPreset.VerticalRight))).warnings.Any(w => w.Contains("、") && w.Contains("ー")), "typo vertical: punctuation / long vowel mark warn");

        // diagonal: the line rises towards its side by the stage angle
        var ds = Settings(L(0, 0, LyricLayoutPreset.Diagonal));
        var dl = Line(perf, Build(perf, ds), 0, 0);
        float dx = dl[0].x - dl[dl.Count - 1].x, dy = dl[dl.Count - 1].y - dl[0].y;
        T.Ok(Near((float)Math.Atan2(dy, dx) / Mathf.Deg2Rad, st.diagonalAngle, .02f), "typo diagonal: slope equals the stage angle (" + (float)Math.Atan2(dy, dx) / Mathf.Deg2Rad + ")");
        T.Ok(Mean(dl).x < 0, "typo diagonal: default side is the screen-right");
        var dleft = Settings(L(0, 0, LyricLayoutPreset.Diagonal)); dleft.lines[0].side = LyricSide.Left;
        var dll = Line(perf, Build(perf, dleft), 0, 0);
        T.Ok(Mean(dll).x > 0 && dll[dll.Count - 1].y < dll[0].y, "typo diagonal: side override moves it to the screen-left, rising towards the left");
        var gd = Build(perf, ds).glyphs[0];
        T.Ok(Math.Abs(gd.rotation.z) > 1, "typo diagonal: the glyphs are tilted with the line");

        // giant background / foreground
        var normal = Build(perf, Settings(L(0, 0, LyricLayoutPreset.TopCenter))).glyphs[0].scale.y;
        var giant = Build(perf, Settings(L(0, 0, LyricLayoutPreset.BackgroundGiant)));
        var fg = Build(perf, Settings(L(0, 0, LyricLayoutPreset.ForegroundEmphasis)));
        T.Ok(Near(giant.glyphs[0].scale.y, normal * 4), "typo giant: base scale 4x");
        T.Ok(Near(fg.glyphs[0].scale.y, normal * 1.5f), "typo foreground: base scale 1.5x");
        var gp = Line(perf, giant, 0, 0); var fp = Line(perf, fg, 0, 0);
        T.Ok(Mean(gp).z < st.center.z && Mean(fp).z > st.center.z + st.midDistance, "typo depth: giant behind the avatar, foreground in front");
        T.Ok(Near(Mean(gp).x, st.center.x) && Near(Mean(fp).x, st.center.x), "typo giant / foreground: centred on the stage");
        T.Ok(Near(Mean(gp).y, st.center.y + st.avatarHeight * .55f, .25f), "typo giant: dramatic overlap by default = centred on the torso");
        var giantScaled = Build(perf, Settings(new LyricLineLayout { trackIndex = 0, lineIndex = 0, preset = LyricLayoutPreset.BackgroundGiant, scale = 2 }));
        T.Ok(Near(giantScaled.glyphs[0].scale.y, normal * 8), "typo giant: the line's scale multiplies the preset's base scale");

        // overlap modes: avoid -> soft -> dramatic bring the line towards the avatar
        float avoid = Dist(perf, LyricAvatarOverlap.Avoid), soft = Dist(perf, LyricAvatarOverlap.Soft), dram = Dist(perf, LyricAvatarOverlap.Dramatic);
        T.Ok(avoid > soft && soft > dram && dram < .05f, "typo overlap: Avoid > Soft > Dramatic towards the avatar (" + avoid + " / " + soft + " / " + dram + ")");
        T.Ok(TopY(perf, LyricAvatarOverlap.Avoid) > TopY(perf, LyricAvatarOverlap.Soft) && TopY(perf, LyricAvatarOverlap.Soft) > TopY(perf, LyricAvatarOverlap.Dramatic), "typo overlap: the overhead line comes down with Soft / Dramatic");
        var avoidGiant = Settings(L(0, 0, LyricLayoutPreset.BackgroundGiant)); avoidGiant.lines[0].overlap = LyricAvatarOverlap.Avoid;
        T.Ok(Line(perf, Build(perf, avoidGiant), 0, 0).Min(p => p.y) > st.center.y + st.avatarHeight - .01f, "typo overlap: an Avoid giant word sits above the head");

        // layered: simultaneous lines get different layers and are stacked
        var two = NewSong("AAAA", "BBBB"); two.lines[1].start = 1; two.lines[1].end = 4;
        var three = NewSong("CCCC"); three.lines[0].start = 1.5f; three.lines[0].end = 4;
        var lp = Perf(two, three);
        var ls = Settings(L(0, 0, LyricLayoutPreset.Layered), L(0, 1, LyricLayoutPreset.Layered), L(1, 0, LyricLayoutPreset.Layered));
        var lr = Build(lp, ls);
        var zs = new[] { Mean(Line(lp, lr, 0, 0)).z, Mean(Line(lp, lr, 0, 1)).z, Mean(Line(lp, lr, 1, 0)).z };
        var ys = new[] { Mean(Line(lp, lr, 0, 0)).y, Mean(Line(lp, lr, 0, 1)).y, Mean(Line(lp, lr, 1, 0)).y };
        T.Ok(zs.Distinct().Count() == 3 && zs[0] < zs[1] && zs[1] < zs[2], "typo layered: three simultaneous lines on background / mid / foreground layers");
        T.Ok(ys.Distinct().Count() == 3 && ys[0] > ys[1] && ys[1] > ys[2], "typo layered: stacked vertically in rank order");
        var seq = Perf(NewSong("AAAA", "BBBB"));   // lines 0-3 and 4-7: not simultaneous
        var sr = Build(seq, Settings(L(0, 0, LyricLayoutPreset.Layered), L(0, 1, LyricLayoutPreset.Layered)));
        T.Ok(Near(Mean(Line(seq, sr, 0, 0)).y, Mean(Line(seq, sr, 0, 1)).y) && Near(Mean(Line(seq, sr, 0, 0)).z, Mean(Line(seq, sr, 0, 1)).z), "typo layered: lines that are not simultaneous are not stacked");
        T.Ok(Dump(lr) == Dump(Build(lp, Settings(L(0, 0, LyricLayoutPreset.Layered), L(0, 1, LyricLayoutPreset.Layered), L(1, 0, LyricLayoutPreset.Layered)))), "typo layered: deterministic");
        // an explicit layer wins
        ls.lines[0].depth = LyricDepthLayer.Foreground;
        T.Ok(Mean(Line(lp, Build(lp, ls), 0, 0)).z > st.center.z + st.midDistance, "typo layered: a manual depth layer wins over the automatic one");
        // depth layers on a plain preset
        T.Ok(ZOf(perf, LyricDepthLayer.Background) < ZOf(perf, LyricDepthLayer.Mid) && ZOf(perf, LyricDepthLayer.Mid) < ZOf(perf, LyricDepthLayer.Foreground), "typo depth: layers order background < mid < foreground");
    }

    static void OverrideTests()
    {
        var song = NewSong("HELLO", "WORLD");
        var perf = Perf(song);
        var manual = L(0, 0, LyricLayoutPreset.Left);
        manual.positionOverride = true; manual.position = new Vector3(1.5f, 2.5f, -0.5f);
        var r = Build(perf, Settings(manual));
        T.Ok(Near(Mean(Line(perf, r, 0, 0)), new Vector3(1.5f, 2.5f, -0.5f), .1f), "typo manual: a manual position wins over the preset");
        manual.positionOverride = false;
        T.Ok(Mean(Line(perf, Build(perf, Settings(manual)), 0, 0)).x != 1.5f, "typo manual: without the override the preset decides again");

        // manual rotation replaces the preset's (Diagonal)
        var rot = L(0, 0, LyricLayoutPreset.Diagonal); rot.rotationOverride = true; rot.rotation = new Vector3(0, 0, 0);
        var rl = Line(perf, Build(perf, Settings(rot)), 0, 0);
        T.Ok(Math.Abs(rl[0].y - rl[rl.Count - 1].y) < 1e-3f, "typo manual: rotationOverride replaces the diagonal tilt");
        var rot2 = L(0, 0, LyricLayoutPreset.Left); rot2.rotationOverride = true; rot2.rotation = new Vector3(0, 0, 90);
        var r2 = Line(perf, Build(perf, Settings(rot2)), 0, 0);
        T.Ok(Math.Abs(r2[0].x - r2[r2.Count - 1].x) < 1e-3f && r2[0].y != r2[r2.Count - 1].y, "typo manual: a 90 degree roll stands the line up");
        // rotation without override is added on top of the preset
        var add = L(0, 0, LyricLayoutPreset.TopCenter); add.rotation = new Vector3(0, 0, 30);
        var al = Line(perf, Build(perf, Settings(add)), 0, 0);
        T.Ok(Near((float)Math.Atan2(al[al.Count - 1].y - al[0].y, al[0].x - al[al.Count - 1].x) / Mathf.Deg2Rad, 30, .02f), "typo manual: rotation is added on top of the preset");

        // scale
        var sc = L(0, 0, LyricLayoutPreset.TopCenter); sc.scale = 2; sc.scaleOverride = true;
        T.Ok(Near(Build(perf, Settings(sc)).glyphs[0].scale.y, .4f), "typo manual: scaleOverride is absolute");
        var sc2 = L(0, 0, LyricLayoutPreset.Left); sc2.scale = 2;
        T.Ok(Near(Build(perf, Settings(sc2)).glyphs[0].scale.y, .4f), "typo manual: scale doubles the glyph size");
        var big = Line(perf, Build(perf, Settings(sc2)), 0, 0); var small = Line(perf, Build(perf, Settings(L(0, 0, LyricLayoutPreset.Left))), 0, 0);
        T.Ok(Math.Abs(big[0].x - big[1].x) > Math.Abs(small[0].x - small[1].x) * 1.9f, "typo manual: scale also spreads the characters");

        // alignment: Start / End put the anchor at the line's start / end
        var cen = L(0, 0, LyricLayoutPreset.TopCenter);
        var sta = L(0, 0, LyricLayoutPreset.TopCenter); sta.alignment = LyricAlignment.Start;
        var end = L(0, 0, LyricLayoutPreset.TopCenter); end.alignment = LyricAlignment.End;
        float cx = Mean(Line(perf, Build(perf, Settings(cen)), 0, 0)).x, sx = Mean(Line(perf, Build(perf, Settings(sta)), 0, 0)).x, ex = Mean(Line(perf, Build(perf, Settings(end)), 0, 0)).x;
        T.Ok(Near(cx, 0) && sx < cx && ex > cx && Near(cx - sx, ex - cx), "typo alignment: Start extends towards the reading direction from the anchor, End backwards (world -X is reading direction)");
        var anchorStart = L(0, 0, LyricLayoutPreset.Default); anchorStart.positionOverride = true; anchorStart.position = new Vector3(0, 1, 0); anchorStart.alignment = LyricAlignment.Start;
        var first = Line(perf, Build(perf, Settings(anchorStart)), 0, 0);
        T.Ok(first[0].x < .2f && first[0].x > -.2f && first[first.Count - 1].x < first[0].x, "typo alignment: a manual anchor with Start begins at the anchor");

        // character spacing override
        var sp = L(0, 0, LyricLayoutPreset.TopCenter); sp.spacingOverride = true; sp.charSpacing = .3f;
        var wide = Line(perf, Build(perf, Settings(sp)), 0, 0); var norm = Line(perf, Build(perf, Settings(L(0, 0, LyricLayoutPreset.TopCenter))), 0, 0);
        T.Ok(Near(Math.Abs(wide[0].x - wide[1].x) - Math.Abs(norm[0].x - norm[1].x), .3f - song.spacing, .02f), "typo manual: charSpacing replaces the song spacing");

        // Default preset with tweaks keeps its legacy place
        var tw = L(0, 0, LyricLayoutPreset.Default); tw.scale = 2;
        var legacy = Build(perf, null).glyphs[0]; var twr = Build(perf, Settings(tw)).glyphs[0];
        T.Ok(Near(twr.scale.y, legacy.scale.y * 2) && Near(twr.rest.y, legacy.rest.y * 2) && Near(twr.rest.z, 0), "typo manual: Default + scale stays in place and scales");
    }

    static void EmphasisAndFlowTests()
    {
        var song = NewSong("ABCDE");
        var perf = Perf(song);
        var plain = Build(perf, Settings(L(0, 0, LyricLayoutPreset.TopCenter)));
        var emph = L(0, 0, LyricLayoutPreset.TopCenter); emph.emphasis.Add(new LyricCharEmphasis { index = 2, scale = 1.8f });
        var er = Build(perf, Settings(emph));
        T.Ok(Near(er.glyphs[2].scale.y, plain.glyphs[2].scale.y * 1.8f) && Near(er.glyphs[1].scale.y, plain.glyphs[1].scale.y), "typo emphasis: only the marked character grows");
        var pl = Line(perf, plain, 0, 0); var el = Line(perf, er, 0, 0);
        T.Ok(Near(el[1].x - el[2].x, (pl[1].x - pl[2].x) * 1.4f, .08f) || el[1].x - el[2].x > pl[1].x - pl[2].x, "typo emphasis: the gap around a big character widens");
        // no overlap between neighbours: distance between centres >= half advance of both
        float adv = 40f / 64 * .2f;
        bool clear = true;
        for (int i = 0; i + 1 < el.Count; i++)
        {
            float ki = i == 2 ? 1.8f : 1, kj = i + 1 == 2 ? 1.8f : 1;
            clear &= Math.Abs(el[i].x - el[i + 1].x) >= (adv * ki + adv * kj) / 2 - 1e-4f;
        }
        T.Ok(clear, "typo emphasis: enlarged characters do not collide with their neighbours (advance follows the size)");
        T.Ok(er.warnings.Count(w => w.Contains("強調")) == 0, "typo emphasis: a moderate size gives no warning");
        var huge = L(0, 0, LyricLayoutPreset.TopCenter); huge.emphasis.Add(new LyricCharEmphasis { index = 1, scale = 3.5f });
        T.Ok(Build(perf, Settings(huge)).warnings.Any(w => w.Contains("強調文字 2")), "typo emphasis: a very large size warns");
        var vert = L(0, 0, LyricLayoutPreset.VerticalLeft); vert.emphasis.Add(new LyricCharEmphasis { index = 1, scale = 2 });
        var vl = Line(perf, Build(perf, Settings(vert)), 0, 0);
        T.Ok(Near(vl[0].y - vl[1].y, (.2f + .4f) / 2 + song.spacing, .01f) && Near(vl[2].y - vl[3].y, .2f + song.spacing, .01f), "typo emphasis: vertical cells follow the character size");
        var def = L(0, 0, LyricLayoutPreset.Default); def.emphasis.Add(new LyricCharEmphasis { index = 0, scale = 2 });
        var legacy = Build(perf, null); var dr = Build(perf, Settings(def));
        T.Ok(Near(dr.glyphs[0].scale.y, legacy.glyphs[0].scale.y * 2) && Near(dr.glyphs[3].scale.y, legacy.glyphs[3].scale.y), "typo emphasis: works on the Default preset too");

        // flow unit tests
        var chars = Enumerable.Range(0, 3).Select(i => new LyricFlowChar { advance = .1f, cellW = .1f, cellH = .2f, inkCx = .05f, inkCy = .1f }).ToArray();
        var h = LyricTypographyFlow.Layout(chars, false, .02f); var v = LyricTypographyFlow.Layout(chars, true, .02f);
        T.Ok(Near(h.width, .34f) && Near(h.height, .2f) && h.offsets[0].x < h.offsets[1].x && h.offsets.All(o => Near(o.y, .1f)), "typo flow: horizontal extents and order");
        T.Ok(Near(v.height, .64f) && Near(v.width, .1f) && v.offsets[0].y > v.offsets[1].y && v.offsets.All(o => o.x == 0), "typo flow: vertical extents and order");
        T.Ok(Near(h.offsets[1].x - h.offsets[0].x, .12f) && Near(v.offsets[0].y - v.offsets[1].y, .22f), "typo flow: steps = size + spacing");
        T.Ok(Near(v.offsets.Average(o => o.y), 0) && Near(h.offsets.Average(o => o.x), 0), "typo flow: the box is centred");
        T.Ok(LyricTypographyFlow.IsVerticalSensitive('、') && LyricTypographyFlow.IsVerticalSensitive('A') && LyricTypographyFlow.IsVerticalSensitive('ー') && !LyricTypographyFlow.IsVerticalSensitive('星') && !LyricTypographyFlow.IsVerticalSensitive('あ'), "typo flow: vertical-sensitive characters");
    }

    static void MotionAndTimeTests()
    {
        // 3D helix / scatter / rebuild coexist: the motion turns and scales with the line, the timing does not change
        var song = NewSong("HELIX");
        var style = song.lines[0].style; style.path = LyricMotion.PathHelix; style.move = new Vector3(0, .1f, 0); style.radius = .05f; style.turns = 1; style.pathRotation = new Vector3(0, 0, 20); style.drift = .04f;
        var perf = Perf(song);
        var legacy = Build(perf, null).glyphs[0];
        var s = Settings(L(0, 0, LyricLayoutPreset.Diagonal));
        var g = Build(perf, s).glyphs[0];
        T.Ok(g.path == LyricMotion.PathHelix && g.turns == legacy.turns && g.pathStrength == legacy.pathStrength, "typo motion: the helix path id and parameters stay");
        T.Ok(Near(g.move.magnitude, legacy.move.magnitude, .001f) && Math.Abs(g.move.x) > .01f, "typo motion: the move vector keeps its length and turns with the diagonal");
        var R = LyricMat3.FromEuler(new Vector3(0, 0, s.stage.diagonalAngle));
        T.Ok(Near(g.move, R.Apply(legacy.move), .01f), "typo motion: move is rotated by the line rotation");
        T.Ok(Near(LyricGpuEval.RotateEuler(g.rotation, new Vector3(1, 0, 0)), R.Apply(LyricGpuEval.RotateEuler(legacy.rotation, new Vector3(1, 0, 0))), .01f), "typo motion: the glyph rotation composes with the line rotation");
        T.Ok(Near(LyricGpuEval.RotateEuler(g.pathRotation, new Vector3(0, 1, 0)), R.Apply(LyricGpuEval.RotateEuler(legacy.pathRotation, new Vector3(0, 1, 0))), .01f), "typo motion: the path frame turns with the line");
        T.Ok(g.drift == legacy.drift && g.entrance == legacy.entrance && g.exit == legacy.exit, "typo motion: drift (unscaled line) / entrance / exit stay");
        var big = Build(perf, Settings(L(0, 0, LyricLayoutPreset.BackgroundGiant))).glyphs[0];
        T.Ok(Near(big.move.magnitude, legacy.move.magnitude * 4, .01f) && Near(big.radius, legacy.radius * 4) && Near(big.drift, legacy.drift * 4), "typo motion: move / radius / drift scale with a giant line");
        var big2 = Build(perf, Settings(L(0, 0, LyricLayoutPreset.BackgroundGiant)));
        T.Ok(big2.glyphs[0].rebuildSeconds == legacy.rebuildSeconds && big2.glyphs[0].end == legacy.end, "typo motion: the rebuild window and times are unchanged");
        // CPU shader reference still runs on baked glyphs (no NaN)
        var pose = LyricGpuEval.Evaluate(g, g.start + 1);
        T.Ok(!float.IsNaN(pose.position.x + pose.position.y + pose.position.z + pose.scale), "typo motion: the GPU evaluation of a baked glyph is finite");
        // bounds still contain every glyph (frustum culling must not drop a laid out line)
        var layout = Build(perf, Settings(L(0, 0, LyricLayoutPreset.BackgroundGiant)));
        var grp = layout.groups[0];
        T.Ok(layout.glyphs.All(x => { var c = x.trackOffset + x.rest * x.trackScale; return c.x >= grp.boundsMin.x && c.x <= grp.boundsMax.x && c.y >= grp.boundsMin.y && c.y <= grp.boundsMax.y && c.z >= grp.boundsMin.z && c.z <= grp.boundsMax.z; }), "typo motion: group bounds contain the laid out glyphs");

        // EN / JA with a time offset: timing is exactly what it was without a layout, placement does not depend on the offset
        var en = NewSong("TOP", "SIDE"); var ja = NewSong("縦書き");
        var tp = Perf(en, ja, 1.5f);
        var set = Settings(L(0, 0, LyricLayoutPreset.TopCenter), L(1, 0, LyricLayoutPreset.VerticalLeft));
        var with = Build(tp, set); var without = Build(tp, null);
        T.Ok(with.glyphs.Zip(without.glyphs, (a, b) => a.start == b.start && a.end == b.end).All(x => x), "typo time: EN / JA start and end are identical with and without a layout");
        T.Ok(with.glyphs.Where(x => x.planTrack == 1).All(x => Near(x.start, 1.5f + x.start - 1.5f) && x.timeOffset == 1.5f), "typo time: the JA track keeps its Time Offset");
        var tp0 = Perf(en, ja, 0);
        T.Ok(Near(Mean(Line(tp, with, 1, 0)), Mean(Line(tp0, Build(tp0, set), 1, 0))), "typo time: the placement is the same for any Time Offset");
        // track scale / offset: the composition is in live space, so the box centre does not move
        var ts = Perf(en, ja); ts.tracks[0].scale = .5f; ts.tracks[0].positionOffset = new Vector3(.3f, -.2f, .1f);
        var cs = Mean(Line(ts, Build(ts, set), 0, 0)); var cn = Mean(Line(tp0, Build(tp0, set), 0, 0));
        T.Ok(Near(cs.x, cn.x, .02f) && Near(cs.y, cn.y, .06f) && Near(cs.z, cn.z, .02f), "typo time: track scale / position offset do not move the composition");
        var tglyph = Build(ts, set).glyphs[0]; var nglyph = Build(tp0, set).glyphs[0];
        T.Ok(Near(tglyph.scale.y, nglyph.scale.y) && Near(tglyph.trackScale, nglyph.trackScale * .5f), "typo time: the line scale is relative to what the track gives (track scale keeps scaling the result)");
        // a different stage rotation (not the default 180 degrees) is converted correctly
        var rot = NewSong("ROT"); rot.rotation = new Vector3(0, 90, 0); rot.position = new Vector3(1, 1, 1);
        var rp = Perf(rot); var rs = Settings(L(0, 0, LyricLayoutPreset.Left));
        var rl = Line(rp, Build(rp, rs), 0, 0);
        T.Ok(rl.All(p => p.x > rs.stage.avatarRadius), "typo stage frame: live-space placement is independent of the lyric root's own position / rotation");
        // glyph facing: a line faces the audience (+Z) whatever the root rotation is
        var gl = Build(rp, rs).glyphs[0];
        var facing = LyricMat3.FromEuler(rot.rotation).Apply(LyricMat3.FromEuler(gl.rotation).Apply(new Vector3(0, 0, -1)));
        T.Ok(Near(facing, new Vector3(0, 0, 1), .01f), "typo stage frame: the line's quad faces the audience on +Z");
        T.Ok(Near(LyricMat3.FromEuler(new Vector3(0, 180, 0)).Apply(new Vector3(0, 0, -1)), new Vector3(0, 0, 1), .001f), "typo stage frame: Y 180 turns a quad's front (-Z) towards +Z");
    }

    static void ValidationTests()
    {
        var song = NewSong("HELLO", "WORLD");
        var perf = Perf(song);
        var nan = float.NaN; var inf = float.PositiveInfinity;
        T.Ok(Rejects(perf, l => l.scale = 0, "Scale"), "typo invalid: scale 0");
        T.Ok(Rejects(perf, l => l.scale = nan, "Scale"), "typo invalid: NaN scale");
        T.Ok(Rejects(perf, l => l.scale = 100, "Scale"), "typo invalid: scale too large");
        T.Ok(Rejects(perf, l => { l.positionOverride = true; l.position = new Vector3(nan, 0, 0); }, "位置"), "typo invalid: NaN position");
        T.Ok(Rejects(perf, l => { l.positionOverride = true; l.position = new Vector3(0, 1e6f, 0); }, "位置"), "typo invalid: huge position");
        T.Ok(Rejects(perf, l => { l.rotationOverride = true; l.rotation = new Vector3(0, inf, 0); }, "回転"), "typo invalid: infinite rotation");
        T.Ok(Rejects(perf, l => { l.spacingOverride = true; l.charSpacing = -1; }, "文字間隔"), "typo invalid: negative spacing");
        T.Ok(Rejects(perf, l => { l.spacingOverride = true; l.charSpacing = 5; }, "文字間隔"), "typo invalid: huge spacing");
        T.Ok(Rejects(perf, l => l.emphasis.Add(new LyricCharEmphasis { index = 1, scale = 5 }), "倍率"), "typo invalid: emphasis scale 5");
        T.Ok(Rejects(perf, l => l.emphasis.Add(new LyricCharEmphasis { index = 1, scale = .1f }), "倍率"), "typo invalid: emphasis scale 0.1");
        T.Ok(Rejects(perf, l => l.emphasis.Add(new LyricCharEmphasis { index = -1, scale = 1.5f }), "強調文字の位置"), "typo invalid: negative emphasis index");
        T.Ok(Rejects(perf, l => { l.emphasis.Add(new LyricCharEmphasis { index = 1 }); l.emphasis.Add(new LyricCharEmphasis { index = 1 }); }, "重複"), "typo invalid: duplicate emphasis index");
        T.Ok(Rejects(perf, l => l.preset = (LyricLayoutPreset)42, "レイアウト"), "typo invalid: unknown preset");
        T.Ok(Rejects(perf, l => l.overlap = (LyricAvatarOverlap)42, "重なり"), "typo invalid: unknown overlap");
        T.Ok(Rejects(perf, l => l.depth = (LyricDepthLayer)42, "奥行き"), "typo invalid: unknown depth layer");
        T.Ok(Rejects(perf, l => l.alignment = (LyricAlignment)42, "揃え"), "typo invalid: unknown alignment");
        T.Ok(Rejects(perf, l => l.side = (LyricSide)42, "左右"), "typo invalid: unknown side");
        T.Ok(RejectsBuild(perf, l => l.emphasis.Add(new LyricCharEmphasis { index = 9, scale = 1.5f }), "文字数"), "typo invalid: emphasis beyond the line's text");
        T.Ok(RejectsBuild(perf, l => l.lineIndex = 9, "この行がありません"), "typo invalid: a line that does not exist");
        T.Ok(RejectsBuild(perf, l => l.trackIndex = 3, "出力されません"), "typo invalid: a track that does not exist");
        // duplicates, stage, null entries, count
        var dup = Settings(L(0, 0, LyricLayoutPreset.Left), L(0, 0, LyricLayoutPreset.Right));
        T.Ok(dup.Validate().Any(e => e.Contains("重複")), "typo invalid: duplicate line entry");
        var badStage = Settings(L(0, 0, LyricLayoutPreset.Left)); badStage.stage.avatarHeight = nan;
        T.Ok(badStage.Validate().Any(e => e.Contains("アバターの高さ")), "typo invalid: NaN avatar height");
        badStage.stage.avatarHeight = 1.6f; badStage.stage.diagonalAngle = 80;
        T.Ok(badStage.Validate().Any(e => e.Contains("斜め")), "typo invalid: diagonal angle out of range");
        badStage.stage.diagonalAngle = 18; badStage.stage.center = new Vector3(inf, 0, 0);
        T.Ok(badStage.Validate().Any(e => e.Contains("ステージ中心")), "typo invalid: infinite stage centre");
        var withNull = Settings(L(0, 0, LyricLayoutPreset.Left)); withNull.lines.Add(null);
        T.Ok(withNull.Validate().Any(e => e.Contains("空")), "typo invalid: null entry");
        var tooMany = Settings(); for (int i = 0; i < LyricTypographyParams.MaxLines + 1; i++) tooMany.lines.Add(L(0, i, LyricLayoutPreset.Left));
        T.Ok(tooMany.Validate().Any(e => e.Contains("多すぎ")), "typo invalid: too many entries");
        T.Ok(Settings(L(0, 0, LyricLayoutPreset.Left)).Validate().Count == 0, "typo invalid: a valid setting has no errors");
        // all-or-nothing: an invalid entry stops the whole build, nothing is half laid out
        var mixed = Settings(L(0, 0, LyricLayoutPreset.Left), L(0, 1, LyricLayoutPreset.Right)); mixed.lines[1].scale = 0;
        bool threw = false; try { Build(perf, mixed); } catch (InvalidOperationException) { threw = true; }
        T.Ok(threw, "typo invalid: one bad entry rejects the whole layout");
        // a disabled track cannot be laid out
        var two = Perf(NewSong("AA"), NewSong("BB")); two.tracks[1].enabled = false;
        bool disabled = false; try { Build(two, Settings(L(1, 0, LyricLayoutPreset.Left))); } catch (InvalidOperationException ex) { disabled = ex.Message.Contains("出力されません"); }
        T.Ok(disabled, "typo invalid: an entry for a disabled track is rejected");
        // invalid style data is still rejected like before
        var bad = NewSong("AB"); bad.lines[0].style.height = 0;
        bool styleThrew = false; try { Build(Perf(bad), Settings(L(0, 0, LyricLayoutPreset.Left))); } catch (InvalidOperationException) { styleThrew = true; }
        T.Ok(styleThrew, "typo invalid: invalid character style is still rejected");
    }

    static void DemoAndDirectorTests()
    {
        LyricPerformance perf; LyricSong en, ja;
        var settings = LyricTypographyDemoData.Create("Yu Gothic", out perf, out en, out ja);
        T.Ok(settings.Validate().Count == 0 && settings.performance == perf, "typo demo: the settings are valid");
        var r = Build(perf, settings);
        var legacy = Build(perf, null);
        T.Ok(r.groups.Count == 1 && r.glyphs.Count == legacy.glyphs.Count && r.glyphs.Count > 40, "typo demo: one Renderer group, " + r.glyphs.Count + " glyphs");
        T.Ok(Dump(r) == Dump(Build(perf, settings)), "typo demo: deterministic");
        T.Ok(LyricTypographyDemoData.Scenes.Length == 7, "typo demo: 7 scenes in the requested order");
        var st = settings.stage;
        // scene order in time and composition
        var scene1 = Line(perf, r, 0, 0); var scene2 = Line(perf, r, 1, 0); var scene3 = Line(perf, r, 0, 1);
        T.Ok(scene1.All(p => p.y > st.avatarHeight), "typo demo: scene 1 overhead");
        T.Ok(scene2.All(p => p.x > st.avatarRadius) && scene2.Zip(scene2.Skip(1), (a, b) => a.y > b.y).All(x => x), "typo demo: scene 2 vertical on the left");
        T.Ok(Mean(scene3).x < -st.avatarRadius * .5f && scene3[scene3.Count - 1].y > scene3[0].y, "typo demo: scene 3 diagonal on the right (soft overlap)");
        float xa = Mean(Line(perf, r, 0, 2)).x, xb = Mean(Line(perf, r, 0, 3)).x, xc = Mean(Line(perf, r, 0, 4)).x;
        T.Ok(xa > 0 && xb < 0 && xc > 0, "typo demo: scene 4 alternates left / right");
        T.Ok(Mean(Line(perf, r, 0, 5)).z < st.center.z, "typo demo: scene 5 giant behind the avatar");
        T.Ok(Mean(Line(perf, r, 0, 6)).z > st.center.z + st.midDistance, "typo demo: scene 6 keyword in front");
        var layered = new[] { Mean(Line(perf, r, 0, 7)).z, Mean(Line(perf, r, 0, 8)).z, Mean(Line(perf, r, 1, 1)).z };
        T.Ok(layered.Distinct().Count() == 3, "typo demo: scene 7 uses three depth layers");
        var times = new[] { 0, 1, 2, 5, 6, 7 }.Select(l => r.glyphs.Where(g => g.planTrack == 0 && g.line == l).Min(g => g.start)).ToArray();
        T.Ok(times.Zip(times.Skip(1), (x, y) => x < y).All(x => x), "typo demo: scenes follow one another");
        T.Ok(r.glyphs.Where(g => g.planTrack == 1).All(g => g.timeOffset == LyricTypographyDemoData.JaTimeOffset), "typo demo: the JA track carries its Time Offset");

        // AI Director table
        string table = LyricTypographyParams.DescribeForDirector();
        T.Ok(LyricTypographyParams.PresetIds.All(id => table.Contains(id)) && LyricTypographyParams.OverlapIds.All(id => table.Contains(id)) && table.Contains("charSpacing") && table.Contains("emphasis") && table.Contains("diagonalAngle"), "typo director: the table lists presets, overlap modes and settings");
        T.Ok(LyricTypographyParams.PresetIds.Length == Enum.GetValues(typeof(LyricLayoutPreset)).Length && LyricTypographyParams.OverlapIds.Length == Enum.GetValues(typeof(LyricAvatarOverlap)).Length, "typo director: id tables match the enums");
        T.Ok(LyricTypographyParams.DepthIds.Length == Enum.GetValues(typeof(LyricDepthLayer)).Length && LyricTypographyParams.AlignmentIds.Length == Enum.GetValues(typeof(LyricAlignment)).Length && LyricTypographyParams.SideIds.Length == Enum.GetValues(typeof(LyricSide)).Length, "typo director: depth / alignment / side tables match the enums");
        // the table limits are the limits Validate enforces
        var ok = L(0, 0, LyricLayoutPreset.Left); ok.scale = LyricTypographyParams.MinScale; T.Ok(Settings(ok).Validate().Count == 0, "typo director: min scale accepted");
        ok.scale = LyricTypographyParams.MaxScale; T.Ok(Settings(ok).Validate().Count == 0, "typo director: max scale accepted");
        ok.emphasis.Add(new LyricCharEmphasis { index = 0, scale = LyricTypographyParams.MaxEmphasisScale }); T.Ok(Settings(ok).Validate().Count == 0, "typo director: max emphasis accepted");
        T.Ok(LyricMoodSchema.FutureEffectIds.SequenceEqual(new[] { "magicCircle", "trail", "ripple" }), "typo director: mood/1 is unchanged (nothing is applied automatically)");

        // source-level: no runtime script, no per-glyph objects
        string layout = System.IO.File.ReadAllText("../../packages/com.menoustore.lyricparticlelive/Editor/LyricGpuLayout.cs");
        T.Ok(!layout.Contains("new GameObject") && !layout.Contains("AddComponent"), "typo source: the layout creates no GameObject / component");
        string menu = System.IO.File.ReadAllText("../../packages/com.menoustore.lyricparticlelive/Editor/LyricTypographyMenu.cs");
        T.Ok(menu.Contains("LyricGpuExporter.Export") && !menu.Contains("AddComponent") && !menu.Contains("MonoBehaviour"), "typo source: the export goes through the existing GPU exporter, no runtime script");
    }
}
