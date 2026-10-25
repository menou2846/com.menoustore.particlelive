using System;
using System.Collections.Generic;
using System.Globalization;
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

    public struct LyricFusionBurst
    {
        public float time;       // seconds since the window start (= ParticleSystem time)
        public float absolute;   // seconds on the shared _SongTime axis (= the lyric event time)
        public int count;
    }

    public sealed class LyricFusionWindow
    {
        public float start, end;                       // _SongTime axis; the emitter is active for start <= t < end
        public Vector3 center, halfExtent;             // region in the output root's space (ellipsoid semi-axes)
        public readonly List<LyricFusionBurst> bursts = new List<LyricFusionBurst>();
        public int peakParticles;                      // maxParticles of this window's ParticleSystem (exact peak of its alive particles)
        public string systemName;                      // GameObject name of the window's ParticleSystem
        public float Length { get { return end - start; } }
    }

    public sealed class LyricFusionEmitter
    {
        public string name;
        public int layerIndex;
        public LyricParticleLayer layer;
        public int planTrack = -1, line = -1;          // -1 = not split by track / line
        public readonly List<LyricFusionWindow> windows = new List<LyricFusionWindow>();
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

    public sealed class LyricFusionPlan
    {
        public float duration;
        public readonly List<LyricFusionEmitter> emitters = new List<LyricFusionEmitter>();
        public readonly List<string> errors = new List<string>();
        public readonly List<string> warnings = new List<string>();
        public int eventsTotal, eventsUsed, duplicatesRemoved, eventsOutOfRange, burstsTotal;
        public int peakParticlesGlobal, sumOfSystemPeaks, systemCount;
        public bool IsValid { get { return errors.Count == 0; } }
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
        public static LyricFusionPlan Plan(IList<LyricGpuEvent> events, LyricParticleFusionSettings settings, float duration, IList<string> trackNames)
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
            foreach (var e in unique) if (e.kind == LyricGpuEventKind.Assembled) assembled[e.planTrack + "|" + e.line + "|" + e.character] = e.position;

            var usedNames = new List<string>();
            for (int li = 0; li < settings.layers.Count; li++)
            {
                var layer = settings.layers[li];
                if (!layer.enabled || layer.count <= 0) continue;
                var order = new List<string>(); var groups = new Dictionary<string, List<LyricGpuEvent>>();
                foreach (var original in unique)
                {
                    var e = original;
                    Vector3 anchored;
                    if (layer.anchor == LyricParticleAnchor.Assembled && assembled.TryGetValue(e.planTrack + "|" + e.line + "|" + e.character, out anchored)) e.position = anchored;
                    if (e.kind != layer.trigger || (layer.track >= 0 && e.planTrack != layer.track)) continue;
                    if (e.time < -Eps || e.time > duration - Eps) { plan.eventsOutOfRange++; continue; }
                    string key = settings.grouping == LyricParticleGrouping.PerLayer ? "" : settings.grouping == LyricParticleGrouping.PerTrack ? e.planTrack.ToString("D3") : e.planTrack.ToString("D3") + "_" + e.line.ToString("D3");
                    List<LyricGpuEvent> list;
                    if (!groups.TryGetValue(key, out list)) { list = new List<LyricGpuEvent>(); groups[key] = list; order.Add(key); }
                    list.Add(e);
                }
                order.Sort(StringComparer.Ordinal);
                foreach (var key in order)
                {
                    var list = groups[key];
                    var emitter = new LyricFusionEmitter { layerIndex = li, layer = layer };
                    if (settings.grouping != LyricParticleGrouping.PerLayer) emitter.planTrack = list[0].planTrack;
                    if (settings.grouping == LyricParticleGrouping.PerLine) emitter.line = list[0].line;
                    emitter.name = LyricExportNaming.Unique(EmitterName(layer, emitter, trackNames), usedNames);
                    BuildWindows(emitter, list, settings, duration, plan);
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
                    if (emitter.BurstCount > settings.maxBurstsPerEmitter)
                        plan.errors.Add("エミッター「" + emitter.name + "」のバースト数（" + emitter.BurstCount + "）が上限（" + settings.maxBurstsPerEmitter + "）を超えました。グルーピングを分けるか、粒子演出の対象イベントを減らしてください。");
                }
            }
            if (plan.burstsTotal > settings.maxBurstsTotal) plan.errors.Add("バースト総数（" + plan.burstsTotal + "）が上限（" + settings.maxBurstsTotal + "）を超えました。");
            var all = new List<float[]>();
            foreach (var e in plan.emitters) all.AddRange(Intervals(e));
            plan.peakParticlesGlobal = Peak(all);
            if (plan.peakParticlesGlobal > settings.maxParticlesTotal) plan.errors.Add("同時粒子数の最大見込み（" + plan.peakParticlesGlobal + "）が上限（" + settings.maxParticlesTotal + "）を超えました。粒子数・寿命を下げてください。");
            if (plan.eventsOutOfRange > 0) plan.warnings.Add("曲の長さの外のイベント " + plan.eventsOutOfRange + " 件は粒子演出から除外しました。");
            if (plan.emitters.Count == 0) plan.warnings.Add("粒子演出の対象イベントがありません。");
            return plan;
        }

        static string EmitterName(LyricParticleLayer layer, LyricFusionEmitter e, IList<string> trackNames)
        {
            string n = "PF_" + LyricExportNaming.Sanitize(layer.name, "Layer");
            if (e.planTrack >= 0) n += "_" + LyricExportNaming.Sanitize(trackNames != null && e.planTrack < trackNames.Count ? trackNames[e.planTrack] : "T" + e.planTrack, "T" + e.planTrack);
            if (e.line >= 0) n += "_L" + e.line.ToString("D3");
            return n;
        }

        // Activity windows: [first burst - lead, last burst + lifetime]; overlapping / nearly touching windows are merged so that an emitter
        // is never asked to restart without one inactive moment in between.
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
            var current = new List<LyricGpuEvent>(); float cs = 0, ce = 0;
            foreach (var e in events)
            {
                float ws = e.time - s.leadSeconds, we = e.time + tail;
                if (current.Count > 0 && ws <= ce + s.restartGap) { ce = Mathf.Max(ce, we); current.Add(e); continue; }
                if (current.Count > 0) Close(emitter, current, cs, ce, s, duration, plan);
                current = new List<LyricGpuEvent> { e }; cs = ws; ce = we;
            }
            if (current.Count > 0) Close(emitter, current, cs, ce, s, duration, plan);
        }

        static void Close(LyricFusionEmitter emitter, List<LyricGpuEvent> events, float start, float end, LyricParticleFusionSettings s, float duration, LyricFusionPlan plan)
        {
            var w = new LyricFusionWindow { start = Mathf.Max(0, start), end = Mathf.Min(duration, end) };
            var lo = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue); var hi = new Vector3(-float.MaxValue, -float.MaxValue, -float.MaxValue);
            foreach (var e in events)
            {
                if (e.time >= w.end - Eps) { plan.eventsOutOfRange++; continue; }   // would burst after the emitter is switched off
                w.bursts.Add(new LyricFusionBurst { time = e.time - w.start, absolute = e.time, count = emitter.layer.count });
                lo = new Vector3(Mathf.Min(lo.x, e.position.x), Mathf.Min(lo.y, e.position.y), Mathf.Min(lo.z, e.position.z));
                hi = new Vector3(Mathf.Max(hi.x, e.position.x), Mathf.Max(hi.y, e.position.y), Mathf.Max(hi.z, e.position.z));
            }
            if (w.bursts.Count == 0) return;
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

        // What the baked keys describe at time t (also what the Editor scrub preview reproduces with ParticleSystem.Simulate).
        public static LyricFusionState StateAt(LyricFusionEmitter e, float t)
        {
            for (int i = 0; i < e.windows.Count; i++)
                if (t >= e.windows[i].start && t < e.windows[i].end) return new LyricFusionState { active = true, window = i, systemTime = t - e.windows[i].start };
            return new LyricFusionState { active = false, window = -1 };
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
    public class LyricFusionManifestWindow { public string systemName; public float start, end; public Vector3 center, halfExtent; public int bursts; }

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
                foreach (var w in e.windows) me.windows.Add(new LyricFusionManifestWindow { systemName = w.systemName, start = w.start, end = w.end, center = w.center, halfExtent = w.halfExtent, bursts = w.bursts.Count });
                m.emitters.Add(me);
            }
            return m;
        }

        public LyricFusionState StateAt(LyricFusionManifestEmitter e, float t)
        {
            for (int i = 0; i < e.windows.Count; i++)
                if (t >= e.windows[i].start && t < e.windows[i].end) return new LyricFusionState { active = true, window = i, systemTime = t - e.windows[i].start };
            return new LyricFusionState { active = false, window = -1 };
        }
    }

    // Counts of the fused output (GPU lyric + particles). Derived from the plan, so they are calculated values until read back in Unity.
    public sealed class LyricFusionReport
    {
        public bool measured;
        public int particleSystems, gpuRenderers, particleRenderers, rendererTotal, materials, animationBindings, animationKeyframes;
        public int emitterGroups, peakParticlesGlobal, maxParticlesSetOnSystems, bursts, eventsTotal, eventsUsed, assetFiles;

        public static LyricFusionReport From(LyricFusionPlan plan, LyricGpuMetrics gpu)
        {
            var r = new LyricFusionReport
            {
                particleSystems = plan.systemCount, emitterGroups = plan.emitters.Count, gpuRenderers = gpu.renderers, particleRenderers = plan.systemCount,
                peakParticlesGlobal = plan.peakParticlesGlobal, maxParticlesSetOnSystems = plan.sumOfSystemPeaks, bursts = plan.burstsTotal,
                eventsTotal = plan.eventsTotal, eventsUsed = plan.eventsUsed
            };
            r.rendererTotal = r.gpuRenderers + r.particleRenderers;
            r.materials = gpu.materials + (plan.systemCount > 0 ? 1 : 0);
            r.animationBindings = gpu.animationBindings + plan.systemCount;                 // one m_IsActive curve per ParticleSystem
            r.animationKeyframes = gpu.animationKeyframes + LyricFusionPlanner.KeyframeCount(plan);
            r.assetFiles = gpu.assetFiles + (plan.systemCount > 0 ? 3 : 1);               // + particle texture, material, manifest (or manifest only)
            return r;
        }

        public string Format()
        {
            var sb = new StringBuilder();
            sb.Append("Particle Fusion V1 " + (measured ? "（実測）" : "（算出）") + "\n");
            Row(sb, "Particle System数（活動窓ごとに1個）", particleSystems); Row(sb, "  エミッターグループ数（レイヤー×トラック/行）", emitterGroups);
            Row(sb, "Renderer総数（GPU文字 + 粒子）", rendererTotal); Row(sb, "  うちGPU文字MeshRenderer", gpuRenderers); Row(sb, "  うちParticleSystemRenderer", particleRenderers);
            Row(sb, "Material数", materials);
            Row(sb, "Animation Binding数", animationBindings); Row(sb, "キーフレーム数", animationKeyframes);
            Row(sb, "最大同時粒子数（全体の見込み）", peakParticlesGlobal); Row(sb, "各システムのmaxParticles合計（上限設定の和）", maxParticlesSetOnSystems);
            Row(sb, "バースト総数", bursts); Row(sb, "イベント総数（TSV）", eventsTotal); Row(sb, "粒子演出に使ったイベント数", eventsUsed);
            Row(sb, "アセットファイル数(.meta除く)", assetFiles);
            return sb.ToString();
        }

        static void Row(StringBuilder sb, string name, int v) { sb.Append(name + "\t" + v + "\n"); }
    }
}
