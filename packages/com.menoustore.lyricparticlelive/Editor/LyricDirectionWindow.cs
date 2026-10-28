using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace LyricParticleLive
{
    // JSON export / import with validation and a before/after diff. Never calls any AI service and never writes
    // anywhere except the file the user picks. Apply is all-or-nothing and goes through the normal Unity Undo stack.
    public sealed class LyricDirectionWindow : EditorWindow
    {
        const int MaxRows = 300;

        LyricSong song;
        [NonSerialized] string json = "";
        [NonSerialized] DirectionParseResult parsed;
        [NonSerialized] DirectionPlan plan;
        [NonSerialized] string checkedJson, status;
        [NonSerialized] LyricSong checkedSong;
        [NonSerialized] MessageType statusType = MessageType.Info;
        Vector2 inputScroll, diffScroll, mainScroll, promptScroll;

        // AI prompt (copy & paste workflow; nothing is sent anywhere)
        [SerializeField] string aiRequest = "";
        [SerializeField] bool aiWhole = true, aiFoldout = true;
        [SerializeField] int aiFirst = 1, aiLast = 1; // 1-based in the UI
        [NonSerialized] string prompt;
        [NonSerialized] DirectionPromptResult promptResult;
        [NonSerialized] DirectionPromptRequest scopeRequest;
        [SerializeField] bool restrictToScope = true;

        [MenuItem("Meno Tools/Lyric Particle Live/詳細ツール/演出JSON（書き出し・取り込み）",false,200)]
        public static void Open()
        {
            var window = GetWindow<LyricDirectionWindow>("演出JSON");
            window.minSize = new Vector2(520, 460);
            window.Show();
        }

        void OnEnable() { minSize = new Vector2(520, 460); Undo.undoRedoPerformed += OnUndo; }
        void OnDisable() { Undo.undoRedoPerformed -= OnUndo; }
        void OnUndo() { Invalidate(); Repaint(); }

        void Invalidate() { parsed = null; plan = null; checkedJson = null; checkedSong = null; }

        void Say(string message, MessageType type) { status = message; statusType = type; }

        void OnGUI()
        {
            if (!song)
            {
                var open = Resources.FindObjectsOfTypeAll<LyricLiveWindow>().FirstOrDefault(w => w.Song);
                if (open) song = open.Song;
            }
            mainScroll = EditorGUILayout.BeginScrollView(mainScroll);
            EditorGUI.BeginChangeCheck();
            song = (LyricSong)EditorGUILayout.ObjectField("歌詞プロジェクト", song, typeof(LyricSong), false);
            if (EditorGUI.EndChangeCheck()) Invalidate();
            EditorGUILayout.HelpBox("現在の演出設定をJSONで書き出し、編集または他ツールで作成したJSONを検証・差分確認してから適用します。AI通信は行いません。指定した項目だけを変更し、歌詞・時刻・フォントは変更しません。", MessageType.None);

            DrawAi();

            GUILayout.Space(6);
            GUILayout.Label("2. 演出JSONの書き出し・取り込み", EditorStyles.boldLabel);
            using (new EditorGUI.DisabledScope(!song))
            {
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("JSONファイルに書き出し…")) Guard(ExportFile);
                if (GUILayout.Button("クリップボードにコピー")) Guard(ExportClipboard);
                EditorGUILayout.EndHorizontal();
            }

            GUILayout.Space(4);
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label("取り込むJSON（AIの回答を貼り付け可）", EditorStyles.boldLabel);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("ファイルを読み込み…", GUILayout.Width(150))) Guard(LoadFile);
            EditorGUILayout.EndHorizontal();
            inputScroll = EditorGUILayout.BeginScrollView(inputScroll, GUILayout.MinHeight(110), GUILayout.MaxHeight(190));
            json = EditorGUILayout.TextArea(json, GUILayout.ExpandHeight(true));
            EditorGUILayout.EndScrollView();

            if (scopeRequest != null && !scopeRequest.WholeSong)
            {
                EditorGUI.BeginChangeCheck();
                restrictToScope = EditorGUILayout.ToggleLeft("生成したプロンプトの対象範囲（" + (scopeRequest.FirstLine + 1) + "〜" + (scopeRequest.LastLine + 1) + "行）外の変更と共通設定を拒否", restrictToScope);
                if (EditorGUI.EndChangeCheck()) Invalidate();
            }
            using (new EditorGUI.DisabledScope(!song || string.IsNullOrWhiteSpace(json)))
                if (GUILayout.Button("検証して差分を表示", GUILayout.Height(26))) Guard(Validate);

            if (!string.IsNullOrEmpty(status)) EditorGUILayout.HelpBox(status, statusType);
            bool fresh = checkedJson == json && checkedSong == song;
            if (!fresh && (parsed != null || plan != null))
                EditorGUILayout.HelpBox("入力または対象が変わりました。「検証して差分を表示」をやり直してください。", MessageType.Warning);
            DrawResult(fresh);
            EditorGUILayout.EndScrollView();
        }

        void DrawAi()
        {
            aiFoldout = EditorGUILayout.Foldout(aiFoldout, "1. AIに演出を依頼するプロンプトを作る（コピー＆ペースト方式）", true);
            if (!aiFoldout) return;
            EditorGUILayout.HelpBox("このツールはAIに接続しません。生成したプロンプトを自分でコピーし、ClaudeなどのAIに貼り付けてください。プロンプトには歌詞・時刻・BPM・現在の演出設定が含まれるため、貼り付ける前に内容を確認してください。AIは音源を聴いていません。返ってきたJSONを下の欄に貼り付けて検証・差分確認・適用します。", MessageType.Info);
            GUILayout.Label("演出の希望（自由な日本語）");
            aiRequest = EditorGUILayout.TextArea(aiRequest ?? "", GUILayout.MinHeight(64));
            aiWhole = EditorGUILayout.Popup("対象範囲", aiWhole ? 0 : 1, new[] { "楽曲全体", "指定した行の範囲" }) == 0;
            int count = song ? Mathf.Max(1, song.lines.Count) : 1;
            if (!aiWhole)
            {
                EditorGUILayout.BeginHorizontal();
                aiFirst = Mathf.Clamp(EditorGUILayout.IntField("開始行（1〜" + count + "）", aiFirst), 1, count);
                aiLast = Mathf.Clamp(EditorGUILayout.IntField("終了行", aiLast), 1, count);
                EditorGUILayout.EndHorizontal();
                EditorGUILayout.HelpBox("範囲外の歌詞・設定は、プロンプトに含めず、AIにも変更しないよう指示します。", MessageType.None);
            }
            using (new EditorGUI.DisabledScope(!song))
                if (GUILayout.Button("プロンプトを生成", GUILayout.Height(24))) Guard(GeneratePrompt);
            if (promptResult == null) return;
            foreach (string e in promptResult.Errors) EditorGUILayout.HelpBox(e, MessageType.Error);
            foreach (string w in promptResult.Warnings) EditorGUILayout.HelpBox(w, MessageType.Warning);
            if (prompt == null) return;
            promptScroll = EditorGUILayout.BeginScrollView(promptScroll, GUILayout.Height(130));
            EditorGUILayout.SelectableLabel(prompt, EditorStyles.textArea, GUILayout.Height(Mathf.Min(8000, 15 * (prompt.Split('\n').Length + 1))));
            EditorGUILayout.EndScrollView();
            if (GUILayout.Button("プロンプトをコピー（" + prompt.Length + " 文字）", GUILayout.Height(24)))
            {
                EditorGUIUtility.systemCopyBuffer = prompt;
                Say("プロンプトをクリップボードにコピーしました。AIに貼り付けて、返ってきたJSONを下の欄に貼り付けてください。", MessageType.Info);
            }
        }

        void GeneratePrompt()
        {
            var request = new DirectionPromptRequest { Request = aiRequest, WholeSong = aiWhole, FirstLine = aiFirst - 1, LastLine = aiLast - 1 };
            promptResult = LyricDirectionPrompt.Build(song, request);
            prompt = promptResult.Ok ? promptResult.Text : null;
            scopeRequest = promptResult.Ok ? request : null;
            Invalidate();
        }

        void DrawResult(bool fresh)
        {
            if (parsed == null) return;
            if (!parsed.Ok)
            {
                GUILayout.Label("検証エラー（" + parsed.Errors.Count + "件）— 何も適用されません", EditorStyles.boldLabel);
                diffScroll = EditorGUILayout.BeginScrollView(diffScroll);
                foreach (string e in parsed.Errors) EditorGUILayout.HelpBox(e, MessageType.Error);
                EditorGUILayout.EndScrollView();
                return;
            }
            if (plan == null) return;
            if (plan.Errors.Count > 0)
            {
                GUILayout.Label("歌詞・値の検証エラー（" + plan.Errors.Count + "件）— 何も適用されません", EditorStyles.boldLabel);
                diffScroll = EditorGUILayout.BeginScrollView(diffScroll);
                foreach (string e in plan.Errors) EditorGUILayout.HelpBox(e, MessageType.Error);
                EditorGUILayout.EndScrollView();
                return;
            }

            GUILayout.Label("変更 " + plan.Changes.Count + " 件 / 変更なし " + plan.UnchangedCount + " 件", EditorStyles.boldLabel);
            if (!string.IsNullOrEmpty(parsedNotes())) EditorGUILayout.HelpBox("notes: " + parsedNotes(), MessageType.None);
            diffScroll = EditorGUILayout.BeginScrollView(diffScroll);
            foreach (string w in plan.Warnings) EditorGUILayout.HelpBox(w, MessageType.Warning);
            int shown = Mathf.Min(MaxRows, plan.Changes.Count);
            for (int i = 0; i < shown; i++)
            {
                var c = plan.Changes[i];
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                EditorGUILayout.LabelField(c.Scope + "  ›  " + c.Field, EditorStyles.boldLabel);
                EditorGUILayout.LabelField(c.Before + "   →   " + c.After, EditorStyles.wordWrappedLabel);
                EditorGUILayout.EndVertical();
            }
            if (plan.Changes.Count > shown) EditorGUILayout.LabelField("ほか " + (plan.Changes.Count - shown) + " 件（適用はすべて対象です）");
            EditorGUILayout.EndScrollView();

            using (new EditorGUI.DisabledScope(!fresh || !plan.CanApply))
                if (GUILayout.Button("この内容を適用（Undo可）", GUILayout.Height(30))) Guard(Apply);
        }

        string parsedNotes() { return parsed != null && parsed.Doc != null ? parsed.Doc.Notes : null; }

        void Guard(Action action)
        {
            try { action(); }
            catch (Exception ex) { Debug.LogException(ex); Say(ex.GetBaseException().Message, MessageType.Error); }
        }

        void Validate()
        {
            checkedJson = json; checkedSong = song;
            parsed = LyricDirectionSchema.Parse(LyricDirectionPrompt.ExtractJson(json));
            plan = parsed.Ok ? LyricDirectionPlanner.Plan(song, parsed.Doc) : null;
            // Range-limited prompt: refuse answers that touch common or lines outside the requested range.
            if (plan != null && restrictToScope && scopeRequest != null && !scopeRequest.WholeSong)
            {
                plan.Errors.AddRange(LyricDirectionPrompt.CheckScope(parsed.Doc, scopeRequest));
                if (plan.Errors.Count > 0) plan.Changes.Clear();
            }
            if (!parsed.Ok) Say("JSONの形式に問題があります。", MessageType.Error);
            else if (plan.Errors.Count > 0) Say("対象の歌詞プロジェクトと一致しない、または不正な値があります。", MessageType.Error);
            else if (plan.Changes.Count == 0) Say("現在の設定との差はありません。", MessageType.Info);
            else Say("検証に成功しました。差分を確認して適用してください。", MessageType.Info);
        }

        void Apply()
        {
            if (checkedJson != json || checkedSong != song || parsed == null || !parsed.Ok) { Say("先に検証してください。", MessageType.Warning); return; }
            if (!EditorUtility.DisplayDialog("演出JSONを適用", plan.Changes.Count + " 件の変更を「" + song.name + "」に適用します。Ctrl+Zで元に戻せます。", "適用", "キャンセル")) return;
            var target = song;
            var result = LyricDirectionPlanner.ApplyChecked(target, parsed.Doc, () => Undo.RecordObject(target, "Apply lyric direction JSON"));
            if (!result.CanApply)
            {
                plan = result;
                Say("適用できませんでした。何も変更していません。", MessageType.Error);
                return;
            }
            EditorUtility.SetDirty(target);
            foreach (var window in Resources.FindObjectsOfTypeAll<LyricLiveWindow>())
            {
                if (window.Song != target) continue;
                if (window.Rig != null) window.RefreshPreview();
                window.Repaint();
            }
            plan = LyricDirectionPlanner.Plan(target, parsed.Doc);
            Say(result.Changes.Count + " 件を適用しました。Ctrl+Zで元に戻せます。保存はプロジェクトの保存（Ctrl+S）で行われます。", MessageType.Info);
        }

        void ExportFile()
        {
            string text = LyricDirectionPlanner.Export(song);
            string name = string.IsNullOrEmpty(song.name) ? "lyrics" : song.name;
            string path = EditorUtility.SaveFilePanel("演出JSONの書き出し", "", name + "_direction", "json");
            if (string.IsNullOrEmpty(path)) return;
            if (File.Exists(path) && !EditorUtility.DisplayDialog("上書きの確認", path + "\n既に存在します。上書きしますか？", "上書き", "キャンセル")) return;
            File.WriteAllText(path, text, new UTF8Encoding(false));
            Say("書き出しました: " + path, MessageType.Info);
        }

        void ExportClipboard()
        {
            EditorGUIUtility.systemCopyBuffer = LyricDirectionPlanner.Export(song);
            Say("クリップボードにコピーしました。", MessageType.Info);
        }

        void LoadFile()
        {
            string path = EditorUtility.OpenFilePanel("演出JSONを選択", "", "json,txt");
            if (string.IsNullOrEmpty(path)) return;
            if (new FileInfo(path).Length > LyricJsonReader.MaxLength) { Say("ファイルが大きすぎます（上限 2MB）。", MessageType.Error); return; }
            json = File.ReadAllText(path, Encoding.UTF8);
            Invalidate();
            Say("読み込みました: " + path + "\n「検証して差分を表示」を押してください。", MessageType.Info);
            GUI.FocusControl(null);
        }
    }
}
