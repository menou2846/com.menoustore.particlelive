using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LyricParticleLive;
using UnityEngine;

// Phase B1 PoC: GPU-integrated lyrics. Unity-independent parts only (layout, mesh/texel data, CPU reference of the shader, events, metrics).
// Shader compilation, real rendering and VRChat are NOT covered here (no Unity in this environment).
static class GpuLyricTests
{
    static bool Near(float a, float b, float tol = 1e-4f) { return Math.Abs(a - b) <= tol * Math.Max(1, Math.Max(Math.Abs(a), Math.Abs(b))); }
    static bool Near(Vector3 a, Vector3 b, float tol = 1e-4f) { return Near(a.x, b.x, tol) && Near(a.y, b.y, tol) && Near(a.z, b.z, tol); }

    // Deterministic stand-in for LyricFontAtlas: fixed metrics, UV cell by code point, one atlas half per plan track.
    sealed class FakeFonts : ILyricGpuFontSource
    {
        public char missing = '￿';
        public bool TryGet(int planTrack, int line, char c, out LyricGpuGlyphMetrics m)
        {
            m = default(LyricGpuGlyphMetrics);
            if (c == missing) return false;
            bool space = char.IsWhiteSpace(c);
            int cell = c % 256; float cx = (cell % 16) / 16f / 2 + planTrack * .5f, cy = (cell / 16) / 16f, d = 1 / 32f, e = 1 / 16f;
            m = new LyricGpuGlyphMetrics
            {
                advance = space ? 20 : 40, minX = 3, maxX = 37, minY = -6, maxY = 38, hasImage = !space,
                uvBottomLeft = new Vector2(cx, cy), uvBottomRight = new Vector2(cx + d, cy), uvTopLeft = new Vector2(cx, cy + e), uvTopRight = new Vector2(cx + d, cy + e)
            };
            return true;
        }
    }

    static LyricGpuLayoutResult Layout(LyricPerformance p, LyricGpuBuildOptions o = null, LyricGpuBuildOptions unused = null)
    {
        return LyricGpuLayout.Build(LyricPerformanceExportPlan.Create(p), new FakeFonts(), o);
    }

    static LyricPerformance Demo(out LyricSong en, out LyricSong ja)
    {
        return LyricGpuDemoData.Create("Yu Gothic", out en, out ja);
    }

    static int NonSpace(string s) { return s.Count(c => !char.IsWhiteSpace(c)); }

    // ---- parity: the real LyricTimelineBuilder.Evaluate (extracted at build time, see run.sh) vs LyricGpuEval ----
    sealed class Pair { public LyricGpuGlyph gpu; public LyricGlyph legacy; }

    static Pair MakePair(System.Random rng, int entrance, int exit, int path, bool assemble, bool withExit)
    {
        Func<float, float, float> r = (a, b) => a + (float)rng.NextDouble() * (b - a);
        Func<float, Vector3> v = k => new Vector3(r(-k, k), r(-k, k), r(-k, k));
        var s = new CharacterStyle
        {
            height = r(.1f, .4f), proportions = new Vector2(r(.6f, 1.4f), r(.6f, 1.4f)), rotation = v(40), move = v(.6f), enter = r(.2f, 1), scatterTime = r(.3f, 1.2f), scatterDistance = r(.2f, 1),
            drift = r(0, .1f), entrance = entrance, exit = exit, assembleOnEnter = assemble, scatterWithExit = withExit, exitDirection = v(1), path = path,
            pathRotation = v(60), radius = r(.1f, .6f), turns = r(.5f, 3), entryDistance = r(.3f, 2), jitter = r(0, .05f), frequency = r(1, 12), pathStrength = r(.3f, 2.5f)
        };
        float start = r(0, 3), end = start + r(.8f, 4);
        int line = rng.Next(0, 5), ch = rng.Next(0, 12);
        var rest = v(1);
        var legacy = new LyricGlyph { style = s, restPosition = rest, start = start, end = end, lineIndex = line, characterIndex = ch };
        var gpu = new LyricGpuGlyph
        {
            line = line, character = ch, rest = rest, scale = new Vector3(s.height * s.proportions.x, s.height * s.proportions.y, s.height), rotation = s.rotation, move = s.move,
            exitDirection = s.exitDirection, pathRotation = s.pathRotation, distance = s.scatterDistance / s.height, start = start, end = end, enter = s.enter, scatterTime = s.scatterTime,
            entrance = entrance, exit = exit, path = path, assembleOnEnter = assemble, scatterWithExit = withExit, radius = s.radius, turns = s.turns, pathStrength = s.pathStrength,
            entryDistance = s.entryDistance, drift = s.drift, jitter = s.jitter, frequency = s.frequency, color = new Color(1, 1, 1, 1), trackScale = 1,
            meshW = .5f, meshH = .7f
        };
        return new Pair { gpu = gpu, legacy = legacy };
    }

    static bool PoseMatches(Pair p, float time)
    {
        var a = LegacyTimeline.Evaluate(p.legacy, time);
        var b = LyricGpuEval.Evaluate(p.gpu, time);
        var gpuScale = new Vector3(p.gpu.scale.x * b.scale, p.gpu.scale.y * b.scale, p.gpu.scale.z * b.scale);
        return Near(a.position, b.position) && Near(a.euler, b.euler) && Near(a.scale, gpuScale) && Near(a.opacity, b.opacity) && Near(a.scatter, b.scatter);
    }

    static void ParityTests()
    {
        var rng = new System.Random(1234);
        int[] entrances = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 12 }, paths = { 0, 2, 3, 4 };
        int combos = 0, bad = 0; string firstBad = null;
        foreach (int en in entrances)
            for (int ex = 0; ex <= 9; ex++)
                foreach (int pa in paths)
                    for (int flags = 0; flags < 4; flags++)
                    {
                        var pair = MakePair(rng, en, ex, pa, (flags & 1) != 0, (flags & 2) != 0);
                        combos++;
                        for (float t = -1; t < 9; t += .137f)
                            if (!PoseMatches(pair, t)) { bad++; if (firstBad == null) firstBad = "entrance " + en + " exit " + ex + " path " + pa + " flags " + flags + " t=" + t; break; }
                    }
        T.Ok(combos == 10 * 10 * 4 * 4, "gpu parity: all combinations visited (" + combos + ")");
        T.Ok(bad == 0, "gpu parity: GPU reference equals LyricTimelineBuilder.Evaluate" + (firstBad == null ? "" : " first mismatch " + firstBad));

        // vertex level: CharacterScatter deformation + glyph Transform (scale -> rotate -> translate) + track transform
        int vbad = 0;
        for (int i = 0; i < 400; i++)
        {
            var pair = MakePair(rng, entrances[i % entrances.Length], i % 10, paths[i % 4], i % 2 == 0, i % 3 != 0);
            pair.gpu.trackOffset = new Vector3(.3f, -.2f, .5f); pair.gpu.trackScale = .6f;
            float t = (float)rng.NextDouble() * 9 - .5f;
            var mv = new Vector3((float)rng.NextDouble() - .5f, (float)rng.NextDouble() - .5f, 0);
            var center = new Vector2((float)rng.NextDouble() - .5f, (float)rng.NextDouble() - .5f);
            var seed = new Vector3((float)rng.NextDouble() * 2 - 1, (float)rng.NextDouble() * 2 - 1, (float)rng.NextDouble() * 2 - 1);
            var lp = LegacyTimeline.Evaluate(pair.legacy, t);
            float s = Mathf.Clamp01(lp.scatter);
            // CharacterScatter.shader vert(), written independently here from the shader source
            var q = mv; q.x = center.x + (q.x - center.x) * (1 - s * .92f); q.y = center.y + (q.y - center.y) * (1 - s * .92f);
            q = q + seed * pair.gpu.distance * s; q.y -= s * s * pair.gpu.distance * .35f;
            q = new Vector3(q.x * lp.scale.x, q.y * lp.scale.y, q.z * lp.scale.z);
            var world = Quaternion.Euler(lp.euler) * q + lp.position;                // glyph Transform
            world = pair.gpu.trackOffset + world * pair.gpu.trackScale;               // track container Transform
            var mine = LyricGpuEval.VertexPosition(pair.gpu, LyricGpuEval.Evaluate(pair.gpu, t), mv, center, seed);
            if (!Near(world, mine, 2e-4f)) vbad++;
        }
        T.Ok(vbad == 0, "gpu parity: vertex positions equal legacy Transform + CharacterScatter (" + vbad + " mismatches)");

        // RotateEuler against real quaternion algebra
        bool rotOk = Near(Quaternion.Euler(new Vector3(0, 90, 0)) * new Vector3(0, 0, 1), new Vector3(1, 0, 0)) &&
                     Near(LyricGpuEval.RotateEuler(new Vector3(0, 90, 0), new Vector3(0, 0, 1)), new Vector3(1, 0, 0)) &&
                     Near(LyricGpuEval.RotateEuler(new Vector3(90, 0, 0), new Vector3(0, 0, 1)), new Vector3(0, -1, 0));
        for (int i = 0; i < 200; i++)
        {
            var e = new Vector3((float)rng.NextDouble() * 720 - 360, (float)rng.NextDouble() * 720 - 360, (float)rng.NextDouble() * 720 - 360);
            var x = new Vector3((float)rng.NextDouble() - .5f, (float)rng.NextDouble() - .5f, (float)rng.NextDouble() - .5f);
            if (!Near(LyricGpuEval.RotateEuler(e, x), Quaternion.Euler(e) * x, 2e-4f)) rotOk = false;
        }
        T.Ok(rotOk, "gpu parity: RotateEuler == Quaternion.Euler");
    }

    // ---- layout ----
    static void LayoutTests()
    {
        LyricSong en, ja;
        var perf = Demo(out en, out ja);
        string before = Program.Dump(en) + Program.Dump(ja) + Program.Dump(perf);
        var plan = LyricPerformanceExportPlan.Create(perf);
        T.Ok(plan.IsValid && plan.tracks.Count == 2, "gpu demo: plan valid with two tracks");
        T.Ok(perf.tracks[0].song == en && perf.tracks[1].song == ja && en.name == "GpuDemo_EN" && ja.name == "GpuDemo_JA", "gpu demo: dedicated in-memory songs (not EPHEMERA)");

        var r = Layout(perf);
        int enGlyphs = en.lines.Sum(l => NonSpace(l.text)), jaGlyphs = ja.lines.Sum(l => NonSpace(l.text));
        T.Ok(r.glyphs.Count == enGlyphs + jaGlyphs && enGlyphs == 32 && jaGlyphs == 20, "gpu layout: glyph count = non-space characters (EN 32 + JA 20)");
        T.Ok(Program.Dump(en) + Program.Dump(ja) + Program.Dump(perf) == before, "gpu layout: LyricSong / LyricPerformance not modified");
        T.Ok(r.groups.Count == 1 && r.groups[0].glyphs.Count == 52, "gpu layout: Single grouping = 1 renderer group");
        var g0 = r.groups[0];
        T.Ok(g0.VertexCount == 52 * 6 * 6 * 4 && g0.TriangleCount == 52 * 6 * 6 * 2, "gpu layout: vertex / triangle counts = glyphs x div^2");
        T.Ok(g0.uv.Length == g0.VertexCount && g0.seeds.Length == g0.VertexCount && g0.centerAndId.Length == g0.VertexCount, "gpu layout: attribute arrays have equal length");
        T.Ok(g0.texels.Length == 52 * LyricGpuFormat.TexelsPerGlyph * 4, "gpu layout: texel array = glyphs x 12 texels x RGBA");

        // reference integrity of the merged mesh
        bool idsOk = true, idxOk = g0.indices.All(i => i >= 0 && i < g0.VertexCount);
        for (int v = 0; v < g0.VertexCount; v++)
        {
            int id = (int)g0.centerAndId[v].z;
            var g = id >= 0 && id < g0.glyphs.Count ? g0.glyphs[id] : null;
            if (g == null || g.idInGroup != id) { idsOk = false; break; }
        }
        T.Ok(idsOk && idxOk, "gpu layout: every vertex references an existing glyph row, every index an existing vertex");
        bool perGlyphContiguous = true; int cursor = 0;
        foreach (var g in g0.glyphs)
        {
            int n = g.div * g.div * 4;
            for (int k = 0; k < n; k++) if ((int)g0.centerAndId[cursor + k].z != g.idInGroup) perGlyphContiguous = false;
            cursor += n;
        }
        T.Ok(perGlyphContiguous && cursor == g0.VertexCount, "gpu layout: vertices of one glyph are contiguous and complete");
        bool quadsOk = true;
        for (int q = 0; q < g0.VertexCount / 4; q++)
        {
            int f = q * 4, ix = q * 6;
            if (g0.indices[ix] != f || g0.indices[ix + 1] != f + 1 || g0.indices[ix + 2] != f + 2 || g0.indices[ix + 3] != f || g0.indices[ix + 4] != f + 2 || g0.indices[ix + 5] != f + 3) quadsOk = false;
        }
        T.Ok(quadsOk, "gpu layout: quad index pattern");

        // characters: English and Japanese
        var enText = new string(r.glyphs.Where(g => g.planTrack == 0).Select(g => g.ch).ToArray());
        var jaText = new string(r.glyphs.Where(g => g.planTrack == 1).Select(g => g.ch).ToArray());
        T.Ok(enText == "Hello,stardust" + "Wescatter,wereturn", "gpu layout: English characters in order, spaces skipped");
        T.Ok(jaText == "こんにちは、星屑" + "私たちは散って、また集う", "gpu layout: Japanese characters in order");
        T.Ok(r.glyphs.Where(g => g.planTrack == 1).All(g => g.trackScale == .6f && g.trackOffset.z == .45f) && r.glyphs.Where(g => g.planTrack == 0).All(g => g.trackScale == 1.1f), "gpu layout: track offset / scale carried per glyph");
        T.Ok(r.glyphs.Where(g => g.planTrack == 0).Select(g => g.trackOffset.z).Distinct().Count() == 1 && r.glyphs.Select(g => g.trackOffset.z).Distinct().Count() == 2, "gpu layout: tracks sit at different depths");

        // start / end times
        var l0 = r.glyphs.Where(g => g.planTrack == 0 && g.line == 0).ToList();
        T.Ok(l0.Count == 14 && Near(l0[0].start, .5f) && Near(l0[1].start, .55f) && Near(l0[6].start, .5f + 7 * .05f) && Near(l0[13].start, .5f + 14 * .05f), "gpu times: stagger in reading order by character index (the space still takes a slot)");
        T.Ok(r.glyphs.Where(g => g.planTrack == 0 && g.line == 1).All(g => Near(g.end, 8.5f)) && l0.All(g => Near(g.end, 4f)), "gpu times: every glyph ends at its line end");
        T.Ok(r.glyphs.All(g => g.end > g.start && g.start >= 0), "gpu times: end after start, start >= 0");
        T.Ok(Near(r.duration, plan.duration) && r.glyphs.All(g => g.end + g.scatterTime <= r.duration + 1e-4f), "gpu times: every glyph is gone before the shared duration ends");

        // reverse stagger order keeps the same start times, permuted (last character first)
        en.lines[0].staggerOrder = 1;
        var rev = Layout(perf);
        var revL0 = rev.glyphs.Where(g => g.planTrack == 0 && g.line == 0).ToList();
        T.Ok(revL0.All(g => Near(g.start, .5f + (14 - g.character) * .05f)) && Near(revL0[13].start, .5f), "gpu times: staggerOrder reverse starts with the last character (slot = count - 1 - index)");
        en.lines[0].staggerOrder = 0;

        // Time Offset: shared axis, song data untouched
        perf.tracks[1].timeOffset = 2;
        var shifted = Layout(perf);
        var j0 = r.glyphs.Where(g => g.planTrack == 1).ToList(); var j1 = shifted.glyphs.Where(g => g.planTrack == 1).ToList();
        bool shiftOk = j0.Count == j1.Count;
        for (int i = 0; shiftOk && i < j0.Count; i++) shiftOk = Near(j1[i].start, j0[i].start + 2) && Near(j1[i].end, j0[i].end + 2) && Near(j1[i].timeOffset, 2);
        T.Ok(shiftOk && ja.lines[0].start == .8f, "gpu times: Time Offset shifts the track on the shared axis, song untouched");
        T.Ok(shifted.glyphs.Where(g => g.planTrack == 0).Zip(r.glyphs.Where(g => g.planTrack == 0), (a, b) => Near(a.start, b.start)).All(x => x), "gpu times: other track unaffected by the offset");
        T.Ok(shifted.glyphs.All(g => g.end + g.scatterTime <= shifted.duration + 1e-4f), "gpu times: duration grows with the offset");
        perf.tracks[1].timeOffset = 0;

        // grouping
        var perTrack = Layout(perf, new LyricGpuBuildOptions { grouping = LyricGpuGrouping.PerTrack });
        var perLine = Layout(perf, new LyricGpuBuildOptions { grouping = LyricGpuGrouping.PerLine });
        T.Ok(perTrack.groups.Count == 2 && perLine.groups.Count == 4, "gpu grouping: PerTrack = 2, PerLine = 4 renderers");
        T.Ok(perLine.groups.Sum(g => g.VertexCount) == g0.VertexCount && perLine.groups.All(g => g.glyphs.All(x => g.glyphs.IndexOf(x) == x.idInGroup)), "gpu grouping: same total vertices, row ids local to the group");
        T.Ok(perLine.groups.Select(g => g.name).Distinct().Count() == 4 && perTrack.groups.Select(g => g.name).Distinct().Count() == 2, "gpu grouping: unique, path-safe group names");

        // divisions option
        var coarse = Layout(perf, new LyricGpuBuildOptions { divisions = 3 });
        T.Ok(coarse.groups[0].VertexCount == 52 * 3 * 3 * 4, "gpu options: divisions override");
        bool badDiv = false; try { Layout(perf, new LyricGpuBuildOptions { divisions = 1 }); } catch (InvalidOperationException) { badDiv = true; }
        T.Ok(badDiv, "gpu options: invalid divisions rejected");

        // seeds follow the legacy System.Random(line*10007+character) scheme
        var gl = g0.glyphs[20]; var rng = new System.Random(gl.line * 10007 + gl.character);
        int firstVertex = g0.glyphs.Take(20).Sum(g => g.div * g.div * 4);
        var expect = new Vector3((float)rng.NextDouble() * 2 - 1, (float)rng.NextDouble() * 2 - 1, (float)rng.NextDouble() * 2 - 1);
        T.Ok(Near(g0.seeds[firstVertex], expect) && Near(g0.seeds[firstVertex + 3], expect), "gpu mesh: tile seed = legacy MakeMesh random direction");
        var again = Layout(perf);
        T.Ok(again.groups[0].seeds.Zip(g0.seeds, (a, b) => Near(a, b)).All(x => x), "gpu mesh: deterministic");

        // UV corners / atlas region
        var first = g0.glyphs[0]; var m = first.metrics;
        T.Ok(Near(g0.uv[0].x, m.uvBottomLeft.x) && Near(g0.uv[0].y, m.uvBottomLeft.y), "gpu mesh: first vertex uses the glyph's bottom-left UV");
        int lastTile = first.div * first.div - 1;
        T.Ok(Near(g0.uv[lastTile * 4 + 2].x, m.uvTopRight.x) && Near(g0.uv[lastTile * 4 + 2].y, m.uvTopRight.y), "gpu mesh: last tile reaches the top-right UV");
        var jaFirst = g0.glyphs.First(g => g.planTrack == 1);
        T.Ok(jaFirst.metrics.uvBottomLeft.x >= .5f && first.metrics.uvBottomLeft.x < .5f, "gpu mesh: tracks use their own atlas region");

        // texel packing
        var sample = g0.glyphs[33]; int o = sample.idInGroup * LyricGpuFormat.TexelsPerGlyph * 4; var tx = g0.texels;
        T.Ok(Near(tx[o], sample.rest.x) && Near(tx[o + 3], sample.distance) && Near(tx[o + 7], sample.character) && Near(tx[o + 8], sample.start) && Near(tx[o + 9], sample.end) && Near(tx[o + 11], sample.scatterTime), "gpu texels: rest / distance / character / timing");
        T.Ok(Near(tx[o + 15], sample.entrance) && Near(tx[o + 19], sample.path) && Near(tx[o + 23], sample.exit) && Near(tx[o + 35], sample.line) && Near(tx[o + 39], sample.trackScale) && Near(tx[o + 43], sample.color.a), "gpu texels: ids / track transform / colour");
        int flags = (int)(tx[o + 31] + .5f);
        T.Ok(((flags & 1) != 0) == sample.assembleOnEnter && ((flags & 2) != 0) == sample.scatterWithExit, "gpu texels: flag bits");
        T.Ok(Near(tx[o + 36], sample.trackOffset.x) && Near(tx[o + 38], sample.trackOffset.z) && Near(tx[o + 40], sample.color.r), "gpu texels: track offset");

        // fallbacks are reported, not silent
        var odd = ScriptableObject.CreateInstance<LyricSong>(); odd.name = "odd"; odd.useWindowsFont = true;
        var line = new LyricLine { text = "AB", start = 0, end = 3, customStyle = true, style = odd.DefaultStyle() };
        line.style.entrance = 11; line.style.path = 1; line.style.glitch = .4f; line.style.background = true; odd.lines.Add(line); line.SyncCharacters();
        var op = ScriptableObject.CreateInstance<LyricPerformance>(); op.Add(odd, LyricTrackRole.Other);
        var rr = Layout(op);
        T.Ok(rr.warnings.Count == 4 && rr.glyphs.All(g => g.entrance == 3 && g.path == 0), "gpu fallback: unsupported entrance/path/glitch/background -> warning + safe substitute");
        T.Ok(r.warnings.Count == 0, "gpu fallback: demo uses only supported features (no warnings)");

        // errors
        bool missing = false; try { LyricGpuLayout.Build(LyricPerformanceExportPlan.Create(perf), new FakeFonts { missing = 'W' }, null); } catch (InvalidOperationException ex) { missing = ex.Message.Contains("W"); }
        T.Ok(missing, "gpu errors: character the font cannot provide is reported");
        bool noPlan = false; try { LyricGpuLayout.Build(LyricPerformanceExportPlan.Create(null), new FakeFonts(), null); } catch (InvalidOperationException) { noPlan = true; }
        T.Ok(noPlan, "gpu errors: invalid plan rejected");
        var huge = ScriptableObject.CreateInstance<LyricSong>(); huge.name = "huge"; huge.useWindowsFont = true; huge.divisions = 2;
        huge.lines.Add(new LyricLine { text = new string('a', LyricGpuFormat.MaxGlyphsPerGroup + 1), start = 0, end = 5 });
        var hp = ScriptableObject.CreateInstance<LyricPerformance>(); hp.Add(huge, LyricTrackRole.Other);
        bool tooMany = false; try { Layout(hp); } catch (InvalidOperationException ex) { tooMany = ex.Message.Contains("16384"); }
        T.Ok(tooMany, "gpu errors: more glyphs than one data texture can hold is rejected");

        // layout modes stay finite
        en.layout = 2; en.layoutRadius = 1;
        var arc = Layout(perf);
        T.Ok(arc.glyphs.All(g => !float.IsNaN(g.rest.x + g.rest.y + g.rest.z)) && arc.glyphs.Where(g => g.planTrack == 0).Select(g => g.rest.y).Distinct().Count() > 3, "gpu layout: arc layout mode");
        en.layout = 0;
    }

    // ---- scatter / rebuild timing, visibility, bounds ----
    static LyricGpuGlyph Simple(int entrance, int exit, bool assemble)
    {
        var rng = new System.Random(5);
        var p = MakePair(rng, entrance, exit, 0, assemble, true).gpu;
        p.start = 1; p.end = 4; p.enter = .5f; p.scatterTime = .8f; p.move = new Vector3(0, 0, 0); p.drift = 0; p.jitter = 0; p.rotation = new Vector3(0, 0, 0);
        return p;
    }

    static void TimingTests()
    {
        var g = Simple(3, 0, false);
        T.Ok(Near(LyricGpuEval.Evaluate(g, 3.9f).scatter, 0) && Near(LyricGpuEval.Evaluate(g, 4f).scatter, 0), "gpu scatter: none before the line end");
        T.Ok(Near(LyricGpuEval.Evaluate(g, 4.4f).scatter, .5f) && Near(LyricGpuEval.Evaluate(g, 4.8f).scatter, 1) && Near(LyricGpuEval.Evaluate(g, 99).scatter, 1), "gpu scatter: 0 -> 1 over scatterTime, then stays");
        T.Ok(LyricGpuEval.Hidden(g, LyricGpuEval.Evaluate(g, 99)) && LyricGpuEval.Hidden(g, LyricGpuEval.Evaluate(g, 4.8f)), "gpu visibility: hidden after the scatter finished");
        T.Ok(LyricGpuEval.Hidden(g, LyricGpuEval.Evaluate(g, -1)) && LyricGpuEval.Hidden(g, LyricGpuEval.Evaluate(g, .99f)) && !LyricGpuEval.Hidden(g, LyricGpuEval.Evaluate(g, 2.5f)), "gpu visibility: hidden before start (incl. _SongTime = -1), visible in between");

        var a = Simple(8, 0, true);   // 3D gather entrance + rebuild from pieces
        T.Ok(Near(LyricGpuEval.Evaluate(a, 1).scatter, 1) && Near(LyricGpuEval.Evaluate(a, 1.5f).scatter, 0) && LyricGpuEval.Evaluate(a, 1.25f).scatter > 0 && LyricGpuEval.Evaluate(a, 1.25f).scatter < 1, "gpu rebuild: assembleOnEnter starts fully scattered and is whole when the entrance ends");

        // mid-life burst window (GPU-only)
        var o = new LyricGpuBuildOptions { rebuildAtFraction = .5f, rebuildSeconds = .9f };
        var b = Simple(3, 0, false); LyricGpuLayout.RebuildWindow(b, o);
        T.Ok(Near(b.rebuildStart, 1 + .5f * 3) && Near(b.rebuildSeconds, .9f), "gpu burst: window starts at the requested fraction of the line");
        T.Ok(Near(LyricGpuEval.Evaluate(b, b.rebuildStart).burst, 0) && Near(LyricGpuEval.Evaluate(b, b.rebuildStart + .45f).burst, 1) && Near(LyricGpuEval.Evaluate(b, b.rebuildStart + b.rebuildSeconds).burst, 0) && Near(LyricGpuEval.Evaluate(b, b.rebuildStart - .3f).burst, 0) && Near(LyricGpuEval.Evaluate(b, b.rebuildStart + 2).burst, 0), "gpu burst: 0 -> 1 -> 0 inside the window, zero outside (fully rebuilt)");
        T.Ok(!LyricGpuEval.Hidden(b, LyricGpuEval.Evaluate(b, b.rebuildStart + .45f)) && Near(LyricGpuEval.Evaluate(b, b.rebuildStart + .45f).scatter, 0), "gpu burst: glyph stays visible while its pieces are out");
        T.Ok(b.rebuildStart >= b.start + b.enter && b.rebuildStart + b.rebuildSeconds <= b.end + 1e-4f, "gpu burst: window inside [start + enter, end]");
        var early = Simple(3, 0, false); LyricGpuLayout.RebuildWindow(early, new LyricGpuBuildOptions { rebuildAtFraction = 0, rebuildSeconds = .5f });
        T.Ok(Near(early.rebuildStart, early.start + early.enter), "gpu burst: never starts before the entrance has finished");
        var late = Simple(3, 0, false); LyricGpuLayout.RebuildWindow(late, new LyricGpuBuildOptions { rebuildAtFraction = 1, rebuildSeconds = .5f });
        var off = Simple(3, 0, false); LyricGpuLayout.RebuildWindow(off, new LyricGpuBuildOptions());
        T.Ok(!late.HasRebuild && !off.HasRebuild, "gpu burst: off by default, too short a window is dropped");
        var cut = Simple(3, 0, false); LyricGpuLayout.RebuildWindow(cut, new LyricGpuBuildOptions { rebuildAtFraction = .9f, rebuildSeconds = 2 });
        T.Ok(Near(cut.rebuildStart + cut.rebuildSeconds, cut.end), "gpu burst: window is cut at the line end");

        // tile scatter math
        var c = new Vector2(.1f, -.2f); var seed = new Vector3(.5f, -.25f, .75f); var v = new Vector3(.3f, .1f, 0);
        T.Ok(Near(LyricGpuEval.ScatterVertex(v, c, seed, 2, 0), v), "gpu scatter vertex: identity at 0");
        var s1 = LyricGpuEval.ScatterVertex(v, c, seed, 2, 1);
        T.Ok(Near(s1.x, c.x + (v.x - c.x) * .08f + seed.x * 2) && Near(s1.y, c.y + (v.y - c.y) * .08f + seed.y * 2 - 2 * .35f) && Near(s1.z, seed.z * 2), "gpu scatter vertex: shrink around tile centre, fly along seed, fall");
        T.Ok(Near(LyricGpuEval.ScatterVertex(v, c, seed, 2, 5), s1) && Near(LyricGpuEval.ScatterVertex(v, c, seed, 2, -3), v), "gpu scatter vertex: clamped to 0..1");
    }

    static void BoundsTests()
    {
        // The mesh bounds must contain every vertex at every time, otherwise frustum culling hides visible glyphs.
        LyricSong en, ja;
        var perf = Demo(out en, out ja);
        var o = new LyricGpuBuildOptions { rebuildAtFraction = .5f, rebuildSeconds = .9f };
        var r = Layout(perf, o);
        T.Ok(r.glyphs.All(g => g.HasRebuild), "gpu bounds: demo glyphs carry the rebuild window");
        int outside = Count(r, 0);

        // extreme styles
        var wild = ScriptableObject.CreateInstance<LyricSong>(); wild.name = "wild"; wild.useWindowsFont = true; wild.divisions = 3;
        var rngW = new System.Random(77);
        int[] entrances = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 12 }, paths = { 0, 2, 3, 4 };
        for (int i = 0; i < 12; i++)
        {
            var line = new LyricLine { text = "Wild" + i, start = i * .4f, end = i * .4f + 2.5f, customStyle = true, style = wild.DefaultStyle() };
            var s = line.style;
            s.entrance = entrances[i % 10]; s.exit = i % 10; s.path = paths[i % 4]; s.entryDistance = 2.5f; s.exitDirection = new Vector3(2, -1.5f, 3);
            s.move = new Vector3(1.5f, -.5f, 2); s.radius = .9f; s.pathStrength = 2.5f; s.turns = 2.5f; s.pathRotation = new Vector3(30, 70, 110); s.jitter = .05f; s.drift = .1f;
            s.scatterDistance = 1.2f; s.proportions = new Vector2(1.5f, .8f); s.height = .35f; s.assembleOnEnter = i % 2 == 0; s.rotation = new Vector3(20, 40, 60);
            wild.lines.Add(line); line.SyncCharacters();
        }
        var wp = ScriptableObject.CreateInstance<LyricPerformance>(); var track = wp.Add(wild, LyricTrackRole.Other);
        track.scale = 1.7f; track.positionOffset = new Vector3(.4f, -.3f, .9f);
        var wr = Layout(wp, o);
        int wildOutside = Count(wr, 0);
        // each feature on its own (so no large term can hide an undersized one)
        var iso = ScriptableObject.CreateInstance<LyricSong>(); iso.name = "iso"; iso.useWindowsFont = true; iso.divisions = 3;
        Action<Action<CharacterStyle>> addLine = cfg =>
        {
            var line = new LyricLine { text = "W", start = 0, end = 2.5f, customStyle = true, style = iso.DefaultStyle() };
            var st = line.style; st.entrance = 3; st.exit = 1; st.scatterWithExit = false; st.assembleOnEnter = false; st.scatterDistance = 1; st.height = .3f; st.enter = .4f; st.scatterTime = .8f;
            st.drift = 0; st.jitter = 0; st.move = new Vector3(0, 0, 0); st.entryDistance = 1.5f; st.exitDirection = new Vector3(1.5f, 0, -1);
            cfg(st); iso.lines.Add(line); line.SyncCharacters();
        };
        foreach (int e in new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 12 }) { int id = e; addLine(st => st.entrance = id); }
        for (int e = 0; e <= 9; e++) { int id = e; addLine(st => { st.exit = id; st.scatterWithExit = true; }); }
        for (int e = 0; e <= 9; e++) { int id = e; addLine(st => { st.exit = id; st.scatterWithExit = false; }); }
        foreach (int pa in new[] { 0, 2, 3, 4 }) { int id = pa; addLine(st => { st.path = id; st.move = new Vector3(.8f, .6f, 1); st.radius = .5f; st.turns = 1.5f; st.pathRotation = new Vector3(20, 50, 80); }); }
        addLine(st => { st.entrance = 8; st.assembleOnEnter = true; });
        addLine(st => { st.drift = .2f; }); addLine(st => { st.jitter = .1f; });
        var ip = ScriptableObject.CreateInstance<LyricPerformance>(); ip.Add(iso, LyricTrackRole.Other);
        var isoLayout = Layout(ip, new LyricGpuBuildOptions { grouping = LyricGpuGrouping.PerLine, rebuildAtFraction = .4f, rebuildSeconds = 1f });   // one box per feature
        int isoOutside = 0; for (int gi = 0; gi < isoLayout.groups.Count; gi++) isoOutside += Count(isoLayout, gi);
        T.Ok(isoOutside == 0, "gpu bounds: each entrance / exit / path / drift / jitter on its own stays inside the bounds (" + isoOutside + " outside)");
        T.Ok(outside == 0, "gpu bounds: demo vertices stay inside the mesh bounds at all times (" + outside + " outside)");
        T.Ok(wildOutside == 0, "gpu bounds: extreme styles stay inside the mesh bounds at all times (" + wildOutside + " outside)");
    }

    static int Count(LyricGpuLayoutResult r, int groupIndex)
    {
        var grp = r.groups[groupIndex]; int outside = 0;
        float eps = 1e-3f;
        for (float t = -.5f; t < r.duration + .6f; t += .173f)
        {
            int v = 0;
            foreach (var g in grp.glyphs)
            {
                var pose = LyricGpuEval.Evaluate(g, t);
                for (int k = 0; k < g.div * g.div * 4; k++, v++)
                {
                    var p = LyricGpuEval.VertexPosition(g, pose, grp.vertices[v], new Vector2(grp.centerAndId[v].x, grp.centerAndId[v].y), grp.seeds[v]);
                    if (p.x < grp.boundsMin.x - eps || p.y < grp.boundsMin.y - eps || p.z < grp.boundsMin.z - eps || p.x > grp.boundsMax.x + eps || p.y > grp.boundsMax.y + eps || p.z > grp.boundsMax.z + eps) outside++;
                }
            }
        }
        return outside;
    }

    // ---- events (Particle System hook) ----
    static void EventTests()
    {
        LyricSong en, ja;
        var perf = Demo(out en, out ja);
        var r = Layout(perf, new LyricGpuBuildOptions { rebuildAtFraction = .5f, rebuildSeconds = .9f });
        var ev = LyricGpuEvents.Build(r.glyphs);
        T.Ok(ev.Count == r.glyphs.Count * 6, "gpu events: 6 events per glyph with a rebuild window");
        bool sorted = true; for (int i = 1; i < ev.Count; i++) if (ev[i].time < ev[i - 1].time) sorted = false;
        T.Ok(sorted, "gpu events: sorted by time");
        var g = r.glyphs[5]; int gi = 5;
        Func<LyricGpuEventKind, LyricGpuEvent> pick = k => ev.First(e => e.glyph == gi && e.kind == k);
        T.Ok(Near(pick(LyricGpuEventKind.Appear).time, g.start) && Near(pick(LyricGpuEventKind.Assembled).time, g.start + Math.Min(g.enter, g.end - g.start)), "gpu events: appear / assembled times");
        T.Ok(Near(pick(LyricGpuEventKind.ScatterStart).time, g.end) && Near(pick(LyricGpuEventKind.Gone).time, g.end + g.scatterTime), "gpu events: scatter start / gone times");
        T.Ok(Near(pick(LyricGpuEventKind.RebuildStart).time, g.rebuildStart) && Near(pick(LyricGpuEventKind.RebuildEnd).time, g.rebuildStart + g.rebuildSeconds), "gpu events: rebuild start / end times");
        var expectPos = g.trackOffset + LyricGpuEval.Evaluate(g, g.start).position * g.trackScale;
        T.Ok(Near(pick(LyricGpuEventKind.Appear).position, expectPos), "gpu events: position in output-root space follows the track transform");
        T.Ok(ev.All(e => e.time <= r.duration + 1e-4f), "gpu events: all inside the shared duration");
        var tsv = LyricGpuEvents.ToTsv(ev);
        T.Ok(tsv.Split('\n').Length == ev.Count + 2 && tsv.StartsWith("time_seconds\tevent"), "gpu events: TSV rows");

        // m_IsActive keys for a particle emitter
        var keys = LyricGpuEvents.ActiveKeys(ev.Where(e => e.kind == LyricGpuEventKind.Gone && e.planTrack == 0), 1f, r.duration);
        T.Ok(keys.Count >= 3 && keys[0].time == 0 && keys[0].value == 0 && keys.Select(k => k.value).All(x => x == 0 || x == 1), "gpu events: active keys start inactive, only 0/1");
        bool alternate = true; for (int i = 1; i < keys.Count; i++) if (keys[i].value == keys[i - 1].value || keys[i].time < keys[i - 1].time) alternate = false;
        T.Ok(alternate, "gpu events: active keys alternate on/off in time order");
        var two = new List<LyricGpuEvent> { new LyricGpuEvent { time = 1 }, new LyricGpuEvent { time = 1.5f }, new LyricGpuEvent { time = 5 } };
        var merged = LyricGpuEvents.ActiveKeys(two, 1, 10);
        T.Ok(merged.Count == 5 && Near(merged[1].time, 1) && Near(merged[2].time, 2.5f) && Near(merged[3].time, 5) && Near(merged[4].time, 6) && merged[2].value == 0, "gpu events: overlapping windows merge");
        var atZero = LyricGpuEvents.ActiveKeys(new List<LyricGpuEvent> { new LyricGpuEvent { time = 0 } }, 1, 10);
        T.Ok(atZero[0].value == 1 && atZero.Count == 2 && Near(atZero[1].time, 1), "gpu events: event at t=0 starts active");
    }

    // ---- metrics ----
    static void MetricTests()
    {
        LyricSong en, ja;
        var perf = Demo(out en, out ja);
        var plan = LyricPerformanceExportPlan.Create(perf);
        var r = Layout(perf);
        var gpu = LyricGpuMetrics.Gpu(r); var legacy = LyricGpuMetrics.LegacyEstimate(plan, r);
        T.Ok(gpu.renderers == 1 && gpu.materials == 1 && gpu.meshes == 1 && gpu.dataTextures == 1, "gpu metrics: 1 Renderer / Material / Mesh / data texture");
        T.Ok(gpu.animationBindings == 2 && gpu.animationKeyframes == 4, "gpu metrics: 2 animation bindings, 4 keyframes (_SongTime + m_Enabled)");
        T.Ok(gpu.dataTextureBytes == 52L * 12 * 16 && gpu.vertices == 52 * 144 && gpu.triangles == 52 * 72, "gpu metrics: data texture bytes, vertices and triangles");
        T.Ok(legacy.renderers == 52 && legacy.materials == 52 && legacy.meshes == 52 && legacy.vertices == gpu.vertices && legacy.triangles == gpu.triangles, "legacy estimate: one Renderer/Material/Mesh per glyph, same vertex density");
        T.Ok(legacy.animationBindings == 52 * 26 + 6 * 2, "legacy estimate: 26 bindings per glyph + 6 per track");
        T.Ok(legacy.animationKeyframes > legacy.animationBindings * 2, "legacy estimate: keyframes are an upper bound before curve optimisation");
        T.Ok(gpu.renderers < legacy.renderers && gpu.animationBindings < legacy.animationBindings && gpu.animationKeyframes < legacy.animationKeyframes && gpu.assetFiles < legacy.assetFiles, "gpu metrics: fewer renderers / bindings / keys / files than the legacy layout of the same data");
        var perLine = LyricGpuMetrics.Gpu(Layout(perf, new LyricGpuBuildOptions { grouping = LyricGpuGrouping.PerLine }));
        T.Ok(perLine.renderers == 4 && perLine.animationBindings == 8, "gpu metrics: PerLine grouping = 4 renderers");
        var text = LyricGpuMetrics.Format(gpu, legacy);
        T.Ok(text.Contains("Renderer数\t1\t52") && text.Contains("Animation Binding数"), "gpu metrics: report table");
    }

    // ---- static checks of the shader source (NOT a shader compile) ----
    static void ShaderTextTests()
    {
        string path = "../../packages/com.menoustore.lyricparticlelive/Shaders/GpuLyric.shader";
        T.Ok(File.Exists(path), "gpu shader: file exists");
        if (!File.Exists(path)) return;
        string s = File.ReadAllText(path);
        T.Ok(s.Contains("Shader \"" + LyricGpuFormat.ShaderName + "\""), "gpu shader: name matches LyricGpuFormat.ShaderName");
        bool slots = true; for (int k = 0; k < LyricGpuFormat.TexelsPerGlyph; k++) if (!s.Contains("Texel(id, " + k + ")")) slots = false;
        T.Ok(slots && !s.Contains("Texel(id, " + LyricGpuFormat.TexelsPerGlyph + ")"), "gpu shader: reads exactly texel slots 0..11");
        T.Ok(s.Contains("float3 Direction(") && s.Contains("float3 RotateEuler(") && s.Contains("float3 Helix(") && s.Contains("12.31") && s.Contains("5.17") && s.Contains("8.91") && s.Contains("* 137"), "gpu shader: carries the same helper functions / constants as LyricGpuEval");
        T.Ok(s.Contains(".92") && s.Contains("* .35") && s.Contains("pow(1 - t, 3)") && s.Contains("float EnterEase(int id, float t)"), "gpu shader: CharacterScatter constants");
        T.Ok(!s.Contains("#pragma geometry") && !s.Contains("#pragma hull") && !s.Contains("ComputeBuffer") && !s.Contains("StructuredBuffer") && !s.Contains("#pragma target 5"), "gpu shader: plain vertex/fragment only (no geometry / compute / structured buffers)");
        int open = s.Count(c => c == '{'), close = s.Count(c => c == '}'), po = s.Count(c => c == '('), pc = s.Count(c => c == ')');
        T.Ok(open == close && po == pc, "gpu shader: balanced braces and parentheses");
        T.Ok(!System.Text.RegularExpressions.Regex.IsMatch(s, @"\b(float|float3|float4|int)\s+(line|distance|point|triangle)\b"), "gpu shader: no HLSL reserved / intrinsic names as variables");
        // the data texture row index must be able to carry every glyph id exactly in float
        T.Ok(LyricGpuFormat.MaxGlyphsPerGroup < (1 << 24), "gpu shader: glyph id exactly representable in float");
    }

    static void ExistingUntouchedTests()
    {
        // the new files must not be referenced by, nor replace, the legacy shaders (names / ids unchanged)
        string dir = "../../packages/com.menoustore.lyricparticlelive/Shaders/";
        T.Ok(File.ReadAllText(dir + "LyricTiles.shader").Contains("\"LyricParticleLive/Glyph Scatter PC\"") && File.ReadAllText(dir + "CharacterScatter.shader").Contains("\"LyricParticleLive/Character Scatter\""), "existing shaders keep their names");
        T.Ok(CharacterStyle.EntranceNames.Length == 15 && LyricDirectionSchema.EntranceIds.Length == 15 && LyricDirectionSchema.EntranceIds[13] == "neonOn" && LyricDirectionSchema.EntranceIds[LyricMotion.EntranceFly] == "flyIn" && CharacterStyle.ExitNames.Length == 10 && LyricMotion.PathHelix == 4, "existing ids unchanged");
    }

    public static void Run()
    {
        ParityTests();
        LayoutTests();
        TimingTests();
        BoundsTests();
        EventTests();
        MetricTests();
        ShaderTextTests();
        ExistingUntouchedTests();
        EchoTests();
    }

    // 2.1 Phase 2A: display-only Echo copies of one line; every other glyph and the source line stay as they were.
    static void EchoTests()
    {
        LyricSong en, ja;
        var plain = Layout(Demo(out en, out ja));
        var echo = new LyricEchoCopy { track = 0, line = 1, offset = new Vector3(1, .5f, 2), scale = 1.5f, delay = .3f, alpha = .25f };
        var withEcho = Layout(Demo(out en, out ja), new LyricGpuBuildOptions { echoes = new List<LyricEchoCopy> { echo, echo } });
        var src = plain.glyphs.Where(g => g.planTrack == 0 && g.line == 1).ToList();
        var copies = withEcho.glyphs.Where(g => g.echo).ToList();
        T.Ok(src.Count > 0 && copies.Count == 2 * src.Count && withEcho.glyphs.Count == plain.glyphs.Count + copies.Count, "echo: 2 copies of the line only (" + copies.Count + " / " + src.Count + ")");
        var real = withEcho.glyphs.Where(g => !g.echo).ToList();
        bool same = real.Count == plain.glyphs.Count;
        for (int i = 0; same && i < real.Count; i++) same = real[i].rest == plain.glyphs[i].rest && real[i].start == plain.glyphs[i].start && real[i].color == plain.glyphs[i].color && real[i].scale == plain.glyphs[i].scale;
        T.Ok(same, "echo: the real glyphs are unchanged");
        var a = src[0]; var k = copies[0];
        T.Ok(Math.Abs(k.start - Math.Min(a.start + .3f, a.end - .1f)) < 1e-4f && k.end == a.end && Math.Abs(k.color.a - a.color.a * .25f) < 1e-4f && Math.Abs(k.scale.x - a.scale.x * 1.5f) < 1e-4f, "echo: later start, same exit, fainter, larger");
        T.Ok(withEcho.groups.Sum(g => g.glyphs.Count) == withEcho.glyphs.Count && withEcho.glyphs.IndexOf(copies[0]) == 0, "echo: copies are grouped and drawn first (behind)");
        T.Ok(LyricShowExportPlan.LyricCenter(withEcho.glyphs) == LyricShowExportPlan.LyricCenter(plain.glyphs), "echo: the Prefab anchor ignores the copies");
        var none = Layout(Demo(out en, out ja), new LyricGpuBuildOptions { echoes = new List<LyricEchoCopy> { new LyricEchoCopy { track = 0, line = 999 } } });
        T.Ok(none.glyphs.Count == plain.glyphs.Count, "echo: an unknown line adds nothing");

        // 2.1 Phase 2B: the copies saved on a typography line (track index -> plan slot), on/off, and the old asset without echo
        var perf = Demo(out en, out ja);
        var ty = ScriptableObject.CreateInstance<LyricTypographySettings>(); ty.performance = perf;
        var noEcho = Layout(perf, new LyricGpuBuildOptions { typography = ty });
        var entry = new LyricLineLayout { trackIndex = 0, lineIndex = 1, echoEnabled = true, echoes = new List<LyricEchoCopy> { LyricEchoCopy.Default(0), LyricEchoCopy.Default(1) } };
        ty.lines.Add(entry);
        var stored = Layout(perf, new LyricGpuBuildOptions { typography = ty });
        var sc = stored.glyphs.Where(g => g.echo).ToList();
        bool realSame = stored.glyphs.Where(g => !g.echo).Select(g => g.rest).SequenceEqual(noEcho.glyphs.Select(g => g.rest));
        T.Ok(sc.Count == 2 * src.Count && sc.All(g => g.planTrack == 0 && g.line == 1) && realSame, "echo: copies saved on the typography line are drawn; the real glyphs keep their places (" + sc.Count + ")");
        entry.echoEnabled = false;
        T.Ok(Layout(perf, new LyricGpuBuildOptions { typography = ty }).glyphs.Count == noEcho.glyphs.Count, "echo: switched off = nothing added (copies kept on the line)");
        T.Ok(noEcho.glyphs.Count == plain.glyphs.Count && noEcho.glyphs.Select(g => g.rest).SequenceEqual(plain.glyphs.Select(g => g.rest)), "echo: a typography asset without echo lays out exactly as before");
    }
}
