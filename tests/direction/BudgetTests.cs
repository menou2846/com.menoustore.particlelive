using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LyricParticleLive;
using UnityEngine;

// Phase B3B: Full / Balanced / Light output presets, deterministic event thinning, forecast, long-song planning.
// Unity-independent parts only. Nothing here measures GPU/CPU load, and Unity / VRChat behaviour is NOT covered.
static class BudgetTests
{
    static bool Near(float a, float b, float tol = 1e-4f) { return Math.Abs(a - b) <= tol * Math.Max(1, Math.Max(Math.Abs(a), Math.Abs(b))); }
    static readonly string[] Names = { "Original_EN", "Translation_JA" };

    static LyricGpuEvent Ev(LyricGpuEventKind kind, int track, int line, int ch, float time, float x = 0, float z = 0)
    {
        return new LyricGpuEvent { kind = kind, planTrack = track, line = line, character = ch, time = time, position = new Vector3(x, 0, z), glyph = -1 };
    }

    static List<LyricGpuEvent> Seq(int n, float t0, float dt, int track = 0, int line = 0, float z = 0)
    {
        var l = new List<LyricGpuEvent>();
        for (int i = 0; i < n; i++) l.Add(Ev(LyricGpuEventKind.Appear, track, line, i, t0 + i * dt, i * .1f, z));
        return l;
    }

    static List<bool> Keep(IList<LyricGpuEvent> ev, LyricLayerThinning t, IList<LyricParticleAccent> accents = null, string layer = "L")
    {
        return LyricFusionBudget.Select(ev, layer, t, accents).ToList();
    }

    static string Fingerprint(LyricFusionPlan p)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var e in p.emitters)
        {
            sb.Append(e.name + "|" + e.layer.name + "|" + e.planTrack + "|" + e.line + "|" + e.particlesPerBurst + "\n");
            foreach (var w in e.windows)
            {
                sb.Append("  " + w.systemName + "|" + Math.Round(w.start * 10000) + "|" + Math.Round(w.end * 10000) + "|" + Math.Round(w.center.x * 1000) + "," + Math.Round(w.center.y * 1000) + "," + Math.Round(w.center.z * 1000) + "|" + Math.Round(w.halfExtent.x * 1000) + "|" + w.peakParticles + "\n");
                foreach (var b in w.bursts) sb.Append("    " + Math.Round(b.time * 10000) + "|" + Math.Round(b.absolute * 10000) + "|" + b.count + "|" + b.line + "|" + b.character + "\n");
            }
        }
        sb.Append(p.eventsTotal + "|" + p.eventsMatched + "|" + p.eventsOmitted + "|" + p.eventsUsed + "|" + p.burstsTotal + "|" + p.systemCount + "|" + p.peakParticlesGlobal);
        return sb.ToString();
    }

    sealed class Demo
    {
        public List<LyricGpuEvent> events; public float duration; public LyricGpuLayoutResult layout; public LyricPerformanceExportPlan exportPlan; public LyricPerformance performance;
    }

    static Demo MakeDemo()
    {
        LyricSong en, ja;
        var d = new Demo { performance = LyricGpuDemoData.Create("Yu Gothic", out en, out ja) };
        d.exportPlan = LyricPerformanceExportPlan.Create(d.performance);
        d.layout = LyricGpuLayout.Build(d.exportPlan, new LyricNominalFonts(), new LyricGpuBuildOptions { rebuildAtFraction = LyricGpuDemoData.RebuildAtFraction, rebuildSeconds = LyricGpuDemoData.RebuildSeconds });
        d.duration = d.layout.duration; d.events = LyricGpuEvents.Build(d.layout.glyphs);
        return d;
    }

    static LyricParticleFusionSettings Preset(LyricParticleBudgetPreset p)
    {
        var s = LyricParticleFusionSettings.CreateDefault();
        LyricParticleBudgets.Apply(s, p);
        return s;
    }

    // ---- 1. Full is unchanged -----------------------------------------------------------------------------------------------------
    static void FullTests()
    {
        var d = MakeDemo();
        var plain = LyricParticleFusionSettings.CreateDefault();
        var full = LyricFusionPlanner.Plan(d.events, plain, d.duration, Names);
        T.Ok(plain.budgetPreset == LyricParticleBudgetPreset.Full && plain.thinning.Count == 0 && plain.accents.Count == 0 && plain.mergeIdleGap == 0, "budget full: a fresh settings asset is Full with no thinning, no accents, no idle merge (B2.1 equivalent)");
        T.Ok(full.IsValid && full.systemCount == 32 && full.burstsTotal == 208 && full.peakParticlesGlobal == 240 && full.maxBurstsPerSystem == 8 && full.emitters.Count == 8 && full.eventsOmitted == 0 && full.eventsMatched == 208 && full.eventsUsed == 208, "budget full: demo = 32 Particle Systems, 208 bursts, peak 240, max 8 per system, nothing omitted (B2.1 values)");
        var report = LyricFusionReport.From(full, LyricGpuMetrics.Gpu(d.layout));
        T.Ok(report.animationBindings == 34 && report.animationKeyframes == 100 && report.rendererTotal == 33 && report.maxParticlesSetOnSystems == 1040 && report.missingEvents == 0, "budget full: report numbers equal B2.1 (34 bindings, 100 keys, 33 renderers, maxParticles 1040)");
        var applied = LyricParticleFusionSettings.CreateDefault();
        LyricParticleBudgets.Apply(applied, LyricParticleBudgetPreset.Light);
        LyricParticleBudgets.Apply(applied, LyricParticleBudgetPreset.Full);
        T.Ok(Fingerprint(full) == Fingerprint(LyricFusionPlanner.Plan(d.events, applied, d.duration, Names)), "budget full: applying Light and then Full gives exactly the B2.1 plan again (events, positions, times, counts)");
        T.Ok(applied.thinning.Count == 0 && applied.mergeIdleGap == 0 && applied.grouping == LyricParticleGrouping.PerTrack && applied.budgetPreset == LyricParticleBudgetPreset.Full, "budget full: Apply(Full) clears thinning and idle merge");
        var viaCompare = LyricFusionForecaster.Compare(d.performance, plain, new LyricGpuBuildOptions { rebuildAtFraction = LyricGpuDemoData.RebuildAtFraction, rebuildSeconds = LyricGpuDemoData.RebuildSeconds })[0];
        T.Ok(viaCompare.particleSystems == 32 && viaCompare.bursts == 208 && viaCompare.eventsOmitted == 0, "budget full: the forecast of Full predicts the real plan");
        T.Ok(Program.Dump(plain.layers) == Program.Dump(LyricParticleFusionSettings.CreateDefault().layers), "budget full: presets do not change the layers themselves");
    }

    // ---- 2. deterministic thinning rules ---------------------------------------------------------------------------------------------
    static void ThinningTests()
    {
        var ev = Seq(10, 1, .1f);
        T.Ok(Keep(ev, null).All(k => k), "budget select: no thinning entry keeps everything");
        T.Ok(Keep(ev, new LyricLayerThinning { keepEvery = 1 }).All(k => k), "budget select: keepEvery 1 keeps everything");
        var k2 = Keep(ev, new LyricLayerThinning { keepEvery = 2 });
        T.Ok(k2.SequenceEqual(new[] { true, false, true, false, true, false, true, false, true, false }), "budget select: keepEvery 2 keeps indices 0,2,4... (the line's first event is always kept)");
        T.Ok(Keep(ev, new LyricLayerThinning { keepEvery = 3 }).Select((k, i) => k == (i % 3 == 0)).All(x => x), "budget select: keepEvery 3");
        T.Ok(Keep(ev, new LyricLayerThinning { keepEvery = 0 }).All(k => !k), "budget select: keepEvery 0 keeps nothing");

        // per (track, line): the counter restarts on every line and every track
        var two = Seq(5, 1, .1f, 0, 0); two.AddRange(Seq(5, 5, .1f, 0, 1)); two.AddRange(Seq(5, 1, .1f, 1, 0));
        var kt = Keep(two, new LyricLayerThinning { keepEvery = 2 });
        T.Ok(kt.Count(k => k) == 9 && kt[0] && kt[5] && kt[10], "budget select: the counter restarts for every (track, line); each line keeps its first event");

        // input order does not matter
        var shuffled = new List<LyricGpuEvent>(two); var rng = new System.Random(3);
        for (int i = shuffled.Count - 1; i > 0; i--) { int j = rng.Next(i + 1); var t = shuffled[i]; shuffled[i] = shuffled[j]; shuffled[j] = t; }
        var a = Keep(two, new LyricLayerThinning { keepEvery = 3, minSpacing = .15f, maxPerLine = 2 }); var b = Keep(shuffled, new LyricLayerThinning { keepEvery = 3, minSpacing = .15f, maxPerLine = 2 });
        Func<List<LyricGpuEvent>, List<bool>, List<string>> ids = (e, k) => e.Where((x, i) => k[i]).Select(x => x.planTrack + "|" + x.line + "|" + x.character).OrderBy(x => x, StringComparer.Ordinal).ToList();
        T.Ok(ids(two, a).SequenceEqual(ids(shuffled, b)) && ids(two, a).Count > 0, "budget select: the same events are kept whatever the input order (deterministic)");
        T.Ok(Keep(two, new LyricLayerThinning { keepEvery = 3, minSpacing = .15f, maxPerLine = 2 }).SequenceEqual(a), "budget select: repeated calls give the same result");

        // minSpacing per track
        var dense = Seq(20, 1, .05f);
        var ks = Keep(dense, new LyricLayerThinning { minSpacing = .12f });
        var keptTimes = dense.Where((e, i) => ks[i]).Select(e => e.time).ToList();
        T.Ok(keptTimes.Count < 20 && keptTimes[0] == dense[0].time && Enumerable.Range(1, keptTimes.Count - 1).All(i => keptTimes[i] - keptTimes[i - 1] >= .12f - 1e-5f), "budget select: minSpacing keeps the first and then only events at least that far apart");
        var otherTrack = Seq(20, 1, .05f, 1, 0);
        var mixed = new List<LyricGpuEvent>(dense); mixed.AddRange(otherTrack);
        var km = Keep(mixed, new LyricLayerThinning { minSpacing = .12f });
        T.Ok(km.Take(20).SequenceEqual(ks) && km.Skip(20).SequenceEqual(ks), "budget select: minSpacing works per track (English does not thin Japanese)");

        // maxPerLine: evenly spread incl. first and last
        var line = Seq(14, 1, .05f);
        var kl = Keep(line, new LyricLayerThinning { maxPerLine = 4 });
        T.Ok(kl.Count(k => k) == 4 && kl[0] && kl[13] && kl[4] && kl[9], "budget select: maxPerLine 4 of 14 keeps indices 0, 4, 9, 13 (first and last included)");
        T.Ok(Keep(line, new LyricLayerThinning { maxPerLine = 1 }).Count(k => k) == 1 && Keep(line, new LyricLayerThinning { maxPerLine = 14 }).All(k => k) && Keep(line, new LyricLayerThinning { maxPerLine = 99 }).All(k => k), "budget select: maxPerLine 1 / equal / larger than the line");

        // simultaneous events: ties are resolved by line and character, never randomly
        var sim = new List<LyricGpuEvent>(); for (int i = 0; i < 20; i++) sim.Add(Ev(LyricGpuEventKind.ScatterStart, 0, 0, i, 4, i * .05f));
        var ksim = Keep(sim, new LyricLayerThinning { maxPerLine = 4 });
        T.Ok(ksim.Count(k => k) == 4 && ksim[0] && ksim[19] && ksim.SequenceEqual(Keep(sim.AsEnumerable().Reverse().ToList(), new LyricLayerThinning { maxPerLine = 4 }).AsEnumerable().Reverse().ToList()), "budget select: 20 events at the same instant -> 4 spread over the characters, order independent");
        var ksim2 = Keep(sim, new LyricLayerThinning { keepEvery = 5 });
        T.Ok(ksim2.Count(k => k) == 4 && ksim2[0] && ksim2[5] && ksim2[10] && ksim2[15], "budget select: simultaneous events with keepEvery 5");

        // accents
        var accent = new List<LyricParticleAccent> { new LyricParticleAccent { start = 1.39f, end = 1.66f } };
        var ka = Keep(dense, new LyricLayerThinning { keepEvery = 0 }, accent);
        T.Ok(ka.Select((k, i) => k == (dense[i].time >= 1.39f && dense[i].time <= 1.66f)).All(x => x) && ka.Count(k => k) == 6, "budget accent: a silent layer is fully kept inside the accent range only");
        var kb = Keep(dense, new LyricLayerThinning { keepEvery = 4, minSpacing = 1, maxPerLine = 1 }, accent);
        T.Ok(Enumerable.Range(0, 20).Where(i => dense[i].time >= 1.39f && dense[i].time <= 1.66f).All(i => kb[i]), "budget accent: exempt from keepEvery, minSpacing and maxPerLine");
        var wrongLayer = new List<LyricParticleAccent> { new LyricParticleAccent { start = 0, end = 99, layer = "Other" } };
        T.Ok(Keep(dense, new LyricLayerThinning { keepEvery = 0 }, wrongLayer, "L").All(k => !k) && Keep(dense, new LyricLayerThinning { keepEvery = 0 }, wrongLayer, "Other").All(k => k), "budget accent: a named accent only applies to that layer");

        // particles per burst
        var dust = LyricParticlePresets.AppearDust()[0];
        T.Ok(LyricFusionBudget.ParticlesPerBurst(dust, null) == 5 && LyricFusionBudget.ParticlesPerBurst(dust, new LyricLayerThinning { countScale = 2 }) == 10 && LyricFusionBudget.ParticlesPerBurst(dust, new LyricLayerThinning { countScale = .01f }) == 1, "budget count: countScale multiplies the particles per burst, never below 1");
    }

    // ---- 3. presets on the demo: omitted counts are exact ----------------------------------------------------------------------------------
    static void PresetTests()
    {
        var d = MakeDemo();
        var results = new Dictionary<LyricParticleBudgetPreset, LyricFusionPlan>();
        foreach (var p in new[] { LyricParticleBudgetPreset.Full, LyricParticleBudgetPreset.Balanced, LyricParticleBudgetPreset.Light })
        {
            var s = Preset(p);
            var plan = LyricFusionPlanner.Plan(d.events, s, d.duration, Names);
            results[p] = plan;
            T.Ok(plan.IsValid && plan.preset == p, "budget " + p + ": valid plan carrying the preset");
            T.Ok(plan.eventsMatched == 208 && plan.eventsMatched - plan.eventsOmitted == plan.eventsUsed && plan.eventsUsed == plan.burstsTotal, "budget " + p + ": matched - omitted = used = bursts (omissions are counted exactly)");
            T.Ok(plan.layerStats.Sum(x => x.omitted) == plan.eventsOmitted && plan.layerStats.Sum(x => x.used) == plan.eventsUsed && plan.layerStats.Sum(x => x.matched) == plan.eventsMatched, "budget " + p + ": per-layer breakdown adds up");
            T.Ok(plan.trackStats.Sum(x => x.omitted) == plan.eventsOmitted && plan.trackStats.Sum(x => x.used) == plan.eventsUsed && plan.trackStats.Count == 2 && plan.trackStats[0].name == "Original_EN" && plan.trackStats[1].name == "Translation_JA", "budget " + p + ": per-track breakdown (EN / JA) adds up");
            T.Ok(plan.emitters.SelectMany(e => e.windows).All(w => w.bursts.Count <= 8) && plan.maxBurstsPerSystem <= 8 && LyricFusionPlanner.FindBurstLimitViolation(plan) == null, "budget " + p + ": never more than 8 bursts per Particle System");
            // every baked burst is a real event of the performance (nothing invented, nothing moved)
            bool real = true;
            foreach (var e in plan.emitters) foreach (var w in e.windows) foreach (var b in w.bursts)
                if (!d.events.Any(x => x.kind == e.layer.trigger && x.line == b.line && x.character == b.character && Near(x.time, b.absolute) && (e.planTrack < 0 || x.planTrack == e.planTrack)) || !Near(w.start + b.time, b.absolute)) real = false;
            T.Ok(real, "budget " + p + ": every burst is an existing event at its original time (relative = absolute - window start)");
            T.Ok(plan.emitters.All(e => e.windows.All(w => !LyricFusionPlanner.StateAt(w, d.duration).active && w.end <= d.duration + 1e-4f)), "budget " + p + ": every Particle System is inactive at the song end");
            var ja = plan.emitters.Where(e => e.planTrack == 1).ToList();
            T.Ok(ja.Count > 0 && ja.All(e => e.windows.All(w => Math.Abs(w.center.z - .45f) < .3f)), "budget " + p + ": Japanese windows keep their own depth (z about .45)");
        }
        T.Ok(Fingerprint(results[LyricParticleBudgetPreset.Balanced]) == Fingerprint(LyricFusionPlanner.Plan(d.events, Preset(LyricParticleBudgetPreset.Balanced), d.duration, Names)), "budget Balanced: same input and settings give the identical plan");
        T.Ok(Fingerprint(results[LyricParticleBudgetPreset.Light]) == Fingerprint(LyricFusionPlanner.Plan(d.events, Preset(LyricParticleBudgetPreset.Light), d.duration, Names)), "budget Light: same input and settings give the identical plan");
        var fu = results[LyricParticleBudgetPreset.Full]; var ba = results[LyricParticleBudgetPreset.Balanced]; var li = results[LyricParticleBudgetPreset.Light];
        T.Ok(fu.eventsOmitted == 0 && ba.eventsOmitted == 114 && li.eventsOmitted == 191, "budget demo: omitted events Full 0 / Balanced 114 / Light 191");
        T.Ok(fu.systemCount == 32 && ba.systemCount == 19 && li.systemCount == 3, "budget demo: Particle Systems Full 32 / Balanced 19 / Light 3");
        T.Ok(fu.burstsTotal == 208 && ba.burstsTotal == 94 && li.burstsTotal == 17, "budget demo: bursts Full 208 / Balanced 94 / Light 17");
        T.Ok(fu.systemCount > ba.systemCount && ba.systemCount > li.systemCount && fu.peakParticlesGlobal >= ba.peakParticlesGlobal && ba.peakParticlesGlobal >= li.peakParticlesGlobal, "budget demo: Full > Balanced > Light in systems; peak particles do not grow");
        T.Ok(ba.warnings.Any(w => w.Contains("意図的に省略") && w.Contains("114")) && li.warnings.Any(w => w.Contains("191")) && !fu.warnings.Any(w => w.Contains("省略")), "budget demo: the omission is announced in the warnings (Balanced / Light), never for Full");

        // Balanced keeps the structure: dust on every other glyph incl. each line's first; sparks 4 per line (first and last glyph kept)
        var dustEn = ba.emitters.First(e => e.layer.name == "AppearDust" && e.planTrack == 0);
        T.Ok(dustEn.windows.SelectMany(w => w.bursts).Count(x => x.line == 0) == 7 && dustEn.windows.SelectMany(w => w.bursts).Any(x => x.line == 0 && x.character == 0) && dustEn.windows.SelectMany(w => w.bursts).Any(x => x.line == 1 && x.character == 0), "budget Balanced: English dust on every other glyph, first glyph of each line kept");
        T.Ok(dustEn.particlesPerBurst == LyricFusionBudget.ParticlesPerBurst(dustEn.layer, LyricFusionBudget.ThinningFor(Preset(LyricParticleBudgetPreset.Balanced), "AppearDust")) && dustEn.particlesPerBurst > dustEn.layer.count, "budget Balanced: fewer events carry more particles each (look is compensated)");
        var sparksEn = ba.emitters.First(e => e.layer.name == "ScatterSparks" && e.planTrack == 0);
        T.Ok(sparksEn.windows.SelectMany(w => w.bursts).Count(x => x.line == 0) == 4 && sparksEn.windows.SelectMany(w => w.bursts).Count(x => x.line == 1) == 4, "budget Balanced: sparks limited to 4 bursts per line");
        // Light: dust only (accent can bring the rest back)
        T.Ok(li.emitters.All(e => e.layer.name == "AppearDust") && li.emitters.Select(e => e.planTrack).Distinct().Count() == 2, "budget Light: only Appear Dust remains, for both English and Japanese");

        // an accent range in Light brings sparks back around the first line end (4.0s)
        var accented = Preset(LyricParticleBudgetPreset.Light);
        LyricParticleBudgets.AddAccent(accented, 3.9f, 4.1f, "ScatterSparks");
        var ap = LyricFusionPlanner.Plan(d.events, accented, d.duration, Names);
        var accentedSparks = ap.emitters.Where(e => e.layer.name == "ScatterSparks").SelectMany(e => e.windows.SelectMany(w => w.bursts)).ToList();
        T.Ok(ap.IsValid && accentedSparks.Count == 22 && accentedSparks.All(x => x.absolute >= 3.9f && x.absolute <= 4.1f) && ap.eventsOmitted == li.eventsOmitted - 22, "budget accent: Light + accent [3.9, 4.1] restores the 22 sparks of both first lines, nothing else");

        // hand edits after a preset stay in force
        var tuned = Preset(LyricParticleBudgetPreset.Balanced);
        LyricParticleBudgets.Apply(tuned, LyricParticleBudgetPreset.Custom);
        tuned.thinning.First(t => t.layer == "AppearDust").keepEvery = 1;
        var tp = LyricFusionPlanner.Plan(d.events, tuned, d.duration, Names);
        T.Ok(tuned.budgetPreset == LyricParticleBudgetPreset.Custom && tp.layerStats.First(x => x.name == "AppearDust").omitted == 0 && tp.layerStats.First(x => x.name == "ScatterSparks").omitted == 36, "budget custom: a preset can be edited by hand afterwards (Balanced with all dust events)");
        var before = Program.Dump(tuned.thinning);
        LyricParticleBudgets.Apply(tuned, LyricParticleBudgetPreset.Custom);
        T.Ok(Program.Dump(tuned.thinning) == before, "budget custom: selecting Custom never rewrites the list");

        // Clone does not share state
        var clone = tuned.Clone(); clone.thinning[0].keepEvery = 9; clone.layers[0].count = 77; clone.accents.Add(new LyricParticleAccent { start = 1, end = 2 });
        T.Ok(tuned.thinning[0].keepEvery != 9 && tuned.layers[0].count != 77 && tuned.accents.Count == 0, "budget clone: independent copy");

        // idle merge reduces systems without moving events
        var noMerge = Preset(LyricParticleBudgetPreset.Light); noMerge.mergeIdleGap = 0;
        var nm = LyricFusionPlanner.Plan(d.events, noMerge, d.duration, Names);
        var times = li.emitters.SelectMany(e => e.windows.SelectMany(w => w.bursts.Select(x => e.planTrack + "|" + x.line + "|" + x.character + "|" + Math.Round(x.absolute * 10000)))).OrderBy(x => x, StringComparer.Ordinal).ToList();
        var timesNm = nm.emitters.SelectMany(e => e.windows.SelectMany(w => w.bursts.Select(x => e.planTrack + "|" + x.line + "|" + x.character + "|" + Math.Round(x.absolute * 10000)))).OrderBy(x => x, StringComparer.Ordinal).ToList();
        T.Ok(nm.systemCount >= li.systemCount && times.SequenceEqual(timesNm), "budget idle merge: same bursts at the same times with or without the idle merge; never more systems with it");
    }

    // ---- 4. settings validation --------------------------------------------------------------------------------------------------------
    static bool Rejects(Action<LyricParticleFusionSettings> change, string contains)
    {
        var s = Preset(LyricParticleBudgetPreset.Balanced);
        change(s);
        var plan = LyricFusionPlanner.Plan(new List<LyricGpuEvent>(), s, 5, Names);
        return s.Validate().Any(e => e.Contains(contains)) && !plan.IsValid && plan.emitters.Count == 0;
    }

    static void ValidationTests()
    {
        T.Ok(Preset(LyricParticleBudgetPreset.Balanced).Validate().Count == 0 && Preset(LyricParticleBudgetPreset.Light).Validate().Count == 0 && Preset(LyricParticleBudgetPreset.Full).Validate().Count == 0, "budget validation: all three presets are valid");
        T.Ok(Rejects(s => s.thinning[0].layer = "NoSuchLayer", "対応するレイヤー"), "budget validation: thinning for an unknown layer");
        T.Ok(Rejects(s => s.thinning.Add(s.thinning[0].Copy()), "重複"), "budget validation: duplicate thinning entry");
        T.Ok(Rejects(s => s.thinning[0] = null, "空"), "budget validation: null thinning entry");
        T.Ok(Rejects(s => s.thinning[0].keepEvery = -1, "Keep Every"), "budget validation: negative keepEvery");
        T.Ok(Rejects(s => s.thinning[0].keepEvery = 1001, "Keep Every"), "budget validation: keepEvery too large");
        T.Ok(Rejects(s => s.thinning[0].minSpacing = float.NaN, "Min Spacing"), "budget validation: NaN minSpacing");
        T.Ok(Rejects(s => s.thinning[0].minSpacing = -1, "Min Spacing"), "budget validation: negative minSpacing");
        T.Ok(Rejects(s => s.thinning[0].maxPerLine = -3, "Max Per Line"), "budget validation: negative maxPerLine");
        T.Ok(Rejects(s => s.thinning[0].countScale = 0, "Count Scale"), "budget validation: zero countScale");
        T.Ok(Rejects(s => s.thinning[0].countScale = 9, "Count Scale"), "budget validation: countScale too large");
        T.Ok(Rejects(s => s.thinning[0].countScale = float.PositiveInfinity, "Count Scale"), "budget validation: infinite countScale");
        T.Ok(Rejects(s => s.accents.Add(new LyricParticleAccent { start = 5, end = 5 }), "アクセント"), "budget validation: accent with end <= start");
        T.Ok(Rejects(s => s.accents.Add(new LyricParticleAccent { start = -1, end = 5 }), "アクセント"), "budget validation: negative accent start");
        T.Ok(Rejects(s => s.accents.Add(new LyricParticleAccent { start = 1, end = 5, layer = "Nope" }), "対応するレイヤー"), "budget validation: accent for an unknown layer");
        T.Ok(Rejects(s => s.accents.Add(null), "アクセント"), "budget validation: null accent");
        T.Ok(Rejects(s => s.mergeIdleGap = -1, "Merge Idle Gap"), "budget validation: negative idle merge gap");
        T.Ok(Rejects(s => s.mergeIdleGap = float.NaN, "Merge Idle Gap"), "budget validation: NaN idle merge gap");
        T.Ok(Rejects(s => s.softMaxParticleSystems = 0, "目安"), "budget validation: soft limit below 1");
        T.Ok(Rejects(s => s.budgetPreset = (LyricParticleBudgetPreset)42, "プリセット"), "budget validation: unknown preset");
    }

    // ---- 5. forecast ---------------------------------------------------------------------------------------------------------------------
    static LyricPerformance Long(int linesPerTrack, string en, string ja, float lineSeconds = 6)
    {
        Func<string, string, LyricSong> mk = (name, text) =>
        {
            var song = ScriptableObject.CreateInstance<LyricSong>(); song.name = name; song.useWindowsFont = true; song.divisions = 6;
            for (int i = 0; i < linesPerTrack; i++) song.lines.Add(new LyricLine { text = text, start = 2 + i * lineSeconds, end = 2 + i * lineSeconds + lineSeconds - 1 });
            return song;
        };
        var p = ScriptableObject.CreateInstance<LyricPerformance>();
        p.Add(mk("en", en), LyricTrackRole.Original); p.Add(mk("ja", ja), LyricTrackRole.Translation);
        return p;
    }

    static void ForecastTests()
    {
        var d = MakeDemo();
        var opt = new LyricGpuBuildOptions { rebuildAtFraction = LyricGpuDemoData.RebuildAtFraction, rebuildSeconds = LyricGpuDemoData.RebuildSeconds };
        var settings = LyricParticleFusionSettings.CreateDefault();
        string before = Program.Dump(settings.layers) + Program.Dump(settings.thinning) + settings.grouping + settings.mergeIdleGap + settings.budgetPreset;
        var list = LyricFusionForecaster.Compare(d.performance, settings, opt);
        T.Ok(list.Count == 3 && list.All(f => f.valid) && list.Select(f => f.preset).SequenceEqual(new[] { LyricParticleBudgetPreset.Full, LyricParticleBudgetPreset.Balanced, LyricParticleBudgetPreset.Light }), "forecast: Full / Balanced / Light compared for the same performance");
        T.Ok(before == Program.Dump(settings.layers) + Program.Dump(settings.thinning) + settings.grouping + settings.mergeIdleGap + settings.budgetPreset, "forecast: comparing never modifies the settings asset");
        T.Ok(list[0].particleSystems == 32 && list[1].particleSystems == 19 && list[2].particleSystems == 3 && list[0].eventsOmitted == 0 && list[1].eventsOmitted == 114 && list[2].eventsOmitted == 191, "forecast: demo numbers match the real plans (32 / 19 / 3 systems)");
        var f0 = list[0];
        var plan = LyricFusionPlanner.Plan(d.events, Preset(LyricParticleBudgetPreset.Full), d.duration, Names);
        var rep = LyricFusionReport.From(plan, LyricGpuMetrics.Gpu(d.layout));
        T.Ok(f0.rendererTotal == rep.rendererTotal && f0.animationBindings == rep.animationBindings && f0.animationKeyframes == rep.animationKeyframes && f0.peakParticles == plan.peakParticlesGlobal && f0.maxParticlesSum == plan.sumOfSystemPeaks && f0.bursts == plan.burstsTotal, "forecast: renderer / binding / key / peak / maxParticles equal the plan and report of the same settings");
        T.Ok(f0.glyphs == 52 && f0.lines == 4 && f0.tracks == 2 && f0.layersEnabled == 4 && f0.gpuRenderers == 1 && f0.eventsInput == d.events.Count, "forecast: characters, lines, tracks, active layers, input events");
        T.Ok(f0.trackStats.Count == 2 && f0.layerStats.Count == 4 && f0.trackStats.Sum(t => t.used) == f0.eventsUsed, "forecast: per-track and per-layer breakdown");
        var text = f0.Format(); var table = LyricFusionForecast.FormatTable(list);
        T.Ok(text.Contains("未実測") && text.Contains("算出") && table.Contains("未実測") && table.Contains("Particle System\t32\t19\t3") && table.Contains("省略イベント\t0\t114\t191"), "forecast: marked as calculated, never as measured; the table lines up Full / Balanced / Light");
        T.Ok(!text.Contains("FPS") && !text.Contains("fps") && !text.Contains("GPU負荷"), "forecast: makes no performance claim");
        var single = LyricFusionForecaster.Forecast(d.performance, Preset(LyricParticleBudgetPreset.Light), opt);
        T.Ok(single.valid && single.particleSystems == 3 && single.preset == LyricParticleBudgetPreset.Light, "forecast: single forecast of the current settings");
        var bad = LyricFusionForecaster.Forecast(null, settings, opt);
        T.Ok(!bad.valid && bad.errors.Count > 0 && bad.Format().Contains("エラー"), "forecast: invalid performance is reported");
        // grouping option reaches the GPU renderer estimate
        var perLine = LyricFusionForecaster.Forecast(d.performance, settings, new LyricGpuBuildOptions { grouping = LyricGpuGrouping.PerLine, rebuildAtFraction = .5f, rebuildSeconds = .9f });
        T.Ok(perLine.gpuRenderers == 4 && perLine.rendererTotal == 4 + perLine.particleSystems && perLine.animationBindings == 8 + perLine.particleSystems, "forecast: GPU lyric grouping changes the renderer / binding estimate");
    }

    static void LongSongTests()
    {
        // ~1500 glyphs: 40 lines per track
        var perf = Long(40, "The quick brown fox jumps over", "月が綺麗ですね今夜も歌おう");
        var opt = new LyricGpuBuildOptions { rebuildAtFraction = .5f, rebuildSeconds = .9f };
        long mem0 = GC.GetTotalMemory(true);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var list = LyricFusionForecaster.Compare(perf, LyricParticleFusionSettings.CreateDefault(), opt);
        watch.Stop();
        long mem = GC.GetTotalMemory(false) - mem0;
        var f = list[0]; var b = list[1]; var l = list[2];
        T.Ok(f.glyphs > 1000 && f.lines == 80 && f.tracks == 2, "long song: 1000+ glyphs, 80 lines (" + f.glyphs + " glyphs)");
        T.Ok(watch.ElapsedMilliseconds < 20000 && f.planMilliseconds < 10000, "long song: planning time is small (" + watch.ElapsedMilliseconds + " ms for three presets incl. layout)");
        T.Ok(mem < 400L * 1024 * 1024, "long song: no abnormal memory use (" + mem / (1024 * 1024) + " MB)");
        T.Ok(f.eventsMatched == f.glyphs * 4 && f.eventsOmitted == 0 && f.eventsUsed == f.eventsMatched, "long song: Full never thins (" + f.eventsUsed + " events)");
        T.Ok(f.limitsExceeded && !f.valid && f.bursts == f.eventsUsed && f.particleSystems > 500, "long song: Full is over the burst limit and says so, the numbers are still reported; nothing is removed automatically (" + f.particleSystems + " systems)");
        T.Ok(f.Format().Contains("上限超過") && LyricFusionForecast.FormatTable(list).Contains("*"), "long song: the over-limit state is visible in the text and in the table");
        T.Ok(f.warnings.Any(w => w.Contains("目安") && w.Contains("自動では削除しません")), "long song: the soft limit advises a lighter preset and states that nothing is removed automatically");
        T.Ok(b.valid && l.valid && b.particleSystems < f.particleSystems && l.particleSystems < b.particleSystems, "long song: Full > Balanced > Light in Particle Systems (" + f.particleSystems + " / " + b.particleSystems + " / " + l.particleSystems + ")");
        T.Ok(b.eventsOmitted == b.eventsMatched - b.eventsUsed && l.eventsOmitted == l.eventsMatched - l.eventsUsed && l.eventsUsed < b.eventsUsed, "long song: omitted counts are exact");
        T.Ok(l.particleSystems <= 64 && !l.warnings.Any(w => w.Contains("目安")), "long song: Light stays within the soft limit of 64 systems (" + l.particleSystems + ")");
        T.Ok(b.warnings.Any(w => w.Contains("目安")), "long song: Balanced exceeds the soft limit and advises (" + b.particleSystems + " systems)");
        T.Ok(l.animationBindings == 2 + l.particleSystems && b.animationBindings == 2 + b.particleSystems && l.rendererTotal == 1 + l.particleSystems, "long song: bindings = 2 + one per system; renderers = 1 GPU + one per system");
        T.Ok(l.maxBurstsPerSystem <= 8 && b.maxBurstsPerSystem <= 8 && f.maxBurstsPerSystem <= 8, "long song: never more than 8 bursts per system in any preset");

        // growth with song length is linear for Light / Balanced
        var half = LyricFusionForecaster.Compare(Long(20, "The quick brown fox jumps over", "月が綺麗ですね今夜も歌おう"), LyricParticleFusionSettings.CreateDefault(), opt);
        T.Ok(l.particleSystems <= 2 * half[2].particleSystems + 3 && l.particleSystems >= half[2].particleSystems && b.particleSystems <= 2 * half[1].particleSystems + 3, "long song: Particle System count grows about linearly with the song (Light " + half[2].particleSystems + " -> " + l.particleSystems + ")");

        // plan details on the long song: end of song, positions, simultaneous events
        LyricPerformanceExportPlan ep = LyricPerformanceExportPlan.Create(perf);
        var layout = LyricGpuLayout.Build(ep, new LyricNominalFonts(), new LyricGpuBuildOptions { divisions = 2, rebuildAtFraction = .5f, rebuildSeconds = .9f });
        var events = LyricGpuEvents.Build(layout.glyphs);
        var light = Preset(LyricParticleBudgetPreset.Light);
        var lp = LyricFusionPlanner.Plan(events, light, layout.duration, Names);
        T.Ok(lp.IsValid && lp.emitters.SelectMany(e => e.windows).All(w => w.bursts.Count <= 8 && w.end <= layout.duration + 1e-4f && !LyricFusionPlanner.StateAt(w, layout.duration).active), "long song: every Light system is inactive at the song end, none above 8 bursts");
        T.Ok(lp.emitters.Where(e => e.planTrack == 1).All(e => e.windows.All(w => Math.Abs(w.center.z) < 1.5f)) && lp.emitters.Select(e => e.planTrack).Distinct().Count() == 2, "long song: both tracks keep their own emitters");
        var simultaneous = events.GroupBy(e => e.kind + "|" + e.planTrack + "|" + e.line + "|" + Math.Round(e.time * 10000)).Max(g => g.Count());
        T.Ok(simultaneous >= 20, "long song: the data contains many events at the same instant (" + simultaneous + ")");
        var fullSettings = LyricParticleFusionSettings.CreateDefault(); fullSettings.maxBurstsTotal = 100000; fullSettings.maxBurstsPerEmitter = 100000; fullSettings.maxParticlesTotal = 1000000;
        var fp = LyricFusionPlanner.Plan(events, fullSettings, layout.duration, Names);
        T.Ok(fp.IsValid && fp.eventsOmitted == 0 && fp.burstsTotal == fp.eventsMatched && fp.emitters.SelectMany(e => e.windows).All(w => w.bursts.Count <= 8) && fp.systemCount >= (fp.burstsTotal + 7) / 8, "long song: with the limits raised Full still keeps every event and the 8-burst limit (" + fp.systemCount + " systems)");
        T.Ok(fp.warnings.Any(w => w.Contains("目安")) && fp.eventsUsed == fp.eventsMatched, "long song: the soft limit only warns, it removes nothing");
    }

    static void ReportTests()
    {
        var d = MakeDemo();
        var plan = LyricFusionPlanner.Plan(d.events, Preset(LyricParticleBudgetPreset.Balanced), d.duration, Names);
        var r = LyricFusionReport.From(plan, LyricGpuMetrics.Gpu(d.layout));
        var text = r.Format();
        T.Ok(r.preset == LyricParticleBudgetPreset.Balanced && r.eventsOmitted == 114 && r.eventsMatched == 208 && r.eventsUsed == 94 && r.bursts == 94 && r.missingEvents == 0, "budget report: preset, input / matched / omitted / used, bursts, missing = 0 even when events are omitted on purpose");
        T.Ok(text.Contains("出力プリセット\tBalanced") && text.Contains("プリセットによる省略イベント数（意図的）\t114") && text.Contains("欠落イベント数"), "budget report: preset and deliberate omissions are printed apart from missing events");
        var breakdown = plan.FormatBreakdown();
        T.Ok(breakdown.Contains("Original_EN") && breakdown.Contains("Translation_JA") && breakdown.Contains("AppearDust") && breakdown.Contains("省略 114"), "budget report: breakdown by track and layer");
        // soft limit is advice only
        var strict = Preset(LyricParticleBudgetPreset.Balanced); strict.softMaxParticleSystems = 5;
        var sp = LyricFusionPlanner.Plan(d.events, strict, d.duration, Names);
        T.Ok(sp.IsValid && sp.burstsTotal == plan.burstsTotal && sp.systemCount == plan.systemCount && sp.warnings.Any(w => w.Contains("目安")), "budget soft limit: warns and advises but changes nothing");
        // the GPU lyric side does not know the presets
        string dir = "../../packages/com.menoustore.lyricparticlelive/";
        T.Ok(!File.ReadAllText(dir + "Editor/LyricGpuExporter.cs").Contains("Budget") && !File.ReadAllText(dir + "Editor/LyricGpuLayout.cs").Contains("Budget") && !File.ReadAllText(dir + "Shaders/GpuLyric.shader").Contains("Budget") && !File.ReadAllText(dir + "Editor/LyricSong.cs").Contains("Budget"), "budget isolation: GPU lyric exporter / layout / shader / LyricSong do not reference the budget");
    }

    public static void Run()
    {
        FullTests();
        ThinningTests();
        PresetTests();
        ValidationTests();
        ForecastTests();
        LongSongTests();
        ReportTests();
    }
}
