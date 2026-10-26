using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using UnityEngine;

namespace LyricParticleLive
{
    // Particle Fusion size forecast (Phase B3B), Unity-independent. Answers "how big will the output be?" BEFORE any prefab, texture or
    // material is created. Everything here is CALCULATED from the plan; nothing is measured, and no GPU/CPU/FPS claim is made.
    //
    // Counts do not depend on the real font: event times come from the lyric timing and the track / line / character order, and the
    // region positions (which depend on glyph widths) never change how many events, bursts, windows or Particle Systems there are.
    // The forecast therefore lays the lyric out with nominal glyph metrics and a coarse tile grid (2x2), so it is fast and needs no font atlas.
    // The only difference to a real export: a character the real font cannot draw fails the real export, not the forecast.

    public sealed class LyricNominalFonts : ILyricGpuFontSource
    {
        public bool TryGet(int planTrack, int line, char c, out LyricGpuGlyphMetrics m)
        {
            m = new LyricGpuGlyphMetrics { advance = 40, minX = 3, maxX = 37, minY = -6, maxY = 38, hasImage = !char.IsWhiteSpace(c) };
            return true;
        }
    }

    public sealed class LyricFusionForecast
    {
        public string label;
        public LyricParticleBudgetPreset preset;
        public bool valid;
        public bool limitsExceeded;      // the plan exists but a hard limit makes a real export refuse it (numbers are still shown so the cause is visible)
        public readonly List<string> errors = new List<string>();
        public readonly List<string> warnings = new List<string>();
        public int tracks, lines, glyphs, layersEnabled;
        public int eventsInput, eventsMatched, eventsOmitted, eventsUsed, bursts, particleSystems, emitterGroups, maxBurstsPerSystem;
        public int gpuRenderers, rendererTotal, animationBindings, animationKeyframes, peakParticles, maxParticlesSum;
        public double planMilliseconds;
        public List<LyricFusionStat> trackStats = new List<LyricFusionStat>();
        public List<LyricFusionStat> layerStats = new List<LyricFusionStat>();

        public string Format()
        {
            var sb = new StringBuilder();
            sb.Append("【予測（算出値・未実測）】" + label + "\n");
            if (!valid && !limitsExceeded) { foreach (var e in errors) sb.Append("エラー: " + e + "\n"); return sb.ToString(); }
            if (limitsExceeded) { sb.Append("※ この設定のままでは出力できません（上限超過）。数値は計画のものです。\n"); foreach (var e in errors) sb.Append("  上限: " + e + "\n"); }
            sb.Append("トラック / 行 / 文字: " + tracks + " / " + lines + " / " + glyphs + "　有効な粒子レイヤー: " + layersEnabled + "\n");
            sb.Append("イベント: 全体 " + eventsInput + " → 対象 " + eventsMatched + " → 省略 " + eventsOmitted + " → 使用 " + eventsUsed + "\n");
            sb.Append("Burst " + bursts + "（最大 " + maxBurstsPerSystem + " / System）　Particle System " + particleSystems + "（グループ " + emitterGroups + "）\n");
            sb.Append("Renderer総数 " + rendererTotal + "（GPU文字 " + gpuRenderers + "）　Animation Binding " + animationBindings + "　キー " + animationKeyframes + "\n");
            sb.Append("最大同時粒子数の見込み " + peakParticles + "　maxParticles設定の合計 " + maxParticlesSum + "\n");
            sb.Append("計画の計算時間 " + planMilliseconds.ToString("0.0") + " ms\n");
            foreach (var t in trackStats) sb.Append("  トラック " + t.name + ": 対象 " + t.matched + " / 省略 " + t.omitted + " / 使用 " + t.used + "\n");
            foreach (var l in layerStats) sb.Append("  レイヤー " + l.name + ": 対象 " + l.matched + " / 省略 " + l.omitted + " / 使用 " + l.used + "\n");
            foreach (var w in warnings) sb.Append("注意: " + w + "\n");
            return sb.ToString();
        }

        // Side-by-side table (Full / Balanced / Light).
        public static string FormatTable(IList<LyricFusionForecast> list)
        {
            var sb = new StringBuilder("【プリセット比較（算出値・未実測）】\n項目");
            foreach (var f in list) sb.Append("\t" + f.label);
            sb.Append("\n");
            Row(sb, "有効な粒子レイヤー", list, f => f.layersEnabled); Row(sb, "対象イベント", list, f => f.eventsMatched); Row(sb, "省略イベント", list, f => f.eventsOmitted);
            Row(sb, "使用イベント", list, f => f.eventsUsed); Row(sb, "Burst総数", list, f => f.bursts); Row(sb, "最大Burst / System", list, f => f.maxBurstsPerSystem);
            Row(sb, "Particle System", list, f => f.particleSystems); Row(sb, "Renderer総数", list, f => f.rendererTotal); Row(sb, "Animation Binding", list, f => f.animationBindings);
            Row(sb, "キーフレーム", list, f => f.animationKeyframes); Row(sb, "最大同時粒子数", list, f => f.peakParticles); Row(sb, "maxParticles合計", list, f => f.maxParticlesSum);
            foreach (var f in list) if (f.limitsExceeded) { sb.Append("* 上限超過：このままでは出力できません（設定の上限・間引き・プリセットを見直してください）\n"); break; }
            return sb.ToString();
        }

        static void Row(StringBuilder sb, string name, IList<LyricFusionForecast> list, Func<LyricFusionForecast, int> get)
        {
            sb.Append(name);
            foreach (var f in list) sb.Append("\t" + (f.valid ? get(f).ToString() : f.limitsExceeded ? get(f) + "*" : "エラー"));
            sb.Append("\n");
        }
    }

    public static class LyricFusionForecaster
    {
        public static LyricFusionForecast Forecast(LyricPerformance performance, LyricParticleFusionSettings settings, LyricGpuBuildOptions gpuOptions, string label = null)
        {
            LyricPerformanceExportPlan exportPlan; LyricGpuLayoutResult layout; List<LyricGpuEvent> events;
            var failed = Layout(performance, gpuOptions, out exportPlan, out layout, out events);
            if (failed != null) return failed;
            return FromLayout(label ?? "現在の設定（" + settings.budgetPreset + "）", exportPlan, layout, events, settings);
        }

        // Full / Balanced / Light for the same performance. The settings asset itself is never modified (clones are used).
        public static List<LyricFusionForecast> Compare(LyricPerformance performance, LyricParticleFusionSettings settings, LyricGpuBuildOptions gpuOptions)
        {
            var result = new List<LyricFusionForecast>();
            LyricPerformanceExportPlan exportPlan; LyricGpuLayoutResult layout; List<LyricGpuEvent> events;
            var failed = Layout(performance, gpuOptions, out exportPlan, out layout, out events);
            foreach (var preset in new[] { LyricParticleBudgetPreset.Full, LyricParticleBudgetPreset.Balanced, LyricParticleBudgetPreset.Light })
            {
                if (failed != null) { result.Add(new LyricFusionForecast { label = preset.ToString(), preset = preset, valid = false, errors = { failed.errors.Count > 0 ? failed.errors[0] : "" } }); continue; }
                var clone = settings.Clone();
                LyricParticleBudgets.Apply(clone, preset);
                var f = FromLayout(preset.ToString(), exportPlan, layout, events, clone);
                f.preset = preset;
                result.Add(f);
            }
            return result;
        }

        static LyricFusionForecast Layout(LyricPerformance performance, LyricGpuBuildOptions gpuOptions, out LyricPerformanceExportPlan exportPlan, out LyricGpuLayoutResult layout, out List<LyricGpuEvent> events)
        {
            layout = null; events = null;
            exportPlan = LyricPerformanceExportPlan.Create(performance);
            var f = new LyricFusionForecast { label = "予測" };
            if (!exportPlan.IsValid) { f.errors.AddRange(exportPlan.errors); return f; }
            var options = gpuOptions ?? new LyricGpuBuildOptions();
            // Same grouping and rebuild window as the real export; a coarse tile grid because the mesh itself is not needed here.
            var forecastOptions = new LyricGpuBuildOptions { divisions = 2, grouping = options.grouping, rebuildAtFraction = options.rebuildAtFraction, rebuildSeconds = options.rebuildSeconds };
            try { layout = LyricGpuLayout.Build(exportPlan, new LyricNominalFonts(), forecastOptions); }
            catch (InvalidOperationException ex) { f.errors.Add(ex.Message); return f; }
            events = LyricGpuEvents.Build(layout.glyphs);
            return null;
        }

        // Pure core: usable with synthetic data and with a layout built from nominal metrics.
        public static LyricFusionForecast FromLayout(string label, LyricPerformanceExportPlan exportPlan, LyricGpuLayoutResult layout, IList<LyricGpuEvent> events, LyricParticleFusionSettings settings)
        {
            var f = new LyricFusionForecast { label = label, preset = settings.budgetPreset };
            var names = new List<string>();
            foreach (var t in exportPlan.tracks) names.Add(t.objectName);
            var watch = Stopwatch.StartNew();
            var plan = LyricFusionPlanner.Plan(events, settings, layout.duration, names);
            watch.Stop();
            f.planMilliseconds = watch.Elapsed.TotalMilliseconds;
            f.errors.AddRange(plan.errors); f.warnings.AddRange(plan.warnings);
            f.valid = plan.IsValid;
            f.limitsExceeded = !plan.IsValid && plan.emitters.Count > 0;
            f.tracks = exportPlan.tracks.Count; f.glyphs = layout.glyphs.Count;
            var lineKeys = new HashSet<string>();
            foreach (var g in layout.glyphs) lineKeys.Add(g.planTrack + "|" + g.line);
            f.lines = lineKeys.Count;
            foreach (var l in settings.layers) if (l != null && l.enabled && l.count > 0) f.layersEnabled++;
            f.eventsInput = plan.eventsTotal; f.eventsMatched = plan.eventsMatched; f.eventsOmitted = plan.eventsOmitted; f.eventsUsed = plan.eventsUsed;
            f.bursts = plan.burstsTotal; f.particleSystems = plan.systemCount; f.emitterGroups = plan.emitters.Count; f.maxBurstsPerSystem = plan.maxBurstsPerSystem;
            var gpu = LyricGpuMetrics.Gpu(layout);
            var report = LyricFusionReport.From(plan, gpu);
            f.gpuRenderers = gpu.renderers; f.rendererTotal = report.rendererTotal; f.animationBindings = report.animationBindings; f.animationKeyframes = report.animationKeyframes;
            f.peakParticles = plan.peakParticlesGlobal; f.maxParticlesSum = plan.sumOfSystemPeaks;
            f.trackStats = plan.trackStats; f.layerStats = plan.layerStats;
            return f;
        }
    }
}
