using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace LyricParticleLive
{
    // Menu entry points of the GPU lyric PoC. Independent of the existing windows; nothing existing is changed.
    public static class LyricGpuMenu
    {
        const string Root = "Meno Tools/Lyric Particle Live/詳細ツール/GPU/";
        const string DemoRoot = "Meno Tools/Lyric Particle Live/サンプル・検証/GPU/";
        const string BaseFolder = "Assets/LyricLiveGenerated/GpuPoC";
        static readonly string[] FontCandidates = { "Yu Gothic", "Meiryo", "MS Gothic", "Hiragino Sans", "Noto Sans CJK JP", "Arial Unicode MS" };

        [MenuItem(DemoRoot + "デモを生成（GPU統合方式）", false, 140)]
        static void GenerateGpuDemo()
        {
            if (!LyricLicense.Require()) return;
            Run(delegate
            {
                string folder = DemoFolder();
                var performance = CreateDemoAssets(folder);
                var result = LyricGpuExporter.Export(performance, folder, DemoOptions());
                Show("GPU統合方式の出力を作成しました", result);
            });
        }

        [MenuItem(DemoRoot + "デモを生成（従来方式と同条件で比較レポート）", false, 141)]
        static void GenerateComparison()
        {
            if (!LyricLicense.Require()) return;
            Run(delegate
            {
                string folder = DemoFolder();
                var performance = CreateDemoAssets(folder);
                var gpu = LyricGpuExporter.Export(performance, folder, DemoOptions());
                var legacy = LyricPerformanceExporter.Export(performance, folder);
                var measuredGpu = LyricGpuMeasure.FromFolder("GPU統合方式", gpu.folder, gpu.prefabPath, gpu.clipPath);
                var measuredLegacy = LyricGpuMeasure.FromFolder("従来方式（PR #6系の出力）", legacy.folder, legacy.prefabPath, legacy.clipPath);
                measuredGpu.glyphs = measuredLegacy.glyphs = legacy.glyphCount;
                string report = LyricGpuMetrics.Format(measuredGpu, measuredLegacy) +
                    "\n同じLyricPerformance（短い英語＋日本語訳）から生成。見た目の違い: GPU方式のみ中盤の再集合(rebuild)あり。従来の曲線最適化(PR #7)は含みません。\n" +
                    "GPU負荷・VRChat実機性能は未測定です。\n";
                string path = AssetDatabase.GenerateUniqueAssetPath(folder + "/ComparisonReport.txt");
                File.WriteAllText(path, report);
                AssetDatabase.Refresh();
                Debug.Log("[LyricGpu] 比較レポート: " + path + "\n" + report);
                EditorUtility.DisplayDialog("GPU Lyric PoC", "比較レポートを作成しました。\n" + path, "OK");
                Selection.activeObject = AssetDatabase.LoadAssetAtPath<Object>(path);
            });
        }

        [MenuItem(Root + "選択中のLyricPerformanceをGPU方式で出力", false, 142)]
        static void ExportSelected()
        {
            if (!LyricLicense.Require()) return;
            Run(delegate
            {
                var performance = Selection.activeObject as LyricPerformance;
                if (!performance) throw new InvalidOperationException("LyricPerformanceを選択してください。");
                EnsureFolder(BaseFolder);
                var result = LyricGpuExporter.Export(performance, BaseFolder, new LyricGpuBuildOptions());
                Show("GPU統合方式の出力を作成しました", result);
            });
        }

        [MenuItem(Root + "選択中のLyricPerformanceをGPU方式で出力", true)]
        static bool ExportSelectedValidate() { return Selection.activeObject is LyricPerformance; }

        static LyricGpuBuildOptions DemoOptions()
        {
            return new LyricGpuBuildOptions { grouping = LyricGpuGrouping.Single, rebuildAtFraction = LyricGpuDemoData.RebuildAtFraction, rebuildSeconds = LyricGpuDemoData.RebuildSeconds };
        }

        static LyricPerformance CreateDemoAssets(string folder)
        {
            var installed = Font.GetOSInstalledFontNames();
            string font = FontCandidates.FirstOrDefault(f => installed.Contains(f));
            if (font == null) throw new InvalidOperationException("日本語表示できるOSフォントが見つかりません（" + string.Join(" / ", FontCandidates) + "）。");
            LyricSong english, japanese;
            var performance = LyricGpuDemoData.Create(font, out english, out japanese);
            // New assets only, in a new folder: the existing EPHEMERA assets are never touched.
            AssetDatabase.CreateAsset(english, folder + "/GpuDemo_EN.asset");
            AssetDatabase.CreateAsset(japanese, folder + "/GpuDemo_JA.asset");
            AssetDatabase.CreateAsset(performance, folder + "/GpuDemo.asset");
            AssetDatabase.SaveAssets();
            return performance;
        }

        static string DemoFolder()
        {
            EnsureFolder(BaseFolder);
            string folder = AssetDatabase.GenerateUniqueAssetPath(BaseFolder + "/Demo");
            AssetDatabase.CreateFolder(BaseFolder, Path.GetFileName(folder));
            return folder;
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }

        static void Show(string title, LyricGpuExportResult r)
        {
            string text = LyricGpuMetrics.Format(r.gpu, r.legacyEstimate) + (r.warnings.Count > 0 ? "\n未対応の指定:\n" + string.Join("\n", r.warnings.ToArray()) : "");
            Debug.Log("[LyricGpu] " + r.folder + "\n" + text);
            EditorUtility.DisplayDialog(title, r.folder + "\n\nGpuReport.txt に計測メモがあります。", "OK");
            Selection.activeObject = AssetDatabase.LoadAssetAtPath<Object>(r.prefabPath);
            EditorGUIUtility.PingObject(Selection.activeObject);
        }

        static void Run(Action action)
        {
            try { action(); }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                EditorUtility.DisplayDialog("GPU Lyric PoC", ex.GetBaseException().Message, "OK");
            }
        }
    }
}
