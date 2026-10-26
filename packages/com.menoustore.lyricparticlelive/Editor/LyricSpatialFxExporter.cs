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
    public sealed class LyricSpatialFxExportResult
    {
        public LyricSpatialFxPlan plan;
        public string folder, prefabPath, clipPath, controllerPath, meshPath, materialPath, reportPath;
        public int measuredRenderers, measuredMaterials, measuredMeshes, measuredParticleSystems, measuredVertices, measuredBindings, measuredKeyframes, assetFiles;
    }

    // Spatial FX (Phase D1), Unity half: ONE prefab (root Animator + one child MeshRenderer), ONE mesh, ONE material, ONE AnimationClip.
    // Always a NEW folder; nothing existing is overwritten and a failure removes the new folder again. LyricPerformance / LyricSong are only read.
    // The output is serialized data only: no script, no Timeline / PlayableDirector, no Particle System.
    public static class LyricSpatialFxExporter
    {
        public const string ShaderName = "LyricParticleLive/Spatial FX (D1)";
        public const string ClipName = "SpatialFxPerformance", ChildName = "SpatialFx";

        public static LyricSpatialFxExportResult Export(LyricSpatialFxSettings settings, LyricPerformance performance, string baseFolder, string name)
        {
            if (!settings) throw new InvalidOperationException("Spatial FX設定が選択されていません。");
            var plan = settings.Plan(performance);
            if (!plan.IsValid) throw new InvalidOperationException(string.Join("\n", plan.errors.ToArray()));
            baseFolder = LyricExportPaths.NormalizeFolder(baseFolder);
            if (!AssetDatabase.IsValidFolder(baseFolder)) throw new InvalidOperationException("出力先フォルダーが存在しません：" + baseFolder);
            var shader = Shader.Find(ShaderName);
            if (!shader) throw new InvalidOperationException("シェーダー「" + ShaderName + "」が見つかりません（パッケージのShadersフォルダーを確認してください）。");

            string rootName = LyricExportNaming.Sanitize(name, "SpatialFx") + "_SpatialFX";
            string folder = AssetDatabase.GenerateUniqueAssetPath(baseFolder + "/" + rootName);
            GameObject root = null; AnimationClip clip = null; Mesh mesh = null; Material material = null;
            bool created = false;
            try
            {
                EditorUtility.DisplayProgressBar("Spatial FXを出力", "メッシュを構築しています", .3f);
                var data = LyricSpatialFxMeshData.Build(plan);
                mesh = new Mesh { name = "SpatialFx_Mesh" };
                mesh.indexFormat = data.positions.Length > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
                mesh.vertices = data.positions;
                mesh.SetUVs(0, new List<Vector2>(data.uv0));
                mesh.SetUVs(1, new List<Vector4>(data.uv1));
                mesh.SetUVs(2, new List<Vector4>(data.uv2));
                mesh.colors = data.colors;
                mesh.triangles = data.indices;
                mesh.RecalculateBounds();

                if (string.IsNullOrEmpty(AssetDatabase.CreateFolder(baseFolder, Path.GetFileName(folder)))) throw new IOException("出力フォルダーを作成できませんでした：" + folder);
                created = true;
                EditorUtility.DisplayProgressBar("Spatial FXを出力", "アセットを書き出しています", .6f);
                var result = new LyricSpatialFxExportResult { plan = plan, folder = folder };
                result.meshPath = folder + "/SpatialFx_Mesh.asset";
                AssetDatabase.CreateAsset(mesh, result.meshPath);
                material = new Material(shader) { name = "SpatialFx" };
                material.SetFloat("_SongTime", -1);   // hidden until the clip drives it
                result.materialPath = folder + "/SpatialFx.mat";
                AssetDatabase.CreateAsset(material, result.materialPath);

                root = new GameObject(rootName);
                var go = new GameObject(ChildName);
                go.transform.SetParent(root.transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = go.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = ShadowCastingMode.Off; renderer.receiveShadows = false;
                renderer.lightProbeUsage = LightProbeUsage.Off; renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;

                // The single time source, exactly as in the GPU lyric clip: material._SongTime runs 0 -> duration, m_Enabled switches the renderer off at the end.
                float duration = plan.duration;
                clip = new AnimationClip { name = ClipName, frameRate = 60 };
                AnimationUtility.SetEditorCurves(clip,
                    new[] { EditorCurveBinding.FloatCurve(ChildName, typeof(MeshRenderer), "material._SongTime"), EditorCurveBinding.FloatCurve(ChildName, typeof(MeshRenderer), "m_Enabled") },
                    new[] { AnimationCurve.Linear(0, 0, duration, duration), LyricCurveOptimizer.Visibility(0, duration, duration) });
                result.clipPath = folder + "/" + ClipName + ".anim";
                AssetDatabase.CreateAsset(clip, result.clipPath);
                result.controllerPath = folder + "/" + ClipName + "_Autoplay.controller";
                var controller = AnimatorController.CreateAnimatorControllerAtPath(result.controllerPath);
                var machine = controller.layers[0].stateMachine;
                var state = machine.AddState(ClipName); state.motion = clip; machine.defaultState = state;
                EditorUtility.SetDirty(controller);
                var animator = root.AddComponent<Animator>();
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate; animator.runtimeAnimatorController = controller;
                result.prefabPath = folder + "/" + rootName + ".prefab";
                bool success;
                var saved = PrefabUtility.SaveAsPrefabAsset(root, result.prefabPath, out success);
                if (!success || !saved) throw new IOException("Prefabを保存できませんでした：" + result.prefabPath);

                File.WriteAllText(folder + "/SETUP.txt", SetupText(rootName, plan));
                AssetDatabase.SaveAssets(); AssetDatabase.Refresh();
                Measure(result);
                result.reportPath = folder + "/SpatialFxReport.txt";
                File.WriteAllText(result.reportPath, ReportText(result));
                AssetDatabase.Refresh();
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
                if (mesh && !AssetDatabase.Contains(mesh)) Object.DestroyImmediate(mesh);
                if (material && !AssetDatabase.Contains(material)) Object.DestroyImmediate(material);
                EditorUtility.ClearProgressBar();
            }
        }

        // Reads the generated assets back: these are measured numbers, not planned ones.
        static void Measure(LyricSpatialFxExportResult r)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(r.prefabPath);
            if (prefab)
            {
                var renderers = prefab.GetComponentsInChildren<Renderer>(true);
                r.measuredRenderers = renderers.Length;
                var materials = new HashSet<Material>(); var meshes = new HashSet<Mesh>();
                foreach (var renderer in renderers)
                {
                    foreach (var m in renderer.sharedMaterials) if (m) materials.Add(m);
                    var filter = renderer.GetComponent<MeshFilter>();
                    if (filter && filter.sharedMesh) meshes.Add(filter.sharedMesh);
                }
                r.measuredMaterials = materials.Count; r.measuredMeshes = meshes.Count;
                foreach (var m in meshes) r.measuredVertices += m.vertexCount;
                r.measuredParticleSystems = prefab.GetComponentsInChildren<ParticleSystem>(true).Length;
            }
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(r.clipPath);
            if (clip)
                foreach (var binding in AnimationUtility.GetCurveBindings(clip))
                {
                    r.measuredBindings++;
                    var curve = AnimationUtility.GetEditorCurve(clip, binding);
                    if (curve != null) r.measuredKeyframes += curve.length;
                }
            string absolute = Path.GetFullPath(r.folder);
            if (Directory.Exists(absolute))
                r.assetFiles = Directory.GetFiles(absolute, "*", SearchOption.AllDirectories).Count(f => !f.EndsWith(".meta", StringComparison.Ordinal));
        }

        static string SetupText(string rootName, LyricSpatialFxPlan plan)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var sb = new System.Text.StringBuilder();
            sb.Append("Spatial FX（Phase D1）\n\n");
            sb.Append(rootName + ".prefab をシーンへ配置すると、ルートのAnimatorが " + ClipName + ".anim を自動再生します（長さ " + plan.duration.ToString("0.###", inv) + " 秒）。\n");
            sb.Append("全イベントは1個のMeshRendererで描画され、material._SongTime の曲線1本が共通時間軸です（-1 で非表示）。Particle Systemは使いません。\n");
            sb.Append("Editor上の確認: Spatial FXウィンドウの「時刻」スライダー、またはマテリアルの _SongTime を手で動かします。\n");
            sb.Append("VRChatアバター内蔵: 既存の「ライブ」GameObject配下に置きます（GPU Lyricと同じ子Animator方式）。位置はライブ原点基準で、アバターには追従しません。\n");
            sb.Append("Quest: カスタムシェーダーのためQuestアバターでは使えない見込みです（未検証）。\n");
            sb.Append("音源は含みません。Runtime C#・Timeline・PlayableDirectorは出力に含まれません。\n");
            return sb.ToString();
        }

        static string ReportText(LyricSpatialFxExportResult r)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append(LyricSpatialFxPlanner.Report(r.plan));
            sb.Append("\n[Unityで読み戻した値]\n");
            sb.Append("Renderer " + r.measuredRenderers + " / Material " + r.measuredMaterials + " / Mesh " + r.measuredMeshes + " / Particle System " + r.measuredParticleSystems + "\n");
            sb.Append("頂点 " + r.measuredVertices + " / Animationバインド " + r.measuredBindings + " / キーフレーム " + r.measuredKeyframes + " / アセットファイル " + r.assetFiles + "\n");
            sb.Append("\nイベント一覧（出力時刻順）\n");
            foreach (var e in r.plan.events)
                sb.Append((e.sourceIndex + 1) + "\t" + LyricSpatialFxParams.IdOf(e.ev.type) + "\t" + e.start.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + "-" + e.End.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + "s\t" + e.ev.label + "\n");
            sb.Append("\nシェーダー負荷・見た目・VRChat実機は未測定です。\n");
            return sb.ToString();
        }
    }
}
