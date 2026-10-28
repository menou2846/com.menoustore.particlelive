using System;
using System.Collections.Generic;
using System.Linq;
using LyricParticleLive;
using UnityEngine;

// Particle Color Follow V1: a layer in FollowLyric mode takes the final colour of the glyph each event belongs to. Unity-independent half:
// the hue, the grouping into Particle Systems (same hue together, <= 8 bursts, events untouched), Fixed-mode compatibility, errors for unknown glyph colours,
// and the show/1 field. The ParticleSystem start colour itself (Unity) is not run here.
static class ColorFollowTests
{
    static readonly string[] Names = { "Original_EN", "Translation_JA" };
    static readonly Color Red = new Color(1f, .2f, .2f, 1), Blue = new Color(.3f, .5f, 1f, 1), Gold = new Color(1f, .85f, .4f, 1), Plain = new Color(.4f, .85f, 1f, 1);
    static bool Near(float a, float b) { return Math.Abs(a - b) < 1e-4f; }
    static bool Same(Color a, Color b) { return Near(a.r, b.r) && Near(a.g, b.g) && Near(a.b, b.b); }
    static string Key(int track, int line, int ch) { return track + "|" + line + "|" + ch; }

    static LyricGpuEvent Ev(LyricGpuEventKind kind, int track, int line, int ch, float time, float x = 0)
    {
        return new LyricGpuEvent { kind = kind, planTrack = track, line = line, character = ch, time = time, position = new Vector3(x, 1, 0), glyph = -1 };
    }

    static LyricParticleFusionSettings Settings(LyricParticleColorMode mode, LyricGpuEventKind kind = LyricGpuEventKind.Appear, float hdr = 0, int count = 5)
    {
        var s = ScriptableObject.CreateInstance<LyricParticleFusionSettings>();
        s.grouping = LyricParticleGrouping.PerLayer; s.maxBurstsTotal = 100000; s.maxBurstsPerEmitter = 100000; s.maxParticlesTotal = 1000000;
        s.layers.Add(new LyricParticleLayer { name = "L", trigger = kind, count = count, lifetime = 1, colorMode = mode, hdr = hdr });
        return s;
    }

    // `n` glyphs of one line, one event per .15 s
    static List<LyricGpuEvent> Line(int track, int line, int n, float t0, LyricGpuEventKind kind = LyricGpuEventKind.Appear)
    {
        var list = new List<LyricGpuEvent>();
        for (int i = 0; i < n; i++) list.Add(Ev(kind, track, line, i, t0 + i * .15f, i * .2f));
        return list;
    }

    static List<float> Times(LyricFusionPlan p) { return p.emitters.SelectMany(e => e.windows).SelectMany(w => w.bursts).Select(b => b.absolute).OrderBy(x => x).ToList(); }
    static List<string> Detail(LyricFusionPlan p)
    {
        return p.emitters.SelectMany(e => e.windows).SelectMany(w => w.bursts).Select(b => b.absolute.ToString("0.####") + "|" + b.track + "|" + b.line + "|" + b.character + "|" + b.count + "|" + b.position.x.ToString("0.###"))
            .OrderBy(x => x, StringComparer.Ordinal).ToList();
    }

    public static void Run()
    {
        HueTests();
        PlanTests();
        CompatTests();
        ErrorTests();
        ShowTests_();
        Measure();
    }

    static void HueTests()
    {
        // song brightness 1.5 on a (0.4, 0.85, 1) colour: the glyph colour is (0.6, 1.275, 1.5) -> the same hue again, not a clamp
        var glyph = new Color(.6f, 1.275f, 1.5f, .7f);
        var hue = LyricParticleHdr.FollowHue(glyph);
        T.Ok(Same(hue, Plain) && Near(hue.a, 1), "hue: a glyph colour above 1 is scaled by its largest channel (hue kept), alpha dropped");
        var clamp = new Color(Mathf.Clamp01(glyph.r), Mathf.Clamp01(glyph.g), Mathf.Clamp01(glyph.b), 1);
        T.Ok(!Same(clamp, Plain), "hue: (a per-channel clamp would have shifted it)");
        T.Ok(Same(LyricParticleHdr.FollowHue(new Color(.2f, .1f, .1f, 1)), new Color(.2f, .1f, .1f, 1)), "hue: colours within 0..1 are kept as they are");
        T.Ok(Same(LyricParticleHdr.FollowHue(new Color(2f, 2f, 2f, 1)), Color.white) && Same(LyricParticleHdr.FollowHue(new Color(0, 0, 0, 1)), new Color(0, 0, 0, 1)) && Same(LyricParticleHdr.FollowHue(new Color(-1, .5f, 0, 1)), new Color(0, .5f, 0, 1)), "hue: white stays white, black stays black, negative channels are cut");
        // r : g : b ratio is unchanged for any scale
        var strong = LyricParticleHdr.FollowHue(new Color(3f, 1.2f, .6f, 1));
        T.Ok(Near(strong.r, 1) && Near(strong.g / strong.r, .4f) && Near(strong.b / strong.r, .2f), "hue: channel ratios are exact after scaling");

        // start colour of a followed window
        var layer = new LyricParticleLayer { color = new Color(1, 1, 1, .8f), brightness = 2f };
        var h = new Color(.6f, .3f, .3f, 1);
        var legacy = LyricParticleHdr.StartColor(layer, false, h);
        T.Ok(Near(legacy.r, 1) && Near(legacy.g, .5f) && Near(legacy.b, .5f) && Near(legacy.a, .8f), "start colour: legacy path scales by brightness and brings it back by the largest channel (hue kept), alpha from the layer");
        var hdr = LyricParticleHdr.StartColor(layer, true, h);
        T.Ok(Same(hdr, h) && Near(hdr.a, .8f), "start colour: HDR path is the plain hue (the HDR factor stays in the material)");
        // Fixed layers: the old formula, byte for byte
        var fixedLayer = new LyricParticleLayer { color = new Color(.7f, .9f, 1f, 1f), brightness = 1.5f };
        var f = LyricParticleHdr.StartColor(fixedLayer, false);
        T.Ok(Near(f.r, 1) && Near(f.g, 1) && Near(f.b, 1) && Near(LyricParticleHdr.StartColor(fixedLayer, true).r, .7f), "start colour: the Fixed formula is unchanged");
        T.Ok(LyricParticleHdr.ColorKey(Plain) == LyricParticleHdr.ColorKey(new Color(.3999f, .8501f, 1f, 1)) && LyricParticleHdr.ColorKey(Plain) != LyricParticleHdr.ColorKey(Red), "hue key: equal to the eye = same key");
    }

    static void PlanTests()
    {
        // 1. one colour: no more Particle Systems than Fixed, every window carries the glyph colour
        var ev = Line(0, 0, 12, 1f);
        var colors = new Dictionary<string, Color>(); for (int i = 0; i < 12; i++) colors[Key(0, 0, i)] = new Color(Plain.r * 1.5f, Plain.g * 1.5f, Plain.b * 1.5f, 1);
        var fix = LyricFusionPlanner.Plan(ev, Settings(LyricParticleColorMode.Fixed), 20, Names);
        var fol = LyricFusionPlanner.Plan(ev, Settings(LyricParticleColorMode.FollowLyric), 20, Names, colors);
        T.Ok(fix.IsValid && fol.IsValid, "follow plan: valid (" + string.Join(" | ", fol.errors.ToArray()) + ")");
        T.Ok(fol.systemCount == fix.systemCount && fol.burstsTotal == 12 && fol.windowsAllFollow(), "follow plan: one colour -> the same number of Particle Systems as Fixed, all windows carry the hue");
        T.Ok(fol.emitters.SelectMany(e => e.windows).All(w => Same(w.color, Plain)), "follow plan: the window hue is the glyph colour's hue (brightness above 1 removed)");

        // 2. different colour per line, events interleaved in time
        var two = Line(0, 0, 6, 1f).Concat(Line(0, 1, 6, 1.05f)).ToList();
        var c2 = new Dictionary<string, Color>(); for (int i = 0; i < 6; i++) { c2[Key(0, 0, i)] = Red; c2[Key(0, 1, i)] = Blue; }
        var fx2 = LyricFusionPlanner.Plan(two, Settings(LyricParticleColorMode.Fixed), 20, Names);
        var fo2 = LyricFusionPlanner.Plan(two, Settings(LyricParticleColorMode.FollowLyric), 20, Names, c2);
        T.Ok(fo2.IsValid && fo2.systemCount == 2 && fx2.systemCount == 2, "follow plan: two line colours -> 2 Particle Systems (one per colour) where Fixed also needs 2");
        T.Ok(fo2.emitters.SelectMany(e => e.windows).All(w => w.bursts.All(b => Same(b.line == 0 ? Red : Blue, w.color))), "follow plan: every burst sits in a window of its own glyph's colour");
        T.Ok(Detail(fo2).SequenceEqual(Detail(fx2)), "follow plan: bursts keep their time / glyph / count / position exactly (no change to any event)");
        T.Ok(fo2.burstsTotal == fx2.burstsTotal && fo2.eventsUsed == fx2.eventsUsed && fo2.peakParticlesGlobal == fx2.peakParticlesGlobal && fo2.maxBurstsPerSystem <= LyricFusionLimits.MaxBurstsPerSystem, "follow plan: bursts, events and the peak of alive particles are the same as Fixed; no burst is lost");

        // 3. a few characters of one line in another colour: same colours stay together (no window per colour change)
        var line = Line(0, 0, 10, 1f); var c3 = new Dictionary<string, Color>();
        for (int i = 0; i < 10; i++) c3[Key(0, 0, i)] = (i == 3 || i == 4) ? Gold : Plain;
        var fx3 = LyricFusionPlanner.Plan(line, Settings(LyricParticleColorMode.Fixed), 20, Names);
        var fo3 = LyricFusionPlanner.Plan(line, Settings(LyricParticleColorMode.FollowLyric), 20, Names, c3);
        T.Ok(fo3.IsValid && fo3.systemCount == 2 && fx3.systemCount == 2 && Detail(fo3).SequenceEqual(Detail(fx3)), "follow plan: 2 of 10 characters in another colour -> 2 Particle Systems (8 + 2), the same as Fixed");
        var alt = new Dictionary<string, Color>(); for (int i = 0; i < 10; i++) alt[Key(0, 0, i)] = i % 2 == 0 ? Red : Blue;
        var fo4 = LyricFusionPlanner.Plan(line, Settings(LyricParticleColorMode.FollowLyric), 20, Names, alt);
        T.Ok(fo4.IsValid && fo4.systemCount == 2 && fo4.burstsTotal == 10, "follow plan: alternating colours are grouped by colour, not split at every change (2 systems, not 10)");

        // 4. every glyph its own colour: one system per colour at most, never one per glyph unless the colours are all different
        var many = Line(0, 0, 8, 1f); var c5 = new Dictionary<string, Color>(); for (int i = 0; i < 8; i++) c5[Key(0, 0, i)] = new Color(i / 8f, 1 - i / 8f, .5f, 1);
        var fo5 = LyricFusionPlanner.Plan(many, Settings(LyricParticleColorMode.FollowLyric), 20, Names, c5);
        T.Ok(fo5.IsValid && fo5.systemCount == 8 && fo5.burstsTotal == 8 && fo5.followColors == 8, "follow plan: 8 distinct glyph colours -> 8 systems (the documented worst case: one per distinct colour)");

        // 5. unstyled characters (no colour of their own) take the lyric colour and share one system with everything of that colour
        var plainAll = new Dictionary<string, Color>(); foreach (var e in many) plainAll[Key(e.planTrack, e.line, e.character)] = Plain;
        T.Ok(LyricFusionPlanner.Plan(many, Settings(LyricParticleColorMode.FollowLyric), 20, Names, plainAll).systemCount == 1, "follow plan: characters without an own colour share one system");

        // 6. all four event kinds (Appear / ScatterStart / RebuildStart / RebuildEnd) are coloured by their glyph
        foreach (var kind in new[] { LyricGpuEventKind.Appear, LyricGpuEventKind.ScatterStart, LyricGpuEventKind.RebuildStart, LyricGpuEventKind.RebuildEnd })
        {
            var ek = Line(0, 0, 3, 2f, kind).Concat(Line(1, 0, 3, 2f, kind)).ToList();
            var ck = new Dictionary<string, Color>(); for (int i = 0; i < 3; i++) { ck[Key(0, 0, i)] = Red; ck[Key(1, 0, i)] = Blue; }
            var pk = LyricFusionPlanner.Plan(ek, Settings(LyricParticleColorMode.FollowLyric, kind), 20, Names, ck);
            T.Ok(pk.IsValid && pk.burstsTotal == 6 && pk.emitters.SelectMany(e => e.windows).All(w => w.bursts.All(b => Same(w.color, b.track == 0 ? Red : Blue))), "follow plan: " + kind + " events take their glyph's colour (EN red / JA blue)");
        }

        // 7. HDR: the material is per intensity, not per colour
        var hdrFollow = LyricFusionPlanner.Plan(two, Settings(LyricParticleColorMode.FollowLyric, LyricGpuEventKind.Appear, 6f), 20, Names, c2);
        var hdrFixed = LyricFusionPlanner.Plan(two, Settings(LyricParticleColorMode.Fixed, LyricGpuEventKind.Appear, 6f), 20, Names);
        T.Ok(hdrFollow.IsValid && hdrFollow.particleMaterials == hdrFixed.particleMaterials && hdrFollow.hdrSystems == hdrFollow.systemCount, "follow plan: HDR layers keep one material per intensity (colours add no materials)");
        var hdrStart = hdrFollow.emitters[0].windows.Select(w => LyricParticleHdr.StartColor(hdrFollow.emitters[0].layer, true, w.color)).ToList();
        T.Ok(hdrStart.Any(c => Same(c, Red)) && hdrStart.Any(c => Same(c, Blue)), "follow plan: HDR windows keep the plain hue (the HDR factor is not baked into the colour)");

        // 8. Full / Balanced
        foreach (var preset in new[] { LyricParticleBudgetPreset.Full, LyricParticleBudgetPreset.Balanced })
        {
            var sf = Settings(LyricParticleColorMode.Fixed); var so = Settings(LyricParticleColorMode.FollowLyric);
            LyricParticleBudgets.Apply(sf, preset); LyricParticleBudgets.Apply(so, preset);
            var rf = LyricFusionPlanner.Plan(two, sf, 20, Names); var ro = LyricFusionPlanner.Plan(two, so, 20, Names, c2);
            T.Ok(ro.IsValid && Detail(ro).SequenceEqual(Detail(rf)) && ro.eventsOmitted == rf.eventsOmitted, "follow plan: " + preset + " thins exactly the same events as Fixed");
        }

        // 9. lots of colours / events: Burst limit holds, nothing lost, times identical
        var big = new List<LyricGpuEvent>(); var cb = new Dictionary<string, Color>(); var rnd = new System.Random(7);
        for (int l = 0; l < 20; l++) for (int c = 0; c < 8; c++) { big.Add(Ev(LyricGpuEventKind.Appear, l % 2, l, c, 1 + l * .7f + c * .08f, l * .1f)); cb[Key(l % 2, l, c)] = new Color[] { Red, Blue, Gold, Plain }[rnd.Next(4)]; }
        var bf = LyricFusionPlanner.Plan(big, Settings(LyricParticleColorMode.Fixed), 80, Names); var bo = LyricFusionPlanner.Plan(big, Settings(LyricParticleColorMode.FollowLyric), 80, Names, cb);
        T.Ok(bo.IsValid && bo.burstsTotal == 160 && bo.burstsTotal == bf.burstsTotal && Detail(bo).SequenceEqual(Detail(bf)) && bo.maxBurstsPerSystem <= 8 && Times(bo).SequenceEqual(Times(bf)) && bo.peakParticlesGlobal == bf.peakParticlesGlobal, "follow plan: 160 events / 4 colours -> no lost burst, time offset 0, Burst limit 8, same peak");
        T.Ok(bo.emitters.SelectMany(e => e.windows).All(w => w.bursts.Count <= 8 && w.bursts.All(b => Same(w.color, LyricParticleHdr.FollowHue(cb[Key(b.track, b.line, b.character)])))), "follow plan: <= 8 bursts per Particle System and every burst in a window of its own hue");
        var starts = bo.emitters[0].windows.Select(w => w.start).ToList();
        T.Ok(starts.SequenceEqual(starts.OrderBy(x => x)), "follow plan: windows of different colours are ordered by start (stable)");
        var names = bo.emitters.SelectMany(e => e.windows).Select(w => w.systemName).ToList();
        T.Ok(names.Distinct().Count() == names.Count, "follow plan: Particle System names stay unique");
    }

    static bool windowsAllFollow(this LyricFusionPlan p) { return p.emitters.SelectMany(e => e.windows).All(w => w.followColor); }

    static void CompatTests()
    {
        // Fixed (the default of every existing layer and preset) plans exactly as before, with or without colours at hand
        var ev = Line(0, 0, 10, 1f).Concat(Line(1, 0, 10, 1.1f)).ToList();
        var colors = new Dictionary<string, Color>(); foreach (var e in ev) colors[Key(e.planTrack, e.line, e.character)] = Red;
        var s = Settings(LyricParticleColorMode.Fixed);
        var a = LyricFusionPlanner.Plan(ev, s, 20, Names); var b = LyricFusionPlanner.Plan(ev, s, 20, Names, colors);
        T.Ok(Program.Dump(a) == Program.Dump(b) && a.emitters.SelectMany(e => e.windows).All(w => !w.followColor) && a.followWindows == 0 && a.followColors == 0, "compat: a Fixed layer plans identically with or without glyph colours (no follow flag, no counters)");
        T.Ok(new LyricParticleLayer().colorMode == LyricParticleColorMode.Fixed && new LyricParticleLayer().Copy().colorMode == LyricParticleColorMode.Fixed, "compat: colorMode defaults to Fixed (also for old assets that never had the field)");
        var allPresets = LyricParticlePresets.AppearDust().Concat(LyricParticlePresets.ScatterSparks()).Concat(LyricParticlePresets.RebuildGlow())
            .Concat(LyricParticleHdrPresets.Layers(LyricParticleHdrDemo.Both)).Concat(LyricParticleHdrPresets.LiveInk(LyricParticleHdrPresets.Density.Standard5k));
        T.Ok(allPresets.All(l => l.colorMode == LyricParticleColorMode.Fixed), "compat: every existing preset layer stays Fixed");
        var copy = Settings(LyricParticleColorMode.FollowLyric).Clone();
        T.Ok(copy.layers[0].colorMode == LyricParticleColorMode.FollowLyric, "compat: Clone keeps the colour mode");
        var bad = Settings(LyricParticleColorMode.Fixed); bad.layers[0].colorMode = (LyricParticleColorMode)9;
        T.Ok(bad.Validate().Any(e => e.Contains("カラーモード")), "compat: an unknown colour mode is refused by Validate");
        // a plan that mixes layers: the Fixed one is untouched, the Follow one is coloured
        var mix = ScriptableObject.CreateInstance<LyricParticleFusionSettings>();
        mix.grouping = LyricParticleGrouping.PerLayer;
        mix.layers.Add(new LyricParticleLayer { name = "Fix", trigger = LyricGpuEventKind.Appear, count = 3, lifetime = 1 });
        mix.layers.Add(new LyricParticleLayer { name = "Fol", trigger = LyricGpuEventKind.Appear, count = 3, lifetime = 1, colorMode = LyricParticleColorMode.FollowLyric });
        var pm = LyricFusionPlanner.Plan(ev, mix, 20, Names, colors);
        T.Ok(pm.IsValid && pm.emitters.Where(e => e.layer.name == "Fix").SelectMany(e => e.windows).All(w => !w.followColor) && pm.emitters.Where(e => e.layer.name == "Fol").SelectMany(e => e.windows).All(w => w.followColor), "compat: Fixed and FollowLyric layers can be mixed");
    }

    static void ErrorTests()
    {
        var ev = Line(0, 0, 4, 1f);
        var s = Settings(LyricParticleColorMode.FollowLyric);
        var partial = new Dictionary<string, Color> { { Key(0, 0, 0), Red }, { Key(0, 0, 1), Red }, { Key(0, 0, 3), Red } };   // glyph 2 unknown
        var p = LyricFusionPlanner.Plan(ev, s, 20, Names, partial);
        T.Ok(!p.IsValid && p.errors.Count == 1 && p.errors[0].Contains("文字0") == false && p.errors[0].Contains("文字2") && p.errors[0].Contains("色を取得できません") && p.burstsTotal == 0 && p.systemCount == 0, "errors: an unknown glyph colour is reported (track / line / character), nothing is guessed, no Particle System is planned");
        var none = LyricFusionPlanner.Plan(ev, s, 20, Names, null);
        T.Ok(!none.IsValid && none.errors.Count == 4, "errors: FollowLyric without any glyph colours is an error per glyph");
        var dup = LyricFusionPlanner.Plan(ev.Concat(ev).ToList(), s, 20, Names, partial);
        T.Ok(dup.errors.Count == 1, "errors: the same missing glyph is reported once");
        T.Ok(LyricFusionPlanner.Plan(ev, Settings(LyricParticleColorMode.Fixed), 20, Names, null).IsValid, "errors: Fixed needs no colours");
        var disabled = Settings(LyricParticleColorMode.FollowLyric); disabled.layers[0].enabled = false;
        T.Ok(LyricFusionPlanner.Plan(ev, disabled, 20, Names, null).IsValid, "errors: a disabled FollowLyric layer needs no colours");
    }

    static void ShowTests_()
    {
        var rig = ShowTests.MakeRig();
        string name = rig.Layer0;
        // the minimal show/1 that switches a layer to FollowLyric
        string minimal = "{\"schema\":\"lyricparticlelive.show/1\",\"particles\":{\"layers\":[{\"layer\":\"" + name + "\",\"colorMode\":\"followLyric\"}]}}";
        var parsed = LyricShowSchema.Parse(minimal);
        T.Ok(parsed.Ok, "show/1: colorMode followLyric parses (" + string.Join(" | ", parsed.Errors.ToArray()) + ")");
        var plan = LyricShowPlanner.Plan(rig.Targets, parsed.Doc);
        var layer = plan.Fusion.layers.First(l => l.name == name);
        T.Ok(plan.Errors.Count == 0 && layer.colorMode == LyricParticleColorMode.FollowLyric && plan.Changes.Any(c => c.Area == "particles" && c.Field == "colorMode" && c.After == "FollowLyric"), "show/1: the planned layer is FollowLyric and the diff shows it");
        T.Ok(rig.Fusion.layers.First(l => l.name == name).colorMode == LyricParticleColorMode.Fixed, "show/1: the real settings are untouched by planning");
        var withColor = LyricShowPlanner.Plan(rig.Targets, ShowTests.Doc(minimal.Replace("\"colorMode\"", "\"color\":\"#FF0000\",\"colorMode\"")));
        T.Ok(withColor.Errors.Count == 0 && withColor.Warnings.Any(w => w.Contains("followLyric") && w.Contains("color")), "show/1: a fixed colour next to followLyric is a warning (it is not used), not an error");
        var back = LyricShowPlanner.Plan(rig.Targets, ShowTests.Doc(minimal.Replace("followLyric", "fixed")));
        T.Ok(back.Errors.Count == 0 && back.Changes.Count == 0, "show/1: colorMode fixed on a Fixed layer changes nothing");
        T.Ok(!LyricShowSchema.Parse(minimal.Replace("followLyric", "rainbow")).Ok && !LyricShowSchema.Parse(minimal.Replace("\"followLyric\"", "1")).Ok, "show/1: unknown / numeric colour modes are refused");
        var prompt = LyricShowPrompt.Build(rig.Targets, null).Text;
        T.Ok(prompt.Contains("colorMode :") && prompt.Contains("followLyric") && prompt.Contains("fixed"), "show/1: the prompt lists colorMode with both ids");
        // re-plan after applying: stable
        var applied = ShowTests.MakeRig();
        var cp = LyricShowCompose.Plan(applied.Targets, ShowTests.Doc(minimal), false, minimal);
        T.Ok(LyricShowCompose.Apply(cp, applied.Targets, new ShowApplyHooks()).Applied && applied.Fusion.layers.First(l => l.name == name).colorMode == LyricParticleColorMode.FollowLyric
            && LyricShowCompose.Plan(applied.Targets, ShowTests.Doc(minimal), false, minimal).Changes.Count == 0, "show/1: applied through the AI Director, re-planning has no difference");
        // the export check still passes for a FollowLyric setting
        var chk = LyricShowExportPlan.Check(new ShowExportInput { Performance = applied.Perf, Fusion = applied.Fusion, BaseFolder = "Assets/Out" });
        T.Ok(chk.CanExport, "show/1: the export check accepts FollowLyric layers");
    }

    // 52 glyphs, 2 tracks, 4 lines per track: line colours, a few highlighted characters. Printed for the report; asserted loosely.
    static void Measure()
    {
        var ev = new List<LyricGpuEvent>(); var colors = new Dictionary<string, Color>();
        int[] lens = { 7, 6, 7, 6 };
        for (int track = 0; track < 2; track++)
            for (int line = 0; line < 4; line++)
            {
                var baseColor = new[] { Plain, Gold, Red, Blue }[line];
                for (int c = 0; c < lens[line]; c++)
                {
                    float t = 1 + line * 4f + c * .12f + track * .02f;
                    foreach (var kind in new[] { LyricGpuEventKind.Appear, LyricGpuEventKind.ScatterStart }) ev.Add(Ev(kind, track, line, c, kind == LyricGpuEventKind.Appear ? t : t + 3f, c * .2f));
                    colors[Key(track, line, c)] = (line == 1 && c == 2) ? Red : baseColor;   // one highlighted character
                }
            }
        foreach (var mode in new[] { LyricParticleColorMode.Fixed, LyricParticleColorMode.FollowLyric })
            foreach (var kind in new[] { LyricGpuEventKind.Appear, LyricGpuEventKind.ScatterStart })
            {
                var s = Settings(mode, kind, 4f, 24);
                s.grouping = LyricParticleGrouping.PerTrack;
                var p = LyricFusionPlanner.Plan(ev, s, 40, Names, colors);
                Console.WriteLine("measure 52 glyphs " + mode + " " + kind + ": systems " + p.systemCount + ", bursts " + p.burstsTotal + ", peak alive " + p.peakParticlesGlobal + ", sum of system peaks " + p.sumOfSystemPeaks + ", hues " + p.followColors);
                T.Ok(p.IsValid && p.burstsTotal == 52, "measure: 52-glyph show " + mode + " / " + kind + " keeps all 52 bursts per layer");
            }
    }
}
