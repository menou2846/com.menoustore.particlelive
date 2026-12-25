using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace LyricParticleLive
{
    // Spatial FX (Phase D1) window and menu: edit the events, check the output size before exporting, export Prefab + AnimationClip, scrub in the Editor.
    // EditorOnly. Independent of the existing windows; nothing existing is changed.
    public sealed class LyricSpatialFxWindow : EditorWindow
    {
        const string BaseFolder = "Assets/LyricLiveGenerated/SpatialFx";

        LyricSpatialFxSettings settings;
        LyricPerformance performance;
        string folder = BaseFolder, outputName = "SpatialFx";
        string message; bool failed;
        LyricSpatialFxExportResult last;
        GameObject previewRoot; float previewTime;
        Vector2 scroll;
        bool[] open = new bool[0];

        [MenuItem("Meno Tools/Lyric Particle Live/詳細ツール/Spatial FX/編集ウィンドウ", false, 230)]
        static void Open() { if (!LyricLicense.Require()) return; GetWindow<LyricSpatialFxWindow>("Spatial FX"); }

        [MenuItem("Meno Tools/Lyric Particle Live/サンプル・検証/Spatial FX/デモを生成（Ripple + Magic Circle）", false, 171)]
        static void GenerateDemo()
        {
            if (!LyricLicense.Require()) return;
            var window = GetWindow<LyricSpatialFxWindow>("Spatial FX");
            window.Run(delegate
            {
                EnsureFolder(BaseFolder);
                // New assets in a new folder only: EPHEMERA*.asset and every existing output stay untouched. No font is needed.
                string demo = AssetDatabase.GenerateUniqueAssetPath(BaseFolder + "/Demo");
                AssetDatabase.CreateFolder(BaseFolder, Path.GetFileName(demo));
                var s = LyricSpatialFxSettings.CreateDemo();
                AssetDatabase.CreateAsset(s, demo + "/SpatialFxSettings.asset");
                AssetDatabase.SaveAssets();
                window.settings = s; window.performance = null; window.outputName = "SpatialFxDemo";
                window.DoExport(demo);
            });
        }

        [MenuItem("Meno Tools/Lyric Particle Live/詳細ツール/Spatial FX/設定アセットを新規作成（デモ配置）", false, 231)]
        static void CreateSettings()
        {
            if (!LyricLicense.Require()) return;
            EnsureFolder(BaseFolder);
            string path = AssetDatabase.GenerateUniqueAssetPath(BaseFolder + "/SpatialFxSettings.asset");
            var s = LyricSpatialFxSettings.CreateDemo();
            AssetDatabase.CreateAsset(s, path);
            AssetDatabase.SaveAssets();
            Selection.activeObject = s;
            EditorGUIUtility.PingObject(s);
        }

        void OnDisable() { ClosePreview(); }

        void OnGUI()
        {
            if (LyricLicense.DrawGate()) return;
            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.LabelField("Spatial FX（魔法陣・空間波紋）", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("1つのMeshRendererと1つのMaterialで全イベントを描画し、Particle Systemは使いません。出力は新規フォルダーにPrefab（子Animator自動再生）とAnimationClipを作ります。見た目・負荷・Unity/VRChat実機での動作は未検証です。", MessageType.Info);

            var newSettings = (LyricSpatialFxSettings)EditorGUILayout.ObjectField("Spatial FX設定", settings, typeof(LyricSpatialFxSettings), false);
            if (newSettings != settings) { settings = newSettings; ClosePreview(); open = new bool[0]; }
            performance = (LyricPerformance)EditorGUILayout.ObjectField("LyricPerformance（任意）", performance, typeof(LyricPerformance), false);
            folder = EditorGUILayout.TextField("出力先フォルダー", folder);
            outputName = EditorGUILayout.TextField("出力名", outputName);

            if (!settings)
            {
                if (GUILayout.Button("デモ配置の設定アセットを新規作成")) CreateSettings();
                EditorGUILayout.EndScrollView();
                return;
            }

            EditorGUI.BeginChangeCheck();
            Undo.RecordObject(settings, "Spatial FX");
            settings.songDuration = EditorGUILayout.FloatField(new GUIContent("曲の長さ（秒）", "0 = LyricPerformanceの長さ（未選択ならイベント終端）。これより後まで続くイベントは出力できません。"), settings.songDuration);
            if (open.Length != settings.events.Count) Array.Resize(ref open, settings.events.Count);
            for (int i = 0; i < settings.events.Count; i++) { if (!EventGUI(i)) { i--; } }
            if (settings.events.Count < LyricSpatialFxParams.MaxEvents)
            {
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("＋ Ripple")) settings.events.Add(new LyricSpatialFxEvent { type = LyricSpatialFxType.Ripple });
                if (GUILayout.Button("＋ Magic Circle")) settings.events.Add(new LyricSpatialFxEvent { type = LyricSpatialFxType.MagicCircle, duration = 4, radius = 1.1f, count = 6, motion = .15f, expansion = .6f, intensity = 2 });
                EditorGUILayout.EndHorizontal();
            }
            if (EditorGUI.EndChangeCheck()) EditorUtility.SetDirty(settings);

            // Size check before exporting.
            var plan = settings.Plan(performance);
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("出力前の規模確認", EditorStyles.boldLabel);
            if (plan.errors.Count > 0) EditorGUILayout.HelpBox(string.Join("\n", plan.errors.ToArray()), MessageType.Error);
            else
            {
                EditorGUILayout.HelpBox(LyricSpatialFxPlanner.Report(plan), plan.warnings.Count > 0 ? MessageType.Warning : MessageType.None);
                if (GUILayout.Button("Prefab / AnimationClipを出力")) Run(delegate { DoExport(folder); });
            }

            if (last != null && last.prefabPath != null)
            {
                EditorGUILayout.Space();
                EditorGUILayout.LabelField("確認（Editorのみ）", EditorStyles.boldLabel);
                float length = last.plan.duration;
                float t = EditorGUILayout.Slider("時刻（秒）", previewTime, 0, length);
                if (!Mathf.Approximately(t, previewTime) || (previewRoot == null && t > 0)) { previewTime = t; ApplyPreview(); }
                if (GUILayout.Button("プレビューを閉じる")) ClosePreview();
            }
            if (!string.IsNullOrEmpty(message)) EditorGUILayout.HelpBox(message, failed ? MessageType.Error : MessageType.Info);
            EditorGUILayout.EndScrollView();
        }

        // Returns false when the event was removed (the caller re-checks the same index).
        bool EventGUI(int i)
        {
            var e = settings.events[i];
            if (e == null) { settings.events.RemoveAt(i); return false; }
            string title = (i + 1) + ". " + (string.IsNullOrEmpty(e.aiKey) ? "" : "[AI提案] ") + LyricSpatialFxParams.IdOf(e.type) + (string.IsNullOrEmpty(e.label) ? "" : "「" + e.label + "」") + "  " + e.start.ToString("0.##") + "s +" + e.duration.ToString("0.##") + "s";
            EditorGUILayout.BeginVertical("box");
            EditorGUILayout.BeginHorizontal();
            open[i] = EditorGUILayout.Foldout(open[i], title, true);
            if (GUILayout.Button("複製", GUILayout.Width(44))) { settings.events.Insert(i + 1, e.Copy()); open = new bool[0]; EditorGUILayout.EndHorizontal(); EditorGUILayout.EndVertical(); return true; }
            if (GUILayout.Button("削除", GUILayout.Width(44))) { settings.events.RemoveAt(i); open = new bool[0]; EditorGUILayout.EndHorizontal(); EditorGUILayout.EndVertical(); return false; }
            EditorGUILayout.EndHorizontal();
            if (open[i])
            {
                e.label = EditorGUILayout.TextField("名前", e.label);
                e.type = (LyricSpatialFxType)EditorGUILayout.EnumPopup("種類", e.type);
                e.anchor = (LyricSpatialFxAnchor)EditorGUILayout.EnumPopup("時刻の基準", e.anchor);
                if (e.anchor != LyricSpatialFxAnchor.Absolute)
                {
                    e.trackIndex = EditorGUILayout.IntField("トラック番号（0〜）", e.trackIndex);
                    e.lineIndex = EditorGUILayout.IntField("行番号（0〜）", e.lineIndex);
                    e.matchLineLength = EditorGUILayout.Toggle("行の長さに合わせる", e.matchLineLength);
                }
                e.start = EditorGUILayout.FloatField(e.anchor == LyricSpatialFxAnchor.Absolute ? "開始（秒）" : "行基準からの差（秒）", e.start);
                using (new EditorGUI.DisabledScope(e.anchor != LyricSpatialFxAnchor.Absolute && e.matchLineLength))
                    e.duration = EditorGUILayout.FloatField("長さ（秒）", e.duration);
                e.position = EditorGUILayout.Vector3Field("位置（ライブ原点基準 m）", e.position);
                e.rotation = EditorGUILayout.Vector3Field("回転（床に置くなら X=90）", e.rotation);
                e.radius = EditorGUILayout.FloatField("半径（m）", e.radius);
                e.color = EditorGUILayout.ColorField("色", e.color);
                e.intensity = EditorGUILayout.FloatField("発光倍率", e.intensity);
                e.opacity = EditorGUILayout.FloatField("不透明度", e.opacity);
                bool ripple = e.type == LyricSpatialFxType.Ripple;
                e.count = EditorGUILayout.IntField(ripple ? "リング数（1〜4）" : "辺数・シンボル数（3〜12）", e.count);
                e.motion = EditorGUILayout.FloatField(ripple ? "リング間隔（0〜1）" : "回転速度（回/秒、-2〜2）", e.motion);
                e.expansion = EditorGUILayout.FloatField(ripple ? "最終半径の割合（0.1〜0.9）" : "出現・消失の拡縮（0〜1）", e.expansion);
            }
            EditorGUILayout.EndVertical();
            return true;
        }

        void DoExport(string targetFolder)
        {
            ClosePreview();
            last = LyricSpatialFxExporter.Export(settings, performance, targetFolder, outputName);
            message = "出力しました: " + last.folder + "\n" + LyricSpatialFxPlanner.Report(last.plan) + "\nUnityで読み戻した値: Renderer " + last.measuredRenderers + " / Material " + last.measuredMaterials + " / Particle System " + last.measuredParticleSystems;
            failed = false;
            Selection.activeObject = AssetDatabase.LoadAssetAtPath<Object>(last.prefabPath);
            EditorGUIUtility.PingObject(Selection.activeObject);
            Repaint();
        }

        // Editor preview: an instance of the output prefab with the Animator off; _SongTime comes from a MaterialPropertyBlock, no asset is touched.
        void ApplyPreview()
        {
            if (last == null) return;
            if (previewRoot == null)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(last.prefabPath);
                if (!prefab) return;
                previewRoot = (GameObject)Object.Instantiate(prefab);
                previewRoot.hideFlags = HideFlags.HideAndDontSave;
                var animator = previewRoot.GetComponent<Animator>();
                if (animator) animator.enabled = false;
            }
            var renderer = previewRoot.GetComponentInChildren<MeshRenderer>();
            if (!renderer) return;
            renderer.enabled = true;
            var block = new MaterialPropertyBlock();
            block.SetFloat("_SongTime", previewTime);
            renderer.SetPropertyBlock(block);
            SceneView.RepaintAll();
        }

        void ClosePreview()
        {
            if (previewRoot) Object.DestroyImmediate(previewRoot);
            previewRoot = null;
        }

        void Run(Action action)
        {
            try { action(); }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                message = ex.GetBaseException().Message; failed = true;
                EditorUtility.DisplayDialog("Spatial FX", message, "OK");
            }
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }
    }
}
