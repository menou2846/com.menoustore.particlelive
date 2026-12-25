using UnityEditor;
using UnityEngine;

namespace LyricParticleLive
{
    // The only picture of the AI Director preview ("4 手動仕上げ" in AI Director edits; this window shows and plays).
    // It owns nothing but its own view (camera size, pan, render target, PPS helpers): the rigs, clock, AudioPreview and
    // post-process settings all belong to the open LyricShowWindow, so edits made there show here at once, there is only one
    // sound, and the play position is shared. Closing this window never touches songs, directions or the AI Director draft.
    public sealed class LyricShowPreviewWindow : EditorWindow
    {
        float zoom = LyricShowWindow.DefaultZoom;
        Vector2 pan;
        bool foldPost = true;
        int seenPostMode = -1;
        PreviewRenderUtility renderer;
        readonly LyricProfilePreview profilePreview = new LyricProfilePreview();
        readonly LyricPreviewBloom bloom = new LyricPreviewBloom();

        [MenuItem("Meno Tools/Lyric Particle Live/AI Director ライブプレビュー（別ウィンドウ）", false, 101)]
        public static void Open()
        {
            if (!LyricLicense.Require()) return;
            var w = GetWindow<LyricShowPreviewWindow>("AI Director Preview");
            w.minSize = new Vector2(360, 300);
            w.Show();
            w.Repaint();
        }

        internal static bool IsOpen { get { return HasOpenInstances<LyricShowPreviewWindow>(); } }

        internal static void RepaintOpen()
        {
            if (!IsOpen) return;
            foreach (var w in Resources.FindObjectsOfTypeAll<LyricShowPreviewWindow>()) if (w) w.Repaint();
        }

        void OnDisable()
        {
            // No picture left: do not keep the music playing. The preview state itself stays in AI Director.
            var owner = LyricShowWindow.Instance;
            if (owner) owner.PauseVisual();
            ReleaseRenderHelpers();
            if (renderer != null) renderer.Cleanup();
            renderer = null;
        }

        void ReleaseRenderHelpers()
        {
            profilePreview.Dispose();
            bloom.Dispose();
        }

        void OnGUI()
        {
            if (LyricLicense.DrawGate()) return;
            var owner = LyricShowWindow.Instance;
            if (!owner)
            {
                EditorGUILayout.HelpBox("AI Directorが開かれていません。このウィンドウはAI Directorで制作中の演出を表示します。", MessageType.Info);
                if (GUILayout.Button("AI Directorを開く", GUILayout.Height(26))) LyricShowWindow.Open();
                return;
            }
            // Same release rule as the former embedded preview when the post-process mode changes.
            if (owner.VisualPostMode != seenPostMode)
            {
                if (seenPostMode >= 0) { profilePreview.Dispose(); if (owner.VisualPostMode != 1) bloom.Dispose(); }
                seenPostMode = owner.VisualPostMode;
            }
            EditorGUILayout.LabelField(owner.VisualSource ? "制作中: " + owner.VisualSource.name : "LyricPerformanceが未選択です", EditorStyles.miniLabel);
            owner.DrawVisualModeButtons();
            EditorGUI.BeginChangeCheck();
            foldPost = EditorGUILayout.Foldout(foldPost, "ポストプロセス", true);
            if (foldPost) owner.DrawVisualPostEffects();
            if (EditorGUI.EndChangeCheck()) owner.SaveDraftFromPreview();
            if (!owner.DrawVisualStatus()) return;
            owner.DrawVisualTransport();
            owner.DrawVisualAudio();
            owner.DrawSelectedLineSummary();
            LyricShowWindow.DrawVisualZoom(ref zoom, ref pan);
            string gpu = owner.VisualGpuStatus();
            EditorGUILayout.LabelField(gpu != null
                ? gpu + "。観客側からの透視カメラで表示します。Particle Fusion（Particle System）・Spatial FX・ワールドのポストプロセスは再現しません。"
                : "簡易プレビュー: 歌詞の時間・文字モーションのみ（Typography・残像（Echo）・HDR色・シェーダー粒子・Particle Fusion・Spatial FXは再現しません）。", EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.LabelField("ホイール: ズーム（カーソル中心）　右／中ドラッグ・Alt+左ドラッグ: パン", EditorStyles.miniLabel);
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
