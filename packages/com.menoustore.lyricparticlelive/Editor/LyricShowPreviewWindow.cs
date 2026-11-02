using UnityEditor;
using UnityEngine;

namespace LyricParticleLive
{
    // Detached live preview of the AI Director "4 動きプレビュー".
    // It owns nothing but its own view (camera size, pan, render target): the rigs, clock, AudioPreview and post-process settings
    // all belong to the open LyricShowWindow, so edits made there show here at once, there is only one sound, and the play
    // position is shared. Closing this window never touches songs, directions or the AI Director draft.
    public sealed class LyricShowPreviewWindow : EditorWindow
    {
        float zoom = LyricShowWindow.DefaultZoom;
        Vector2 pan;
        bool foldPost;
        PreviewRenderUtility renderer;
        readonly LyricProfilePreview profilePreview = new LyricProfilePreview();
        readonly LyricPreviewBloom bloom = new LyricPreviewBloom();

        [MenuItem("Meno Tools/Lyric Particle Live/AI Director ライブプレビュー（別ウィンドウ）", false, 101)]
        public static void Open()
        {
            var w = GetWindow<LyricShowPreviewWindow>("AI Director Preview");
            w.minSize = new Vector2(360, 300);
            w.Show();
            w.Repaint();
        }

        internal static void RepaintOpen()
        {
            if (!HasOpenInstances<LyricShowPreviewWindow>()) return;
            foreach (var w in Resources.FindObjectsOfTypeAll<LyricShowPreviewWindow>()) if (w) w.Repaint();
        }

        void OnDisable()
        {
            profilePreview.Dispose();
            bloom.Dispose();
            if (renderer != null) renderer.Cleanup();
            renderer = null;
        }

        void OnGUI()
        {
            var owner = LyricShowWindow.Instance;
            if (!owner)
            {
                EditorGUILayout.HelpBox("AI Directorが開かれていません。プレビューはAI Directorの「4 動きプレビュー」と同じ内容を表示します。", MessageType.Info);
                if (GUILayout.Button("AI Directorを開く", GUILayout.Height(26))) LyricShowWindow.Open();
                return;
            }
            EditorGUILayout.LabelField(owner.VisualSource ? "制作中: " + owner.VisualSource.name : "LyricPerformanceが未選択です", EditorStyles.miniLabel);
            owner.DrawVisualModeButtons();
            if (!owner.DrawVisualStatus()) return;
            owner.DrawVisualTransport();
            owner.DrawVisualAudio();
            owner.DrawSelectedLineSummary();
            LyricShowWindow.DrawVisualZoom(ref zoom, ref pan);
            foldPost = EditorGUILayout.Foldout(foldPost, "ポストプロセス（AI Directorと共通）", true);
            if (foldPost) owner.DrawVisualPostEffects();
            Rect rect = GUILayoutUtility.GetRect(100f, 160f, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            owner.HandleVisualInput(rect, ref zoom, ref pan);
            if (Event.current.type == EventType.Repaint && owner.VisualPrepared)
            {
                if (renderer == null) renderer = new PreviewRenderUtility();
                owner.RenderVisualTo(renderer, profilePreview, bloom, rect, zoom, pan);
            }
        }
    }
}
