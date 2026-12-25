using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace LyricParticleLive
{
    // Particle Fusion V1 window: export the GPU lyric + baked particles, edit the settings, and scrub the result in the Editor.
    // EditorOnly. Independent of the existing windows and of the Control Track based preview; nothing existing is changed.
    public sealed class LyricParticleFusionWindow : EditorWindow
    {
        const string BaseFolder = "Assets/LyricLiveGenerated/GpuPoC/Fusion";
        static readonly string[] FontCandidates = { "Yu Gothic", "Meiryo", "MS Gothic", "Hiragino Sans", "Noto Sans CJK JP", "Arial Unicode MS" };

        LyricPerformance performance;
        LyricParticleFusionSettings settings;
        Editor settingsEditor;
        string folder = BaseFolder;
        float rebuildAt = LyricGpuDemoData.RebuildAtFraction, rebuildSeconds = LyricGpuDemoData.RebuildSeconds;
        LyricGpuGrouping grouping = LyricGpuGrouping.Single;
        string message; bool failed;
        LyricParticleFusionResult last;
        GameObject previewRoot; float previewTime;
        Vector2 scroll;
        LyricParticleBudgetPreset pendingPreset;
        string forecastText;

        [MenuItem("Meno Tools/Lyric Particle Live/詳細ツール/Particle Fusion/編集ウィンドウ", false, 220)]
        static void Open() { if (!LyricLicense.Require()) return; GetWindow<LyricParticleFusionWindow>("Particle Fusion V1"); }

        [MenuItem("Meno Tools/Lyric Particle Live/サンプル・検証/Particle Fusion/デモを生成（GPU文字 + Particle Fusion）", false, 151)]
        static void GenerateDemo()
        {
            if (!LyricLicense.Require()) return;
            var window = GetWindow<LyricParticleFusionWindow>("Particle Fusion V1");
            window.Run(delegate
            {
                EnsureFolder(BaseFolder);
                string demo = AssetDatabase.GenerateUniqueAssetPath(BaseFolder + "/Demo");
                AssetDatabase.CreateFolder(BaseFolder, Path.GetFileName(demo));
                var installed = Font.GetOSInstalledFontNames();
                string font = FontCandidates.FirstOrDefault(f => installed.Contains(f));
                if (font == null) throw new InvalidOperationException("日本語表示できるOSフォントが見つかりません（" + string.Join(" / ", FontCandidates) + "）。");
                LyricSong english, japanese;
                var performance = LyricGpuDemoData.Create(font, out english, out japanese);
                // New assets in a new folder only: EPHEMERA*.asset and every existing output stay untouched.
                AssetDatabase.CreateAsset(english, demo + "/GpuDemo_EN.asset");
                AssetDatabase.CreateAsset(japanese, demo + "/GpuDemo_JA.asset");
                AssetDatabase.CreateAsset(performance, demo + "/GpuDemo.asset");
                var settings = LyricParticleFusionSettings.CreateDefault();
                AssetDatabase.CreateAsset(settings, demo + "/ParticleFusionSettings.asset");
                AssetDatabase.SaveAssets();
                window.performance = performance; window.settings = settings; window.settingsEditor = null;
                window.DoExport(demo);
            });
        }

        // D3B-4A: the same lyric exported four times (no 3D particles / arrival / burst / both) into new sibling folders, for a side-by-side look in Unity.
        [MenuItem("Meno Tools/Lyric Particle Live/サンプル・検証/Particle Fusion/HDR粒子デモを比較出力（なし / 集合 / 破裂 / 集合＋破裂）", false, 153)]
        static void GenerateHdrComparison()
        {
            if (!LyricLicense.Require()) return;
            var window = GetWindow<LyricParticleFusionWindow>("Particle Fusion V1");
            window.Run(delegate
            {
                EnsureFolder(BaseFolder);
                string demo = AssetDatabase.GenerateUniqueAssetPath(BaseFolder + "/HdrDemo");
                AssetDatabase.CreateFolder(BaseFolder, Path.GetFileName(demo));
                var installed = Font.GetOSInstalledFontNames();
                string font = FontCandidates.FirstOrDefault(f => installed.Contains(f));
                if (font == null) throw new InvalidOperationException("日本語表示できるOSフォントが見つかりません（" + string.Join(" / ", FontCandidates) + "）。");
                LyricSong english, japanese;
                var performance = LyricGpuDemoData.Create(font, out english, out japanese);
                AssetDatabase.CreateAsset(english, demo + "/GpuDemo_EN.asset");
                AssetDatabase.CreateAsset(japanese, demo + "/GpuDemo_JA.asset");
                AssetDatabase.CreateAsset(performance, demo + "/GpuDemo.asset");
                window.performance = performance; window.settingsEditor = null;
                foreach (LyricParticleHdrDemo mode in Enum.GetValues(typeof(LyricParticleHdrDemo)))
                {
                    string sub = demo + "/" + mode;
                    AssetDatabase.CreateFolder(demo, mode.ToString());
                    var settings = LyricParticleFusionSettings.CreateHdrDemo(mode);
                    AssetDatabase.CreateAsset(settings, sub + "/ParticleFusionSettings.asset");
                    window.settings = settings;
                    window.DoExport(sub);
                }
            });
        }

        // D3B-4A.2: the same lyric with the dense HDR look at 5k / 10k / 30k / 50k alive-particle guide values (HDR factor 1.0 / 0.7 / 0.35 / 0.25).
        [MenuItem("Meno Tools/Lyric Particle Live/サンプル・検証/Particle Fusion/高密度HDR粒子を比較出力（5k / 10k / 30k / 50k）", false, 154)]
        static void GenerateDensityComparison()
        {
            if (!LyricLicense.Require()) return;
            var window = GetWindow<LyricParticleFusionWindow>("Particle Fusion V1");
            window.Run(delegate
            {
                EnsureFolder(BaseFolder);
                string demo = AssetDatabase.GenerateUniqueAssetPath(BaseFolder + "/DensityDemo");
                AssetDatabase.CreateFolder(BaseFolder, Path.GetFileName(demo));
                var installed = Font.GetOSInstalledFontNames();
                string font = FontCandidates.FirstOrDefault(f => installed.Contains(f));
                if (font == null) throw new InvalidOperationException("日本語表示できるOSフォントが見つかりません（" + string.Join(" / ", FontCandidates) + "）。");
                LyricSong english, japanese;
                var performance = LyricGpuDemoData.Create(font, out english, out japanese);
                AssetDatabase.CreateAsset(english, demo + "/GpuDemo_EN.asset");
                AssetDatabase.CreateAsset(japanese, demo + "/GpuDemo_JA.asset");
                AssetDatabase.CreateAsset(performance, demo + "/GpuDemo.asset");
                window.performance = performance; window.settingsEditor = null;
                foreach (LyricParticleHdrPresets.Density density in Enum.GetValues(typeof(LyricParticleHdrPresets.Density)))
                {
                    string sub = demo + "/" + density;
                    AssetDatabase.CreateFolder(demo, density.ToString());
                    var settings = LyricParticleFusionSettings.CreateDefault();
                    LyricParticleHdrPresets.ApplyDensity(settings, density);
                    AssetDatabase.CreateAsset(settings, sub + "/ParticleFusionSettings.asset");
                    window.settings = settings;
                    window.DoExport(sub);
                }
            });
        }

        // D3B-4B Phase 1: the short GPU demo with the Burst start and the Gather landing on the real ink of the glyphs.
        [MenuItem("Meno Tools/Lyric Particle Live/サンプル・検証/Particle Fusion/文字形状（Ink）HDR粒子デモを出力", false, 155)]
        static void GenerateInkDemo()
        {
            if (!LyricLicense.Require()) return;
            var window = GetWindow<LyricParticleFusionWindow>("Particle Fusion V1");
            window.Run(delegate
            {
                EnsureFolder(BaseFolder);
                string demo = AssetDatabase.GenerateUniqueAssetPath(BaseFolder + "/InkDemo");
                AssetDatabase.CreateFolder(BaseFolder, Path.GetFileName(demo));
                var installed = Font.GetOSInstalledFontNames();
                string font = FontCandidates.FirstOrDefault(f => installed.Contains(f));
                if (font == null) throw new InvalidOperationException("日本語表示できるOSフォントが見つかりません（" + string.Join(" / ", FontCandidates) + "）。");
                LyricSong english, japanese;
                var performance = LyricGpuDemoData.Create(font, out english, out japanese);
                AssetDatabase.CreateAsset(english, demo + "/GpuDemo_EN.asset");
                AssetDatabase.CreateAsset(japanese, demo + "/GpuDemo_JA.asset");
                AssetDatabase.CreateAsset(performance, demo + "/GpuDemo.asset");
                var settings = LyricParticleFusionSettings.CreateDefault();
                LyricParticleHdrPresets.ApplyInkDensity(settings, LyricParticleHdrPresets.Density.Standard5k);
                AssetDatabase.CreateAsset(settings, demo + "/ParticleFusionSettings.asset");
                window.performance = performance; window.settings = settings; window.settingsEditor = null;
                window.DoExport(demo);
            });
        }

        [MenuItem("Meno Tools/Lyric Particle Live/詳細ツール/Particle Fusion/設定アセットを新規作成（既定の3演出）", false, 221)]
        static void CreateSettings()
        {
            if (!LyricLicense.Require()) return;
            EnsureFolder(BaseFolder);
            string path = AssetDatabase.GenerateUniqueAssetPath(BaseFolder + "/ParticleFusionSettings.asset");
            var settings = LyricParticleFusionSettings.CreateDefault();
            AssetDatabase.CreateAsset(settings, path);
            AssetDatabase.SaveAssets();
            Selection.activeObject = settings;
            EditorGUIUtility.PingObject(settings);
        }

        void OnGUI()
        {
            if (LyricLicense.DrawGate()) return;
            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.LabelField("Particle Fusion V1（GPU文字 + 少数のParticle System）", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("GPUリリックを新規フォルダーへ出力し、文字イベントの時刻・位置を Particle System と m_IsActive 曲線へ焼き込みます。実行時のスクリプト・TSV読み込みは出力に含まれません。見た目・負荷・VRChat動作はUnity実機で確認してください。", MessageType.Info);

            performance = (LyricPerformance)EditorGUILayout.ObjectField("LyricPerformance", performance, typeof(LyricPerformance), false);
            var newSettings = (LyricParticleFusionSettings)EditorGUILayout.ObjectField("Particle Fusion設定", settings, typeof(LyricParticleFusionSettings), false);
            if (newSettings != settings) { settings = newSettings; settingsEditor = null; }
            folder = EditorGUILayout.TextField("出力先フォルダー", folder);
            grouping = (LyricGpuGrouping)EditorGUILayout.EnumPopup("GPU文字のグルーピング", grouping);
            rebuildAt = EditorGUILayout.Slider("再集合の位置（-1で無効）", rebuildAt, -1, 1);
            rebuildSeconds = EditorGUILayout.Slider("再集合の長さ(秒)", rebuildSeconds, .1f, 3);

            using (new EditorGUI.DisabledScope(!performance || !settings))
                if (GUILayout.Button("出力（GPU文字 + 粒子）")) Run(delegate { DoExport(folder); });
            if (!string.IsNullOrEmpty(message)) EditorGUILayout.HelpBox(message, failed ? MessageType.Error : MessageType.None);

            if (settings)
            {
                EditorGUILayout.Space();
                EditorGUILayout.LabelField("出力サイズ（プリセットと予測）", EditorStyles.boldLabel);
                EditorGUILayout.HelpBox("Full＝全イベント（B2.1と同じ）。Balanced／Lightはイベントを決まった規則で意図的に間引きます（省略件数は予測とレポートに出ます）。プリセットを適用すると間引き設定が書き換わり、その後も手動で調整できます。演出が多すぎても自動では削除しません。", MessageType.None);
                EditorGUILayout.LabelField("現在のプリセット", settings.budgetPreset.ToString());
                pendingPreset = (LyricParticleBudgetPreset)EditorGUILayout.Popup("適用するプリセット", (int)pendingPreset, LyricParticleBudgets.Names);
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("プリセットを適用"))
                {
                    Undo.RecordObject(settings, "Apply Particle Fusion preset");
                    LyricParticleBudgets.Apply(settings, pendingPreset);
                    EditorUtility.SetDirty(settings);
                    settingsEditor = null;
                    forecastText = null;
                }
                if (GUILayout.Button("手動調整としてCustomに記録"))
                {
                    Undo.RecordObject(settings, "Mark Particle Fusion settings custom");
                    settings.budgetPreset = LyricParticleBudgetPreset.Custom;
                    EditorUtility.SetDirty(settings);
                }
                EditorGUILayout.EndHorizontal();
                using (new EditorGUI.DisabledScope(!performance))
                {
                    EditorGUILayout.BeginHorizontal();
                    if (GUILayout.Button("現在の設定で予測")) Run(delegate { forecastText = LyricFusionForecaster.Forecast(performance, settings, CurrentGpuOptions()).Format(); });
                    if (GUILayout.Button("Full / Balanced / Light を比較")) Run(delegate
                    {
                        var list = LyricFusionForecaster.Compare(performance, settings, CurrentGpuOptions());
                        forecastText = LyricFusionForecast.FormatTable(list) + "\n" + string.Join("\n", list.Select(f => f.Format()).ToArray());
                    });
                    EditorGUILayout.EndHorizontal();
                }
                if (!string.IsNullOrEmpty(forecastText))
                    EditorGUILayout.TextArea(forecastText, GUILayout.MinHeight(140));
                EditorGUILayout.HelpBox("予測は計画から計算した値で、Prefabを作る前に確認できます。GPU／CPU負荷やFPSは測っていません（Unity・VRChat実機で確認）。", MessageType.None);

                EditorGUILayout.Space();
                EditorGUILayout.LabelField("粒子演出の設定（レイヤー＝イベントと見た目の割り当て）", EditorStyles.boldLabel);
                if (settingsEditor == null) settingsEditor = Editor.CreateEditor(settings);
                EditorGUI.BeginChangeCheck();
                settingsEditor.OnInspectorGUI();
                if (EditorGUI.EndChangeCheck()) { EditorUtility.SetDirty(settings); }
                var errors = settings.Validate();
                if (errors.Count > 0) EditorGUILayout.HelpBox(string.Join("\n", errors.ToArray()), MessageType.Warning);
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Editorシークプレビュー（シーン上の出力Prefab）", EditorStyles.boldLabel);
            previewRoot = (GameObject)EditorGUILayout.ObjectField("シーン上の出力Prefab", previewRoot, typeof(GameObject), true);
            float duration = Manifest(previewRoot) != null ? Manifest(previewRoot).duration : 10;
            EditorGUI.BeginChangeCheck();
            previewTime = EditorGUILayout.Slider("時刻 (_SongTime)", previewTime, 0, duration);
            bool moved = EditorGUI.EndChangeCheck();
            using (new EditorGUI.DisabledScope(!previewRoot))
            {
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("この時刻を表示") || (moved && previewRoot)) Preview(previewRoot, previewTime);
                if (GUILayout.Button("リセット")) ResetPreview(previewRoot);
                EditorGUILayout.EndHorizontal();
            }
            EditorGUILayout.HelpBox("粒子は各窓の開始時刻から ParticleSystem.Simulate で再現します。曲頭からの連続再生と同じ粒子になるのは窓の内側のみで、Editorのシークは目安です。", MessageType.None);
            EditorGUILayout.EndScrollView();
        }

        void DoExport(string outputFolder)
        {
            EnsureFolder(outputFolder);
            var options = CurrentGpuOptions();
            last = LyricParticleFusionExporter.Export(performance, settings, options, outputFolder);
            message = last.folder + "\n\n" + last.measured.Format();
            failed = false;
            Debug.Log("[LyricFusion] " + last.folder + "\n" + last.calculated.Format() + "\n" + last.measured.Format());
            Selection.activeObject = AssetDatabase.LoadAssetAtPath<Object>(last.prefabPath);
            EditorGUIUtility.PingObject(Selection.activeObject);
        }

        LyricGpuBuildOptions CurrentGpuOptions()
        {
            return new LyricGpuBuildOptions { grouping = grouping, rebuildAtFraction = rebuildAt, rebuildSeconds = rebuildSeconds };
        }

        void Run(Action action)
        {
            try { action(); }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                message = ex.GetBaseException().Message; failed = true;
                Repaint();
            }
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }

        // ---- scrub preview -----------------------------------------------------------------------------------------------------

        static LyricFusionManifest Manifest(GameObject root)
        {
            if (!root) return null;
            var source = PrefabUtility.GetCorrespondingObjectFromOriginalSource(root);
            string path = source ? AssetDatabase.GetAssetPath(source) : null;
            if (string.IsNullOrEmpty(path)) return null;
            var text = AssetDatabase.LoadAssetAtPath<TextAsset>(Path.GetDirectoryName(path).Replace('\\', '/') + "/ParticleFusionManifest.json");
            return text ? JsonUtility.FromJson<LyricFusionManifest>(text.text) : null;
        }

        // Sets the GPU lyric time through a MaterialPropertyBlock (no asset is modified) and reproduces each system's state with
        // ParticleSystem.Simulate(time since its window start).
        static void Preview(GameObject root, float t)
        {
            var block = new MaterialPropertyBlock();
            block.SetFloat("_SongTime", t);
            foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true)) r.SetPropertyBlock(block);
            var manifest = Manifest(root);
            if (manifest != null)
                foreach (var emitter in manifest.emitters)
                    foreach (var window in emitter.windows)
                    {
                        var child = root.transform.Find(window.systemName);
                        if (!child) continue;
                        bool on = t >= window.start && t < window.end;
                        child.gameObject.SetActive(on);
                        if (on) child.GetComponent<ParticleSystem>().Simulate(t - window.start, true, true);
                    }
            SceneView.RepaintAll();
        }

        static void ResetPreview(GameObject root)
        {
            if (!root) return;
            var block = new MaterialPropertyBlock();
            block.SetFloat("_SongTime", -1);
            foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true)) r.SetPropertyBlock(block);
            foreach (var ps in root.GetComponentsInChildren<ParticleSystem>(true)) { ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear); ps.gameObject.SetActive(false); }
            SceneView.RepaintAll();
        }
    }
}
