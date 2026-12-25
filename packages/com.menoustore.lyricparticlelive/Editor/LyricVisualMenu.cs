using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace LyricParticleLive
{
    // Menu entry points of Glow / Color / Outline (D3B-1). The visuals are edited in the inspector of the LyricVisualSettings asset (per-line list with per-character
    // overrides); these items create the asset, export with it and make a stand-alone demo. Nothing existing is changed; every output goes into a new folder.
    public static class LyricVisualMenu
    {
        const string Root = "Meno Tools/Lyric Particle Live/詳細ツール/Visual（発光・色）/";
        const string DemoRoot = "Meno Tools/Lyric Particle Live/サンプル・検証/Visual（発光・色）/";
        const string BaseFolder = "Assets/LyricLiveGenerated/Glow";
        static readonly string[] FontCandidates = { "Yu Gothic", "Meiryo", "MS Gothic", "Hiragino Sans", "Noto Sans CJK JP", "Arial Unicode MS" };

        [MenuItem(DemoRoot + "デモを生成（Bloomなしで確認する発光 8場面）", false, 190)]
        static void GenerateDemo()
        {
            if (!LyricLicense.Require()) return;
            Run(delegate
            {
                var installed = Font.GetOSInstalledFontNames();
                string font = FontCandidates.FirstOrDefault(f => installed.Contains(f));
                if (font == null) throw new InvalidOperationException("表示できるOSフォントが見つかりません（" + string.Join(" / ", FontCandidates) + "）。");
                EnsureFolder(BaseFolder);
                string folder = AssetDatabase.GenerateUniqueAssetPath(BaseFolder + "/Demo");
                AssetDatabase.CreateFolder(BaseFolder, Path.GetFileName(folder));
                LyricPerformance performance; LyricSong song; LyricTypographySettings typography;
                var settings = LyricVisualDemoData.Create(font, out performance, out song, out typography);
                // New assets only, in a new folder: EPHEMERA*.asset and every existing output stay untouched.
                AssetDatabase.CreateAsset(song, folder + "/GlowDemo_EN.asset");
                AssetDatabase.CreateAsset(performance, folder + "/GlowDemo.asset");
                AssetDatabase.CreateAsset(typography, folder + "/GlowDemo_Typography.asset");
                AssetDatabase.CreateAsset(settings, folder + "/GlowDemo_Visual.asset");
                AssetDatabase.SaveAssets();
                Export(settings, folder);
            });
        }

        [MenuItem(DemoRoot + "デモを生成（Sparkle / Dissolve / Mist 6場面）", false, 190)]
        static void GenerateDustDemo()
        {
            if (!LyricLicense.Require()) return;
            Run(delegate
            {
                var installed = Font.GetOSInstalledFontNames();
                string font = FontCandidates.FirstOrDefault(f => installed.Contains(f));
                if (font == null) throw new InvalidOperationException("表示できるOSフォントが見つかりません（" + string.Join(" / ", FontCandidates) + "）。");
                EnsureFolder(BaseFolder);
                string folder = AssetDatabase.GenerateUniqueAssetPath(BaseFolder + "/DustDemo");
                AssetDatabase.CreateFolder(BaseFolder, Path.GetFileName(folder));
                LyricPerformance performance; LyricSong song; LyricTypographySettings typography;
                var settings = LyricDustDemoData.Create(font, out performance, out song, out typography);
                AssetDatabase.CreateAsset(song, folder + "/DustDemo_EN.asset");
                AssetDatabase.CreateAsset(performance, folder + "/DustDemo.asset");
                AssetDatabase.CreateAsset(typography, folder + "/DustDemo_Typography.asset");
                AssetDatabase.CreateAsset(settings, folder + "/DustDemo_Visual.asset");
                AssetDatabase.SaveAssets();
                Export(settings, folder);
            });
        }

        [MenuItem(DemoRoot + "デモを生成（HDR Bloom-first 6場面：集合・破裂・散り）", false, 190)]
        static void GenerateHdrDemo()
        {
            if (!LyricLicense.Require()) return;
            Run(delegate
            {
                var installed = Font.GetOSInstalledFontNames();
                string font = FontCandidates.FirstOrDefault(f => installed.Contains(f));
                if (font == null) throw new InvalidOperationException("表示できるOSフォントが見つかりません（" + string.Join(" / ", FontCandidates) + "）。");
                EnsureFolder(BaseFolder);
                string folder = AssetDatabase.GenerateUniqueAssetPath(BaseFolder + "/HdrDemo");
                AssetDatabase.CreateFolder(BaseFolder, Path.GetFileName(folder));
                LyricPerformance performance; LyricSong song; LyricTypographySettings typography;
                var settings = LyricHdrDemoData.Create(font, out performance, out song, out typography);
                AssetDatabase.CreateAsset(song, folder + "/HdrDemo_EN.asset");
                AssetDatabase.CreateAsset(performance, folder + "/HdrDemo.asset");
                AssetDatabase.CreateAsset(typography, folder + "/HdrDemo_Typography.asset");
                AssetDatabase.CreateAsset(settings, folder + "/HdrDemo_Visual.asset");
                AssetDatabase.SaveAssets();
                Export(settings, folder);
            });
        }

        [MenuItem(Root + "設定アセットを新規作成（選択中のLyricPerformanceの全行）", false, 191)]
        static void CreateSettings()
        {
            if (!LyricLicense.Require()) return;
            Run(delegate
            {
                var performance = Selection.activeObject as LyricPerformance;
                if (!performance) throw new InvalidOperationException("LyricPerformanceを選択してください。");
                var settings = ScriptableObject.CreateInstance<LyricVisualSettings>();
                settings.name = performance.name + "_Visual"; settings.performance = performance;
                for (int t = 0; t < performance.tracks.Count; t++)
                {
                    var track = performance.tracks[t];
                    if (track == null || !track.enabled || !track.song) continue;
                    for (int l = 0; l < track.song.lines.Count; l++) settings.lines.Add(LyricVisualSettings.NewLine(t, l));   // all defaults = the legacy drawing
                }
                EnsureFolder(BaseFolder);
                string path = AssetDatabase.GenerateUniqueAssetPath(BaseFolder + "/" + settings.name + ".asset");
                AssetDatabase.CreateAsset(settings, path);
                AssetDatabase.SaveAssets();
                Selection.activeObject = settings; EditorGUIUtility.PingObject(settings);
            });
        }

        [MenuItem(Root + "選択中の設定でGPU方式に出力", false, 192)]
        static void ExportSelected()
        {
            if (!LyricLicense.Require()) return;
            Run(delegate
            {
                var settings = Selection.activeObject as LyricVisualSettings;
                if (!settings) throw new InvalidOperationException("LyricVisualSettingsを選択してください。");
                EnsureFolder(BaseFolder);
                Export(settings, BaseFolder);
            });
        }

        [MenuItem(Root + "選択中の設定でGPU方式に出力", true)]
        static bool ExportSelectedValidate() { return Selection.activeObject is LyricVisualSettings; }

        static void Export(LyricVisualSettings settings, string folder)
        {
            if (!settings.performance) throw new InvalidOperationException("設定のLyricPerformanceが指定されていません。");
            var options = new LyricGpuBuildOptions { grouping = LyricGpuGrouping.Single, typography = settings.typography, visual = settings };
            var result = LyricGpuExporter.Export(settings.performance, folder, options);
            string text = LyricGpuMetrics.Format(result.gpu, result.legacyEstimate) + (result.warnings.Count > 0 ? "\n注意:\n" + string.Join("\n", result.warnings.ToArray()) : "");
            Debug.Log("[LyricGlow] " + result.folder + "\n" + text);
            EditorUtility.DisplayDialog("Glow", result.folder + "\n\nGpuReport.txt に規模と注意があります。\nBloomなし（ワールドのPost Processingを切った状態）で発光を確認してください。", "OK");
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
            catch (Exception ex) { Debug.LogException(ex); EditorUtility.DisplayDialog("Glow", ex.GetBaseException().Message, "OK"); }
        }
    }
}
