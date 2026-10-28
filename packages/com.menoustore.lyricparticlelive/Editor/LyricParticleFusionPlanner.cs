using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using UnityEngine;

namespace LyricParticleLive
{
    // Particle Fusion V1 (Phase B2), Unity-independent half 2/2: turns GPU lyric events + direction settings into a BAKED plan:
    // a few emitter GROUPS (layer / track / line), each split in time into activity windows. ONE ParticleSystem is created per window:
    // its region (position + semi-axes) and its burst list are static, only m_IsActive is animated.
    // The plan is data only; LyricParticleFusionBuilder (Unity) writes it into the prefab / AnimationClip. Nothing here is read at runtime.
    //
    // Sync model (see Documentation~/ParticleFusion_V1_JA.md): a ParticleSystem restarts at its own time 0 whenever its GameObject is
    // switched on. Each window therefore starts the system exactly when its first burst is due, and burst times are relative to that start.
    // A lost frame or a mid-song start can misplace particles only inside the current window, never across the whole song.

    public static class LyricFusionLimits
    {
        // Unity 2022.3 keeps only 8 bursts per ParticleSystem (confirmed on 2022.3.22f1): emission.SetBursts silently truncates the rest.
        // The planner splits activity windows so that no window carries more, and the exporter refuses to bake more.
        public const int MaxBurstsPerSystem = 8;
    }

    public struct LyricFusionBurst
    {
        public float time;       // seconds since the window start (= ParticleSystem time)
        public float absolute;   // seconds on the shared _SongTime axis (= the lyric event time)
        public int count;
        public int line, character;   // the lyric glyph this burst belongs to (identity of the source event)
        public Vector3 position;      // D3B-4A: where the source event is (the window region is built from these; a Particle System burst itself has no position)
        public int track;             // D3B-4B: plan track of the glyph (with line / character it identifies the glyph in the layout)
        public float inkTime;         // D3B-4B: the moment whose glyph pose places the ink points (= the event time; for an arrival the Assembled time)
    }

    public sealed class LyricFusionWindow
    {
        public float start, end;                       // _SongTime axis; the emitter is active for start <= t < end
        public Vector3 center, halfExtent;             // region in the output root's space (ellipsoid semi-axes)
        public readonly List<LyricFusionBurst> bursts = new List<LyricFusionBurst>();
        public int peakParticles;                      // maxParticles of this window's ParticleSystem (exact peak of its alive particles)
        public string systemName;                      // GameObject name of the window's ParticleSystem
        public float hdrIntensity;                     // D3B-4A: _HdrIntensity of the window's material; 0 = legacy Additive material
        public bool followColor;                       // Particle Color Follow V1: the window's bursts all come from glyphs of this colour (layer.colorMode == FollowLyric)
        public Color color;                            // the hue (LyricParticleHdr.FollowHue) every burst of a followColor window shares
        public string MaterialKey { get { return LyricParticleHdr.MaterialKey(hdrIntensity); } }
        public float Length { get { return end - start; } }
    }

    public sealed class LyricFusionEmitter
    {
        public string name;
        public int layerIndex;
        public LyricParticleLayer layer;
        public int planTrack = -1, line = -1;          // -1 = not split by track / line
        public readonly List<LyricFusionWindow> windows = new List<LyricFusionWindow>();
        public int particlesPerBurst;                  // layer.count after the thinning entry's countScale
        public int peakParticles;                      // exact peak of simultaneously alive particles of this group (all particles live `lifetime`)
        public int BurstCount { get { int n = 0; foreach (var w in windows) n += w.bursts.Count; return n; } }
        public float MaxWindowLength { get { float m = 0; foreach (var w in windows) m = Mathf.Max(m, w.Length); return m; } }
    }

    public struct LyricFusionState
    {
        public bool active;
        public int window;           // -1 when inactive
        public float systemTime;     // ParticleSystem time to Simulate() to when scrubbing; 0 when inactive
    }

    // Counts for one layer or one track: matched = events that fit the layer (before thinning), omitted = left out by the preset, used = baked as bursts.
    public sealed class LyricFusionStat
    {
        public string name;
        public int index = -1;
        public int matched, omitted, used;
    }

    // D3B-4B Phase 1.2: landing check of one ArriveAtAssembled layer. A particle lives `lifetime`, so it can only land on time when Appear -> Assembled is at least that long.
    public sealed class LyricFusionArrival
    {
        public string layer;
        public float lifetime;
        public int checkedEvents, late, noAssembled;
        public float minGap = float.MaxValue;     // shortest Appear -> Assembled interval among the checked events (s); MaxValue = none had both events
        public float maxDelay;                    // largest (planned landing - Assembled) in seconds
        public const float Tolerance = 2e-3f;     // float noise; anything above this is a real delay
        public bool HasGap { get { return minGap != float.MaxValue; } }
    }

    public sealed class LyricFusionPlan
    {
        public readonly List<LyricFusionArrival> arrival = new List<LyricFusionArrival>();
        public int arrivalLate; public float arrivalMaxDelay, arrivalMinGap = -1;   // totals over all arrival layers (arrivalMinGap -1 = nothing to compare)
        public float duration;
        public readonly List<LyricFusionEmitter> emitters = new List<LyricFusionEmitter>();
        public readonly List<string> errors = new List<string>();
        public readonly List<string> warnings = new List<string>();
        public readonly Dictionary<string, float> assembledAt = new Dictionary<string, float>();   // glyph key -> Assembled time (arrival landing time)
        public int inkSystems, inkGlyphSlots, inkVertices;            // D3B-4B: windows with an ink Mesh, and the sum of their glyph counts (Mesh vertices = slots x inkPoints)
        public float inkMaxSkew;                         // D3B-4B: largest time spread (s) between the glyphs sharing one ink window
        public readonly List<LyricFusionStat> layerStats = new List<LyricFusionStat>();
        public readonly List<LyricFusionStat> trackStats = new List<LyricFusionStat>();
        public LyricParticleBudgetPreset preset;
        public int eventsOmitted;                        // omitted by the budget preset on purpose (0 for Full)
        public int eventsTotal, eventsMatched, eventsUsed, duplicatesRemoved, eventsOutOfRange, burstsTotal, maxBurstsPerSystem;
        public int peakParticlesGlobal, sumOfSystemPeaks, systemCount;
        public int particleMaterials;                    // D3B-4A: distinct particle materials (all legacy windows share one; HDR windows share one per intensity)
        public int hdrSystems;                           // Particle Systems that use the HDR shader
        internal int followMissing;                      // glyphs of FollowLyric layers whose colour is unknown (already reported as errors)
        public int followWindows, followColors;          // Particle Color Follow V1: Particle Systems of FollowLyric layers, and the distinct glyph hues (summed over emitters)
        public bool IsValid { get { return errors.Count == 0; } }

        // Where the events went, per track and per layer. "omitted" = left out on purpose by the budget preset (always 0 for Full).
        public string FormatBreakdown()
        {
            var sb = new StringBuilder();
            sb.Append("プリセット: " + preset + "　対象 " + eventsMatched + " → 省略 " + eventsOmitted + " → 使用 " + eventsUsed + "\n");
            foreach (var t in trackStats) sb.Append("  トラック " + t.name + "\t対象 " + t.matched + "\t省略 " + t.omitted + "\t使用 " + t.used + "\n");
            foreach (var l in layerStats) sb.Append("  レイヤー " + l.name + "\t対象 " + l.matched + "\t省略 " + l.omitted + "\t使用 " + l.used + "\n");
            return sb.ToString();
        }
    }

    public static class LyricFusionTsv
    {
        // Reads LyricGpuEvents.tsv (written by LyricGpuExporter). Editor-time only: the VRChat output never contains or loads this file.
        public static List<LyricGpuEvent> Parse(string tsv, List<string> errors)
        {
            var events = new List<LyricGpuEvent>();
            if (string.IsNullOrEmpty(tsv)) { errors.Add("イベントTSVが空です。"); return events; }
            var rows = tsv.Replace("\r", "").Split('\n');
            if (!rows[0].StartsWith("time_seconds\tevent\ttrack\tline\tcharacter\tx\ty\tz", StringComparison.Ordinal)) { errors.Add("イベントTSVのヘッダーが不正です。"); return events; }
            for (int i = 1; i < rows.Length; i++)
            {
                if (rows[i].Length == 0) continue;
                var f = rows[i].Split('\t');
                float time, x, y, z; int track, line, character; LyricGpuEventKind kind;
                if (f.Length != 8 || !Num(f[0], out time) || !Enum.TryParse(f[1], out kind) || !Enum.IsDefined(typeof(LyricGpuEventKind), kind) ||
                    !int.TryParse(f[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out track) || !int.TryParse(f[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out line) ||
                    !int.TryParse(f[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out character) || !Num(f[5], out x) || !Num(f[6], out y) || !Num(f[7], out z))
                { errors.Add("イベントTSV " + (i + 1) + "行目が不正です。"); continue; }
                events.Add(new LyricGpuEvent { time = time, kind = kind, glyph = -1, planTrack = track, line = line, character = character, position = new Vector3(x, y, z) });
            }
            return events;
        }

        static bool Num(string s, out float v)
        {
            return float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) && !float.IsNaN(v) && !float.IsInfinity(v);
        }
    }

    public static class LyricFusionPlanner
    {
        const float Eps = 1e-3f;

        // events: from LyricGpuEvents.Build or LyricFusionTsv.Parse. trackNames: names of the enabled tracks in export order (planTrack index).
        // Never trims silently: limit violations are errors and the plan is not usable.
        // glyphColors: "planTrack|line|character" -> final glyph colour of the GPU lyric. Needed (and used) only by FollowLyric layers.
        public static LyricFusionPlan Plan(IList<LyricGpuEvent> events, LyricParticleFusionSettings settings, float duration, IList<string> trackNames, IDictionary<string, Color> glyphColors = null)
        {
            var plan = new LyricFusionPlan { duration = duration };
            if (settings == null) { plan.errors.Add("設定がありません。"); return plan; }
            plan.errors.AddRange(settings.Validate());
            if (float.IsNaN(duration) || float.IsInfinity(duration) || !(duration > 0)) plan.errors.Add("曲の長さが不正です。");
            if (events == null) { plan.errors.Add("イベントがありません。"); return plan; }
            if (plan.errors.Count > 0) return plan;

            plan.eventsTotal = events.Count;
            var unique = new List<LyricGpuEvent>(); var seen = new HashSet<string>();
            foreach (var e in events)
            {
                if (float.IsNaN(e.time) || float.IsInfinity(e.time)) { plan.errors.Add("イベント時刻が不正です。"); continue; }
                string key = (int)e.kind + "|" + e.planTrack + "|" + e.line + "|" + e.character + "|" + Math.Round(e.time * 10000);
                if (seen.Add(key)) unique.Add(e); else plan.duplicatesRemoved++;
            }
            if (plan.errors.Count > 0) return plan;

            var assembled = new Dictionary<string, Vector3>();
            var assembledTime = new Dictionary<string, float>(); var appearTime = new Dictionary<string, float>();
            foreach (var e in unique)
            {
                string gk = e.planTrack + "|" + e.line + "|" + e.character;
                if (e.kind == LyricGpuEventKind.Assembled) { assembled[gk] = e.position; assembledTime[gk] = e.time; plan.assembledAt[gk] = e.time; }
                else if (e.kind == LyricGpuEventKind.Appear) appearTime[gk] = e.time;
            }

            plan.preset = settings.budgetPreset;
            var usedNames = new List<string>();
            for (int li = 0; li < settings.layers.Count; li++)
            {
                var layer = settings.layers[li];
                if (!layer.enabled || layer.count <= 0) continue;
                var matched = new List<LyricGpuEvent>();
                foreach (var original in unique)
                {
                    var e = original;
                    Vector3 anchored;
                    if (layer.anchor == LyricParticleAnchor.Assembled && assembled.TryGetValue(e.planTrack + "|" + e.line + "|" + e.character, out anchored)) e.position = anchored;
                    if (e.kind != layer.trigger || (layer.track >= 0 && e.planTrack != layer.track)) continue;
                    if (layer.timing == LyricParticleTiming.ArriveAtAssembled) e.time = ArrivalTime(e, layer, assembledTime, appearTime);
                    if (e.time < -Eps || e.time > duration - Eps) { plan.eventsOutOfRange++; continue; }
                    matched.Add(e);
                }
                plan.eventsMatched += matched.Count;

                // budget preset: deliberate, deterministic thinning. Full (no entry) keeps every event.
                var thinning = LyricFusionBudget.ThinningFor(settings, layer.name);
                var keep = LyricFusionBudget.Select(matched, layer.name, thinning, settings.accents);
                var layerStat = new LyricFusionStat { name = layer.name, index = li, matched = matched.Count };
                var order = new List<string>(); var groups = new Dictionary<string, List<LyricGpuEvent>>();
                for (int i = 0; i < matched.Count; i++)
                {
                    var e = matched[i];
                    var trackStat = TrackStat(plan, e.planTrack, trackNames);
                    trackStat.matched++;
                    if (!keep[i]) { layerStat.omitted++; trackStat.omitted++; plan.eventsOmitted++; continue; }
                    layerStat.used++; trackStat.used++;
                    if (layer.timing == LyricParticleTiming.ArriveAtAssembled) CheckArrival(plan, layer, e, assembledTime, appearTime);
                    string key = settings.grouping == LyricParticleGrouping.PerLayer ? "" : settings.grouping == LyricParticleGrouping.PerTrack ? e.planTrack.ToString("D3") : e.planTrack.ToString("D3") + "_" + e.line.ToString("D3");
                    List<LyricGpuEvent> list;
                    if (!groups.TryGetValue(key, out list)) { list = new List<LyricGpuEvent>(); groups[key] = list; order.Add(key); }
                    list.Add(e);
                }
                plan.layerStats.Add(layerStat);
                order.Sort(StringComparer.Ordinal);
                foreach (var key in order)
                {
                    var list = groups[key];
                    var emitter = new LyricFusionEmitter { layerIndex = li, layer = layer, particlesPerBurst = LyricFusionBudget.ParticlesPerBurst(layer, thinning) };
                    if (settings.grouping != LyricParticleGrouping.PerLayer) emitter.planTrack = list[0].planTrack;
                    if (settings.grouping == LyricParticleGrouping.PerLine) emitter.line = list[0].line;
                    emitter.name = LyricExportNaming.Unique(EmitterName(layer, emitter, trackNames), usedNames);
                    if (layer.colorMode == LyricParticleColorMode.FollowLyric) BuildFollowWindows(emitter, list, settings, duration, plan, glyphColors);
                    else BuildWindows(emitter, list, settings, duration, plan);
                    if (emitter.windows.Count == 0) continue;
                    emitter.peakParticles = Math.Max(1, Peak(Intervals(emitter)));
                    for (int wi = 0; wi < emitter.windows.Count; wi++)
                    {
                        var w = emitter.windows[wi];
                        w.systemName = emitter.windows.Count > 1 ? emitter.name + "_W" + wi.ToString("D2") : emitter.name;
                        var own = new List<float[]>(); foreach (var b in w.bursts) own.Add(new[] { b.absolute, b.absolute + emitter.layer.lifetime, b.count });
                        w.peakParticles = Math.Max(1, Peak(own));
                        plan.sumOfSystemPeaks += w.peakParticles;
                    }
                    plan.emitters.Add(emitter);
                    plan.eventsUsed += emitter.BurstCount;
                    plan.burstsTotal += emitter.BurstCount;
                    plan.systemCount += emitter.windows.Count;
                    foreach (var window in emitter.windows) plan.maxBurstsPerSystem = Math.Max(plan.maxBurstsPerSystem, window.bursts.Count);
                    if (emitter.BurstCount > settings.maxBurstsPerEmitter)
                        plan.errors.Add("エミッター「" + emitter.name + "」のバースト数（" + emitter.BurstCount + "）が上限（" + settings.maxBurstsPerEmitter + "）を超えました。グルーピングを分けるか、粒子演出の対象イベントを減らしてください。");
                }
            }
            var materialKeys = new HashSet<string>();
            foreach (var em in plan.emitters) foreach (var w in em.windows) { materialKeys.Add(w.MaterialKey); if (w.hdrIntensity > 0) plan.hdrSystems++; }
            plan.particleMaterials = materialKeys.Count;
            FinishArrival(plan);
            plan.trackStats.Sort(delegate (LyricFusionStat a, LyricFusionStat b) { return a.index.CompareTo(b.index); });
            if (plan.maxBurstsPerSystem > LyricFusionLimits.MaxBurstsPerSystem) plan.errors.Add("内部エラー：1つのParticle Systemのバースト数（" + plan.maxBurstsPerSystem + "）がUnityの上限（" + LyricFusionLimits.MaxBurstsPerSystem + "）を超えています。");
            if (plan.followMissing == 0 && plan.eventsMatched - plan.eventsOmitted != plan.burstsTotal) plan.errors.Add("内部エラー：粒子演出の対象イベント " + plan.eventsMatched + " 件のうち、プリセットで省略した " + plan.eventsOmitted + " 件を除いてバーストになったのは " + plan.burstsTotal + " 件です（欠落）。");
            if (plan.burstsTotal > settings.maxBurstsTotal) plan.errors.Add("バースト総数（" + plan.burstsTotal + "）が上限（" + settings.maxBurstsTotal + "）を超えました。");
            var all = new List<float[]>();
            foreach (var e in plan.emitters) all.AddRange(Intervals(e));
            plan.peakParticlesGlobal = Peak(all);
            if (plan.peakParticlesGlobal > settings.maxParticlesTotal) plan.errors.Add("同時粒子数の最大見込み（" + plan.peakParticlesGlobal + "）が上限（" + settings.maxParticlesTotal + "）を超えました。粒子数・寿命を下げてください。");
            if (plan.eventsOutOfRange > 0) plan.warnings.Add("曲の長さの外のイベント " + plan.eventsOutOfRange + " 件は粒子演出から除外しました。");
            if (plan.emitters.Count == 0) plan.warnings.Add("粒子演出の対象イベントがありません。");
            if (plan.eventsOmitted > 0) plan.warnings.Add("プリセット「" + settings.budgetPreset + "」により " + plan.eventsOmitted + " / " + plan.eventsMatched + " 件のイベントを意図的に省略しました。");
            if (plan.systemCount > settings.softMaxParticleSystems)
                plan.warnings.Add("Particle System数（" + plan.systemCount + "）が目安（" + settings.softMaxParticleSystems + "）を超えています。演出は自動では削除しません。BalancedまたはLightのプリセット、間引き、グルーピング（PerLayer）、アクセント範囲を見直してください。");
            return plan;
        }

        // Particle Color Follow V1: the events of a FollowLyric emitter are first grouped by the hue of their glyph (same hue = same group, in order of first
        // appearance), then every group is cut into windows exactly like a normal emitter (<= 8 bursts, same lead / gap rules). Events keep their time, position,
        // count and lifetime; only events of different hues end up in different Particle Systems. A glyph without a known colour is an error, never a guess.
        static void BuildFollowWindows(LyricFusionEmitter emitter, List<LyricGpuEvent> list, LyricParticleFusionSettings s, float duration, LyricFusionPlan plan, IDictionary<string, Color> glyphColors)
        {
            var order = new List<string>(); var parts = new Dictionary<string, List<LyricGpuEvent>>(); var hues = new Dictionary<string, Color>();
            var missing = new HashSet<string>();
            foreach (var e in list)
            {
                string gk = e.planTrack + "|" + e.line + "|" + e.character; Color c;
                if (glyphColors == null || !glyphColors.TryGetValue(gk, out c))
                {
                    if (missing.Add(gk)) { plan.followMissing++; plan.errors.Add("レイヤー「" + emitter.layer.name + "」はFollowLyricですが、文字（トラック" + e.planTrack + " / 行" + e.line + " / 文字" + e.character + "）の色を取得できません。"); }
                    continue;
                }
                Color hue = LyricParticleHdr.FollowHue(c); string ck = LyricParticleHdr.ColorKey(hue);
                List<LyricGpuEvent> part;
                if (!parts.TryGetValue(ck, out part)) { part = new List<LyricGpuEvent>(); parts[ck] = part; order.Add(ck); hues[ck] = hue; }
                part.Add(e);
            }
            if (missing.Count > 0) return;
            foreach (string ck in order)
            {
                int before = emitter.windows.Count;
                BuildWindows(emitter, parts[ck], s, duration, plan);
                for (int i = before; i < emitter.windows.Count; i++) { emitter.windows[i].followColor = true; emitter.windows[i].color = hues[ck]; }
            }
            var sorted = emitter.windows.OrderBy(w => w.start).ToList();   // stable: windows of different hues overlap in time
            emitter.windows.Clear(); emitter.windows.AddRange(sorted);
            plan.followWindows += emitter.windows.Count;
            plan.followColors += order.Count;
        }

        // D3B-4A: the burst time that makes the particles of a layer END at the glyph's Assembled time (they live `lifetime`), but never before the
        // glyph's Appear event. A glyph without an Assembled event keeps the trigger time. The event position is NOT changed here (anchor decides that).
        public static float ArrivalTime(LyricGpuEvent e, LyricParticleLayer layer, IDictionary<string, float> assembledTime, IDictionary<string, float> appearTime)
        {
            string gk = e.planTrack + "|" + e.line + "|" + e.character; float assembledAt, appearAt;
            if (!assembledTime.TryGetValue(gk, out assembledAt)) return e.time;
            float t = assembledAt - layer.lifetime;
            if (appearTime.TryGetValue(gk, out appearAt)) t = Mathf.Max(t, appearAt);
            return Mathf.Max(0f, t);
        }

        // The moment whose pose places the ink points of a burst: the Assembled time for an arrival (the particles land when the glyph is complete), else the event time.
        static float InkTime(LyricParticleLayer layer, LyricGpuEvent e, LyricFusionPlan plan)
        {
            float at;
            return layer.timing == LyricParticleTiming.ArriveAtAssembled && plan.assembledAt.TryGetValue(e.planTrack + "|" + e.line + "|" + e.character, out at) ? at : e.time;
        }

        // Planned landing = burst time + lifetime (the Particle System lifetime is fixed per layer). It is late when it falls after the glyph's Assembled time.
        // Missing Assembled: nothing to compare (counted). Missing Appear: the burst is not held back, so no delay can come from it.
        static void CheckArrival(LyricFusionPlan plan, LyricParticleLayer layer, LyricGpuEvent e, IDictionary<string, float> assembledTime, IDictionary<string, float> appearTime)
        {
            LyricFusionArrival a = null;
            foreach (var x in plan.arrival) if (x.layer == layer.name) { a = x; break; }
            if (a == null) { a = new LyricFusionArrival { layer = layer.name, lifetime = layer.lifetime }; plan.arrival.Add(a); }
            string gk = e.planTrack + "|" + e.line + "|" + e.character; float assembledAt, appearAt;
            a.checkedEvents++;
            if (!assembledTime.TryGetValue(gk, out assembledAt)) { a.noAssembled++; return; }
            if (appearTime.TryGetValue(gk, out appearAt)) a.minGap = Mathf.Min(a.minGap, Mathf.Max(0f, assembledAt - appearAt));
            float delay = e.time + layer.lifetime - assembledAt;
            if (delay > LyricFusionArrival.Tolerance) { a.late++; a.maxDelay = Mathf.Max(a.maxDelay, delay); }
        }

        static void FinishArrival(LyricFusionPlan plan)
        {
            foreach (var a in plan.arrival)
            {
                plan.arrivalLate += a.late; plan.arrivalMaxDelay = Mathf.Max(plan.arrivalMaxDelay, a.maxDelay);
                if (a.HasGap) plan.arrivalMinGap = plan.arrivalMinGap < 0 ? a.minGap : Mathf.Min(plan.arrivalMinGap, a.minGap);
                if (a.late > 0)
                    plan.warnings.Add("到着遅延: レイヤー「" + a.layer + "」の寿命（" + a.lifetime.ToString("0.###") + "秒）が、Appear〜Assembledの最短間隔（" + (a.HasGap ? a.minGap.ToString("0.###") : "不明") + "秒）より長いため、" +
                        a.late + " / " + a.checkedEvents + " 件のイベントがAssembledより最大 " + a.maxDelay.ToString("0.###") + " 秒遅れて着地します。寿命を最短間隔以下にするか、遅れを許容してください（自動では短縮しません）。");
                if (a.noAssembled > 0) plan.warnings.Add("到着確認不可: レイヤー「" + a.layer + "」の " + a.noAssembled + " 件はAssembledイベントがなく、発生時刻はトリガーのままです。");
            }
        }

        static LyricFusionStat TrackStat(LyricFusionPlan plan, int track, IList<string> trackNames)
        {
            foreach (var t in plan.trackStats) if (t.index == track) return t;
            var stat = new LyricFusionStat { index = track, name = trackNames != null && track >= 0 && track < trackNames.Count ? trackNames[track] : "T" + track };
            plan.trackStats.Add(stat);
            return stat;
        }

        static string EmitterName(LyricParticleLayer layer, LyricFusionEmitter e, IList<string> trackNames)
        {
            string n = "PF_" + LyricExportNaming.Sanitize(layer.name, "Layer");
            if (e.planTrack >= 0) n += "_" + LyricExportNaming.Sanitize(trackNames != null && e.planTrack < trackNames.Count ? trackNames[e.planTrack] : "T" + e.planTrack, "T" + e.planTrack);
            if (e.line >= 0) n += "_L" + e.line.ToString("D3");
            return n;
        }

        // Activity windows. Events are first clustered in time ([first - lead, last + lifetime]; clusters closer than restartGap are one), then
        // each cluster is cut into windows of at most LyricFusionLimits.MaxBurstsPerSystem events in time order. Nothing is dropped and no
        // event time changes: a window starts `lead` before ITS first event and ends `lifetime` after ITS last event, so a window that is
        // followed by another one of the same cluster simply keeps running (the two ParticleSystems overlap in time and the particles of
        // the earlier one are never cut short).
        static void BuildWindows(LyricFusionEmitter emitter, List<LyricGpuEvent> events, LyricParticleFusionSettings s, float duration, LyricFusionPlan plan)
        {
            events.Sort(delegate (LyricGpuEvent a, LyricGpuEvent b)
            {
                int c = a.time.CompareTo(b.time);
                if (c != 0) return c;
                c = a.line.CompareTo(b.line);
                return c != 0 ? c : a.character.CompareTo(b.character);
            });
            float tail = emitter.layer.lifetime + .05f;
            var current = new List<LyricGpuEvent>(); float ce = 0;
            foreach (var e in events)
            {
                float ws = e.time - s.leadSeconds, we = e.time + tail;
                if (current.Count > 0 && ws <= ce + s.restartGap + s.mergeIdleGap) { ce = Mathf.Max(ce, we); current.Add(e); continue; }
                if (current.Count > 0) Split(emitter, current, tail, s, duration, plan);
                current = new List<LyricGpuEvent> { e }; ce = we;
            }
            if (current.Count > 0) Split(emitter, current, tail, s, duration, plan);
        }

        static string GlyphKeyOf(LyricGpuEvent e) { return e.planTrack + "|" + e.line + "|" + e.character; }   // same key as LyricInkSampler.GlyphKey of the glyph

        static void Split(LyricFusionEmitter emitter, List<LyricGpuEvent> cluster, float tail, LyricParticleFusionSettings s, float duration, LyricFusionPlan plan)
        {
            // Chunks of at most 8 events (Unity's burst limit) in time order; with layer.maxSpan > 0 a chunk is also closed before an event that would
            // stretch its region wider than that, so that a window never covers glyphs far apart (D3B-4A). maxSpan == 0 gives the B2 chunks exactly.
            float maxSpan = emitter.layer.maxSpan;
            int i = 0;
            while (i < cluster.Count)
            {
                int n = 1;
                var lo = cluster[i].position; var hi = lo;
                while (n < LyricFusionLimits.MaxBurstsPerSystem && i + n < cluster.Count)
                {
                    var p = cluster[i + n].position;
                    var nlo = new Vector3(Mathf.Min(lo.x, p.x), Mathf.Min(lo.y, p.y), Mathf.Min(lo.z, p.z));
                    var nhi = new Vector3(Mathf.Max(hi.x, p.x), Mathf.Max(hi.y, p.y), Mathf.Max(hi.z, p.z));
                    if (maxSpan > 0 && (nhi.x - nlo.x > maxSpan || nhi.y - nlo.y > maxSpan || nhi.z - nlo.z > maxSpan)) break;
                    if (emitter.layer.shape == LyricParticleShape.InkMesh && cluster[i + n].time - cluster[i].time > emitter.layer.inkTimeTolerance + 1e-4f) break;   // one Mesh serves one moment
                    if (emitter.layer.shape == LyricParticleShape.InkMesh && emitter.layer.inkPerGlyph && GlyphKeyOf(cluster[i + n]) != GlyphKeyOf(cluster[i])) break;   // one glyph per Mesh: its bursts emit from its own ink
                    lo = nlo; hi = nhi; n++;
                }
                var chunk = cluster.GetRange(i, n);
                Close(emitter, chunk, chunk[0].time - s.leadSeconds, chunk[n - 1].time + tail, s, duration, plan);
                i += n;
            }
        }

        static void Close(LyricFusionEmitter emitter, List<LyricGpuEvent> events, float start, float end, LyricParticleFusionSettings s, float duration, LyricFusionPlan plan)
        {
            var w = new LyricFusionWindow { start = Mathf.Max(0, start), end = Mathf.Min(duration, end) };
            var lo = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue); var hi = new Vector3(-float.MaxValue, -float.MaxValue, -float.MaxValue);
            foreach (var e in events)
            {
                if (e.time >= w.end - Eps) { plan.eventsOutOfRange++; continue; }   // would burst after the emitter is switched off
                w.bursts.Add(new LyricFusionBurst { time = e.time - w.start, absolute = e.time, count = emitter.particlesPerBurst, line = e.line, character = e.character, position = e.position, track = e.planTrack, inkTime = InkTime(emitter.layer, e, plan) });
                lo = new Vector3(Mathf.Min(lo.x, e.position.x), Mathf.Min(lo.y, e.position.y), Mathf.Min(lo.z, e.position.z));
                hi = new Vector3(Mathf.Max(hi.x, e.position.x), Mathf.Max(hi.y, e.position.y), Mathf.Max(hi.z, e.position.z));
            }
            if (w.bursts.Count == 0) return;
            if (emitter.layer.shape == LyricParticleShape.InkMesh)
            {
                float lo2 = float.MaxValue, hi2 = -float.MaxValue; var glyphKeys = new HashSet<string>();
                foreach (var b in w.bursts) { lo2 = Mathf.Min(lo2, b.inkTime); hi2 = Mathf.Max(hi2, b.inkTime); glyphKeys.Add(b.track + "|" + b.line + "|" + b.character); }
                plan.inkSystems++; plan.inkGlyphSlots += glyphKeys.Count; plan.inkVertices += glyphKeys.Count * emitter.layer.inkPoints; plan.inkMaxSkew = Mathf.Max(plan.inkMaxSkew, hi2 - lo2);
            }
            w.hdrIntensity = LyricParticleHdr.WindowIntensity(emitter.layer, s.accents, w.bursts);
            float pad = s.regionPadding * emitter.layer.spread;
            w.center = new Vector3((lo.x + hi.x) / 2, (lo.y + hi.y) / 2, (lo.z + hi.z) / 2);
            w.halfExtent = new Vector3(Mathf.Max(.05f, (hi.x - lo.x) / 2 + pad), Mathf.Max(.05f, (hi.y - lo.y) / 2 + pad), Mathf.Max(.05f, (hi.z - lo.z) / 2 + pad));
            emitter.windows.Add(w);
        }

        // (start, end, count) of every burst: all particles of a burst live exactly `lifetime` at most.
        static List<float[]> Intervals(LyricFusionEmitter e)
        {
            var list = new List<float[]>();
            foreach (var w in e.windows) foreach (var b in w.bursts) list.Add(new[] { b.absolute, b.absolute + e.layer.lifetime, b.count });
            return list;
        }

        // Exact maximum of simultaneously alive particles (a particle emitted at t is gone at t + lifetime).
        public static int Peak(List<float[]> intervals)
        {
            var points = new List<float[]>();
            foreach (var i in intervals) { points.Add(new[] { i[0], i[2] }); points.Add(new[] { i[1], -i[2] }); }
            points.Sort(delegate (float[] a, float[] b) { int c = a[0].CompareTo(b[0]); return c != 0 ? c : a[1].CompareTo(b[1]); });
            float run = 0, max = 0;
            foreach (var p in points) { run += p[1]; max = Mathf.Max(max, run); }
            return (int)Math.Round(max);
        }

        // ---- sync helpers -------------------------------------------------------------------------------------------------------

        // Defensive check shared by the exporter: null when every window respects the Unity burst limit, otherwise an explicit error text.
        // Unity truncates silently, so a violation must stop the export instead of being trimmed or reported as a warning.
        public static string FindBurstLimitViolation(LyricFusionPlan plan)
        {
            foreach (var emitter in plan.emitters)
                foreach (var window in emitter.windows)
                    if (window.bursts.Count > LyricFusionLimits.MaxBurstsPerSystem)
                        return "Particle System「" + window.systemName + "」のバースト数（" + window.bursts.Count + "）がUnityの上限（" + LyricFusionLimits.MaxBurstsPerSystem +
                            "）を超えています。このまま焼き込むと後半のイベントの粒子が出なくなるため、出力を中止しました（活動窓の分割に不具合があります）。";
            return null;
        }

        // State of ONE window's ParticleSystem at time t (what its m_IsActive curve and the Editor scrub preview describe).
        public static LyricFusionState StateAt(LyricFusionWindow w, float t)
        {
            return t >= w.start && t < w.end ? new LyricFusionState { active = true, window = 0, systemTime = t - w.start } : new LyricFusionState { active = false, window = -1 };
        }

        // The group's most recently started active window (windows of one group may overlap when a burst-limit split continues a window).
        public static LyricFusionState StateAt(LyricFusionEmitter e, float t)
        {
            int best = -1;
            for (int i = 0; i < e.windows.Count; i++)
                if (t >= e.windows[i].start && t < e.windows[i].end && (best < 0 || e.windows[i].start >= e.windows[best].start)) best = i;
            return best < 0 ? new LyricFusionState { active = false, window = -1 } : new LyricFusionState { active = true, window = best, systemTime = t - e.windows[best].start };
        }

        // Stepped (constant tangent) keys of one window's m_IsActive curve: inactive from 0, active for [start, end), inactive again.
        public static List<ClipKey> ActiveKeys(LyricFusionWindow w)
        {
            var keys = new List<ClipKey>();
            if (w.start > 0) keys.Add(new ClipKey(0, 0));
            keys.Add(new ClipKey(w.start, 1));
            keys.Add(new ClipKey(w.end, 0));
            return keys;
        }

        // Stepped evaluation of baked keys (last key at or before t).
        public static float Eval(IList<ClipKey> keys, float t)
        {
            float v = keys.Count > 0 ? keys[0].value : 0;
            foreach (var k in keys) { if (k.time <= t) v = k.value; else break; }
            return v;
        }

        public static int KeyframeCount(LyricFusionPlan plan)
        {
            int n = 0;
            foreach (var e in plan.emitters) foreach (var w in e.windows) n += ActiveKeys(w).Count;
            return n;
        }
    }

    // Written next to the prefab for the Editor scrub preview and for reading back what was baked. Never part of the VRChat output logic.
    [Serializable]
    public class LyricFusionManifestWindow { public string systemName; public float start, end; public Vector3 center, halfExtent; public int bursts; public float hdrIntensity; }

    [Serializable]
    public class LyricFusionManifestEmitter { public string name, layer; public int bursts, peakParticles; public List<LyricFusionManifestWindow> windows = new List<LyricFusionManifestWindow>(); }

    [Serializable]
    public class LyricFusionManifest
    {
        public float duration;
        public List<LyricFusionManifestEmitter> emitters = new List<LyricFusionManifestEmitter>();

        public static LyricFusionManifest From(LyricFusionPlan plan)
        {
            var m = new LyricFusionManifest { duration = plan.duration };
            foreach (var e in plan.emitters)
            {
                var me = new LyricFusionManifestEmitter { name = e.name, layer = e.layer.name, bursts = e.BurstCount, peakParticles = e.peakParticles };
                foreach (var w in e.windows) me.windows.Add(new LyricFusionManifestWindow { systemName = w.systemName, start = w.start, end = w.end, center = w.center, halfExtent = LyricParticleHdr.WindowScale(w, e.layer), bursts = w.bursts.Count, hdrIntensity = w.hdrIntensity });
                m.emitters.Add(me);
            }
            return m;
        }

        // Same rule as LyricFusionPlanner.StateAt(emitter): the most recently started active window.
        public LyricFusionState StateAt(LyricFusionManifestEmitter e, float t)
        {
            int best = -1;
            for (int i = 0; i < e.windows.Count; i++)
                if (t >= e.windows[i].start && t < e.windows[i].end && (best < 0 || e.windows[i].start >= e.windows[best].start)) best = i;
            return best < 0 ? new LyricFusionState { active = false, window = -1 } : new LyricFusionState { active = true, window = best, systemTime = t - e.windows[best].start };
        }
    }

    // Counts of the fused output (GPU lyric + particles). Derived from the plan, so they are calculated values until read back in Unity.
    public sealed class LyricFusionReport
    {
        public bool measured;
        public int inkSystems, inkVertices = -1, inkMeshes;      // D3B-4B: windows emitting from an ink Mesh / Mesh vertices (set after baking) / Mesh assets
        public int arrivalLate; public float arrivalMaxDelay, arrivalMinGap = -1;   // D3B-4B 1.2: late landings / largest delay (s) / shortest Appear -> Assembled gap (-1 = none)
        public int hdrSystems;                              // D3B-4A: Particle Systems that use the HDR shader
        public int particleSystems, gpuRenderers, particleRenderers, rendererTotal, materials, animationBindings, animationKeyframes;
        public int emitterGroups, peakParticlesGlobal, maxParticlesSetOnSystems, bursts, eventsTotal, eventsMatched, eventsOmitted, eventsUsed, assetFiles, maxBurstsPerSystem;
        public LyricParticleBudgetPreset preset;
        public int burstsSet = -1, burstsReadBack = -1;     // -1 = not done (needs Unity); filled in by the exporter
        public int missingEvents;                            // matched events that did not become a burst (calculated) / planned bursts missing after read-back (measured)

        public static LyricFusionReport From(LyricFusionPlan plan, LyricGpuMetrics gpu)
        {
            var r = new LyricFusionReport
            {
                particleSystems = plan.systemCount, emitterGroups = plan.emitters.Count, gpuRenderers = gpu.renderers, particleRenderers = plan.systemCount,
                peakParticlesGlobal = plan.peakParticlesGlobal, maxParticlesSetOnSystems = plan.sumOfSystemPeaks, bursts = plan.burstsTotal,
                eventsTotal = plan.eventsTotal, eventsMatched = plan.eventsMatched, eventsOmitted = plan.eventsOmitted, preset = plan.preset, eventsUsed = plan.eventsUsed,
                maxBurstsPerSystem = plan.maxBurstsPerSystem, missingEvents = plan.eventsMatched - plan.eventsOmitted - plan.burstsTotal
            };
            r.rendererTotal = r.gpuRenderers + r.particleRenderers;
            r.materials = gpu.materials + plan.particleMaterials;                              // one per distinct HDR intensity, plus one shared legacy material
            r.animationBindings = gpu.animationBindings + plan.systemCount;                 // one m_IsActive curve per ParticleSystem
            r.animationKeyframes = gpu.animationKeyframes + LyricFusionPlanner.KeyframeCount(plan);
            r.inkSystems = plan.inkSystems; r.inkVertices = plan.inkVertices;
            r.assetFiles = gpu.assetFiles + (plan.systemCount > 0 ? 2 + plan.particleMaterials + plan.inkSystems : 1);   // + particle texture, materials, manifest (or manifest only)
            r.hdrSystems = plan.hdrSystems;
            r.arrivalLate = plan.arrivalLate; r.arrivalMaxDelay = plan.arrivalMaxDelay; r.arrivalMinGap = plan.arrivalMinGap;
            return r;
        }

        public string Format()
        {
            var sb = new StringBuilder();
            sb.Append("Particle Fusion V1 " + (measured ? "（実測）" : "（算出）") + "\n");
            Row(sb, "Particle System数（活動窓ごとに1個）", particleSystems); Row(sb, "  エミッターグループ数（レイヤー×トラック/行）", emitterGroups);
            Row(sb, "Renderer総数（GPU文字 + 粒子）", rendererTotal); Row(sb, "  うちGPU文字MeshRenderer", gpuRenderers); Row(sb, "  うちParticleSystemRenderer", particleRenderers);
            Row(sb, "Ink Mesh発生のParticle System", inkSystems); Row(sb, "  Inkメッシュ頂点数（" + (measured ? "読み戻し" : "算出") + "）", inkVertices, "未算出");
            if (arrivalMinGap >= 0 || arrivalLate > 0)
                sb.Append("到着チェック\t最短Appear〜Assembled " + (arrivalMinGap < 0 ? "不明" : arrivalMinGap.ToString("0.###") + "秒") + "　遅延イベント " + arrivalLate + "　最大遅延 " + arrivalMaxDelay.ToString("0.###") + "秒\n");
            Row(sb, "Material数", materials); Row(sb, "  うちHDR粒子シェーダーを使うParticle System", hdrSystems);
            Row(sb, "Animation Binding数", animationBindings); Row(sb, "キーフレーム数", animationKeyframes);
            Row(sb, "最大同時粒子数（全体の見込み）", peakParticlesGlobal); Row(sb, "各システムのmaxParticles合計（上限設定の和）", maxParticlesSetOnSystems);
            sb.Append("出力プリセット\t" + preset + "\n");
            Row(sb, "入力イベント数（TSV）", eventsTotal); Row(sb, "粒子演出の対象イベント数", eventsMatched); Row(sb, "プリセットによる省略イベント数（意図的）", eventsOmitted); Row(sb, "実際に使用するイベント数", eventsUsed);
            Row(sb, "計画Burst総数", bursts); Row(sb, "最大Burst数 / System（Unity上限 " + LyricFusionLimits.MaxBurstsPerSystem + "）", maxBurstsPerSystem);
            Row(sb, "Exporterが設定したBurst総数", burstsSet, "未実施（Unityで出力した時のみ）");
            Row(sb, "Unityで読み戻したBurst総数", burstsReadBack, "未測定（Unityで出力した時のみ）");
            Row(sb, "欠落イベント数" + (burstsReadBack >= 0 ? "（計画 − 読み戻し）" : "（計画上。読み戻しは未測定）"), missingEvents);
            Row(sb, "アセットファイル数(.meta除く)", assetFiles);
            return sb.ToString();
        }

        static void Row(StringBuilder sb, string name, int v) { sb.Append(name + "\t" + v + "\n"); }
        static void Row(StringBuilder sb, string name, int v, string unset) { sb.Append(name + "\t" + (v < 0 ? unset : v.ToString()) + "\n"); }
    }
}
