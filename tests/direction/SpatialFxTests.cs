using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using LyricParticleLive;
using UnityEngine;

// Phase D1 Spatial FX: Unity-independent planning, line-time resolution, validation, static mesh data, CPU reference of the shader envelope.
// Shader rendering, Animator playback of material._SongTime, Mesh asset creation and VRChat are NOT covered here (no Unity in this environment).
static class SpatialFxTests
{
    const string Pkg = "../../packages/com.menoustore.lyricparticlelive/";

    static bool Near(float a, float b, float tol = 1e-4f) { return Math.Abs(a - b) <= tol * Math.Max(1, Math.Max(Math.Abs(a), Math.Abs(b))); }
    static bool Near(Vector3 a, Vector3 b, float tol = 1e-4f) { return Near(a.x, b.x, tol) && Near(a.y, b.y, tol) && Near(a.z, b.z, tol); }

    static LyricSpatialFxEvent Ripple(float start = 1, float duration = 2) { return new LyricSpatialFxEvent { type = LyricSpatialFxType.Ripple, start = start, duration = duration, count = 3, motion = .5f, expansion = .9f }; }
    static LyricSpatialFxEvent Circle(float start = 1, float duration = 3) { return new LyricSpatialFxEvent { type = LyricSpatialFxType.MagicCircle, start = start, duration = duration, count = 6, motion = .2f, expansion = .5f }; }
    static LyricSpatialFxPlan Plan(float songDuration, params LyricSpatialFxEvent[] events) { return LyricSpatialFxPlanner.Plan(events, null, songDuration); }
    static bool Rejects(LyricSpatialFxEvent e, string contains)
    {
        var p = Plan(100, e);
        return !p.IsValid && p.errors.Any(m => m.Contains(contains)) && p.events.Count == 0;
    }

    static string Dump(LyricSpatialFxMeshData d)
    {
        var sb = new System.Text.StringBuilder();
        var c = System.Globalization.CultureInfo.InvariantCulture;
        for (int i = 0; i < d.positions.Length; i++)
            sb.Append(d.positions[i].x.ToString("R", c) + "," + d.positions[i].y.ToString("R", c) + "," + d.positions[i].z.ToString("R", c) + "|" + d.uv0[i].x + "," + d.uv0[i].y + "|" +
                d.uv1[i].x.ToString("R", c) + "," + d.uv1[i].y.ToString("R", c) + "," + d.uv1[i].z + "," + d.uv1[i].w + "|" + d.uv2[i].x + "," + d.uv2[i].y + "," + d.uv2[i].z + "," + d.uv2[i].w + "|" + d.colors[i].r + "," + d.colors[i].g + "," + d.colors[i].b + ";");
        sb.Append(string.Join(",", d.indices.Select(i => i.ToString()).ToArray()));
        return sb.ToString();
    }

    static LyricPerformance Performance(out LyricSong en, out LyricSong ja)
    {
        var perf = LyricGpuDemoData.Create("Yu Gothic", out en, out ja);
        perf.tracks[0].timeOffset = 2; perf.tracks[1].timeOffset = 1;   // EN lines 0.5-4 / 4.5-8.5, JA lines 0.8-4 / 5-8.5
        return perf;
    }

    public static void Run()
    {
        DemoAndSizeTests();
        ValidationTests();
        LineTimeTests();
        MeshTests();
        EvalTests();
        BoundaryTests();
    }

    static void DemoAndSizeTests()
    {
        var demo = LyricSpatialFxSettings.CreateDemo();
        var plan = demo.Plan(null);
        T.Ok(plan.IsValid && plan.events.Count == 6, "spatialfx: demo plan is valid (6 events)");
        T.Ok(plan.ripples == 4 && plan.magicCircles == 2, "spatialfx: demo has both effect types");
        T.Ok(plan.renderers == 1 && plan.materials == 1 && plan.meshes == 1 && plan.particleSystems == 0 && plan.animationBindings == 2, "spatialfx: fixed output size 1 renderer / 1 material / 1 mesh / 0 particle systems / 2 bindings");
        T.Ok(plan.vertices == 24 && plan.triangles == 12, "spatialfx: vertex / triangle count follows events only");
        T.Ok(Near(plan.duration, LyricSpatialFxDemoData.DemoDuration), "spatialfx: demo duration from settings");
        T.Ok(plan.peakSimultaneous >= 2, "spatialfx: demo has simultaneous effects (peak " + plan.peakSimultaneous + ")");
        T.Ok(plan.events.Zip(plan.events.Skip(1), (a, b) => a.start <= b.start).All(x => x), "spatialfx: plan events are time ordered");
        var report = LyricSpatialFxPlanner.Report(plan);
        T.Ok(report.Contains("Renderer 1") && report.Contains("Particle System 0") && report.Contains("未測定"), "spatialfx: report states size and 'not measured'");

        // many effects add vertices, never Renderers / Materials / Meshes
        var many = new List<LyricSpatialFxEvent>();
        for (int i = 0; i < 100; i++) many.Add(i % 2 == 0 ? Ripple(i * .5f, 1) : Circle(i * .5f, 2));
        var big = LyricSpatialFxPlanner.Plan(many, null, 100);
        T.Ok(big.IsValid && big.renderers == 1 && big.materials == 1 && big.meshes == 1 && big.particleSystems == 0 && big.vertices == 400, "spatialfx: 100 events still 1 renderer / 1 material / 1 mesh");
        T.Ok(big.warnings.Any(w => w.Contains("件")), "spatialfx: soft event limit warns");
        T.Ok(LyricSpatialFxPlanner.Plan(Enumerable.Range(0, 129).Select(i => Ripple(i * .5f, 1)).ToList(), null, 200).errors.Any(e => e.Contains("多すぎ")), "spatialfx: hard event limit rejects");

        // single effects
        var onlyRipple = Plan(10, Ripple());
        var onlyCircle = Plan(10, Circle());
        T.Ok(onlyRipple.IsValid && onlyRipple.ripples == 1 && onlyRipple.magicCircles == 0, "spatialfx: ripple alone");
        T.Ok(onlyCircle.IsValid && onlyCircle.ripples == 0 && onlyCircle.magicCircles == 1, "spatialfx: magic circle alone");
        var both = Plan(10, Ripple(2, 3), Circle(2, 3));
        T.Ok(both.IsValid && both.peakSimultaneous == 2, "spatialfx: both at the same time");
        var several = Plan(20, Ripple(1, 1), Ripple(5, 1), Ripple(9, 1));
        T.Ok(several.IsValid && several.peakSimultaneous == 1 && several.events.Count == 3, "spatialfx: several times, never overlapping");
        T.Ok(Plan(0, Ripple(1, 2)).duration == 3, "spatialfx: auto duration = end of the last event");
    }

    static void ValidationTests()
    {
        T.Ok(Plan(10).errors.Count == 1 && !Plan(10).IsValid, "spatialfx: empty list rejected");
        T.Ok(!LyricSpatialFxPlanner.Plan(null, null, 10).IsValid, "spatialfx: null list rejected");
        T.Ok(!LyricSpatialFxPlanner.Plan(new LyricSpatialFxEvent[] { null }, null, 10).IsValid, "spatialfx: null event rejected");
        var nan = float.NaN; var inf = float.PositiveInfinity;
        var e = Ripple(); e.start = nan; T.Ok(Rejects(e, "開始時刻"), "spatialfx: NaN start");
        e = Ripple(); e.start = inf; T.Ok(Rejects(e, "開始時刻"), "spatialfx: infinite start");
        e = Ripple(); e.start = -1; T.Ok(Rejects(e, "開始時刻"), "spatialfx: negative start");
        e = Ripple(); e.start = 90000; T.Ok(Rejects(e, "開始時刻"), "spatialfx: huge start");
        e = Ripple(); e.duration = 0; T.Ok(Rejects(e, "長さ"), "spatialfx: zero duration");
        e = Ripple(); e.duration = -2; T.Ok(Rejects(e, "長さ"), "spatialfx: negative duration");
        e = Ripple(); e.duration = nan; T.Ok(Rejects(e, "長さ"), "spatialfx: NaN duration");
        e = Ripple(); e.duration = 61; T.Ok(Rejects(e, "長さ"), "spatialfx: too long duration");
        e = Ripple(); e.position = new Vector3(nan, 0, 0); T.Ok(Rejects(e, "位置"), "spatialfx: NaN position");
        e = Ripple(); e.position = new Vector3(0, 1e6f, 0); T.Ok(Rejects(e, "位置"), "spatialfx: huge position");
        e = Ripple(); e.rotation = new Vector3(0, inf, 0); T.Ok(Rejects(e, "回転"), "spatialfx: infinite rotation");
        e = Ripple(); e.radius = 0; T.Ok(Rejects(e, "半径"), "spatialfx: zero radius");
        e = Ripple(); e.radius = 21; T.Ok(Rejects(e, "半径"), "spatialfx: huge radius");
        e = Ripple(); e.color = new Color(2, 0, 0); T.Ok(Rejects(e, "色"), "spatialfx: colour out of range");
        e = Ripple(); e.color = new Color(nan, 0, 0); T.Ok(Rejects(e, "色"), "spatialfx: NaN colour");
        e = Ripple(); e.intensity = nan; T.Ok(Rejects(e, "発光"), "spatialfx: NaN intensity");
        e = Ripple(); e.intensity = 9; T.Ok(Rejects(e, "発光"), "spatialfx: intensity too high");
        e = Ripple(); e.opacity = 2; T.Ok(Rejects(e, "不透明度"), "spatialfx: opacity out of range");
        e = Ripple(); e.type = (LyricSpatialFxType)7; T.Ok(Rejects(e, "演出タイプ"), "spatialfx: unknown type");
        e = Ripple(); e.anchor = (LyricSpatialFxAnchor)9; T.Ok(Rejects(e, "時刻基準"), "spatialfx: unknown anchor");
        e = Ripple(); e.count = 0; T.Ok(Rejects(e, "count"), "spatialfx: ripple ring count 0");
        e = Ripple(); e.count = 5; T.Ok(Rejects(e, "count"), "spatialfx: ripple ring count 5");
        e = Ripple(); e.motion = 1.5f; T.Ok(Rejects(e, "motion"), "spatialfx: ripple spacing out of range");
        e = Ripple(); e.expansion = .95f; T.Ok(Rejects(e, "expansion"), "spatialfx: ripple expansion above 0.9");
        e = Circle(); e.count = 2; T.Ok(Rejects(e, "count"), "spatialfx: circle sides below 3");
        e = Circle(); e.count = 13; T.Ok(Rejects(e, "count"), "spatialfx: circle sides above 12");
        e = Circle(); e.motion = 3; T.Ok(Rejects(e, "motion"), "spatialfx: circle rotation speed out of range");
        e = Circle(); e.motion = nan; T.Ok(Rejects(e, "motion"), "spatialfx: circle NaN rotation speed");
        e = Circle(); e.expansion = -.1f; T.Ok(Rejects(e, "expansion"), "spatialfx: circle expansion negative");
        // ranges that are valid for one type but not the other
        e = Ripple(); e.count = 8; T.Ok(Rejects(e, "count"), "spatialfx: circle-only count rejected on ripple");
        e = Circle(); e.expansion = 1; T.Ok(Plan(10, e).IsValid, "spatialfx: circle expansion 1 is valid");
        // a bad event never yields a partial plan
        var mixed = Plan(10, Ripple(), new LyricSpatialFxEvent { duration = -1 });
        T.Ok(!mixed.IsValid && mixed.events.Count == 0, "spatialfx: one bad event rejects the whole plan");
        T.Ok(mixed.errors.Any(m => m.Contains("イベント2")), "spatialfx: error names the event");
    }

    static void LineTimeTests()
    {
        LyricSong en, ja;
        var perf = Performance(out en, out ja);
        // Track 0 (EN, offset 2): line 0 = 0.5-4 -> 2.5-6; track 1 (JA, offset 1): line 1 = 5-8.5 -> 6-9.5.
        var a = new LyricSpatialFxEvent { type = LyricSpatialFxType.Ripple, anchor = LyricSpatialFxAnchor.LineStart, trackIndex = 0, lineIndex = 0, start = 0, duration = 1 };
        var b = new LyricSpatialFxEvent { type = LyricSpatialFxType.Ripple, anchor = LyricSpatialFxAnchor.LineEnd, trackIndex = 0, lineIndex = 0, start = .25f, duration = 1 };
        var c = new LyricSpatialFxEvent { type = LyricSpatialFxType.MagicCircle, anchor = LyricSpatialFxAnchor.LineStart, trackIndex = 1, lineIndex = 1, start = -.5f, matchLineLength = true, count = 6, motion = .1f, expansion = .5f };
        var plan = LyricSpatialFxPlanner.Plan(new[] { a, b, c }, perf, 30);
        T.Ok(plan.IsValid, "spatialfx line: valid plan (" + string.Join(" / ", plan.errors.ToArray()) + ")");
        var ra = plan.events.First(r => r.ev == a); var rb = plan.events.First(r => r.ev == b); var rc = plan.events.First(r => r.ev == c);
        T.Ok(Near(ra.start, 2.5f), "spatialfx line: LineStart = track offset + line start (" + ra.start + ")");
        T.Ok(Near(rb.start, 6.25f), "spatialfx line: LineEnd = track offset + line end + relative");
        T.Ok(Near(rc.start, 5.5f) && Near(rc.duration, 3.5f), "spatialfx line: second track offset, negative relative start, line length as duration");
        T.Ok(a.start == 0 && c.start == -.5f, "spatialfx line: the settings events are not modified by planning");

        // the same arithmetic as the GPU layout: track.timeOffset + line.start
        var layoutStart = perf.tracks[0].timeOffset + en.lines[0].start;
        T.Ok(Near(layoutStart, ra.start), "spatialfx line: matches the lyric time axis");

        // changing the track offset moves the effect with the lyric
        perf.tracks[0].timeOffset = 4;
        var moved = LyricSpatialFxPlanner.Plan(new[] { a }, perf, 30);
        T.Ok(moved.IsValid && Near(moved.events[0].start, 4.5f), "spatialfx line: follows a changed Time Offset");

        // output length defaults to the performance
        perf.tracks[0].timeOffset = 2;
        var auto = LyricSpatialFxPlanner.Plan(new[] { a }, perf, 0);
        T.Ok(auto.IsValid && Near(auto.duration, perf.Duration), "spatialfx line: duration defaults to the performance length");

        // rejections
        T.Ok(LyricSpatialFxPlanner.Plan(new[] { a }, null, 30).errors.Any(m => m.Contains("LyricPerformance")), "spatialfx line: needs a performance");
        var bad = a.Copy(); bad.trackIndex = 5; T.Ok(LyricSpatialFxPlanner.Plan(new[] { bad }, perf, 30).errors.Any(m => m.Contains("トラック")), "spatialfx line: unknown track");
        bad = a.Copy(); bad.trackIndex = -1; T.Ok(!LyricSpatialFxPlanner.Plan(new[] { bad }, perf, 30).IsValid, "spatialfx line: negative track");
        bad = a.Copy(); bad.lineIndex = 9; T.Ok(LyricSpatialFxPlanner.Plan(new[] { bad }, perf, 30).errors.Any(m => m.Contains("行目")), "spatialfx line: unknown line");
        bad = a.Copy(); bad.start = -5; T.Ok(LyricSpatialFxPlanner.Plan(new[] { bad }, perf, 30).errors.Any(m => m.Contains("0秒より前")), "spatialfx line: resolves before 0 s");
        perf.tracks[1].enabled = false;
        T.Ok(LyricSpatialFxPlanner.Plan(new[] { c }, perf, 30).errors.Any(m => m.Contains("無効")), "spatialfx line: disabled track rejected");
        perf.tracks[1].enabled = true; perf.tracks[1].timeOffset = float.NaN;
        T.Ok(LyricSpatialFxPlanner.Plan(new[] { c }, perf, 30).errors.Any(m => m.Contains("Time Offset")), "spatialfx line: NaN Time Offset rejected");
        perf.tracks[1].timeOffset = 1;
        var past = a.Copy(); past.start = 100;   // 102.5 s: after the performance
        T.Ok(!LyricSpatialFxPlanner.Plan(new[] { past }, perf, 0).IsValid, "spatialfx line: after the performance end rejected");
    }

    static void MeshTests()
    {
        var plan = Plan(10, new LyricSpatialFxEvent
        {
            type = LyricSpatialFxType.Ripple, start = 1.5f, duration = 2, position = new Vector3(1, 2, 3), rotation = new Vector3(0, 0, 0), radius = 2,
            color = new Color(.1f, .2f, .3f), intensity = 3, opacity = .5f, motion = .25f, expansion = .7f, count = 2
        });
        var d = LyricSpatialFxMeshData.Build(plan.IsValid ? plan : null);
        T.Ok(d.positions.Length == 4 && d.indices.Length == 6 && d.EventCount == 1, "spatialfx mesh: one quad per event");
        T.Ok(Near(d.positions[0], new Vector3(-1, 0, 3)) && Near(d.positions[1], new Vector3(3, 0, 3)) && Near(d.positions[2], new Vector3(3, 4, 3)) && Near(d.positions[3], new Vector3(-1, 4, 3)), "spatialfx mesh: position and radius are baked");
        T.Ok(d.uv0[0].x == -1 && d.uv0[0].y == -1 && d.uv0[2].x == 1 && d.uv0[2].y == 1, "spatialfx mesh: disc coordinates");
        T.Ok(Near(d.uv1[2].x, 1.5f) && Near(d.uv1[2].y, 2) && d.uv1[2].z == 0 && d.uv1[2].w == 2, "spatialfx mesh: start / duration / type / count");
        T.Ok(Near(d.uv2[1].x, 3) && Near(d.uv2[1].y, .5f) && Near(d.uv2[1].z, .25f) && Near(d.uv2[1].w, .7f), "spatialfx mesh: intensity / opacity / motion / expansion");
        T.Ok(Near(d.colors[3].r, .1f) && Near(d.colors[3].g, .2f) && Near(d.colors[3].b, .3f) && d.colors[3].a == 1, "spatialfx mesh: colour");
        T.Ok(d.indices.All(i => i >= 0 && i < 4), "spatialfx mesh: indices in range");

        // rotation: X = 90 lays the XY disc on the floor (Quad-like: corner (-r,-r,0) -> (-r,0,-r))
        var floor = Plan(10, new LyricSpatialFxEvent { type = LyricSpatialFxType.MagicCircle, start = 0, duration = 2, position = new Vector3(0, .5f, 1), rotation = new Vector3(90, 0, 0), radius = 1, count = 6, motion = 0, expansion = 0 });
        var fd = LyricSpatialFxMeshData.Build(floor);
        T.Ok(fd.positions.All(p => Near(p.y, .5f)), "spatialfx mesh: X rotation 90 lies flat at the given height");
        T.Ok(Near(fd.positions[0], new Vector3(-1, .5f, 0)) && Near(fd.positions[2], new Vector3(1, .5f, 2)), "spatialfx mesh: rotated corners");
        var yaw = Plan(10, new LyricSpatialFxEvent { type = LyricSpatialFxType.Ripple, start = 0, duration = 2, position = new Vector3(0, 0, 0), rotation = new Vector3(0, 90, 0), radius = 1, count = 1, motion = 0, expansion = .5f });
        var yd = LyricSpatialFxMeshData.Build(yaw);
        T.Ok(Near(yd.positions[1], new Vector3(0, -1, -1)) || Near(yd.positions[1], new Vector3(0, -1, 1)), "spatialfx mesh: Y rotation 90 turns the disc into the YZ plane");
        T.Ok(yd.positions.All(p => Near(p.x, 0)), "spatialfx mesh: Y rotation keeps x = 0");

        // size scales with radius
        var small = LyricSpatialFxMeshData.Build(Plan(10, new LyricSpatialFxEvent { start = 0, duration = 2, radius = .5f, position = new Vector3(0, 0, 0), count = 1, motion = 0, expansion = .5f }));
        T.Ok(Near(small.positions[2], new Vector3(.5f, .5f, 0)), "spatialfx mesh: radius 0.5 -> half size 0.5");

        // deterministic: same input -> identical data, and input order does not matter for distinct start times
        var set1 = LyricSpatialFxDemoData.Create(); var set2 = LyricSpatialFxDemoData.Create();
        string d1 = Dump(LyricSpatialFxMeshData.Build(LyricSpatialFxPlanner.Plan(set1, null, 12)));
        string d2 = Dump(LyricSpatialFxMeshData.Build(LyricSpatialFxPlanner.Plan(set2, null, 12)));
        T.Ok(d1 == d2 && d1.Length > 100, "spatialfx mesh: deterministic for identical input");
        set2.Reverse();
        T.Ok(Dump(LyricSpatialFxMeshData.Build(LyricSpatialFxPlanner.Plan(set2, null, 12))) == d1, "spatialfx mesh: independent of the order events were entered");
        var multi = LyricSpatialFxMeshData.Build(LyricSpatialFxPlanner.Plan(LyricSpatialFxDemoData.Create(), null, 12));
        T.Ok(multi.positions.Length == 24 && multi.indices.Length == 36 && multi.indices.Max() == 23, "spatialfx mesh: demo = 6 quads in one mesh");
        T.Ok(multi.positions.All(p => !float.IsNaN(p.x + p.y + p.z)), "spatialfx mesh: no NaN positions");
        // winding does not matter (Cull Off) but every triangle must be non-degenerate
        bool ok = true;
        for (int i = 0; i < multi.indices.Length; i += 3)
        {
            var p0 = multi.positions[multi.indices[i]]; var p1 = multi.positions[multi.indices[i + 1]]; var p2 = multi.positions[multi.indices[i + 2]];
            ok &= Vector3.Cross(p1 - p0, p2 - p0).magnitude > 1e-4f;
        }
        T.Ok(ok, "spatialfx mesh: no degenerate triangle");
    }

    static void EvalTests()
    {
        // activity window: [start, start + duration)
        T.Ok(LyricSpatialFxEval.Active(2, 3, 2) && LyricSpatialFxEval.Active(2, 3, 4.99f), "spatialfx eval: active inside the window");
        T.Ok(!LyricSpatialFxEval.Active(2, 3, 1.99f) && !LyricSpatialFxEval.Active(2, 3, 5) && !LyricSpatialFxEval.Active(2, 3, 100), "spatialfx eval: inactive before start and from the end");
        T.Ok(!LyricSpatialFxEval.Active(0, 3, -1), "spatialfx eval: _SongTime = -1 hides everything");

        // ripple: rings expand, fade and are bounded
        for (int count = 1; count <= 4; count++)
            foreach (float motion in new[] { 0f, .5f, 1f })
            {
                float prev = -1; bool mono = true, fades = true, bounded = true; int aliveAtEnd = 0;
                for (int i = 0; i <= 200; i++)
                {
                    float p = i / 200f, r, a, w;
                    if (!LyricSpatialFxEval.Ring(0, count, motion, .9f, p, out r, out a, out w)) { mono &= i == 0 || prev >= 0; continue; }
                    mono &= r >= prev - 1e-6f; prev = r; bounded &= r <= .9f + 1e-5f && a >= 0 && a <= 1 && w > 0;
                }
                for (int ring = 0; ring < count; ring++)
                {
                    float r, a, w;
                    if (LyricSpatialFxEval.Ring(ring, count, motion, .9f, 1, out r, out a, out w)) { aliveAtEnd++; fades &= a < 1e-4f; }
                }
                T.Ok(mono && bounded, "spatialfx eval: ripple radius grows monotonically and stays bounded (count " + count + ", motion " + motion + ")");
                T.Ok(fades, "spatialfx eval: every ring is invisible by the end (count " + count + ", motion " + motion + ")");
                // the last ring must have time to live: gap * (count - 1) leaves life >= 0.55
                T.Ok(1 - LyricSpatialFxEval.RippleGap(motion) * (count - 1) >= .549f, "spatialfx eval: ring life stays positive (count " + count + ")");
            }
        float r0, a0, w0;
        T.Ok(LyricSpatialFxEval.Ring(0, 1, .5f, .9f, 0, out r0, out a0, out w0) && Near(r0, 0) && Near(a0, 0), "spatialfx eval: ring starts at the centre, invisible");
        T.Ok(!LyricSpatialFxEval.Ring(1, 2, .5f, .9f, 0, out r0, out a0, out w0), "spatialfx eval: a later ring is not born yet at p = 0");
        T.Ok(LyricSpatialFxEval.Ring(0, 1, 0, .9f, 1, out r0, out a0, out w0) && Near(r0, .9f), "spatialfx eval: final radius = expansion");
        float rippleMid = LyricSpatialFxEval.RippleValue(1, 0, .9f, .3f, LyricSpatialFxEval.Ring(0, 1, 0, .9f, .3f, out r0, out a0, out w0) ? r0 : 0);
        T.Ok(rippleMid > .3f, "spatialfx eval: the ring itself is bright (" + rippleMid + ")");
        T.Ok(LyricSpatialFxEval.RippleValue(1, 0, .9f, .3f, .0f) < rippleMid, "spatialfx eval: the centre is darker than the ring");
        T.Ok(LyricSpatialFxEval.RippleValue(3, .5f, .9f, 1, .5f) < 1e-3f && LyricSpatialFxEval.RippleValue(3, .5f, .9f, 1, .95f) < 1e-3f, "spatialfx eval: nothing visible at the end of a ripple");
        T.Ok(LyricSpatialFxEval.RippleValue(3, .5f, .9f, .5f, 1) < 1e-3f, "spatialfx eval: nothing at the quad border (no hard edge)");
        bool inRange = true;
        for (int i = 0; i <= 50; i++) for (int j = 0; j <= 50; j++) { float v = LyricSpatialFxEval.RippleValue(4, 1, .9f, i / 50f, j / 50f); inRange &= v >= 0 && v <= 1 && !float.IsNaN(v); }
        T.Ok(inRange, "spatialfx eval: ripple value always in 0..1");

        // magic circle envelope: appear, hold, vanish
        float appear, vanish;
        LyricSpatialFxEval.CircleTimes(4, out appear, out vanish);
        T.Ok(Near(appear, .6f) && Near(vanish, .8f), "spatialfx eval: long circle caps appear .6 / vanish .8");
        LyricSpatialFxEval.CircleTimes(1, out appear, out vanish);
        T.Ok(Near(appear, .3f) && Near(vanish, .3f), "spatialfx eval: short circle uses 30% each");
        foreach (float dur in new[] { .1f, .5f, 1, 2, 10, 60 })
        {
            LyricSpatialFxEval.CircleTimes(dur, out appear, out vanish);
            T.Ok(appear >= 0 && vanish >= 0 && appear + vanish <= dur + 1e-5f, "spatialfx eval: appear + vanish never exceed the duration (" + dur + ")");
        }
        var s0 = LyricSpatialFxEval.Circle(1, 4, .2f, .5f, 1);
        var sMid = LyricSpatialFxEval.Circle(1, 4, .2f, .5f, 3);
        var sEnd = LyricSpatialFxEval.Circle(1, 4, .2f, .5f, 5);
        T.Ok(Near(s0.alpha, 0) && Near(s0.reveal, 0), "spatialfx eval: circle starts invisible");
        T.Ok(Near(sMid.alpha, 1) && Near(sMid.reveal, 1) && Near(sMid.scale, 1), "spatialfx eval: circle holds fully visible at its normal size");
        T.Ok(Near(sEnd.alpha, 0), "spatialfx eval: circle is invisible at its end");
        T.Ok(s0.scale < 1 && LyricSpatialFxEval.Circle(1, 4, .2f, .5f, 4.99f).scale > 1, "spatialfx eval: circle pops in small and out large");
        T.Ok(Near(LyricSpatialFxEval.Circle(1, 4, 0, 0, 1).scale, 1) && Near(LyricSpatialFxEval.Circle(1, 4, 0, 0, 5).scale, 1), "spatialfx eval: expansion 0 = no scale change");
        T.Ok(Near(LyricSpatialFxEval.Circle(0, 10, .5f, .5f, 4).angle, .5f * 4 * 2 * Mathf.PI) && LyricSpatialFxEval.Circle(0, 10, -.5f, .5f, 4).angle < 0, "spatialfx eval: rotation speed in turns per second, sign = direction");
        bool smooth = true; float prevAlpha = 0;
        for (int i = 0; i <= 400; i++) { float al = LyricSpatialFxEval.Circle(0, 4, .1f, .5f, i / 100f).alpha; smooth &= al >= 0 && al <= 1 && Math.Abs(al - prevAlpha) < .05f; prevAlpha = al; }
        T.Ok(smooth, "spatialfx eval: circle envelope is continuous and within 0..1");
    }

    static void BoundaryTests()
    {
        // after the song nothing remains: every event is inactive at the output duration and its envelope is 0
        var plan = LyricSpatialFxSettings.CreateDemo().Plan(null);
        bool none = true, ends = true;
        foreach (var r in plan.events)
        {
            none &= !LyricSpatialFxEval.Active(r.start, r.duration, plan.duration) && LyricSpatialFxEval.Envelope(r.ev, r.start, r.duration, plan.duration) == 0;
            none &= LyricSpatialFxEval.Envelope(r.ev, r.start, r.duration, plan.duration + 10) == 0;
            ends &= r.End <= plan.duration + 1e-4f;
        }
        T.Ok(none, "spatialfx end: nothing visible at / after the song end");
        T.Ok(ends, "spatialfx end: every event ends before the output ends");
        var tight = Plan(3, Ripple(1, 2));
        T.Ok(tight.IsValid, "spatialfx end: an event ending exactly at the song end is allowed");
        T.Ok(Plan(3, Ripple(1, 2.5f)).errors.Any(m => m.Contains("曲終了後")), "spatialfx end: an event running past the song end is rejected");
        T.Ok(Plan(3, Ripple(1, 2.5f)).events.Count == 0, "spatialfx end: rejected plan carries no events");
        // restart = same playback: the plan is a pure function of the data (no hidden state)
        var again = LyricSpatialFxSettings.CreateDemo().Plan(null);
        T.Ok(again.events.Count == plan.events.Count && again.events.Zip(plan.events, (a, b) => a.start == b.start && a.duration == b.duration && a.ev.type == b.ev.type).All(x => x), "spatialfx end: replanning gives the same result (restart plays the same performance)");

        // AI Director: the parameter table lists every setting and nothing else changed in mood/1
        string table = LyricSpatialFxParams.DescribeForDirector();
        T.Ok(LyricSpatialFxParams.Common.All(p => table.Contains(p.id)) && table.Contains("ripple") && table.Contains("magicCircle") && table.Contains("lineStart"), "spatialfx director: parameter table lists the settings");
        foreach (LyricSpatialFxType t in Enum.GetValues(typeof(LyricSpatialFxType)))
            T.Ok(LyricSpatialFxParams.ForType(t).All(p => table.Contains(p.id)) && LyricSpatialFxParams.ForType(t).Any(p => p.id == "count"), "spatialfx director: type table complete (" + t + ")");
        T.Ok(LyricSpatialFxParams.TypeIds.All(id => LyricMoodSchema.FutureEffectIds.Contains(id)), "spatialfx director: effect ids equal the mood/1 suggestion ids");
        T.Ok(LyricMoodSchema.FutureEffectIds.SequenceEqual(new[] { "magicCircle", "trail", "ripple" }), "spatialfx director: mood/1 suggestion ids unchanged (still not applied)");
        LyricSpatialFxType parsed;
        T.Ok(LyricSpatialFxParams.TryParseType("ripple", out parsed) && parsed == LyricSpatialFxType.Ripple && LyricSpatialFxParams.TryParseType("magicCircle", out parsed) && parsed == LyricSpatialFxType.MagicCircle && !LyricSpatialFxParams.TryParseType("trail", out parsed), "spatialfx director: effect id parsing");
        // every limit in the table is the limit Validate enforces
        foreach (var p in LyricSpatialFxParams.ForType(LyricSpatialFxType.Ripple))
        {
            var lo = Ripple(); var hi = Ripple();
            if (p.id == "count") { lo.count = (int)p.min; hi.count = (int)p.max; } else if (p.id == "motion") { lo.motion = p.min; hi.motion = p.max; } else { lo.expansion = p.min; hi.expansion = p.max; }
            T.Ok(Plan(100, lo).IsValid && Plan(100, hi).IsValid, "spatialfx director: ripple table limits are accepted (" + p.id + ")");
        }
        foreach (var p in LyricSpatialFxParams.ForType(LyricSpatialFxType.MagicCircle))
        {
            var lo = Circle(); var hi = Circle();
            if (p.id == "count") { lo.count = (int)p.min; hi.count = (int)p.max; } else if (p.id == "motion") { lo.motion = p.min; hi.motion = p.max; } else { lo.expansion = p.min; hi.expansion = p.max; }
            T.Ok(Plan(100, lo).IsValid && Plan(100, hi).IsValid, "spatialfx director: circle table limits are accepted (" + p.id + ")");
        }

        // source-level guarantees (Unity itself is not available here)
        string exporter = File.ReadAllText(Pkg + "Editor/LyricSpatialFxExporter.cs");
        var added = Regex.Matches(exporter, @"AddComponent<(\w+)>").Cast<Match>().Select(m => m.Groups[1].Value).Distinct().OrderBy(x => x).ToArray();
        T.Ok(string.Join(",", added) == "Animator,MeshFilter,MeshRenderer", "spatialfx source: the output prefab only gets Animator / MeshFilter / MeshRenderer (" + string.Join(",", added) + ")");
        T.Ok(!exporter.Contains("using UnityEngine.Playables") && !exporter.Contains("using UnityEngine.Timeline") && !exporter.Contains(": MonoBehaviour") && !exporter.Contains("UdonSharp"), "spatialfx source: no Timeline / PlayableDirector / runtime script in the output");
        T.Ok(exporter.Contains("material._SongTime") && exporter.Contains("m_Enabled"), "spatialfx source: clip drives _SongTime and m_Enabled like the GPU lyric clip");
        string shader = File.ReadAllText(Pkg + "Shaders/SpatialFx.shader");
        T.Ok(shader.Contains("Shader \"" + "LyricParticleLive/Spatial FX (D1)" + "\"") && shader.Contains("_SongTime"), "spatialfx source: shader name and _SongTime property");
        T.Ok(shader.Contains("min(.3 * dur, .6)") && shader.Contains("min(.3 * dur, .8)") && shader.Contains(".05 + .1 * saturate(motion)") && shader.Contains("expansion * .35"), "spatialfx source: shader envelope constants match LyricSpatialFxEval");
        T.Ok(shader.Contains("Blend SrcAlpha One") && !shader.Contains("sampler2D"), "spatialfx source: additive blend, no external texture");
        T.Ok(exporter.Contains("LyricSpatialFxExporter.ShaderName") || exporter.Contains("public const string ShaderName = \"LyricParticleLive/Spatial FX (D1)\""), "spatialfx source: exporter looks up the shader by the shader's name");
        // GPU lyric / Particle Fusion output code is not referenced for modification
        T.Ok(!exporter.Contains("LyricGpuExporter.Export") && !exporter.Contains("LyricParticleFusionExporter.Export"), "spatialfx source: independent of the GPU lyric / Particle Fusion exporters");
    }
}
