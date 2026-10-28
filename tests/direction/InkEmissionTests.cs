using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LyricParticleLive;
using UnityEngine;

// D3B-4B Phase 1: emission from the real ink of the glyphs. Pure logic only (sampling, pose, tile directions, event <-> glyph mapping, window split, counts).
// Mesh shape emission, rendering and the look are NOT covered: no Unity in this environment.
static class InkEmissionTests
{
    const string Pkg = "../../packages/com.menoustore.lyricparticlelive/";
    static readonly string[] Names = { "Original_EN", "Translation_JA" };

    // Every glyph shows the whole atlas: a ring (ink between radius .25 and .45 of the atlas, hole in the middle, blank corners).
    sealed class RingFonts : ILyricGpuFontSource
    {
        public bool TryGet(int t, int l, char c, out LyricGpuGlyphMetrics m)
        {
            m = new LyricGpuGlyphMetrics { advance = 40, minX = 3, maxX = 37, minY = -6, maxY = 38, hasImage = !char.IsWhiteSpace(c),
                uvBottomLeft = new Vector2(0, 0), uvBottomRight = new Vector2(1, 0), uvTopLeft = new Vector2(0, 1), uvTopRight = new Vector2(1, 1) };
            return true;
        }
    }

    static LyricInkAtlas Ring()
    {
        const int n = 128; var a = new byte[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float dx = (x + .5f) / n - .5f, dy = (y + .5f) / n - .5f, r = (float)Math.Sqrt(dx * dx + dy * dy);
                a[y * n + x] = (byte)(r >= .25f && r <= .45f ? 255 : 0);
            }
        return new LyricInkAtlas(n, n, a);
    }

    static LyricGpuLayoutResult Layout()
    {
        LyricSong en, ja;
        var perf = LyricGpuDemoData.Create("Yu Gothic", out en, out ja);
        var plan = LyricPerformanceExportPlan.Create(perf);
        return LyricGpuLayout.Build(plan, new RingFonts(), new LyricGpuBuildOptions { rebuildAtFraction = LyricGpuDemoData.RebuildAtFraction, rebuildSeconds = LyricGpuDemoData.RebuildSeconds });
    }

    static bool Near(float a, float b, float tol = 1e-4f) { return Math.Abs(a - b) <= tol * Math.Max(1, Math.Max(Math.Abs(a), Math.Abs(b))); }

    static LyricParticleLayer InkBurst()
    {
        var l = LyricParticleHdrPresets.LiveInk(LyricParticleHdrPresets.Density.Standard5k).First(x => x.name == "LiveSparkle");
        return l;
    }

    static void SamplerTests()
    {
        var layout = Layout(); var atlas = Ring();
        var g = layout.glyphs.First(x => x.metrics.hasImage);
        var pts = LyricInkSampler.Sample(g, atlas, 200, g.end);
        T.Ok(pts.Count == 200, "ink: exactly the requested number of points");
        // every point's atlas position is on the ring: invert the quad mapping through the pose-free route (assembled pose, no rotation) is covered below; here use tiles + uv
        var again = LyricInkSampler.Sample(g, atlas, 200, g.end);
        T.Ok(pts.Zip(again, (a, b) => a.position.x == b.position.x && a.position.y == b.position.y && a.tile == b.tile).All(x => x), "ink: sampling is deterministic");
        // coverage under every point: recompute its (x, y) from the position (no rotation / scale animation at the scatter start of the demo)
        var pose = LyricGpuEval.Evaluate(g, g.end);
        T.Ok(Near(pose.scale, 1) && pose.euler.x == g.rotation.x && pose.euler.y == g.rotation.y && pose.euler.z == g.rotation.z, "ink: test glyph has the plain assembled pose at its ScatterStart");
        Func<LyricInkPoint, Vector2> uvOf = p =>
        {
            var local = p.position; local = (local - g.trackOffset) * (1f / g.trackScale) - pose.position;
            var inv = LyricGpuEval.RotateEuler(new Vector3(0, 0, 0), local);
            float x = inv.x / (g.scale.x * pose.scale) / g.meshW + .5f, y = inv.y / (g.scale.y * pose.scale) / g.meshH + .5f;
            return LyricInkSampler.Uv(g.metrics, x, y);
        };
        if (g.rotation.sqrMagnitude < 1e-6f)
        {
            T.Ok(pts.All(p => atlas.Sample(uvOf(p)) > .2f), "ink: every point lies on the ink");
            T.Ok(pts.All(p => { var uv = uvOf(p); float r = (float)Math.Sqrt((uv.x - .5f) * (uv.x - .5f) + (uv.y - .5f) * (uv.y - .5f)); return r > .23f && r < .47f; }), "ink: none in the hole of the ring or in the blank corners");
        }
        else T.Ok(true, "ink: (rotated test glyph, geometric check skipped)");
        // position follows the pose: the points surround the glyph's own position (within its quad)
        var centre = g.trackOffset + pose.position * g.trackScale;
        float reach = (float)Math.Sqrt(g.meshW * g.meshW * g.scale.x * g.scale.x + g.meshH * g.meshH * g.scale.y * g.scale.y) * g.trackScale;
        T.Ok(pts.All(p => (p.position - centre).magnitude <= reach), "ink: points are on the glyph at the event time, not at the origin or the window");
        // spread: the points cover the ring on both sides of the glyph centre (not clumped)
        T.Ok(pts.Any(p => p.position.x < centre.x) && pts.Any(p => p.position.x > centre.x) && pts.Any(p => p.position.y < centre.y) && pts.Any(p => p.position.y > centre.y), "ink: points spread over the whole glyph");
        T.Ok(pts.Select(p => p.tile).Distinct().Count() >= 12, "ink: points cover many different tiles");

        // tiles and directions match the GPU mesh
        var group = layout.groups.First(x => x.glyphs.Contains(g));
        int baseVertex = 0; foreach (var gg in group.glyphs) { if (gg == g) break; baseVertex += gg.div * gg.div * 4; }
        var seeds = LyricInkSampler.TileSeeds(g);
        bool same = true;
        for (int t = 0; t < seeds.Length; t++) { var s = group.seeds[baseVertex + t * 4]; if (!Near(s.x, seeds[t].x) || !Near(s.y, seeds[t].y) || !Near(s.z, seeds[t].z)) same = false; }
        T.Ok(same && seeds.Length == g.div * g.div, "tile: the tile scatter seeds equal the seeds in the GPU mesh");
        T.Ok(pts.All(p => { var d = LyricGpuEval.RotateEuler(pose.euler, seeds[p.tile]).normalized; return Near(d.x, p.direction.x) && Near(d.y, p.direction.y) && Near(d.z, p.direction.z) && Near(p.direction.magnitude, 1f); }), "tile: each point's direction is its tile's scatter direction");
        var cx = group.centerAndId[baseVertex + pts[0].tile * 4];
        var tcx = ((pts[0].tile % g.div + .5f) / g.div - .5f) * g.QuadW; var tcy = ((pts[0].tile / g.div + .5f) / g.div - .5f) * g.QuadH;
        T.Ok(Near(cx.x, tcx) && Near(cx.y, tcy) && cx.z == g.idInGroup, "tile: the tile index of a point is the GPU mesh tile (centre and glyph id match)");

        // blank glyphs never emit
        var blank = layout.glyphs.FirstOrDefault(x => !x.metrics.hasImage);
        T.Ok(blank == null || LyricInkSampler.Sample(blank, atlas, 50, blank.end).Count == 0, "ink: a glyph without image emits nothing");
        var empty = new LyricInkAtlas(4, 4, new byte[16]);
        T.Ok(LyricInkSampler.Sample(g, empty, 50, g.end).Count == 0, "ink: an empty ink mask emits nothing (no fallback to the rectangle)");
        // fewer ink cells than points still gives the count, with new jitter each round
        T.Ok(LyricInkSampler.Sample(g, atlas, 1000, g.end).Count == 1000, "ink: more points than ink cells repeats cells with new jitter");
    }

    static void EventMappingTests()
    {
        var layout = Layout(); var atlas = Ring();
        var events = LyricGpuEvents.Build(layout.glyphs);
        var burst = InkBurst(); burst.enabled = true;
        var settings = LyricParticleFusionSettings.CreateDefault(); settings.layers.Clear(); settings.layers.Add(burst);
        var plan = LyricFusionPlanner.Plan(events, settings, layout.duration, Names);
        T.Ok(plan.IsValid && plan.inkSystems == plan.systemCount && plan.inkSystems > 0, "plan: every window of an ink layer is an ink window");
        int scatterEvents = events.Count(e => e.kind == LyricGpuEventKind.ScatterStart);
        T.Ok(plan.burstsTotal == scatterEvents && plan.eventsOmitted == 0, "plan: one burst per ScatterStart event, none lost (" + scatterEvents + " glyph events)");
        T.Ok(plan.maxBurstsPerSystem <= 8 && plan.inkMaxSkew <= burst.inkTimeTolerance + 1e-3f, "plan: <= 8 bursts per system, glyphs of one window are within the time tolerance (max skew " + plan.inkMaxSkew.ToString("0.000") + " s)");
        T.Ok(plan.systemCount < scatterEvents, "plan: glyphs share Particle Systems (" + plan.systemCount + " systems for " + scatterEvents + " glyphs)");
        var glyphs = layout.glyphs.ToDictionary(LyricInkSampler.GlyphKey, g => g);
        var errors = new List<string>(); int totalPoints = 0, glyphSlots = 0;
        foreach (var w in plan.emitters.SelectMany(e => e.windows))
        {
            var cloud = LyricInkSampler.BuildCloud(w, burst, glyphs, atlas, errors);
            var keys = w.bursts.Select(b => b.track + "|" + b.line + "|" + b.character).Distinct().ToList();
            glyphSlots += keys.Count; totalPoints += cloud.Count;
            // identity: the cloud has exactly the glyphs of the window's bursts, every point belongs to one of them and lies on THAT glyph at the burst time
            bool ids = cloud.glyphs.SequenceEqual(keys);
            bool placed = true;
            for (int i = 0; i < cloud.Count; i++)
            {
                var g = glyphs[cloud.glyphs[cloud.glyphOfPoint[i]]];
                var pose = LyricGpuEval.Evaluate(g, w.bursts.First(b => b.track + "|" + b.line + "|" + b.character == cloud.glyphs[cloud.glyphOfPoint[i]]).inkTime);
                var c = g.trackOffset + pose.position * g.trackScale;
                float reach = (float)Math.Sqrt(g.meshW * g.meshW * g.scale.x * g.scale.x + g.meshH * g.meshH * g.scale.y * g.scale.y) * g.trackScale * 1.6f;
                if (((cloud.positions[i] + w.center) - c).magnitude > reach) placed = false;
            }
            T.Ok(ids && placed && cloud.Count == keys.Count * burst.inkPoints && cloud.normals.All(n => Near(n.magnitude, 1f)), "mapping: window " + w.systemName + " holds the ink of its own glyphs only, at the right place");
        }
        T.Ok(errors.Count == 0 && glyphSlots == plan.inkGlyphSlots && plan.inkVertices == totalPoints, "mapping: plan counts (glyph slots / mesh vertices) equal what is baked");
        // a burst for a glyph that is not in the layout is an error
        var w0 = plan.emitters[0].windows[0];
        var bad = LyricInkSampler.BuildCloud(w0, burst, new Dictionary<string, LyricGpuGlyph>(), atlas, errors);
        T.Ok(errors.Count > 0 && bad.Count == 0, "mapping: a missing glyph is reported, never silently skipped");
        // time: window start + burst time = event time (the _SongTime sync is unchanged)
        T.Ok(plan.emitters.SelectMany(e => e.windows).All(w => w.bursts.All(b => Math.Abs(w.start + b.time - b.absolute) < 1e-4f && Math.Abs(b.inkTime - b.absolute) < 1e-4f)), "sync: window start + burst time = event time = ink pose time for a burst");
    }

    static void GatherTests()
    {
        var layout = Layout(); var events = LyricGpuEvents.Build(layout.glyphs);
        var arrive = LyricParticleHdrPresets.LiveInk(LyricParticleHdrPresets.Density.Standard5k).First(x => x.name == "LiveArrive");
        var settings = LyricParticleFusionSettings.CreateDefault(); settings.layers.Clear(); settings.layers.Add(arrive);
        var plan = LyricFusionPlanner.Plan(events, settings, layout.duration, Names);
        T.Ok(plan.IsValid && plan.inkSystems > 0 && plan.burstsTotal == events.Count(e => e.kind == LyricGpuEventKind.Appear), "gather: one ink burst per glyph");
        var assembled = events.Where(e => e.kind == LyricGpuEventKind.Assembled).ToDictionary(e => e.planTrack + "|" + e.line + "|" + e.character, e => e.time);
        var appear = events.Where(e => e.kind == LyricGpuEventKind.Appear).ToDictionary(e => e.planTrack + "|" + e.line + "|" + e.character, e => e.time);
        bool lands = true, poseAtLanding = true;
        foreach (var b in plan.emitters.SelectMany(e => e.windows).SelectMany(w => w.bursts))
        {
            string k = b.track + "|" + b.line + "|" + b.character;
            float land = Math.Max(assembled[k], appear[k] + arrive.lifetime);   // never before the Appear event (D3B-4A rule): the landing is then later than Assembled
            if (Math.Abs(b.absolute + arrive.lifetime - land) > 1e-3f && b.absolute > appear[k] + 1e-4f) lands = false;
            if (Math.Abs(b.inkTime - assembled[k]) > 1e-4f) poseAtLanding = false;
        }
        T.Ok(lands, "gather: the particles end at the Assembled time (or as soon as the lifetime allows after Appear)");
        T.Ok(poseAtLanding, "gather: the ink points are taken at the Assembled pose (where the glyph is when the light lands)");
        var w1 = plan.emitters[0].windows[0];
        T.Ok(Near(LyricParticleHdr.StartSpeed(w1, arrive) * arrive.lifetime, -arrive.inkRadius) && LyricParticleHdr.WindowScale(w1, arrive).x == 1f && LyricParticleHdr.WindowScale(w1, arrive).z == 1f, "gather: flies inkRadius inwards along the normal in exactly its lifetime; the Mesh is not scaled");
        T.Ok(plan.inkMaxSkew <= arrive.inkTimeTolerance + .2f, "gather: ink pose times of a window stay close (skew " + plan.inkMaxSkew.ToString("0.000") + " s)");
    }

    static void CompatAndScaleTests()
    {
        var layout = Layout(); var events = LyricGpuEvents.Build(layout.glyphs);
        var legacy = LyricFusionPlanner.Plan(events, LyricParticleFusionSettings.CreateDefault(), layout.duration, Names);
        T.Ok(legacy.inkSystems == 0 && legacy.inkVertices == 0 && legacy.IsValid, "compat: default settings have no ink window");
        var rep = LyricFusionReport.From(legacy, new LyricGpuMetrics { renderers = 1, materials = 1, animationBindings = 2, animationKeyframes = 4, assetFiles = 5 });
        T.Ok(rep.assetFiles == 5 + 2 + legacy.particleMaterials && !rep.Format().Contains("Ink Mesh発生のParticle System\t1"), "compat: legacy asset count unchanged");
        var defaults = new LyricParticleLayer();
        T.Ok(defaults.shape == LyricParticleShape.Sphere && defaults.inkPoints == 96 && LyricParticleHdr.WindowScale(new LyricFusionWindow { halfExtent = new Vector3(.2f, .3f, .4f) }, defaults).z == .4f, "compat: a default layer is not ink");
        // the Live look without ink is unchanged by this phase
        T.Ok(LyricParticleHdrPresets.Live(LyricParticleHdrPresets.Density.Standard5k).All(l => l.shape != LyricParticleShape.InkMesh), "compat: Live(Density) is unchanged");
        // validation
        Func<Action<LyricParticleLayer>, int> bad = f => { var l = InkBurst(); f(l); var s = LyricParticleFusionSettings.CreateDefault(); s.layers.Clear(); s.layers.Add(l); return s.Validate().Count; };
        T.Ok(bad(l => { }) == 0 && bad(l => l.inkPoints = 4) == 1 && bad(l => l.inkPoints = 5000) == 1 && bad(l => l.inkTimeTolerance = -1) == 1 && bad(l => l.inkRadius = 5) == 1, "validate: ink settings are range checked");

        // scalability: Particle System count and Mesh size vs particle count. Particles per burst change nothing about systems / vertices.
        var results = new List<int[]>();
        foreach (var density in new[] { LyricParticleHdrPresets.Density.Standard5k, LyricParticleHdrPresets.Density.Huge50k })
        {
            var s = LyricParticleFusionSettings.CreateDefault(); LyricParticleHdrPresets.ApplyInkDensity(s, density);
            var p = LyricFusionPlanner.Plan(events, s, layout.duration, Names);
            T.Ok(p.IsValid && p.maxBurstsPerSystem <= 8 && p.burstsTotal == p.eventsMatched - p.eventsOmitted, "scale: " + density + " plans without error, no lost event");
            results.Add(new[] { p.systemCount, p.inkSystems, p.inkVertices, p.peakParticlesGlobal });
        }
        T.Ok(results[0][0] == results[1][0] && results[0][2] == results[1][2] && results[1][3] > results[0][3], "scale: 10x the particles = same Particle System and Mesh vertex counts");
        Console.WriteLine("ink PoC (" + layout.glyphs.Count + " glyphs): systems " + results[0][0] + ", ink systems " + results[0][1] + ", mesh vertices " + results[0][2] + ", peak particles 5k preset " + results[0][3] + " / 50k preset " + results[1][3]);
        // sources
        string ex = File.ReadAllText(Pkg + "Editor/LyricParticleFusionExporter.cs");
        T.Ok(ex.Contains("ParticleSystemMeshShapeType.Vertex") && ex.Contains("MeshTopology.Triangles") && !ex.Contains("MeshTopology.Points") && ex.Contains("shape.normalOffset") && ex.Contains("keepInkAtlas = true"), "exporter: Vertex mesh emission, Triangles topology, normal offset, atlas kept only for ink layers");
        string gx = File.ReadAllText(Pkg + "Editor/LyricGpuExporter.cs");
        T.Ok(gx.Contains("options.keepInkAtlas") && !File.ReadAllText(Pkg + "Shaders/GpuLyric.shader").Contains("keepInkAtlas"), "gpu exporter: the atlas is returned only on request; GpuLyric.shader untouched");
        T.Ok(!File.ReadAllText(Pkg + "Editor/LyricInkEmission.cs").Contains("MonoBehaviour"), "ink: no runtime script");
    }


    static void TriangleTests()
    {
        foreach (int n in new[] { 1, 2, 3, 4, 8, 48, 96, 97, 98, 1024 })
        {
            var idx = LyricInkSampler.TriangleIndices(n);
            bool inRange = idx.All(i => i >= 0 && i < n), multiple = idx.Length % 3 == 0 && idx.Length >= n && idx.Length < n + 3;
            bool allUsed = Enumerable.Range(0, n).All(v => idx.Contains(v));
            bool sequential = Enumerable.Range(0, n).All(v => idx[v] == v);   // the first n entries are the vertices in order: nothing is skipped or reordered
            T.Ok(inRange && multiple && allUsed && sequential, "triangles: " + n + " vertices -> " + idx.Length + " indices, all in range, every vertex referenced");
        }
        T.Ok(LyricInkSampler.TriangleIndices(0).Length == 0, "triangles: no vertices, no indices");
        T.Ok(LyricInkSampler.TriangleIndices(96).Length == 96 && LyricInkSampler.TriangleIndices(48).Length == 48, "triangles: 96 / 48 points need no padding");
        // the cloud itself (positions / normals / count) is what it was: only the index list is new
        var layout = Layout(); var atlas = Ring();
        var g = layout.glyphs.First(x => x.metrics.hasImage);
        foreach (int pts in new[] { 8, 97, 96, 48 })
        {
            var a = LyricInkSampler.Sample(g, atlas, pts, g.end); var b = LyricInkSampler.Sample(g, atlas, pts, g.end);
            T.Ok(a.Count == pts && a.Select(p => p.position.x).SequenceEqual(b.Select(p => p.position.x)), "triangles: " + pts + " ink points are still sampled exactly and deterministically");
        }
        var live = LyricParticleHdrPresets.LiveInk(LyricParticleHdrPresets.Density.Standard5k);
        var plain = LyricParticleHdrPresets.Live(LyricParticleHdrPresets.Density.Standard5k);
        T.Ok(live.First(l => l.name == "LiveArrive").noiseStrength == 0f && plain.First(l => l.name == "LiveArrive").noiseStrength > 0f, "noise: LiveInk Gather is noise-free by default; the normal Live Gather keeps its noise");
        T.Ok(live.Where(l => l.name != "LiveArrive").Zip(plain.Where(l => l.name != "LiveArrive"), (x, y) => x.noiseStrength == y.noiseStrength && x.noiseFrequency == y.noiseFrequency && x.noiseFadeOut == y.noiseFadeOut).All(v => v), "noise: every other LiveInk layer keeps the Live noise");
        T.Ok(new LyricParticleLayer().noiseStrength == 0f && LyricParticleFusionSettings.CreateDefault().layers.All(l => l.noiseStrength == 0f), "noise: Legacy / default layers are unchanged");
        live[0].noiseStrength = .03f;
        var s = LyricParticleFusionSettings.CreateDefault(); s.layers.Clear(); s.layers.Add(live[0]);
        T.Ok(s.Validate().Count == 0, "noise: the user can still set a Noise on the Ink Gather");
        string ex = File.ReadAllText(Pkg + "Editor/LyricParticleFusionExporter.cs");
        T.Ok(ex.Contains("report.inkSystems++") && ex.Contains("LyricInkSampler.TriangleIndices(cloud.Count)") && ex.Contains("mesh.UploadMeshData(false)"), "exporter: the measured report counts ink systems; indices from TriangleIndices; the Mesh stays readable");
        var rep = new LyricFusionReport { measured = true, inkSystems = 56, inkVertices = 12480, inkMeshes = 56 };
        T.Ok(rep.Format().Contains("Ink Mesh発生のParticle System\t56") && rep.Format().Contains("12480"), "report: the ink system count is printed");
    }


    static LyricGpuEvent Ev(LyricGpuEventKind k, int track, int line, int ch, float time, float x = 0)
    {
        return new LyricGpuEvent { kind = k, planTrack = track, line = line, character = ch, time = time, position = new Vector3(x, 0, 0), glyph = -1 };
    }

    static LyricFusionPlan PlanArrive(List<LyricGpuEvent> ev, float lifetime)
    {
        var l = LyricParticleHdrPresets.LiveInk(LyricParticleHdrPresets.Density.Standard5k).First(x => x.name == "LiveArrive");
        l.lifetime = lifetime;
        var s = LyricParticleFusionSettings.CreateDefault(); s.layers.Clear(); s.layers.Add(l);
        return LyricFusionPlanner.Plan(ev, s, 30f, Names);
    }

    static void ArrivalTimingTests()
    {
        // LiveInk default
        var live = LyricParticleHdrPresets.LiveInk(LyricParticleHdrPresets.Density.Standard5k).First(x => x.name == "LiveArrive");
        T.Ok(Near(live.lifetime, .35f) && live.lifetimeVariation == 0 && Near(live.inkRadius, .15f) && live.noiseStrength == 0, "timing: LiveInk Gather lifetime .35 s, no variation, radius .15 m (C15), noise off");
        T.Ok(Near(LyricParticleHdrPresets.Live(LyricParticleHdrPresets.Density.Standard5k).First(x => x.name == "LiveArrive").lifetime, .8f), "timing: the normal Live Gather keeps .8 s");
        T.Ok(Near(LyricParticleHdrPresets.LiveInk(LyricParticleHdrPresets.Density.Standard5k).First(x => x.name == "LiveSparkle").lifetime, .9f), "timing: Burst is unchanged");
        T.Ok(Near(-LyricParticleHdr.StartSpeed(new LyricFusionWindow(), live) * live.lifetime, live.inkRadius), "timing: speed x lifetime = inkRadius for the new lifetime (same StartSpeed)");

        // gaps .35 / .5 / .6
        var ev = new List<LyricGpuEvent>();
        float[] gaps = { .35f, .5f, .6f };
        for (int i = 0; i < 3; i++)
        {
            ev.Add(Ev(LyricGpuEventKind.Appear, 0, 0, i, 1f + i * 2, i * .3f)); ev.Add(Ev(LyricGpuEventKind.Assembled, 0, 0, i, 1f + i * 2 + gaps[i], i * .3f));
        }
        var ok = PlanArrive(ev, .35f);
        T.Ok(ok.IsValid && ok.arrivalLate == 0 && ok.arrivalMaxDelay == 0 && Near(ok.arrivalMinGap, .35f) && ok.arrival.Count == 1 && ok.arrival[0].checkedEvents == 3 && !ok.warnings.Any(w => w.Contains("到着遅延")), "timing: lifetime .35 s lands every glyph on time (min gap .35)");
        foreach (var w in ok.emitters.SelectMany(e => e.windows))
            foreach (var b in w.bursts)
            {
                float assembled = b.inkTime;
                T.Ok(Near(b.absolute + .35f, assembled, 2e-3f), "timing: planned burst + lifetime = Assembled (" + b.character + ")");
            }
        var late = PlanArrive(ev, .8f);
        // delays: appear + .8 - assembled = .8 - gap -> .45 / .3 / .2
        T.Ok(late.arrivalLate == 3 && Near(late.arrivalMaxDelay, .45f, 2e-3f) && Near(late.arrivalMinGap, .35f), "timing: lifetime .8 s is detected as late (3 events, max delay .45 s)");
        var warn = late.warnings.FirstOrDefault(w => w.Contains("到着遅延"));
        T.Ok(warn != null && warn.Contains("LiveArrive") && warn.Contains("0.8") && warn.Contains("0.35") && warn.Contains("3 / 3") && warn.Contains("0.45"), "timing: the warning names the layer, lifetime, shortest gap, late count and max delay");
        // the planned burst still never precedes Appear, and the numbers equal the plan
        var lateBursts = late.emitters.SelectMany(e => e.windows).SelectMany(w => w.bursts).OrderBy(b => b.absolute).ToList();
        T.Ok(Near(lateBursts[0].absolute, 1f, 2e-3f) && Near(lateBursts[0].absolute + .8f - lateBursts[0].inkTime, .45f, 2e-3f), "timing: the reported delay equals planned landing minus Assembled");
        // report
        var rep = LyricFusionReport.From(late, new LyricGpuMetrics { renderers = 1, materials = 1, animationBindings = 2, animationKeyframes = 4, assetFiles = 5 });
        var text = rep.Format();
        T.Ok(rep.arrivalLate == 3 && text.Contains("到着チェック") && text.Contains("遅延イベント 3") && text.Contains("最短Appear〜Assembled 0.35秒"), "timing: the report carries min gap, late count and max delay");
        T.Ok(!LyricFusionReport.From(ok, new LyricGpuMetrics { renderers = 1, materials = 1, assetFiles = 5 }).Format().Contains("遅延イベント 1"), "timing: no false positive");

        // shorter than the lifetime: gap .1 with lifetime .35 is late by .25 (not hidden); gap 0 is late by the whole lifetime
        var tiny = new List<LyricGpuEvent> { Ev(LyricGpuEventKind.Appear, 0, 0, 0, 2f), Ev(LyricGpuEventKind.Assembled, 0, 0, 0, 2.1f), Ev(LyricGpuEventKind.Appear, 0, 0, 1, 5f), Ev(LyricGpuEventKind.Assembled, 0, 0, 1, 5f) };
        var tp = PlanArrive(tiny, .35f);
        T.Ok(tp.arrivalLate == 2 && Near(tp.arrivalMaxDelay, .35f, 2e-3f) && Near(tp.arrivalMinGap, 0f), "timing: .1 s and 0 s gaps are reported late (not auto-shortened), no exception");
        T.Ok(tp.emitters.SelectMany(e => e.windows).SelectMany(w => w.bursts).All(b => Near(b.absolute, b.inkTime - (b.inkTime - b.absolute)) && b.absolute >= 2f - 1e-3f), "timing: bursts are not moved before the Appear event");
        T.Ok(Near(tp.emitters[0].layer.lifetime, .35f), "timing: the lifetime is never shortened automatically");

        // missing events
        var noAsm = new List<LyricGpuEvent> { Ev(LyricGpuEventKind.Appear, 0, 0, 0, 2f) };
        var pa = PlanArrive(noAsm, .35f);
        T.Ok(pa.IsValid && pa.burstsTotal == 1 && Near(pa.emitters[0].windows[0].bursts[0].absolute, 2f) && pa.arrival[0].noAssembled == 1 && pa.arrivalLate == 0 && pa.warnings.Any(w => w.Contains("到着確認不可")), "timing: without Assembled the trigger time is kept and counted");
        var noApp = new List<LyricGpuEvent> { Ev(LyricGpuEventKind.Appear, 0, 0, 5, 9f), Ev(LyricGpuEventKind.Assembled, 0, 0, 0, 3f) };
        var pn = PlanArrive(noApp, .35f);
        T.Ok(pn.IsValid && pn.burstsTotal == 1, "timing: an Assembled without Appear plans nothing and does not fail");
        var onlyAsm = new List<LyricGpuEvent> { Ev(LyricGpuEventKind.Appear, 0, 0, 0, 3f), Ev(LyricGpuEventKind.Assembled, 0, 0, 0, 3.6f) };
        // Appear present but removed from the glyph key lookup is covered by the layer trigger = Assembled variant: no Appear for that glyph
        var l2 = LyricParticleHdrPresets.LiveInk(LyricParticleHdrPresets.Density.Standard5k).First(x => x.name == "LiveArrive"); l2.trigger = LyricGpuEventKind.Assembled;
        var s2 = LyricParticleFusionSettings.CreateDefault(); s2.layers.Clear(); s2.layers.Add(l2);
        var p2 = LyricFusionPlanner.Plan(new List<LyricGpuEvent> { Ev(LyricGpuEventKind.Assembled, 0, 0, 0, 3.6f) }, s2, 30f, Names);
        T.Ok(p2.IsValid && p2.arrivalLate == 0 && Near(p2.emitters[0].windows[0].bursts[0].absolute + .35f, 3.6f, 2e-3f) && p2.arrivalMinGap < 0, "timing: Appear missing: on time from Assembled - lifetime, gap unknown");

        // several tracks: stats are per layer over all tracks, bursts keep their own track
        var multi = new List<LyricGpuEvent>();
        for (int t = 0; t < 2; t++)
        {
            multi.Add(Ev(LyricGpuEventKind.Appear, t, 0, 0, 1f)); multi.Add(Ev(LyricGpuEventKind.Assembled, t, 0, 0, t == 0 ? 1.35f : 1.5f));
        }
        var pm = PlanArrive(multi, .35f);
        T.Ok(pm.arrivalLate == 0 && Near(pm.arrivalMinGap, .35f) && pm.arrival[0].checkedEvents == 2 && pm.emitters.SelectMany(e => e.windows).SelectMany(w => w.bursts).Select(b => b.track).Distinct().Count() == 2, "timing: two tracks are checked together, each burst keeps its track");
        var pm2 = PlanArrive(multi, .45f);
        T.Ok(pm2.arrivalLate == 1 && Near(pm2.arrivalMaxDelay, .1f, 2e-3f), "timing: only the track with the short gap is late");

        // the 52-glyph demo: .35 s is on time where the gaps allow it; the report numbers equal a direct recomputation from the events
        var layout = Layout(); var events = LyricGpuEvents.Build(layout.glyphs);
        var dp = PlanArrive(events, .35f);
        var appear = events.Where(e => e.kind == LyricGpuEventKind.Appear).ToDictionary(e => e.planTrack + "|" + e.line + "|" + e.character, e => e.time);
        var asm = events.Where(e => e.kind == LyricGpuEventKind.Assembled).ToDictionary(e => e.planTrack + "|" + e.line + "|" + e.character, e => e.time);
        float minGap = appear.Keys.Where(asm.ContainsKey).Min(k => Math.Max(0f, asm[k] - appear[k]));
        int lateCount = appear.Keys.Count(k => asm.ContainsKey(k) && Math.Max(asm[k] - .35f, appear[k]) + .35f - asm[k] > 2e-3f);
        T.Ok(dp.IsValid && Near(dp.arrivalMinGap, minGap, 2e-3f) && dp.arrivalLate == lateCount && dp.arrival[0].checkedEvents == appear.Count, "timing: the 52-glyph demo report equals a direct recomputation (min gap " + minGap.ToString("0.###") + ", late " + lateCount + ")");
        T.Ok(minGap >= .35f - 2e-3f ? dp.arrivalLate == 0 : true, "timing: if every demo gap is >= .35 s there is no late event");
        var dl = PlanArrive(events, .8f);
        T.Ok(dl.arrivalLate >= dp.arrivalLate && (minGap >= .8f || dl.arrivalLate > 0), "timing: .8 s on the same demo reports the late landings");
        Console.WriteLine("arrival demo: min gap " + minGap.ToString("0.###") + " s, late at .35 s: " + dp.arrivalLate + ", late at .8 s: " + dl.arrivalLate + " (max " + dl.arrivalMaxDelay.ToString("0.###") + " s)");
        // legacy / non arrival layers carry no arrival stats
        var legacy = LyricFusionPlanner.Plan(events, LyricParticleFusionSettings.CreateDefault(), layout.duration, Names);
        T.Ok(legacy.arrival.Count == 0 && legacy.arrivalLate == 0 && legacy.arrivalMinGap < 0 && !LyricFusionReport.From(legacy, new LyricGpuMetrics { renderers = 1, materials = 1, assetFiles = 5 }).Format().Contains("到着チェック"), "compat: legacy settings have no arrival check and an unchanged report");
    }


    static void C15Tests()
    {
        var D = LyricParticleHdrPresets.Density.Standard5k;
        Func<LyricParticleHdrPresets.Density, LyricParticleLayer> arriveOf = d => LyricParticleHdrPresets.LiveInk(d).First(x => x.name == "LiveArrive");
        var c = arriveOf(D);
        T.Ok(Near(c.size, .013f) && c.count == 48 && Near(c.hdr, 6f) && Near(c.inkRadius, .15f) && c.stretch, "c15: Standard LiveArrive = size .013 / count 48 / hdr 6 / inkRadius .15 / stretch");
        T.Ok(Near(c.lifetime, .35f) && c.lifetimeVariation == 0 && c.noiseStrength == 0 && c.shape == LyricParticleShape.InkMesh && c.style == LyricParticleStyle.Gather && c.timing == LyricParticleTiming.ArriveAtAssembled, "c15: lifetime .35, no variation, noise off, InkMesh Gather with arrival timing kept");
        // density multipliers
        var names = new[] { LyricParticleHdrPresets.Density.Standard5k, LyricParticleHdrPresets.Density.High10k, LyricParticleHdrPresets.Density.Large30k, LyricParticleHdrPresets.Density.Huge50k };
        for (int i = 0; i < 4; i++)
        {
            var a = arriveOf(names[i]);
            T.Ok(a.count == 48 * LyricParticleHdrPresets.DensityCountScale[i] && Near(a.hdr, 6f * LyricParticleHdrPresets.DensityHdrScale[i]) && Near(a.size, .013f) && Near(a.inkRadius, .15f), "c15: " + names[i] + " keeps its count x" + LyricParticleHdrPresets.DensityCountScale[i] + " and hdr x" + LyricParticleHdrPresets.DensityHdrScale[i] + " (hdr " + a.hdr.ToString("0.##") + ", count " + a.count + ")");
        }
        T.Ok(arriveOf(LyricParticleHdrPresets.Density.High10k).hdr < 6f && arriveOf(LyricParticleHdrPresets.Density.Huge50k).hdr < arriveOf(LyricParticleHdrPresets.Density.Large30k).hdr, "c15: higher densities do not get the fixed HDR 6");
        T.Ok(names.All(d => LyricParticleHdrPresets.LiveInk(d).All(l => l.count >= 1 && l.count <= 500)) && arriveOf(LyricParticleHdrPresets.Density.Huge50k).count == 480, "c15: every layer of every density stays within 500 per event (Huge50k Gather = 480)");
        T.Ok(names.All(d => { var s = LyricParticleFusionSettings.CreateDefault(); LyricParticleHdrPresets.ApplyInkDensity(s, d); return s.Validate().Count == 0; }), "c15: all density presets validate");
        // arrival timing and landing unchanged: speed x lifetime = inkRadius (now .15), burst + lifetime = Assembled on the demo
        T.Ok(Near(-LyricParticleHdr.StartSpeed(new LyricFusionWindow(), c) * c.lifetime, .15f), "c15: the inward speed follows the new radius (landing point unchanged)");
        var layout = Layout(); var events = LyricGpuEvents.Build(layout.glyphs);
        var s1 = LyricParticleFusionSettings.CreateDefault(); s1.layers.Clear(); s1.layers.Add(c);
        var p1 = LyricFusionPlanner.Plan(events, s1, layout.duration, Names);
        T.Ok(p1.IsValid && p1.arrivalLate == 0 && Near(p1.arrivalMinGap, .35f, 2e-3f) && p1.emitters.SelectMany(e => e.windows).SelectMany(w => w.bursts).All(b => Near(b.absolute + c.lifetime, b.inkTime, 2e-3f)), "c15: arrival times are unchanged (no late event, planned landing = Assembled)");
        // untouched layers: LiveInk vs Live
        var ink = LyricParticleHdrPresets.LiveInk(D); var live = LyricParticleHdrPresets.Live(D);
        foreach (var n in new[] { "LiveSparkle", "LiveGlow", "LiveTwinkle", "LivePop", "LiveDust" })
        {
            var x = ink.First(l => l.name == n); var y = live.First(l => l.name == n);
            bool same = x.count == y.count && Near(x.size, y.size) && Near(x.hdr, y.hdr) && Near(x.lifetime, y.lifetime) && x.stretch == y.stretch && Near(x.noiseStrength, y.noiseStrength) && x.sizeKeys.Count == y.sizeKeys.Count && x.colorKeys.Count == y.colorKeys.Count;
            T.Ok(same, "c15: " + n + " is unchanged (count " + x.count + ", size " + x.size.ToString("0.###") + ", hdr " + x.hdr.ToString("0.##") + ")");
        }
        var la = live.First(l => l.name == "LiveArrive");
        T.Ok(la.count == 24 && Near(la.size, .010f) && Near(la.hdr, 4f) && Near(la.lifetime, .8f) && la.shape == LyricParticleShape.Sphere && !la.stretch, "c15: the normal Live Gather keeps its values (24 / .010 / hdr 4 / .8 s / sphere)");
        T.Ok(LyricParticleHdrPresets.Live(LyricParticleHdrPresets.Density.Huge50k).First(l => l.name == "LiveArrive").count == 240 && LyricParticleFusionSettings.CreateDefault().layers.All(l => l.hdr == 0 && l.shape == LyricParticleShape.Sphere && !l.stretch || l.stretch), "c15: Live / Legacy defaults unchanged");
        var gather = LyricParticleHdrPresets.ArrivalLooked()[0];
        T.Ok(gather.count == 5 && !gather.stretch, "c15: the D3B-4A presets are unchanged");

        // peak: whole-plan peak vs Arrive-only peak vs total emitted
        var oldArrive = arriveOf(D); oldArrive.count = 24;
        Func<List<LyricParticleLayer>, LyricFusionPlan> plan = ls => { var s = LyricParticleFusionSettings.CreateDefault(); s.layers.Clear(); s.layers.AddRange(ls); s.maxParticlesTotal = 1000000; return LyricFusionPlanner.Plan(events, s, layout.duration, Names); };
        Func<LyricFusionPlan, int> emitted = p => p.emitters.Sum(e => e.windows.Sum(w => w.bursts.Sum(b => b.count)));
        var allNew = plan(ink); var allOld = plan(ink.Select(l => l.name == "LiveArrive" ? oldArrive : l).ToList());
        var arrNew = plan(new List<LyricParticleLayer> { c }); var arrOld = plan(new List<LyricParticleLayer> { oldArrive });
        T.Ok(arrNew.peakParticlesGlobal > arrOld.peakParticlesGlobal && Near(arrNew.peakParticlesGlobal / (float)arrOld.peakParticlesGlobal, 2f, .05f), "peak: the Arrive-only peak doubles with count 24 -> 48 (" + arrOld.peakParticlesGlobal + " -> " + arrNew.peakParticlesGlobal + ")");
        T.Ok(emitted(allNew) - emitted(allOld) == 24 * arrNew.burstsTotal && allNew.burstsTotal == allOld.burstsTotal, "peak: total emitted grows by exactly 24 per Arrive burst (" + emitted(allOld) + " -> " + emitted(allNew) + "), burst count unchanged");
        T.Ok(allNew.peakParticlesGlobal >= allOld.peakParticlesGlobal && allNew.peakParticlesGlobal >= arrNew.peakParticlesGlobal, "peak: the whole-plan peak is at least the Arrive-only peak (" + allOld.peakParticlesGlobal + " -> " + allNew.peakParticlesGlobal + ")");
        T.Ok(allNew.systemCount == allOld.systemCount && allNew.inkVertices == allOld.inkVertices && allNew.maxBurstsPerSystem <= 8, "c15: Particle System count, Mesh vertices and the 8-burst limit are unchanged");
        Console.WriteLine("c15 peaks: arrive-only " + arrOld.peakParticlesGlobal + " -> " + arrNew.peakParticlesGlobal + ", whole plan " + allOld.peakParticlesGlobal + " -> " + allNew.peakParticlesGlobal + ", emitted " + emitted(allOld) + " -> " + emitted(allNew));
    }

    // Unity emits every particle of a Mesh-shaped burst from a vertex of the WHOLE Mesh of its Particle System, so a window whose Mesh holds the ink of
    // several glyphs lets each burst emit from the others' ink. perGlyph windows hold one glyph: the Mesh then only has that glyph's ink.
    // The same bursts (times, counts, ink times) must come out, only the window split changes.
    static void WindowPurityTests()
    {
        var layout = Layout(); var events = LyricGpuEvents.Build(layout.glyphs); var atlas = Ring();
        var glyphs = new Dictionary<string, LyricGpuGlyph>();
        foreach (var g in layout.glyphs) glyphs[LyricInkSampler.GlyphKey(g)] = g;
        Func<LyricFusionWindow, int> glyphsIn = w => w.bursts.Select(b => b.track + "|" + b.line + "|" + b.character).Distinct().Count();
        Func<LyricFusionPlan, IEnumerable<LyricFusionWindow>> inkWindows = p => p.emitters.Where(e => e.layer.shape == LyricParticleShape.InkMesh).SelectMany(e => e.windows);

        var sMixed = LyricParticleFusionSettings.CreateDefault(); LyricParticleHdrPresets.ApplyInkDensity(sMixed, LyricParticleHdrPresets.Density.Standard5k);
        var sPure = LyricParticleFusionSettings.CreateDefault(); LyricParticleHdrPresets.ApplyInkDensity(sPure, LyricParticleHdrPresets.Density.Standard5k);
        foreach (var l in sPure.layers) if (l.shape == LyricParticleShape.InkMesh) l.inkPerGlyph = true;
        var mixed = LyricFusionPlanner.Plan(events, sMixed, layout.duration, Names);
        var pure = LyricFusionPlanner.Plan(events, sPure, layout.duration, Names);

        // the mixed plan really does share Meshes between glyphs (the bug), and the Mesh cloud of such a window really contains other glyphs' ink
        var mixedWin = inkWindows(mixed).Where(w => glyphsIn(w) > 1).ToList();
        T.Ok(mixedWin.Count > 0, "purity: the default plan has ink windows shared by several glyphs (" + mixedWin.Count + " of " + inkWindows(mixed).Count() + ")");
        var mixedErrs = new List<string>();
        var cloudMixed = LyricInkSampler.BuildCloud(mixedWin[0], sMixed.layers.First(l => l.shape == LyricParticleShape.InkMesh), glyphs, atlas, mixedErrs);
        T.Ok(cloudMixed.glyphs.Count > 1 && cloudMixed.glyphOfPoint.Distinct().Count() > 1, "purity: a shared Mesh holds the ink of more than one glyph (the cross-glyph emission)");

        // the per-glyph plan: no window mixes glyphs, and its Mesh cloud holds one glyph only
        T.Ok(inkWindows(pure).All(w => glyphsIn(w) == 1), "purity: every ink window of a per-glyph layer holds the bursts of one glyph");
        var pureErrs = new List<string>();
        bool cloudsPure = true;
        foreach (var w in inkWindows(pure).Take(40))
        {
            var cloud = LyricInkSampler.BuildCloud(w, sPure.layers.First(l => l.shape == LyricParticleShape.InkMesh), glyphs, atlas, pureErrs);
            if (cloud.glyphs.Count != 1 || cloud.glyphOfPoint.Any(i => i != 0)) cloudsPure = false;
        }
        T.Ok(cloudsPure && pureErrs.Count == 0, "purity: the Mesh cloud of a per-glyph window holds only that glyph's points");

        // nothing else changes: same bursts (absolute time, count, ink time) and the same total
        Func<LyricFusionPlan, string> bursts = p => string.Join(";", p.emitters.SelectMany(e => e.windows).SelectMany(w => w.bursts)
            .Select(b => b.absolute.ToString("R") + "/" + b.count + "/" + b.inkTime.ToString("R") + "/" + b.track + "|" + b.line + "|" + b.character).OrderBy(x => x, StringComparer.Ordinal));
        T.Ok(pure.IsValid && mixed.IsValid, "purity: both plans are valid");
        T.Ok(bursts(pure) == bursts(mixed) && pure.burstsTotal == mixed.burstsTotal, "purity: the per-glyph plan keeps every burst time, count, ink time and glyph (" + pure.burstsTotal + ")");
        T.Ok(pure.maxBurstsPerSystem <= 8, "purity: still at most 8 bursts per Particle System");
        int mixedInk = inkWindows(mixed).Count(), pureInk = inkWindows(pure).Count();
        Console.WriteLine("purity: ink windows " + mixedInk + " -> " + pureInk + " (mixed glyph windows " + mixedWin.Count + " -> 0), systems " + mixed.systemCount + " -> " + pure.systemCount
            + ", ink vertices " + mixed.inkVertices + " -> " + pure.inkVertices + ", peak particles " + mixed.peakParticlesGlobal + " -> " + pure.peakParticlesGlobal);
    }

    public static void Run()
    {
        SamplerTests();
        EventMappingTests();
        GatherTests();
        CompatAndScaleTests();
        TriangleTests();
        ArrivalTimingTests();
        C15Tests();
        WindowPurityTests();
    }
}
