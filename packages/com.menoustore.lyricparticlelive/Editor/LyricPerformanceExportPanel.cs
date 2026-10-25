using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace LyricParticleLive
{
    // IMGUI block of the Performance window: output folder, track check, export button, result links.
    public sealed class LyricPerformanceExportPanel
    {
        const string FolderKey = "LyricParticleLive.PerformanceExportFolder";
        const string OptimizeKey = "LyricParticleLive.PerformanceExportOptimize";
        string folder;
        string message;
        bool failed;
        LyricPerformanceExportResult last;

        string Folder
        {
            get { if (folder == null) folder = EditorPrefs.GetString(FolderKey, "Assets/LyricLiveGenerated"); return folder; }
            set { folder = value; EditorPrefs.SetString(FolderKey, value); }
        }

        // beforeExport: lets the window stop its preview first.
        public void Draw(LyricPerformance performance, Action beforeExport)
        {
            EditorGUILayout.Space();
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField("Performanceを出力（Prefab + AnimationClip）", EditorStyles.boldLabel);
            var plan = LyricPerformanceExportPlan.Create(performance);
            foreach (var t in plan.tracks)
                EditorGUILayout.LabelField("出力", t.objectName + "   曲: " + t.track.song.name + "   Time Offset " + t.timeOffset.ToString("0.##") + "秒   Scale " + t.scale.ToString("0.##"));
            foreach (var s in plan.skipped) EditorGUILayout.LabelField("対象外", s);
            if (plan.errors.Count > 0) EditorGUILayout.HelpBox(string.Join("\n", plan.errors.ToArray()), MessageType.Warning);
            else EditorGUILayout.LabelField("長さ", plan.duration.ToString("0.##") + " 秒 / 文字オブジェクト 約" + plan.estimatedGlyphs + "個");

            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField("出力先フォルダー", Folder);
            if (GUILayout.Button("選択", GUILayout.Width(50))) Choose();
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.HelpBox("出力先に新しいフォルダーを作成します。既存ファイルは上書きしません。失敗時は作成したフォルダーを削除します。プレビュー表示（表示チェック）は出力に影響せず、有効なトラックのみ出力します。", MessageType.None);

            bool optimize = EditorPrefs.GetBool(OptimizeKey, true);
            bool toggled = EditorGUILayout.ToggleLeft("AnimationClipを軽量化（見た目が変わらない固定・定数カーブを省く）", optimize);
            if (toggled != optimize) EditorPrefs.SetBool(OptimizeKey, toggled);
            EditorGUILayout.HelpBox("OFFで従来どおりの全カーブを出力します。計測結果（時間・Binding・キー・ファイルサイズ）はConsoleの [LyricPerf] に表示されます。ON/OFFで同じ曲を出力すると比較できます。", MessageType.None);

            using (new EditorGUI.DisabledScope(!plan.IsValid))
                if (GUILayout.Button("Performanceを出力", GUILayout.Height(30))) Run(performance, plan, beforeExport);

            if (!string.IsNullOrEmpty(message)) EditorGUILayout.HelpBox(message, failed ? MessageType.Error : MessageType.Info);
            if (last != null && !failed)
            {
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("Prefabを選択")) Select(last.prefabPath);
                if (GUILayout.Button("AnimationClipを選択")) Select(last.clipPath);
                if (GUILayout.Button("フォルダーを選択")) Select(last.folder);
                EditorGUILayout.EndHorizontal();
            }
            EditorGUILayout.EndVertical();
        }

        void Choose()
        {
            string chosen = EditorUtility.OpenFolderPanel("出力先フォルダー（Assets内）", Application.dataPath, "");
            if (string.IsNullOrEmpty(chosen)) return;
            string full = Path.GetFullPath(chosen).Replace('\\', '/'), assets = Path.GetFullPath(Application.dataPath).Replace('\\', '/');
            if (full == assets) Folder = "Assets";
            else if (full.StartsWith(assets + "/", StringComparison.OrdinalIgnoreCase)) Folder = "Assets" + full.Substring(assets.Length);
            else { failed = true; message = "Assets内のフォルダーを選択してください。"; last = null; }
        }

        void Run(LyricPerformance performance, LyricPerformanceExportPlan plan, Action beforeExport)
        {
            try
            {
                if (plan.IsLarge && !EditorUtility.DisplayDialog("大量の文字オブジェクト", "文字オブジェクトが約" + plan.estimatedGlyphs + "個になります。生成に時間がかかり、Prefabも重くなります。続行しますか？", "続行", "キャンセル")) return;
                if (beforeExport != null) beforeExport();
                AssetDatabase.SaveAssets();
                last = LyricPerformanceExporter.Export(performance, Folder, new LyricExportOptions { optimizeClips = EditorPrefs.GetBool(OptimizeKey, true) });
                failed = false;
                message = "出力しました：" + last.folder + "\nトラック: " + string.Join(", ", last.trackNames.ToArray()) + " / 文字オブジェクト " + last.glyphCount + "個" +
                    (last.metrics != null ? "\n" + last.metrics.Summary() : "");
                Select(last.prefabPath);
            }
            catch (OperationCanceledException)
            {
                failed = true; last = null;
                message = "出力をキャンセルしました（作成途中のフォルダーは削除済みです）。";
            }
            catch (Exception ex)
            {
                failed = true; last = null;
                message = "出力に失敗しました（作成途中のフォルダーは削除済みです）：" + ex.GetBaseException().Message;
                Debug.LogException(ex);
            }
        }

        static void Select(string path)
        {
            var asset = AssetDatabase.LoadMainAssetAtPath(path);
            if (!asset) return;
            Selection.activeObject = asset; EditorGUIUtility.PingObject(asset);
        }
    }
}
