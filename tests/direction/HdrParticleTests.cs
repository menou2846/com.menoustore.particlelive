using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LyricParticleLive;
using UnityEngine;

// D3B-4A HDR light particles: HDR output math, arrival / burst timing against the lyric events, spawn position, burst cap, budget and
// compatibility with the previous (B2 / B3B) output. Unity rendering (Bloom, the shader itself) is NOT covered: no Unity in this environment.
static class HdrParticleTests
{
    const string Pkg = "../../packages/com.menoustore.lyricparticlelive/";
    static readonly string[] Names = { "Original_EN", "Translation_JA" };

    static LyricGpuEvent Ev(LyricGpuEventKind kind, int track, int line, int ch, float time, float x = 0, float y = 0, float z = 0)
    {
        return new LyricGpuEvent { kind = kind, planTrack = track, line = line, character = ch, time = time, position = new Vector3(x, y, z), glyph = -1 };
    }

    // One glyph: appears far behind at t, assembled at t + enter on the real spot.
    static void Glyph(List<LyricGpuEvent> l, int line, int ch, float appear, float enter, float x, float scatter = -1)
    {
        l.Add(Ev(LyricGpuEventKind.Appear, 0, line, ch, appear, x, 0, 3));
        l.Add(Ev(LyricGpuEventKind.Assembled, 0, line, ch, appear + enter, x, 0, 0));
        if (scatter >= 0) l.Add(Ev(LyricGpuEventKind.ScatterStart, 0, line, ch, scatter, x, 0, 0));
    }

    static LyricParticleFusionSettings Settings(params LyricParticleLayer[] layers)
    {
        var s = LyricParticleFusionSettings.CreateDefault();
        s.layers.Clear(); s.layers.AddRange(layers);
        return s;
    }

    static bool Near(float a, float b, float tol = 1e-4f) { return Math.Abs(a - b) <= tol; }

    static void OutputTests()
    {
        var c = new Color(.5f, .8f, 1f, 1f);
        var a = LyricParticleHdr.Output(c, 2f, 0f); var b = LyricParticleHdr.Output(c, 8f, 0f);
        T.Ok(b.g > 1f && b.b > 1f, "hdr: the centre pixel exceeds 1.0 (nothing clamps the light)");
        T.Ok(Near(b.r / a.r, 4f) && Near(b.g / a.g, 4f) && Near(b.b / a.b, 4f), "hdr: changing the intensity scales the real RGB output linearly");
        T.Ok(LyricParticleHdr.Output(c, 8f, .5f).g < b.g && LyricParticleHdr.Output(c, 8f, .5f).g > 0, "hdr: the light falls off from the centre");
        float prev = float.MaxValue; bool mono = true;
        for (int i = 0; i <= 20; i++) { float p = LyricParticleHdr.Profile(i / 20f); if (p > prev + 1e-6f) mono = false; prev = p; }
        T.Ok(mono && LyricParticleHdr.Profile(1f) == 0 && LyricParticleHdr.Profile(1.5f) == 0, "hdr: soft centre, exactly transparent edge (no black quad)");
        T.Ok(LyricParticleHdr.Profile(0) > 2f * LyricParticleHdr.Profile(.5f), "hdr: a hot core over a wide halo");
        var faded = LyricParticleHdr.Output(new Color(.5f, .8f, 1f, 0f), 8f, 0f);
        T.Ok(faded.r == 0 && faded.g == 0 && faded.b == 0, "hdr: vertex alpha 0 adds exactly black (the fade-out leaves no quad)");

        // StartColor: the old formula is untouched; the HDR path does not multiply (the factor is the material's)
        var layer = new LyricParticleLayer { color = new Color(.4f, .6f, 1f, .9f), brightness = 2f };
        var legacy = LyricParticleHdr.StartColor(layer, false);
        T.Ok(Near(legacy.r, .8f) && Near(legacy.g, 1f) && Near(legacy.b, 1f) && Near(legacy.a, .9f), "compat: legacy startColor is the B2 clamped formula");
        var hdrColor = LyricParticleHdr.StartColor(layer, true);
        T.Ok(Near(hdrColor.r, .4f) && Near(hdrColor.g, .6f) && Near(hdrColor.b, 1f), "hdr: startColor keeps the hue only");

        // material keys: one per distinct intensity, legacy shared
        T.Ok(LyricParticleHdr.MaterialKey(0) == LyricParticleHdr.LegacyKey && LyricParticleHdr.MaterialKey(3.5f) == "hdr350" && Near(LyricParticleHdr.IntensityOfKey("hdr350"), 3.5f) && LyricParticleHdr.IntensityOfKey("legacy") == 0, "hdr: material key round trip");

        // shader source: the HDR factor is applied after the vertex colour with no clamp on the colour; additive, no depth write, procedural round sprite
        string sh = File.ReadAllText(Pkg + "Shaders/ParticleHdr.shader");
        T.Ok(sh.Contains("Shader \"" + LyricParticleHdr.ShaderName + "\"") && sh.Contains("Blend One One") && sh.Contains("ZWrite Off"), "hdr shader: named, additive, no depth write");
        T.Ok(sh.Contains("col.rgb = i.color.rgb * (_HdrIntensity * profile(r) * i.color.a);") && !sh.Contains("saturate(col") && !sh.Contains("clamp(col") && !sh.Contains("fixed4"), "hdr shader: the light is not clamped (half precision, no saturate on the colour)");
        T.Ok(sh.Contains("return 0.55 * m2 + 1.6 * m3 * m3;") && sh.Contains("UNITY_VERTEX_OUTPUT_STEREO") && !sh.Contains("_MainTex"), "hdr shader: the CPU reference profile, stereo instancing, no texture (so no square)");
        string ex = File.ReadAllText(Pkg + "Editor/LyricParticleFusionExporter.cs");
        T.Ok(ex.Contains("LyricParticleHdr.StartColor(layer, hdrPath)") && ex.Contains("SetFloat(\"_HdrIntensity\"") && !ex.Contains("float b = layer.brightness"), "hdr exporter: startColor / material come from the shared HDR functions, the old Clamp01 line is gone");
        T.Ok(File.Exists(Pkg + "Shaders/ParticleHdr.shader.meta") && File.Exists(Pkg + "Editor/LyricParticleHdr.cs.meta"), "hdr: .meta files are present");
        // window intensity: layer hdr x accent boost; legacy layer stays 0
        var bursts = new List<LyricFusionBurst> { new LyricFusionBurst { absolute = 5f } };
        var accents = new List<LyricParticleAccent> { new LyricParticleAccent { start = 4, end = 6, hdrBoost = 2f, layer = "L" } };
        T.Ok(Near(LyricParticleHdr.WindowIntensity(new LyricParticleLayer { name = "L", hdr = 3f }, accents, bursts), 6f) && LyricParticleHdr.WindowIntensity(new LyricParticleLayer { name = "L", hdr = 0 }, accents, bursts) == 0
            && Near(LyricParticleHdr.WindowIntensity(new LyricParticleLayer { name = "Other", hdr = 3f }, accents, bursts), 3f), "hdr: accent boost multiplies the intensity of the named layer only");
    }

    static void ArrivalTests()
    {
        // two glyphs 0.2 m apart, appear 1.0 / 1.1, enter 0.5 s each -> assembled 1.5 / 1.6, lifetime 0.4
        var ev = new List<LyricGpuEvent>(); Glyph(ev, 0, 0, 1.0f, .5f, 0f); Glyph(ev, 0, 1, 1.1f, .5f, .2f);
        var arrive = LyricParticleHdrPresets.Arrival()[0]; arrive.lifetime = .4f; arrive.maxSpan = 0;
        var plan = LyricFusionPlanner.Plan(ev, Settings(arrive), 10f, Names);
        T.Ok(plan.IsValid && plan.burstsTotal == 2, "arrival: plans one burst per glyph");
        var bs = plan.emitters.SelectMany(e => e.windows).SelectMany(w => w.bursts).OrderBy(b => b.absolute).ToList();
        T.Ok(Near(bs[0].absolute + arrive.lifetime, 1.5f) && Near(bs[1].absolute + arrive.lifetime, 1.6f), "arrival: the particles end exactly at each glyph's Assembled time");
        T.Ok(bs.All(b => b.position.z == 0), "arrival: the burst is anchored on the assembled glyph, not on the displaced Appear position");
        // lifetime longer than the entrance: never before the Appear event
        arrive.lifetime = 1.5f;
        plan = LyricFusionPlanner.Plan(ev, Settings(arrive), 10f, Names);
        bs = plan.emitters.SelectMany(e => e.windows).SelectMany(w => w.bursts).OrderBy(b => b.absolute).ToList();
        T.Ok(Near(bs[0].absolute, 1.0f) && Near(bs[1].absolute, 1.1f), "arrival: never earlier than the Appear event");
        // a glyph without Assembled keeps the trigger time
        var lonely = new List<LyricGpuEvent> { Ev(LyricGpuEventKind.Appear, 0, 0, 0, 2f) };
        arrive.lifetime = .4f;
        plan = LyricFusionPlanner.Plan(lonely, Settings(arrive), 10f, Names);
        T.Ok(plan.burstsTotal == 1 && Near(plan.emitters[0].windows[0].bursts[0].absolute, 2f), "arrival: without an Assembled event the trigger time is kept");

        // the Particle System of an arrival window starts inward and reaches the centre in exactly its lifetime
        var win = new LyricFusionWindow { halfExtent = new Vector3(.2f, .3f, .1f) };
        arrive.lifetime = .5f;
        var scale = LyricParticleHdr.WindowScale(win, arrive);
        T.Ok(scale.x == scale.y && scale.y == scale.z && Near(scale.x, .3f), "arrival: the window is a sphere so the inward velocity points at the centre");
        T.Ok(Near(-LyricParticleHdr.StartSpeed(win, arrive) * arrive.lifetime, scale.x), "arrival: speed x lifetime = shell radius (arrives at the centre when the particle dies)");
        var plain = new LyricParticleLayer { style = LyricParticleStyle.Gather, speed = .35f };
        T.Ok(Near(LyricParticleHdr.StartSpeed(win, plain), -.35f) && LyricParticleHdr.WindowScale(win, plain).y == .3f && LyricParticleHdr.StartSpeed(win, new LyricParticleLayer { style = LyricParticleStyle.Sparks, speed = .9f }) == .9f, "compat: other layers keep their speed and region");
    }

    static void PositionTests()
    {
        // 24 glyphs in a row, 0.1 m apart (2.3 m long): without maxSpan a PerTrack window spans up to 8 glyphs (0.7 m); with maxSpan .25 it must stay near
        var ev = new List<LyricGpuEvent>();
        for (int i = 0; i < 24; i++) Glyph(ev, 0, i, 1f + i * .05f, .3f, i * .1f);
        var loose = LyricParticleHdrPresets.Arrival()[0]; loose.maxSpan = 0;
        var tight = LyricParticleHdrPresets.Arrival()[0]; tight.maxSpan = .25f;
        var pLoose = LyricFusionPlanner.Plan(ev, Settings(loose), 20f, Names);
        var pTight = LyricFusionPlanner.Plan(ev, Settings(tight), 20f, Names);
        Func<LyricFusionPlan, float> widest = p => p.emitters.SelectMany(e => e.windows).Max(ww => ww.bursts.Max(b => b.position.x) - ww.bursts.Min(b => b.position.x));
        T.Ok(widest(pLoose) > .6f, "position: without Max Span a window spans several glyphs (the B2 behaviour)");
        T.Ok(widest(pTight) <= .25f + 1e-4f, "position: Max Span keeps every window's bursts within its span");
        T.Ok(pTight.burstsTotal == pLoose.burstsTotal && pTight.burstsTotal == 24 && pTight.maxBurstsPerSystem <= LyricFusionLimits.MaxBurstsPerSystem, "position: no burst is lost by the spatial split");
        T.Ok(pTight.emitters.SelectMany(e => e.windows).All(w => w.bursts.Count <= 3), "position: 0.1 m glyphs under a 0.25 m span give at most 3 glyphs per window");
        // every glyph's burst lies inside its window region
        T.Ok(pTight.emitters.SelectMany(e => e.windows).All(w => w.bursts.All(b => Math.Abs(b.position.x - w.center.x) <= w.halfExtent.x + 1e-4f)), "position: each burst lies inside its window's region");
        T.Ok(pTight.systemCount > pLoose.systemCount && pTight.systemCount <= 24, "position: the extra windows are bounded by the burst count (never one system per glyph beyond that)");
        // the spatial split never exceeds the 8-burst cap and is time ordered
        var single = LyricParticleHdrPresets.Arrival()[0]; single.maxSpan = .0001f;
        var pSingle = LyricFusionPlanner.Plan(ev, Settings(single), 20f, Names);
        T.Ok(pSingle.IsValid && pSingle.systemCount == 24 && pSingle.emitters.SelectMany(e => e.windows).All(w => w.bursts.Count == 1), "position: the tightest span is one glyph per window");
    }

    static void BurstTests()
    {
        var ev = new List<LyricGpuEvent>();
        for (int i = 0; i < 6; i++) Glyph(ev, 0, i, 1f + i * .1f, .4f, i * .1f, 6f);
        ev.Add(Ev(LyricGpuEventKind.RebuildEnd, 0, 0, 0, 9f));
        var plan = LyricFusionPlanner.Plan(ev, Settings(LyricParticleHdrPresets.Burst().ToArray()), 20f, Names);
        T.Ok(plan.IsValid && plan.emitters.Count == 3, "burst: sparkle, glow and rebuild pop plan as three emitters");
        var sparkle = plan.emitters.First(e => e.layer.name == "HdrSparkle");
        T.Ok(sparkle.windows.SelectMany(w => w.bursts).All(b => Near(b.absolute, 6f)), "burst: the sparkle fires exactly at the ScatterStart time");
        T.Ok(plan.emitters.First(e => e.layer.name == "HdrRebuildPop").windows[0].bursts.Count == 1 && Near(plan.emitters.First(e => e.layer.name == "HdrRebuildPop").windows[0].bursts[0].absolute, 9f), "burst: the pop fires at RebuildEnd");
        var glow = plan.emitters.First(e => e.layer.name == "HdrGlow");
        T.Ok(glow.layer.size > sparkle.layer.size * 3 && glow.layer.lifetime > sparkle.layer.lifetime, "burst: small sparkles plus larger, longer glow particles");
        T.Ok(sparkle.layer.stretch && sparkle.layer.drift.sqrMagnitude > 0 && sparkle.layer.speed > 0, "burst: directional (stretched, with drift)");
        // the particles outlive the scatter (afterglow) but the window is closed again
        T.Ok(glow.windows.All(w => w.end >= 6f + glow.layer.lifetime && w.end <= 6f + glow.layer.lifetime + .06f), "burst: the window stays on for the whole afterglow, then switches off");
        // time sync: burst time inside a window + window start == the event time
        T.Ok(plan.emitters.SelectMany(e => e.windows.SelectMany(w => w.bursts.Select(b => Math.Abs(w.start + b.time - b.absolute)))).All(d => d < 1e-4f), "sync: window start + burst time equals the event time");
        T.Ok(Near(LyricFusionPlanner.StateAt(sparkle.windows[0], 6f).systemTime, 6f - sparkle.windows[0].start), "sync: the scrub state of a window is the time since its start");
    }

    static void LimitAndBudgetTests()
    {
        // 80 simultaneous scatter events on one track: every window respects the 8-burst cap
        var ev = new List<LyricGpuEvent>();
        for (int i = 0; i < 80; i++) Glyph(ev, 0, i / 20, i, 1f + i * .01f, i * .05f, 4f + i * .01f);
        var settings = Settings(LyricParticleHdrPresets.Layers(LyricParticleHdrDemo.Both).ToArray());
        var full = LyricFusionPlanner.Plan(ev, settings, 20f, Names);
        T.Ok(full.IsValid && full.maxBurstsPerSystem <= 8 && LyricFusionPlanner.FindBurstLimitViolation(full) == null, "limit: no HDR system carries more than 8 bursts");
        T.Ok(full.burstsTotal == full.eventsMatched - full.eventsOmitted, "limit: no event is lost");
        Func<LyricParticleHdrDemo, LyricFusionPlan> plan = d =>
        {
            var s = Settings(LyricParticleHdrPresets.Layers(d).ToArray());
            return LyricFusionPlanner.Plan(ev, s, 20f, Names);
        };
        T.Ok(plan(LyricParticleHdrDemo.None).systemCount == 0 && plan(LyricParticleHdrDemo.None).IsValid, "demo: the no-particle variant plans nothing");
        var g = plan(LyricParticleHdrDemo.Gather); var b = plan(LyricParticleHdrDemo.Burst); var both = plan(LyricParticleHdrDemo.Both);
        T.Ok(g.systemCount > 0 && b.systemCount > 0 && both.systemCount == g.systemCount + b.systemCount && both.burstsTotal == g.burstsTotal + b.burstsTotal, "demo: arrival + burst is exactly the sum of the two");
        // Balanced / Light still apply to HDR layers, and the Forecast/plan report systems, bursts, peak
        var balanced = settings.Clone(); LyricParticleBudgets.Apply(balanced, LyricParticleBudgetPreset.Balanced);
        var light = settings.Clone(); LyricParticleBudgets.Apply(light, LyricParticleBudgetPreset.Light);
        var pb = LyricFusionPlanner.Plan(ev, balanced, 20f, Names); var pl = LyricFusionPlanner.Plan(ev, light, 20f, Names);
        T.Ok(pb.burstsTotal < full.burstsTotal && pl.burstsTotal < pb.burstsTotal && pl.systemCount <= pb.systemCount && pb.systemCount <= full.systemCount, "budget: Full > Balanced > Light in bursts, never more systems");
        T.Ok(full.peakParticlesGlobal > 0 && full.peakParticlesGlobal <= settings.maxParticlesTotal && full.systemCount == full.emitters.Sum(e => e.windows.Count), "budget: systems / bursts / peak particles are measured by the plan");
        T.Ok(full.particleMaterials == 4 && full.hdrSystems == full.systemCount, "budget: one material per distinct intensity (3.5 / 6 / 5 / 3), all systems HDR");
        // accent: an HDR boost range adds a material, outside the range nothing changes
        var accented = settings.Clone(); accented.accents.Add(new LyricParticleAccent { start = 4f, end = 4.2f, hdrBoost = 2f, layer = "HdrSparkle" });
        var pa = LyricFusionPlanner.Plan(ev, accented, 20f, Names);
        T.Ok(pa.IsValid && pa.particleMaterials > full.particleMaterials && pa.burstsTotal == full.burstsTotal, "budget: an accent boost adds materials, not bursts");
        // report
        var gpu = new LyricGpuMetrics { renderers = 1, materials = 1, animationBindings = 2, animationKeyframes = 4, assetFiles = 5 };
        var rep = LyricFusionReport.From(full, gpu);
        T.Ok(rep.materials == 1 + full.particleMaterials && rep.assetFiles == 5 + 2 + full.particleMaterials && rep.hdrSystems == full.hdrSystems && rep.gpuRenderers == 1 && rep.rendererTotal == 1 + full.systemCount, "report: GPU text stays 1 Renderer; particle Renderers, materials and HDR systems are counted");
        T.Ok(rep.Format().Contains("HDR粒子シェーダーを使うParticle System\t" + full.hdrSystems), "report: the HDR system count is printed");
        var manifest = LyricFusionManifest.From(full);
        T.Ok(manifest.emitters.SelectMany(e => e.windows).All(w => w.hdrIntensity > 0), "manifest: carries the HDR intensity");
        // validation
        var bad = Settings(new LyricParticleLayer { hdr = 99f }); T.Ok(bad.Validate().Count == 1, "validate: hdr above the maximum is refused");
        bad = Settings(new LyricParticleLayer { maxSpan = -1f }); T.Ok(bad.Validate().Count == 1, "validate: negative Max Span is refused");
        bad = Settings(new LyricParticleLayer()); bad.accents.Add(new LyricParticleAccent { start = 0, end = 1, hdrBoost = .5f }); T.Ok(bad.Validate().Count == 1, "validate: hdrBoost below 1 is refused");
        T.Ok(settings.Validate().Count == 0 && LyricParticleHdrPresets.Layers(LyricParticleHdrDemo.Both).All(l => l.hdr > 1f && l.hdr <= LyricParticleHdr.MaxIntensity), "validate: the HDR presets are valid and brighter than 1");
    }

    static void CompatTests()
    {
        // the default (B2) settings use no HDR: a legacy window, one shared material, the same positions / timing / speed as before
        var s = LyricParticleFusionSettings.CreateDefault();
        T.Ok(s.layers.All(l => l.hdr == 0 && l.timing == LyricParticleTiming.Event && l.maxSpan == 0 && l.drift.sqrMagnitude == 0), "compat: default layers keep hdr 0 / Event timing / no span / no drift");
        var ev = new List<LyricGpuEvent>();
        for (int i = 0; i < 20; i++) Glyph(ev, 0, i / 5, i, 1f + i * .07f, i * .1f, 5f + i * .02f);
        ev.Add(Ev(LyricGpuEventKind.RebuildStart, 0, 0, 0, 7f)); ev.Add(Ev(LyricGpuEventKind.RebuildEnd, 0, 0, 0, 7.5f));
        var plan = LyricFusionPlanner.Plan(ev, s, 20f, Names);
        T.Ok(plan.IsValid && plan.particleMaterials == 1 && plan.hdrSystems == 0 && plan.emitters.SelectMany(e => e.windows).All(w => w.hdrIntensity == 0 && w.MaterialKey == LyricParticleHdr.LegacyKey), "compat: legacy output uses exactly one legacy material and no HDR system");
        var gpu = new LyricGpuMetrics { renderers = 1, materials = 1, animationBindings = 2, animationKeyframes = 4, assetFiles = 5 };
        var rep = LyricFusionReport.From(plan, gpu);
        T.Ok(rep.materials == 2 && rep.assetFiles == 5 + 3, "compat: legacy report numbers (material +1, texture + material + manifest) are unchanged");
        foreach (var e in plan.emitters)
            foreach (var w in e.windows)
            {
                T.Ok(LyricParticleHdr.WindowScale(w, e.layer).Equals(w.halfExtent) || (LyricParticleHdr.WindowScale(w, e.layer).x == w.halfExtent.x && LyricParticleHdr.WindowScale(w, e.layer).y == w.halfExtent.y && LyricParticleHdr.WindowScale(w, e.layer).z == w.halfExtent.z), "compat: legacy region scale is the window's own");
                break;
            }
        // bursts of a legacy layer are exactly the event times (no shift)
        T.Ok(plan.emitters.Where(e => e.layer.name == "ScatterSparks").SelectMany(e => e.windows).SelectMany(w => w.bursts).All(b => b.absolute >= 5f && b.absolute <= 5.4f), "compat: legacy bursts stay on the event times");
        // the exporter still produces the GPU output through the unchanged exporter and keeps the legacy material name / path
        string ex = File.ReadAllText(Pkg + "Editor/LyricParticleFusionExporter.cs");
        T.Ok(ex.Contains("LyricGpuExporter.Export(performance, baseFolder, gpuOptions)") && ex.Contains("\"/ParticleFusion.mat\"") && ex.Contains("\"/ParticleDot.png\"") && ex.Contains("\"/ParticleFusionManifest.json\""), "compat: GPU exporter call and legacy asset names unchanged");
        // no runtime script, no new Renderer for the lyric
        T.Ok(!File.ReadAllText(Pkg + "Editor/LyricParticleHdr.cs").Contains("MonoBehaviour") && !ex.Contains("AddComponent<MonoBehaviour") && !ex.Contains("Udon"), "compat: no runtime script or Udon");
        // protected files: the lyric shader and storage format are not touched by this phase (checked by name only; git diff is the real check)
        T.Ok(!File.ReadAllText(Pkg + "Shaders/ParticleHdr.shader").Contains("_SongTime"), "compat: the particle shader has no _SongTime / Animator coupling");
    }


    // ---- D3B-4A.2 --------------------------------------------------------------------------------------------------------------------

    static void CurveTests()
    {
        Func<LyricParticleLayer, List<LyricParticleKey>> size = l => { bool sm; return LyricParticleHdr.ResolveSize(l, out sm); };
        // D3B-4A.1 arrival curves are the default of an arrival Gather (and only of it)
        var arrive = new LyricParticleLayer { style = LyricParticleStyle.Gather, timing = LyricParticleTiming.ArriveAtAssembled };
        var a = LyricParticleHdr.ResolveAlpha(arrive);
        T.Ok(a.Count == 5 && Near(LyricParticleHdr.EvalKeys(a, 0), 0) && Near(LyricParticleHdr.EvalKeys(a, .25f), .4f) && Near(LyricParticleHdr.EvalKeys(a, .8f), 1) && Near(LyricParticleHdr.EvalKeys(a, .96f), 1) && Near(LyricParticleHdr.EvalKeys(a, 1), 0), "curve: arrival Gather alpha is the D3B-4A.1 curve (0, .4@25%, 1@80..96%, 0)");
        var sz = size(arrive);
        T.Ok(Near(LyricParticleHdr.EvalKeys(sz, 0), .7f) && Near(LyricParticleHdr.EvalKeys(sz, 1), 1f) && Near(LyricParticleHdr.EvalKeys(sz, .5f), .85f), "curve: arrival Gather size grows 0.7 -> 1.0 (no shrink before landing)");
        var legacyGather = new LyricParticleLayer { style = LyricParticleStyle.Gather };
        T.Ok(Near(LyricParticleHdr.EvalKeys(size(legacyGather), 1), .2f) && Near(LyricParticleHdr.EvalKeys(LyricParticleHdr.ResolveAlpha(legacyGather), .15f), 1) && Near(LyricParticleHdr.EvalKeys(LyricParticleHdr.ResolveAlpha(legacyGather), 1), 0), "compat: a non-arrival Gather keeps the B2 curves");
        T.Ok(size(new LyricParticleLayer { style = LyricParticleStyle.Dust }) == null && size(new LyricParticleLayer { style = LyricParticleStyle.Sparks }).Count == 2, "compat: Dust has no size module; Sparks keep 1 -> 0.2");
        bool smooth; LyricParticleHdr.ResolveSize(new LyricParticleLayer { style = LyricParticleStyle.Flash }, out smooth);
        T.Ok(smooth, "compat: the Flash curve keeps its flat tangents");
        // own keys win and interpolate / hold ends
        var own = new LyricParticleLayer { style = LyricParticleStyle.Dust };
        own.sizeKeys.Add(new LyricParticleKey(.2f, .5f)); own.sizeKeys.Add(new LyricParticleKey(.6f, 1f)); own.sizeKeys.Add(new LyricParticleKey(1, 0));
        T.Ok(Near(LyricParticleHdr.EvalKeys(own.sizeKeys, 0), .5f) && Near(LyricParticleHdr.EvalKeys(own.sizeKeys, .4f), .75f) && Near(LyricParticleHdr.EvalKeys(own.sizeKeys, 1), 0) && size(own).Count == 3, "curve: own size keys interpolate linearly and hold the end values");
        var g = new LyricParticleLayer { colorKeys = { new LyricParticleColorKey(0, new Color(1, 0, 0, 1)), new LyricParticleColorKey(1, new Color(0, 0, 1, 1)) } };
        var mid = LyricParticleHdr.EvalColor(g.colorKeys, .5f);
        T.Ok(Near(mid.r, .5f) && Near(mid.b, .5f) && LyricParticleHdr.EvalColor(g.colorKeys, 0).r == 1 && LyricParticleHdr.EvalColor(g.colorKeys, 1).b == 1, "gradient: colour keys interpolate and hit the end points");
        T.Ok(LyricParticleHdr.ResolveColor(new LyricParticleLayer()).Count == 2 && LyricParticleHdr.EvalColor(LyricParticleHdr.ResolveColor(new LyricParticleLayer()), .3f).g == 1, "compat: no colour keys = constant white");

        // colour curve x HDR: the material factor multiplies the (gradient x alpha) vertex colour; the end of life is black, the middle exceeds 1
        foreach (var l in new[] { LyricParticleHdrPresets.Live(LyricParticleHdrPresets.Density.Standard5k)[0], LyricParticleHdrPresets.Live(LyricParticleHdrPresets.Density.Standard5k)[2] })
        {
            var end = LyricParticleHdr.Output(LyricParticleHdr.LifeColor(l, true, 1f), l.hdr, 0f);
            var start = LyricParticleHdr.Output(LyricParticleHdr.LifeColor(l, true, 0f), l.hdr, 0f);
            var peak = LyricParticleHdr.Output(LyricParticleHdr.LifeColor(l, true, .9f > .5f && l.style == LyricParticleStyle.Gather ? .9f : .12f), l.hdr, 0f);
            T.Ok(end.r == 0 && end.g == 0 && end.b == 0 && start.r == 0 && Math.Max(peak.r, Math.Max(peak.g, peak.b)) > 1f, "gradient x hdr: " + l.name + " starts and ends black and is HDR (> 1) at its brightest");
        }
        var more = LyricParticleHdr.Output(LyricParticleHdr.LifeColor(LyricParticleHdrPresets.Live(LyricParticleHdrPresets.Density.Standard5k)[0], true, .9f), 8f, 0f);
        var less = LyricParticleHdr.Output(LyricParticleHdr.LifeColor(LyricParticleHdrPresets.Live(LyricParticleHdrPresets.Density.Standard5k)[0], true, .9f), 2f, 0f);
        T.Ok(Near(more.g / less.g, 4f), "gradient x hdr: the intensity still scales the RGB of a gradient-tinted particle");
        // Gather: pale at birth, brightest hue at landing; Burst: white -> cyan/violet -> dark
        var gl = LyricParticleHdrPresets.Live(LyricParticleHdrPresets.Density.Standard5k)[0]; var bl = LyricParticleHdrPresets.Live(LyricParticleHdrPresets.Density.Standard5k)[2];
        Func<Color, float> lum = c => c.r + c.g + c.b;
        T.Ok(lum(LyricParticleHdr.EvalColor(gl.colorKeys, 1)) > lum(LyricParticleHdr.EvalColor(gl.colorKeys, 0)) && LyricParticleHdr.EvalKeys(gl.alphaKeys, .96f) == 1 && LyricParticleHdr.EvalKeys(gl.alphaKeys, 1) == 0, "look: Gather gets brighter toward landing and is only transparent at the very end");
        var burstMid = LyricParticleHdr.EvalColor(bl.colorKeys, .75f);
        T.Ok(lum(LyricParticleHdr.EvalColor(bl.colorKeys, 0)) == 3f && lum(LyricParticleHdr.EvalColor(bl.colorKeys, 1)) < lum(burstMid) && burstMid.b > burstMid.r, "look: Burst starts white, goes cyan / violet, ends dark");
        T.Ok(LyricParticleHdr.EvalKeys(bl.sizeKeys, 0) < .2f && LyricParticleHdr.EvalKeys(bl.sizeKeys, .12f) == 1f && LyricParticleHdr.EvalKeys(bl.sizeKeys, .6f) < 1f && LyricParticleHdr.EvalKeys(bl.sizeKeys, 1) == 0, "look: Burst is tiny, swells, thins while flying, vanishes");
        var gs = gl.sizeKeys; var du = LyricParticleHdrPresets.Live(LyricParticleHdrPresets.Density.Standard5k)[5];
        T.Ok(LyricParticleHdr.EvalKeys(gs, 0) < 1f && LyricParticleHdr.EvalKeys(gs, .9f) == 1f && LyricParticleHdr.EvalKeys(gs, .97f) == 1f && LyricParticleHdr.EvalKeys(gs, 1) < .2f, "look: Gather starts small, is full size until just before landing, then vanishes quickly");
        T.Ok(Enumerable.Range(0, 11).All(i => LyricParticleHdr.EvalKeys(du.sizeKeys, i / 10f) <= 1f) && du.sizeKeys.Count > 0 && size(du) != null && du.size <= .02f, "look: Dust stays small");
        // validation
        var s = Settings(LyricParticleHdrPresets.Live(LyricParticleHdrPresets.Density.Standard5k).ToArray());
        T.Ok(s.Validate().Count == 0, "validate: the Live presets are valid");
        Func<Action<LyricParticleLayer>, int> bad = f => { var l = LyricParticleHdrPresets.Live(LyricParticleHdrPresets.Density.Standard5k)[0]; f(l); return Settings(l).Validate().Count; };
        T.Ok(bad(l => l.noiseStrength = 3f) == 1 && bad(l => l.noiseFrequency = 0) == 1 && bad(l => l.noiseOctaves = 4) == 1 && bad(l => l.noiseFadeOut = 1.5f) == 1 && bad(l => l.noiseScroll = -1) == 1, "validate: noise settings are range checked");
        T.Ok(bad(l => l.alphaKeys.Add(new LyricParticleKey(.5f, 1))) == 1 && bad(l => l.sizeKeys[0] = new LyricParticleKey(0, -1)) == 1 && bad(l => l.colorKeys[0] = new LyricParticleColorKey(0, new Color(2, 0, 0, 1))) == 1 && bad(l => { for (int i = 0; i < 9; i++) l.sizeKeys.Add(new LyricParticleKey(1, 1)); }) >= 1, "validate: unsorted keys, negative size, RGB above 1 and more than 8 keys are refused");
        // Clone keeps independent key lists
        var cl = s.Clone(); cl.layers[0].sizeKeys.Clear();
        T.Ok(s.layers[0].sizeKeys.Count > 0 && cl.layers[0].colorKeys.Count == s.layers[0].colorKeys.Count, "settings: Clone copies the key lists");
    }

    static void NoiseAndShapeTests()
    {
        var live = LyricParticleHdrPresets.Live(LyricParticleHdrPresets.Density.Standard5k);
        var gather = live[0]; var burst = live[2];
        var nk = LyricParticleHdr.NoiseKeys(gather);
        T.Ok(Near(LyricParticleHdr.EvalKeys(nk, 0), 1) && Near(LyricParticleHdr.EvalKeys(nk, .7f), 1) && LyricParticleHdr.EvalKeys(nk, 1) == 0 && LyricParticleHdr.EvalKeys(nk, .9f) < 1, "noise: Gather noise fades to exactly 0 at the end (the final convergence is not disturbed)");
        T.Ok(LyricParticleHdr.EvalKeys(LyricParticleHdr.NoiseKeys(burst), 1) == 1 && burst.noiseStrength > gather.noiseStrength, "noise: Burst keeps its noise to the end and is stronger than Gather");
        T.Ok(gather.noiseStrength > 0 && gather.noiseStrength <= .05f && gather.noiseOctaves >= 2, "noise: Gather is weak, with a fine octave on top");
        var legacy = LyricParticleFusionSettings.CreateDefault();
        T.Ok(legacy.layers.All(l => l.noiseStrength == 0 && l.shape == LyricParticleShape.Sphere && l.sizeKeys.Count == 0 && l.alphaKeys.Count == 0 && l.colorKeys.Count == 0), "compat: default layers have no noise, Sphere shape and no custom keys");

        // arrival still converges: speed x lifetime = radius, direction inward, lands at Assembled, even with the new look
        var ev = new List<LyricGpuEvent>(); Glyph(ev, 0, 0, 1.0f, .5f, 0f);
        var plan = LyricFusionPlanner.Plan(ev, Settings(gather), 10f, Names);
        var w = plan.emitters[0].windows[0];
        var scale = LyricParticleHdr.WindowScale(w, gather);
        T.Ok(LyricParticleHdr.StartSpeed(w, gather) < 0 && Near(-LyricParticleHdr.StartSpeed(w, gather) * gather.lifetime, scale.x) && Near(w.bursts[0].absolute + gather.lifetime, Math.Max(1.5f, 1.0f + gather.lifetime)) && w.bursts[0].position.z == 0, "gather: inward speed, lands at Assembled, anchored on the glyph");

        // burst: shape and direction
        T.Ok(burst.shape == LyricParticleShape.Box && burst.style == LyricParticleStyle.Sparks && burst.stretch && burst.speed > 0, "burst: sparks leave a box over the glyph row, stretched along the velocity");
        var win = new LyricFusionWindow { halfExtent = new Vector3(.3f, .1f, .5f) };
        var bs = LyricParticleHdr.WindowScale(win, burst);
        T.Ok(bs.x == .3f && bs.y == .1f && bs.z <= .04f + 1e-6f, "burst: the Box region is thin in depth (the glyph row), not a sphere");
        T.Ok(LyricParticleHdr.StartSpeed(win, burst) == burst.speed, "burst: outward speed unchanged");
        // burst positions: a burst of a glyph is placed at the glyph, inside its window region
        var ev2 = new List<LyricGpuEvent>();
        for (int i = 0; i < 12; i++) Glyph(ev2, 0, i, 1f, .3f, i * .1f, 5f);
        var pb = LyricFusionPlanner.Plan(ev2, Settings(burst), 20f, Names);
        T.Ok(pb.IsValid && pb.burstsTotal == 12 && pb.emitters.SelectMany(e => e.windows).All(x => x.bursts.Count <= 8 && x.bursts.All(b => Math.Abs(b.position.x - x.center.x) <= x.halfExtent.x + 1e-4f && Near(b.absolute, 5f))), "burst: positions inside their window, fired at ScatterStart, no loss");
        string ex = File.ReadAllText(Pkg + "Editor/LyricParticleFusionExporter.cs");
        T.Ok(ex.Contains("LyricParticleHdr.ResolveAlpha(layer)") && ex.Contains("LyricParticleHdr.ResolveSize(layer, out smooth)") && ex.Contains("LyricParticleHdr.NoiseKeys(layer)") && !ex.Contains("bool arrive =") && ex.Contains("sphericalDirectionAmount"), "exporter: curves / noise come from the shared functions (the D3B-4A.1 patch is not implemented twice)");
    }

    static void DensityTests()
    {
        var ev = new List<LyricGpuEvent>();
        for (int i = 0; i < 40; i++) Glyph(ev, 0, i, 1f + i * .05f, .4f, i * .1f, 6f + i * .01f);
        var peaks = new int[4]; var hdr = new float[4]; var systems = new int[4]; var bursts = new int[4];
        for (int d = 0; d < 4; d++)
        {
            var s = LyricParticleFusionSettings.CreateDefault();
            LyricParticleHdrPresets.ApplyDensity(s, (LyricParticleHdrPresets.Density)d);
            var plan = LyricFusionPlanner.Plan(ev, s, 20f, Names);
            T.Ok(plan.IsValid && plan.maxBurstsPerSystem <= 8 && plan.burstsTotal == plan.eventsMatched - plan.eventsOmitted && LyricFusionPlanner.FindBurstLimitViolation(plan) == null, "density " + d + ": plans without error, <= 8 bursts per system, no lost event");
            peaks[d] = plan.peakParticlesGlobal; systems[d] = plan.systemCount; bursts[d] = plan.burstsTotal; hdr[d] = s.layers[0].hdr;
            T.Ok(s.layers.All(l => l.count >= 1 && l.count <= 500) && s.Validate().Count == 0, "density " + d + ": per-burst counts within the 500 limit, settings valid");
        }
        T.Ok(peaks[0] < peaks[1] && peaks[1] < peaks[2] && peaks[2] < peaks[3], "density: the peak particle count grows with the preset");
        T.Ok(systems[0] == systems[1] && systems[1] == systems[2] && systems[2] == systems[3] && bursts[0] == bursts[3], "density: more particles do not mean more Particle Systems or Bursts");
        T.Ok(hdr[0] > hdr[1] && hdr[1] > hdr[2] && hdr[2] > hdr[3] && Near(hdr[1] / hdr[0], .7f) && Near(hdr[2] / hdr[0], .35f) && Near(hdr[3] / hdr[0], .25f), "density: the HDR factor falls 1.0 / 0.7 / 0.35 / 0.25 against the first preset");
        // light sum: count x hdr stays in a band, so the white-out does not scale with the particle count
        var sums = Enumerable.Range(0, 4).Select(d => LyricParticleHdrPresets.Live((LyricParticleHdrPresets.Density)d)[2]).Select(l => l.count * l.hdr).ToArray();
        T.Ok(sums[3] / sums[0] <= 2.6f && sums[3] / sums[0] < 10f / 3, "density: 10x the particles gives about 2.5x the total light (count x hdr), not 10x");
        // the guide is a guide: not forced, and the 5,000 preset is the smallest limit
        var big = LyricParticleFusionSettings.CreateDefault(); LyricParticleHdrPresets.ApplyDensity(big, LyricParticleHdrPresets.Density.Huge50k);
        T.Ok(big.maxParticlesTotal >= 150000 && LyricParticleHdrPresets.DensityPeakGuide[3] == 50000 && LyricParticleHdrPresets.DensityPeakGuide[0] == 5000, "density: the limits are raised for the large presets; guide values 5k / 10k / 30k / 50k");
        // budget presets still work on top and nothing is thinned automatically by the density preset itself
        var s5 = LyricParticleFusionSettings.CreateDefault(); LyricParticleHdrPresets.ApplyDensity(s5, LyricParticleHdrPresets.Density.High10k);
        var full = LyricFusionPlanner.Plan(ev, s5, 20f, Names);
        var light = s5.Clone(); LyricParticleBudgets.Apply(light, LyricParticleBudgetPreset.Light);
        var pl = LyricFusionPlanner.Plan(ev, light, 20f, Names);
        T.Ok(full.eventsOmitted == 0 && pl.eventsOmitted > 0 && pl.burstsTotal < full.burstsTotal, "density: Full omits nothing; Light is still the user's explicit choice");
        // report / forecast numbers exist for the dense plan
        var rep = LyricFusionReport.From(full, new LyricGpuMetrics { renderers = 1, materials = 1, animationBindings = 2, animationKeyframes = 4, assetFiles = 5 });
        T.Ok(rep.gpuRenderers == 1 && rep.particleSystems == full.systemCount && rep.bursts == full.burstsTotal && rep.peakParticlesGlobal == full.peakParticlesGlobal && rep.materials == 1 + full.particleMaterials, "report: system / burst / peak / material counts stay available");
    }

    public static void Run()
    {
        OutputTests();
        ArrivalTests();
        PositionTests();
        BurstTests();
        LimitAndBudgetTests();
        CompatTests();
        CurveTests();
        NoiseAndShapeTests();
        DensityTests();
    }
}
