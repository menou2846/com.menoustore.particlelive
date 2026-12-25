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
    public sealed class ShowExportResult
    {
        public string folder, prefabPath, clipPath, controllerPath, reportPath, showJsonPath;
        public ShowExportCheck check;
        public ShowExportSummary summary;
        public readonly List<string> warnings = new List<string>();
    }

    // AI Director V2 (Phase 3), Unity half: ONE placeable prefab for the whole show, built by the EXISTING exporters:
    //   LyricParticleFusionExporter (-> LyricGpuExporter) : GPU lyrics of every enabled track (D3A Typography / D3B Visual passed in LyricGpuBuildOptions),
    //                                                        Particle Systems, root Animator, ONE AnimationClip
    //   LyricSpatialFxExporter                            : Spatial FX mesh / material / clip, whose assets and curves are then moved INTO the same prefab and clip
    // so there is one root Animator and one clip on one time axis (material._SongTime / m_Enabled / m_IsActive), no extra Animator, script or manager.
    // Always a NEW folder (never overwrites); any failure, including a failed read-back check, deletes that folder again. Inputs are only read.
    // Real rendering / VRChat behaviour is NOT verified here.
    public static class LyricShowExporter
    {
        public static ShowExportResult Export(ShowExportInput input, string showJson)
        {
            var check = LyricShowExportPlan.Check(input);
            if (!check.CanExport) throw new InvalidOperationException("出力前の検証でエラーがあります。出力しません。\n" + string.Join("\n", check.Errors.ToArray()));
            if (!AssetDatabase.IsValidFolder(check.BaseFolder)) throw new InvalidOperationException("出力先フォルダーが存在しません：" + check.BaseFolder);

            var options = LyricShowExportPlan.GpuOptions(input);
            string folder = null;
            try
            {
                string prefabPath, clipPath, controllerPath;
                int particleSystems = 0;
                LyricGpuLayoutResult layout;
                if (LyricShowExportPlan.HasParticles(input.Fusion))
                {
                    var fr = LyricParticleFusionExporter.Export(input.Performance, input.Fusion, options, check.BaseFolder);
                    folder = fr.folder; prefabPath = fr.prefabPath; clipPath = fr.clipPath; controllerPath = fr.gpu.controllerPath;
                    particleSystems = fr.plan.systemCount;
                    layout = fr.gpu.layout;
                }
                else
                {
                    options.keepInkAtlas = true;   // only so the result carries the glyph layout (lyric centre below)
                    var gr = LyricGpuExporter.Export(input.Performance, check.BaseFolder, options);
                    layout = gr.layout;
                    folder = gr.folder; prefabPath = gr.prefabPath; clipPath = gr.clipPath; controllerPath = gr.controllerPath;
                }

                string spatialChild = null; int spatialEvents = 0;
                if (LyricShowExportPlan.HasSpatial(input.Spatial))
                {
                    EditorUtility.DisplayProgressBar("統合Prefabを出力", "Spatial FXを同じPrefab・クリップへ統合しています", .8f);
                    spatialChild = IntegrateSpatial(input, folder, prefabPath, clipPath, out spatialEvents);
                }
                var liveAnchor = NormalizeRoot(prefabPath, layout != null ? LyricShowExportPlan.LyricCenter(layout.glyphs) : Vector3.zero);

                var result = new ShowExportResult { folder = folder, prefabPath = prefabPath, clipPath = clipPath, controllerPath = controllerPath, check = check };
                var summary = Verify(result, spatialChild, spatialEvents, particleSystems, input);
                result.summary = summary;

                if (!string.IsNullOrEmpty(showJson)) { result.showJsonPath = folder + "/AiDirectorShow.json"; File.WriteAllText(result.showJsonPath, showJson); }
                result.reportPath = folder + "/ShowExportReport.txt";
                result.warnings.AddRange(check.Warnings);
                RenameOutput(result, check.PrefabName);
                folder = result.folder;  // keep failure cleanup aimed at the renamed output folder
                File.WriteAllText(result.reportPath, LyricShowExportPlan.ReportText(check, summary));
                File.WriteAllText(result.folder + "/SHOW_SETUP.txt", SetupText(summary) + AnchorText(liveAnchor));
                AssetDatabase.SaveAssets(); AssetDatabase.Refresh();
                return result;
            }
            catch
            {
                if (folder != null) AssetDatabase.DeleteAsset(folder);   // never leave a half-written export behind
                throw;
            }
            finally { EditorUtility.ClearProgressBar(); }
        }

        // The builders place the root at the first track's stage (e.g. (0,1.6,0.8) / 180°) and the lyrics sit somewhere in that space.
        // Make the root identity and move the lyric centre to the origin: every direct child keeps its rotation (the lyrics still face the
        // audience) and is shifted by the same vector, so lyrics / particles / Spatial FX keep their relative layout. The clip has no
        // Transform curves (only material / m_Enabled / m_IsActive) and no path changes, so the animation is unaffected.
        // Returns the lyric centre in the old live space (where to put the root to reproduce the old placement).
        static Vector3 NormalizeRoot(string prefabPath, Vector3 lyricCenter)
        {
            var root = PrefabUtility.LoadPrefabContents(prefabPath);
            try
            {
                Vector3 liveAnchor;
                if (!BakeRoot(root.transform, lyricCenter, out liveAnchor)) return liveAnchor;
                bool success;
                PrefabUtility.SaveAsPrefabAsset(root, prefabPath, out success);
                if (!success) throw new IOException("Prefabを保存できませんでした：" + prefabPath);
                return liveAnchor;
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        // r must be a scene root (prefab contents); lyricCenter is in r's local space. Returns false when nothing had to move.
        internal static bool BakeRoot(Transform r, Vector3 lyricCenter, out Vector3 liveAnchor)
        {
            liveAnchor = r.localPosition + r.localRotation * Vector3.Scale(r.localScale, lyricCenter);
            if (r.localPosition == Vector3.zero && r.localRotation == Quaternion.identity && r.localScale == Vector3.one && liveAnchor == Vector3.zero) return false;
            var children = new List<Transform>(); foreach (Transform c in r) children.Add(c);
            var poses = children.Select(c => new KeyValuePair<Vector3, Quaternion>(c.position, c.rotation)).ToList();
            var scale = r.localScale;
            r.localPosition = Vector3.zero; r.localRotation = Quaternion.identity; r.localScale = Vector3.one;
            for (int i = 0; i < children.Count; i++)
            {
                children[i].SetPositionAndRotation(poses[i].Key - liveAnchor, poses[i].Value);
                children[i].localScale = Vector3.Scale(scale, children[i].localScale);   // the root scale is 1 in practice
            }
            return true;
        }

        // ---------- Spatial FX into the one prefab / clip ----------
        static string IntegrateSpatial(ShowExportInput input, string folder, string prefabPath, string clipPath, out int events)
        {
            var sp = LyricSpatialFxExporter.Export(input.Spatial, input.Performance, folder, "Show");   // a temporary sub-folder inside our new folder
            events = sp.plan.events.Count;
            try
            {
                var errors = new List<string>();
                var shared = AssetDatabase.LoadAssetAtPath<AnimationClip>(clipPath);
                var source = AssetDatabase.LoadAssetAtPath<AnimationClip>(sp.clipPath);
                if (!shared || !source) throw new InvalidOperationException("クリップを読み込めません。");

                string meshPath = folder + "/SpatialFx_Mesh.asset", materialPath = folder + "/SpatialFx.mat";
                string moved = AssetDatabase.MoveAsset(sp.meshPath, meshPath);
                if (!string.IsNullOrEmpty(moved)) throw new IOException("Spatial FXのMeshを移動できません: " + moved);
                moved = AssetDatabase.MoveAsset(sp.materialPath, materialPath);
                if (!string.IsNullOrEmpty(moved)) throw new IOException("Spatial FXのMaterialを移動できません: " + moved);

                string child;
                var root = PrefabUtility.LoadPrefabContents(prefabPath);
                try
                {
                    child = LyricShowExportPlan.FreeName(LyricShowExportPlan.SpatialChildName, root.GetComponentsInChildren<Transform>(true).Select(t => t.name));
                    var go = new GameObject(child);
                    go.transform.SetParent(root.transform, false);
                    // Spatial FX positions are live-space values; the root carries the stage placement, so the child undoes it (root * child = identity).
                    Vector3 childPosition, childEuler;
                    LyricShowExportPlan.LiveToRoot(root.transform.localPosition, root.transform.localEulerAngles, out childPosition, out childEuler);
                    go.transform.localPosition = childPosition; go.transform.localEulerAngles = childEuler;
                    go.AddComponent<MeshFilter>().sharedMesh = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
                    var renderer = go.AddComponent<MeshRenderer>();
                    renderer.sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
                    renderer.shadowCastingMode = ShadowCastingMode.Off; renderer.receiveShadows = false;
                    renderer.lightProbeUsage = LightProbeUsage.Off; renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
                    bool success;
                    var saved = PrefabUtility.SaveAsPrefabAsset(root, prefabPath, out success);
                    if (!success || !saved) throw new IOException("Prefabを保存できませんでした：" + prefabPath);
                }
                finally { PrefabUtility.UnloadPrefabContents(root); }

                var merged = LyricShowExportPlan.MergeSpatialCurves(Read(shared), Read(source), LyricSpatialFxExporter.ChildName, child, errors);
                if (errors.Count > 0) throw new InvalidOperationException(string.Join("\n", errors.ToArray()));
                foreach (var c in merged)
                    AnimationUtility.SetEditorCurve(shared, EditorCurveBinding.FloatCurve(c.Path, BindingType(c.TypeName), c.Property), (AnimationCurve)c.Payload);
                EditorUtility.SetDirty(shared);
                AssetDatabase.SaveAssets();
                return child;
            }
            finally { AssetDatabase.DeleteAsset(sp.folder); }   // the temporary Spatial FX folder (its own prefab / clip / controller) is not part of the output
        }

        static Type BindingType(string name) { return name == "MeshRenderer" ? typeof(MeshRenderer) : name == "GameObject" ? typeof(GameObject) : name == "ParticleSystem" ? typeof(ParticleSystem) : typeof(Transform); }

        static List<ShowCurve> Read(AnimationClip clip)
        {
            var list = new List<ShowCurve>();
            foreach (var b in AnimationUtility.GetCurveBindings(clip))
            {
                var curve = AnimationUtility.GetEditorCurve(clip, b);
                if (curve == null) continue;
                list.Add(new ShowCurve
                {
                    Path = b.path, Property = b.propertyName, TypeName = b.type == null ? "" : b.type.Name,
                    Times = curve.keys.Select(k => k.time).ToArray(), Values = curve.keys.Select(k => k.value).ToArray(), Payload = curve
                });
            }
            return list;
        }

        // ---------- read back: nothing is reported as a success that was not checked ----------
        static ShowExportSummary Verify(ShowExportResult r, string spatialChild, int spatialEvents, int plannedParticleSystems, ShowExportInput input)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(r.prefabPath);
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(r.clipPath);
            if (!prefab || !clip) throw new InvalidOperationException("出力したPrefabまたはクリップを読み込めません。");
            var problems = new List<string>();

            var animators = prefab.GetComponentsInChildren<Animator>(true);
            if (prefab.transform.localPosition != Vector3.zero || prefab.transform.localRotation != Quaternion.identity || prefab.transform.localScale != Vector3.one) problems.Add("ルートが原点（位置0・回転0・スケール1）ではありません。");
            if (animators.Length != 1 || animators[0].gameObject != prefab) problems.Add("ルートのAnimatorが1つではありません（" + animators.Length + "個）。");
            var controller = animators.Length > 0 ? animators[0].runtimeAnimatorController as AnimatorController : null;
            if (controller == null || controller.animationClips.Length != 1 || controller.animationClips[0] != clip) problems.Add("Animatorが共通のクリップ1つだけを再生する構成になっていません。");

            var paths = new HashSet<string>();
            foreach (var t in prefab.GetComponentsInChildren<Transform>(true))
                if (t != prefab.transform) paths.Add(AnimationUtility.CalculateTransformPath(t, prefab.transform));
            var curves = Read(clip);
            var bad = LyricShowExportPlan.UnresolvedPaths(curves.Select(c => c.Path), paths);
            foreach (string p in bad) problems.Add("クリップのパス「" + p + "」に対応するオブジェクトがPrefabにありません。");

            var ends = new List<float>();
            problems.AddRange(LyricShowExportPlan.CheckSongTime(curves, ends));
            if (ends.Count > 0 && ends.Max() - ends.Min() > 1e-3f) r.warnings.Add("_SongTimeカーブの長さが揃っていません（" + ends.Min().ToString("0.###") + "〜" + ends.Max().ToString("0.###") + "秒）。");

            var renderers = prefab.GetComponentsInChildren<MeshRenderer>(true);
            foreach (var rd in renderers)
            {
                var filter = rd.GetComponent<MeshFilter>();
                if (!rd.sharedMaterial || filter == null || !filter.sharedMesh) problems.Add("Renderer「" + rd.name + "」のMaterialまたはMeshが欠けています。");
            }
            int systems = prefab.GetComponentsInChildren<ParticleSystem>(true).Length;
            if (systems != plannedParticleSystems) problems.Add("Particle System数（" + systems + "）が計画（" + plannedParticleSystems + "）と一致しません。");
            if (spatialChild != null)
            {
                var sc = prefab.transform.Find(spatialChild);
                if (!sc || !sc.GetComponent<MeshRenderer>() || !sc.GetComponent<MeshRenderer>().sharedMaterial) problems.Add("Spatial FXの子オブジェクトが正しく組み込まれていません。");
                if (!curves.Any(c => c.Path == spatialChild && c.Property == "material._SongTime")) problems.Add("Spatial FXの_SongTimeカーブが共通クリップにありません。");
            }
            if (problems.Count > 0) throw new InvalidOperationException("出力の読み戻し検証に失敗しました。出力を破棄します。\n" + string.Join("\n", problems.ToArray()));

            return new ShowExportSummary
            {
                Folder = r.folder, PrefabPath = r.prefabPath, ClipPath = r.clipPath, SpatialChild = spatialChild,
                GpuRenderers = renderers.Length - (spatialChild != null ? 1 : 0), ParticleSystems = systems, SpatialEvents = spatialEvents,
                Bindings = curves.Count, Duration = clip.length
            };
        }

        // The prefab (and its root object) get the requested name; the folder follows. If the rename is refused the default names stay (with a warning).
        static void RenameOutput(ShowExportResult r, string name)
        {
            string current = Path.GetFileNameWithoutExtension(r.prefabPath);
            if (current == name) return;
            string error = AssetDatabase.RenameAsset(r.prefabPath, name);
            if (!string.IsNullOrEmpty(error)) { r.warnings.Add("Prefab名を変更できませんでした（" + current + " のまま）: " + error); return; }
            r.prefabPath = r.folder + "/" + name + ".prefab";
            string parent = Path.GetDirectoryName(r.folder).Replace('\\', '/');
            string wanted = AssetDatabase.GenerateUniqueAssetPath(parent + "/" + name);
            error = AssetDatabase.RenameAsset(r.folder, Path.GetFileName(wanted));
            if (!string.IsNullOrEmpty(error)) { r.warnings.Add("フォルダー名を変更できませんでした: " + error); return; }
            string old = r.folder; r.folder = wanted;
            Func<string, string> move = p => p == null ? null : r.folder + p.Substring(old.Length);
            r.prefabPath = move(r.prefabPath); r.clipPath = move(r.clipPath); r.controllerPath = move(r.controllerPath); r.reportPath = move(r.reportPath); r.showJsonPath = move(r.showJsonPath);
            r.summary.Folder = r.folder; r.summary.PrefabPath = r.prefabPath; r.summary.ClipPath = r.clipPath;
        }

        static string SetupText(ShowExportSummary s)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("AI Director 統合Prefab\n\n");
            sb.Append("1. " + System.IO.Path.GetFileName(s.PrefabPath) + " をシーンへ配置すると、ルートのAnimatorが " + System.IO.Path.GetFileName(s.ClipPath) + " を自動再生します（長さ " + s.Duration.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + " 秒）。\n");
            sb.Append("2. GPU歌詞・Particle SystemのON/OFF・Spatial FXは、すべてこの1つのクリップの共通時間軸（material._SongTime / m_IsActive）で動きます。別のAnimatorはありません。\n");
            sb.Append("3. Prefabを移動・回転しても、歌詞・粒子・Spatial FXの相対位置は保たれます（ルートは位置0・回転0・スケール1で、歌詞全体の中心がルートの原点です。歌詞は観客側を向いたまま（子オブジェクトのY回転180°）、粒子・Spatial FXも同じ量だけずらしてあります）。位置・高さ・大きさはPrefab全体のTransformで調整してください。\n");
            sb.Append("4. 確認のしかた: Spatial FX / GPU歌詞のMaterialの _SongTime を手で動かすと、再生せずに任意の時刻を確認できます（-1 で非表示）。\n");
            sb.Append("5. VRChatアバター内蔵: 既存の「ライブ」GameObject配下に置き、同じ曲線をFXのクリップへ移してください。クリップ内のパスはPrefabルート基準です。\n");
            sb.Append("実描画・白飛び・VRChat実機の動作は未検証です。音源・Runtime C#・Timelineは含みません。\n");
            return sb.ToString();
        }

        static string AnchorText(Vector3 a)
        {
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            return "6. 出力前の設計上の歌詞中心は (" + a.x.ToString("0.###", ci) + ", " + a.y.ToString("0.###", ci) + ", " + a.z.ToString("0.###", ci)
                + ") でした（アバターの足元基準）。Typographyで決めた位置関係のまま置くには、アバターと同じ親の下でルートをこの位置・回転0に置いてください。\n";
        }
    }
}
