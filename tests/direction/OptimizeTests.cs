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
        T.Ok(Kept(lean) == 5 && lean.keep[0] && lean.keep[1] && lean.keep[2] && lean.keep[LyricClipChannels.Opacity] && lean.keep[LyricClipChannels.Scatter], "opt: default style keeps position XYZ (Y animated) + opacity/scatter");
        T.Ok(lean.droppedTransform == 6 && lean.droppedShader == 3 && lean.droppedPhase == 1, "opt: dropped rotation+scale (6) + 3 shader + phase");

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
        T.Ok(offPlan.keep[6] && offPlan.keep[7] && offPlan.keep[8] && offPlan.droppedTransform == 3, "opt: constant that differs from the live value is kept (whole scale group)");

        // State not verified by the caller -> nothing of that group is dropped
        var noTransform = LyricClipChannels.Plan(samples, initial, LyricClipOptions.Lean, false, true);
        T.Ok(Enumerable.Range(0, 9).All(n => noTransform.keep[n]) && noTransform.droppedShader == 3, "opt: unverified Transform state keeps all transform curves");
        var noShader = LyricClipChannels.Plan(samples, initial, LyricClipOptions.Lean, true, false);
        T.Ok(Enumerable.Range(9, 6).All(n => noShader.keep[n]) && noShader.droppedTransform == 6 && noShader.droppedPhase == 0, "opt: unverified Material state keeps all shader curves");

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
        T.Ok(perGlyphBefore == 26 && perGlyphAfter == 6, "opt: synthetic per-glyph binding count");

        TransformGroupTests();
        MetricsTests();
    }

    // Regression (PR #7): a Transform component without a curve is not read back as the Prefab value once a sibling is animated,
    // so Position/Rotation/Scale are kept or dropped as XYZ groups.
    static float[] Rest()
    {
        var r = new float[LyricClipChannels.Count];
        r[0] = 0.87f; r[1] = 0.5f; r[2] = -0.25f;       // non-zero fixed Position
        r[3] = 10f; r[4] = 20f; r[5] = 30f;             // non-zero fixed Rotation
        r[6] = 0.22f; r[7] = 0.33f; r[8] = 0.44f;       // non-zero fixed Scale
        r[LyricClipChannels.Glow] = 1;
        return r;
    }

    static LyricChannelPlan PlanWithMoving(int channel, out float[][] samples, out float[] initial)
    {
        initial = Rest(); samples = Constant(initial);
        for (int k = 0; k < N; k++) samples[channel][k] = initial[channel] + 0.01f * k;
        return LyricClipChannels.Plan(samples, initial, LyricClipOptions.Lean, true, true);
    }

    static void GroupKept(string name, LyricChannelPlan p, int first, bool expected)
    {
        T.Ok(p.keep[first] == expected && p.keep[first + 1] == expected && p.keep[first + 2] == expected, name);
    }

    static void TransformGroupTests()
    {
        float[][] s; float[] init;
        // Only Y moves, X/Z fixed non-zero: X and Z must stay (the reported bug: X was read as 0)
        var y = PlanWithMoving(1, out s, out init);
        GroupKept("opt-group: only Y moves -> position XYZ all kept", y, 0, true);
        GroupKept("opt-group: only Y moves -> rotation XYZ dropped together", y, 3, false);
        GroupKept("opt-group: only Y moves -> scale XYZ dropped together", y, 6, false);
        T.Ok(y.droppedTransform == 6, "opt-group: only Y moves -> droppedTransform counts the 6 really dropped");
        // Only X moves, Y/Z fixed
        var x = PlanWithMoving(0, out s, out init);
        GroupKept("opt-group: only X moves -> position XYZ all kept", x, 0, true);
        T.Ok(x.droppedTransform == 6, "opt-group: only X moves -> dropped 6");
        // Only Z moves
        GroupKept("opt-group: only Z moves -> position XYZ all kept", PlanWithMoving(2, out s, out init), 0, true);
        // One Rotation component changes
        var rot = PlanWithMoving(4, out s, out init);
        GroupKept("opt-group: one rotation component -> rotation XYZ all kept", rot, 3, true);
        GroupKept("opt-group: one rotation component -> position dropped", rot, 0, false);
        GroupKept("opt-group: one rotation component -> scale dropped", rot, 6, false);
        T.Ok(rot.droppedTransform == 6, "opt-group: one rotation component -> dropped 6");
        // One Scale component changes
        var sc = PlanWithMoving(8, out s, out init);
        GroupKept("opt-group: one scale component -> scale XYZ all kept", sc, 6, true);
        GroupKept("opt-group: one scale component -> position/rotation dropped", sc, 0, false);
        T.Ok(!sc.keep[3] && !sc.keep[4] && !sc.keep[5] && sc.droppedTransform == 6, "opt-group: one scale component -> dropped 6");
        // Every channel of a group moving keeps the group; moving in all groups keeps all 9
        init = Rest(); s = Constant(init);
        for (int k = 0; k < N; k++) { s[0][k] += k; s[4][k] += k; s[7][k] += k; }
        var all = LyricClipChannels.Plan(s, init, LyricClipOptions.Lean, true, true);
        T.Ok(Enumerable.Range(0, 9).All(n => all.keep[n]) && all.droppedTransform == 0, "opt-group: every group animated keeps all nine, none counted dropped");

        // Everything constant and equal to the Prefab: all 9 transform channels go together (and shader channels as before)
        init = Rest(); s = Constant(init);
        var none = LyricClipChannels.Plan(s, init, LyricClipOptions.Lean, true, true);
        T.Ok(Enumerable.Range(0, 9).All(n => !none.keep[n]) && none.droppedTransform == 9, "opt-group: all XYZ constant -> three groups (9 curves) dropped");
        GroupKept("opt-group: all XYZ constant -> position dropped together", none, 0, false);

        // Constant but different from the Prefab value: never dropped (whole group kept)
        init = Rest(); s = Constant(init);
        init[0] = 0f;                       // the Prefab holds 0 but the clip would write 0.87
        var mismatch = LyricClipChannels.Plan(s, init, LyricClipOptions.Lean, true, true);
        GroupKept("opt-group: Prefab value differs -> position XYZ kept", mismatch, 0, true);
        T.Ok(mismatch.droppedTransform == 6, "opt-group: Prefab mismatch only blocks its own group");

        // Evaluated values equal the full curves for every sample in all of the above
        init = Rest(); s = Constant(init);
        for (int k = 0; k < N; k++) s[1][k] += 0.02f * k;
        var p = LyricClipChannels.Plan(s, init, LyricClipOptions.Lean, true, true);
        bool same = true;
        for (int n = 0; n < LyricClipChannels.TransformCount; n++)
            for (int k = 0; k < N; k++) if (LyricClipChannels.Effective(p, n, s[n][k], init[n]) != s[n][k]) same = false;
        T.Ok(same, "opt-group: evaluated transform values equal the full curves");

        // Shader channels are independent of the transform grouping (drop of fixed/constant shader channels unchanged)
        init = Rest(); s = Constant(init);
        for (int k = 0; k < N; k++) { s[1][k] += 0.02f * k; s[LyricClipChannels.Opacity][k] = k / 40f; }
        init[LyricClipChannels.Opacity] = 0;
        var mixed = LyricClipChannels.Plan(s, init, LyricClipOptions.Lean, true, true);
        T.Ok(mixed.keep[LyricClipChannels.Opacity] && !mixed.keep[LyricClipChannels.Scatter] && !mixed.keep[LyricClipChannels.Glitch] && !mixed.keep[LyricClipChannels.Warp] && !mixed.keep[LyricClipChannels.Glow] && mixed.droppedShader == 5 && mixed.droppedPhase == 0,
            "opt-group: shader channel dropping is unaffected by transform grouping");
        var shaderOnly = LyricClipChannels.Plan(s, init, new LyricClipOptions { dropConstantShader = true }, true, true);
        T.Ok(Enumerable.Range(0, 9).All(n => shaderOnly.keep[n]) && shaderOnly.droppedTransform == 0, "opt-group: dropConstantTransform off keeps all transform curves");
        // Fixed Material curves (dropFixedMaterial) are not part of Plan and stay an independent option
        T.Ok(new LyricClipOptions { dropFixedMaterial = true }.dropFixedMaterial && !LyricClipOptions.Legacy.dropFixedMaterial && LyricClipOptions.Lean.dropFixedMaterial, "opt-group: fixed-material option untouched by the fix");

        // Legacy keeps everything, counts nothing as dropped
        init = Rest(); s = Constant(init);
        var leg = LyricClipChannels.Plan(s, init, LyricClipOptions.Legacy, true, true);
        T.Ok(leg.keep.All(b => b) && leg.droppedTransform == 0 && leg.droppedShader == 0 && leg.droppedPhase == 0, "opt-group: Legacy still writes all 15 channels");

        // Stats: dropped counts feed LyricClipStats consistently
        var st = new LyricClipStats { bindings = 6, keys = 100 };
        st.droppedConstantTransform += y.droppedTransform; st.droppedConstantShader += y.droppedShader;
        st.droppedKeysEstimate += (y.droppedTransform + y.droppedShader) * 2;
        T.Ok(st.DroppedBindings == y.droppedTransform + y.droppedShader && st.BindingsBefore == 6 + st.DroppedBindings, "opt-group: stats use the corrected droppedTransform");

        // m_Enabled is not a Plan channel (written separately as a constant-tangent curve): the 15 planned channels never contain it
        T.Ok(!LyricClipChannels.Properties.Contains("m_Enabled") && LyricClipChannels.Count == 15, "opt-group: m_Enabled stays outside the droppable channels");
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
