using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace LyricParticleLive
{
    // Menu entry points of Typography Layout (D3A). The layouts are edited in the inspector of the LyricTypographySettings asset (stage + per-line list);
    // these items create the asset, export with it and make a stand-alone demo. Nothing existing is changed; every output goes into a new folder.
    public static class LyricTypographyMenu
    {
        const string Root = "Meno Tools/Lyric Particle Live/詳細ツール/Typography/";
        const string DemoRoot = "Meno Tools/Lyric Particle Live/サンプル・検証/Typography/";
        const string BaseFolder = "Assets/LyricLiveGenerated/Typography";
        static readonly string[] FontCandidates = { "Yu Gothic", "Meiryo", "MS Gothic", "Hiragino Sans", "Noto Sans CJK JP", "Arial Unicode MS" };

        [MenuItem(DemoRoot + "デモを生成（アバター中心の構図 7場面）", false, 180)]
        static void GenerateDemo()
        {
            if (!LyricLicense.Require()) return;
            Run(delegate
            {
                var installed = Font.GetOSInstalledFontNames();
                string font = FontCandidates.FirstOrDefault(f => installed.Contains(f));
                if (font == null) throw new InvalidOperationException("日本語表示できるOSフォントが見つかりません（" + string.Join(" / ", FontCandidates) + "）。");
                EnsureFolder(BaseFolder);
                string folder = AssetDatabase.GenerateUniqueAssetPath(BaseFolder + "/Demo");
                AssetDatabase.CreateFolder(BaseFolder, Path.GetFileName(folder));
                LyricPerformance performance; LyricSong english, japanese;
                var settings = LyricTypographyDemoData.Create(font, out performance, out english, out japanese);
                // New assets only, in a new folder: EPHEMERA*.asset and every existing output stay untouched.
                AssetDatabase.CreateAsset(english, folder + "/TypoDemo_EN.asset");
                AssetDatabase.CreateAsset(japanese, folder + "/TypoDemo_JA.asset");
                AssetDatabase.CreateAsset(performance, folder + "/TypoDemo.asset");
                AssetDatabase.CreateAsset(settings, folder + "/TypographySettings.asset");
                AssetDatabase.SaveAssets();
                Export(settings, folder);
            });
        }

        [MenuItem(Root + "設定アセットを新規作成（選択中のLyricPerformanceの全行）", false, 181)]
        static void CreateSettings()
        {
            if (!LyricLicense.Require()) return;
            Run(delegate
            {
                var performance = Selection.activeObject as LyricPerformance;
                if (!performance) throw new InvalidOperationException("LyricPerformanceを選択してください。");
                var settings = ScriptableObject.CreateInstance<LyricTypographySettings>();
                settings.name = performance.name + "_Typography"; settings.performance = performance;
                for (int t = 0; t < performance.tracks.Count; t++)
                {
                    var track = performance.tracks[t];
                    if (track == null || !track.enabled || !track.song) continue;
                    for (int l = 0; l < track.song.lines.Count; l++) settings.lines.Add(new LyricLineLayout { trackIndex = t, lineIndex = l });   // Default = the legacy layout
                }
                EnsureFolder(BaseFolder);
                string path = AssetDatabase.GenerateUniqueAssetPath(BaseFolder + "/" + settings.name + ".asset");
                AssetDatabase.CreateAsset(settings, path);
                AssetDatabase.SaveAssets();
                Selection.activeObject = settings; EditorGUIUtility.PingObject(settings);
            });
        }

        [MenuItem(Root + "選択中の設定でGPU方式に出力", false, 182)]
        static void ExportSelected()
        {
            if (!LyricLicense.Require()) return;
            Run(delegate
            {
                var settings = Selection.activeObject as LyricTypographySettings;
                if (!settings) throw new InvalidOperationException("LyricTypographySettingsを選択してください。");
                EnsureFolder(BaseFolder);
                Export(settings, BaseFolder);
            });
        }

        [MenuItem(Root + "選択中の設定でGPU方式に出力", true)]
        static bool ExportSelectedValidate() { return Selection.activeObject is LyricTypographySettings; }

        static void Export(LyricTypographySettings settings, string folder)
        {
            if (!settings.performance) throw new InvalidOperationException("設定のLyricPerformanceが指定されていません。");
            var options = new LyricGpuBuildOptions { grouping = LyricGpuGrouping.Single, typography = settings, rebuildAtFraction = LyricGpuDemoData.RebuildAtFraction, rebuildSeconds = LyricGpuDemoData.RebuildSeconds };
            var result = LyricGpuExporter.Export(settings.performance, folder, options);
            string text = LyricGpuMetrics.Format(result.gpu, result.legacyEstimate) + (result.warnings.Count > 0 ? "\n注意:\n" + string.Join("\n", result.warnings.ToArray()) : "");
            Debug.Log("[LyricTypography] " + result.folder + "\n" + text);
            EditorUtility.DisplayDialog("Typography Layout", result.folder + "\n\nGpuReport.txt に規模と注意があります。", "OK");
            Selection.activeObject = AssetDatabase.LoadAssetAtPath<Object>(result.prefabPath);
            EditorGUIUtility.PingObject(Selection.activeObject);
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }

        static void Run(Action action)
        {
            try { action(); }
            catch (Exception ex) { Debug.LogException(ex); EditorUtility.DisplayDialog("Typography Layout", ex.GetBaseException().Message, "OK"); }
        }
    }
}
