using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace LyricParticleLive
{
    // Music & Lyrics AI Director (Phase C1A) window. Copy-and-paste workflow only: it builds a prompt, you give it to an AI yourself,
    // paste the JSON answer back, and review the plan. It never contacts any AI service and never reads or sends the audio.
    // Nothing is changed until "適用" is pressed; the apply is all-or-nothing and goes through the normal Unity Undo stack.
    public sealed class LyricMoodWindow : EditorWindow
    {
        const int MaxRows = 200;
        const string DemoFolder = "Assets/LyricLiveGenerated/MoodDemo";
        static readonly string[] FontCandidates = { "Yu Gothic", "Meiryo", "MS Gothic", "Hiragino Sans", "Noto Sans CJK JP", "Arial Unicode MS" };

        [SerializeField] LyricPerformance performance;
        [SerializeField] LyricSong singleSong;
        [SerializeField] LyricParticleFusionSettings settings;
        // D2: Spatial FX settings the ripple / magicCircle suggestions can be applied to (own approval, own Undo step)
        [SerializeField] LyricSpatialFxSettings spatialSettings;
        [SerializeField] bool spatialRemoveStale, spatialFoldout = true;
        [SerializeField] string songTitle = "", artist = "", genre = "", impression = "", wishes = "", avoid = "";
        [SerializeField] float userBpm;
        [SerializeField] bool audioAttached;
        [SerializeField] bool promptFoldout = true;
        [SerializeField] string json = "";
        [NonSerialized] List<bool> include = new List<bool>();
        [NonSerialized] string prompt, status, checkedJson, checkedSignature;
        [NonSerialized] DirectionPromptResult promptResult;
        [NonSerialized] MoodParseResult parsed;
        [NonSerialized] MoodPlan plan;
        // C1C review (advice only) and the fix-request prompt
        [NonSerialized] MoodReview review;
        [NonSerialized] HashSet<string> fixSelected = new HashSet<string>();
        [NonSerialized] DirectionPromptResult fixResult;
        [NonSerialized] string fixPrompt;
        [SerializeField] string fixNote = "";
        // C1D: Before / After comparison (read only). After is the JSON in the main input; applying it uses the normal apply button below.
        [SerializeField] string compareBefore = "";
        [SerializeField] bool compareFoldout = true;
        [NonSerialized] MoodCompare compare;
        [NonSerialized] string compareKey;
        Vector2 compareBeforeScroll, compareScroll;
        [SerializeField] bool noticesOnly, detailFoldout = true, reviewFoldout = true;
        Vector2 rowsScroll, fixScroll;
        [NonSerialized] MessageType statusType = MessageType.Info;
        Vector2 mainScroll, jsonScroll, promptScroll;

        [MenuItem("Meno Tools/Lyric Particle Live/詳細ツール/旧AI Director（mood/1）", false, 210)]
        public static void Open()
        {
            var window = GetWindow<LyricMoodWindow>("AI Director");
            window.minSize = new Vector2(560, 520);
            window.Show();
        }

        [MenuItem("Meno Tools/Lyric Particle Live/サンプル・検証/AI Director/デモを生成（4区間: 儚い→不安→解放→余韻）", false, 161)]
        static void CreateDemo() { CreateDemoCore(false); }

        [MenuItem("Meno Tools/Lyric Particle Live/サンプル・検証/AI Director/デモを生成（C1B: 対比と繰り返しサビ）", false, 162)]
        static void CreateDemoC1b() { CreateDemoCore(true); }

        [MenuItem("Meno Tools/Lyric Particle Live/サンプル・検証/AI Director/デモを生成（C1C: 約4分の長尺・8区間）", false, 163)]
        static void CreateDemoLong() { CreateDemoCore(false, true); }

        [MenuItem("Meno Tools/Lyric Particle Live/サンプル・検証/AI Director/デモを生成（C1D: 修正前 / 修正後の比較・約4分）", false, 164)]
        static void CreateDemoCompare()
        {
            var window = CreateDemoCore(false, true);
            if (window == null) return; // the demo was not created: keep the previous performance, JSON and settings untouched
            window.compareBefore = LyricMoodDemoData.LongDemoJson; window.json = LyricMoodDemoData.LongDemoJsonRevised; window.Invalidate();
            window.Say("比較用デモを入力しました（Before=第一稿 / After=改善案）。「Before と After を比較」を押してください。", MessageType.Info);
        }

        // Returns the window the demo was put into, or null when the demo could not be created (nothing is changed in the window then).
        static LyricMoodWindow CreateDemoCore(bool c1b, bool longDemo = false)
        {
            try
            {
                var installed = Font.GetOSInstalledFontNames();
                string font = FontCandidates.FirstOrDefault(f => installed.Contains(f));
                if (font == null) throw new InvalidOperationException("日本語表示できるOSフォントが見つかりません（" + string.Join(" / ", FontCandidates) + "）。");
                EnsureFolder(DemoFolder);
                // New assets in a new folder only: EPHEMERA*.asset and every existing asset stay untouched.
                string folder = AssetDatabase.GenerateUniqueAssetPath(DemoFolder + "/Demo");
                AssetDatabase.CreateFolder(DemoFolder, Path.GetFileName(folder));
                LyricSong english, japanese;
                var perf = longDemo ? LyricMoodDemoData.CreateLong(font, out english, out japanese) : c1b ? LyricMoodDemoData.CreateC1b(font, out english, out japanese) : LyricMoodDemoData.Create(font, out english, out japanese);
                AssetDatabase.CreateAsset(english, folder + (c1b ? "/MoodDemoC1b_EN.asset" : "/MoodDemo_EN.asset"));
                AssetDatabase.CreateAsset(japanese, folder + (c1b ? "/MoodDemoC1b_JA.asset" : "/MoodDemo_JA.asset"));
                AssetDatabase.CreateAsset(perf, folder + (c1b ? "/MoodDemoC1b.asset" : "/MoodDemo.asset"));
                var fusion = LyricParticleFusionSettings.CreateDefault();
                AssetDatabase.CreateAsset(fusion, folder + "/ParticleFusionSettings.asset");
                AssetDatabase.SaveAssets();
                var window = GetWindow<LyricMoodWindow>("AI Director");
                window.minSize = new Vector2(560, 520);
                window.performance = perf; window.singleSong = null; window.settings = fusion;
                window.json = longDemo ? LyricMoodDemoData.LongDemoJson : c1b ? LyricMoodDemoData.DemoJsonC1b : LyricMoodDemoData.DemoJson; window.include.Clear(); window.Invalidate();
                window.Say("デモを " + folder + " に作成しました。「検証してプレビュー」を押してください。", MessageType.Info);
                window.Show();
                return window;
            }
            catch (Exception ex) { Debug.LogException(ex); EditorUtility.DisplayDialog("AI Director デモ", ex.GetBaseException().Message, "OK"); return null; }
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }

        void OnEnable() { minSize = new Vector2(560, 520); Undo.undoRedoPerformed += OnUndo; }
        void OnDisable() { Undo.undoRedoPerformed -= OnUndo; }
        void OnUndo() { Invalidate(); Repaint(); }
        void Invalidate() { parsed = null; plan = null; review = null; fixResult = null; fixPrompt = null; checkedJson = null; checkedSignature = null; compare = null; compareKey = null; }
        void Say(string message, MessageType type) { status = message; statusType = type; }

        // ---------- targets ----------

        List<MoodTarget> AllTargets()
        {
            if (performance) return LyricMoodDirector.TargetsFrom(performance);
            var list = new List<MoodTarget>();
            if (singleSong) list.Add(new MoodTarget { Label = string.IsNullOrEmpty(singleSong.name) ? "Song" : singleSong.name, Song = singleSong });
            return list;
        }

        List<MoodTarget> SelectedTargets(List<MoodTarget> all)
        {
            while (include.Count < all.Count) include.Add(true);
            var list = new List<MoodTarget>();
            for (int i = 0; i < all.Count; i++) if (include[i]) list.Add(all[i]);
            return list;
        }

        // Changes whenever the user switches what the preview was made for.
        string Signature(List<MoodTarget> selected)
        {
            var sb = new StringBuilder();
            foreach (var t in selected) sb.Append(t.Song.GetInstanceID()).Append('@').Append(t.TimeOffset).Append(';');
            sb.Append(settings ? settings.GetInstanceID() : 0);
            return sb.ToString();
        }

        // ---------- GUI ----------

        void OnGUI()
        {
            mainScroll = EditorGUILayout.BeginScrollView(mainScroll);
            EditorGUILayout.HelpBox("この画面は mood/1（曲・歌詞の分析）の互換機能です。曲全体の演出を一括で作る正式な導線は「統合制作（show/1）」です。", MessageType.Warning);
            if (GUILayout.Button("統合制作（show/1）を開く")) LyricShowWindow.Open();
            EditorGUILayout.HelpBox("曲の雰囲気・歌詞の意味と感情・時間帯ごとの変化を、外部のAI（Geminiなど）に分析してもらい、その結果JSONからアバター周りの3D空間リリックと粒子（Particle Fusion）の演出を提案します。このツールはAIに接続せず、音源も読み取りません。プロンプトのコピーと、JSONの貼り付けは手動です。適用前にプレビューと差分を確認でき、適用はUndoできます。", MessageType.None);

            EditorGUI.BeginChangeCheck();
            performance = (LyricPerformance)EditorGUILayout.ObjectField("LyricPerformance（複数トラック）", performance, typeof(LyricPerformance), false);
            if (!performance) singleSong = (LyricSong)EditorGUILayout.ObjectField("または 歌詞プロジェクト1つ", singleSong, typeof(LyricSong), false);
            settings = (LyricParticleFusionSettings)EditorGUILayout.ObjectField("Particle Fusion設定（任意）", settings, typeof(LyricParticleFusionSettings), false);
            if (EditorGUI.EndChangeCheck()) { include.Clear(); Invalidate(); }

            var all = AllTargets();
            var selected = SelectedTargets(all);
            if (all.Count > 0)
            {
                GUILayout.Label("適用対象のトラック（チェックしたものだけが変更されます）", EditorStyles.miniBoldLabel);
                for (int i = 0; i < all.Count; i++)
                {
                    EditorGUI.BeginChangeCheck();
                    include[i] = EditorGUILayout.ToggleLeft(all[i].Label + "  —  " + all[i].Song.name + "（" + all[i].Song.lines.Count + "行 / 時刻オフセット " + all[i].TimeOffset.ToString("0.###") + "秒）", include[i]);
                    if (EditorGUI.EndChangeCheck()) Invalidate();
                }
            }

            DrawPrompt(selected);

            GUILayout.Space(6);
            GUILayout.Label("2. AIの回答（分析JSON）を貼り付けて検証", EditorStyles.boldLabel);
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("ファイルを読み込み…", GUILayout.Width(150))) Guard(LoadFile);
            if (GUILayout.Button("デモ分析JSONを入力", GUILayout.Width(150))) { json = LyricMoodDemoData.DemoJson; Invalidate(); GUI.FocusControl(null); }
            EditorGUILayout.EndHorizontal();
            jsonScroll = EditorGUILayout.BeginScrollView(jsonScroll, GUILayout.MinHeight(110), GUILayout.MaxHeight(190));
            json = EditorGUILayout.TextArea(json, GUILayout.ExpandHeight(true));
            EditorGUILayout.EndScrollView();
            using (new EditorGUI.DisabledScope(selected.Count == 0 || string.IsNullOrWhiteSpace(json)))
                if (GUILayout.Button("検証してプレビュー", GUILayout.Height(26))) Guard(delegate { Validate(selected); });

            if (!string.IsNullOrEmpty(status)) EditorGUILayout.HelpBox(status, statusType);
            bool fresh = checkedJson == json && checkedSignature == Signature(selected);
            if (!fresh && (parsed != null || plan != null)) EditorGUILayout.HelpBox("入力または対象が変わりました。「検証してプレビュー」をやり直してください。", MessageType.Warning);
            DrawResult(selected, fresh);
            DrawCompare(selected);
            EditorGUILayout.EndScrollView();
        }

        void DrawPrompt(List<MoodTarget> selected)
        {
            GUILayout.Space(4);
            promptFoldout = EditorGUILayout.Foldout(promptFoldout, "1. AIに曲・歌詞の分析を依頼するプロンプトを作る", true);
            if (!promptFoldout) return;
            EditorGUILayout.HelpBox("プロンプトには歌詞・時刻・入力した曲の情報が含まれます。貼り付ける前に内容を確認してください。音源は含まれません（音源をAIに渡すかどうかは、ご自身で判断してください）。", MessageType.Info);
            songTitle = EditorGUILayout.TextField("曲名", songTitle);
            artist = EditorGUILayout.TextField("アーティスト", artist);
            genre = EditorGUILayout.TextField("ジャンルの目安", genre);
            GUILayout.Label("曲の印象（自由な日本語）");
            impression = EditorGUILayout.TextArea(impression ?? "", GUILayout.MinHeight(48));
            wishes = EditorGUILayout.TextField("演出の希望", wishes);
            avoid = EditorGUILayout.TextField("避けたい表現", avoid);
            userBpm = Mathf.Max(0, EditorGUILayout.FloatField("BPM（分かる場合のみ・0=不明）", userBpm));
            audioAttached = EditorGUILayout.ToggleLeft("音源も自分でAIに渡す（AIが聴いた結果だけ facts に書ける）", audioAttached);
            using (new EditorGUI.DisabledScope(selected.Count == 0))
                if (GUILayout.Button("プロンプトを生成", GUILayout.Height(24))) Guard(delegate { BuildPrompt(selected); });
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

        void BuildPrompt(List<MoodTarget> selected)
        {
            var request = new MoodPromptRequest { Title = songTitle, Artist = artist, GenreHint = genre, Impression = impression, Wishes = wishes, Avoid = avoid, UserBpm = userBpm, AudioWillBeAttached = audioAttached };
            promptResult = LyricMoodPrompt.Build(selected, settings, request);
            prompt = promptResult.Ok ? promptResult.Text : null;
        }

        void Validate(List<MoodTarget> selected)
        {
            checkedJson = json; checkedSignature = Signature(selected);
            parsed = LyricMoodSchema.Parse(LyricDirectionPrompt.ExtractJson(json));
            plan = parsed.Ok ? LyricMoodDirector.Plan(selected, settings, parsed.Doc) : null;
            review = plan != null && plan.Errors.Count == 0 ? LyricMoodReviewer.Run(plan, selected, settings, performance) : null;
            fixSelected = new HashSet<string>(review == null ? new string[0] : review.Findings.Where(f => f.Severity == MoodFindingSeverity.Notice && !string.IsNullOrEmpty(f.Request)).Select(f => f.Id).ToArray());
            fixResult = null; fixPrompt = null;
            if (!parsed.Ok) Say("JSONの形式に問題があります。何も適用されません。", MessageType.Error);
            else if (plan.Errors.Count > 0) Say("対象の歌詞プロジェクトと一致しない、または不正な値があります。何も適用されません。", MessageType.Error);
            else if (plan.TotalChanges == 0) Say("現在の設定との差はありません（変更なし）。", MessageType.Info);
            else Say("検証に成功しました。内容と差分を確認し、問題なければ適用してください。", MessageType.Info);
        }

        // ---------- preview ----------

        static string Sec(float s) { return s.ToString("0.##") + "秒"; }

        void DrawResult(List<MoodTarget> selected, bool fresh)
        {
            if (parsed == null) return;
            if (!parsed.Ok)
            {
                GUILayout.Label("検証エラー（" + parsed.Errors.Count + "件）— 何も適用されません", EditorStyles.boldLabel);
                foreach (string e in parsed.Errors) EditorGUILayout.HelpBox(e, MessageType.Error);
                return;
            }
            foreach (string w in parsed.Warnings) EditorGUILayout.HelpBox(w, MessageType.Warning);
            if (plan == null) return;
            if (plan.Errors.Count > 0)
            {
                GUILayout.Label("歌詞・値の検証エラー（" + plan.Errors.Count + "件）— 何も適用されません", EditorStyles.boldLabel);
                foreach (string e in plan.Errors) EditorGUILayout.HelpBox(e, MessageType.Error);
                return;
            }

            GUILayout.Space(4);
            GUILayout.Label("曲全体の演出方針", EditorStyles.boldLabel);
            if (!string.IsNullOrEmpty(plan.Doc.Notes)) EditorGUILayout.HelpBox("notes: " + plan.Doc.Notes, MessageType.None);
            GUILayout.Label("確認できる事実", EditorStyles.miniBoldLabel);
            foreach (string l in plan.FactLines) EditorGUILayout.LabelField(l, EditorStyles.wordWrappedLabel);
            GUILayout.Label("AIの解釈（推測であり事実ではありません）", EditorStyles.miniBoldLabel);
            foreach (string l in plan.InterpretationLines) EditorGUILayout.LabelField(l, EditorStyles.wordWrappedLabel);

            GUILayout.Space(4);
            DrawReview(selected);
            detailFoldout = EditorGUILayout.Foldout(detailFoldout, "区間ごとの詳細と理由（" + plan.Sections.Count + " 区間）", true);
            foreach (var row in detailFoldout ? plan.Sections : new List<MoodSectionRow>())
            {
                var s = row.Section;
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                EditorGUILayout.LabelField(Sec(s.Start) + " 〜 " + Sec(s.End) + "   " + (s.Label ?? s.Kind ?? "") + (s.IsCalm ? "   [静かに]" : ""), EditorStyles.boldLabel);
                EditorGUILayout.LabelField("感情: " + (s.Emotion ?? "—") + " / 強さ " + s.Energy.ToString("0.##") + (string.IsNullOrEmpty(s.Reason) ? "" : " / 根拠（AI）: " + s.Reason), EditorStyles.wordWrappedLabel);
                EditorGUILayout.LabelField("3D文字の動き: " + row.Motion + (row.MotionFromAi ? "（AI指定）" : "（既定: kind・強さから決定）") + " / 対象行: " + string.Join(", ", row.LinesPerTarget.Select((n, i) => selected[i].Label + " " + n).ToArray()), EditorStyles.wordWrappedLabel);
                EditorGUILayout.LabelField("粒子: " + (row.Accent ? "アクセント（" + string.Join(", ", row.AccentLayers.ToArray()) + "）" : row.AccentNote), EditorStyles.wordWrappedLabel);
                if (row.Contrast != null) EditorGUILayout.LabelField("対比: " + row.Contrast, EditorStyles.wordWrappedLabel);
                if (row.Variation > 0) EditorGUILayout.LabelField("繰り返しの変化: レベル " + row.Variation + "（強さ " + row.ProfileEnergy.ToString("0.##") + (row.HasDepth ? "・奥行き " + row.Depth.ToString("0.##") : "") + "）", EditorStyles.wordWrappedLabel);
                GUILayout.Label("なぜこの演出か（[AI指定]=JSONの値 / [AIの解釈→規則]=AIの推測から固定規則で決定 / [事実]=歌詞との照合 / [変化規則]=繰り返しの自動変化）", EditorStyles.miniLabel);
                foreach (string reason in row.Reasons) EditorGUILayout.LabelField("・" + reason, EditorStyles.wordWrappedLabel);
                EditorGUILayout.EndVertical();
            }
            if (plan.KeyLines.Count > 0)
            {
                GUILayout.Label("重要な歌詞行", EditorStyles.boldLabel);
                foreach (var k in plan.KeyLines)
                    EditorGUILayout.LabelField("• " + k.Target + " 行 " + (k.KeyLine.Index + 1) + "「" + k.KeyLine.Text + "」 " + (k.KeyLine.Emphasis == "strong" ? "[強調] " : "") + k.Note + (k.KeyLine.Keywords.Count > 0 ? " / " + string.Join(", ", k.KeyLine.Keywords.ToArray()) : ""), EditorStyles.wordWrappedLabel);
            }
            if (plan.Unapplied.Count > 0)
            {
                GUILayout.Label("適用されない提案（未実装・特殊演出）", EditorStyles.boldLabel);
                foreach (var u in plan.Unapplied)
                    EditorGUILayout.HelpBox(u.Effect + " — " + u.Status + (u.HasRange ? " / " + Sec(u.Start) + "〜" + Sec(u.End) : "") + (string.IsNullOrEmpty(u.Note) ? "" : "\n" + u.Note)
                        + (LyricMoodSpatialFx.IsSpatialFxId(u.Effect) ? "\n※ この「適用」ボタンでは適用されません。Spatial FXとして下の欄で別に確認・承認できます。" : ""), MessageType.None);
            }
            DrawSpatialFx();

            GUILayout.Space(4);
            GUILayout.Label("適用対象", EditorStyles.boldLabel);
            foreach (var t in plan.Targets)
                EditorGUILayout.LabelField("• " + t.Target.Label + "（" + t.Target.Song.name + "）: " + t.LinesTouched + " 行を変更 / 差分 " + (t.Plan == null ? 0 : t.Plan.Changes.Count) + " 件");
            EditorGUILayout.LabelField("• Particle Fusion設定: " + (settings ? settings.name + "（差分 " + plan.FusionChanges.Count + " 件）" : "未指定（粒子は変更しません）"));
            EditorGUILayout.HelpBox("チェックしていないトラック、Control Track、歌詞の文字・時刻・フォント、BPM・拍位置、GPUリリックの出力は変更しません。", MessageType.None);

            foreach (string w in plan.Warnings) EditorGUILayout.HelpBox(w, MessageType.Warning);
            foreach (string l in plan.Limits) EditorGUILayout.HelpBox(l, MessageType.None);

            GUILayout.Space(4);
            GUILayout.Label("変更前 → 変更後（差分 " + plan.TotalChanges + " 件）", EditorStyles.boldLabel);
            int shown = 0;
            foreach (var t in plan.Targets)
            {
                if (t.Plan == null) continue;
                foreach (var c in t.Plan.Changes)
                {
                    if (shown++ >= MaxRows) break;
                    DrawChange("[" + t.Target.Label + "] " + c.Scope, c);
                }
            }
            foreach (var c in plan.FusionChanges)
            {
                if (shown++ >= MaxRows) break;
                DrawChange(c.Scope, c);
            }
            if (plan.TotalChanges > MaxRows) EditorGUILayout.LabelField("ほか " + (plan.TotalChanges - MaxRows) + " 件（適用はすべて対象です）");

            using (new EditorGUI.DisabledScope(!fresh || !plan.CanApply))
                if (GUILayout.Button("この内容を適用（Undo可）", GUILayout.Height(30))) Guard(delegate { Apply(selected); });
        }

        // ---------- C1C: song-wide review ----------

        void DrawReview(List<MoodTarget> selected)
        {
            if (review == null) return;
            reviewFoldout = EditorGUILayout.Foldout(reviewFoldout, "曲全体のレビュー（助言のみ・適用は妨げません）— 注意 " + review.NoticeCount + " / 参考 " + review.InfoCount, true);
            if (!reviewFoldout) return;
            EditorGUILayout.HelpBox("意図した静寂・繰り返し・強い演出は、そのままで構いません。ここは見直しの手がかりです。JSONの検証結果は上の警告欄を再利用しており、重複して検査していません。", MessageType.None);
            if (!string.IsNullOrEmpty(review.ArcText)) EditorGUILayout.LabelField(review.ArcText, EditorStyles.wordWrappedLabel);

            GUILayout.Label("時間軸の一覧", EditorStyles.miniBoldLabel);
            noticesOnly = EditorGUILayout.ToggleLeft("注意のある区間だけ表示", noticesOnly);
            rowsScroll = EditorGUILayout.BeginScrollView(rowsScroll, GUILayout.MaxHeight(Mathf.Min(300, 20 + 20 * review.Rows.Count)));
            foreach (var r in review.Rows)
            {
                if (noticesOnly && !r.HasNotice) continue;
                EditorGUILayout.LabelField((r.HasNotice ? "▲ " : "　") + (r.Index + 1) + "  " + r.Time + "  " + r.Kind + "  曲調 " + r.MusicMood + " / 歌詞 " + r.LyricEmotion + "  " + r.Motion + "  energy " + r.Energy + "  depth " + r.Depth + "  粒子 " + r.Accent + "  変化 " + r.Variation + "  行 " + r.Lines, EditorStyles.label);
                foreach (string note in r.Notes) EditorGUILayout.LabelField("　　└ " + note, EditorStyles.miniLabel);
            }
            EditorGUILayout.EndScrollView();
            if (GUILayout.Button("時間軸の一覧をコピー")) EditorGUIUtility.systemCopyBuffer = review.FormatTable(noticesOnly);

            GUILayout.Label("見直しの提案（チェックした項目をAIへの修正依頼に含めます）", EditorStyles.miniBoldLabel);
            foreach (var f in review.Findings)
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                EditorGUILayout.BeginHorizontal();
                if (!string.IsNullOrEmpty(f.Request))
                {
                    bool on = fixSelected.Contains(f.Id);
                    bool now = EditorGUILayout.Toggle(on, GUILayout.Width(16));
                    if (now != on) { if (now) fixSelected.Add(f.Id); else fixSelected.Remove(f.Id); fixResult = null; fixPrompt = null; }
                }
                else GUILayout.Space(20);
                EditorGUILayout.LabelField((f.Severity == MoodFindingSeverity.Notice ? "【注意】" : "【参考】") + f.Title + (f.Start >= 0 ? "（" + f.Start.ToString("0.##") + "〜" + f.End.ToString("0.##") + "秒）" : ""), EditorStyles.boldLabel);
                EditorGUILayout.EndHorizontal();
                if (!string.IsNullOrEmpty(f.Detail)) EditorGUILayout.LabelField(f.Detail, EditorStyles.wordWrappedLabel);
                if (!string.IsNullOrEmpty(f.Suggestion)) EditorGUILayout.LabelField("→ " + f.Suggestion, EditorStyles.wordWrappedLabel);
                EditorGUILayout.EndVertical();
            }
            if (!string.IsNullOrEmpty(review.ScaleText)) EditorGUILayout.TextArea(review.ScaleText, GUILayout.MinHeight(60));

            GUILayout.Label("AIへの修正依頼プロンプト（コピー＆ペースト方式・自動送信なし）", EditorStyles.miniBoldLabel);
            GUILayout.Label("追加の希望（任意）");
            fixNote = EditorGUILayout.TextArea(fixNote ?? "", GUILayout.MinHeight(36));
            if (GUILayout.Button("修正依頼プロンプトを生成", GUILayout.Height(24)))
                Guard(delegate
                {
                    fixResult = LyricMoodFixPrompt.Build(selected, settings, LyricDirectionPrompt.ExtractJson(json), review, fixSelected, fixNote);
                    fixPrompt = fixResult.Ok ? fixResult.Text : null;
                });
            if (fixResult != null)
            {
                foreach (string e in fixResult.Errors) EditorGUILayout.HelpBox(e, MessageType.Error);
                foreach (string w in fixResult.Warnings) EditorGUILayout.HelpBox(w, MessageType.Warning);
            }
            if (fixPrompt != null)
            {
                fixScroll = EditorGUILayout.BeginScrollView(fixScroll, GUILayout.Height(110));
                EditorGUILayout.SelectableLabel(fixPrompt, EditorStyles.textArea, GUILayout.Height(Mathf.Min(8000, 15 * (fixPrompt.Split('\n').Length + 1))));
                EditorGUILayout.EndScrollView();
                if (GUILayout.Button("修正依頼プロンプトをコピー（" + fixPrompt.Length + " 文字）", GUILayout.Height(24)))
                {
                    EditorGUIUtility.systemCopyBuffer = fixPrompt;
                    Say("修正依頼プロンプトをコピーしました。AIの回答（修正版JSON）は、上の入力欄に貼り付けて「検証してプレビュー」からやり直してください（検証・差分・Undoは通常どおりです）。", MessageType.Info);
                }
            }
            GUILayout.Space(4);
        }

        // ---------- C1D: Before / After comparison (read only) ----------

        string CompareKey(List<MoodTarget> selected) { return compareBefore + "\u0001" + json + "\u0001" + Signature(selected); }

        void DrawCompare(List<MoodTarget> selected)
        {
            GUILayout.Space(6);
            compareFoldout = EditorGUILayout.Foldout(compareFoldout, "3. 修正前 / 修正後の比較（読み取り専用）", true);
            if (!compareFoldout) return;
            EditorGUILayout.HelpBox("AIの第一稿（Before）と修正案（After）を並べて比べます。比較では何も変更しません。Afterの適用は、Afterを上の入力欄に入れて「検証してプレビュー」→「この内容を適用（Undo可）」で行います。注意の件数が減っても、演出が良くなったとは判定しません。", MessageType.None);
            EditorGUILayout.BeginHorizontal();
            using (new EditorGUI.DisabledScope(string.IsNullOrWhiteSpace(json)))
                if (GUILayout.Button("上の入力を Before にする", GUILayout.Width(170))) { compareBefore = json; compare = null; compareKey = null; GUI.FocusControl(null); }
            if (GUILayout.Button("Before をファイルから読み込み…", GUILayout.Width(200))) Guard(LoadBeforeFile);
            EditorGUILayout.EndHorizontal();
            GUILayout.Label("Before（修正前のJSON）");
            compareBeforeScroll = EditorGUILayout.BeginScrollView(compareBeforeScroll, GUILayout.MinHeight(70), GUILayout.MaxHeight(130));
            EditorGUI.BeginChangeCheck();
            compareBefore = EditorGUILayout.TextArea(compareBefore ?? "", GUILayout.ExpandHeight(true));
            if (EditorGUI.EndChangeCheck()) { compare = null; compareKey = null; }
            EditorGUILayout.EndScrollView();
            GUILayout.Label("After は、上の「2. AIの回答」欄のJSONです。");
            using (new EditorGUI.DisabledScope(selected.Count == 0))
                if (GUILayout.Button("Before と After を比較", GUILayout.Height(26)))
                    Guard(delegate
                    {
                        compare = LyricMoodComparer.Compare(compareBefore, json, selected, settings, performance);
                        compareKey = CompareKey(selected);
                    });
            if (compare == null) return;
            if (compareKey != CompareKey(selected)) EditorGUILayout.HelpBox("入力または対象が変わりました。「Before と After を比較」をやり直してください。", MessageType.Warning);

            foreach (var side in new[] { compare.Before, compare.After })
            {
                if (side.Valid) continue;
                GUILayout.Label(side.Name + " は検証を通りません（" + side.Errors.Count + "件）— 比較しません", EditorStyles.boldLabel);
                foreach (string e in side.Errors) EditorGUILayout.HelpBox(side.Name + ": " + e, MessageType.Error);
            }
            EditorGUILayout.HelpBox(compare.Summary, compare.Comparable ? MessageType.Info : MessageType.Warning);
            if (!compare.Comparable) return;

            GUILayout.Label("品質レビューの注意（解消 / 継続 / 新規）", EditorStyles.miniBoldLabel);
            foreach (var d in compare.Findings)
            {
                string tag = d.Change == MoodFindingChange.Resolved ? "【解消】" : d.Change == MoodFindingChange.New ? "【新規】" : "【継続】";
                string title = d.Finding.Title + (d.AfterFinding != null && d.AfterFinding.Title != d.Finding.Title ? "  →  " + d.AfterFinding.Title : "");
                EditorGUILayout.LabelField(tag + title + (d.TouchesStructureChange ? "  ※構造変更した区間を含みます（対応する注意かどうかは判断していません）" : ""), EditorStyles.wordWrappedLabel);
            }
            EditorGUILayout.LabelField("参考（Info）: " + compare.BeforeInfos + " → " + compare.AfterInfos + " 件");

            GUILayout.Label("区間ごとの変化（motion / energy / depth / 色 / 粒子アクセント / 繰り返し）", EditorStyles.miniBoldLabel);
            compareScroll = EditorGUILayout.BeginScrollView(compareScroll, GUILayout.MaxHeight(Mathf.Min(320, 20 + 22 * compare.Sections.Count)));
            foreach (var s in compare.Sections)
            {
                EditorGUILayout.LabelField((s.Status == MoodSectionStatus.StructureChange ? "！構造変更  " : s.Status == MoodSectionStatus.Changed ? "～  " : "＝  ") + s.Time + "  " + s.Label + (s.Status == MoodSectionStatus.Same ? "  変更なし" : ""), EditorStyles.label);
                foreach (string c in s.Changes) EditorGUILayout.LabelField("　　" + c, EditorStyles.wordWrappedMiniLabel);
            }
            EditorGUILayout.EndScrollView();

            GUILayout.Label("Particle Fusion の規模予測（算出値・未実測）", EditorStyles.miniBoldLabel);
            foreach (var side in new[] { compare.Before, compare.After })
            {
                var n = side.Scale;
                EditorGUILayout.LabelField(side.Name + ": " + (n == null || !n.Available
                    ? (n == null || n.Note == null ? "予測なし" : n.Note)
                    : n.Preset + " / Particle System " + n.ParticleSystems + " / Burst " + n.Bursts + " / 省略 " + n.EventsOmitted + " / Renderer " + n.RendererTotal + " / 最大同時粒子 " + n.PeakParticles + (n.LimitsExceeded ? "  ※上限超過" : "")), EditorStyles.wordWrappedLabel);
            }

            GUILayout.Label("歌詞の演出変更数（現在のプロジェクトとの差分）", EditorStyles.miniBoldLabel);
            foreach (var t in compare.Targets)
                EditorGUILayout.LabelField(t.Target + ": 変更 " + t.BeforeChanges + " → " + t.AfterChanges + " 件 / 対象行 " + t.BeforeLines + " → " + t.AfterLines + " / Before と After で演出が異なる行 " + t.DifferentLines, EditorStyles.wordWrappedLabel);
            EditorGUILayout.LabelField("Particle Fusion設定の変更 " + compare.BeforeFusionChanges + " → " + compare.AfterFusionChanges + " 件 / 合計 " + compare.BeforeTotalChanges + " → " + compare.AfterTotalChanges + " 件", EditorStyles.wordWrappedLabel);

            GUILayout.Label("観察（事実の並記のみ）", EditorStyles.miniBoldLabel);
            foreach (string o in compare.Observations) EditorGUILayout.LabelField("・" + o, EditorStyles.wordWrappedLabel);
            if (GUILayout.Button("比較結果をテキストでコピー")) EditorGUIUtility.systemCopyBuffer = compare.Format();
            GUILayout.Space(4);
        }

        void LoadBeforeFile()
        {
            string path = EditorUtility.OpenFilePanel("Before（修正前）の分析JSONを選択", "", "json,txt");
            if (string.IsNullOrEmpty(path)) return;
            if (new FileInfo(path).Length > LyricJsonReader.MaxLength) { Say("ファイルが大きすぎます（上限 2MB）。", MessageType.Error); return; }
            compareBefore = File.ReadAllText(path, Encoding.UTF8);
            compare = null; compareKey = null;
            Say("Before を読み込みました: " + path, MessageType.Info);
            GUI.FocusControl(null);
        }

        // ---------- D2: Spatial FX proposals (read only until approved) ----------

        void DrawSpatialFx()
        {
            if (parsed == null || !parsed.Ok || plan == null) return;
            if (!parsed.Doc.Suggestions.Exists(x => LyricMoodSpatialFx.IsSpatialFxId(x.Effect))) return;
            GUILayout.Space(4);
            spatialFoldout = EditorGUILayout.Foldout(spatialFoldout, "Spatial FX（空間波紋・魔法陣）の提案 — 別枠で確認・承認", true);
            if (!spatialFoldout) return;
            spatialSettings = (LyricSpatialFxSettings)EditorGUILayout.ObjectField("Spatial FX設定", spatialSettings, typeof(LyricSpatialFxSettings), false);
            spatialRemoveStale = EditorGUILayout.ToggleLeft("今回の提案にない、以前のAI提案で追加したイベントも削除する（手動で作ったイベントは対象外）", spatialRemoveStale);
            var sp = LyricMoodSpatialFx.Plan(parsed.Doc, spatialSettings, performance, plan.Duration, spatialRemoveStale);
            EditorGUILayout.HelpBox("提案（suggestions）にあるのは種類・開始・終了・メモだけです。位置・回転・半径・色などはAIが決めたものではなく、このツールの既定値です。プレビューでは何も変更しません。承認すると、既存のイベント（手動作成分を含む）を残したまま追加・更新します。位置と回転はSpatial FXウィンドウで調整できます。", MessageType.None);
            foreach (string e in sp.Errors) EditorGUILayout.HelpBox(e, MessageType.Error);
            foreach (string w in sp.Warnings) EditorGUILayout.HelpBox(w, MessageType.Warning);
            foreach (var r in sp.Rows)
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                EditorGUILayout.LabelField("[" + (r.Change == MoodSpatialFxChange.Add ? "追加" : r.Change == MoodSpatialFxChange.Update ? "更新" : r.Change == MoodSpatialFxChange.Remove ? "削除" : "変更なし") + "] " + r.Detail, EditorStyles.boldLabel);
                if (r.Event != null) EditorGUILayout.LabelField(LyricMoodSpatialFx.Describe(r.Event), EditorStyles.wordWrappedLabel);
                if (r.Change != MoodSpatialFxChange.Remove)
                {
                    EditorGUILayout.LabelField("AI指定: " + string.Join(", ", r.AiFields.ToArray()) + "（" + r.AiStart.ToString("0.###") + "〜" + r.AiEnd.ToString("0.###") + "秒）", EditorStyles.miniLabel);
                    EditorGUILayout.LabelField("既定値: " + string.Join(", ", r.DefaultFields.ToArray()), EditorStyles.miniLabel);
                    if (!string.IsNullOrEmpty(r.Note)) EditorGUILayout.LabelField("AIのメモ: " + r.Note, EditorStyles.wordWrappedLabel);
                }
                EditorGUILayout.EndVertical();
            }
            EditorGUILayout.LabelField("追加 " + sp.Count(MoodSpatialFxChange.Add) + " / 更新 " + sp.Count(MoodSpatialFxChange.Update) + " / 削除 " + sp.Count(MoodSpatialFxChange.Remove) + " / 変更なし " + sp.Count(MoodSpatialFxChange.Unchanged));
            if (sp.Errors.Count == 0 && sp.Changes == 0 && sp.HasSettings) EditorGUILayout.HelpBox("現在のSpatial FX設定との差はありません（変更なし）。", MessageType.Info);
            using (new EditorGUI.DisabledScope(!sp.CanApply || checkedJson != json))
                if (GUILayout.Button("Spatial FXの提案を適用（Undo可）", GUILayout.Height(26))) Guard(delegate { ApplySpatialFx(); });
        }

        void ApplySpatialFx()
        {
            if (checkedJson != json || parsed == null || !parsed.Ok || plan == null) { Say("先に検証してください。", MessageType.Warning); return; }
            var preview = LyricMoodSpatialFx.Plan(parsed.Doc, spatialSettings, performance, plan.Duration, spatialRemoveStale);
            if (!preview.CanApply) { Say("Spatial FXの提案を適用できません。何も変更していません。", MessageType.Error); return; }
            if (!EditorUtility.DisplayDialog("Spatial FXの提案を適用", "追加 " + preview.Count(MoodSpatialFxChange.Add) + " / 更新 " + preview.Count(MoodSpatialFxChange.Update) + " / 削除 " + preview.Count(MoodSpatialFxChange.Remove) + " 件を「" + spatialSettings.name + "」へ適用します。位置・半径・色などは既定値です。Ctrl+Zで元に戻せます。", "適用", "キャンセル")) return;
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            MoodSpatialFxPlan result;
            try { result = LyricMoodSpatialFx.ApplyChecked(parsed.Doc, spatialSettings, performance, plan.Duration, spatialRemoveStale, delegate (LyricSpatialFxSettings s) { Undo.RecordObject(s, "Apply Spatial FX suggestions"); }); }
            catch { Undo.RevertAllDownToGroup(group); throw; }
            if (!result.CanApply) { Say("Spatial FXの提案を適用できませんでした。何も変更していません。", MessageType.Error); return; }
            Undo.SetCurrentGroupName("Apply Spatial FX suggestions");
            EditorUtility.SetDirty(spatialSettings);
            Say("Spatial FXのイベントを " + result.Changes + " 件適用しました。Ctrl+Zで元に戻せます。位置・回転・色はSpatial FXウィンドウで調整してください。", MessageType.Info);
        }

        static void DrawChange(string scope, DirectionChange c)
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField(scope + "  ›  " + c.Field, EditorStyles.boldLabel);
            EditorGUILayout.LabelField(c.Before + "   →   " + c.After, EditorStyles.wordWrappedLabel);
            EditorGUILayout.EndVertical();
        }

        // ---------- apply ----------

        void Apply(List<MoodTarget> selected)
        {
            if (checkedJson != json || checkedSignature != Signature(selected) || parsed == null || !parsed.Ok) { Say("先に検証してください。", MessageType.Warning); return; }
            if (!EditorUtility.DisplayDialog("分析JSONから演出を適用", plan.TotalChanges + " 件の変更を適用します（歌詞 " + plan.LyricChangeCount + " 件 / 粒子 " + plan.FusionChanges.Count + " 件）。Ctrl+Zで元に戻せます。", "適用", "キャンセル")) return;
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            MoodPlan result;
            try
            {
                result = LyricMoodDirector.ApplyChecked(selected, settings, parsed.Doc, delegate (MoodPlan p)
                {
                    foreach (var song in p.ChangedSongs) Undo.RecordObject(song, "Apply lyric mood direction");
                    if (p.FusionChanged && settings) Undo.RecordObject(settings, "Apply lyric mood direction");
                });
            }
            catch { Undo.RevertAllDownToGroup(group); throw; }
            if (!result.CanApply)
            {
                plan = result;
                Say("適用できませんでした。何も変更していません。", MessageType.Error);
                return;
            }
            Undo.SetCurrentGroupName("Apply lyric mood direction");
            foreach (var song in result.ChangedSongs) EditorUtility.SetDirty(song);
            if (result.FusionChanged && settings) EditorUtility.SetDirty(settings);
            foreach (var window in Resources.FindObjectsOfTypeAll<LyricLiveWindow>())
            {
                if (!result.ChangedSongs.Contains(window.Song)) continue;
                if (window.Rig != null) window.RefreshPreview();
                window.Repaint();
            }
            compare = null; compareKey = null; // the comparison was made against the state before this apply; the Before / After JSON stay as typed
            plan = LyricMoodDirector.Plan(selected, settings, parsed.Doc);
            Say(result.TotalChanges + " 件を適用しました。Ctrl+Zで元に戻せます。保存はプロジェクトの保存（Ctrl+S）で行われます。", MessageType.Info);
        }

        void LoadFile()
        {
            string path = EditorUtility.OpenFilePanel("分析JSONを選択", "", "json,txt");
            if (string.IsNullOrEmpty(path)) return;
            if (new FileInfo(path).Length > LyricJsonReader.MaxLength) { Say("ファイルが大きすぎます（上限 2MB）。", MessageType.Error); return; }
            json = File.ReadAllText(path, Encoding.UTF8);
            Invalidate();
            Say("読み込みました: " + path + "\n「検証してプレビュー」を押してください。", MessageType.Info);
            GUI.FocusControl(null);
        }

        void Guard(Action action)
        {
            try { action(); }
            catch (Exception ex) { Debug.LogException(ex); Say(ex.GetBaseException().Message, MessageType.Error); }
        }
    }
}
