using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LyricParticleLive;
using UnityEngine;

// Phase B2 Particle Fusion V1: Unity-independent planning (events -> baked emitters / windows / bursts / keys), sync model, limits, report.
// Particle System behaviour, Animator playback and VRChat are NOT covered here (no Unity in this environment).
static class FusionTests
{
    static bool Near(float a, float b, float tol = 1e-4f) { return Math.Abs(a - b) <= tol * Math.Max(1, Math.Max(Math.Abs(a), Math.Abs(b))); }
    static bool Near(Vector3 a, Vector3 b, float tol = 1e-4f) { return Near(a.x, b.x, tol) && Near(a.y, b.y, tol) && Near(a.z, b.z, tol); }

    sealed class Fake : ILyricGpuFontSource
    {
        public bool TryGet(int t, int l, char c, out LyricGpuGlyphMetrics m)
        {
            m = new LyricGpuGlyphMetrics { advance = 40, minX = 3, maxX = 37, minY = -6, maxY = 38, hasImage = !char.IsWhiteSpace(c) };
            return true;
        }
    }

    static readonly string[] Names = { "Original_EN", "Translation_JA" };

    static List<LyricGpuEvent> DemoEvents(out float duration, out LyricGpuLayoutResult layout)
    {
        LyricSong en, ja;
        var perf = LyricGpuDemoData.Create("Yu Gothic", out en, out ja);
        var plan = LyricPerformanceExportPlan.Create(perf);
        layout = LyricGpuLayout.Build(plan, new Fake(), new LyricGpuBuildOptions { rebuildAtFraction = LyricGpuDemoData.RebuildAtFraction, rebuildSeconds = LyricGpuDemoData.RebuildSeconds });
        duration = layout.duration;
        return LyricGpuEvents.Build(layout.glyphs);
    }

    static LyricGpuEvent Ev(LyricGpuEventKind kind, int track, int line, int ch, float time, float x = 0, float y = 0, float z = 0)
    {
        return new LyricGpuEvent { kind = kind, planTrack = track, line = line, character = ch, time = time, position = new Vector3(x, y, z), glyph = -1 };
    }

    static LyricParticleFusionSettings OneLayer(LyricGpuEventKind kind, int count = 5, float life = 1, LyricParticleGrouping g = LyricParticleGrouping.PerLayer)
    {
        var s = ScriptableObject.CreateInstance<LyricParticleFusionSettings>();
        s.grouping = g;
        s.layers.Add(new LyricParticleLayer { name = "L", trigger = kind, count = count, lifetime = life });
        return s;
    }

    static bool Rejects(LyricParticleFusionSettings s, string contains) { return s.Validate().Any(e => e.Contains(contains)); }

    static void SettingsTests()
    {
        var s = LyricParticleFusionSettings.CreateDefault();
        T.Ok(s.Validate().Count == 0 && s.layers.Count == 4, "fusion settings: default valid with Appear Dust, Scatter Sparks, Rebuild Gather + Flash");
        T.Ok(s.layers.Select(l => l.trigger).SequenceEqual(new[] { LyricGpuEventKind.Appear, LyricGpuEventKind.ScatterStart, LyricGpuEventKind.RebuildStart, LyricGpuEventKind.RebuildEnd }), "fusion settings: each preset listens to its own event");
        var a = LyricParticlePresets.AppearDust()[0]; a.count = 99;
        T.Ok(LyricParticlePresets.AppearDust()[0].count == 5, "fusion presets: every call returns fresh layers");
        T.Ok(s.layers.Select(l => l.name).Distinct().Count() == 4, "fusion presets: distinct names");

        Func<Action<LyricParticleFusionSettings>, LyricParticleFusionSettings> mut = f => { var x = LyricParticleFusionSettings.CreateDefault(); f(x); return x; };
        T.Ok(Rejects(mut(x => x.layers[0].count = -1), "粒子数"), "fusion validation: negative count");
        T.Ok(Rejects(mut(x => x.layers[0].count = 501), "粒子数"), "fusion validation: count too large");
        T.Ok(Rejects(mut(x => x.layers[0].size = float.NaN), "サイズ"), "fusion validation: NaN size");
        T.Ok(Rejects(mut(x => x.layers[0].size = 0), "サイズ"), "fusion validation: zero size");
        T.Ok(Rejects(mut(x => x.layers[1].lifetime = 0), "寿命"), "fusion validation: zero lifetime");
        T.Ok(Rejects(mut(x => x.layers[1].lifetime = float.PositiveInfinity), "寿命"), "fusion validation: infinite lifetime");
        T.Ok(Rejects(mut(x => x.layers[2].speed = -1), "速度"), "fusion validation: negative speed");
        T.Ok(Rejects(mut(x => x.layers[2].spread = 11), "広がり"), "fusion validation: spread");
        T.Ok(Rejects(mut(x => x.layers[2].gravity = 5), "重力"), "fusion validation: gravity");
        T.Ok(Rejects(mut(x => x.layers[2].sizeVariation = 2), "ばらつき"), "fusion validation: variation");
        T.Ok(Rejects(mut(x => x.layers[3].brightness = -1), "明るさ"), "fusion validation: brightness");
        T.Ok(Rejects(mut(x => x.layers[3].trigger = (LyricGpuEventKind)99), "イベント"), "fusion validation: unknown event kind");
        T.Ok(Rejects(mut(x => x.layers[3].style = (LyricParticleStyle)99), "スタイル"), "fusion validation: unknown style");
        T.Ok(Rejects(mut(x => x.layers[3].track = -2), "トラック"), "fusion validation: track below -1");
        T.Ok(Rejects(mut(x => x.layers[3].anchor = (LyricParticleAnchor)9), "位置基準"), "fusion validation: unknown anchor");
        T.Ok(Rejects(mut(x => x.layers[3].color = new Color(float.NaN, 0, 0, 1)), "色"), "fusion validation: NaN colour");
        T.Ok(Rejects(mut(x => x.layers[0] = null), "空"), "fusion validation: null layer");
        T.Ok(Rejects(mut(x => x.regionPadding = -1), "Region"), "fusion validation: padding");
        T.Ok(Rejects(mut(x => x.restartGap = 0), "Restart"), "fusion validation: restart gap");
        T.Ok(Rejects(mut(x => x.leadSeconds = 3), "Lead"), "fusion validation: lead");
        T.Ok(Rejects(mut(x => x.maxBurstsTotal = 0), "上限"), "fusion validation: zero limit");
        T.Ok(Rejects(mut(x => { for (int i = 0; i < 20; i++) x.layers.Add(new LyricParticleLayer()); }), "レイヤー"), "fusion validation: too many layers");
        var bad = mut(x => x.layers[0].count = -1);
        var plan = LyricFusionPlanner.Plan(new List<LyricGpuEvent>(), bad, 5, Names);
        T.Ok(!plan.IsValid && plan.emitters.Count == 0, "fusion validation: an invalid setting never produces a plan");
        T.Ok(!LyricFusionPlanner.Plan(null, s, 5, Names).IsValid && !LyricFusionPlanner.Plan(new List<LyricGpuEvent>(), null, 5, Names).IsValid && !LyricFusionPlanner.Plan(new List<LyricGpuEvent>(), s, 0, Names).IsValid && !LyricFusionPlanner.Plan(new List<LyricGpuEvent>(), s, float.NaN, Names).IsValid, "fusion validation: missing events / settings / bad duration");
        var nan = new List<LyricGpuEvent> { Ev(LyricGpuEventKind.Appear, 0, 0, 0, float.NaN) };
        T.Ok(!LyricFusionPlanner.Plan(nan, s, 5, Names).IsValid, "fusion validation: NaN event time");
    }

    static void TsvTests()
    {
        float duration; LyricGpuLayoutResult layout;
        var ev = DemoEvents(out duration, out layout);
        var errors = new List<string>();
        var parsed = LyricFusionTsv.Parse(LyricGpuEvents.ToTsv(ev), errors);
        bool same = errors.Count == 0 && parsed.Count == ev.Count;
        for (int i = 0; same && i < ev.Count; i++)
            same = parsed[i].time == ev[i].time && parsed[i].kind == ev[i].kind && parsed[i].planTrack == ev[i].planTrack && parsed[i].line == ev[i].line && parsed[i].character == ev[i].character && Near(parsed[i].position, ev[i].position, 1e-6f);
        T.Ok(same, "fusion tsv: LyricGpuEvents.tsv round-trips (time, kind, track, line, character, position)");
        var e1 = new List<string>(); LyricFusionTsv.Parse("", e1);
        var e2 = new List<string>(); LyricFusionTsv.Parse("bad\theader\n", e2);
        var e3 = new List<string>(); LyricFusionTsv.Parse("time_seconds\tevent\ttrack\tline\tcharacter\tx\ty\tz\n1\tNope\t0\t0\t0\t0\t0\t0\n1\tAppear\t0\t0\n", e3);
        var e4 = new List<string>(); LyricFusionTsv.Parse("time_seconds\tevent\ttrack\tline\tcharacter\tx\ty\tz\nNaN\tAppear\t0\t0\t0\t0\t0\t0\n", e4);
        T.Ok(e1.Count == 1 && e2.Count == 1 && e3.Count == 2 && e4.Count == 1, "fusion tsv: empty / bad header / bad rows are reported");
    }

    static void PlanTests()
    {
        float duration; LyricGpuLayoutResult layout;
        var ev = DemoEvents(out duration, out layout);
        var s = LyricParticleFusionSettings.CreateDefault();
        string settingsBefore = Program.Dump(s.layers) + s.grouping + s.regionPadding;
        var plan = LyricFusionPlanner.Plan(ev, s, duration, Names);
        T.Ok(plan.IsValid, "fusion plan: demo plan valid: " + string.Join(" / ", plan.errors.ToArray()));
        T.Ok(Program.Dump(s.layers) + s.grouping + s.regionPadding == settingsBefore, "fusion plan: settings not modified by planning");
        T.Ok(plan.emitters.Count == 8, "fusion plan: 4 layers x 2 tracks = 8 emitter groups (" + plan.emitters.Count + ")");
        T.Ok(plan.systemCount == plan.emitters.Sum(e => e.windows.Count) && plan.systemCount > plan.emitters.Count, "fusion plan: one Particle System per activity window");
        T.Ok(plan.systemCount < layout.glyphs.Count && plan.systemCount <= (plan.burstsTotal + 7) / 8 + plan.emitters.Count, "fusion plan: fewer Particle Systems than glyphs, near the minimum of bursts / 8 (" + plan.systemCount + " for " + layout.glyphs.Count + " glyphs, " + plan.burstsTotal + " bursts)");
        T.Ok(plan.emitters.SelectMany(e => e.windows).Select(w => w.systemName).Distinct().Count() == plan.systemCount && plan.emitters.SelectMany(e => e.windows).All(w => !string.IsNullOrEmpty(w.systemName) && w.systemName.All(c => char.IsLetterOrDigit(c) || c == '_' || c == '-')), "fusion plan: unique, path-safe Particle System names");
        T.Ok(plan.emitters.Select(e => e.name).Distinct().Count() == plan.emitters.Count && plan.emitters.All(e => e.name.StartsWith("PF_") && e.name.All(c => char.IsLetterOrDigit(c) || c == '_' || c == '-')), "fusion plan: unique, path-safe emitter names");
        T.Ok(plan.emitters.Any(e => e.name == "PF_AppearDust_Original_EN") && plan.emitters.Any(e => e.name == "PF_RebuildFlash_Translation_JA"), "fusion plan: names carry layer and track");

        // every event of a used kind becomes exactly one burst
        int glyphs = layout.glyphs.Count;
        T.Ok(plan.burstsTotal == glyphs * 4 && plan.eventsUsed == glyphs * 4 && plan.eventsTotal == ev.Count && plan.duplicatesRemoved == 0 && plan.eventsOutOfRange == 0, "fusion events: Appear + ScatterStart + RebuildStart + RebuildEnd of every glyph used once");
        bool match = true;
        foreach (var e in plan.emitters)
        {
            var times = ev.Where(x => x.kind == e.layer.trigger && x.planTrack == e.planTrack).Select(x => x.time).OrderBy(x => x).ToList();
            var baked = e.windows.SelectMany(w => w.bursts).Select(b => b.absolute).OrderBy(x => x).ToList();
            if (!times.SequenceEqual(baked)) match = false;
        }
        T.Ok(match, "fusion events: baked burst times equal the event times of that kind and track");
        T.Ok(plan.emitters.All(e => e.windows.All(w => w.bursts.All(b => Near(w.start + b.time, b.absolute) && b.time >= 0 && b.time < w.Length && b.count == e.layer.count))), "fusion events: burst = window start + relative time, inside the window, layer count");

        // windows
        bool ordered = true;
        foreach (var e in plan.emitters)
            for (int i = 0; i < e.windows.Count; i++)
            {
                var w = e.windows[i];
                if (!(w.start >= 0 && w.end > w.start && w.end <= duration + 1e-4f)) ordered = false;
                if (i > 0 && w.start < e.windows[i - 1].start - 1e-6f) ordered = false;
                // windows of one group only overlap when the earlier one is full (burst-limit split); otherwise they keep the restart gap
                if (i > 0 && w.start < e.windows[i - 1].end && e.windows[i - 1].bursts.Count != LyricFusionLimits.MaxBurstsPerSystem) ordered = false;
                if (i > 0 && w.start >= e.windows[i - 1].end && w.start - e.windows[i - 1].end < s.restartGap - 1e-4f && e.windows[i - 1].bursts.Count != LyricFusionLimits.MaxBurstsPerSystem) ordered = false;
            }
        T.Ok(ordered, "fusion windows: inside [0, duration], sorted by start; overlap only after a full (8-burst) window");
        T.Ok(plan.emitters.All(e => e.windows.Count >= 1), "fusion windows: every emitter has a window");

        // track positions
        var dustEn = plan.emitters.First(e => e.name == "PF_AppearDust_Original_EN"); var dustJa = plan.emitters.First(e => e.name == "PF_AppearDust_Translation_JA");
        var enEvents = ev.Where(x => x.kind == LyricGpuEventKind.Assembled && x.planTrack == 0).ToList(); var jaEvents = ev.Where(x => x.kind == LyricGpuEventKind.Assembled && x.planTrack == 1).ToList();
        T.Ok(Math.Abs(enEvents[0].position.z) < .1f && Math.Abs(jaEvents[0].position.z - .45f) < .1f, "fusion position: tracks sit at different depths (event data)");
        var appearEn = ev.Where(x => x.kind == LyricGpuEventKind.Appear && x.planTrack == 0).ToList();
        T.Ok(appearEn.Any(x => Math.Abs(x.position.z) > .5f || Math.Abs(x.position.x - enEvents[0].position.x) > 1), "fusion position: raw Appear positions are displaced by the entrance (why the dust uses the Assembled anchor)");
        T.Ok(dustEn.windows.All(w => Math.Abs(w.center.z) < .3f) && dustJa.windows.All(w => Math.Abs(w.center.z - .45f) < .3f), "fusion position: each track's emitter region follows its own track");
        bool contains = true;
        foreach (var e in plan.emitters)
            foreach (var w in e.windows)
                foreach (var burst in w.bursts)
                {
                    var x = ev.First(y => y.kind == e.layer.trigger && y.planTrack == e.planTrack && y.line == burst.line && y.character == burst.character);
                    var pos = x.position;
                    if (e.layer.anchor == LyricParticleAnchor.Assembled) pos = ev.First(y => y.kind == LyricGpuEventKind.Assembled && y.planTrack == x.planTrack && y.line == x.line && y.character == x.character).position;
                    if (Math.Abs(pos.x - w.center.x) > w.halfExtent.x + 1e-4f || Math.Abs(pos.y - w.center.y) > w.halfExtent.y + 1e-4f || Math.Abs(pos.z - w.center.z) > w.halfExtent.z + 1e-4f || !Near(x.time, burst.absolute)) contains = false;
                }
        T.Ok(contains, "fusion position: the region of each window contains the positions of its events");
        T.Ok(plan.emitters.All(e => e.windows.All(w => w.halfExtent.x >= .05f && w.halfExtent.y >= .05f && w.halfExtent.z >= .05f)), "fusion position: semi-axes never collapse");

        // baked keys vs events (one m_IsActive curve per window system)
        bool keysOk = true;
        foreach (var e in plan.emitters)
            foreach (var w in e.windows)
            {
                var active = LyricFusionPlanner.ActiveKeys(w);
                if (LyricFusionPlanner.Eval(active, w.start) != 1 || LyricFusionPlanner.Eval(active, w.end) != 0 || LyricFusionPlanner.Eval(active, w.start - .01f) != (w.start > 0 ? 0 : 1)) keysOk = false;
                foreach (var b in w.bursts) if (LyricFusionPlanner.Eval(active, b.absolute) != 1) keysOk = false;
                if (LyricFusionPlanner.Eval(active, duration + 5) != 0) keysOk = false;
                if (active[0].time != 0 || active[active.Count - 1].value != 0 || active[active.Count - 1].time > duration + 1e-4f) keysOk = false;
                for (int i = 1; i < active.Count; i++) if (active[i].time < active[i - 1].time || active[i].value == active[i - 1].value) keysOk = false;
            }
        T.Ok(keysOk, "fusion keys: every system is on at each of its bursts, off outside its window; keys start at 0, alternate, end inactive within the song");
        T.Ok(plan.emitters.SelectMany(e => e.windows).All(w => w.peakParticles >= w.bursts.Max(b => b.count) && w.peakParticles <= w.bursts.Sum(b => b.count)), "fusion keys: maxParticles per system between one burst and all its bursts");

        // sync: StateAt equals the keys, and the burst fires at the right ParticleSystem time
        int disagree = 0, bursts = 0, burstBad = 0;
        foreach (var e in plan.emitters)
        {
            for (float t = -.3f; t < duration + 1; t += .0371f)
            {
                var st = LyricFusionPlanner.StateAt(e, t);
                bool on = e.windows.Any(w => LyricFusionPlanner.Eval(LyricFusionPlanner.ActiveKeys(w), t) == 1 && t >= 0);
                if (st.active != on && t >= 0) disagree++;
                if (st.active && !Near(st.systemTime, t - e.windows[st.window].start)) disagree++;
            }
            foreach (var w in e.windows) foreach (var b in w.bursts) { bursts++; var st = LyricFusionPlanner.StateAt(w, b.absolute); if (!st.active || !Near(st.systemTime, b.time)) burstBad++; }
        }
        T.Ok(disagree == 0, "fusion sync: StateAt agrees with the baked m_IsActive keys over a time sweep (" + disagree + ")");
        T.Ok(burstBad == 0 && bursts == plan.burstsTotal, "fusion sync: at each event time the emitter is active and its system time equals the burst time");
        // seek mid-window: system time restarts counting from the window start, never from 0 of the song
        var any = plan.emitters.First(e => e.windows.Count > 0).windows[0];
        var emitter0 = plan.emitters.First(e => e.windows.Count > 0);
        T.Ok(Near(LyricFusionPlanner.StateAt(any, any.start + .2f).systemTime, .2f) && !LyricFusionPlanner.StateAt(any, any.end).active && !LyricFusionPlanner.StateAt(any, any.start - .001f).active, "fusion sync: seek inside a window gives the elapsed time of that window; window edges");

        // song end: nothing stays on
        T.Ok(plan.emitters.All(e => !LyricFusionPlanner.StateAt(e, duration).active && !LyricFusionPlanner.StateAt(e, duration + 3).active && e.windows.Last().end <= duration + 1e-4f), "fusion end: all emitters inactive at and after the song end");
        var late = new List<LyricGpuEvent> { Ev(LyricGpuEventKind.Appear, 0, 0, 0, 3), Ev(LyricGpuEventKind.Appear, 0, 0, 1, 4.9995f), Ev(LyricGpuEventKind.Appear, 0, 0, 2, 5), Ev(LyricGpuEventKind.Appear, 0, 0, 3, 7) };
        var lp = LyricFusionPlanner.Plan(late, OneLayer(LyricGpuEventKind.Appear, 5, 3), 5, Names);
        T.Ok(lp.IsValid && lp.emitters.Count == 1 && lp.eventsOutOfRange >= 2 && lp.emitters[0].windows.Last().end <= 5 + 1e-4f && lp.emitters[0].windows.SelectMany(w => w.bursts).All(b => b.absolute < 5 - 1e-3f), "fusion end: events at / after the song end are dropped and counted, windows end by the duration");
        T.Ok(lp.warnings.Any(w => w.Contains("除外")), "fusion end: out-of-range events are reported");
    }

    static void EdgeTests()
    {
        // duplicates
        var one = new List<LyricGpuEvent> { Ev(LyricGpuEventKind.Appear, 0, 0, 0, 1), Ev(LyricGpuEventKind.Appear, 0, 0, 0, 1), Ev(LyricGpuEventKind.Appear, 0, 0, 1, 1), Ev(LyricGpuEventKind.Appear, 0, 0, 0, 1.00001f) };
        var p = LyricFusionPlanner.Plan(one, OneLayer(LyricGpuEventKind.Appear), 5, Names);
        T.Ok(p.duplicatesRemoved == 2 && p.burstsTotal == 2, "fusion duplicates: identical events are baked once (same glyph, kind and time)");
        float duration; LyricGpuLayoutResult layout;
        var ev = DemoEvents(out duration, out layout);
        var doubled = new List<LyricGpuEvent>(ev); doubled.AddRange(ev);
        var s = LyricParticleFusionSettings.CreateDefault();
        var a = LyricFusionPlanner.Plan(ev, s, duration, Names); var b = LyricFusionPlanner.Plan(doubled, s, duration, Names);
        T.Ok(b.duplicatesRemoved == ev.Count && b.burstsTotal == a.burstsTotal && b.emitters.Count == a.emitters.Count, "fusion duplicates: a doubled event list gives the same plan");

        // limits
        var lim = LyricParticleFusionSettings.CreateDefault(); lim.maxBurstsPerEmitter = 10;
        var l1 = LyricFusionPlanner.Plan(ev, lim, duration, Names);
        T.Ok(!l1.IsValid && l1.errors.Any(e => e.Contains("バースト数")), "fusion limits: too many bursts in one emitter is an error (no silent trimming)");
        lim = LyricParticleFusionSettings.CreateDefault(); lim.maxBurstsTotal = 100;
        T.Ok(!LyricFusionPlanner.Plan(ev, lim, duration, Names).IsValid, "fusion limits: total burst limit");
        lim = LyricParticleFusionSettings.CreateDefault(); lim.maxParticlesTotal = 20;
        var l3 = LyricFusionPlanner.Plan(ev, lim, duration, Names);
        T.Ok(!l3.IsValid && l3.errors.Any(e => e.Contains("同時粒子数")), "fusion limits: simultaneous particle limit");
        lim = LyricParticleFusionSettings.CreateDefault(); lim.maxBurstsPerEmitter = 52;
        T.Ok(LyricFusionPlanner.Plan(ev, lim, duration, Names).IsValid, "fusion limits: exactly at the limit is accepted");

        // grouping
        var g = LyricParticleFusionSettings.CreateDefault();
        g.grouping = LyricParticleGrouping.PerLayer; var pl = LyricFusionPlanner.Plan(ev, g, duration, Names);
        g.grouping = LyricParticleGrouping.PerLine; var pn = LyricFusionPlanner.Plan(ev, g, duration, Names);
        T.Ok(pl.emitters.Count == 4 && pn.emitters.Count == 16 && pl.burstsTotal == a.burstsTotal && pn.burstsTotal == a.burstsTotal, "fusion grouping: PerLayer 4 / PerTrack 8 / PerLine 16 emitters, same bursts");
        T.Ok(pn.emitters.All(e => e.line >= 0 && e.planTrack >= 0) && pl.emitters.All(e => e.line < 0 && e.planTrack < 0), "fusion grouping: split keys recorded");
        T.Ok(pl.emitters[0].windows.SelectMany(w => w.bursts).Count() == layout.glyphs.Count, "fusion grouping: PerLayer collects both tracks into one emitter");

        // layer filters
        var f = LyricParticleFusionSettings.CreateDefault();
        f.layers[0].track = 1; f.layers[1].enabled = false; f.layers[2].count = 0;
        var fp = LyricFusionPlanner.Plan(ev, f, duration, Names);
        T.Ok(fp.emitters.All(e => e.layerIndex != 1 && e.layerIndex != 2) && fp.emitters.Where(e => e.layerIndex == 0).All(e => e.planTrack == 1) && fp.emitters.Count(e => e.layerIndex == 0) == 1, "fusion layers: track filter, disabled layer and zero count produce no emitter");
        var asm = OneLayer(LyricGpuEventKind.Assembled, 3, 1, LyricParticleGrouping.PerTrack);
        T.Ok(LyricFusionPlanner.Plan(ev, asm, duration, Names).burstsTotal == layout.glyphs.Count, "fusion layers: any event kind can be assigned (Assembled)");

        // windows
        var s1 = OneLayer(LyricGpuEventKind.Appear, 4, 1.2f);
        var w1 = LyricFusionPlanner.Plan(new List<LyricGpuEvent> { Ev(LyricGpuEventKind.Appear, 0, 0, 0, 2), Ev(LyricGpuEventKind.Appear, 0, 0, 1, 2.5f) }, s1, 20, Names);
        T.Ok(w1.emitters[0].windows.Count == 1 && Near(w1.emitters[0].windows[0].start, 1.9f) && Near(w1.emitters[0].windows[0].end, 2.5f + 1.2f + .05f), "fusion windows: close events share one window [first - lead, last + lifetime]");
        var w2 = LyricFusionPlanner.Plan(new List<LyricGpuEvent> { Ev(LyricGpuEventKind.Appear, 0, 0, 0, 2), Ev(LyricGpuEventKind.Appear, 0, 0, 1, 9) }, s1, 20, Names);
        T.Ok(w2.emitters[0].windows.Count == 2 && w2.emitters[0].windows[1].bursts[0].time < .11f, "fusion windows: distant events restart the emitter (second window counts from its own start)");
        var w3 = LyricFusionPlanner.Plan(new List<LyricGpuEvent> { Ev(LyricGpuEventKind.Appear, 0, 0, 0, 2), Ev(LyricGpuEventKind.Appear, 0, 0, 1, 3.38f) }, s1, 20, Names);   // next window would start 0.03s after the first ends (< restart gap .05)
        var w3b = LyricFusionPlanner.Plan(new List<LyricGpuEvent> { Ev(LyricGpuEventKind.Appear, 0, 0, 0, 2), Ev(LyricGpuEventKind.Appear, 0, 0, 1, 3.5f) }, s1, 20, Names);  // 0.15s gap: separate windows
        T.Ok(w3.emitters[0].windows.Count == 1 && w3b.emitters[0].windows.Count == 2, "fusion windows: windows closer than the restart gap are merged, others stay separate");
        var w4 = LyricFusionPlanner.Plan(new List<LyricGpuEvent> { Ev(LyricGpuEventKind.Appear, 0, 0, 0, 0) }, s1, 20, Names);
        T.Ok(w4.emitters[0].windows[0].start == 0 && w4.emitters[0].windows[0].bursts[0].time == 0 && LyricFusionPlanner.ActiveKeys(w4.emitters[0].windows[0])[0].value == 1, "fusion windows: an event at t=0 starts active at 0 (lead is cut)");

        // peak of alive particles
        var pk = LyricFusionPlanner.Plan(new List<LyricGpuEvent> { Ev(LyricGpuEventKind.Appear, 0, 0, 0, 0), Ev(LyricGpuEventKind.Appear, 0, 0, 1, .5f), Ev(LyricGpuEventKind.Appear, 0, 0, 2, 2) }, OneLayer(LyricGpuEventKind.Appear, 5, 1), 10, Names);
        T.Ok(pk.emitters[0].peakParticles == 10 && pk.peakParticlesGlobal == 10, "fusion peak: overlapping lifetimes add up (5 + 5)");
        var edge = LyricFusionPlanner.Plan(new List<LyricGpuEvent> { Ev(LyricGpuEventKind.Appear, 0, 0, 0, 0), Ev(LyricGpuEventKind.Appear, 0, 0, 1, 1) }, OneLayer(LyricGpuEventKind.Appear, 5, 1), 10, Names);
        T.Ok(edge.emitters[0].peakParticles == 5, "fusion peak: a particle that dies exactly when the next is born does not overlap");
        T.Ok(a.peakParticlesGlobal <= a.sumOfSystemPeaks && a.peakParticlesGlobal > 0, "fusion peak: global peak <= sum of per-system maxParticles");
        T.Ok(a.emitters.All(e => e.peakParticles >= e.layer.count && e.windows.All(w => w.peakParticles >= e.layer.count && w.peakParticles <= e.peakParticles)), "fusion peak: maxParticles per system covers at least one burst and never exceeds its group's peak");

        // nothing to do
        var none = LyricFusionPlanner.Plan(new List<LyricGpuEvent>(), LyricParticleFusionSettings.CreateDefault(), 5, Names);
        T.Ok(none.IsValid && none.emitters.Count == 0 && none.warnings.Count == 1, "fusion plan: no events -> valid empty plan with a warning");
    }

    static void ReportAndIsolationTests()
    {
        float duration; LyricGpuLayoutResult layout;
        var ev = DemoEvents(out duration, out layout);
        var plan = LyricFusionPlanner.Plan(ev, LyricParticleFusionSettings.CreateDefault(), duration, Names);
        var gpu = LyricGpuMetrics.Gpu(layout);
        var r = LyricFusionReport.From(plan, gpu);
        int systems = plan.systemCount;
        T.Ok(r.particleSystems == systems && r.emitterGroups == 8 && r.gpuRenderers == 1 && r.rendererTotal == 1 + systems && r.materials == 2, "fusion report: Particle Systems per window, 1 GPU renderer + one per system, 2 materials");
        T.Ok(r.animationBindings == 2 + systems && r.animationKeyframes == 4 + LyricFusionPlanner.KeyframeCount(plan) && r.bursts == 208 && r.eventsUsed == 208 && r.eventsTotal == ev.Count, "fusion report: bindings 2 + 7 per emitter, keyframes, bursts, events");
        T.Ok(r.peakParticlesGlobal == plan.peakParticlesGlobal && r.maxParticlesSetOnSystems == plan.sumOfSystemPeaks, "fusion report: peak particles");
        T.Ok(!r.measured && r.Format().Contains("算出") && r.Format().Contains("Particle System数（活動窓ごとに1個）\t" + systems), "fusion report: marked as calculated, table rows");

        // GPU lyric output is not affected by planning (same arrays, same events, same metrics)
        var again = LyricGpuLayout.Build(LyricPerformanceExportPlan.Create(LyricPerformanceFromLayout()), new Fake(), new LyricGpuBuildOptions { rebuildAtFraction = LyricGpuDemoData.RebuildAtFraction, rebuildSeconds = LyricGpuDemoData.RebuildSeconds });
        T.Ok(again.groups.Count == layout.groups.Count && again.groups[0].texels.SequenceEqual(layout.groups[0].texels) && again.groups[0].vertices.Length == layout.groups[0].vertices.Length && again.groups[0].indices.SequenceEqual(layout.groups[0].indices), "fusion isolation: GPU lyric mesh and glyph data identical with or without the fusion plan");
        var m2 = LyricGpuMetrics.Gpu(layout);
        T.Ok(m2.renderers == gpu.renderers && m2.animationBindings == 2 && m2.animationKeyframes == 4, "fusion isolation: GPU metrics unchanged (1 renderer, 2 bindings)");

        // manifest
        var man = LyricFusionManifest.From(plan);
        bool same = man.emitters.Count == plan.emitters.Count && Near(man.duration, plan.duration);
        for (int i = 0; same && i < plan.emitters.Count; i++)
        {
            same = man.emitters[i].name == plan.emitters[i].name && man.emitters[i].windows.Count == plan.emitters[i].windows.Count && man.emitters[i].bursts == plan.emitters[i].BurstCount;
            for (float t = 0; same && t < duration; t += .13f) { var a = LyricFusionPlanner.StateAt(plan.emitters[i], t); var b = man.StateAt(man.emitters[i], t); same = a.active == b.active && Near(a.systemTime, b.systemTime); }
        }
        T.Ok(same, "fusion manifest: windows and scrub state equal the plan");

        // existing outputs: the GPU/legacy exporters do not know about fusion; legacy shaders untouched
        string dir = "../../packages/com.menoustore.lyricparticlelive/";
        T.Ok(!File.ReadAllText(dir + "Editor/LyricGpuExporter.cs").Contains("Fusion") && !File.ReadAllText(dir + "Editor/LyricGpuLayout.cs").Contains("Fusion") && !File.ReadAllText(dir + "Shaders/GpuLyric.shader").Contains("Fusion"), "fusion isolation: GPU lyric exporter / layout / shader do not reference fusion");
        T.Ok(!File.ReadAllText(dir + "Editor/LyricPerformanceExporter.cs").Contains("Fusion") && !File.ReadAllText(dir + "Editor/LyricTimelineBuilder.cs").Contains("Fusion"), "fusion isolation: legacy exporter / builder do not reference fusion");
    }

    static LyricPerformance LyricPerformanceFromLayout()
    {
        LyricSong en, ja; return LyricGpuDemoData.Create("Yu Gothic", out en, out ja);
    }


    // ---- Phase B2.1: Unity keeps only 8 bursts per ParticleSystem -> windows are split, nothing is dropped ----
    static List<LyricGpuEvent> Seq(int n, float t0, float dt, int track = 0, int line = 0, float z = 0)
    {
        var l = new List<LyricGpuEvent>();
        for (int i = 0; i < n; i++) l.Add(Ev(LyricGpuEventKind.Appear, track, line, i, t0 + i * dt, i * .1f, 0, z));
        return l;
    }

    static List<string> Identities(IEnumerable<LyricFusionBurst> bursts, int track = 0)
    {
        return bursts.Select(b => track + "|" + b.line + "|" + b.character + "|" + Math.Round(b.absolute * 10000)).OrderBy(x => x, StringComparer.Ordinal).ToList();
    }

    static void SplitTests()
    {
        T.Ok(LyricFusionLimits.MaxBurstsPerSystem == 8, "burst split: the Unity limit constant is 8");
        foreach (int n in new[] { 1, 2, 7, 8 })
        {
            var p = LyricFusionPlanner.Plan(Seq(n, 1, .1f), OneLayer(LyricGpuEventKind.Appear), 20, Names);
            T.Ok(p.IsValid && p.systemCount == 1 && p.emitters[0].windows[0].bursts.Count == n, "burst split: " + n + " events stay in one Particle System");
        }
        foreach (var c in new[] { new[] { 9, 2 }, new[] { 14, 2 }, new[] { 16, 2 }, new[] { 17, 3 }, new[] { 18, 3 } })
        {
            var src = Seq(c[0], 1, .05f);
            var p = LyricFusionPlanner.Plan(src, OneLayer(LyricGpuEventKind.Appear), 30, Names);
            var wins = p.emitters[0].windows;
            T.Ok(p.IsValid && wins.Count == c[1] && wins.All(w => w.bursts.Count <= 8) && wins.Sum(w => w.bursts.Count) == c[0], "burst split: " + c[0] + " events -> " + c[1] + " Particle Systems, none above 8, none lost");
            T.Ok(Identities(wins.SelectMany(w => w.bursts)).SequenceEqual(src.Select(e => "0|" + e.line + "|" + e.character + "|" + Math.Round(e.time * 10000)).OrderBy(x => x, StringComparer.Ordinal)), "burst split: " + c[0] + " events keep every event time");
            T.Ok(wins.All(w => w.bursts.All(b => Near(w.start + b.time, b.absolute) && b.time >= 0)) && p.maxBurstsPerSystem <= 8 && p.eventsMatched == p.burstsTotal && p.burstsTotal == c[0], "burst split: " + c[0] + " relative time = absolute - new window start; counts match");
        }

        // 9 events: 8 + 1, split in time order, each window starts `lead` before ITS first event
        var s9 = Seq(9, 2, .1f); var p9 = LyricFusionPlanner.Plan(s9, OneLayer(LyricGpuEventKind.Appear, 5, 1), 30, Names); var w9 = p9.emitters[0].windows;
        T.Ok(w9[0].bursts.Count == 8 && w9[1].bursts.Count == 1 && Near(w9[0].start, 1.9f) && Near(w9[1].start, 2.8f - .1f) && Near(w9[1].bursts[0].time, .1f), "burst split: 8 + 1, each window starts lead before its own first event");
        // overlap: the first window keeps running while the second starts, so its live particles are not cut
        T.Ok(w9[1].start < w9[0].end && Near(w9[0].end, 2.7f + 1 + .05f) && Near(w9[0].end - w9[0].bursts.Last().absolute, 1.05f), "burst split: windows overlap; the earlier one runs until its last burst + lifetime");
        T.Ok(LyricFusionPlanner.Eval(LyricFusionPlanner.ActiveKeys(w9[0]), 2.9f) == 1 && LyricFusionPlanner.Eval(LyricFusionPlanner.ActiveKeys(w9[1]), 2.9f) == 1 && LyricFusionPlanner.Eval(LyricFusionPlanner.ActiveKeys(w9[0]), w9[0].end) == 0, "burst split: m_IsActive keys of the two windows are independent (both on in the overlap)");
        T.Ok(p9.peakParticlesGlobal == LyricFusionPlanner.Peak(p9.emitters[0].windows.SelectMany(w => w.bursts).Select(b => new[] { b.absolute, b.absolute + 1, (float)b.count }).ToList()), "burst split: particle peak counts the overlap of both windows");

        // long lifetime: particles of the first window outlive the start of later windows
        var longLife = LyricFusionPlanner.Plan(Seq(24, 1, .05f), OneLayer(LyricGpuEventKind.Appear, 3, 6), 30, Names);
        var lw = longLife.emitters[0].windows;
        T.Ok(lw.Count == 3 && lw.All(w => w.bursts.Count == 8) && lw.All(w => Near(w.end, w.bursts.Last().absolute + 6.05f)) && lw[2].start < lw[0].end, "burst split: long lifetime (6s) keeps every window alive until its own particles are gone");
        T.Ok(longLife.emitters[0].peakParticles == 24 * 3, "burst split: long lifetime peak = all particles alive together");

        // many consecutive bursts
        var many = Seq(100, 2, .02f);
        var pm = LyricFusionPlanner.Plan(many, OneLayer(LyricGpuEventKind.Appear, 2, .5f), 30, Names);
        T.Ok(pm.IsValid && pm.systemCount == 13 && pm.burstsTotal == 100 && pm.maxBurstsPerSystem == 8, "burst split: 100 consecutive events -> 13 Particle Systems of at most 8 bursts");
        bool chain = true; var mw = pm.emitters[0].windows;
        for (int i = 1; i < mw.Count; i++) if (!(mw[i].bursts[0].absolute >= mw[i - 1].bursts.Last().absolute)) chain = false;
        T.Ok(chain && Identities(mw.SelectMany(w => w.bursts)).SequenceEqual(Identities(many.Select(e => new LyricFusionBurst { line = e.line, character = e.character, absolute = e.time }))), "burst split: split follows time order, every event kept once");

        // simultaneous events (all glyphs scatter at the line end)
        var sim = new List<LyricGpuEvent>(); for (int i = 0; i < 20; i++) sim.Add(Ev(LyricGpuEventKind.ScatterStart, 0, 0, i, 4, i * .05f, 0, 0));
        var ps = LyricFusionPlanner.Plan(sim, OneLayer(LyricGpuEventKind.ScatterStart, 4, .7f), 30, Names);
        var sw = ps.emitters[0].windows;
        T.Ok(ps.IsValid && sw.Count == 3 && sw.All(w => w.bursts.All(b => Near(b.absolute, 4) && Near(b.time, .1f))) && sw.Select(w => w.start).Distinct().Count() == 1 && sw.Sum(w => w.bursts.Count) == 20, "burst split: 20 simultaneous events -> 3 systems that all fire at the same instant");
        T.Ok(sw[0].center.x < sw[2].center.x && sw[0].halfExtent.x < 1, "burst split: each part gets the region of its own events");
        T.Ok(ps.peakParticlesGlobal == 80, "burst split: simultaneous bursts add up in the peak");

        // end of song
        var near = LyricFusionPlanner.Plan(Seq(20, 4, .2f), OneLayer(LyricGpuEventKind.Appear, 3, 1.5f), 8, Names);
        T.Ok(near.IsValid && near.emitters[0].windows.All(w => w.end <= 8 + 1e-4f && !LyricFusionPlanner.StateAt(w, 8).active && !LyricFusionPlanner.StateAt(w, 9).active) && near.eventsOutOfRange == 0 && near.burstsTotal == 20, "burst split: every split window is inactive at the song end");

        // positions: English / Japanese depth survives the split
        var both = Seq(12, 1, .1f, 0, 0, 0); both.AddRange(Seq(12, 1, .1f, 1, 0, .45f));
        var pb = LyricFusionPlanner.Plan(both, OneLayer(LyricGpuEventKind.Appear, 4, 1, LyricParticleGrouping.PerTrack), 30, Names);
        var en = pb.emitters.First(e => e.planTrack == 0); var ja = pb.emitters.First(e => e.planTrack == 1);
        T.Ok(en.windows.Count == 2 && ja.windows.Count == 2 && en.windows.All(w => Math.Abs(w.center.z) < 1e-4f) && ja.windows.All(w => Math.Abs(w.center.z - .45f) < 1e-4f), "burst split: track depth (EN z=0, JA z=.45) is kept in every split window");
        T.Ok(en.windows[0].center.x < en.windows[1].center.x, "burst split: windows follow the events (later part is further along)");
        var perLayer = LyricFusionPlanner.Plan(both, OneLayer(LyricGpuEventKind.Appear, 4, 1, LyricParticleGrouping.PerLayer), 30, Names);
        T.Ok(perLayer.IsValid && perLayer.systemCount == 3 && perLayer.burstsTotal == 24 && perLayer.emitters[0].windows.All(w => w.bursts.Count <= 8), "burst split: PerLayer merges both tracks first, then splits (24 -> 3)");
        var lines = Seq(10, 1, .1f, 0, 0); lines.AddRange(Seq(10, 6, .1f, 0, 1));
        var perLine = LyricFusionPlanner.Plan(lines, OneLayer(LyricGpuEventKind.Appear, 4, 1, LyricParticleGrouping.PerLine), 30, Names);
        T.Ok(perLine.IsValid && perLine.emitters.Count == 2 && perLine.systemCount == 4 && perLine.emitters.All(e => e.windows.All(w => w.bursts.Count <= 8)) && perLine.burstsTotal == 20, "burst split: PerLine keeps its groups, each split by 8");

        // the demo: all 208 bursts, none above 8, for every grouping
        float duration; LyricGpuLayoutResult layout;
        var ev = DemoEvents(out duration, out layout);
        foreach (var g in new[] { LyricParticleGrouping.PerLayer, LyricParticleGrouping.PerTrack, LyricParticleGrouping.PerLine })
        {
            var s = LyricParticleFusionSettings.CreateDefault(); s.grouping = g;
            var plan = LyricFusionPlanner.Plan(ev, s, duration, Names);
            var expected = new List<string>();
            foreach (var layer in s.layers) foreach (var e in ev.Where(x => x.kind == layer.trigger)) expected.Add(layer.name + "|" + e.line + "|" + e.character + "|" + Math.Round(e.time * 10000));
            expected.Sort(StringComparer.Ordinal);
            var baked = plan.emitters.SelectMany(em => em.windows.SelectMany(w => w.bursts.Select(b => em.layer.name + "|" + b.line + "|" + b.character + "|" + Math.Round(b.absolute * 10000)))).OrderBy(x => x, StringComparer.Ordinal).ToList();
            T.Ok(plan.IsValid && plan.burstsTotal == 208 && plan.eventsMatched == 208 && plan.eventsUsed == 208 && plan.maxBurstsPerSystem <= 8 && plan.emitters.SelectMany(em => em.windows).All(w => w.bursts.Count <= 8), "burst split: demo (" + g + "): all 208 bursts, no system above 8, " + plan.systemCount + " Particle Systems");
            T.Ok(expected.SequenceEqual(baked), "burst split: demo (" + g + "): every event time of every layer is baked exactly once");
            T.Ok(plan.emitters.All(em => em.windows.All(w => !LyricFusionPlanner.StateAt(w, duration).active)) && LyricFusionPlanner.FindBurstLimitViolation(plan) == null, "burst split: demo (" + g + "): all systems inactive at the song end, no limit violation");
        }
        var demoPlan = LyricFusionPlanner.Plan(ev, LyricParticleFusionSettings.CreateDefault(), duration, Names);
        T.Ok(demoPlan.systemCount == 32 && demoPlan.emitters.Count == 8, "burst split: demo PerTrack = 8 groups -> 32 Particle Systems (was 16 with 128 of 208 bursts kept by Unity)");
        // events sit inside their window region after splitting; Japanese keeps its own depth
        bool inside = true;
        foreach (var em in demoPlan.emitters)
            foreach (var w in em.windows)
                foreach (var b in w.bursts)
                {
                    var src = ev.First(y => y.kind == em.layer.trigger && y.planTrack == em.planTrack && y.line == b.line && y.character == b.character);
                    var pos = em.layer.anchor == LyricParticleAnchor.Assembled ? ev.First(y => y.kind == LyricGpuEventKind.Assembled && y.planTrack == src.planTrack && y.line == src.line && y.character == src.character).position : src.position;
                    if (Math.Abs(pos.x - w.center.x) > w.halfExtent.x + 1e-4f || Math.Abs(pos.y - w.center.y) > w.halfExtent.y + 1e-4f || Math.Abs(pos.z - w.center.z) > w.halfExtent.z + 1e-4f) inside = false;
                }
        T.Ok(inside && demoPlan.emitters.Where(em => em.planTrack == 1).All(em => em.windows.All(w => Math.Abs(w.center.z - .45f) < .3f)), "burst split: demo events sit inside their window region, Japanese stays at its own depth");

        // defensive check used by the exporter
        var bad = LyricFusionPlanner.Plan(Seq(8, 1, .1f), OneLayer(LyricGpuEventKind.Appear), 20, Names);
        T.Ok(LyricFusionPlanner.FindBurstLimitViolation(bad) == null, "burst limit check: 8 bursts accepted");
        bad.emitters[0].windows[0].bursts.Add(new LyricFusionBurst { time = .9f, absolute = 2, count = 5 });
        var msg = LyricFusionPlanner.FindBurstLimitViolation(bad);
        T.Ok(msg != null && msg.Contains("9") && msg.Contains("8") && msg.Contains(bad.emitters[0].windows[0].systemName) && msg.Contains("中止"), "burst limit check: 9 bursts is an explicit error naming the system (no trim, no warning)");

        // report: calculated vs measured fields
        var r = LyricFusionReport.From(demoPlan, LyricGpuMetrics.Gpu(layout));
        var text = r.Format();
        T.Ok(r.eventsTotal == ev.Count && r.eventsMatched == 208 && r.eventsUsed == 208 && r.bursts == 208 && r.maxBurstsPerSystem <= 8 && r.missingEvents == 0 && r.particleSystems == demoPlan.systemCount, "burst report: input / matched / used events, planned bursts, systems, max per system, missing = 0 (calculated)");
        T.Ok(r.burstsSet == -1 && r.burstsReadBack == -1 && text.Contains("未実施") && text.Contains("未測定") && text.Contains("最大Burst数 / System") && text.Contains("欠落イベント数") && text.Contains("入力イベント数"), "burst report: Unity-only numbers are shown as not done / not measured, never as measured");
        r.measured = true; r.burstsSet = 208; r.burstsReadBack = 128; r.missingEvents = 208 - 128;
        T.Ok(r.Format().Contains("Unityで読み戻したBurst総数\t128") && r.Format().Contains("欠落イベント数（計画 − 読み戻し）\t80"), "burst report: a truncated read-back (the Unity 8-burst bug) shows up as missing events");
        var gpu2 = LyricGpuMetrics.Gpu(layout);
        T.Ok(gpu2.renderers == 1 && gpu2.animationBindings == 2 && gpu2.animationKeyframes == 4, "burst split: GPU lyric metrics unchanged");
    }

    public static void Run()
    {
        SettingsTests();
        TsvTests();
        PlanTests();
        EdgeTests();
        ReportAndIsolationTests();
        SplitTests();
    }
}
