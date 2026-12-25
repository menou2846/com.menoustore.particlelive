using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace LyricParticleLive
{
    // AI Director V2 (Phase 2): the integrated production window. Song / lyrics / tracks -> AI prompt -> show/1 JSON -> validation and preview -> one-step apply.
    // The window only draws and wires; everything that decides anything lives in the Unity-independent LyricShow* classes (tested under Mono):
    // LyricShowPrompt (prompt), LyricShowSchema (parse), LyricShowCompose (mood -> explicit values, change list, transactional apply), LyricShowPreview (readable timeline).
    // Nothing is sent anywhere. Apply goes through the normal Unity Undo stack (existing assets); assets created by the apply are not part of Undo.
    public sealed partial class LyricShowWindow : EditorWindow
    {
        const int MaxRows = 400;
        const string SessionKey = "LyricParticleLive.AIDirector.ProductionDraft.V1";
        const int DraftVersion = 5;
        // Main tabs (draft version 5). 0 素材 / 1 AI提案 / 2 手動仕上げ / 3 出力 / 4 詳細. The old "全工程" view is gone.
        const int PageMaterial = 0, PageAi = 1, PageFinish = 2, PageOutput = 3, PageDetail = 4;
        static readonly string[] PageNames = { "素材", "AI提案", "手動仕上げ", "出力", "詳細" };
        static readonly string[] PageNotes = { "曲・トラック・演出の希望", "プロンプト・検証・適用", "行ごとに演出を調整", "Prefab出力", "JSON・差分・高度な設定" };
        static readonly string[] LineTabs = { "タイミング", "動き", "見た目", "粒子", "残像", "詳細" };

        // Persist only on this PC and in this Unity project; no scene or asset writes.
        static string ProjectDraftKey()
        {
            string path = Application.dataPath.Replace('\\', '/').ToLowerInvariant();
            unchecked
            {
                uint hash = 2166136261u;
                foreach (char c in path) { hash ^= c; hash *= 16777619u; }
                return SessionKey + "." + hash.ToString("x8");
            }
        }

        // Keep a separate draft for each saved Performance: changing songs must not erase an earlier AI answer.
        static string PerformanceDraftKey(LyricPerformance selected)
        {
            string guid = GuidOf(selected);
            return string.IsNullOrEmpty(guid) ? "" : ProjectDraftKey() + ".performance." + guid;
        }

        static string ReadDraft(string key)
        {
            if (string.IsNullOrEmpty(key)) return "";
            string value = SessionState.GetString(key, "");
            return string.IsNullOrEmpty(value) ? EditorPrefs.GetString(key, "") : value;
        }

        static string GuidOf(UnityEngine.Object asset)
        {
            string path = asset ? AssetDatabase.GetAssetPath(asset) : "";
            return string.IsNullOrEmpty(path) ? "" : AssetDatabase.AssetPathToGUID(path);
        }

        static T DraftAsset<T>(string guid, string oldPath) where T : UnityEngine.Object
        {
            string path = string.IsNullOrEmpty(guid) ? "" : AssetDatabase.GUIDToAssetPath(guid);
            if (string.IsNullOrEmpty(path)) path = oldPath;
            return string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<T>(path);
        }

        // Save unsubmitted inputs + references locally. Restoring never reuses a validation or applies changes.
        [Serializable]
        sealed class ProductionDraft
        {
            public int version, activeStep, previewTab;
            public string performancePath, typographyPath, visualPath, fusionPath, spatialPath;
            public string performanceGuid, typographyGuid, visualGuid, fusionGuid, spatialGuid;
            public string title, artist, genre, impression, wishes, avoid;
            // 演出の希望 V1 (missing in older drafts = empty / analysis on)
            public string flow;
            public List<string> recipeIds;
            public bool musicAnalysisOff;
            public string json, prompt, outputFolder, prefabName;
            public float bpm;
            public bool audioAttached, useMood;
            public bool foldTargets, foldAdvancedTargets, foldPrompt, foldAnswer, foldOutput;
            public List<int> excluded;
            public int visualPostMode;
            public float bloomStrength, bloomThreshold, bloomRadius;
            public bool useCustomPreviewProfile;
            public string customPreviewProfileGuid, customPreviewProfilePath;
            // 3.0 line locks / limited re-proposal (missing in older drafts = no lock, whole show, every area)
            public List<LyricLineLock> locks, scopeLines;
            public bool scopeOn, scopeNoDirection, scopeNoTypography, scopeNoVisual;
            public string scopeInstruction, concept;
        }
        static readonly string[] Tabs = { "演出の流れ", "差分（正確な一覧）", "警告・未反映" };

        [SerializeField] LyricPerformance performance;
        [SerializeField] LyricTypographySettings typography;
        [SerializeField] LyricVisualSettings visual;
        [SerializeField] LyricParticleFusionSettings fusion;
        [SerializeField] LyricSpatialFxSettings spatial;
        [SerializeField] List<int> excluded = new List<int>();             // track indexes the user unchecked
        [SerializeField] bool useMood = true, foldTargets = true, foldPrompt = true, foldAnswer = true;
        [SerializeField] bool foldAdvancedTargets;  // production: only the performance is required
        [SerializeField] string title = "", artist = "", genre = "", impression = "", wishes = "", avoid = "";
        [SerializeField] float bpm;
        [SerializeField] bool audioAttached;
        [SerializeField] int tab;
        [SerializeField] string outputFolder = "Assets", prefabName = "";
        [SerializeField] bool foldOutput = true;
        [SerializeField] int activeStep = PageMaterial;
        [SerializeField] int lineTab;           // 手動仕上げ sub tab
        [SerializeField] string lineFilter = "";
        Vector2 lineListScroll, detailJsonScroll;
        [SerializeField] bool followPlayback = true, foldTrackSettings = true;
        [NonSerialized] int editTrackSettings = -1;          // track whose display settings are expanded
        // Playback follow of the line list (uses the preview clock only; never changes the edit selection).
        [NonSerialized] float listViewHeight = 240f, followTarget = -1f, lastFollowTime = -1f;
        [NonSerialized] Rect listViewRect;
        [NonSerialized] double listTouchedAt = -10, nextListRepaint;
        [NonSerialized] readonly List<ListRow> listRows = new List<ListRow>();

        [NonSerialized] string prompt, json = "", status, checkedKey;
        [NonSerialized] DirectionPromptResult promptResult;
        [NonSerialized] ShowParseResult parsed;
        [NonSerialized] ShowCompositePlan plan;
        [NonSerialized] ShowPreview preview;
        [NonSerialized] bool stale;
        [NonSerialized] ShowExportCheck exportCheck;
        [NonSerialized] ShowExportResult exportResult;
        [NonSerialized] ShowParseResult exportParsed;
        [NonSerialized] MessageType statusType = MessageType.Info;
        [NonSerialized] LyricParticleFusionSettings defaultFusion;
        [NonSerialized] LyricPerformance defaultFusionPerformance;
        Vector2 mainScroll, answerScroll, listScroll, promptScroll;

        // Preview rigs and their scratch copies never touch the original LyricSong or Scene.
        readonly LyricPerformanceSession visualSession = new LyricPerformanceSession();
        readonly LyricPerformanceClock visualClock = new LyricPerformanceClock();
        readonly List<LyricSong> visualClones = new List<LyricSong>();
        // preview clone -> the real LyricSong it was copied from; the music is always read from the real song so edits made in step 1 or the lyric editor apply at once.
        readonly Dictionary<LyricSong, LyricSong> visualOrigins = new Dictionary<LyricSong, LyricSong>();
        LyricPerformance visualPerformance;
        bool visualPrepared, visualProposed, visualOwnsAudio;
        string visualError;
        // GPU Live Preview: the integrated Prefab's own GPU build of the preview copies, made lazily on the first GPU frame and kept until the
        // next rebuild (each frame only sets _SongTime). Typography / Visual are the proposal's planned clones in AI-proposal mode, the real assets otherwise.
        LyricGpuLivePreview visualGpu;
        string visualGpuError;
        [NonSerialized] bool visualUseGpu = true;
        LyricTypographySettings visualTypography;
        LyricVisualSettings visualVisual;
        int visualTypographyDirty, visualVisualDirty;
        // The picture is drawn only by LyricShowPreviewWindow (own camera / PPS helpers); this window keeps the shared state.
        // Camera size factor (smaller = zoomed in). 1 = the whole preview bounds; the default is a readable closer view.
        const float VisualDefaultZoom = .4f;
        [SerializeField] int visualPostMode = 2; // none / approximate bloom / existing Post-process Profile
        [SerializeField] float visualBloomStrength = .8f, visualBloomThreshold = .65f, visualBloomRadius = 2f;
        [SerializeField] bool visualCustomProfileEnabled;
        [SerializeField] UnityEngine.Object visualCustomProfile;
        string visualProfileIssue;
        // Manual finishing of one lyric line's appearance / exit timing (step 4). Edits the real LyricSong (Undo), never line.start / line.end.
        const float TuneStep = .05f, TuneLeadIn = 1f;
        [SerializeField] int tuneTrack = -1, tuneLine;

        // Motion Knowledge Library gives natural-language suggestions, NOT arbitrary show/1 fields.
        // Never overwrite the user's wishes or auto-apply JSON. Keep existing draft per Performance.
        public static void OpenWithMotionRecipeGuidance(string guidance)
        {
            if (!LyricLicense.Require()) return;
            if (string.IsNullOrWhiteSpace(guidance)) return;
            var w = GetWindow<LyricShowWindow>("AI Director");
            w.minSize = new Vector2(600, 600);
            w.Show();
            string old = w.wishes ?? "";
            if (!old.Contains(guidance))
            {
                string joined = old.Length == 0 ? guidance : old.TrimEnd() + "\n" + guidance;
                if (joined.Length > LyricShowPrompt.MaxField)
                {
                    EditorGUIUtility.systemCopyBuffer = guidance;
                    w.Say("演出希望欄の1000文字上限を超えるため自動追加していません。指示文をクリップボードへコピーしました。", MessageType.Warning);
                }
                else
                {
                    w.wishes = joined;
                    w.promptResult = null;  // a generated prompt for the previous wishes is now stale
                    w.SaveDraft();
                    w.Say("ライブラリの演出レシピを希望欄へ追加しました。プロンプトを再生成してからAIに渡してください。", MessageType.Info);
                }
            }
            else w.Say("同じレシピ指示は既に演出希望に含まれています。", MessageType.Info);
            w.activeStep = PageMaterial;
            w.Repaint();
        }

        [MenuItem("Meno Tools/Lyric Particle Live/AI Director（統合制作）", false, 100)]
        public static void Open()
        {
            if (!LyricLicense.Require()) return;
            var w = GetWindow<LyricShowWindow>("AI Director");
            w.minSize = new Vector2(600, 600);
            w.Show();
        }

        // Entry from the Performance window (replaces the retired lyric editor's "open this LyricSong"): opens the track's lyrics.
        public static void OpenPerformance(LyricPerformance target, int track)
        {
            if (!LyricLicense.Require()) return;
            Open();
            var w = GetWindow<LyricShowWindow>("AI Director");
            if (target && target != w.performance) w.SetPerformance(target);
            w.tuneTrack = track; w.tuneLine = 0;
            w.activeStep = PageMaterial; w.materialTab = 2;
            w.Repaint();
        }

        // The detached live preview (LyricShowPreviewWindow) draws this window's preview state; there is only one session / clock / audio.
        internal static LyricShowWindow Instance { get; private set; }

        void OnEnable()
        {
            Instance = this;
            minSize = new Vector2(600, 600);
            Undo.undoRedoPerformed += OnChanged;
            EditorApplication.update += VisualTick;
            RestoreDraft(); LoadExistingSettings();
        }
        void OnDisable()
        {
            SaveDraft();
            Undo.undoRedoPerformed -= OnChanged;
            EditorApplication.update -= VisualTick;
            ReleaseVisual();
            ResetDefaultFusion();
            if (Instance == this) Instance = null;
            LyricShowPreviewWindow.RepaintOpen();
        }
        void OnLostFocus() { SaveDraft(); }
        void OnFocus() { CheckStale(); }
        void OnProjectChange() { InvalidateKeepingCurrentPreview(); Repaint(); }
        void OnChanged() { InvalidateKeepingCurrentPreview(); Repaint(); }

        // Undo / saved assets must not close the "現在の演出" preview while the user is fine-tuning: rebuild it from the real songs instead.
        // An AI proposal preview is still released, because its validation is no longer valid.
        void InvalidateKeepingCurrentPreview()
        {
            bool keep = visualPrepared && !visualProposed;
            float time = visualClock.Time;
            bool playing = visualClock.IsPlaying;
            Invalidate();
            if (keep) RestoreCurrentVisual(time, playing);
        }

        // Rebuilds the current-direction rigs in place. Playback (clock + music) keeps running through the rebuild, so editing
        // lyrics while listening does not restart the sound; if the rigs cannot be built (e.g. a line is being typed), the clock
        // and music still continue and the rebuild is retried on the next edit.
        void RestoreCurrentVisual(float time, bool playing)
        {
            RebuildVisual(false, true);
            PrepareClock();
            visualClock.Seek(time, EditorApplication.timeSinceStartup);
            if (playing && !visualClock.IsPlaying) visualClock.Play(EditorApplication.timeSinceStartup);
            if (playing && !visualOwnsAudio) StartVisualAudio();
            LyricShowPreviewWindow.RepaintOpen();
        }

        // The shared clock also runs without preview rigs (lyric timing on the 素材 page): its length is then the performance's.
        void PrepareClock()
        {
            if (!visualPrepared) visualClock.Duration = performance ? Mathf.Max(.1f, performance.Duration) : 0f;
        }

        void SaveDraft()
        {
            var draft = new ProductionDraft
            {
                version = DraftVersion, activeStep = activeStep, previewTab = tab,
                performancePath = AssetDatabase.GetAssetPath(performance),
                typographyPath = AssetDatabase.GetAssetPath(typography),
                visualPath = AssetDatabase.GetAssetPath(visual),
                fusionPath = AssetDatabase.GetAssetPath(fusion),
                spatialPath = AssetDatabase.GetAssetPath(spatial),
                performanceGuid = GuidOf(performance), typographyGuid = GuidOf(typography),
                visualGuid = GuidOf(visual), fusionGuid = GuidOf(fusion), spatialGuid = GuidOf(spatial),
                title = title, artist = artist, genre = genre, impression = impression,
                wishes = wishes, avoid = avoid, flow = flow, recipeIds = new List<string>(recipeIds), musicAnalysisOff = musicAnalysisOff, json = json, prompt = prompt, bpm = bpm, audioAttached = audioAttached,
                useMood = useMood, excluded = excluded == null ? new List<int>() : new List<int>(excluded),
                outputFolder = outputFolder, prefabName = prefabName,
                foldTargets = foldTargets, foldAdvancedTargets = foldAdvancedTargets,
                foldPrompt = foldPrompt, foldAnswer = foldAnswer, foldOutput = foldOutput,
                visualPostMode = visualPostMode, bloomStrength = visualBloomStrength,
                bloomThreshold = visualBloomThreshold, bloomRadius = visualBloomRadius,
                useCustomPreviewProfile = visualCustomProfileEnabled,
                customPreviewProfileGuid = GuidOf(visualCustomProfile),
                customPreviewProfilePath = visualCustomProfile ? AssetDatabase.GetAssetPath(visualCustomProfile) : "",
                locks = new List<LyricLineLock>(locks), scopeLines = new List<LyricLineLock>(scopeLines), scopeOn = scopeOn,
                scopeNoDirection = !scopeDirection, scopeNoTypography = !scopeTypography, scopeNoVisual = !scopeVisual,
                scopeInstruction = scopeInstruction, concept = concept
            };
            string raw = JsonUtility.ToJson(draft), key = ProjectDraftKey();
            SessionState.SetString(key, raw);
            EditorPrefs.SetString(key, raw);
            string performanceKey = PerformanceDraftKey(performance);
            if (!string.IsNullOrEmpty(performanceKey))
            {
                SessionState.SetString(performanceKey, raw);
                EditorPrefs.SetString(performanceKey, raw);
            }
        }

        void RestoreDraft()
        {
            // Assembly reload can preserve the serialized Performance even when the most recent
            // project-wide draft points to another song. Prefer this Performance's own draft.
            if (performance && RestoreDraftFrom(ReadDraft(PerformanceDraftKey(performance)), performance)) return;
            if (RestoreDraftFrom(ReadDraft(ProjectDraftKey()), performance)) return;
            // Original same-session draft from older releases, only if no project draft was usable.
            if (!performance) RestoreDraftFrom(SessionState.GetString(SessionKey, ""), null);
        }

        bool RestoreDraftFrom(string raw, LyricPerformance expected)
        {
            if (string.IsNullOrEmpty(raw)) return false;
            ProductionDraft draft;
            try { draft = JsonUtility.FromJson<ProductionDraft>(raw); }
            catch (Exception) { return false; }
            if (draft == null) return false;
            LyricPerformance saved = DraftAsset<LyricPerformance>(draft.performanceGuid, draft.performancePath);
            // A missing/deleted reference must never attach a different song's answer.
            if (expected)
            {
                if (saved != expected) return false;
            }
            else if (!saved && (!string.IsNullOrEmpty(draft.performanceGuid) || !string.IsNullOrEmpty(draft.performancePath)))
                return false;
            performance = expected ? expected : saved;
            if (!typography) typography = DraftAsset<LyricTypographySettings>(draft.typographyGuid, draft.typographyPath);
            if (!visual) visual = DraftAsset<LyricVisualSettings>(draft.visualGuid, draft.visualPath);
            if (!fusion) fusion = DraftAsset<LyricParticleFusionSettings>(draft.fusionGuid, draft.fusionPath);
            if (!spatial) spatial = DraftAsset<LyricSpatialFxSettings>(draft.spatialGuid, draft.spatialPath);
            title = draft.title ?? ""; artist = draft.artist ?? ""; genre = draft.genre ?? "";
            impression = draft.impression ?? ""; wishes = draft.wishes ?? ""; avoid = draft.avoid ?? "";
            flow = draft.flow ?? ""; recipeIds = draft.recipeIds != null ? new List<string>(draft.recipeIds) : new List<string>();
            musicAnalysisOff = draft.musicAnalysisOff;
            json = draft.json ?? ""; prompt = draft.prompt; promptResult = null;
            bpm = draft.bpm; audioAttached = draft.audioAttached;
            useMood = draft.useMood; excluded = draft.excluded ?? new List<int>();
            outputFolder = string.IsNullOrEmpty(draft.outputFolder) ? "Assets" : draft.outputFolder;
            prefabName = draft.prefabName ?? "";
            locks = draft.locks != null ? draft.locks.Where(k => k != null).ToList() : new List<LyricLineLock>();
            scopeLines = draft.scopeLines != null ? draft.scopeLines.Where(k => k != null).ToList() : new List<LyricLineLock>();
            scopeOn = draft.scopeOn; scopeDirection = !draft.scopeNoDirection; scopeTypography = !draft.scopeNoTypography; scopeVisual = !draft.scopeNoVisual;
            scopeInstruction = draft.scopeInstruction ?? ""; concept = draft.concept ?? ""; marked.Clear();
            if (draft.version >= 2)
            {
                // Version 2 used step 4 for export; in version 3 preview takes step 4. Version 5 has five pages.
                int old = draft.version < 3 && draft.activeStep == 4 ? 5 : draft.activeStep;
                activeStep = draft.version >= 5 ? Math.Max(0, Math.Min(old, PageNames.Length - 1)) : MigratePage(old);
                tab = Math.Max(0, Math.Min(draft.previewTab, Tabs.Length - 1));
                foldTargets = draft.foldTargets; foldAdvancedTargets = draft.foldAdvancedTargets;
                foldPrompt = draft.foldPrompt; foldAnswer = draft.foldAnswer; foldOutput = draft.foldOutput;
            }
            if (draft.version >= 4)
            {
                visualPostMode = Math.Max(0, Math.Min(2, draft.visualPostMode));
                visualBloomStrength = Mathf.Clamp(draft.bloomStrength, 0f, 3f);
                visualBloomThreshold = Mathf.Clamp(draft.bloomThreshold, 0f, .99f);
                visualBloomRadius = Mathf.Clamp(draft.bloomRadius, .5f, 6f);
                visualCustomProfileEnabled = draft.useCustomPreviewProfile;
                visualCustomProfile = DraftAsset<UnityEngine.Object>(draft.customPreviewProfileGuid, draft.customPreviewProfilePath);
            }
            // Validation, diff, preview and export preflight MUST be rerun after reopening.
            Invalidate();
            Say("制作下書きを復元しました。JSONは再検証してから適用してください。", MessageType.Info);
            return true;
        }

        // Old pages: 0 全工程 / 1 曲・トラック / 2 AI指示 / 3 JSON・差分 / 4 プレビュー・手動仕上げ / 5 Prefab出力.
        static int MigratePage(int old)
        {
            switch (old)
            {
                case 1: return PageMaterial;
                case 4: return PageFinish;
                case 5: return PageOutput;
                default: return PageAi;
            }
        }

        void ResetProductionInputs()
        {
            title = artist = genre = impression = wishes = avoid = flow = "";
            recipeIds.Clear(); musicAnalysisOff = false;
            bpm = 0f; audioAttached = false; useMood = true;
            json = ""; prompt = null; promptResult = null;
            excluded.Clear();
            // Locks belong to one LyricPerformance (its own draft): never carried over to another song.
            locks.Clear(); scopeLines.Clear(); marked.Clear(); scopeOn = false; scopeDirection = scopeTypography = scopeVisual = true; scopeInstruction = ""; concept = "";
            outputFolder = "Assets"; prefabName = "";
            tab = 0;
            // Each performance has its own saved preview preferences, do not carry a different song's PPS profile.
            visualPostMode = 2; visualBloomStrength = .8f; visualBloomThreshold = .65f; visualBloomRadius = 2f;
            visualCustomProfileEnabled = false; visualCustomProfile = null;
            Invalidate();
        }

        void Say(string message, MessageType type) { status = message; statusType = type; }
        void Invalidate()
        {
            ReleaseVisual();
            parsed = null; plan = null; preview = null; checkedKey = null; stale = false; exportCheck = null;
        }

        // A fresh song can be planned and exported with the normal particle presets without first creating an asset.
        // The temporary settings are only saved when an AI particle change is actually applied.
        void ResetDefaultFusion()
        {
            if (defaultFusion && string.IsNullOrEmpty(AssetDatabase.GetAssetPath(defaultFusion))) DestroyImmediate(defaultFusion);
            defaultFusion = null;
            defaultFusionPerformance = null;
        }

        // Only pick up this performance's generated assets. Never borrow assets from a different song.
        void LoadExistingSettings()
        {
            if (!performance) return;
            string folder = AssetFolderPath();
            if (!AssetDatabase.IsValidFolder(folder)) return;
            if (!typography) typography = AssetDatabase.LoadAssetAtPath<LyricTypographySettings>(folder + "/ShowTypographySettings.asset");
            if (!visual) visual = AssetDatabase.LoadAssetAtPath<LyricVisualSettings>(folder + "/ShowVisualSettings.asset");
            if (!fusion) fusion = AssetDatabase.LoadAssetAtPath<LyricParticleFusionSettings>(folder + "/ParticleFusionSettings.asset");
            if (!spatial) spatial = AssetDatabase.LoadAssetAtPath<LyricSpatialFxSettings>(folder + "/ShowSpatialFxSettings.asset");
        }

        LyricParticleFusionSettings EffectiveFusion()
        {
            if (fusion) return fusion;
            if (!performance) return null;
            // Reopen an earlier production session without needing to locate its generated settings by hand.
            var saved = AssetDatabase.LoadAssetAtPath<LyricParticleFusionSettings>(AssetFolderPath() + "/ParticleFusionSettings.asset");
            if (saved) { fusion = saved; ResetDefaultFusion(); return fusion; }
            if (!defaultFusion || defaultFusionPerformance != performance)
            {
                ResetDefaultFusion();
                defaultFusion = LyricParticleFusionSettings.CreateDefault();
                defaultFusionPerformance = performance;
            }
            return defaultFusion;
        }

        // ---------- inputs ----------
        HashSet<int> Selected()
        {
            var set = new HashSet<int>();
            if (!performance) return set;
            for (int i = 0; i < performance.tracks.Count; i++)
            {
                var t = performance.tracks[i];
                if (t != null && t.song && !excluded.Contains(i)) set.Add(i);
            }
            return set;
        }

        ShowTargets Targets()
        {
            return new ShowTargets { Performance = performance, Typography = typography, Visual = visual, Fusion = EffectiveFusion(), Spatial = spatial, SelectedTracks = Selected(), Guard = BuildGuard() };
        }

        string InputKey() { return json + "\u0001" + useMood; }

        void CheckStale()
        {
            if (plan == null || !performance) { stale = false; return; }
            stale = LyricStateDigest.Of(Targets(), plan.InputKey) != plan.Digest;
            if (stale && visualProposed && visualPrepared) ReleaseVisual();
        }

        // ---------- GUI ----------
        void OnGUI()
        {
            if (LyricLicense.DrawGate()) return;
            ReleaseStaleProposal();
            Ui.Ensure();
            DrawHeader();
            mainScroll = EditorGUILayout.BeginScrollView(mainScroll);
            GUILayout.Space(4);
            switch (activeStep)
            {
                case PageMaterial: DrawMaterialPage(); break;
                case PageAi: DrawAiPage(); break;
                case PageFinish: DrawFinishing(); break;
                case PageOutput: DrawOutputPage(); break;
                default: DrawDetailPage(); break;
            }
            EditorGUILayout.EndScrollView();
            if (!string.IsNullOrEmpty(status)) EditorGUILayout.HelpBox(status, statusType);
            // Also save while typing, so unexpected editor shutdowns lose less work.
            if (GUI.changed && Event.current.type != EventType.Layout) SaveDraft();
        }

        void DrawHeader()
        {
            EditorGUILayout.BeginVertical(Ui.Header);
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label("Lyric Particle Live 2.0  —  AI Director", Ui.Title);
            GUILayout.FlexibleSpace();
            GUILayout.Label(performance ? "制作中: " + performance.name + "（対象 " + Selected().Count + " / " + performance.tracks.Count + " トラック）" : "LyricPerformance未選択", Ui.Muted);
            if (GUILayout.Button(new GUIContent("独立プレビューを開く", "映像は独立したプレビューウィンドウに表示します（移動・リサイズ・ドッキング可）"), GUILayout.Width(140), GUILayout.Height(22)))
                LyricShowPreviewWindow.Open();
            EditorGUILayout.EndHorizontal();
            GUILayout.Space(6);
            EditorGUILayout.BeginHorizontal();
            for (int i = 0; i < PageNames.Length; i++)
            {
                bool on = GUILayout.Toggle(activeStep == i, new GUIContent("<b>" + PageNames[i] + "</b>\n<size=10>" + PageNotes[i] + "</size>"), Ui.TabButton, GUILayout.Height(42), GUILayout.MinWidth(90));
                if (Event.current.type == EventType.Repaint && activeStep == i)
                {
                    Rect r = GUILayoutUtility.GetLastRect();
                    EditorGUI.DrawRect(new Rect(r.x + 2, r.yMax - 3, r.width - 4, 3), Ui.Accent);
                }
                if (on && activeStep != i) { activeStep = i; mainScroll = new Vector2(0f, 0f); GUI.FocusControl(null); }
            }
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.EndVertical();
        }

        // ---------- look (IMGUI styles; built lazily because EditorStyles is not ready in static constructors) ----------
        static class Ui
        {
            public const float RowHeight = 24f;
            public static readonly Color Accent = new Color(.49f, .42f, 1f, 1f);
            public static readonly Color AccentSoft = new Color(.49f, .42f, 1f, .32f);
            public static readonly Color Stripe = new Color(1f, 1f, 1f, .035f);
            public static GUIStyle TrackRow, TrackRowSelected, RowTag, RowPlaying;
            public static GUIStyle Header, Title, Muted, TabButton, Card, CardTitle, Note, Inset, Pill, Center,
                RowIndex, RowText, RowTextSelected, RowTime, RowLabel, LineText, StatusOk, StatusIdle, Changed, PropLabel, PropValue;
            static bool ready;

            static GUIStyle Colored(GUIStyle baseStyle, Color color)
            {
                var st = new GUIStyle(baseStyle);
                st.normal.textColor = color;
                return st;
            }

            public static void Ensure()
            {
                if (ready && Card != null) return;
                bool dark = EditorGUIUtility.isProSkin;
                Color text = dark ? new Color(.88f, .89f, .95f) : new Color(.12f, .12f, .16f);
                Color muted = dark ? new Color(.62f, .64f, .74f) : new Color(.38f, .38f, .45f);
                Header = new GUIStyle(EditorStyles.helpBox) { padding = new RectOffset(10, 10, 8, 8), margin = new RectOffset(4, 4, 4, 2) };
                Title = Colored(new GUIStyle(EditorStyles.boldLabel) { fontSize = 15 }, text);
                Muted = Colored(EditorStyles.miniLabel, muted);
                TabButton = new GUIStyle("Button") { richText = true, fontSize = 12, alignment = TextAnchor.MiddleCenter, wordWrap = false };
                Card = new GUIStyle(EditorStyles.helpBox) { padding = new RectOffset(12, 12, 10, 12), margin = new RectOffset(4, 4, 4, 4) };
                CardTitle = Colored(new GUIStyle(EditorStyles.boldLabel) { fontSize = 13 }, text);
                Note = Colored(new GUIStyle(EditorStyles.wordWrappedMiniLabel), muted);
                Inset = new GUIStyle(EditorStyles.helpBox) { padding = new RectOffset(10, 10, 8, 8), margin = new RectOffset(0, 0, 2, 2) };
                Pill = new GUIStyle("Button") { fontSize = 11, alignment = TextAnchor.MiddleCenter };
                Center = Colored(new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleCenter }, muted);
                RowIndex = Colored(new GUIStyle(EditorStyles.label) { alignment = TextAnchor.MiddleLeft }, muted);
                RowText = Colored(new GUIStyle(EditorStyles.label) { alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Clip }, text);
                RowTextSelected = Colored(new GUIStyle(EditorStyles.boldLabel) { alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Clip }, dark ? Color.white : Color.black);
                RowTime = Colored(new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleRight }, muted);
                RowLabel = Colored(new GUIStyle(EditorStyles.boldLabel) { alignment = TextAnchor.MiddleLeft }, text);
                LineText = Colored(new GUIStyle(EditorStyles.boldLabel) { fontSize = 18, wordWrap = true }, text);
                StatusOk = Colored(EditorStyles.miniLabel, new Color(.35f, .85f, .5f));
                StatusIdle = Colored(EditorStyles.miniLabel, muted);
                Changed = Colored(EditorStyles.miniBoldLabel, Accent);
                PropLabel = Colored(EditorStyles.label, muted);
                PropValue = Colored(new GUIStyle(EditorStyles.label) { wordWrap = true }, text);
                TrackRow = Colored(new GUIStyle(EditorStyles.label) { alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Clip }, text);
                TrackRowSelected = Colored(new GUIStyle(EditorStyles.boldLabel) { alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Clip }, dark ? Color.white : Color.black);
                RowTag = new GUIStyle(EditorStyles.miniBoldLabel) { alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Clip };
                RowPlaying = Colored(new GUIStyle(EditorStyles.boldLabel) { alignment = TextAnchor.MiddleLeft }, new Color(.45f, .95f, .6f));
                ready = true;
            }
        }

        // ---------- small layout helpers (IMGUI only) ----------
        static void BeginCard(string title, string note = null)
        {
            EditorGUILayout.BeginVertical(Ui.Card);
            GUILayout.Label(title, Ui.CardTitle);
            if (!string.IsNullOrEmpty(note)) GUILayout.Label(note, Ui.Note);
            GUILayout.Space(4);
        }
        static void EndCard() { EditorGUILayout.EndVertical(); GUILayout.Space(4); }

        static void Prop(string label, string value)
        {
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label(label, Ui.PropLabel, GUILayout.Width(150));
            GUILayout.Label(value, Ui.PropValue);
            EditorGUILayout.EndHorizontal();
        }

        // ---------- 素材 ----------
        // 素材: 曲・音源 / トラック管理 / 歌詞・タイミング (see LyricShowWindow.Lyrics.cs).
        void DrawMaterialPage()
        {
            materialTab = GUILayout.Toolbar(Mathf.Clamp(materialTab, 0, MaterialTabs.Length - 1), MaterialTabs, GUILayout.Height(26));
            GUILayout.Space(4);
            if (materialTab == 0) { DrawTargets(); DrawSharedTransportCard(); DrawWishes(); }
            else if (materialTab == 1) DrawTrackManagement();
            else DrawLyricTiming();
        }

        void DrawTargets()
        {
            BeginCard("曲・歌詞トラック", "新曲はLyricPerformanceだけで開始できます。既存の設定アセットは「詳細」タブで指定できます。");
            EditorGUILayout.BeginHorizontal();
            EditorGUI.BeginChangeCheck();
            var chosen = (LyricPerformance)EditorGUILayout.ObjectField("LyricPerformance（曲・トラック）", performance, typeof(LyricPerformance), false);
            if (EditorGUI.EndChangeCheck() && chosen != performance) SetPerformance(chosen);
            if (GUILayout.Button(new GUIContent("新規", "新しいLyricPerformance（曲）を作成します。トラックは「トラック管理」で追加します"), GUILayout.Width(48))) Guard(CreatePerformance);
            EditorGUILayout.EndHorizontal();

            if (!performance) { EndCard(); return; }
            GUILayout.Space(4);
            GUILayout.Label("適用対象のトラック（チェックしたものだけが変更されます）", EditorStyles.miniBoldLabel);
            for (int i = 0; i < performance.tracks.Count; i++)
            {
                var t = performance.tracks[i];
                if (t == null || !t.song) continue;
                EditorGUILayout.BeginVertical(Ui.Inset);
                bool on = !excluded.Contains(i);
                string label = "トラック" + i + " " + TrackTitle(t) + " — " + t.song.name + "（" + t.song.lines.Count + "行 / 時刻オフセット " + t.timeOffset.ToString("0.###") + "秒）" + (t.enabled ? "" : "  ※無効トラック");
                EditorGUI.BeginChangeCheck();
                bool now = EditorGUILayout.ToggleLeft(label, on);
                if (EditorGUI.EndChangeCheck())
                {
                    if (now) excluded.Remove(i); else if (!excluded.Contains(i)) excluded.Add(i);
                    InvalidateKeepingCurrentPreview();
                }
                // Same field the lyric editor edits (LyricSong.music), so both windows always agree.
                EditorGUI.BeginChangeCheck();
                var clip = (AudioClip)EditorGUILayout.ObjectField("音源（AudioClip）", t.song.music, typeof(AudioClip), false);
                if (EditorGUI.EndChangeCheck())
                {
                    Undo.RecordObject(t.song, "Change song AudioClip");
                    t.song.music = clip;
                    EditorUtility.SetDirty(t.song);
                    AssetDatabase.SaveAssetIfDirty(t.song);
                    StopVisualAudio();
                    if (visualClock.IsPlaying) StartVisualAudio();
                }
                if (!t.song.music) EditorGUILayout.LabelField("音源が未設定です（この曲は無音）", EditorStyles.miniLabel);
                EditorGUILayout.EndVertical();
            }
            EndCard();
        }

        void SetPerformance(LyricPerformance chosen)
        {
            SaveDraft(); // Save the OLD song before changing the reference or clearing its JSON.
            ResetDefaultFusion();
            performance = chosen;
            typography = null; visual = null; fusion = null; spatial = null;
            ResetProductionInputs();
            if (performance) RestoreDraftFrom(ReadDraft(PerformanceDraftKey(performance)), performance);
            LoadExistingSettings();
            SaveDraft();
        }

        void CreatePerformance()
        {
            string path = EditorUtility.SaveFilePanelInProject("新しい曲（LyricPerformance）", "MyPerformance", "asset", "保存先を選んでください");
            if (string.IsNullOrEmpty(path)) return;
            var created = CreateInstance<LyricPerformance>();
            AssetDatabase.CreateAsset(created, path);
            AssetDatabase.SaveAssets();
            SetPerformance(created);
            materialTab = 1;
            Say("新しい曲を作成しました。「トラック管理」で歌詞トラックを追加してください。", MessageType.Info);
        }

        // Existing assets (advanced). Shown on the 詳細 page.
        void DrawAdvancedTargets()
        {
            BeginCard("既存の設定アセット（高度な設定）", "既存アセットを使う場合のみ指定します。未指定なら、このLyricPerformance用に生成されたアセットを自動で使います。");
            EditorGUI.BeginChangeCheck();
            typography = (LyricTypographySettings)EditorGUILayout.ObjectField("Typography設定（配置）", typography, typeof(LyricTypographySettings), false);
            visual = (LyricVisualSettings)EditorGUILayout.ObjectField("Visual設定（発光・HDR）", visual, typeof(LyricVisualSettings), false);
            fusion = (LyricParticleFusionSettings)EditorGUILayout.ObjectField("Particle Fusion設定（粒子）", fusion, typeof(LyricParticleFusionSettings), false);
            spatial = (LyricSpatialFxSettings)EditorGUILayout.ObjectField("Spatial FX設定", spatial, typeof(LyricSpatialFxSettings), false);
            if (EditorGUI.EndChangeCheck()) Invalidate();
            EndCard();
        }

        void DrawAiPage()
        {
            DrawScopeCard();
            DrawPrompt();
            DrawAnswer();
            DrawResult();
        }

        void DrawPrompt()
        {
            BeginCard("① AIへのプロンプト", "「素材」タブの曲・トラック・演出の希望からプロンプトを作ります。");
            GUILayout.Label(PromptInputsSummary(), Ui.Muted);
            using (new EditorGUI.DisabledScope(!performance))
                if (GUILayout.Button("プロンプトを生成", GUILayout.Height(26))) Guard(GeneratePrompt);
            if (promptResult != null)
            {
                foreach (string e in promptResult.Errors) EditorGUILayout.HelpBox(e, MessageType.Error);
                foreach (string w in promptResult.Warnings) EditorGUILayout.HelpBox(w, MessageType.Warning);
            }
            if (prompt != null)
            {
                if (promptResult == null) EditorGUILayout.HelpBox("前回の生成プロンプトです。歌詞・設定に変更があれば再生成してください。", MessageType.Warning);
                if (GUILayout.Button("プロンプトをコピー（" + prompt.Length + " 文字）", GUILayout.Height(24)))
                {
                    EditorGUIUtility.systemCopyBuffer = prompt;
                    Say("プロンプトをクリップボードにコピーしました。AIに貼り付け、返ってきたJSONを下の欄に貼り付けてください。", MessageType.Info);
                }
                GUILayout.Label("音声を扱えるAIなら、音源ファイルも一緒に添付すると効果的です（聴けるかはAI次第。添付しなくてもUnityの簡易解析で構成を考えられます）。", Ui.Note);
                foldPrompt = EditorGUILayout.Foldout(foldPrompt, "プロンプト本文を表示", true);
                if (foldPrompt)
                {
                    promptScroll = EditorGUILayout.BeginScrollView(promptScroll, GUILayout.Height(110));
                    EditorGUILayout.SelectableLabel(prompt, EditorStyles.textArea, GUILayout.Height(Mathf.Min(8000, 15 * (prompt.Split('\n').Length + 1))));
                    EditorGUILayout.EndScrollView();
                }
            }
            EndCard();
        }

        void GeneratePrompt()
        {
            var request = new MoodPromptRequest { Title = title, Artist = artist, GenreHint = genre, Impression = impression, Wishes = wishes, Avoid = avoid, UserBpm = bpm, AudioWillBeAttached = audioAttached,
                Flow = flow, Recipes = SelectedRecipeGuidance(), MusicSummary = PromptMusicSummary() };
            promptResult = LyricShowPrompt.Build(Targets(), request);
            prompt = promptResult.Ok ? promptResult.Text : null;
            SaveDraft();
        }

        void DrawAnswer()
        {
            BeginCard("② AIの回答（show/1 JSON）", "AIの回答を貼り付けて検証します。JSONは自動適用されません。");
            EditorGUILayout.BeginHorizontal();
            foldAnswer = EditorGUILayout.Foldout(foldAnswer, string.IsNullOrWhiteSpace(json) ? "回答の入力欄" : "回答の入力欄（" + json.Length + " 文字）", true);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("ファイルを読み込み…", GUILayout.Width(150))) Guard(LoadFile);
            EditorGUILayout.EndHorizontal();
            if (foldAnswer)
            {
                answerScroll = EditorGUILayout.BeginScrollView(answerScroll, GUILayout.MinHeight(100), GUILayout.MaxHeight(180));
                string edited = EditorGUILayout.TextArea(json, GUILayout.ExpandHeight(true));
                EditorGUILayout.EndScrollView();
                if (edited != json) { json = edited; stale = plan != null; }
            }
            useMood = EditorGUILayout.ToggleLeft("回答に mood（曲・歌詞の分析）が含まれる場合、その演出方針も適用する（先に適用し、明示された値で上書き）", useMood);
            using (new EditorGUI.DisabledScope(!performance || string.IsNullOrWhiteSpace(json)))
                if (GUILayout.Button("検証して差分をプレビュー", GUILayout.Height(28))) Guard(Validate);
            EndCard();
        }

        void LoadFile()
        {
            string path = EditorUtility.OpenFilePanel("統合演出JSONを選択", "", "json,txt");
            if (string.IsNullOrEmpty(path)) return;
            if (new FileInfo(path).Length > LyricJsonReader.MaxLength) { Say("ファイルが大きすぎます（上限 2MB）。", MessageType.Error); return; }
            json = File.ReadAllText(path, Encoding.UTF8);
            Invalidate();
            SaveDraft(); // File selection may not set GUI.changed; persist the new answer now.
            Say("読み込みました: " + path + "\n「検証して差分をプレビュー」を押してください。", MessageType.Info);
            GUI.FocusControl(null);
        }

        void Validate()
        {
            InvalidateKeepingCurrentPreview();
            parsed = LyricShowSchema.Parse(LyricDirectionPrompt.ExtractJson(json));
            if (!parsed.Ok) { Say("JSONの形式・値に問題があります。何も適用されません。", MessageType.Error); return; }
            plan = LyricShowCompose.Plan(Targets(), parsed.Doc, useMood, InputKey());
            preview = plan.Errors.Count == 0 ? LyricShowPreview.Build(plan, Targets()) : null;
            checkedKey = InputKey();
            if (plan.Errors.Count > 0) Say("歌詞・トラック・値の検証でエラーがあります。何も適用されません。", MessageType.Error);
            else if (plan.Changes.Count == 0) Say("現在の設定との差はありません。", MessageType.Info);
            else Say("検証に成功しました。「演出の流れ」と「差分」を確認して適用してください。", MessageType.Info);
        }

        // ---------- read-only motion preview ----------
        void VisualTick()
        {
            FlushStyleSave();
            if (fbxPackageRequest != null) { PollFbxPackage(); Repaint(); }
            WatchSongEdits();
            if (!visualClock.IsPlaying) return;
            // The music decodes asynchronously: hold the motion clock until the sound is ready so both start together.
            if (visualOwnsAudio && AudioPreview.IsLoading)
            {
                visualClock.Seek(visualClock.Time, EditorApplication.timeSinceStartup);
                LyricShowPreviewWindow.RepaintOpen();
                return;
            }
            if (!visualClock.Tick(EditorApplication.timeSinceStartup)) StopVisualAudio();
            LyricShowPreviewWindow.RepaintOpen();
            // The picture is in the preview window; here only the line list follows playback (about 20 redraws per second).
            double now = EditorApplication.timeSinceStartup;
            if ((activeStep == PageFinish || activeStep == PageMaterial) && now >= nextListRepaint) { nextListRepaint = now + .05; Repaint(); }
        }

        // Edits made elsewhere (AI Director apply, lyric editor, Inspector) mark the real LyricSong dirty: refresh the
        // current-direction preview in place, keeping the play position. AI proposals are handled by the stale check instead.
        readonly Dictionary<LyricSong, int> visualDirty = new Dictionary<LyricSong, int>();
        double visualWatchAt;
        bool visualRetryCurrent;   // the current-direction preview was requested but could not be built yet
        void WatchSongEdits()
        {
            if (!((visualPrepared && !visualProposed) || visualRetryCurrent)) return;
            double now = EditorApplication.timeSinceStartup;
            if (now < visualWatchAt) return;
            visualWatchAt = now + .25;
            foreach (var kv in visualDirty)
                if (kv.Key && EditorUtility.GetDirtyCount(kv.Key) != kv.Value)
                {
                    RestoreCurrentVisual(visualClock.Time, visualClock.IsPlaying);
                    Repaint();
                    return;
                }
        }

        // Track settings the preview copies at build time (song edits are rebuilt by WatchSongEdits). Compared only while drawing the
        // transport, never saved and never recorded in Undo: a mismatch only shows "press 更新".
        string visualBuiltFrom;
        string VisualSignature()
        {
            if (!performance) return "";
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < performance.tracks.Count; i++)
            {
                var t = performance.tracks[i];
                if (t == null) { sb.Append("-|"); continue; }
                sb.Append(t.song ? t.song.GetInstanceID() : 0).Append(',').Append(t.enabled).Append(',').Append(t.previewVisible).Append(',').Append(excluded.Contains(i))
                  .Append(',').Append(t.timeOffset).Append(',').Append(t.positionOffset).Append(',').Append(t.scale).Append('|');
            }
            return sb.ToString();
        }
        bool CurrentVisualOutdated()
        {
            if (!visualPrepared || visualProposed) return false;
            if (VisualSignature() != visualBuiltFrom) return true;
            if (visualUseGpu && ((typography ? EditorUtility.GetDirtyCount(typography) : 0) != visualTypographyDirty
                || (visual ? EditorUtility.GetDirtyCount(visual) : 0) != visualVisualDirty)) return true;
            foreach (var kv in visualDirty) if (kv.Key && EditorUtility.GetDirtyCount(kv.Key) != kv.Value) return true;
            return false;
        }

        // A changed JSON / mood selection invalidates the temporary AI proposal immediately (on every page and in the detached window).
        internal void ReleaseStaleProposal()
        {
            if (visualPrepared && visualProposed && (stale || checkedKey != InputKey())) ReleaseVisual();
        }

        void StopVisualAudio()
        {
            if (visualOwnsAudio) AudioPreview.Stop();
            visualOwnsAudio = false;
        }

        // keepPlayback: only the rigs / clones are released (in-place rebuild); the clock and the music go on.
        void ReleaseVisual(bool keepPlayback = false)
        {
            if (!keepPlayback)
            {
                visualClock.Stop();
                StopVisualAudio();
                visualRetryCurrent = false;
            }
            visualSession.Dispose();
            if (visualGpu != null) visualGpu.Dispose();
            visualGpu = null; visualGpuError = null; visualTypography = null; visualVisual = null;
            foreach (var song in visualClones) if (song) DestroyImmediate(song);
            visualClones.Clear(); visualOrigins.Clear(); visualDirty.Clear();
            if (visualPerformance) DestroyImmediate(visualPerformance);
            visualPerformance = null;
            visualPrepared = false;
            visualProposed = false;
            visualError = null;
            visualProfileIssue = null;
            LyricShowPreviewWindow.RepaintOpen();
        }

        // The track whose music is played with the preview (the Original track first); null = no AudioClip is set.
        LyricTrack VisualMusicTrack()
        {
            // Without preview rigs the real tracks give the music (same rule), so the 素材 page can listen and seek too.
            if (!visualPerformance)
            {
                if (!performance) return null;
                return performance.tracks
                    .Where((t, i) => t != null && t.Visible && t.song && t.song.music && !excluded.Contains(i))
                    .OrderBy(t => t.role == LyricTrackRole.Original ? 0 : 1).FirstOrDefault();
            }
            return visualPerformance.tracks
                .Where(t => t != null && t.Visible && t.song && MusicOf(t.song))
                .OrderBy(t => t.role == LyricTrackRole.Original ? 0 : 1).FirstOrDefault();
        }

        AudioClip MusicOf(LyricSong clone)
        {
            LyricSong origin;
            return visualOrigins.TryGetValue(clone, out origin) && origin ? origin.music : clone.music;
        }

        void StartVisualAudio()
        {
            StopVisualAudio();
            var track = VisualMusicTrack();
            if (track == null) return;
            float songTime = track.SongTime(visualClock.Time);
            var music = MusicOf(track.song);
            if (songTime >= music.length) return;   // past the end of the music: stay silent
            AudioPreview.Play(music, Mathf.Max(0, songTime));
            visualOwnsAudio = true;
        }

        // Volume (0-100%) and mute are shared with the lyric editor's preview; they are remembered by the editor.
        internal void DrawVisualAudio()
        {
            var track = VisualMusicTrack();
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label("音量", GUILayout.Width(32));
            float level = GUILayout.HorizontalSlider(AudioPreview.Volume, 0f, 1f);
            if (!Mathf.Approximately(level, AudioPreview.Volume)) AudioPreview.Volume = level;
            GUILayout.Label(Mathf.RoundToInt(AudioPreview.Volume * 100f) + "%", GUILayout.Width(40));
            bool muted = GUILayout.Toggle(AudioPreview.Muted, AudioPreview.Muted ? "ミュート中" : "ミュート", "Button", GUILayout.Width(80));
            if (muted != AudioPreview.Muted) AudioPreview.Muted = muted;
            EditorGUILayout.EndHorizontal();
            if (track == null)
                EditorGUILayout.HelpBox("音源（AudioClip）が未設定のため、プレビューは無音です。「素材 → 曲・音源」で曲の「音源」を設定すると、再生・停止・シークに合わせて音楽が鳴ります。", MessageType.Info);
            else if (visualOwnsAudio && !string.IsNullOrEmpty(AudioPreview.Error))
                EditorGUILayout.HelpBox(AudioPreview.Error, MessageType.Warning);
            else
                EditorGUILayout.LabelField((AudioPreview.IsLoading ? "音声を準備中… " : "音源: ") + MusicOf(track.song).name
                    + (AudioPreview.Muted ? "（ミュート中）" : ""), EditorStyles.miniLabel);
        }

        void RebuildVisual(bool proposed, bool keepPlayback = false)
        {
            ReleaseVisual(keepPlayback);
            if (!performance) { visualError = "LyricPerformanceを選択してください。"; return; }
            if (proposed)
            {
                CheckStale();
                if (plan == null || plan.Show == null || plan.Errors.Count > 0 || stale || checkedKey != InputKey())
                {
                    visualError = "先にAI回答JSONを検証してください。変更後は再検証が必要です。";
                    return;
                }
            }
            try
            {
                visualPerformance = CreateInstance<LyricPerformance>();
                visualPerformance.hideFlags = HideFlags.HideAndDontSave;
                for (int i = 0; i < performance.tracks.Count; i++)
                {
                    var t = performance.tracks[i];
                    if (t == null || !t.enabled || !t.song || excluded.Contains(i))
                    {
                        // placeholder: never drawn, never read (no song), keeps the track index of the real performance
                        visualPerformance.tracks.Add(new LyricTrack { name = t == null ? "" : t.name, enabled = false });
                        continue;
                    }
                    var song = UnityEngine.Object.Instantiate(t.song);
                    song.hideFlags = HideFlags.HideAndDontSave;
                    visualClones.Add(song); visualOrigins[song] = t.song;
                    if (proposed)
                    {
                        DirectionDoc direction;
                        if (plan.Show.MergedDirections.TryGetValue(t.song, out direction))
                        {
                            var applied = LyricDirectionPlanner.ApplyChecked(song, direction, null);
                            if (applied.Errors.Count > 0)
                                throw new InvalidOperationException(string.Join(" / ", applied.Errors.ToArray()));
                        }
                    }
                    visualPerformance.tracks.Add(new LyricTrack
                    {
                        song = song, name = t.name, language = t.language, role = t.role,
                        enabled = t.enabled, previewVisible = t.previewVisible,
                        timeOffset = t.timeOffset, positionOffset = t.positionOffset, scale = t.scale
                    });
                }
                if (!visualPerformance.tracks.Any(x => x.enabled))
                    throw new InvalidOperationException("表示対象トラックがありません。");
                visualSession.Rebuild(visualPerformance);
                if (visualSession.Errors.Count > 0)
                    throw new InvalidOperationException(string.Join(" / ", visualSession.Errors.ToArray()));
                if (!visualSession.HasRigs)
                    throw new InvalidOperationException("歌詞のプレビューを作成できませんでした。");
                visualClock.Duration = visualPerformance.Duration;
                foreach (var origin in visualOrigins.Values) if (origin) visualDirty[origin] = EditorUtility.GetDirtyCount(origin);
                visualBuiltFrom = VisualSignature();
                visualTypography = proposed && plan.Show.Typography ? plan.Show.Typography : typography;
                visualVisual = proposed && plan.Show.Visual ? plan.Show.Visual : visual;
                visualTypographyDirty = typography ? EditorUtility.GetDirtyCount(typography) : 0;
                visualVisualDirty = visual ? EditorUtility.GetDirtyCount(visual) : 0;
                visualPrepared = true;
                visualRetryCurrent = false;
                visualProposed = proposed;
            }
            catch (Exception ex)
            {
                string error = ex.GetBaseException().Message;
                ReleaseVisual(keepPlayback);
                visualError = error;
                if (!proposed && performance)
                {
                    // Watch the real songs so the preview is rebuilt as soon as the lyrics are valid again.
                    visualRetryCurrent = true;
                    foreach (var t in performance.tracks) if (t != null && t.song) visualDirty[t.song] = EditorUtility.GetDirtyCount(t.song);
                }
            }
        }

        // 手動仕上げ: line list (left) + selected line panel with sub tabs (right). Editing only: the picture is in LyricShowPreviewWindow.
        void DrawFinishing()
        {
            LyricTrack track; LyricLine line;
            if (!performance)
            {
                BeginCard("手動仕上げ");
                GUILayout.Label("「素材」タブでLyricPerformanceを選択してください。", Ui.Note);
                EndCard();
                return;
            }
            int oldTrack = tuneTrack, oldLine = tuneLine;
            bool has = SelectedTuneLine(out track, out line);
            if (has) DrawFinishTimeline();
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.BeginVertical(Ui.Card, GUILayout.Width(Mathf.Clamp(position.width * .34f, 230f, 340f)));
            DrawLineList();
            EditorGUILayout.EndVertical();
            EditorGUILayout.BeginVertical(Ui.Card, GUILayout.ExpandWidth(true));
            if (has && SelectedTuneLine(out track, out line)) DrawLinePanel(track, line);
            else GUILayout.Label("調整できる歌詞トラックがありません（有効・対象のトラックに歌詞行が必要です）。", Ui.Note);
            EditorGUILayout.EndVertical();
            EditorGUILayout.EndHorizontal();
            if (oldTrack != tuneTrack || oldLine != tuneLine) LyricShowPreviewWindow.RepaintOpen();
        }

        struct ListRow { public int Track, Line; public float Start, End; }

        static readonly Color[] TrackPalette =
        {
            new Color(.49f, .42f, 1f), new Color(.25f, .78f, .95f), new Color(1f, .55f, .75f), new Color(.45f, .9f, .55f),
            new Color(1f, .78f, .3f), new Color(.95f, .45f, .35f), new Color(.65f, .55f, .95f), new Color(.4f, .95f, .85f)
        };

        Color TrackColor(int trackIndex)
        {
            var t = performance && trackIndex >= 0 && trackIndex < performance.tracks.Count ? performance.tracks[trackIndex] : null;
            if (t != null && t.listColor.a > 0f) return new Color(t.listColor.r, t.listColor.g, t.listColor.b, 1f);
            return TrackPalette[Mathf.Abs(trackIndex) % TrackPalette.Length];
        }

        // "Vocal A（歌い手: A / ja）": singer / part and language are shown separately, so two tracks with the same language stay distinct.
        static string TrackTitle(LyricTrack t)
        {
            string singer = (t.singer ?? "").Trim(), lang = (t.language ?? "").Trim();
            string sub = singer.Length > 0 && lang.Length > 0 ? singer + " / " + lang : singer.Length > 0 ? singer : lang;
            return t.DisplayLabel + (sub.Length > 0 ? "（" + sub + "）" : "");
        }

        static string ShortClock(float seconds)
        {
            float a = Mathf.Abs(seconds);
            int m = (int)(a / 60f);
            return (seconds < 0 ? "-" : "") + m + ":" + (a - m * 60).ToString("00.00", System.Globalization.CultureInfo.InvariantCulture);
        }

        // Edit selection (what the right panel edits). Playback never calls this.
        void SelectLine(int track, int index, bool scroll)
        {
            if (track == tuneTrack && index == tuneLine) return;
            tuneTrack = track; tuneLine = index;
            GUI.FocusControl(null);
            if (scroll)
            {
                int row = listRows.FindIndex(r => r.Track == track && r.Line == index);
                if (row >= 0) followTarget = Mathf.Max(0f, row * Ui.RowHeight - listViewHeight * .35f);
            }
            Repaint();
        }

        // Performance time of the preview clock; only meaningful while a preview is prepared.
        bool PlaybackTime(out float time)
        {
            time = visualClock.Time;
            return performance;
        }

        void BuildListRows(List<int> tracks, string filter)
        {
            listRows.Clear();
            foreach (int ti in tracks)
            {
                var t = performance.tracks[ti];
                if (t.listHidden) continue;
                for (int li = 0; li < t.song.lines.Count; li++)
                {
                    var l = t.song.lines[li];
                    if (filter.Length > 0 && (l.text ?? "").IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    // Lyric start / end of the song, placed on the shared performance timeline.
                    listRows.Add(new ListRow { Track = ti, Line = li, Start = l.start + t.timeOffset, End = l.end + t.timeOffset });
                }
            }
            listRows.Sort((x, y) => x.Start != y.Start ? x.Start.CompareTo(y.Start) : x.Track != y.Track ? x.Track.CompareTo(y.Track) : x.Line.CompareTo(y.Line));
        }

        void DrawTrackSettings(List<int> tracks)
        {
            EditorGUILayout.BeginHorizontal();
            foldTrackSettings = EditorGUILayout.Foldout(foldTrackSettings, "歌詞トラック（" + tracks.Count + "）", true);
            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();
            if (!foldTrackSettings) return;
            foreach (int ti in tracks)
            {
                var t = performance.tracks[ti];
                EditorGUILayout.BeginHorizontal();
                Rect sw = GUILayoutUtility.GetRect(6f, 20f, GUILayout.Width(6), GUILayout.Height(20));
                if (Event.current.type == EventType.Repaint) EditorGUI.DrawRect(sw, TrackColor(ti));
                bool shown = GUILayout.Toggle(!t.listHidden, new GUIContent("", "一覧に表示（映像・出力には影響しません）"), GUILayout.Width(16));
                if (shown == t.listHidden) EditTrack(t, "Toggle lyric track in list", () => t.listHidden = !shown);
                bool editing = editTrackSettings == ti;
                bool selected = tuneTrack == ti;
                if (GUILayout.Button(new GUIContent((selected ? "✎ " : "") + TrackTitle(t), "トラック" + ti + "「" + t.name + "」 " + t.song.name + "（" + t.song.lines.Count + "行）"), selected ? Ui.TrackRowSelected : Ui.TrackRow, GUILayout.Height(20)))
                {
                    if (!selected) { tuneTrack = ti; tuneLine = 0; GUI.FocusControl(null); }
                }
                if (GUILayout.Button(new GUIContent(editing ? "閉じる" : "設定", "表示名・歌い手・色"), GUILayout.Width(48), GUILayout.Height(20)))
                { editTrackSettings = editing ? -1 : ti; GUI.FocusControl(null); }
                EditorGUILayout.EndHorizontal();
                if (editing) DrawTrackEditor(ti, t, false);
            }
        }

        // Display name, singer / part and colour live on the LyricTrack (display-only fields): export names, track numbers,
        // language and lyric timing are not touched. Saved with the LyricPerformance asset (Undo可).
        void DrawTrackEditor(int ti, LyricTrack t, bool withLanguage)
        {
            EditorGUILayout.BeginVertical(Ui.Inset);
            if (withLanguage)
            {
                // Language is NOT display-only: it names the exported object (e.g. Original_EN) and is part of the AI input.
                string lang = EditorGUILayout.DelayedTextField(new GUIContent("言語", "例: ja / en / ko / zh。出力オブジェクト名（Original_EN など）とAIへの入力に使われます"), t.language ?? "");
                if (lang != (t.language ?? "")) EditTrack(t, "Change lyric track language", () => t.language = lang.Trim());
            }
            string label = EditorGUILayout.DelayedTextField("表示名", t.displayName ?? "");
            if (label != (t.displayName ?? "")) EditTrack(t, "Rename lyric track (display)", () => t.displayName = label);
            string singer = EditorGUILayout.DelayedTextField("歌い手・パート", t.singer ?? "");
            if (singer != (t.singer ?? "")) EditTrack(t, "Change lyric track singer", () => t.singer = singer);
            EditorGUILayout.BeginHorizontal();
            Color shownColor = TrackColor(ti);
            Color picked = EditorGUILayout.ColorField("色", shownColor);
            if (picked != shownColor) EditTrack(t, "Change lyric track colour", () => t.listColor = new Color(picked.r, picked.g, picked.b, 1f));
            using (new EditorGUI.DisabledScope(t.listColor.a <= 0f))
                if (GUILayout.Button("自動", GUILayout.Width(44))) EditTrack(t, "Reset lyric track colour", () => t.listColor = new Color(0f, 0f, 0f, 0f));
            EditorGUILayout.EndHorizontal();
            GUILayout.Label("トラック番号 " + ti + " / トラック名（出力名）「" + t.name + "」 / 言語 " + (string.IsNullOrEmpty(t.language) ? "未設定" : t.language)
                + "\n表示名・歌い手・色は一覧の表示だけに使い、出力名・歌詞タイミングは変更しません。"
                + (withLanguage ? "言語を変えると出力オブジェクト名が変わり、AI回答は再検証が必要になります。" : ""), Ui.Note);
            EditorGUILayout.EndVertical();
        }

        void EditTrack(LyricTrack t, string undoName, Action change)
        {
            Undo.RecordObject(performance, undoName);
            change();
            EditorUtility.SetDirty(performance);   // saved with the project; no forced save, so the AI validation stays valid
            RepaintBoth();   // the detached preview shows its "not reflected" notice right away
        }

        void DrawLineList()
        {
            GUILayout.Label("歌詞・行の選択", Ui.CardTitle);
            var tracks = TunableTracks();
            if (tracks.Count == 0) { GUILayout.Label("歌詞行のあるトラックがありません。", Ui.Note); return; }
            DrawTrackSettings(tracks);
            GUILayout.Space(4);
            EditorGUILayout.BeginHorizontal();
            lineFilter = EditorGUILayout.TextField(lineFilter ?? "", GUILayout.MinWidth(60));
            followPlayback = GUILayout.Toggle(followPlayback, new GUIContent("再生に追従", "独立プレビューの再生位置に合わせて一覧をスクロールします（編集中の行は変わりません）"), Ui.Pill, GUILayout.Width(84), GUILayout.Height(18));
            EditorGUILayout.EndHorizontal();
            var song = performance.tracks[tuneTrack].song;
            BuildListRows(tracks, (lineFilter ?? "").Trim());
            var lockedKeys = LockedKeys();
            DrawLockBar(lockedKeys);

            float now; bool hasTime = PlaybackTime(out now);
            bool multi = tracks.Count(ti => !performance.tracks[ti].listHidden) > 1;
            UpdateFollow(hasTime, now);

            var e = Event.current;
            // The user scrolling / dragging the list pauses following for a moment so it never fights the hand.
            // (Checked against last frame's rect: the scroll view itself consumes the wheel event.)
            if ((e.type == EventType.ScrollWheel || e.type == EventType.MouseDrag || e.type == EventType.MouseDown) && listViewRect.Contains(e.mousePosition))
            { listTouchedAt = EditorApplication.timeSinceStartup; followTarget = -1f; }
            lineListScroll = EditorGUILayout.BeginScrollView(lineListScroll, GUILayout.MinHeight(240), GUILayout.MaxHeight(Mathf.Max(240f, position.height - (foldFinishTimeline ? 620f : 340f))));
            if (listRows.Count == 0) GUILayout.Label((lineFilter ?? "").Trim().Length > 0 ? "検索に一致する行がありません。" : "一覧に表示中のトラックがありません。", Ui.Note);
            for (int i = 0; i < listRows.Count; i++)
            {
                var row = listRows[i];
                var t = performance.tracks[row.Track];
                var l = t.song.lines[row.Line];
                Rect r = GUILayoutUtility.GetRect(10f, Ui.RowHeight, GUILayout.ExpandWidth(true), GUILayout.Height(Ui.RowHeight));
                bool selected = row.Track == tuneTrack && row.Line == tuneLine;
                bool playing = hasTime && now >= row.Start && now < row.End;   // several rows when parts sing together
                bool tuned = l.manualAppearShift != 0 || l.manualExitShift != 0 || LyricManualStyle.EditedCount(l) > 0;
                Color tc = TrackColor(row.Track);
                long rowKey = ShowGuard.Key(row.Track, row.Line);
                bool rowLocked = lockedKeys.Contains(rowKey);
                if (e.type == EventType.Repaint)
                {
                    if (playing) EditorGUI.DrawRect(r, new Color(tc.r, tc.g, tc.b, .2f));
                    else if (rowLocked) EditorGUI.DrawRect(r, new Color(1f, .8f, .3f, .13f));
                    else if (i % 2 == 0) EditorGUI.DrawRect(r, Ui.Stripe);
                    if (selected)
                    {
                        // Edit selection = accent frame; playback = track-colour tint. Both can be shown at once.
                        EditorGUI.DrawRect(new Rect(r.x, r.y, r.width, 2), Ui.Accent);
                        EditorGUI.DrawRect(new Rect(r.x, r.yMax - 2, r.width, 2), Ui.Accent);
                        EditorGUI.DrawRect(new Rect(r.xMax - 2, r.y, 2, r.height), Ui.Accent);
                    }
                    EditorGUI.DrawRect(new Rect(r.x, r.y, selected ? 5 : 3, r.height), selected ? Ui.Accent : tc);
                }
                GUI.Label(new Rect(r.x + 8, r.y, 30, r.height), playing ? "♪" : (row.Line + 1).ToString(), playing ? Ui.RowPlaying : Ui.RowIndex);
                float tagWidth = multi ? 52f : 0f;
                if (multi) { Ui.RowTag.normal.textColor = tc; GUI.Label(new Rect(r.x + 36, r.y, tagWidth - 4, r.height), t.DisplayLabel, Ui.RowTag); }
                GUI.Label(new Rect(r.x + 36 + tagWidth, r.y, Mathf.Max(10f, r.width - 36 - tagWidth - 86), r.height), (rowLocked ? "鍵 " : "") + (LyricManualStyle.CharacterOverrideCount(l) > 0 ? "◆ " : "") + (tuned ? "● " : "") + (l.text ?? ""), selected ? Ui.RowTextSelected : Ui.RowText);
                // Check box (lock / unlock / re-propose several rows at once). Drawn before the row click so ticking never changes the edited line.
                bool wasMarked = marked.Contains(rowKey);
                bool nowMarked = GUI.Toggle(new Rect(r.xMax - 84, r.y + 3, 18, r.height - 6), wasMarked, GUIContent.none);
                if (nowMarked != wasMarked) { if (nowMarked) marked.Add(rowKey); else marked.Remove(rowKey); listTouchedAt = EditorApplication.timeSinceStartup; }
                GUI.Label(new Rect(r.xMax - 62, r.y, 58, r.height), ShortClock(row.Start), Ui.RowTime);
                if (e.type == EventType.MouseDown && r.Contains(e.mousePosition)) { SelectLine(row.Track, row.Line, false); listTouchedAt = EditorApplication.timeSinceStartup; e.Use(); }
            }
            EditorGUILayout.EndScrollView();
            if (e.type == EventType.Repaint)
            {
                listViewRect = GUILayoutUtility.GetLastRect();
                listViewHeight = Mathf.Max(Ui.RowHeight * 3, listViewRect.height);
            }
            AnimateListScroll();

            EditorGUILayout.BeginHorizontal();
            using (new EditorGUI.DisabledScope(tuneLine <= 0))
                if (GUILayout.Button("◀ 前の行", GUILayout.Height(22))) SelectLine(tuneTrack, tuneLine - 1, true);
            GUILayout.Label((tuneLine + 1) + " / " + song.lines.Count, Ui.Center, GUILayout.Width(70), GUILayout.Height(22));
            using (new EditorGUI.DisabledScope(tuneLine >= song.lines.Count - 1))
                if (GUILayout.Button("次の行 ▶", GUILayout.Height(22))) SelectLine(tuneTrack, tuneLine + 1, true);
            EditorGUILayout.EndHorizontal();
            GUILayout.Label("枠 = 編集中の行　色付き・♪ = 再生中の行　● = 手動調整あり　◆ = 文字別設定あり　鍵 = ロック中　チェック = まとめて操作する行　前後の移動は編集中のトラック内", Ui.Note);
        }

        // Follows the preview clock: when the playing (or most recent) row leaves the visible part, aim the scroll so it sits
        // about a third from the top. Only reacts when the time actually changed (play or seek), and pauses after the user
        // touched the list. The edit selection is never changed here.
        void UpdateFollow(bool hasTime, float now)
        {
            if (!followPlayback || !hasTime || Event.current.type != EventType.Layout) return;
            if (Mathf.Abs(now - lastFollowTime) < 1e-4f) return;
            lastFollowTime = now;
            if (EditorApplication.timeSinceStartup - listTouchedAt < 2.5) return;
            int target = -1;
            for (int i = 0; i < listRows.Count; i++)
            {
                if (listRows[i].Start > now) break;
                if (now < listRows[i].End) { target = i; break; }     // first row currently sung
                target = i;                                           // otherwise the latest row that already started
            }
            if (target < 0) return;
            float top = target * Ui.RowHeight, margin = Ui.RowHeight;
            if (top < lineListScroll.y + margin || top + Ui.RowHeight > lineListScroll.y + listViewHeight - margin)
                followTarget = Mathf.Max(0f, top - listViewHeight * .35f);
        }

        void AnimateListScroll()
        {
            if (followTarget < 0f || Event.current.type != EventType.Repaint) return;
            float maxY = Mathf.Max(0f, listRows.Count * Ui.RowHeight - listViewHeight);
            float goal = Mathf.Min(followTarget, maxY);
            float next = lineListScroll.y + (goal - lineListScroll.y) * .25f;
            if (Mathf.Abs(goal - next) < .5f) { next = goal; followTarget = -1f; }
            else Repaint();
            lineListScroll.y = next;
        }

        string PreviewSummary()
        {
            if (!LyricShowPreviewWindow.IsOpen) return "独立プレビュー: 閉じています";
            if (!visualPrepared) return "独立プレビュー: 開いています（映像は未表示）";
            return visualProposed ? "独立プレビュー: AI案（仮・未適用）を表示中" : "独立プレビュー: 接続中（現在の演出を表示）";
        }

        void DrawLinePanel(LyricTrack track, LyricLine line)
        {
            var song = track.song;
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.BeginVertical();
            GUILayout.Label("手動仕上げ — " + (tuneLine + 1) + "行目　" + TrackTitle(track), Ui.Muted);
            GUILayout.Label(line.text ?? "", Ui.LineText);
            EditorGUILayout.EndVertical();
            GUILayout.FlexibleSpace();
            EditorGUILayout.BeginVertical(GUILayout.Width(220));
            if (GUILayout.Button("独立プレビューを開く", GUILayout.Height(28))) LyricShowPreviewWindow.Open();
            bool live = LyricShowPreviewWindow.IsOpen && visualPrepared && !visualProposed;
            GUILayout.Label("● " + PreviewSummary(), live ? Ui.StatusOk : Ui.StatusIdle);
            EditorGUILayout.EndVertical();
            EditorGUILayout.EndHorizontal();
            // A locked line is shown but not editable: its motion, look, particles and echo stay exactly as they are.
            bool lineLocked = IsLineLocked(tuneTrack, tuneLine);
            if (lineLocked)
            {
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.HelpBox("この行はロック中です。手動調整とAIの回答のどちらでも変更されません。", MessageType.Info);
                if (GUILayout.Button("この行の\nロックを解除", GUILayout.Width(110), GUILayout.Height(38))) { SetLocked(new[] { ShowGuard.Key(tuneTrack, tuneLine) }, false); lineLocked = false; }
                EditorGUILayout.EndHorizontal();
            }
            using (new EditorGUI.DisabledScope(lineLocked)) DrawCharacterOverrideNotice(song, line);
            GUILayout.Space(6);
            lineTab = GUILayout.Toolbar(Mathf.Clamp(lineTab, 0, LineTabs.Length - 1), LineTabs, GUILayout.Height(26));
            GUILayout.Space(6);
            EditorGUILayout.BeginVertical(Ui.Inset);
            using (new EditorGUI.DisabledScope(lineLocked))
            switch (lineTab)
            {
                case 0: DrawTimingTab(track, line); break;
                case 1: DrawMotionTab(track, line); break;
                case 2: DrawLookTab(track, line); break;
                case 3: DrawParticleTab(track, line); break;
                case 4: DrawEchoTab(); break;
                default: DrawLineDetailTab(song, line); break;
            }
            EditorGUILayout.EndVertical();
        }

        static string Name(string[] names, int i) { return i >= 0 && i < names.Length ? names[i] : "#" + i; }
        static string F(float v) { return v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture); }
        static string V(Vector3 v) { return "(" + F(v.x) + ", " + F(v.y) + ", " + F(v.z) + ")"; }

        void DrawTimingTab(LyricTrack track, LyricLine line)
        {
            var song = track.song;
            if (visualProposed)
            {
                EditorGUILayout.HelpBox("独立プレビューでAI案を仮表示中は調整できません。AI案を適用してから、独立プレビューで「現在の演出を表示」にしてください。", MessageType.Info);
                return;
            }
            // Direction timing as start + display duration. Display duration = appear → exit start (what LyricTimelineBuilder
            // evaluates for the first character: entrance included, the scatter until fully gone is shown separately).
            // Both edit the existing manual nudge only: start → same shift on appear and exit; duration → exit shift only.
            float appear = song.LineAppearTime(line), exit = song.LineExitTime(line), length = exit - appear;
            DrawDirectionRow("▶ 演出開始", appear, "登場アニメーションの開始", track, false);
            GUILayout.Space(2);
            DrawDirectionRow("⟷ 表示時間", length, "登場開始から退場開始まで", track, true);
            GUILayout.Space(2);
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label("■ 演出終了", Ui.RowLabel, GUILayout.Width(130), GUILayout.Height(20));
            GUILayout.Label(Clock(exit) + "（退場開始・自動）　完全に消える " + Clock(song.LineVanishTime(line)), Ui.Note);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button(new GUIContent("退場前から", "退場の" + TuneLeadIn + "秒前から音楽と一緒に再生"), GUILayout.Width(110), GUILayout.Height(20)))
                PlayFrom(track, exit - TuneLeadIn);
            EditorGUILayout.EndHorizontal();
            GUILayout.Space(6);
            Prop("歌唱タイミング（変更しません）", Clock(line.start) + " から " + F(LyricSong.LineDuration(line)) + " 秒（終了 " + Clock(line.end) + "）");
            bool tuned = line.manualAppearShift != 0 || line.manualExitShift != 0;
            if (tuned)
            {
                float aiAppear = appear - line.manualAppearShift, aiExit = exit - line.manualExitShift;
                Prop("AI適用時の値", "開始 " + Clock(aiAppear) + " / 表示時間 " + F(aiExit - aiAppear) + " 秒");
                Prop("手動の変更量", "開始 " + Signed(line.manualAppearShift) + " 秒 / 表示時間 " + Signed(line.manualExitShift - line.manualAppearShift) + " 秒");
            }
            else Prop("AI適用時の値", "手動調整なし");
            GUILayout.Space(8);
            EditorGUILayout.BeginHorizontal();
            using (new EditorGUI.DisabledScope(!tuned))
                if (GUILayout.Button(new GUIContent("AI適用時の値へ戻す", "この行の手動調整分だけを取り消します（Undo可）"), GUILayout.Height(26)))
                    TuneLine(song, tuneLine, 0f, 0f, true);
            if (GUILayout.Button(new GUIContent("Undo (Ctrl+Z)", "Unityの直前の操作を元に戻します"), GUILayout.Height(26))) { GUI.FocusControl(null); Undo.PerformUndo(); }
            if (GUILayout.Button(new GUIContent("Redo (Ctrl+Y)", "元に戻した操作をやり直します"), GUILayout.Height(26))) { GUI.FocusControl(null); Undo.PerformRedo(); }
            EditorGUILayout.EndHorizontal();
        }

        // One row of the direction timing: value field + ±0.05 + play. duration = false → 演出開始 (moves the whole direction),
        // true → 表示時間 (start kept). Converted to the manual nudge exactly (LyricSong.MoveLineDirection / SetLineDisplayDuration).
        void DrawDirectionRow(string label, float value, string tooltip, LyricTrack track, bool duration)
        {
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label(new GUIContent(label, tooltip), Ui.RowLabel, GUILayout.Width(130), GUILayout.Height(24));
            // Delayed: the preview is rebuilt once when Enter is pressed / focus leaves, not on every keystroke.
            float typed = EditorGUILayout.DelayedFloatField(value, GUILayout.Width(90), GUILayout.Height(22));
            GUILayout.Label("秒", GUILayout.Width(18));
            float target = value;
            if (Mathf.Abs(typed - value) > 1e-5f) target = typed;
            if (GUILayout.Button("−0.05", GUILayout.Width(56), GUILayout.Height(22))) target = value - TuneStep;
            if (GUILayout.Button("+0.05", GUILayout.Width(56), GUILayout.Height(22))) target = value + TuneStep;
            GUILayout.FlexibleSpace();
            if (!duration && GUILayout.Button(new GUIContent("少し前から再生", "独立プレビューで音楽と一緒に" + TuneLeadIn + "秒前から確認します"), GUILayout.Width(110), GUILayout.Height(22)))
                PlayFrom(track, value - TuneLeadIn);
            EditorGUILayout.EndHorizontal();
            if (target == value) return;
            var song = track.song;
            int index = tuneLine;
            if (duration) TuneLine(song, index, "Change direction display duration", () => song.SetLineDisplayDuration(index, target));
            else TuneLine(song, index, "Move direction start", () => song.MoveLineDirection(index, Mathf.Max(0f, target)));
        }

        // 2.1 Echo Typography: faint display-only copies of the selected line, stored on its typography entry (Undo; saved with the asset).
        void DrawEchoTab()
        {
            if (visualProposed)
            {
                EditorGUILayout.HelpBox("独立プレビューでAI案を仮表示中は調整できません。AI案を適用してから、独立プレビューで「現在の演出を表示」にしてください。", MessageType.Info);
                return;
            }
            if (!typography) { EditorGUILayout.HelpBox("Typography設定がありません（「詳細」で指定、またはAI案の適用で作成されます）。", MessageType.Info); return; }
            GUILayout.Label("同じ歌詞の薄いコピーを主役の奥に表示します（表示専用。歌詞・歌唱タイミング・主役の位置は変わりません）。", Ui.Note);
            EditorGUILayout.HelpBox("残像（Echo）は独立プレビューの「GPU（統合Prefabと同じ描画）」で表示されます（簡易表示では出ません）。変更後は「更新」を押してください。", MessageType.Info);
            var e = typography.Find(tuneTrack, tuneLine);
            int count = e == null || e.echoes == null ? 0 : e.echoes.Count;
            bool on = e != null && e.echoEnabled;
            bool want = EditorGUILayout.ToggleLeft("この行の残像（Echo）を表示", on);
            if (want != on)
            {
                EditEcho(want ? "Enable lyric echo" : "Disable lyric echo", x => { x.echoEnabled = want; if (want && x.echoes.Count == 0) { x.echoes.Add(LyricEchoCopy.Default(0)); x.echoes.Add(LyricEchoCopy.Default(1)); } });
                return;
            }
            for (int i = 0; i < count; i++)
            {
                var c = e.echoes[i];
                if (c == null) continue;
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                EditorGUILayout.BeginHorizontal();
                GUILayout.Label("コピー " + (i + 1), EditorStyles.boldLabel);
                GUILayout.FlexibleSpace();
                int k = i;
                if (GUILayout.Button("削除", GUILayout.Width(60))) { EditEcho("Remove lyric echo copy", x => { x.echoes.RemoveAt(k); if (x.echoes.Count == 0) x.echoEnabled = false; }); EditorGUILayout.EndHorizontal(); EditorGUILayout.EndVertical(); return; }
                EditorGUILayout.EndHorizontal();
                EditorGUI.BeginChangeCheck();
                var off = EditorGUILayout.Vector3Field(new GUIContent("位置（右・上・奥 m）", "主役の行からのずれ。観客から見て +x=右、+y=上、+z=奥"), c.offset);
                float sc = EditorGUILayout.Slider("大きさ", c.scale, LyricEchoCopy.MinScale, LyricEchoCopy.MaxScale);
                float de = EditorGUILayout.Slider(new GUIContent("遅れ（秒）", "主役の文字より遅れて現れる。退場は主役と同時"), c.delay, 0, LyricEchoCopy.MaxDelay);
                float al = EditorGUILayout.Slider(new GUIContent("透明度", "主役に対する不透明度。薄い残像は 0.08〜0.25"), c.alpha, 0, LyricEchoCopy.MaxAlpha);
                if (EditorGUI.EndChangeCheck())
                {
                    float m = LyricEchoCopy.MaxOffset;
                    off = new Vector3(Mathf.Clamp(off.x, -m, m), Mathf.Clamp(off.y, -m, m), Mathf.Clamp(off.z, -m, m));
                    EditEcho("Edit lyric echo", x => { var d = x.echoes[k]; d.offset = off; d.scale = sc; d.delay = de; d.alpha = al; });
                }
                EditorGUILayout.EndVertical();
            }
            EditorGUILayout.BeginHorizontal();
            using (new EditorGUI.DisabledScope(count >= LyricEchoCopy.MaxCopies))
                if (GUILayout.Button("コピーを追加")) EditEcho("Add lyric echo copy", x => { x.echoes.Add(LyricEchoCopy.Default(x.echoes.Count)); x.echoEnabled = true; });
            if (GUILayout.Button("既定に戻す")) EditEcho("Reset lyric echo", x => { x.echoes.Clear(); x.echoes.Add(LyricEchoCopy.Default(0)); x.echoes.Add(LyricEchoCopy.Default(1)); x.echoEnabled = true; });
            using (new EditorGUI.DisabledScope(count == 0))
                if (GUILayout.Button("解除")) EditEcho("Remove lyric echo", x => { x.echoes.Clear(); x.echoEnabled = false; });
            EditorGUILayout.EndHorizontal();
            GUILayout.Label("1行あたり最大 " + LyricEchoCopy.MaxCopies + " 個。現在: " + (e == null ? "なし" : e.EchoText), Ui.Note);
        }

        void EditEcho(string undoName, Action<LyricLineLayout> change)
        {
            Undo.RecordObject(typography, undoName);
            var e = typography.Find(tuneTrack, tuneLine);
            if (e == null) { e = new LyricLineLayout { trackIndex = tuneTrack, lineIndex = tuneLine }; typography.lines.Add(e); }
            if (e.echoes == null) e.echoes = new List<LyricEchoCopy>();
            change(e);
            EditorUtility.SetDirty(typography);
            CheckStale();
            RepaintBoth();
        }

        void DrawLineDetailTab(LyricSong song, LyricLine line)
        {
            Prop("行", (tuneLine + 1) + "（index " + tuneLine + "） / 全 " + song.lines.Count + " 行");
            Prop("歌詞の開始・終了", Clock(line.start) + " – " + Clock(line.end));
            Prop("設定の由来", line.customStyle ? "行独自の設定（AI適用または手動で固定）" : "曲の共通設定に追従");
            var overrides = LyricManualStyle.CharacterOverrides(song, line);
            Prop("文字ごとの設定", overrides.Count == 0 ? "なし" : string.Join(" / ", overrides.Select(OverrideText).ToArray()));
            Prop("文字間隔（spacing）", F(line.customStyle ? line.spacing : song.spacing));
            Prop("時間差の順序", LyricMotion.StaggerOrderNames[Mathf.Clamp(line.customStyle ? line.staggerOrder : song.staggerOrder, 0, LyricMotion.StaggerOrderNames.Length - 1)]);
            Prop("手動調整の記録", "登場 " + Signed(line.manualAppearShift) + " 秒 / 退場 " + Signed(line.manualExitShift) + " 秒");
            int edited = LyricManualStyle.EditedCount(line);
            Prop("動き・見た目・粒子の手動変更", edited == 0 ? "なし" : edited + " 項目（" + string.Join(", ", line.manualEdits.Select(m => m.field).ToArray()) + "）");
            Prop("曲アセット", song.name);
            DrawLineFont(song, line);
            DrawCharacterStyleEditor(song, line);
        }

        // ----- pieces shared with the detached LyricShowPreviewWindow (same session, clock and AudioPreview) -----
        internal bool VisualPrepared { get { return visualPrepared; } }
        internal bool VisualProposed { get { return visualProposed; } }
        internal LyricPerformance VisualSource { get { return performance; } }

        internal void DrawVisualModeButtons()
        {
            EditorGUILayout.BeginHorizontal();
            using (new EditorGUI.DisabledScope(!performance))
                if (GUILayout.Button("現在の演出を表示（適用済み）", GUILayout.Height(26))) SwitchVisual(false);
            bool canPreviewPlan = performance && plan != null && plan.Show != null && plan.Errors.Count == 0
                && !stale && checkedKey == InputKey();
            using (new EditorGUI.DisabledScope(!canPreviewPlan))
                if (GUILayout.Button("AI案を仮表示（未適用）", GUILayout.Height(26))) SwitchVisual(true);
            EditorGUILayout.EndHorizontal();
            bool gpu = GUILayout.Toolbar(visualUseGpu ? 0 : 1, new[] { "GPU（統合Prefabと同じ描画）", "簡易（従来の文字モーション）" }) == 0;
            if (gpu != visualUseGpu) { visualUseGpu = gpu; RepaintBoth(); }
        }

        // Switching between the AI proposal and the applied direction keeps the play position, so both can be compared at the same time.
        void SwitchVisual(bool proposed)
        {
            float time = visualClock.Time; bool playing = visualClock.IsPlaying;
            RebuildVisual(proposed, true);
            if (!visualPrepared) return;
            visualClock.Seek(time, EditorApplication.timeSinceStartup);
            if (playing && !visualClock.IsPlaying) visualClock.Play(EditorApplication.timeSinceStartup);
            if (playing && !visualOwnsAudio) StartVisualAudio();
            RepaintBoth();
        }

        // Built once per preview (font atlas, mesh, glyph data); a failure is shown and the simple preview is used instead.
        LyricGpuLivePreview VisualGpu()
        {
            if (!visualUseGpu || !visualPrepared) return null;
            if (visualGpu == null && visualGpuError == null)
            {
                try { visualGpu = LyricGpuLivePreview.Create(visualPerformance, visualTypography, visualVisual); }
                catch (Exception ex) { visualGpuError = ex.GetBaseException().Message; }
            }
            return visualGpu;
        }

        internal string VisualGpuStatus()
        {
            if (!visualUseGpu || !visualPrepared) return null;
            if (visualGpuError != null) return "GPU表示を作成できません（簡易表示に切り替えました）: " + visualGpuError;
            if (visualGpu == null) return null;
            return "GPU表示: 文字 " + visualGpu.Glyphs + (visualGpu.EchoGlyphs > 0 ? "・残像 " + visualGpu.EchoGlyphs : "") + "（配置・奥行き・残像・登場/退場・シェーダー粒子・HDRは統合Prefabと同じ）";
        }

        // Returns false when nothing is prepared (the caller then skips transport and drawing).
        internal bool DrawVisualStatus()
        {
            if (!string.IsNullOrEmpty(visualError))
                EditorGUILayout.HelpBox(visualError, MessageType.Warning);
            ReleaseStaleProposal();
            if (!visualPrepared)
            {
                EditorGUILayout.HelpBox("表示したいモードを選んでください。AI案はJSON検証後、元の歌詞を変更せず一時コピーで表示します。", MessageType.Info);
                return false;
            }
            EditorGUILayout.LabelField(visualProposed ? "表示中: AI案（仮表示・未適用。本番のアセットは変わりません）" : "表示中: 現在の演出（適用済み）", EditorStyles.miniBoldLabel);
            return true;
        }

        internal void DrawVisualTransport()
        {
            bool outdated = CurrentVisualOutdated();
            if (outdated)
                EditorGUILayout.HelpBox("プレビューに未反映の変更があります（トラックの表示・時間オフセット・位置・スケール・配置・残像・発光など）。最新の演出を見るには「更新」を押してください。\n※ Particle Fusion（Particle System）と Spatial FX は更新しても表示されません。", MessageType.Warning);
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button(visualClock.IsPlaying ? "一時停止" : "再生", GUILayout.Width(75)))
            {
                if (visualClock.IsPlaying) { visualClock.Pause(); StopVisualAudio(); }
                else { visualClock.Play(EditorApplication.timeSinceStartup); StartVisualAudio(); }
                RepaintBoth();
            }
            if (GUILayout.Button("停止", GUILayout.Width(55)))
            {
                visualClock.Stop();
                StopVisualAudio();
                RepaintBoth();
            }
            var bg = GUI.backgroundColor;
            if (outdated) GUI.backgroundColor = new Color(1f, .78f, .25f);
            bool refresh = GUILayout.Button(new GUIContent(outdated ? "更新 ●" : "更新", outdated ? "未反映の変更をプレビューに反映します（再生位置は維持）" : "プレビューを作り直します"), GUILayout.Width(outdated ? 70 : 55));
            GUI.backgroundColor = bg;
            if (refresh)
            {
                if (visualProposed) RebuildVisual(true); else RestoreCurrentVisual(visualClock.Time, visualClock.IsPlaying);
            }
            float duration = Mathf.Max(.1f, visualClock.Duration);
            float seek = EditorGUILayout.Slider(visualClock.Time, 0f, duration);
            if (Mathf.Abs(seek - visualClock.Time) > 1e-4f)
            {
                visualClock.Seek(seek, EditorApplication.timeSinceStartup);
                if (visualClock.IsPlaying) StartVisualAudio();
                RepaintBoth();
            }
            EditorGUILayout.EndHorizontal();
        }

        internal void SaveDraftFromPreview() { SaveDraft(); }

        // Closing the preview window stops the sound and keeps the position; songs, directions and the draft are untouched.
        internal void PauseVisual()
        {
            if (visualClock.IsPlaying) visualClock.Pause();
            StopVisualAudio();
            Repaint();
        }

        void RepaintBoth() { Repaint(); LyricShowPreviewWindow.RepaintOpen(); }

        internal static void DrawVisualZoom(ref float zoom, ref Vector2 pan)
        {
            EditorGUILayout.BeginHorizontal();
            zoom = EditorGUILayout.Slider("ズーム（小さいほど拡大）", zoom, LyricPreviewZoom.Min, LyricPreviewZoom.Max);
            if (GUILayout.Button(new GUIContent("全体表示", "プレビュー範囲全体が見える倍率に戻します"), GUILayout.Width(70))) { zoom = 1f; pan = Vector2.zero; }
            if (GUILayout.Button(new GUIContent("100%", "文字が読みやすい標準の倍率に戻します"), GUILayout.Width(55))) { zoom = VisualDefaultZoom; pan = Vector2.zero; }
            EditorGUILayout.EndHorizontal();
        }

        internal const float DefaultZoom = VisualDefaultZoom;

        // ---------- manual line timing (AI 90% / user 10%) ----------
        // Track indexes shown in the preview, i.e. the ones that can be fine-tuned here.
        List<int> TunableTracks()
        {
            var list = new List<int>();
            if (!performance) return list;
            for (int i = 0; i < performance.tracks.Count; i++)
            {
                var t = performance.tracks[i];
                if (t != null && t.enabled && t.song && t.song.lines.Count > 0 && !excluded.Contains(i)) list.Add(i);
            }
            return list;
        }

        static string Clock(float seconds)
        {
            float a = Mathf.Abs(seconds);
            int m = (int)(a / 60f);
            return (seconds < 0 ? "-" : "") + m + ":" + (a - m * 60).ToString("00.000", System.Globalization.CultureInfo.InvariantCulture);
        }

        static string Signed(float v) { return (v >= 0 ? "+" : "−") + Mathf.Abs(v).ToString("0.000", System.Globalization.CultureInfo.InvariantCulture); }

        // Selected track / line shared with the detached preview. False when nothing can be tuned.
        bool SelectedTuneLine(out LyricTrack track, out LyricLine line)
        {
            track = null; line = null;
            var tracks = TunableTracks();
            if (tracks.Count == 0) return false;
            if (!tracks.Contains(tuneTrack)) { tuneTrack = tracks[0]; tuneLine = 0; }
            track = performance.tracks[tuneTrack];
            tuneLine = Mathf.Clamp(tuneLine, 0, track.song.lines.Count - 1);
            line = track.song.lines[tuneLine];
            return true;
        }

        // Detached preview: shows (and can step) the line selected in AI Director and jumps there with the music. Editing stays in AI Director.
        internal void DrawSelectedLineSummary()
        {
            LyricTrack track; LyricLine line;
            if (visualProposed || !SelectedTuneLine(out track, out line)) return;
            var song = track.song;
            EditorGUILayout.BeginHorizontal(EditorStyles.helpBox);
            if (GUILayout.Button("◀", GUILayout.Width(26)) && tuneLine > 0) { tuneLine--; RepaintBoth(); }
            string text = line.text ?? "";
            if (text.Length > 30) text = text.Substring(0, 30) + "…";
            bool tuned = line.manualAppearShift != 0 || line.manualExitShift != 0;
            GUILayout.Label(track.DisplayLabel + "  行" + (tuneLine + 1) + "「" + text + "」  演出開始 "
                + Clock(song.LineAppearTime(line)) + " / 表示時間 " + F(song.LineDisplayDuration(line)) + "秒" + (tuned ? "  ●手動" : ""), EditorStyles.miniBoldLabel);
            if (GUILayout.Button("▶", GUILayout.Width(26)) && tuneLine < song.lines.Count - 1) { tuneLine++; RepaintBoth(); }
            GUILayout.FlexibleSpace();
            if (GUILayout.Button(new GUIContent("登場前から", "登場の" + TuneLeadIn + "秒前から音楽と一緒に再生"), GUILayout.Width(80))) PlayFrom(track, song.LineAppearTime(line) - TuneLeadIn);
            if (GUILayout.Button(new GUIContent("退場前から", "退場の" + TuneLeadIn + "秒前から音楽と一緒に再生"), GUILayout.Width(80))) PlayFrom(track, song.LineExitTime(line) - TuneLeadIn);
            EditorGUILayout.EndHorizontal();
        }

        void TuneLine(LyricSong song, int lineIndex, float appearShift, float exitShift, bool reset)
        {
            TuneLine(song, lineIndex, reset ? "Reset lyric line timing" : "Adjust lyric line timing",
                () => { if (reset) song.ResetLineTiming(lineIndex); else song.ShiftLineTiming(lineIndex, appearShift, exitShift); }, reset);
        }

        void TuneLine(LyricSong song, int lineIndex, string undoName, Action apply, bool reset = false)
        {
            GUI.FocusControl(null);
            try
            {
                Undo.RecordObject(song, undoName);
                apply();
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentOutOfRangeException)
            {
                Say(ex.Message, MessageType.Warning);
                return;
            }
            EditorUtility.SetDirty(song);
            AssetDatabase.SaveAssetIfDirty(song);
            Say(reset ? "行 " + (lineIndex + 1) + " をAI適用時のタイミングへ戻しました。" : "行 " + (lineIndex + 1) + " のタイミングを調整しました（保存済み・Undo可）。", MessageType.Info);
            CheckStale();
            // Refresh only a picture that is already shown; editing never needs the preview to be open.
            if (visualPrepared && !visualProposed) RestoreCurrentVisual(visualClock.Time, visualClock.IsPlaying);
            if (visualDirty.ContainsKey(song)) visualDirty[song] = EditorUtility.GetDirtyCount(song);
        }

        // Seek in performance time (song time + the track's time offset) and play with the music.
        void PlayFrom(LyricTrack track, float songTime)
        {
            if (!LyricShowPreviewWindow.IsOpen) LyricShowPreviewWindow.Open();
            if (!visualPrepared || visualProposed) RebuildVisual(false);
            if (!visualPrepared) return;
            visualClock.Seek(Mathf.Max(0f, songTime + track.timeOffset), EditorApplication.timeSinceStartup);
            visualClock.Play(EditorApplication.timeSinceStartup);
            StartVisualAudio();
            RepaintBoth();
        }

        float VisualBaseSize(Rect rect, out float aspect)
        {
            aspect = Mathf.Max(.25f, rect.width / Mathf.Max(1f, rect.height));
            if (visualUseGpu && visualGpu != null) return visualGpu.HalfSize / Mathf.Min(1f, aspect);
            Bounds bounds;
            if (!visualSession.TryGetBounds(out bounds)) bounds = new Bounds(Vector3.zero, new Vector3(1f, 1f, 1f));
            return Mathf.Max(.05f, bounds.extents.magnitude / Mathf.Min(1f, aspect));
        }

        // Over the preview only. Wheel: up = zoom in, down = zoom out, keeping the point under the cursor fixed.
        // Right / middle drag (or Alt + left drag): pan the view. Never touches track Scale / Position Offset.
        internal void HandleVisualInput(Rect rect, ref float zoom, ref Vector2 pan)
        {
            var e = Event.current;
            if (e.type == EventType.ScrollWheel && rect.Contains(e.mousePosition))
            {
                float aspect, baseSize = VisualBaseSize(rect, out aspect);
                float oldZoom = zoom, newZoom = LyricPreviewZoom.Step(oldZoom, e.delta.y);
                float ndcX = (e.mousePosition.x - rect.x) / Mathf.Max(1f, rect.width) * 2f - 1f;
                float ndcY = 1f - (e.mousePosition.y - rect.y) / Mathf.Max(1f, rect.height) * 2f;
                LyricPreviewZoom.PanForCursor(ndcX, ndcY, aspect, baseSize * oldZoom, baseSize * newZoom, ref pan.x, ref pan.y);
                zoom = newZoom;
                e.Use();
                RepaintBoth();
            }
            else if (e.type == EventType.MouseDrag && rect.Contains(e.mousePosition) && (e.button == 1 || e.button == 2 || (e.button == 0 && e.alt)))
            {
                float aspect, baseSize = VisualBaseSize(rect, out aspect);
                float worldPerPixel = 2f * baseSize * zoom / Mathf.Max(1f, rect.height);
                pan.x -= e.delta.x * worldPerPixel;
                pan.y += e.delta.y * worldPerPixel;
                e.Use();
                RepaintBoth();
            }
        }


        // A performance can have multiple Songs and therefore multiple previewProfiles.
        // Prefer the Original track's Profile, as it is usually the main song; never modify
        // any LyricSong's previewProfile when the operator chooses a different one here.
        UnityEngine.Object VisualDefaultProfile(out string sourceName, out bool conflicting)
        {
            sourceName = null;
            conflicting = false;
            if (!performance) return null;
            var profiles = performance.tracks
                .Where((t, i) => t != null && t.enabled && t.previewVisible && t.song &&
                    !excluded.Contains(i) && t.song.previewProfile)
                .OrderBy(t => t.role == LyricTrackRole.Original ? 0 : 1).ToList();
            if (profiles.Count == 0) return null;
            var preferred = profiles[0];
            sourceName = string.IsNullOrEmpty(preferred.name) ? preferred.song.name : preferred.name;
            conflicting = profiles.Any(t => t.song.previewProfile != preferred.song.previewProfile);
            return preferred.song.previewProfile;
        }

        UnityEngine.Object VisualEffectiveProfile()
        {
            if (visualCustomProfileEnabled) return visualCustomProfile;
            string ignored;
            bool unused;
            return VisualDefaultProfile(out ignored, out unused);
        }

        internal int VisualPostMode { get { return visualPostMode; } }

        internal void DrawVisualPostEffects()
        {
            int nextMode = EditorGUILayout.Popup("ポストプロセス", visualPostMode,
                new[] { "なし", "簡易ブルーム", "既存プロファイル" });
            if (nextMode != visualPostMode)
            {
                visualPostMode = nextMode;   // the preview window releases its own PPS helpers when it sees the change
                visualProfileIssue = null;
                Repaint();
            }
            if (visualPostMode == 1)
            {
                visualBloomStrength = EditorGUILayout.Slider("光の強さ", visualBloomStrength, 0f, 3f);
                visualBloomThreshold = EditorGUILayout.Slider("光る明るさの境界", visualBloomThreshold, 0f, .99f);
                visualBloomRadius = EditorGUILayout.Slider("光の広がり", visualBloomRadius, .5f, 6f);
                EditorGUILayout.LabelField("元の歌詞プレビューと同じ簡易Bloomです。VRChatワールドのBloomとは異なります。", EditorStyles.wordWrappedMiniLabel);
            }
            else if (visualPostMode == 2)
            {
                string sourceName;
                bool conflicting;
                var defaultProfile = VisualDefaultProfile(out sourceName, out conflicting);
                if (conflicting)
                    EditorGUILayout.HelpBox("対象トラックのPost-process Profileが異なります。既定では「" +
                        sourceName + "」のProfileを使用します。", MessageType.Warning);
                else if (defaultProfile)
                    EditorGUILayout.LabelField("自動選択: 「" + sourceName + "」のProfile", EditorStyles.wordWrappedMiniLabel);

                visualCustomProfileEnabled = EditorGUILayout.ToggleLeft("別のProfileを指定（歌詞Assetは変更しない）", visualCustomProfileEnabled);
                if (!LyricProfilePreview.Available)
                    EditorGUILayout.HelpBox("既存プロファイル表示にはUnity公式Post Processing（com.unity.postprocessing）が必要です。未導入の場合はPackage Managerで確認してください。", MessageType.Warning);
                else if (visualCustomProfileEnabled)
                    visualCustomProfile = EditorGUILayout.ObjectField("Profile", visualCustomProfile, LyricProfilePreview.ProfileType, false);
                if (visualCustomProfileEnabled && !visualCustomProfile)
                    EditorGUILayout.HelpBox("Profileを指定してください。指定するまではポストエフェクトなしで表示します。", MessageType.Info);
                else if (!visualCustomProfileEnabled && !defaultProfile)
                    EditorGUILayout.HelpBox("対象トラックのLyricSongにpreviewProfileがありません。歌詞プレビュー側で設定するか、別のProfileを指定してください。", MessageType.Info);
                if (!string.IsNullOrEmpty(visualProfileIssue))
                    EditorGUILayout.HelpBox(visualProfileIssue, MessageType.Warning);
            }
        }

        // Each window owns its PreviewRenderUtility / PPS helpers (different sizes); the rigs, clock and settings are shared.
        internal void RenderVisualTo(PreviewRenderUtility renderer, LyricProfilePreview profilePreview, LyricPreviewBloom bloom, Rect rect, float zoom, Vector2 pan)
        {
            bool opened = false;
            try
            {
                renderer.camera.allowHDR = true;
                // The official Profile is applied directly to the preview Camera before rendering.
                // Modes None and Simple Bloom actively detach any previously configured Profile.
                profilePreview.TryConfigure(renderer, visualPostMode == 2 ? VisualEffectiveProfile() : null, out visualProfileIssue);
                var gpu = VisualGpu();
                renderer.BeginPreview(rect, EditorStyles.helpBox); opened = true;
                if (gpu != null)
                {
                    float gpuAspect;
                    var gcam = renderer.camera;
                    gcam.clearFlags = CameraClearFlags.SolidColor;
                    gcam.backgroundColor = new Color(.025f, .035f, .06f);
                    gpu.SetupCamera(gcam, VisualBaseSize(rect, out gpuAspect) * zoom, pan);
                    gpu.Draw(renderer, visualClock.Time);
                    renderer.Render(true);
                    var gframe = renderer.EndPreview(); opened = false;
                    GUI.DrawTexture(rect, visualPostMode == 1 ? bloom.Apply(gframe, visualBloomStrength, visualBloomThreshold, visualBloomRadius) : gframe, ScaleMode.StretchToFill, false);
                    return;
                }
                Bounds bounds;
                if (!visualSession.TryGetBounds(out bounds)) bounds = new Bounds(Vector3.zero, new Vector3(1f, 1f, 1f));
                float aspect = Mathf.Max(.25f, rect.width / Mathf.Max(1f, rect.height));
                var cam = renderer.camera;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(.025f, .035f, .06f);
                cam.orthographic = true;
                cam.transform.rotation = Quaternion.Euler(Vector3.zero);
                cam.orthographicSize = Mathf.Max(.05f, bounds.extents.magnitude / Mathf.Min(1f, aspect)) * zoom;
                cam.transform.position = bounds.center + new Vector3(pan.x, pan.y, -20f);
                cam.nearClipPlane = .01f;
                cam.farClipPlane = 100f;
                visualSession.Draw(renderer, visualClock.Time);
                renderer.Render(true);
                var frame = renderer.EndPreview(); opened = false;
                // Simple Bloom is a post-pass over the rendered frame, same pass the former FBX preview window used.
                GUI.DrawTexture(rect, visualPostMode == 1
                    ? bloom.Apply(frame, visualBloomStrength, visualBloomThreshold, visualBloomRadius)
                    : frame, ScaleMode.StretchToFill, false);
            }
            catch (Exception ex) { visualError = ex.GetBaseException().Message; }
            finally { if (opened) renderer.EndPreview(); }
        }

        // ---------- result ----------
        // AI提案: what is needed to decide and apply. The exact diff and notes are on 詳細.
        void DrawResult()
        {
            if (parsed == null && plan == null) return;
            BeginCard("③ 検証結果と適用", "AI案は独立プレビューの「AI案を仮表示」で、元の歌詞を変えずに確認できます。");
            if (parsed != null && !parsed.Ok)
            {
                GUILayout.Label("JSONの検証エラー（" + parsed.Errors.Count + "件）— 何も適用されません", EditorStyles.boldLabel);
                foreach (string e in parsed.Errors) EditorGUILayout.HelpBox(e, MessageType.Error);
                EndCard();
                return;
            }
            if (plan == null) { EndCard(); return; }
            if (stale || checkedKey != InputKey())
                EditorGUILayout.HelpBox("検証後に入力・歌詞・トラック・設定が変わりました。「検証して差分をプレビュー」をやり直してください（適用はできません）。", MessageType.Warning);

            if (plan.Errors.Count > 0)
            {
                GUILayout.Label("検証エラー（" + plan.Errors.Count + "件）— 何も適用されません", EditorStyles.boldLabel);
                foreach (string e in plan.Errors) EditorGUILayout.HelpBox(e, MessageType.Error);
                EndCard();
                return;
            }

            DrawPlanCounts();
            DrawGuardResult();
            EditorGUILayout.BeginHorizontal();
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("差分・警告の一覧を「詳細」で見る", GUILayout.Width(220))) { activeStep = PageDetail; tab = 1; GUI.FocusControl(null); }
            EditorGUILayout.EndHorizontal();
            listScroll = EditorGUILayout.BeginScrollView(listScroll, GUILayout.MinHeight(160), GUILayout.MaxHeight(320));
            DrawFlow();
            EditorGUILayout.EndScrollView();

            bool fresh = !stale && checkedKey == InputKey();
            using (new EditorGUI.DisabledScope(!fresh || !plan.CanApply))
                if (GUILayout.Button("この内容を一括適用（Undo可）", GUILayout.Height(32))) Guard(Apply);
            EndCard();
        }

        void DrawPlanCounts()
        {
            GUILayout.Label("変更 " + plan.Changes.Count + " 件（演出 " + plan.Count("direction") + " / 配置 " + plan.Count("typography") + " / 発光 " + plan.Count("visual")
                + " / 粒子 " + plan.Count("particles") + " / 空間FX " + plan.Count("spatialFx") + "）  警告 " + plan.Warnings.Count + " 件  未反映 " + plan.Unapplied.Count + " 件", EditorStyles.wordWrappedLabel);
        }

        // 詳細: the full, exact lists (same content the old step 3 showed).
        void DrawResultDetails()
        {
            BeginCard("差分・警告（AI回答の検証結果）");
            if (plan == null || plan.Errors.Count > 0 || (parsed != null && !parsed.Ok))
            {
                GUILayout.Label("検証済みのAI回答がありません。「AI提案」タブで検証してください。", Ui.Note);
                EndCard();
                return;
            }
            if (stale || checkedKey != InputKey())
                EditorGUILayout.HelpBox("検証後に入力・歌詞・トラック・設定が変わりました。再検証が必要です。", MessageType.Warning);
            DrawPlanCounts();
            tab = GUILayout.Toolbar(tab, Tabs);
            listScroll = EditorGUILayout.BeginScrollView(listScroll, GUILayout.MinHeight(220), GUILayout.MaxHeight(480));
            if (tab == 0) DrawFlow(); else if (tab == 1) DrawDiff(); else DrawNotes();
            EditorGUILayout.EndScrollView();
            EndCard();
        }

        void DrawDetailPage()
        {
            DrawResultDetails();
            BeginCard("AI回答 JSON 全文（読み取り専用）", "編集は「AI提案」タブの入力欄で行います。");
            if (string.IsNullOrEmpty(json)) GUILayout.Label("まだ回答がありません。", Ui.Note);
            else
            {
                detailJsonScroll = EditorGUILayout.BeginScrollView(detailJsonScroll, GUILayout.Height(220));
                EditorGUILayout.SelectableLabel(json, EditorStyles.textArea, GUILayout.Height(Mathf.Min(16000, 15 * (json.Split('\n').Length + 1))));
                EditorGUILayout.EndScrollView();
            }
            EndCard();
            DrawAdvancedTargets();
            DrawSongCommonSettings();
            BeginCard("下書き");
            GUILayout.Label("入力・AI回答・設定の参照は、このPC・このUnityプロジェクトにLyricPerformanceごとに自動保存されます。検証結果は保存されないため、開き直したら再検証してください。", Ui.Note);
            EndCard();
        }

        static string SourceTag(string source) { return source == "mood" ? "[mood方針] " : source == "override" ? "[明示で上書き] " : ""; }

        void DrawFlow()
        {
            if (preview == null) return;
            if (!string.IsNullOrEmpty(preview.AiNotes))
                EditorGUILayout.HelpBox("AIの説明（設定値ではありません）: " + preview.AiNotes, MessageType.None);
            foreach (string line in preview.Interpretation) EditorGUILayout.LabelField("AIの解釈（推測）: " + line, EditorStyles.wordWrappedMiniLabel);
            if (preview.Global.Count > 0)
            {
                GUILayout.Label("全体の方針", EditorStyles.miniBoldLabel);
                foreach (var r in preview.Global) EditorGUILayout.LabelField("・" + SourceTag(r.Source) + (string.IsNullOrEmpty(r.Track) ? "" : "[" + r.Track + "] ") + r.Text, EditorStyles.wordWrappedLabel);
            }
            GUILayout.Label("時間ごとの演出", EditorStyles.miniBoldLabel);
            if (preview.Timeline.Count == 0) EditorGUILayout.LabelField("（時間に紐づく変更はありません）");
            int shown = Math.Min(MaxRows, preview.Timeline.Count);
            for (int i = 0; i < shown; i++)
            {
                var r = preview.Timeline[i];
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                EditorGUILayout.LabelField(LyricShowPreview.Time(r) + "  " + SourceTag(r.Source) + (string.IsNullOrEmpty(r.Track) ? "" : "[" + r.Track + "] "), EditorStyles.boldLabel);
                EditorGUILayout.LabelField(r.Text, EditorStyles.wordWrappedLabel);
                EditorGUILayout.EndVertical();
            }
            if (preview.Timeline.Count > shown) EditorGUILayout.LabelField("ほか " + (preview.Timeline.Count - shown) + " 件（適用はすべて対象です）");
        }

        void DrawDiff()
        {
            string current = null; int shown = Math.Min(MaxRows, plan.Changes.Count);
            for (int i = 0; i < shown; i++)
            {
                var c = plan.Changes[i];
                if (c.Area != current) { current = c.Area; GUILayout.Label(AreaName(c.Area), EditorStyles.boldLabel); }
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                EditorGUILayout.LabelField(SourceTag(c.Source) + c.Scope + "  ›  " + c.Field, EditorStyles.boldLabel);
                EditorGUILayout.LabelField(c.Before + "   →   " + c.After, EditorStyles.wordWrappedLabel);
                EditorGUILayout.EndVertical();
            }
            if (plan.Changes.Count > shown) EditorGUILayout.LabelField("ほか " + (plan.Changes.Count - shown) + " 件（適用はすべて対象です）");
        }

        static string AreaName(string area)
        {
            switch (area)
            {
                case "direction": return "文字の動き（direction）";
                case "typography": return "配置（Typography）";
                case "visual": return "発光・HDR（Visual）";
                case "particles": return "粒子（Particle Fusion）";
                default: return "空間エフェクト（Spatial FX）";
            }
        }

        void DrawNotes()
        {
            foreach (string w in plan.Warnings) EditorGUILayout.HelpBox(w, MessageType.Warning);
            if (plan.Overrides.Count > 0)
            {
                GUILayout.Label("moodの値を明示指定で上書き（" + plan.Overrides.Count + "件）", EditorStyles.miniBoldLabel);
                foreach (string o in plan.Overrides) EditorGUILayout.LabelField("・" + o, EditorStyles.wordWrappedLabel);
            }
            GUILayout.Label("適用されない指定（AIが書いたが、設定値にならないもの）", EditorStyles.miniBoldLabel);
            if (plan.Unapplied.Count == 0) EditorGUILayout.LabelField("なし");
            foreach (var u in plan.Unapplied) EditorGUILayout.HelpBox(u.What + "\n→ " + u.Why, MessageType.None);
        }

        // ---------- Prefab output (Phase 3) ----------
        ShowExportInput ExportInput(ShowCompositePlan pending, bool jsonProvided)
        {
            return new ShowExportInput { Performance = performance, Typography = typography, Visual = visual, Fusion = EffectiveFusion(), Spatial = spatial,
                BaseFolder = outputFolder, PrefabName = prefabName, JsonProvided = jsonProvided, Pending = pending };
        }

        // Re-plans the pasted answer against the CURRENT settings (what is still unapplied) and runs the output check. Changes nothing.
        ShowExportCheck RunExportCheck()
        {
            bool provided = !string.IsNullOrWhiteSpace(json);
            ShowCompositePlan pending = null;
            exportParsed = null;
            if (provided)
            {
                exportParsed = LyricShowSchema.Parse(LyricDirectionPrompt.ExtractJson(json));
                if (exportParsed.Ok) pending = LyricShowCompose.Plan(Targets(), exportParsed.Doc, useMood, InputKey());
            }
            var check = LyricShowExportPlan.Check(ExportInput(pending, provided));
            if (exportParsed != null && !exportParsed.Ok) foreach (string e in exportParsed.Errors) check.Errors.Add("AI回答JSON: " + e);
            exportCheck = check;
            return check;
        }

        void DrawOutputPage()
        {
            BeginCard("統合Prefabを出力", "GPU歌詞・粒子・空間FXを、共通AnimationClipの統合Prefabへ出力します。既存の出力は上書きしません。");
            DrawOutput();
            EndCard();
            BeginCard("文字サイズ・中央配置（観客からの読みやすさ）", "実際の表示幅から、短い歌詞は大きく・長い歌詞は横に伸びすぎない大きさを提案し、左右にずれた中央揃えの行を中央へ戻します。押したときだけTypographyの行スケールを変更します（Undo可、出力時の自動変更はしません）。");
            using (new EditorGUI.DisabledScope(!performance || !typography))
                if (GUILayout.Button("表示幅から読みやすいサイズを提案…")) Guard(SuggestReadableSizes);
            if (!typography) GUILayout.Label("Typography設定がありません（「詳細」で指定、またはAI案の適用で作成されます）。", Ui.Note);
            EndCard();
            DrawLegacyExport();
        }

        void DrawOutput()
        {
            EditorGUILayout.BeginHorizontal();
            outputFolder = EditorGUILayout.TextField("出力先フォルダー（Assets内）", outputFolder);
            if (GUILayout.Button("選択…", GUILayout.Width(70)))
            {
                string picked = EditorUtility.OpenFolderPanel("出力先フォルダー", Application.dataPath, "");
                if (!string.IsNullOrEmpty(picked))
                {
                    picked = picked.Replace('\\', '/');
                    string data = Application.dataPath.Replace('\\', '/');
                    if (picked == data) outputFolder = "Assets";
                    else if (picked.StartsWith(data + "/", StringComparison.Ordinal)) outputFolder = "Assets" + picked.Substring(data.Length);
                    else Say("Assetsフォルダー内を選んでください。", MessageType.Warning);
                    exportCheck = null;
                }
            }
            EditorGUILayout.EndHorizontal();
            prefabName = EditorGUILayout.TextField("Prefab名（空欄=LyricPerformance名）", prefabName);
            using (new EditorGUI.DisabledScope(!performance))
                if (GUILayout.Button("出力前の検証", GUILayout.Height(24))) Guard(delegate { RunExportCheck(); });
            if (exportCheck != null)
            {
                foreach (string e in exportCheck.Errors) EditorGUILayout.HelpBox(e, MessageType.Error);
                foreach (string w in exportCheck.Warnings) EditorGUILayout.HelpBox(w, MessageType.Warning);
                foreach (string n in exportCheck.Notes) EditorGUILayout.LabelField("・" + n, EditorStyles.wordWrappedMiniLabel);
                if (exportCheck.CanExport)
                    EditorGUILayout.LabelField("出力内容: トラック " + exportCheck.EnabledTracks + " 本 / 配置 " + exportCheck.TypographyLines + " 行 / 発光 " + exportCheck.VisualLines + " 行 / 粒子レイヤー "
                        + exportCheck.ParticleLayers + " / Spatial FX " + exportCheck.SpatialEvents + " 件 → " + exportCheck.BaseFolder + "/" + exportCheck.PrefabName + "…", EditorStyles.wordWrappedLabel);
            }
            using (new EditorGUI.DisabledScope(!performance))
                if (GUILayout.Button("統合Prefabを出力", GUILayout.Height(32))) Guard(ExportPrefab);
            if (exportResult != null)
            {
                GUILayout.Label("出力しました", EditorStyles.boldLabel);
                EditorGUILayout.LabelField(exportResult.prefabPath, EditorStyles.wordWrappedMiniLabel);
                foreach (string w in exportResult.warnings) EditorGUILayout.HelpBox(w, MessageType.Warning);
                EditorGUILayout.HelpBox("Unity上の実描画・白飛び・VRChat実機の動作は未検証です。出力後、シーンへ配置して視界を確認してください。", MessageType.Info);
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("Prefabを選択")) { var o = AssetDatabase.LoadAssetAtPath<GameObject>(exportResult.prefabPath); if (o) { Selection.activeObject = o; EditorGUIUtility.PingObject(o); } }
                if (GUILayout.Button("出力レポートを開く")) { var o = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(exportResult.reportPath); if (o) AssetDatabase.OpenAsset(o); }
                if (GUILayout.Button("フォルダーを表示")) { var o = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(exportResult.folder); if (o) EditorGUIUtility.PingObject(o); }
                EditorGUILayout.EndHorizontal();
            }
        }

        void SuggestReadableSizes()
        {
            var lines = LyricReadableSize.Measure(performance, typography, visual);
            LyricReadableSize.Suggest(lines);
            int n = lines.Count(LyricReadableSize.Changes);
            if (n == 0) { Say("変更が必要な行はありません。", MessageType.Info); return; }
            string msg = n + " 行のTypographyを変更します（スケールと、中央揃えの行の左右位置のみ。高さ・奥行き・回転・文字別設定・粒子設定は変えません）。\n\n" + LyricReadableSize.Summary(lines)
                + "\n目安: 通常 " + LyricReadableSize.BodyHeight + "m / 短い行 最大 " + LyricReadableSize.ShortHeight + "m / 横幅 最大 " + LyricReadableSize.MaxWidth + "m（Prefabスケール1のとき）";
            if (!EditorUtility.DisplayDialog("読みやすいサイズに調整", msg, "適用（Undo可）", "キャンセル")) return;
            int changed = LyricReadableSize.Apply(typography, lines);
            CheckStale();
            Say(changed + " 行の文字サイズを調整しました（Undo可）。最終の大きさは独立プレビューのGPU表示（「更新」後）で確認できます。", MessageType.Info);
            RepaintBoth();
        }

        void ExportPrefab()
        {
            exportResult = null;
            var check = RunExportCheck();
            if (!check.CanExport) { Say("出力前の検証でエラーがあります。出力しません（内容は上の赤いメッセージを確認してください）。", MessageType.Error); return; }
            string warn = check.Warnings.Count > 0 ? "\n警告が " + check.Warnings.Count + " 件あります（内容を確認済みの場合のみ続行してください）。" : "";
            if (check.Warnings.Any(w => w.Contains("未適用の変更"))) warn += "\nAI提案の未適用分は出力に含まれません（現在の演出のみを出力します）。";
            if (!EditorUtility.DisplayDialog("統合Prefabを出力", "「" + check.BaseFolder + "」に新しいフォルダーを作成して出力します。既存のファイルは変更しません。" + warn, "出力", "キャンセル")) return;
            string pasted = string.IsNullOrWhiteSpace(json) ? null : LyricDirectionPrompt.ExtractJson(json);
            var pending = exportParsed != null && exportParsed.Ok ? LyricShowCompose.Plan(Targets(), exportParsed.Doc, useMood, InputKey()) : null;
            exportResult = LyricShowExporter.Export(ExportInput(pending, pasted != null), pasted);
            Say("統合Prefabを出力しました: " + exportResult.prefabPath, MessageType.Info);
        }

        // ---------- apply ----------
        void Guard(Action action)
        {
            try { action(); }
            catch (Exception ex) { Debug.LogException(ex); Say(ex.GetBaseException().Message, MessageType.Error); }
        }

        string AssetFolderPath()
        {
            string path = performance ? AssetDatabase.GetAssetPath(performance) : "";
            string parent = string.IsNullOrEmpty(path) ? "Assets" : Path.GetDirectoryName(path).Replace('\\', '/');
            if (string.IsNullOrEmpty(parent)) parent = "Assets";
            string identity = !string.IsNullOrEmpty(path) ? Path.GetFileNameWithoutExtension(path) : (performance ? performance.name : "LyricLive");
            string child = LyricExportNaming.Sanitize(identity, "LyricLive") + "_AIDirector";
            return parent + "/" + child;
        }

        string AssetFolder()
        {
            string folder = AssetFolderPath();
            if (!AssetDatabase.IsValidFolder(folder))
            {
                string parent = Path.GetDirectoryName(folder).Replace('\\', '/');
                if (parent != "Assets" && !parent.StartsWith("Assets/", StringComparison.Ordinal))
                    throw new InvalidOperationException("AI Directorの設定を保存するLyricPerformanceはAssets内に配置してください。");
                string guid = AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
                if (string.IsNullOrEmpty(guid) || !AssetDatabase.IsValidFolder(folder))
                    throw new InvalidOperationException("新曲用の設定フォルダを作成できません: " + folder);
            }
            return folder;
        }

        void Apply()
        {
            CheckStale();
            if (plan == null || stale || checkedKey != InputKey()) { Say("先に検証してください（入力や設定が変わっています）。", MessageType.Warning); return; }
            // Hold the validated plan: creating an asset below fires projectChanged synchronously, and OnProjectChange -> Invalidate()
            // clears the `plan` field in the middle of Apply (the new-song case then failed and rolled back the created Fusion asset).
            var applying = plan;
            var live = Targets();
            bool createFusion = !fusion && live.Fusion && applying.Changes.Any(c => c.Area == "particles");
            var willCreate = new List<string>();
            if (!typography && applying.Show.Typography != null && applying.Changes.Any(c => c.Area == "typography")) willCreate.Add("Typography設定");
            if (!visual && applying.Show.Visual != null && applying.Changes.Any(c => c.Area == "visual")) willCreate.Add("Visual設定");
            if (createFusion) willCreate.Add("Particle Fusion設定");
            if (!spatial && applying.Show.SpatialEvents != null && applying.Changes.Any(c => c.Area == "spatialFx")) willCreate.Add("Spatial FX設定");
            if (!EditorUtility.DisplayDialog("統合演出を一括適用", applying.Changes.Count + " 件の変更を適用します。\n"
                + (willCreate.Count > 0 ? "未割り当てのため新規作成する設定: " + string.Join("・", willCreate.ToArray()) + "（保存先: " + AssetFolderPath() + "）\n" : "")
                + (applying.Guarded ? "ロック中 " + LockedKeys().Count + " 行" + (ScopeActive ? "と、再提案の対象外の行" : "") + "は変更されません" + (applying.Rejected.Count > 0 ? "（拒否した指定 " + applying.Rejected.Count + " 件は適用しません）" : "") + "。\n" : "")
                + "既存の設定・歌詞プロジェクトの変更はCtrl+ZでUndoできます（新規作成した設定アセットはUndoでは削除されません）。\n失敗した場合は、すべて元に戻します。", "適用", "キャンセル")) return;

            // Keep planning read-only: materialize the temporary particle settings only when needed by Apply.
            string newFusionPath = null;
            var hooks = new ShowApplyHooks
            {
                RecordUndo = delegate (UnityEngine.Object[] objects) { Undo.RecordObjects(objects, "Apply AI Director show"); },
                CreateAsset = delegate (UnityEngine.Object asset, string kind)
                {
                    string name = kind == "typography" ? "ShowTypographySettings" : kind == "visual" ? "ShowVisualSettings" : "ShowSpatialFxSettings";
                    string path = AssetDatabase.GenerateUniqueAssetPath(AssetFolder() + "/" + name + ".asset");
                    AssetDatabase.CreateAsset(asset, path);
                    return !string.IsNullOrEmpty(AssetDatabase.GetAssetPath(asset));
                },
                DeleteAsset = delegate (UnityEngine.Object asset) { string p = AssetDatabase.GetAssetPath(asset); if (!string.IsNullOrEmpty(p)) AssetDatabase.DeleteAsset(p); },
                SetDirty = delegate (UnityEngine.Object asset) { EditorUtility.SetDirty(asset); }
            };
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            ShowApplyResult result;
            try
            {
                if (createFusion)
                {
                    newFusionPath = AssetDatabase.GenerateUniqueAssetPath(AssetFolder() + "/ParticleFusionSettings.asset");
                    AssetDatabase.CreateAsset(live.Fusion, newFusionPath);
                    if (string.IsNullOrEmpty(AssetDatabase.GetAssetPath(live.Fusion))) throw new InvalidOperationException("Particle Fusion設定の保存に失敗しました。");
                }
                result = LyricShowCompose.Apply(applying, live, hooks);
            }
            catch
            {
                Undo.RevertAllDownToGroup(group);
                if (!string.IsNullOrEmpty(newFusionPath) && AssetDatabase.LoadAssetAtPath<LyricParticleFusionSettings>(newFusionPath))
                    AssetDatabase.DeleteAsset(newFusionPath);
                ResetDefaultFusion();
                throw;
            }
            if (!result.Applied)
            {
                Undo.RevertAllDownToGroup(group);
                if (!string.IsNullOrEmpty(newFusionPath)) AssetDatabase.DeleteAsset(newFusionPath);
                ResetDefaultFusion();
                Say(string.Join("\n", result.Errors.ToArray()), MessageType.Error);
                CheckStale();
                return;
            }
            Undo.SetCurrentGroupName("Apply AI Director show");
            if (!string.IsNullOrEmpty(newFusionPath))
            {
                fusion = live.Fusion;
                defaultFusion = null;
                defaultFusionPerformance = null;
            }
            foreach (var c in result.Created)
            {
                if (c is LyricTypographySettings) typography = (LyricTypographySettings)c;
                else if (c is LyricVisualSettings) visual = (LyricVisualSettings)c;
                else if (c is LyricSpatialFxSettings) spatial = (LyricSpatialFxSettings)c;
            }
            AssetDatabase.SaveAssets();
            // The AI's own summary of a whole-show answer is the concept later limited re-proposals are given as reference.
            if (!ScopeActive && applying.Doc != null && !string.IsNullOrWhiteSpace(applying.Doc.Notes)) concept = applying.Doc.Notes.Trim();
            SaveDraft();   // keep the new references when the window is reopened
            int count = result.Changes;
            var made = new List<string>();
            if (!string.IsNullOrEmpty(newFusionPath)) made.Add(newFusionPath);
            foreach (var c in result.Created) made.Add(AssetDatabase.GetAssetPath(c));
            Validate();   // plan again: what is left to apply should be nothing
            Say(count + " 件を適用しました（" + string.Join("・", result.Areas.ToArray()) + "）。"
                + (made.Count > 0 ? "\n新規作成して割り当てた設定: " + string.Join(", ", made.ToArray()) : "")
                + "\n再検証の結果: " + (plan != null && plan.Changes.Count == 0 ? "差分なし" : "差分あり（内容を確認してください）") + "。Ctrl+ZでUndoできます。", MessageType.Info);
        }
    }
}
