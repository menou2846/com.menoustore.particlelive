using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace LyricParticleLive
{
    public sealed class LyricGpuExportResult
    {
        public string folder, prefabPath, clipPath, controllerPath, eventsPath, reportPath;
        public LyricGpuMetrics gpu, legacyEstimate;
        public LyricGpuLayoutResult layout;     // D3B-4B: only with LyricGpuBuildOptions.keepInkAtlas
        public LyricInkAtlas inkAtlas;          // D3B-4B: atlas alpha (the ink coverage the shader uses), only with keepInkAtlas
        public readonly List<string> warnings = new List<string>();
    }

    // Unity half 2/2: writes the GPU-integrated output of a LyricPerformance as ONE prefab + ONE AnimationClip on the shared time axis.
    // Always a NEW folder next to the other exports; nothing existing is overwritten, and a failure removes the new folder again.
    // The LyricPerformance / LyricSong assets are only read.
    public static class LyricGpuExporter
    {
        public const string ClipName = "LyricPerformanceGPU";

        public static LyricGpuExportResult Export(LyricPerformance performance, string baseFolder, LyricGpuBuildOptions options)
        {
            baseFolder = LyricExportPaths.NormalizeFolder(baseFolder);
            if (!AssetDatabase.IsValidFolder(baseFolder)) throw new InvalidOperationException("出力先フォルダーが存在しません：" + baseFolder);
            LyricGpuBuild build = null;
            GameObject root = null;
            AnimationClip clip = null;
            string folder = null;
            bool created = false;
            try
            {
                EditorUtility.DisplayProgressBar("GPU Lyricを出力", "アトラスとメッシュを構築しています", .2f);
                build = LyricGpuBuilder.Build(performance, options);
                var layout = build.layout;

                folder = AssetDatabase.GenerateUniqueAssetPath(baseFolder + "/" + LyricExportNaming.Sanitize(performance.name, "Performance") + "_GPU");
                if (string.IsNullOrEmpty(AssetDatabase.CreateFolder(baseFolder, Path.GetFileName(folder)))) throw new IOException("出力フォルダーを作成できませんでした：" + folder);
                created = true;

                EditorUtility.DisplayProgressBar("GPU Lyricを出力", "アセットを書き出しています", .5f);
                var atlas = SaveAtlas(build.atlas, folder + "/GlyphAtlas.png");
                for (int i = 0; i < layout.groups.Count; i++)
                {
                    string stem = folder + "/" + layout.groups[i].name;
                    AssetDatabase.CreateAsset(build.meshes[i], stem + "_Mesh.asset");
                    AssetDatabase.CreateAsset(build.dataTextures[i], stem + "_GlyphData.asset");
                    build.materials[i].SetTexture("_MainTex", atlas);
                    AssetDatabase.CreateAsset(build.materials[i], stem + ".mat");
                }

                // One prefab: root / <group renderer>. Placement = the first track's stage, as in the multi-track export.
                var stage = build.plan.tracks[0].track.song;
                string rootName = LyricExportNaming.Sanitize(performance.name, "Performance") + "_GPU";
                root = new GameObject(rootName);
                root.transform.localPosition = stage.position; root.transform.localEulerAngles = stage.rotation;
                var bindings = new List<EditorCurveBinding>(); var curves = new List<AnimationCurve>();
                float duration = layout.duration;
                for (int i = 0; i < layout.groups.Count; i++)
                {
                    var go = new GameObject(layout.groups[i].name);
                    go.transform.SetParent(root.transform, false);
                    go.AddComponent<MeshFilter>().sharedMesh = build.meshes[i];
                    var renderer = go.AddComponent<MeshRenderer>();
                    renderer.sharedMaterial = build.materials[i];
                    renderer.shadowCastingMode = ShadowCastingMode.Off; renderer.receiveShadows = false;
                    // The single time source: material._SongTime runs 0 -> duration. m_Enabled switches the renderer off at the end.
                    bindings.Add(EditorCurveBinding.FloatCurve(go.name, typeof(MeshRenderer), "material._SongTime"));
                    curves.Add(AnimationCurve.Linear(0, 0, duration, duration));
                    bindings.Add(EditorCurveBinding.FloatCurve(go.name, typeof(MeshRenderer), "m_Enabled"));
                    curves.Add(LyricCurveOptimizer.Visibility(0, duration, duration));
                }
                clip = new AnimationClip { name = ClipName, frameRate = 60 };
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
                string prefabPath = folder + "/" + rootName + ".prefab";
                bool success;
                var saved = PrefabUtility.SaveAsPrefabAsset(root, prefabPath, out success);
                if (!success || !saved) throw new IOException("Prefabを保存できませんでした：" + prefabPath);

                var events = LyricGpuEvents.Build(layout.glyphs);
                string eventsPath = folder + "/LyricGpuEvents.tsv";
                File.WriteAllText(eventsPath, LyricGpuEvents.ToTsv(events));
                File.WriteAllText(folder + "/SETUP.txt", SetupText(rootName, layout, duration));

                var result = new LyricGpuExportResult { folder = folder, prefabPath = prefabPath, clipPath = clipPath, controllerPath = controllerPath, eventsPath = eventsPath, reportPath = folder + "/GpuReport.txt" };
                result.warnings.AddRange(layout.warnings);
                if (options != null && options.keepInkAtlas) { result.layout = layout; result.inkAtlas = LyricInkAtlasReader.FromTexture(build.atlas); }
                result.gpu = LyricGpuMetrics.Gpu(layout);
                result.legacyEstimate = LyricGpuMetrics.LegacyEstimate(build.plan, layout);
                File.WriteAllText(result.reportPath, ReportText(result, build));
                AssetDatabase.SaveAssets(); AssetDatabase.Refresh();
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
                if (build != null) build.Dispose();
                EditorUtility.ClearProgressBar();
            }
        }

        static Texture2D SaveAtlas(Texture2D atlas, string path)
        {
            File.WriteAllBytes(path, atlas.EncodeToPNG());
            AssetDatabase.ImportAsset(path);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.sRGBTexture = false; importer.mipmapEnabled = false; importer.alphaSource = TextureImporterAlphaSource.FromInput;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.maxTextureSize = Mathf.Max(atlas.width, atlas.height);
            importer.wrapMode = TextureWrapMode.Clamp; importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        static string SetupText(string rootName, LyricGpuLayoutResult layout, float duration)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var sb = new System.Text.StringBuilder();
            sb.Append("GPU統合リリック（Phase B1 PoC）\n\n");
            sb.Append(rootName + ".prefab をシーンへ配置すると、ルートのAnimatorが " + ClipName + ".anim を自動再生します（長さ " + duration.ToString("0.###", inv) + " 秒）。\n");
            sb.Append("全文字は " + layout.groups.Count + " 個のRendererで描画され、各Rendererの material._SongTime 1本の曲線が共通時間軸です。\n");
            sb.Append("Editor上の確認: マテリアルの _SongTime を手で動かすと、Playせずに任意の時刻の見た目を確認できます（-1 で非表示）。\n");
            sb.Append("VRChatアバター内蔵: クリップ内の参照パスはPrefabルート基準です。既存の「ライブ」GameObject配下に置き、同じ曲線をFXのクリップへ移して使います。\n");
            sb.Append("アバターの頭や手には追従しません（ワールド固定の原点基準）。FX Animator連携・Modular Avatar連携は今回の出力に含まれません。\n");
            sb.Append("Particle System連動用のイベント時刻は LyricGpuEvents.tsv（_SongTime と同じ時間軸）。\n");
            sb.Append("音源は含みません。\n");
            return sb.ToString();
        }

        static string ReportText(LyricGpuExportResult r, LyricGpuBuild build)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("GPU統合リリック 計測メモ（Unityでの実GPU負荷・VRChat実機は未測定）\n\n");
            sb.Append(LyricGpuMetrics.Format(r.gpu, r.legacyEstimate));
            sb.Append("\n従来方式の値は同じ文字配置から算出した値です（キーフレームはLinear最適化前の上限）。実測は「比較レポート」メニューで同条件の従来出力を生成して読み戻してください。\n");
            if (r.warnings.Count > 0) { sb.Append("\nGPU方式で未対応の指定（代替表示）:\n"); foreach (var w in r.warnings) sb.Append("- " + w + "\n"); }
            return sb.ToString();
        }
    }

    // Reads generated assets back (needs Unity): Renderer / Material / Mesh / Animation counts and file sizes of one export folder.
    public static class LyricGpuMeasure
    {
        public static LyricGpuMetrics FromFolder(string label, string folder, string prefabPath, string clipPath)
        {
            var m = new LyricGpuMetrics { label = label, estimated = false };
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab)
            {
                var renderers = prefab.GetComponentsInChildren<MeshRenderer>(true);
                m.renderers = renderers.Length;
                var materials = new HashSet<Material>(); var meshes = new HashSet<Mesh>(); var dataTextures = new HashSet<Texture2D>();
                foreach (var r in renderers)
                {
                    foreach (var material in r.sharedMaterials) if (material) materials.Add(material);
                    var filter = r.GetComponent<MeshFilter>();
                    if (filter && filter.sharedMesh) meshes.Add(filter.sharedMesh);
                }
                m.materials = materials.Count; m.meshes = meshes.Count;
                foreach (var mesh in meshes)
                {
                    m.vertices += mesh.vertexCount;
                    for (int i = 0; i < mesh.subMeshCount; i++) m.triangles += (int)(mesh.GetIndexCount(i) / 3);
                }
                foreach (var material in materials)
                    if (material.HasProperty("_GlyphData") && material.GetTexture("_GlyphData") is Texture2D) dataTextures.Add((Texture2D)material.GetTexture("_GlyphData"));
                m.dataTextures = dataTextures.Count;
                foreach (var t in dataTextures) m.dataTextureBytes += (long)t.width * t.height * 16;
                m.glyphs = prefab.GetComponentsInChildren<Transform>(true).Count(t => t.name.StartsWith("Char_"));
            }
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(clipPath);
            if (clip)
            {
                foreach (var binding in AnimationUtility.GetCurveBindings(clip))
                {
                    m.animationBindings++;
                    var curve = AnimationUtility.GetEditorCurve(clip, binding);
                    if (curve != null) m.animationKeyframes += curve.length;
                }
            }
            string absolute = Path.GetFullPath(folder);
            if (Directory.Exists(absolute))
            {
                foreach (var file in Directory.GetFiles(absolute, "*", SearchOption.AllDirectories))
                {
                    if (file.EndsWith(".meta", StringComparison.Ordinal)) m.metaFiles++;
                    else
                    {
                        m.assetFiles++;
                        if (file.EndsWith("GlyphAtlas.png", StringComparison.Ordinal))
                        {
                            var atlas = AssetDatabase.LoadAssetAtPath<Texture2D>(folder + file.Substring(absolute.Length).Replace('\\', '/'));
                            if (atlas) m.atlasBytes += (long)atlas.width * atlas.height * 4;   // imported Uncompressed RGBA32
                        }
                    }
                }
                m.metaFiles += 1;   // the folder's own .meta lives in its parent
            }
            return m;
        }
    }
}
