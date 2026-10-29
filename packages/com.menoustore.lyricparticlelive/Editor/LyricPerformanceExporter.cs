using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using Object = UnityEngine.Object;

namespace LyricParticleLive
{
    public sealed class LyricPerformanceExportResult
    {
        public string folder, prefabPath, clipPath, controllerPath;
        public int glyphCount;
        public readonly List<string> trackNames = new List<string>();
        public LyricExportMetrics metrics;
    }

    public sealed class LyricExportOptions
    {
        // Leaves out clip channels that only repeat what the Prefab/Material already holds (see LyricClipChannels). Off = former output.
        public bool optimizeClips = true;
        public bool logMetrics = true;
    }

    // Exports every enabled track of a LyricPerformance as ONE prefab + ONE AnimationClip on a shared time axis.
    // Reuses LyricTimelineBuilder (Build / MakeClip) per track; the song-local curves are only shifted by Time Offset and
    // re-pathed under the track's object, so each track looks the same as a single-song export.
    // The LyricPerformance and LyricSong assets are only read. Output always goes to a NEW folder; a failure removes that folder again.
    public static class LyricPerformanceExporter
    {
        public const string ClipName = "LyricPerformance";

        // Throws OperationCanceledException when the user presses Cancel in the progress bar; the new folder is removed again.
        public static LyricPerformanceExportResult Export(LyricPerformance performance, string baseFolder, LyricExportOptions options = null)
        {
            options = options ?? new LyricExportOptions();
            var metrics = new LyricExportMetrics { label = "Performance", optimized = options.optimizeClips };
            var clipOptions = options.optimizeClips ? LyricClipOptions.Lean : LyricClipOptions.Legacy;
            var clipStats = new LyricClipStats();
            metrics.Start();
            var plan = LyricPerformanceExportPlan.Create(performance);
            if (!plan.IsValid) throw new InvalidOperationException(string.Join("\n", plan.errors.ToArray()));
            baseFolder = LyricExportPaths.NormalizeFolder(baseFolder);
            if (!AssetDatabase.IsValidFolder(baseFolder)) throw new InvalidOperationException("出力先フォルダーが存在しません：" + baseFolder);

            var rigs = new List<LyricRig>();
            GameObject root = null;
            AnimationClip clip = null;
            string folder = null;
            bool created = false;
            bool succeeded = false;
            try
            {
                // 1. Build every track in memory first. Nothing is written to the project if a song cannot be built.
                for (int i = 0; i < plan.tracks.Count; i++)
                {
                    var tp = plan.tracks[i];
                    Progress("「" + tp.track.name + "」を構築しています", .3f * i / plan.tracks.Count);
                    using (metrics.Measure(LyricExportMetrics.PhaseRig))
                    {
                        try { rigs.Add(LyricTimelineBuilder.Build(tp.track.song)); }
                        catch (Exception ex) { throw new InvalidOperationException("トラック「" + tp.track.name + "」：" + ex.GetBaseException().Message, ex); }
                    }
                }

                // 2. A new, never-reused folder.
                Progress("出力フォルダーを作成しています", .3f);
                folder = AssetDatabase.GenerateUniqueAssetPath(baseFolder + "/" + LyricExportNaming.Sanitize(performance.name, "Performance"));
                if (string.IsNullOrEmpty(AssetDatabase.CreateFolder(baseFolder, Path.GetFileName(folder)))) throw new IOException("出力フォルダーを作成できませんでした：" + folder);
                created = true;

                // 3. Per-track assets (atlas / glyph meshes / materials) in their own sub-folder, so names never collide across tracks.
                var bindings = new List<EditorCurveBinding>();
                var curves = new List<AnimationCurve>();
                int fps = 1;
                for (int i = 0; i < plan.tracks.Count; i++)
                {
                    var tp = plan.tracks[i]; var rig = rigs[i]; var song = tp.track.song;
                    float trackBase = .3f + .4f * i / plan.tracks.Count, trackSpan = .4f / plan.tracks.Count;
                    Progress("「" + tp.track.name + "」のアセットを書き出しています", trackBase);
                    string trackFolder = folder + "/" + tp.objectName;
                    Texture2D atlas;
                    using (metrics.Measure(LyricExportMetrics.PhaseAssets))
                    {
                        AssetDatabase.CreateFolder(folder, tp.objectName);
                        AssetDatabase.CreateFolder(trackFolder, "Characters");
                        atlas = SaveAtlas(rig, trackFolder + "/GlyphAtlas.png");
                        // One batched import for the track's meshes/materials. Nothing else touches the AssetDatabase inside the batch,
                        // and StopAssetEditing always runs (also on cancel/error) before the caller removes the folder again.
                        AssetDatabase.StartAssetEditing();
                        try
                        {
                            for (int g = 0; g < rig.glyphs.Count; g++)
                            {
                                var glyph = rig.glyphs[g];
                                if (g % 25 == 0) Progress("「" + tp.track.name + "」のMesh/Materialを書き出しています " + g + " / " + rig.glyphs.Count, trackBase + trackSpan * g / rig.glyphs.Count);
                                string stem = trackFolder + "/Characters/L" + glyph.lineIndex.ToString("D3") + "_" + glyph.gameObject.name;
                                glyph.material.mainTexture = atlas;
                                AssetDatabase.CreateAsset(glyph.mesh, stem + ".asset");
                                AssetDatabase.CreateAsset(glyph.material, stem + ".mat");
                            }
                        }
                        finally { AssetDatabase.StopAssetEditing(); }
                    }
                    metrics.renderers += rig.glyphs.Count;
                    foreach (var glyph in rig.glyphs) metrics.vertices += glyph.mesh.vertexCount;

                    // The track object carries Position Offset / Scale, so the song's own Visual pose is reset (the preview ignores it too).
                    var visual = rig.root.transform.Find("Visual");
                    visual.localPosition = Vector3.zero; visual.localEulerAngles = Vector3.zero;
                    using (metrics.Measure(LyricExportMetrics.PhaseClip))
                    {
                        var trackBindings = new List<EditorCurveBinding>();
                        var trackCurves = new List<AnimationCurve>();
                        LyricTimelineBuilder.BuildCurves(rig, song.Duration, song.bakeFPS, -1, 0, clipOptions, clipStats, trackBindings, trackCurves);
                        AddShiftedCurves(trackBindings, trackCurves, tp.objectName, tp.timeOffset, bindings, curves);
                    }
                    fps = Mathf.Max(fps, song.bakeFPS);
                }

                // 4. One prefab: root / <track object> / Visual / Line / Char.
                Progress("Prefabを作成しています", .75f);
                root = new GameObject(plan.rootName);
                var stage = plan.tracks[0].track.song;   // same placement the single-song export would use for the first track
                root.transform.localPosition = stage.position; root.transform.localEulerAngles = stage.rotation;
                for (int i = 0; i < plan.tracks.Count; i++)
                {
                    var tp = plan.tracks[i];
                    var container = new GameObject(tp.objectName);
                    container.transform.SetParent(root.transform, false);
                    container.transform.localPosition = tp.positionOffset;
                    container.transform.localScale = new Vector3(tp.scale, tp.scale, tp.scale);
                    rigs[i].root.transform.Find("Visual").SetParent(container.transform, false);
                }

                // 5. One shared clip, played by an Animator on the prefab root. No Editor script / PlayableDirector needed at runtime.
                Progress("AnimationClipを保存しています", .8f);
                clip = new AnimationClip { name = ClipName, frameRate = fps };
                using (metrics.Measure(LyricExportMetrics.PhaseClip)) AnimationUtility.SetEditorCurves(clip, bindings.ToArray(), curves.ToArray());
                metrics.bindings = bindings.Count;
                foreach (var c in curves) metrics.keys += c.length;
                string clipPath = folder + "/" + ClipName + ".anim";
                using (metrics.Measure(LyricExportMetrics.PhaseAssets)) AssetDatabase.CreateAsset(clip, clipPath);
                string controllerPath = folder + "/" + ClipName + "_Autoplay.controller";
                var controller = AnimatorController.CreateAnimatorControllerAtPath(controllerPath);
                var machine = controller.layers[0].stateMachine;
                var state = machine.AddState(ClipName); state.motion = clip; machine.defaultState = state;
                EditorUtility.SetDirty(controller);
                var animator = root.AddComponent<Animator>();
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate; animator.runtimeAnimatorController = controller;
                string prefabPath = folder + "/" + plan.rootName + ".prefab";
                Progress("Prefabを保存しています", .9f);
                using (metrics.Measure(LyricExportMetrics.PhaseAssets))
                {
                    bool success;
                    var saved = PrefabUtility.SaveAsPrefabAsset(root, prefabPath, out success);
                    if (!success || !saved) throw new IOException("Prefabを保存できませんでした：" + prefabPath);

                    File.WriteAllText(folder + "/SETUP.txt", SetupText(plan, plan.duration));
                    AssetDatabase.SaveAssets(); AssetDatabase.Refresh();
                }
                succeeded = true;
                var result = new LyricPerformanceExportResult { folder = folder, prefabPath = prefabPath, clipPath = clipPath, controllerPath = controllerPath };
                foreach (var tp in plan.tracks) result.trackNames.Add(tp.objectName);
                foreach (var rig in rigs) result.glyphCount += rig.glyphs.Count;
                metrics.Stop();
                metrics.tracks = plan.tracks.Count;
                metrics.bindingsBeforeOptimization = clipStats.BindingsBefore;
                metrics.keysBeforeEstimate = clipStats.KeysBeforeEstimate;
                metrics.ScanFolder(folder);
                result.metrics = metrics;
                if (options.logMetrics) { Debug.Log(metrics.Summary()); Debug.Log(metrics.OneLine()); }
                return result;
            }
            catch
            {
                if (created) SafeDelete(folder);   // never leave a half-written export behind
                throw;
            }
            finally
            {
                if (root) Object.DestroyImmediate(root);
                if (clip && !AssetDatabase.Contains(clip)) Object.DestroyImmediate(clip);
                foreach (var rig in rigs) rig.Dispose();
                EditorUtility.ClearProgressBar();
                if (!succeeded) metrics.Stop();
            }
        }

        // Cancelable progress; Cancel aborts the export (the caller's catch removes the half-written folder).
        static void Progress(string info, float progress)
        {
            if (EditorUtility.DisplayCancelableProgressBar("Performanceを出力", info, Mathf.Clamp01(progress)))
                throw new OperationCanceledException("出力をキャンセルしました。");
        }

        // Cleanup must never hide the original error.
        static void SafeDelete(string folder)
        {
            try { AssetDatabase.DeleteAsset(folder); }
            catch (Exception ex) { Debug.LogWarning("作成途中のフォルダーを削除できませんでした。手動で削除してください：" + folder + "\n" + ex.Message); }
        }

        static Texture2D SaveAtlas(LyricRig rig, string path)
        {
            File.WriteAllBytes(path, rig.atlas.EncodeToPNG());
            AssetDatabase.ImportAsset(path);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.sRGBTexture = false; importer.mipmapEnabled = false; importer.alphaSource = TextureImporterAlphaSource.FromInput;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.maxTextureSize = Mathf.Max(rig.atlas.width, rig.atlas.height);
            importer.wrapMode = TextureWrapMode.Clamp; importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        // Copies one track's curves into the shared lists: path gets the track object as prefix, time gets the Time Offset.
        static void AddShiftedCurves(List<EditorCurveBinding> source, List<AnimationCurve> sourceCurves, string trackObject, float offset, List<EditorCurveBinding> bindings, List<AnimationCurve> curves)
        {
            for (int b = 0; b < source.Count; b++)
            {
                var binding = source[b];
                var keys = new List<ClipKey>();
                foreach (var k in sourceCurves[b].keys) keys.Add(new ClipKey(k.time, k.value));
                bool stepped = binding.propertyName == "m_Enabled";   // the only constant-tangent (visibility) curve MakeClip writes
                var curve = new AnimationCurve();
                foreach (var k in LyricClipRemap.Shift(keys, offset, stepped)) curve.AddKey(new Keyframe(k.time, k.value));
                var mode = stepped ? AnimationUtility.TangentMode.Constant : AnimationUtility.TangentMode.Linear;
                for (int i = 0; i < curve.length; i++)
                {
                    AnimationUtility.SetKeyLeftTangentMode(curve, i, mode);
                    AnimationUtility.SetKeyRightTangentMode(curve, i, mode);
                }
                bindings.Add(EditorCurveBinding.FloatCurve(LyricClipRemap.Path(trackObject, binding.path), binding.type, binding.propertyName));
                curves.Add(curve);
            }
        }

        static string SetupText(LyricPerformanceExportPlan plan, float duration)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("Lyric Performance 出力（複数トラック）\n\n");
            sb.Append(plan.rootName + ".prefab をシーンへ配置すると、ルートのAnimator（" + ClipName + "_Autoplay.controller）が " + ClipName + ".anim を自動再生します。\n");
            sb.Append("全トラックは1つのクリップ上の共通時間軸で同期して再生されます（長さ " + duration.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + " 秒）。\n");
            sb.Append("音源は含みません。別途配置してください。\n");
            sb.Append("アニメーションの参照パスはPrefabルート基準です。Prefab内の階層名・トラック名を変更しないでください。\n");
            sb.Append("VRChatアバターのFX Animator連携（パラメーター・メニュー・Write Defaults）は今回の出力には含まれません。\n\n");
            sb.Append("トラック（出力順）\n");
            foreach (var t in plan.tracks)
                sb.Append("- " + t.objectName + "  曲=" + t.track.song.name + "  Time Offset=" + t.timeOffset.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) +
                    "秒  Scale=" + t.scale.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + "\n");
            return sb.ToString();
        }
    }
}
