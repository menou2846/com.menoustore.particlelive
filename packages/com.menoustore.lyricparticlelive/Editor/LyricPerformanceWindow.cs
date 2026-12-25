using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace LyricParticleLive
{
    public sealed class LyricPerformanceWindow : EditorWindow
    {
        static readonly string[] RoleNames = { "原曲（Original）", "翻訳（Translation）", "その他（Other）" };
        [SerializeField] LyricPerformance performance;
        [SerializeField] Vector2 scroll;
        [SerializeField] float zoom = 1;
        [SerializeField] Vector2 pan;
        float baseOrtho, lastAspect = 1;
        readonly LyricPerformanceSession session = new LyricPerformanceSession();
        readonly LyricPerformanceClock clock = new LyricPerformanceClock();
        PreviewRenderUtility renderer;
        readonly LyricPerformanceExportPanel exportPanel = new LyricPerformanceExportPanel();
        string error;

        // No menu entry: opened from AI Director (素材 → トラック管理) for delete / reorder / position.
        public static void Open() { if (LyricLicense.Require()) GetWindow<LyricPerformanceWindow>("Lyric Performance").minSize = new Vector2(520, 520); }

        void OnEnable() { EditorApplication.update += Tick; AssemblyReloadEvents.beforeAssemblyReload += ReleaseAll; }
        void OnDisable() { EditorApplication.update -= Tick; AssemblyReloadEvents.beforeAssemblyReload -= ReleaseAll; ReleaseAll(); }

        void ReleaseAll()
        {
            AudioPreview.Stop();
            session.Dispose();
            if (renderer != null) renderer.Cleanup();
            renderer = null;
        }

        void Tick()
        {
            if (!clock.IsPlaying) return;
            if (!clock.Tick(EditorApplication.timeSinceStartup)) AudioPreview.Stop();
            Repaint();
        }

        // Rigs are built lazily (play / seek / refresh) and always rebuilt from scratch, never accumulated.
        void Refresh()
        {
            error = null;
            session.Rebuild(performance);
            clock.Duration = performance ? performance.Duration : 0;
            if (session.Errors.Count > 0) error = string.Join("\n", session.Errors.ToArray());
        }

        void Play()
        {
            if (!performance) return;
            if (!session.HasRigs) Refresh();
            clock.Duration = performance.Duration;
            clock.Play(EditorApplication.timeSinceStartup);
            StartAudio();
        }

        void Stop()
        {
            clock.Stop(); AudioPreview.Stop();
            session.Dispose(); // preview objects are destroyed on stop
        }

        void StartAudio()
        {
            AudioPreview.Stop();
            var t = performance.tracks.Where(x => x != null && x.Visible && x.song.music).OrderBy(x => x.role == LyricTrackRole.Original ? 0 : 1).FirstOrDefault();
            if (t != null) AudioPreview.Play(t.song.music, Mathf.Max(0, t.SongTime(clock.Time)));
        }

        void OnGUI()
        {
            if (LyricLicense.DrawGate()) return;
            DrawHeader();
            if (!performance) { EditorGUILayout.HelpBox("LyricPerformanceを新規作成するか、選択してください。英語の原曲歌詞と日本語訳など、複数のLyricSongを1曲として管理します。", MessageType.Info); return; }
            DrawTransport();
            if (!string.IsNullOrEmpty(error)) EditorGUILayout.HelpBox(error, MessageType.Error);
            scroll = EditorGUILayout.BeginScrollView(scroll, GUILayout.MaxHeight(position.height * .45f));
            DrawTracks();
            exportPanel.Draw(performance, Stop);
            EditorGUILayout.EndScrollView();
            DrawPreview();
        }

        void DrawHeader()
        {
            EditorGUILayout.BeginHorizontal();
            var chosen = (LyricPerformance)EditorGUILayout.ObjectField("Performance", performance, typeof(LyricPerformance), false);
            if (chosen != performance) { Stop(); performance = chosen; clock.Duration = performance ? performance.Duration : 0; }
            if (GUILayout.Button("新規作成", GUILayout.Width(80))) Create();
            EditorGUILayout.EndHorizontal();
        }

        void Create()
        {
            string path = EditorUtility.SaveFilePanelInProject("LyricPerformanceを作成", "NewLyricPerformance", "asset", "保存先を選択してください。");
            if (string.IsNullOrEmpty(path)) return;
            Stop();
            var created = CreateInstance<LyricPerformance>();
            AssetDatabase.CreateAsset(created, path);
            AssetDatabase.SaveAssets();
            performance = created;
            Selection.activeObject = created;
        }

        void DrawTransport()
        {
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button(clock.IsPlaying ? "一時停止" : "再生", GUILayout.Width(70)))
            {
                if (clock.IsPlaying) { clock.Pause(); AudioPreview.Stop(); } else Play();
            }
            if (GUILayout.Button("停止", GUILayout.Width(50))) Stop();
            if (GUILayout.Button("更新", GUILayout.Width(50))) { bool was = clock.IsPlaying; Refresh(); if (was) clock.Play(EditorApplication.timeSinceStartup); }
            float max = Mathf.Max(.1f, performance.Duration);
            clock.Duration = performance.Duration;
            float value = EditorGUILayout.Slider(clock.Time, 0, max);
            if (Mathf.Abs(value - clock.Time) > 1e-4f)
            {
                if (!session.HasRigs) Refresh();
                clock.Seek(value, EditorApplication.timeSinceStartup);
                if (clock.IsPlaying) StartAudio();
            }
            EditorGUILayout.EndHorizontal();
        }

        void DrawTracks()
        {
            var p = performance;
            int remove = -1, move = 0, moveIndex = -1;
            for (int i = 0; i < p.tracks.Count; i++)
            {
                var t = p.tracks[i];
                if (t == null) { p.tracks[i] = t = new LyricTrack(); }
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                EditorGUI.BeginChangeCheck();
                EditorGUILayout.BeginHorizontal();
                bool visible = GUILayout.Toggle(t.previewVisible, "表示", GUILayout.Width(50));
                bool enabled = GUILayout.Toggle(t.enabled, "有効", GUILayout.Width(50));
                string name = EditorGUILayout.TextField(t.name);
                if (GUILayout.Button("▲", GUILayout.Width(24))) { moveIndex = i; move = -1; }
                if (GUILayout.Button("▼", GUILayout.Width(24))) { moveIndex = i; move = 1; }
                if (GUILayout.Button("削除", GUILayout.Width(44))) remove = i;
                EditorGUILayout.EndHorizontal();
                var song = (LyricSong)EditorGUILayout.ObjectField("LyricSong", t.song, typeof(LyricSong), false);
                EditorGUILayout.BeginHorizontal();
                string language = EditorGUILayout.TextField("言語", t.language);
                var role = (LyricTrackRole)EditorGUILayout.Popup("役割", (int)t.role, RoleNames);
                EditorGUILayout.EndHorizontal();
                float timeOffset = EditorGUILayout.FloatField("Time Offset（秒）", t.timeOffset);
                var position = EditorGUILayout.Vector3Field("Position Offset", t.positionOffset);
                float scale = EditorGUILayout.FloatField("Scale", t.scale);
                if (EditorGUI.EndChangeCheck())
                {
                    Undo.RecordObject(p, "Edit lyric track");
                    bool rebuild = enabled != t.enabled || song != t.song;
                    t.previewVisible = visible; t.enabled = enabled; t.name = name; t.song = song; t.language = language;
                    if (role != t.role) { t.role = role; if (EditorUtility.DisplayDialog("初期配置", "この役割の初期配置（位置・スケール）を適用しますか？", "適用", "しない")) LyricPerformance.ApplyRoleDefaults(t); }
                    t.timeOffset = timeOffset; t.positionOffset = position; t.scale = Mathf.Max(.01f, scale);
                    EditorUtility.SetDirty(p);
                    if (rebuild) { bool was = clock.IsPlaying; Refresh(); if (was) clock.Play(EditorApplication.timeSinceStartup); }
                    clock.Duration = p.Duration;
                }
                using (new EditorGUI.DisabledScope(!t.song))
                    if (GUILayout.Button("AI Directorで歌詞・演出を編集")) LyricShowWindow.OpenPerformance(p, i);
                EditorGUILayout.EndVertical();
            }
            if (remove >= 0) { Undo.RecordObject(p, "Remove lyric track"); p.Remove(remove); EditorUtility.SetDirty(p); Refresh(); }
            if (moveIndex >= 0 && p.Move(moveIndex, move)) { Undo.RecordObject(p, "Move lyric track"); EditorUtility.SetDirty(p); }
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("＋ 原曲トラック追加")) AddTrack(LyricTrackRole.Original);
            if (GUILayout.Button("＋ 翻訳トラック追加")) AddTrack(LyricTrackRole.Translation);
            if (GUILayout.Button("＋ その他")) AddTrack(LyricTrackRole.Other);
            EditorGUILayout.EndHorizontal();
        }

        void AddTrack(LyricTrackRole role)
        {
            Undo.RecordObject(performance, "Add lyric track");
            performance.Add(null, role);
            EditorUtility.SetDirty(performance);
        }

        // Mouse wheel zoom, only inside the preview rect; the event is consumed only when handled here.
        void HandleWheel(Rect rect)
        {
            var evt = Event.current;
            if (evt.type != EventType.ScrollWheel || !rect.Contains(evt.mousePosition)) return;
            float next = LyricPreviewZoom.Step(zoom, evt.delta.y);
            if (baseOrtho > 0 && rect.width > 0 && rect.height > 0)
            {
                float ndcX = (evt.mousePosition.x - rect.center.x) / (rect.height * .5f) / lastAspect;
                float ndcY = -(evt.mousePosition.y - rect.center.y) / (rect.height * .5f);
                float px = pan.x, py = pan.y;
                LyricPreviewZoom.PanForCursor(ndcX, ndcY, lastAspect, baseOrtho * zoom, baseOrtho * next, ref px, ref py);
                pan = new Vector2(px, py);
            }
            zoom = next;
            evt.Use();
            Repaint();
        }

        void DrawPreview()
        {
            zoom = EditorGUILayout.Slider("ズーム", zoom, LyricPreviewZoom.Min, LyricPreviewZoom.Max);
            Rect rect = GUILayoutUtility.GetRect(100, 100, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            HandleWheel(rect);
            if (Event.current.type != EventType.Repaint) return;
            if (!session.HasRigs) { GUI.Label(rect, "「再生」または「更新」で同時プレビューを表示します。", EditorStyles.centeredGreyMiniLabel); return; }
            bool opened = false;
            try
            {
                if (renderer == null) renderer = new PreviewRenderUtility();
                renderer.BeginPreview(rect, GUIStyle.none); opened = true;
                Bounds b; if (!session.TryGetBounds(out b)) b = new Bounds(Vector3.zero, Vector3.one);
                var cam = renderer.camera;
                cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(.025f, .035f, .06f);
                cam.orthographic = true; cam.transform.rotation = Quaternion.identity;
                baseOrtho = Mathf.Max(.05f, b.extents.magnitude / Mathf.Min(1, rect.width / rect.height)); lastAspect = rect.width / rect.height;
                cam.orthographicSize = baseOrtho * zoom;
                cam.transform.position = b.center + new Vector3(pan.x, pan.y, -20); cam.nearClipPlane = .01f; cam.farClipPlane = 100;
                session.Draw(renderer, clock.Time);
                renderer.Render(true);
                var frame = renderer.EndPreview(); opened = false;
                GUI.DrawTexture(rect, frame, ScaleMode.StretchToFill, false);
            }
            catch (Exception ex) { error = ex.GetBaseException().Message; }
            finally { if (opened) renderer.EndPreview(); }
        }
    }
}
