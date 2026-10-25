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
    }

    // Exports every enabled track of a LyricPerformance as ONE prefab + ONE AnimationClip on a shared time axis.
    // Reuses LyricTimelineBuilder (Build / MakeClip) per track; the song-local curves are only shifted by Time Offset and
    // re-pathed under the track's object, so each track looks the same as a single-song export.
    // The LyricPerformance and LyricSong assets are only read. Output always goes to a NEW folder; a failure removes that folder again.
    public static class LyricPerformanceExporter
    {
        public const string ClipName = "LyricPerformance";

        public static LyricPerformanceExportResult Export(LyricPerformance performance, string baseFolder)
        {
            var plan = LyricPerformanceExportPlan.Create(performance);
            if (!plan.IsValid) throw new InvalidOperationException(string.Join("\n", plan.errors.ToArray()));
            baseFolder = LyricExportPaths.NormalizeFolder(baseFolder);
            if (!AssetDatabase.IsValidFolder(baseFolder)) throw new InvalidOperationException("出力先フォルダーが存在しません：" + baseFolder);

            var rigs = new List<LyricRig>();
            GameObject root = null;
            AnimationClip clip = null;
            string folder = null;
            bool created = false;
            try
            {
                // 1. Build every track in memory first. Nothing is written to the project if a song cannot be built.
                for (int i = 0; i < plan.tracks.Count; i++)
                {
                    var tp = plan.tracks[i];
                    EditorUtility.DisplayProgressBar("Performanceを出力", "「" + tp.track.name + "」を構築しています", .3f * i / plan.tracks.Count);
                    try { rigs.Add(LyricTimelineBuilder.Build(tp.track.song)); }
                    catch (Exception ex) { throw new InvalidOperationException("トラック「" + tp.track.name + "」：" + ex.GetBaseException().Message, ex); }
                }

                // 2. A new, never-reused folder.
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
                    EditorUtility.DisplayProgressBar("Performanceを出力", "「" + tp.track.name + "」のアセットを書き出しています", .3f + .4f * i / plan.tracks.Count);
                    string trackFolder = folder + "/" + tp.objectName;
                    AssetDatabase.CreateFolder(folder, tp.objectName);
                    AssetDatabase.CreateFolder(trackFolder, "Characters");
                    var atlas = SaveAtlas(rig, trackFolder + "/GlyphAtlas.png");
                    foreach (var glyph in rig.glyphs)
                    {
                        string stem = trackFolder + "/Characters/L" + glyph.lineIndex.ToString("D3") + "_" + glyph.gameObject.name;
                        glyph.material.mainTexture = atlas;
                        AssetDatabase.CreateAsset(glyph.mesh, stem + ".asset");
                        AssetDatabase.CreateAsset(glyph.material, stem + ".mat");
                    }

                    // The track object carries Position Offset / Scale, so the song's own Visual pose is reset (the preview ignores it too).
                    var visual = rig.root.transform.Find("Visual");
                    visual.localPosition = Vector3.zero; visual.localEulerAngles = Vector3.zero;
                    var single = LyricTimelineBuilder.MakeClip(rig, song.Duration, song.bakeFPS);
                    try { AddShiftedCurves(single, tp.objectName, tp.timeOffset, bindings, curves); }
                    finally { Object.DestroyImmediate(single); }
                    fps = Mathf.Max(fps, song.bakeFPS);
                }

                // 4. One prefab: root / <track object> / Visual / Line / Char.
                EditorUtility.DisplayProgressBar("Performanceを出力", "Prefabを作成しています", .75f);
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
                clip = new AnimationClip { name = ClipName, frameRate = fps };
                AnimationUtility.SetEditorCurves(clip, bindings.ToArray(), curves.ToArray());
                string clipPath = folder + "/" + ClipName + ".anim";
                AssetDatabase.CreateAsset(clip, clipPath);
                string controllerPath = folder + "/" + ClipName + "_Autoplay.controller";
                var controller = AnimatorController.CreateAnimatorControllerAtPath(controllerPath);
                var machine = controller.layers[0].stateMachine;
                var state = machine.AddState(ClipName); state.motion = clip; machine.defaultState = state;
                EditorUtility.SetDirty(controller);
                var animator = root.AddComponent<Animator>();
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate; animator.runtimeAnimatorController = controller;
                string prefabPath = folder + "/" + plan.rootName + ".prefab";
                bool success;
                var saved = PrefabUtility.SaveAsPrefabAsset(root, prefabPath, out success);
                if (!success || !saved) throw new IOException("Prefabを保存できませんでした：" + prefabPath);

                File.WriteAllText(folder + "/SETUP.txt", SetupText(plan, plan.duration));
                AssetDatabase.SaveAssets(); AssetDatabase.Refresh();
                var result = new LyricPerformanceExportResult { folder = folder, prefabPath = prefabPath, clipPath = clipPath, controllerPath = controllerPath };
                foreach (var tp in plan.tracks) result.trackNames.Add(tp.objectName);
                foreach (var rig in rigs) result.glyphCount += rig.glyphs.Count;
                return result;
            }
            catch
            {
                if (created) AssetDatabase.DeleteAsset(folder);   // never leave a half-written export behind
                throw;
            }
            finally
            {
                if (root) Object.DestroyImmediate(root);
                if (clip && !AssetDatabase.Contains(clip)) Object.DestroyImmediate(clip);
                foreach (var rig in rigs) rig.Dispose();
                EditorUtility.ClearProgressBar();
            }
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

        // Copies a single-song clip into the shared lists: path gets the track object as prefix, time gets the Time Offset.
        static void AddShiftedCurves(AnimationClip source, string trackObject, float offset, List<EditorCurveBinding> bindings, List<AnimationCurve> curves)
        {
            foreach (var binding in AnimationUtility.GetCurveBindings(source))
            {
                var original = AnimationUtility.GetEditorCurve(source, binding);
                var keys = new List<ClipKey>();
                foreach (var k in original.keys) keys.Add(new ClipKey(k.time, k.value));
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
