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

    public static void Run()
    {
        OutputTests();
        ArrivalTests();
        PositionTests();
        BurstTests();
        LimitAndBudgetTests();
        CompatTests();
    }
}
