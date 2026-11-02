using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace LyricParticleLive
{
    // AI Director 「演出の希望」 V1: the overall image, the song's development, reference recipes from the Motion Knowledge
    // Library (natural-language hints only) and a light loudness analysis of the AudioClip. All of it only feeds the
    // copy-and-paste prompt; the show/1 JSON format, validation and apply are unchanged.
    public sealed partial class LyricShowWindow
    {
        [SerializeField] string flow = "";
        [SerializeField] List<string> recipeIds = new List<string>();
        [SerializeField] bool musicAnalysisOff;
        [SerializeField] bool foldWishExtras, foldMusicSections;

        [NonSerialized] bool recipePickerOpen;
        [NonSerialized] string recipeSearch = "", recipeDetail = "";
        [NonSerialized] Vector2 recipeScroll;
        [NonSerialized] MotionKnowledgeDocument recipeLibrary;
        [NonSerialized] string recipeLibraryIssue;
        [NonSerialized] DateTime recipeLibraryStamp;

        // Analysis results are kept per clip for the editor session (never recomputed on repaint).
        static readonly Dictionary<string, MusicAnalysis> MusicCache = new Dictionary<string, MusicAnalysis>();
        [NonSerialized] string musicError;

        // ---------- 演出の希望 ----------

        void DrawWishes()
        {
            BeginCard("演出の希望", "AIへのプロンプトに入ります。どれも任意です。");
            GUILayout.Label("曲全体のイメージ", Ui.RowLabel);
            impression = Placeholder(EditorGUILayout.TextArea(impression ?? "", GUILayout.MinHeight(40)), impression, "例: 幻想的で透明感のあるライブ。青白い光を中心にしたい");
            GUILayout.Space(4);
            GUILayout.Label("曲の展開・メリハリ", Ui.RowLabel);
            flow = Placeholder(EditorGUILayout.TextArea(flow ?? "", GUILayout.MinHeight(40)), flow, "例: 最初は静かに、サビで激しくカッコよく。最後は余韻を残したい（時刻の指定は不要です）");
            GUILayout.Space(4);
            DrawRecipeChips();
            GUILayout.Space(4);
            GUILayout.Label("避けたい演出", Ui.RowLabel);
            avoid = Placeholder(EditorGUILayout.TextArea(avoid ?? "", GUILayout.MinHeight(24)), avoid, "例: 激しい点滅、視界をふさぐ大きな文字");
            GUILayout.Space(4);
            foldWishExtras = EditorGUILayout.Foldout(foldWishExtras, "曲の情報・その他の希望（任意）" + (string.IsNullOrWhiteSpace(wishes) ? "" : "　● その他の希望あり"), true);
            if (foldWishExtras)
            {
                EditorGUILayout.BeginVertical(Ui.Inset);
                title = EditorGUILayout.TextField("曲名", title);
                artist = EditorGUILayout.TextField("アーティスト", artist);
                genre = EditorGUILayout.TextField("ジャンルの目安", genre);
                bpm = Mathf.Max(0, EditorGUILayout.FloatField("BPM（わかる場合のみ・未検証として扱う）", bpm));
                GUILayout.Label("その他の演出の希望（自由記述）", Ui.PropLabel);
                wishes = EditorGUILayout.TextArea(wishes ?? "", GUILayout.MinHeight(36));
                audioAttached = EditorGUILayout.ToggleLeft("音源ファイルもAIへ添付する予定（聴けた場合だけ、聴いた事実をAIが書けます）", audioAttached);
                EditorGUILayout.BeginHorizontal();
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("Motion Knowledge Library（管理画面）を開く", GUILayout.Width(260))) LyricMotionKnowledgeWindow.Open();
                EditorGUILayout.EndHorizontal();
                EditorGUILayout.EndVertical();
            }
            EndCard();
            DrawMusicAnalysisCard();
        }

        // IMGUI has no placeholder: show the example as a muted label inside an empty field.
        static string Placeholder(string value, string before, string example)
        {
            if (string.IsNullOrEmpty(before) && string.IsNullOrEmpty(value) && Event.current.type == EventType.Repaint)
            {
                Rect r = GUILayoutUtility.GetLastRect();
                GUI.Label(new Rect(r.x + 4, r.y + 2, r.width - 8, 16), example, Ui.Muted);
            }
            return value;
        }

        string PromptInputsSummary()
        {
            int recipes = SelectedRecipes().Count;
            var a = CurrentMusicAnalysis();
            string music = a == null ? "楽曲解析なし" : musicAnalysisOff ? "楽曲解析 OFF" : "楽曲解析 ON";
            return "反映される希望: イメージ" + (string.IsNullOrWhiteSpace(impression) ? "なし" : "あり") + " / 展開" + (string.IsNullOrWhiteSpace(flow) ? "なし" : "あり")
                + " / 参考レシピ " + recipes + " 件 / " + music;
        }

        // ---------- recipes (read-only use of the Motion Knowledge Library) ----------

        // The saved library JSON when it exists, otherwise the starter recipes (the same rule as the library window).
        // Reloaded when the file changes; a broken file is reported and no recipe is offered (nothing is written).
        MotionKnowledgeDocument RecipeLibrary()
        {
            string path = LyricMotionKnowledgeWindow.AbsolutePath();
            DateTime stamp = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
            if (recipeLibrary != null && stamp == recipeLibraryStamp) return recipeLibrary;
            recipeLibraryStamp = stamp; recipeLibraryIssue = null;
            try { recipeLibrary = File.Exists(path) ? LyricMotionKnowledge.Deserialize(File.ReadAllText(path)) : LyricMotionKnowledgeSeeds.Create(); }
            catch (Exception ex) { recipeLibrary = new MotionKnowledgeDocument(); recipeLibraryIssue = "ライブラリを読み込めません（" + ex.Message + "）。管理画面で確認してください。"; }
            return recipeLibrary;
        }

        List<MotionRecipe> SelectedRecipes()
        {
            var lib = RecipeLibrary();
            return recipeIds.Select(id => lib.recipes.FirstOrDefault(r => r != null && r.id == id)).Where(r => r != null).ToList();
        }

        List<string> SelectedRecipeGuidance()
        {
            var lib = RecipeLibrary();
            return SelectedRecipes().Select(r => LyricMotionKnowledge.ForAiDirector(r, lib)).ToList();
        }

        void DrawRecipeChips()
        {
            var lib = RecipeLibrary();
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label(new GUIContent("参考にしたい演出", "選んだレシピはAIへの参考情報です。全行に適用されるわけではなく、AIが曲に合う場面で参考にします。"), Ui.RowLabel);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button(recipePickerOpen ? "閉じる" : "＋ 演出レシピを選ぶ", GUILayout.Width(150))) { recipePickerOpen = !recipePickerOpen; GUI.FocusControl(null); }
            EditorGUILayout.EndHorizontal();
            if (recipeIds.Count == 0 && !recipePickerOpen) GUILayout.Label("未選択（選ばなくてもAI演出は作れます）", Ui.Muted);
            string remove = null;
            foreach (string id in recipeIds)
            {
                var r = lib.recipes.FirstOrDefault(x => x != null && x.id == id);
                EditorGUILayout.BeginHorizontal(Ui.Inset);
                GUILayout.Label(r != null ? r.title : "見つからないレシピ（削除済み・プロンプトには入りません）", r != null ? Ui.RowText : Ui.Muted);
                if (r != null && !string.IsNullOrEmpty(r.family)) GUILayout.Label(r.family, Ui.Muted, GUILayout.Width(150));
                if (GUILayout.Button(new GUIContent("×", "選択を解除"), GUILayout.Width(22))) remove = id;
                EditorGUILayout.EndHorizontal();
            }
            if (remove != null) { recipeIds.Remove(remove); promptResult = null; SaveDraft(); }
            if (recipePickerOpen) DrawRecipePicker(lib);
        }

        void DrawRecipePicker(MotionKnowledgeDocument lib)
        {
            EditorGUILayout.BeginVertical(Ui.Inset);
            if (recipeLibraryIssue != null) EditorGUILayout.HelpBox(recipeLibraryIssue, MessageType.Warning);
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label("検索", GUILayout.Width(32));
            recipeSearch = EditorGUILayout.TextField(recipeSearch ?? "");
            using (new EditorGUI.DisabledScope(recipeIds.Count == 0))
                if (GUILayout.Button("すべて解除", GUILayout.Width(80))) { recipeIds.Clear(); promptResult = null; SaveDraft(); }
            EditorGUILayout.EndHorizontal();
            string q = (recipeSearch ?? "").Trim();
            var list = lib.recipes.Where(r => r != null && !string.IsNullOrEmpty(r.id) && (q.Length == 0
                || Contains(r.title, q) || Contains(r.family, q) || Contains(r.intention, q) || Contains(r.motion, q) || Contains(r.particles, q))).ToList();
            if (list.Count == 0) GUILayout.Label(lib.recipes.Count == 0 ? "レシピがありません。管理画面で追加できます。" : "一致するレシピがありません。", Ui.Note);
            recipeScroll = EditorGUILayout.BeginScrollView(recipeScroll, GUILayout.MaxHeight(260));
            foreach (var r in list)
            {
                bool on = recipeIds.Contains(r.id);
                EditorGUILayout.BeginHorizontal();
                bool next = EditorGUILayout.ToggleLeft(r.title, on, GUILayout.MinWidth(120));
                GUILayout.FlexibleSpace();
                if (GUILayout.Button(recipeDetail == r.id ? "閉じる" : "詳細", EditorStyles.miniButton, GUILayout.Width(44))) recipeDetail = recipeDetail == r.id ? "" : r.id;
                EditorGUILayout.EndHorizontal();
                if (next != on) { if (next) recipeIds.Add(r.id); else recipeIds.Remove(r.id); promptResult = null; SaveDraft(); }
                string summary = Short(!string.IsNullOrWhiteSpace(r.intention) ? r.intention : r.motion, 90);
                if (summary.Length > 0) GUILayout.Label("　" + summary, Ui.Note);
                if (recipeDetail == r.id)
                {
                    EditorGUILayout.BeginVertical(Ui.Inset);
                    if (!string.IsNullOrWhiteSpace(r.family)) Prop("系統", r.family);
                    if (!string.IsNullOrWhiteSpace(r.motion)) Prop("動き", r.motion);
                    if (!string.IsNullOrWhiteSpace(r.typography)) Prop("文字", r.typography);
                    if (!string.IsNullOrWhiteSpace(r.particles)) Prop("粒子", r.particles);
                    if (!string.IsNullOrWhiteSpace(r.timing)) Prop("タイミング", r.timing);
                    if (!string.IsNullOrWhiteSpace(r.safety)) Prop("VR安全", r.safety);
                    Prop("対応状況", r.capability + " / " + r.status);
                    EditorGUILayout.EndVertical();
                }
            }
            EditorGUILayout.EndScrollView();
            if (recipeIds.Count > LyricShowPrompt.MaxRecipes) GUILayout.Label("プロンプトには最初の " + LyricShowPrompt.MaxRecipes + " 件だけが入ります。", Ui.Changed);
            EditorGUILayout.EndVertical();
        }

        static bool Contains(string text, string q) { return !string.IsNullOrEmpty(text) && text.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0; }
        static string Short(string s, int max) { s = (s ?? "").Trim().Replace("\r", " ").Replace("\n", " "); return s.Length > max ? s.Substring(0, max - 1) + "…" : s; }

        // ---------- music analysis ----------

        static string MusicKey(AudioClip clip)
        {
            string guid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(clip));
            return (string.IsNullOrEmpty(guid) ? clip.name : guid) + "|" + clip.samples + "|" + clip.channels + "|" + clip.frequency;
        }

        AudioClip AnalysisClip(out float offset)
        {
            offset = 0f;
            var music = performance ? VisualMusicTrack() : null;
            if (music == null) return null;
            offset = music.timeOffset;
            return MusicOf(music.song);
        }

        MusicAnalysis CurrentMusicAnalysis()
        {
            float offset; var clip = AnalysisClip(out offset);
            MusicAnalysis a;
            if (!clip || !MusicCache.TryGetValue(MusicKey(clip), out a)) return null;
            a.Offset = offset;
            return a;
        }

        string PromptMusicSummary()
        {
            if (musicAnalysisOff) return "";
            var a = CurrentMusicAnalysis();
            return a == null ? "" : LyricMusicAnalysis.PromptSummary(a);
        }

        void DrawMusicAnalysisCard()
        {
            BeginCard("楽曲解析（任意）");
            float offset; var clip = AnalysisClip(out offset);
            var a = CurrentMusicAnalysis();
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label(!clip ? "音源（AudioClip）が未設定です" : a == null ? "未解析: " + clip.name : "解析済み: " + clip.name + (a.Approximate ? "（近似）" : ""), a == null ? Ui.Muted : Ui.StatusOk);
            GUILayout.FlexibleSpace();
            using (new EditorGUI.DisabledScope(!clip))
                if (GUILayout.Button(a == null ? "楽曲を解析" : "再解析", GUILayout.Width(100), GUILayout.Height(22))) AnalyzeMusic(clip);
            EditorGUILayout.EndHorizontal();
            if (musicError != null) EditorGUILayout.HelpBox(musicError, MessageType.Warning);
            if (a != null)
            {
                bool on = EditorGUILayout.ToggleLeft("AIプロンプトに含める", !musicAnalysisOff);
                if (on == musicAnalysisOff) { musicAnalysisOff = !on; promptResult = null; SaveDraft(); }
                DrawMusicGraph(a);
                foldMusicSections = EditorGUILayout.Foldout(foldMusicSections, "区間ごとの説明（" + a.Segments.Count + "）", true);
                if (foldMusicSections)
                {
                    foreach (var s in a.Segments)
                        Prop(LyricMusicAnalysis.Clock(s.Start + a.Offset) + "〜" + LyricMusicAnalysis.Clock(s.End + a.Offset), LyricMusicAnalysis.Describe(s));
                    if (a.Changes.Count > 0)
                        Prop("急な変化の候補", string.Join(", ", a.Changes.Select(c => LyricMusicAnalysis.Clock(c.Time + a.Offset) + (c.Direction > 0 ? "↑" : "↓")).ToArray()));
                    GUILayout.Label("音量の変化だけを見た推定です（サビや雰囲気の判定ではありません）。方法: " + a.Source
                        + (a.Approximate ? "（RMSではなくピークからの近似）" : "") + (float.IsNaN(a.RmsDb) ? "" : "　全体RMS " + a.RmsDb.ToString("0.0") + " dBFS") + "　ピーク " + a.PeakDb.ToString("0.0") + " dBFS", Ui.Note);
                }
            }
            EndCard();
        }

        void DrawMusicGraph(MusicAnalysis a)
        {
            Rect r = GUILayoutUtility.GetRect(100f, 64f, GUILayout.ExpandWidth(true), GUILayout.Height(64));
            if (Event.current.type != EventType.Repaint || a.Energy.Length == 0) return;
            EditorGUI.DrawRect(r, new Color(.035f, .045f, .075f));
            var levelColors = new[] { new Color(.3f, .5f, .9f, .18f), new Color(.6f, .5f, .95f, .18f), new Color(1f, .5f, .35f, .2f) };
            float dur = Mathf.Max(a.Duration, a.Window);
            foreach (var s in a.Segments)
                EditorGUI.DrawRect(new Rect(r.x + s.Start / dur * r.width, r.y, Mathf.Max(1f, (s.End - s.Start) / dur * r.width), r.height), levelColors[Mathf.Clamp(s.Level, 0, 2)]);
            int width = Mathf.Max(1, (int)r.width);
            for (int px = 0; px < width; px++)
            {
                int i = Mathf.Min(a.Energy.Length - 1, (int)((float)px / width * a.Energy.Length));
                float h = a.Energy[i] * (r.height - 4);
                EditorGUI.DrawRect(new Rect(r.x + px, r.yMax - 2 - h, 1, h), new Color(.25f, .72f, .85f, .7f));
                float sm = a.Smooth[i] * (r.height - 4);
                EditorGUI.DrawRect(new Rect(r.x + px, r.yMax - 3 - sm, 1, 2), new Color(1f, .8f, .4f, .9f));
            }
            foreach (var c in a.Changes)
                EditorGUI.DrawRect(new Rect(r.x + c.Time / dur * r.width, r.y, 1, r.height), c.Direction > 0 ? new Color(1f, .4f, .3f, .8f) : new Color(.4f, .7f, 1f, .8f));
        }

        // Reads the clip without touching it or its import settings:
        // 1) samples via AudioClip.GetData when the clip is Decompress On Load (RMS, all channels);
        // 2) otherwise Unity's cached waveform (peak envelope, an approximation) through LyricWaveform.
        void AnalyzeMusic(AudioClip clip)
        {
            musicError = null;
            MusicAnalysis result = null;
            string sampleIssue = null;
            try
            {
                var importer = AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(clip)) as AudioImporter;
                bool decompressed = importer == null || importer.defaultSampleSettings.loadType == AudioClipLoadType.DecompressOnLoad;
                if (decompressed)
                {
                    if (clip.loadState != AudioDataLoadState.Loaded) clip.LoadAudioData();
                    if (clip.loadState == AudioDataLoadState.Loaded) result = ReadSamples(clip, out sampleIssue);
                    else sampleIssue = "音源を読み込み中です。";
                }
                if (result == null)
                {
                    var wave = LyricWaveform.For(clip);
                    result = LyricMusicAnalysis.FromEnvelope(wave.peaks, clip.length, wave.source + "（ピーク包絡）");
                }
            }
            catch (Exception ex)
            {
                musicError = "解析できませんでした: " + ex.Message + (sampleIssue != null ? "（" + sampleIssue + "）" : "") + "　音源とImport設定は変更していません。";
                return;
            }
            finally { EditorUtility.ClearProgressBar(); }
            MusicCache[MusicKey(clip)] = result;
            promptResult = null;
            Say("楽曲を解析しました（" + result.Segments.Count + " 区間）。プロンプトを再生成すると反映されます。", MessageType.Info);
        }

        static MusicAnalysis ReadSamples(AudioClip clip, out string issue)
        {
            issue = null;
            var acc = new LyricMusicAnalysis.Accumulator(clip.channels, clip.frequency);
            const int chunkFrames = 16384;
            var data = new float[Mathf.Min(chunkFrames, clip.samples) * clip.channels];
            for (int offset = 0; offset < clip.samples; offset += chunkFrames)
            {
                int frames = Mathf.Min(chunkFrames, clip.samples - offset);
                if (frames < chunkFrames) data = new float[frames * clip.channels];
                if (!clip.GetData(data, offset)) { issue = "サンプルを取得できません"; return null; }
                acc.Add(data, frames);
                if ((offset / chunkFrames) % 64 == 0) EditorUtility.DisplayProgressBar("楽曲を解析", clip.name, (float)offset / clip.samples);
            }
            return acc.Finish("音声サンプル（GetData）");
        }
    }
}
