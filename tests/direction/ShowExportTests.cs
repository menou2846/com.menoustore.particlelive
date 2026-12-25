using System;
using System.Collections.Generic;
using System.Linq;
using LyricParticleLive;
using UnityEngine;

// AI Director V2 Phase 3: the Unity-independent half of the integrated Prefab output (pre-export check, options handed to the GPU build, live-space placement,
// Spatial FX clip merge, read-back checks). The exporter itself (AssetDatabase / Prefab / AnimationClip) needs Unity and is NOT run here.
static class ShowExportTests
{
    static bool Near(float a, float b) { return Math.Abs(a - b) < 1e-3f; }
    static bool Near(Vector3 a, Vector3 b) { return Near(a.x, b.x) && Near(a.y, b.y) && Near(a.z, b.z); }

    static ShowExportInput Input(ShowTests.Rig r, ShowCompositePlan pending, bool json = true)
    {
        return new ShowExportInput { Performance = r.Perf, Typography = r.Typo, Visual = r.Vis, Fusion = r.Fusion, Spatial = r.Spatial, BaseFolder = "Assets/Out", PrefabName = "", JsonProvided = json, Pending = pending };
    }
    static ShowCompositePlan Plan(ShowTests.Rig r, string json) { return LyricShowCompose.Plan(r.Targets, ShowTests.Doc(json), true, json); }
    static ShowTests.Rig Applied()
    {
        var r = ShowTests.MakeRig(); string json = ShowTests.Valid(r);
        var p = Plan(r, json);
        if (!LyricShowCompose.Apply(p, r.Targets, new ShowApplyHooks()).Applied) throw new Exception("test setup: apply failed");
        return r;
    }
    static bool HasError(ShowExportCheck c, string part) { return c.Errors.Any(e => e.Contains(part)); }

    static ShowCurve Curve(string path, string prop, string type, float[] t, float[] v) { return new ShowCurve { Path = path, Property = prop, TypeName = type, Times = t, Values = v, Payload = path + prop }; }

    public static void Run()
    {
        CheckTests();
        PlacementTests();
        ClipTests();
        SpatialLengthTests();
        CenterTests();
        LyricFileTests();
    }

    // LRC / TXT export: singing start only, start order (ties in line order), invalid times named not fixed, re-import gives the same lines.
    static void LyricFileTests()
    {
        var lines = new List<LyricLine>
        {
            new LyricLine { text = "時間 Time!", start = 21.5f, end = 24.25f },
            new LyricLine { text = "first", start = 1.234f, end = 9 },
            new LyricLine { text = "tie-a", start = 5, end = 6 },
            new LyricLine { text = "tie-b", start = 5, end = 7 },
            new LyricLine { text = "bad", start = float.NaN },
            new LyricLine { text = "   ", start = 8 },
            new LyricLine { text = "long", start = 3725.5f },
        };
        var w = new List<string>();
        string lrc = LyricSong.ToLrc(lines, 0, w);
        T.Ok(lrc == "[00:01.23]first\n[00:05.00]tie-a\n[00:05.00]tie-b\n[00:21.50]時間 Time!\n[62:05.50]long\n", "lrc: [mm:ss.xx] by start, ties in line order, start only (" + lrc.Replace("\n", "|") + ")");
        T.Ok(w.Count == 3 && w.Any(x => x.Contains("5行目") && x.Contains("補正していません")) && w.Any(x => x.Contains("6行目")) && w.Any(x => x.Contains("開始時刻順")), "lrc: invalid time / empty line / reordering are warned, not corrected");
        T.Ok(LyricSong.ToLrc(lines.Take(2).ToList(), .5f, null).StartsWith("[00:01.73]first"), "lrc: the Performance time offset only when asked");
        var back = LyricSong.ParsePasted(lrc, 0);
        T.Ok(back.Count == 5 && back[3].text == "時間 Time!" && Math.Abs(back[3].start - 21.5f) < .006f && Math.Abs(back[0].start - 1.23f) < .006f, "lrc: re-import with the existing importer gives the same lines and starts");
        T.Ok(LyricSong.ToText(lines, new List<string>()) == "bad\nfirst\ntie-a\ntie-b\n時間 Time!\nlong\n", "txt: lyrics only, same order (a line without a valid time is kept in TXT)");
    }

    // The integrated export moves this point to the Prefab origin: the middle of all glyph rest points (track offset / scale applied).
    static void CenterTests()
    {
        var a = new LyricGpuGlyph { rest = new Vector3(-1, 0, 0), trackOffset = new Vector3(0, 2, 1), trackScale = 1 };
        var b = new LyricGpuGlyph { rest = new Vector3(2, 1, 0), trackOffset = new Vector3(0, 2, 1), trackScale = 2 };
        var c = LyricShowExportPlan.LyricCenter(new[] { a, b });
        T.Ok(Near(c, new Vector3(1.5f, 3f, 1f)), "lyric centre: middle of the rest box with track offset / scale (" + c.x + "," + c.y + "," + c.z + ")");
        T.Ok(Near(LyricShowExportPlan.LyricCenter(new LyricGpuGlyph[0]), Vector3.zero), "lyric centre: no glyphs = origin (nothing moves)");
    }

    static void CheckTests()
    {
        var r = Applied(); string json = ShowTests.Valid(r);
        string before = r.State();
        var ok = LyricShowExportPlan.Check(Input(r, Plan(r, json)));
        T.Ok(ok.Errors.Count == 0 && ok.CanExport, "export check: an applied show passes (" + string.Join(" | ", ok.Errors.ToArray()) + ")");
        T.Ok(ok.EnabledTracks == 2 && ok.TypographyLines == 2 && ok.VisualLines == 1 && ok.ParticleLayers >= 1 && ok.SpatialEvents == 3 && ok.BaseFolder == "Assets/Out" && ok.PrefabName.Length > 0, "export check: it counts tracks / typography / visual / particle layers / spatial events");
        T.Ok(ok.Notes.Any(n => n.Contains("適用済み")), "export check: reports that the AI show is fully applied (re-plan has no difference)");
        T.Ok(r.State() == before, "export check: reading and checking never changes the data");

        // not applied / not validated / invalid answers are not exported as if they were fine
        var fresh = ShowTests.MakeRig();
        var unapplied = LyricShowExportPlan.Check(Input(fresh, Plan(fresh, ShowTests.Valid(fresh))));
        T.Ok(unapplied.CanExport && unapplied.Warnings.Any(w => w.Contains("未適用の変更") && w.Contains("現在の演出のみ")), "export check: unapplied AI changes warn but the current show can still be exported");
        T.Ok(!LyricShowExportPlan.Check(Input(r, null, true)).CanExport && HasError(LyricShowExportPlan.Check(Input(r, null, true)), "未検証"), "export check: an answer that was not validated blocks the output");
        var noJson = LyricShowExportPlan.Check(Input(r, null, false));
        T.Ok(noJson.CanExport && noJson.Warnings.Any(w => w.Contains("AI演出が適用済みかどうかは確認できません")), "export check: without an AI answer the output is allowed but says the AI show cannot be confirmed");
        string badRef = ShowTests.V(ShowTests.Valid(r), "\"text\":\"Shine on us\",\"preset\"", "\"text\":\"Shine on U\",\"preset\"");
        var broken = LyricShowExportPlan.Check(Input(r, Plan(r, badRef)));
        T.Ok(!broken.CanExport && HasError(broken, "AI演出の検証エラー") && HasError(broken, "歌詞が一致しません"), "export check: a lyric / reference mismatch in the answer blocks the output");
        var withUnapplied = ShowTests.MakeRig(); string sug = "{\"schema\":\"lyricparticlelive.show/1\",\"notes\":\"メモ\",\"mood\":{\"sections\":[{\"start\":0,\"end\":8,\"energy\":0.5,\"motion\":\"none\"}],\"suggestions\":[{\"effect\":\"blackout\",\"start\":4,\"end\":5}]}}";
        var wu = LyricShowExportPlan.Check(Input(withUnapplied, Plan(withUnapplied, sug)));
        T.Ok(wu.CanExport && wu.Warnings.Any(w => w.Contains("blackout")) && wu.Warnings.Any(w => w.Contains("メモ")), "export check: AI statements that never became settings are listed as warnings");

        // wrong / inconsistent inputs
        Func<Action<ShowTests.Rig, ShowExportInput>, ShowExportCheck> with = edit => { var x = Applied(); var i = Input(x, null, false); edit(x, i); return LyricShowExportPlan.Check(i); };
        T.Ok(!LyricShowExportPlan.Check(null).CanExport && !LyricShowExportPlan.Check(new ShowExportInput()).CanExport, "export check: no performance");
        T.Ok(HasError(with((x, i) => i.BaseFolder = "C:/Out"), "Assets内") && HasError(with((x, i) => i.BaseFolder = "Assets/../Out"), "Assets内") && HasError(with((x, i) => i.BaseFolder = ""), "出力先"), "export check: the output folder must be inside Assets");
        T.Ok(HasError(with((x, i) => i.PrefabName = new string('a', 81)), "80文字"), "export check: prefab name length");
        T.Ok(with((x, i) => i.PrefabName = "My Live/Show:1").PrefabName.IndexOfAny(new[] { '/', ':', ' ' }) < 0, "export check: the prefab name is made file-safe");
        T.Ok(HasError(with((x, i) => i.Typography.performance = ScriptableObject.CreateInstance<LyricPerformance>()), "別のLyricPerformance"), "export check: Typography setting of another performance");
        T.Ok(HasError(with((x, i) => i.Visual.performance = ScriptableObject.CreateInstance<LyricPerformance>()), "別のLyricPerformance"), "export check: Visual setting of another performance");
        T.Ok(with((x, i) => i.Visual.typography = ScriptableObject.CreateInstance<LyricTypographySettings>()).Warnings.Any(w => w.Contains("Typography設定と異なります")), "export check: Visual's companion Typography differs (warning)");
        T.Ok(HasError(with((x, i) => i.Typography.lines.Add(new LyricLineLayout { trackIndex = 9, lineIndex = 0, preset = LyricLayoutPreset.Left })), "存在しないトラック"), "export check: typography line on a missing track");
        T.Ok(HasError(with((x, i) => i.Typography.lines.Add(new LyricLineLayout { trackIndex = 0, lineIndex = 9, preset = LyricLayoutPreset.Left })), "存在しない行"), "export check: typography line that does not exist");
        T.Ok(HasError(with((x, i) => i.Typography.Find(0, 1).emphasis.Add(new LyricCharEmphasis { index = 50, scale = 1.2f })), "文字 index 50"), "export check: emphasis beyond the end of the line");
        T.Ok(HasError(with((x, i) => i.Visual.lines.Add(new LyricLineVisual { trackIndex = 0, lineIndex = 7, glow = 1 })), "存在しない行"), "export check: visual line that does not exist");
        T.Ok(HasError(with((x, i) => i.Typography.lines[0].scale = 99), "Typography設定"), "export check: invalid Typography values (existing validator)");
        T.Ok(HasError(with((x, i) => i.Visual.Find(0, 1).glow = 99), "Visual設定"), "export check: invalid Visual values (existing validator)");
        T.Ok(HasError(with((x, i) => i.Fusion.layers[0].count = 9999), "Particle Fusion設定"), "export check: invalid Particle Fusion values (existing validator)");
        T.Ok(HasError(with((x, i) => i.Fusion.layers[0].track = 5), "範囲外"), "export check: a particle layer targeting a track that is not exported");
        T.Ok(HasError(with((x, i) => i.Spatial.events.Add(new LyricSpatialFxEvent { start = 100, duration = 5 })), "Spatial FX"), "export check: a Spatial FX event after the end of the song");
        T.Ok(with((x, i) => i.Typography.stage.center = new Vector3(0, 0, 2)).Warnings.Any(w => w.Contains("Stage中心") && w.Contains("ライブ原点")), "export check: Stage centre differs from the live origin (warning, positions are not shifted)");
        T.Ok(with((x, i) => i.Spatial.songDuration = 20).Warnings.Any(w => w.Contains("Spatial FXの長さ")), "export check: Spatial FX length differs from the lyrics (warning)");
        T.Ok(with((x, i) => x.Perf.tracks[1].enabled = false).Warnings.Any(w => w.Contains("出力しない")), "export check: disabled tracks are reported as not exported");
        T.Ok(HasError(with((x, i) => { x.Perf.tracks[0].enabled = false; x.Perf.tracks[1].enabled = false; }), "有効なトラック"), "export check: nothing exportable");
        var empty = LyricShowExportPlan.Check(new ShowExportInput { Performance = r.Perf, BaseFolder = "Assets", JsonProvided = false });
        T.Ok(empty.CanExport && empty.Notes.Count(n => n.Contains("なし")) >= 4, "export check: GPU lyrics only (no Typography / Visual / Particle / Spatial) is a valid output");

        // D3A / D3B reach the GPU build exactly as selected
        var o = LyricShowExportPlan.GpuOptions(Input(r, null));
        T.Ok(o.typography == r.Typo && o.visual == r.Vis && o.divisions == 0 && o.grouping == LyricGpuGrouping.Single && !o.keepInkAtlas && o.rebuildAtFraction < 0, "export options: Typography and Visual are handed to LyricGpuBuildOptions as the same objects, nothing else is switched on");
        var o2 = LyricShowExportPlan.GpuOptions(new ShowExportInput { Performance = r.Perf });
        T.Ok(o2.typography == null && o2.visual == null, "export options: without D3A / D3B settings the legacy layout is requested");
        T.Ok(LyricShowExportPlan.HasParticles(r.Fusion) && !LyricShowExportPlan.HasParticles(null) && LyricShowExportPlan.HasSpatial(r.Spatial) && !LyricShowExportPlan.HasSpatial(ScriptableObject.CreateInstance<LyricSpatialFxSettings>()), "export options: which exporters run");
    }

    static void PlacementTests()
    {
        // root * child = identity for any stage placement (GPU root carries the stage position / rotation, Spatial FX positions are live-space values)
        foreach (var root in new[] { new[] { new Vector3(0, 1.6f, .8f), new Vector3(0, 180, 0) }, new[] { new Vector3(1, 0, -2), new Vector3(10, 35, -20) }, new[] { new Vector3(0, 0, 0), new Vector3(0, 0, 0) }, new[] { new Vector3(-3, 2, 5), new Vector3(0, 90, 0) } })
        {
            Vector3 cp, ce;
            LyricShowExportPlan.LiveToRoot(root[0], root[1], out cp, out ce);
            var R = LyricMat3.FromEuler(root[1]); var C = LyricMat3.FromEuler(ce);
            var product = R * C;
            T.Ok(Near(product.m00, 1) && Near(product.m11, 1) && Near(product.m22, 1) && Near(product.m01, 0) && Near(product.m02, 0) && Near(product.m10, 0) && Near(product.m12, 0) && Near(product.m20, 0) && Near(product.m21, 0), "placement: root rotation x child rotation = identity (" + root[1] + ")");
            var world = R.Apply(cp) + root[0];
            T.Ok(Near(world, Vector3.zero), "placement: the child's origin lands on the live origin (" + root[0] + ")");
            var live = new Vector3(1.5f, 0.02f, 1.2f);   // a Spatial FX position (live space)
            T.Ok(Near(R.Apply(C.Apply(live) + cp) + root[0], live), "placement: a Spatial FX point keeps its live-space position after the root and child transforms");
        }
        // moving / rotating the whole prefab moves root, GPU glyphs and Spatial FX rigidly together (left / right / depth keep their relation)
        Vector3 pos, eul; LyricShowExportPlan.LiveToRoot(new Vector3(0, 1.6f, .8f), new Vector3(0, 180, 0), out pos, out eul);
        var Rr = LyricMat3.FromEuler(new Vector3(0, 180, 0)); var Rc = LyricMat3.FromEuler(eul);
        var left = new Vector3(-1, 1, 1); var right = new Vector3(1, 1, 1);
        var place = LyricMat3.FromEuler(new Vector3(0, 40, 0)); var shift = new Vector3(5, 0, -3);   // user moves / rotates the prefab
        Func<Vector3, Vector3> viaChild = p => place.Apply(Rr.Apply(Rc.Apply(p) + pos) + new Vector3(0, 1.6f, .8f)) + shift;
        Func<Vector3, Vector3> direct = p => place.Apply(p) + shift;
        T.Ok(Near(viaChild(left), direct(left)) && Near(viaChild(right), direct(right)) && Near(viaChild(right) - viaChild(left), place.Apply(right - left)), "placement: after moving / rotating the prefab the Spatial FX keep their relative layout");
    }

    static void ClipTests()
    {
        float[] t = { 0, 1, 2, 8 }; float[] v = { 0, 1, 2, 8 };
        var shared = new List<ShowCurve> { Curve("Char_A", "material._SongTime", "MeshRenderer", t, v), Curve("Char_A", "m_Enabled", "MeshRenderer", new float[] { 0, 8 }, new float[] { 1, 0 }), Curve("Sys_0", "m_IsActive", "GameObject", new float[] { 0, 1 }, new float[] { 0, 1 }) };
        var spatial = new List<ShowCurve> { Curve("SpatialFx", "material._SongTime", "MeshRenderer", t, v), Curve("SpatialFx", "m_Enabled", "MeshRenderer", new float[] { 0, 8 }, new float[] { 1, 0 }) };
        var errors = new List<string>();
        var merged = LyricShowExportPlan.MergeSpatialCurves(shared, spatial, "SpatialFx", "SpatialFx", errors);
        T.Ok(errors.Count == 0 && merged.Count == 2 && merged.All(c => c.Path == "SpatialFx") && merged[0].Payload == spatial[0].Payload && merged[0].Times == spatial[0].Times, "clip merge: the Spatial FX curves are taken over unchanged (keys, values, payload)");
        errors.Clear();
        var renamed = LyricShowExportPlan.MergeSpatialCurves(shared, spatial, "SpatialFx", "SpatialFx_2", errors);
        T.Ok(errors.Count == 0 && renamed.All(c => c.Path == "SpatialFx_2") && renamed.Select(c => c.Property).SequenceEqual(new[] { "material._SongTime", "m_Enabled" }), "clip merge: the binding path follows a renamed child");
        errors.Clear();
        var nested = LyricShowExportPlan.MergeSpatialCurves(shared, new List<ShowCurve> { Curve("SpatialFx/Inner", "m_IsActive", "GameObject", new float[] { 0 }, new float[] { 1 }) }, "SpatialFx", "Show/SpatialFx", errors);
        T.Ok(errors.Count == 0 && nested[0].Path == "Show/SpatialFx/Inner", "clip merge: nested paths keep their tail");
        errors.Clear();
        LyricShowExportPlan.MergeSpatialCurves(shared, new List<ShowCurve> { Curve("Other", "m_Enabled", "MeshRenderer", new float[] { 0 }, new float[] { 1 }) }, "SpatialFx", "SpatialFx", errors);
        T.Ok(errors.Count == 1 && errors[0].Contains("想定外のパス"), "clip merge: an unexpected path is an error, not a silent drop");
        errors.Clear();
        shared.Add(Curve("SpatialFx", "m_Enabled", "MeshRenderer", new float[] { 0 }, new float[] { 1 }));
        LyricShowExportPlan.MergeSpatialCurves(shared, spatial, "SpatialFx", "SpatialFx", errors);
        T.Ok(errors.Count == 1 && errors[0].Contains("同じバインディング"), "clip merge: a duplicate binding is an error (nothing is replaced silently)");
        errors.Clear(); LyricShowExportPlan.MergeSpatialCurves(shared, new List<ShowCurve>(), "SpatialFx", "SpatialFx", errors);
        T.Ok(errors.Count == 1, "clip merge: an empty Spatial FX clip is an error");
        T.Ok(LyricShowExportPlan.FreeName("SpatialFx", new[] { "A", "B" }) == "SpatialFx" && LyricShowExportPlan.FreeName("SpatialFx", new[] { "SpatialFx" }) == "SpatialFx_2" && LyricShowExportPlan.FreeName("SpatialFx", new[] { "SpatialFx", "SpatialFx_2" }) == "SpatialFx_3", "clip merge: a child name that is taken gets a free one");

        // animator binding paths must exist in the saved prefab
        var prefabPaths = new HashSet<string> { "Char_A", "Sys_0", "SpatialFx", "SpatialFx/Inner" };
        T.Ok(LyricShowExportPlan.UnresolvedPaths(new[] { "", "Char_A", "SpatialFx", "SpatialFx/Inner" }, prefabPaths).Count == 0, "bindings: all paths resolve (the root is the empty path)");
        var lost = LyricShowExportPlan.UnresolvedPaths(new[] { "Char_A", "Missing", "Missing", "SpatialFx/Nope" }, prefabPaths);
        T.Ok(lost.Count == 2 && lost.Contains("Missing") && lost.Contains("SpatialFx/Nope"), "bindings: unresolved paths are reported once each");

        // the one time axis
        var ends = new List<float>();
        T.Ok(LyricShowExportPlan.CheckSongTime(shared.Concat(spatial), ends).Count == 0 && ends.Count == 2 && ends.All(e => Near(e, 8)), "time axis: GPU and Spatial FX _SongTime curves are the same linear time (0 -> duration)");
        var skew = new List<ShowCurve> { Curve("X", "material._SongTime", "MeshRenderer", new float[] { 0, 8 }, new float[] { 0, 4 }) };
        T.Ok(LyricShowExportPlan.CheckSongTime(skew, new List<float>()).Any(e => e.Contains("時間と一致しません")), "time axis: a curve that is not the time itself is detected");
        var late = new List<ShowCurve> { Curve("X", "material._SongTime", "MeshRenderer", new float[] { 1, 8 }, new float[] { 1, 8 }) };
        T.Ok(LyricShowExportPlan.CheckSongTime(late, new List<float>()).Any(e => e.Contains("0秒から")), "time axis: a curve that does not start at 0 is detected");
        T.Ok(LyricShowExportPlan.CheckSongTime(new List<ShowCurve> { Curve("X", "material._SongTime", "MeshRenderer", new float[] { 0 }, new float[] { 0 }) }, new List<float>()).Count == 1, "time axis: a one-key curve is detected");

        // report
        var r = Applied(); var check = LyricShowExportPlan.Check(Input(r, Plan(r, ShowTests.Valid(r))));
        var report = LyricShowExportPlan.ReportText(check, new ShowExportSummary { Folder = "Assets/Out/X", PrefabPath = "Assets/Out/X/X.prefab", ClipPath = "Assets/Out/X/C.anim", SpatialChild = "SpatialFx", GpuRenderers = 1, ParticleSystems = 12, SpatialEvents = 3, Bindings = 20, Duration = 8.5f });
        T.Ok(report.Contains("Particle System 12") && report.Contains("Spatial FX 3") && report.Contains("Renderer 1") && report.Contains("8.5 秒") && report.Contains("未検証") && report.Contains("X.prefab"), "report: lists what the prefab contains and what is unverified");
    }

    static void SpatialLengthTests()
    {
        // matchLineLength: the planner's resolved value, the diff / preview text and the planned Spatial FX clip data all agree
        var r = ShowTests.MakeRig(); string json = ShowTests.Valid(r);
        var plan = Plan(r, json);
        var add = plan.Changes.FirstOrDefault(c => c.Area == "spatialFx" && c.Field.Contains("追加") && c.Scope.Contains("circle"));
        T.Ok(add != null && add.After.Contains("出力時刻 3.5〜7.5秒") && add.After.Contains("行の長さ 4秒に合わせる"), "matchLineLength: the diff shows the resolved output time, not the raw 0〜2 s default (" + (add == null ? "none" : add.After) + ")");
        var pv = LyricShowPreview.Build(plan, r.Targets);
        var row = pv.Timeline.First(x => x.Area == "spatialFx" && x.Text.Contains("魔法陣"));
        T.Ok(Near(row.Start, 3.5f) && Near(row.End, 7.5f), "matchLineLength: the preview timeline row is the resolved time");
        LyricShowCompose.Apply(plan, r.Targets, new ShowApplyHooks());
        var sp = r.Spatial.Plan(r.Perf);
        var circle = sp.events.First(e => e.ev.label == "circle");
        T.Ok(sp.IsValid && Near(circle.start, 3.5f) && Near(circle.duration, 4f), "matchLineLength: the exporter's plan (what the clip and mesh are built from) resolves to the same 3.5 s start / 4 s length");
        var data = LyricSpatialFxMeshData.Build(sp);
        T.Ok(data.positions.Length > 0 && data.indices.Length > 0, "matchLineLength: the mesh data builds from the resolved plan");
        // the second plan over the applied state has no (出力時刻) noise: the line-anchored events are unchanged
        var again = Plan(r, json);
        T.Ok(again.Changes.Count == 0, "matchLineLength: re-planning after applying has no changes");
        // a Spatial FX update of a line-anchored event reports its output time
        string moved = ShowTests.V(json, "\"radius\":2.2", "\"radius\":2.4");
        var upd = Plan(r, moved);
        T.Ok(upd.Changes.Any(c => c.Area == "spatialFx" && c.Field == "radius") && upd.Changes.Any(c => c.Area == "spatialFx" && c.Field.Contains("出力時刻") && c.After.Contains("3.5〜7.5")), "matchLineLength: an updated line-anchored event lists its output time too");
    }
}
