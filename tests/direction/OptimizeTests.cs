using System;
using System.IO;
using System.Linq;
using LyricParticleLive;

// Phase A0/A1: clip-channel planning (which curves may be left out) and export metrics. Unity-independent.
// What is NOT covered: MakeClip/BuildCurves themselves (Unity AnimationCurve), AssetDatabase batching, the progress bar.
static class OptimizeTests
{
    const int N = 40;   // samples per channel

    static float[][] Constant(float[] initial)
    {
        var s = new float[LyricClipChannels.Count][];
        for (int n = 0; n < s.Length; n++) { s[n] = new float[N]; for (int k = 0; k < N; k++) s[n][k] = initial[n]; }
        return s;
    }

    // Default-looking glyph: only pos.y (drift), opacity, scatter and _Phase change.
    static void DefaultStyle(out float[][] samples, out float[] initial)
    {
        initial = new float[LyricClipChannels.Count];
        initial[LyricClipChannels.Glow] = 1; initial[7] = 0.22f; initial[6] = 0.22f; initial[8] = 0.22f; initial[1] = 0.5f;
        samples = Constant(initial);
        for (int k = 0; k < N; k++)
        {
            samples[1][k] = 0.5f + (float)Math.Sin(k * 0.3) * 0.04f;
            samples[LyricClipChannels.Opacity][k] = Math.Min(1f, k / 10f);
            samples[LyricClipChannels.Scatter][k] = Math.Max(0f, (k - 30) / 10f);
            samples[LyricClipChannels.Phase][k] = 100.123f + k * 0.4f;   // large linear values: float noise defeats curve reduction, but unseen with _Warp 0
        }
        samples[LyricClipChannels.Opacity][0] = 0; initial[LyricClipChannels.Opacity] = 0;
        initial[LyricClipChannels.Phase] = 100.123f;
    }

    static int Kept(LyricChannelPlan p) { return p.keep.Count(x => x); }

    public static void Run()
    {
        // IsConstant
        T.Ok(LyricClipChannels.IsConstant(new[] { 1f, 1f, 1f }, 1f), "opt: constant");
        T.Ok(!LyricClipChannels.IsConstant(new[] { 1f, 1f, 1.0000001f }, 1f), "opt: one deviating sample is not constant");
        T.Ok(!LyricClipChannels.IsConstant(new[] { 2f, 1f, 1f }, 1f), "opt: first sample differing from the Prefab value is not constant");
        T.Ok(!LyricClipChannels.IsConstant(new[] { float.NaN }, float.NaN), "opt: NaN is never constant");
        T.Ok(!LyricClipChannels.IsConstant(new float[0], 0f) && !LyricClipChannels.IsConstant(null, 0f), "opt: empty/null is not constant");
        T.Ok(LyricClipChannels.IsConstant(new[] { 0f, -0f }, 0f), "opt: -0 equals 0");

        float[][] samples; float[] initial;
        DefaultStyle(out samples, out initial);

        // Legacy keeps everything (exactly the former output)
        var legacy = LyricClipChannels.Plan(samples, initial, LyricClipOptions.Legacy, true, true);
        T.Ok(Kept(legacy) == 15 && legacy.droppedTransform + legacy.droppedShader + legacy.droppedPhase == 0, "opt: legacy keeps all 15 channels");
        var nullOptions = LyricClipChannels.Plan(samples, initial, null, true, true);
        T.Ok(Kept(nullOptions) == 15, "opt: null options = legacy");

        // Lean: pos.y, opacity, scatter stay; 8 transform + glitch/warp/glow + unneeded phase go
        var lean = LyricClipChannels.Plan(samples, initial, LyricClipOptions.Lean, true, true);
        T.Ok(Kept(lean) == 3 && lean.keep[1] && lean.keep[LyricClipChannels.Opacity] && lean.keep[LyricClipChannels.Scatter], "opt: default style keeps only pos.y/opacity/scatter");
        T.Ok(lean.droppedTransform == 8 && lean.droppedShader == 3 && lean.droppedPhase == 1, "opt: dropped 8 transform + 3 shader + phase");

        // Evaluation equality: what a player sees (animated sample, or the Prefab/Material value) equals the former curve at every sample
        bool same = true;
        for (int n = 0; n < LyricClipChannels.Count; n++)
        {
            if (n == LyricClipChannels.Phase) continue;
            for (int k = 0; k < N; k++) if (LyricClipChannels.Effective(lean, n, samples[n][k], initial[n]) != samples[n][k]) same = false;
        }
        T.Ok(same, "opt: evaluated values equal the full curves for every kept/dropped channel and sample");
        T.Ok(samples[LyricClipChannels.Warp].All(v => v == 0) && initial[LyricClipChannels.Warp] == 0, "opt: _Phase only dropped while _Warp is 0 everywhere");

        // _Phase must stay while _Warp is not 0
        float[][] warped; float[] warpInit;
        DefaultStyle(out warped, out warpInit);
        for (int k = 0; k < N; k++) warped[LyricClipChannels.Warp][k] = 0.4f * Math.Min(1f, k / 8f);
        var warpPlan = LyricClipChannels.Plan(warped, warpInit, LyricClipOptions.Lean, true, true);
        T.Ok(warpPlan.keep[LyricClipChannels.Phase] && warpPlan.keep[LyricClipChannels.Warp] && warpPlan.droppedPhase == 0, "opt: warping glyph keeps _Warp and _Phase");

        // _Warp constant but not 0 (style.warp > 0): _Phase kept
        float[][] fixedWarp; float[] fixedInit;
        DefaultStyle(out fixedWarp, out fixedInit);
        for (int k = 0; k < N; k++) fixedWarp[LyricClipChannels.Warp][k] = 0.3f;
        fixedInit[LyricClipChannels.Warp] = 0.3f;
        var fixedPlan = LyricClipChannels.Plan(fixedWarp, fixedInit, LyricClipOptions.Lean, true, true);
        T.Ok(fixedPlan.keep[LyricClipChannels.Phase] && !fixedPlan.keep[LyricClipChannels.Warp], "opt: constant non-zero _Warp is dropped (Material holds it) but _Phase stays");

        // A channel whose first sample differs from the Prefab pose (entrance offset) must stay
        float[][] entr; float[] entrInit;
        DefaultStyle(out entr, out entrInit);
        entrInit[0] = -0.3f;                 // Prefab holds the pose at t=-1
        for (int k = 0; k < N; k++) entr[0][k] = k < 10 ? -0.3f + 0.03f * k : 0f;
        var entrPlan = LyricClipChannels.Plan(entr, entrInit, LyricClipOptions.Lean, true, true);
        T.Ok(entrPlan.keep[0], "opt: entrance-animated position stays");
        // ...and a constant that differs from the Prefab value also stays
        float[][] off; float[] offInit;
        DefaultStyle(out off, out offInit);
        offInit[6] = 1f;                     // Prefab scale differs from the clip's constant 0.22
        var offPlan = LyricClipChannels.Plan(off, offInit, LyricClipOptions.Lean, true, true);
        T.Ok(offPlan.keep[6] && !offPlan.keep[7], "opt: constant that differs from the live value is kept");

        // State not verified by the caller -> nothing of that group is dropped
        var noTransform = LyricClipChannels.Plan(samples, initial, LyricClipOptions.Lean, false, true);
        T.Ok(Enumerable.Range(0, 9).All(n => noTransform.keep[n]) && noTransform.droppedShader == 3, "opt: unverified Transform state keeps all transform curves");
        var noShader = LyricClipChannels.Plan(samples, initial, LyricClipOptions.Lean, true, false);
        T.Ok(Enumerable.Range(9, 6).All(n => noShader.keep[n]) && noShader.droppedTransform == 8 && noShader.droppedPhase == 0, "opt: unverified Material state keeps all shader curves");

        // Option groups are independent (FBX Prefab: shader channels only)
        var shaderOnly = LyricClipChannels.Plan(samples, initial, new LyricClipOptions { dropConstantShader = true }, true, true);
        T.Ok(Enumerable.Range(0, 9).All(n => shaderOnly.keep[n]) && shaderOnly.droppedShader == 3, "opt: dropConstantShader alone leaves Transform curves");

        // Neon glyph: _Glow 2.5 is constant and stored in the Material
        float[][] neon; float[] neonInit;
        DefaultStyle(out neon, out neonInit);
        for (int k = 0; k < N; k++) neon[LyricClipChannels.Glow][k] = 2.5f;
        neonInit[LyricClipChannels.Glow] = 2.5f;
        T.Ok(!LyricClipChannels.Plan(neon, neonInit, LyricClipOptions.Lean, true, true).keep[LyricClipChannels.Glow], "opt: constant neon glow is held by the Material");

        // Input validation
        bool threw = false; try { LyricClipChannels.Plan(new float[3][], initial, LyricClipOptions.Lean, true, true); } catch (ArgumentException) { threw = true; }
        T.Ok(threw, "opt: wrong channel count rejected");
        T.Ok(LyricClipChannels.Properties.Length == LyricClipChannels.Count && LyricClipChannels.Properties[LyricClipChannels.Opacity] == "material._Opacity" && LyricClipChannels.Properties[8] == "m_LocalScale.z", "opt: property names/order unchanged");

        // Stats arithmetic
        var stats = new LyricClipStats { bindings = 100, keys = 500, droppedFixedMaterial = 10, droppedConstantShader = 3, droppedConstantTransform = 8, droppedUnneededPhase = 1, droppedKeysEstimate = 40 };
        T.Ok(stats.DroppedBindings == 22 && stats.BindingsBefore == 122 && stats.KeysBeforeEstimate == 540, "opt: stats before/after");

        // 26 bindings per glyph -> 6 for a default-style glyph (pos x/y/z are separate from the 3 kept here: x,z constant in this synthetic sample)
        int perGlyphBefore = 15 + 1 + 10, perGlyphAfter = Kept(lean) + 1;
        T.Ok(perGlyphBefore == 26 && perGlyphAfter == 4, "opt: synthetic per-glyph binding count");

        MetricsTests();
    }

    static void MetricsTests()
    {
        var m = new LyricExportMetrics { label = "Test", optimized = true, renderers = 3, vertices = 768, tracks = 1, bindings = 10, keys = 55, bindingsBeforeOptimization = 40, keysBeforeEstimate = 90 };
        m.Start();
        using (m.Measure(LyricExportMetrics.PhaseRig)) System.Threading.Thread.Sleep(15);
        using (m.Measure(LyricExportMetrics.PhaseRig)) System.Threading.Thread.Sleep(15);
        using (m.Measure(LyricExportMetrics.PhaseClip)) { }
        m.Stop();
        T.Ok(m.PhaseSeconds(LyricExportMetrics.PhaseRig) >= 0.025, "metrics: phases accumulate");
        T.Ok(m.PhaseSeconds("none") == 0 && m.TotalSeconds >= m.PhaseSeconds(LyricExportMetrics.PhaseRig) - 0.001, "metrics: unknown phase 0, total covers phases");

        string dir = Path.Combine(Path.GetTempPath(), "lyric_metrics_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(dir, "Original_EN", "Characters"));
            Action<string, int> write = (rel, size) => File.WriteAllBytes(Path.Combine(dir, rel), new byte[size]);
            write("Original_EN/Characters/a.asset", 1000); write("Original_EN/Characters/b.asset", 2000);
            write("Original_EN/Characters/a.mat", 300); write("Original_EN/GlyphAtlas.png", 5000);
            write("P.anim", 7000); write("P.prefab", 400); write("P.controller", 100); write("SETUP.txt", 50);
            write("Original_EN/Characters/a.asset.meta", 60); write("P.anim.meta", 60);
            m.ScanFolder(dir);
            T.Ok(m.files["Mesh(.asset)"].count == 2 && m.files["Mesh(.asset)"].bytes == 3000, "metrics: mesh count/bytes");
            T.Ok(m.files["Material"].count == 1 && m.files["Clip"].bytes == 7000 && m.files["Texture"].count == 1, "metrics: material/clip/texture");
            T.Ok(m.files["Prefab"].count == 1 && m.files["Controller"].count == 1 && m.files["Other"].count == 1, "metrics: prefab/controller/other");
            T.Ok(m.metaFiles == 2 && m.metaBytes == 120, "metrics: .meta counted separately");
            T.Ok(m.TotalFiles == 10 && m.TotalBytes == 3000 + 300 + 7000 + 5000 + 400 + 100 + 50 + 120, "metrics: totals");
            string summary = m.Summary();
            T.Ok(summary.Contains("Renderer 3") && summary.Contains("Mesh頂点 768") && summary.Contains("Binding 10") && summary.Contains("削減前 40") && summary.Contains("キー 55"), "metrics: summary shows counts and before/after");
            T.Ok(summary.Contains("Mesh(.asset) 2個") && summary.Contains("合計 10ファイル"), "metrics: summary shows files");
            string line = m.OneLine();
            var json = LyricJsonReader.Parse(line.Substring(line.IndexOf('{'))) as JsonObject;
            T.Ok(json != null && (string)json["schema"] == "lyricparticlelive.perf/1" && (double)json["bindings"] == 10 && (double)json["bindingsBefore"] == 40 && (double)json["renderers"] == 3, "metrics: one-line record is valid JSON");
            T.Ok(json != null && (bool)json["optimized"] && (string)json["mode"] == "perGlyphRenderer", "metrics: record carries mode/optimized for later GPU comparison");
            T.Ok(Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Length == 10, "metrics: scan does not modify the folder");
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }

        m.ScanFolder(Path.Combine(Path.GetTempPath(), "does_not_exist_" + Guid.NewGuid().ToString("N")));
        T.Ok(m.TotalFiles == 0 && m.files.Count == 0, "metrics: missing folder counts nothing");
        var plain = new LyricExportMetrics { bindings = 5, bindingsBeforeOptimization = 0 };
        T.Ok(!plain.Summary().Contains("削減前"), "metrics: no before-values when nothing was reduced");
    }
}
