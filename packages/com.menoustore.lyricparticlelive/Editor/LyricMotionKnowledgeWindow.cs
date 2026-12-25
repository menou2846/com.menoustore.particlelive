using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace LyricParticleLive
{
    // Dedicated editor for the user's own portable research. Nothing is automatically downloaded.
    // Workspaces live in Assets, never inside Packages or any LyricSong/Prefab/Scene.
    public sealed class LyricMotionKnowledgeWindow : EditorWindow
    {
        internal const string RelativePath = "Assets/LyricLiveMotionLibrary/MotionKnowledge.json";
        static readonly string[] Tabs = { "参考作品", "観察記録", "演出レシピ", "実装対応", "Unity検証" };
        static readonly string[] StatusLabels = { "候補（未確認）", "外部AI解析（未検証）", "映像を自分で確認" };
        static readonly string[] CapabilityLabels = { "既存機能で対応", "既存機能で一部近似", "将来の拡張が必要" };
        static readonly string[] TestLabels = { "未検証", "Unity Editorで確認", "VRChat実機で確認" };

        MotionKnowledgeDocument library;
        string selectedId = "", search = "", status = "", diskHash;
        int currentTab;
        int recipeFamilyFilter, recipeCapabilityFilter;
        bool dirty, hasSavedFile, storageBroken;
        Vector2 rowsScroll, detailScroll;

        [MenuItem("Meno Tools/Lyric Particle Live/Motion Knowledge Library", false, 104)]
        public static void Open()
        {
            if (!LyricLicense.Require()) return;
            var w = GetWindow<LyricMotionKnowledgeWindow>("Motion Knowledge Library");
            w.minSize = new Vector2(760, 540);
            w.Show();
        }

        internal static string AbsolutePath()
        {
            return Path.Combine(Path.GetDirectoryName(Application.dataPath), RelativePath.Replace('/', Path.DirectorySeparatorChar));
        }

        static string Fingerprint(string text)
        {
            unchecked
            {
                uint h = 2166136261u;
                foreach (char c in text ?? "") { h ^= c; h *= 16777619u; }
                return h.ToString("x8") + ":" + (text ?? "").Length;
            }
        }

        void OnEnable() { Load(); }
        void OnDisable()
        {
            // Opening does not write files. Any edits are persisted on close, including the first session.
            if (dirty && !storageBroken) Save(false);
        }

        void Load()
        {
            selectedId = ""; dirty = false; storageBroken = false;
            string path = AbsolutePath();
            hasSavedFile = File.Exists(path);
            diskHash = null;
            try
            {
                if (hasSavedFile)
                {
                    string raw = File.ReadAllText(path);
                    library = LyricMotionKnowledge.Deserialize(raw);
                    diskHash = Fingerprint(raw);
                    status = "保存済みライブラリを読み込みました: " + RelativePath;
                }
                else
                {
                    library = LyricMotionKnowledgeSeeds.Create();
                    status = "スターターを表示中（まだ保存されていません）。「保存」で自分のライブラリを作成してください。";
                }
            }
            catch (Exception ex)
            {
                library = LyricMotionKnowledgeSeeds.Create();
                storageBroken = true;
                status = "ライブラリを読み込めません。既存ファイルを上書きしません: " + ex.GetBaseException().Message;
            }
        }

        bool Save(bool notify)
        {
            try
            {
                if (storageBroken)
                    throw new InvalidOperationException("既存ファイルの読み込みに失敗しています。元ファイルを安全に退避・修復してから再読込してください。");
                string json = LyricMotionKnowledge.Serialize(library);
                string path = AbsolutePath();
                if (File.Exists(path))
                {
                    string current = Fingerprint(File.ReadAllText(path));
                    if (diskHash == null || current != diskHash)
                        throw new InvalidOperationException("保存後に別の操作でライブラリが変更されています。上書きせず、現在の編集を別名エクスポートしてから再読込してください。");
                }
                else if (hasSavedFile)
                    throw new InvalidOperationException("読み込んだライブラリが外部で削除されました。上書きしません。");

                string folder = Path.GetDirectoryName(path);
                Directory.CreateDirectory(folder);
                string temp = path + ".tmp";
                try
                {
                    File.WriteAllText(temp, json, new UTF8Encoding(false));
                    if (File.Exists(path)) File.Replace(temp, path, null);
                    else File.Move(temp, path);
                }
                finally { if (File.Exists(temp)) File.Delete(temp); }
                AssetDatabase.Refresh();
                diskHash = Fingerprint(json);
                hasSavedFile = true; dirty = false;
                status = "保存しました: " + RelativePath;
                return true;
            }
            catch (Exception ex)
            {
                status = "保存失敗（元ファイルは残っています）: " + ex.GetBaseException().Message;
                if (notify) EditorUtility.DisplayDialog("Motion Knowledge Library", status, "OK", "閉じる");
                return false;
            }
        }

        static bool Same(string text, string q)
        {
            return (text ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        bool Matches(string id, params string[] terms)
        {
            string q = (search ?? "").Trim();
            if (q.Length == 0) return true;
            if (Same(id, q)) return true;
            return terms.Any(x => Same(x, q));
        }

        void OnGUI()
        {
            if (LyricLicense.DrawGate()) return;
            if (library == null) Load();
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            GUILayout.Label("Motion Knowledge Library  /  作品・観察・レシピ・実機評価", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("映像の事実・推測・制作レシピを分離して蓄積。外部解析の候補は検証済みとみなしません。", EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.LabelField("作品 " + library.references.Count + "  / 観察 " + library.observations.Count +
                "  / レシピ " + library.recipes.Count + "  / 対応 " + library.capabilities.Count + "  / 検証 " + library.feedback.Count +
                (dirty ? "   ● 未保存" : ""), EditorStyles.miniLabel);
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("保存", GUILayout.Width(90))) Save(true);
            if (GUILayout.Button("再読込", GUILayout.Width(90)))
            {
                if (!dirty || EditorUtility.DisplayDialog("未保存の編集", "未保存の変更を破棄して再読込しますか？", "再読込", "戻る")) Load();
            }
            if (GUILayout.Button("追加候補を取り込む", GUILayout.Width(145))) MergeStarter();
            if (GUILayout.Button("JSONを取り込む", GUILayout.Width(125))) ImportFile();
            if (GUILayout.Button("別名でJSON書き出し", GUILayout.Width(155))) ExportFile();
            EditorGUILayout.EndHorizontal();
            if (!string.IsNullOrEmpty(status)) EditorGUILayout.HelpBox(status, storageBroken ? MessageType.Error : MessageType.Info);
            if (storageBroken) EditorGUILayout.HelpBox("元ファイルが不正なため保存をブロック中。手動でバックアップ・修復してください。", MessageType.Error);
            EditorGUILayout.EndVertical();

            int tab = GUILayout.Toolbar(currentTab, Tabs);
            if (tab != currentTab) { currentTab = tab; selectedId = ""; }
            search = EditorGUILayout.TextField("検索（ID / 名前 / 説明）", search);
            if (currentTab == 2)
            {
                var families = new[] { "すべて" }.Concat(library.recipes.Select(r => r.family)
                    .Where(s => !string.IsNullOrEmpty(s)).Distinct().OrderBy(s => s)).ToArray();
                recipeFamilyFilter = Math.Max(0, Math.Min(recipeFamilyFilter, families.Length - 1));
                recipeFamilyFilter = EditorGUILayout.Popup("系統で絞り込み", recipeFamilyFilter, families);
                recipeCapabilityFilter = EditorGUILayout.Popup("現在の実装状態", recipeCapabilityFilter,
                    new[] { "すべて", "対応済み", "部分的に再現", "将来拡張" });
            }
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.BeginVertical(EditorStyles.helpBox, GUILayout.Width(320));
            GUILayout.Label("一覧", EditorStyles.boldLabel);
            if (GUILayout.Button("+ 追加", GUILayout.Height(27))) Add();
            rowsScroll = EditorGUILayout.BeginScrollView(rowsScroll);
            DrawList();
            EditorGUILayout.EndScrollView();
            EditorGUILayout.EndVertical();
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            detailScroll = EditorGUILayout.BeginScrollView(detailScroll);
            DrawDetail();
            EditorGUILayout.EndScrollView();
            EditorGUILayout.EndVertical();
            EditorGUILayout.EndHorizontal();
        }

        void DrawList()
        {
            if (currentTab == 0)
                foreach (var r in library.references.Where(x => Matches(x.id, x.work, x.creator, x.provenance)))
                    Row(r.id, r.work, r.status);
            else if (currentTab == 1)
                foreach (var o in library.observations.Where(x => Matches(x.id, x.referenceId, x.visible, x.inference)))
                    Row(o.id, o.referenceId + "   " + o.start + "–" + o.end, o.status);
            else if (currentTab == 2)
            {
                var families = new[] { "すべて" }.Concat(library.recipes.Select(r => r.family)
                    .Where(s => !string.IsNullOrEmpty(s)).Distinct().OrderBy(s => s)).ToArray();
                string family = families[Math.Max(0, Math.Min(recipeFamilyFilter, families.Length - 1))];
                foreach (var r in library.recipes.Where(x =>
                    (recipeFamilyFilter == 0 || x.family == family) &&
                    (recipeCapabilityFilter == 0 ||
                      x.capability == LyricMotionKnowledge.CapabilityStatuses[recipeCapabilityFilter - 1]) &&
                    Matches(x.id, x.title, x.family, x.intention)))
                    Row(r.id, r.title, r.capability);
            }
            else if (currentTab == 3)
                foreach (var c in library.capabilities.Where(x => Matches(x.id, x.feature, x.mapping, x.limits)))
                    Row(c.id, c.feature, c.status);
            else
                foreach (var f in library.feedback.Where(x => Matches(x.id, x.recipeId, x.project, x.result)))
                    Row(f.id, f.recipeId + "  " + f.project, f.status);
        }

        void Row(string id, string title, string sub)
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            if (GUILayout.Button((selectedId == id ? "● " : "") + title, GUILayout.Height(23))) selectedId = id;
            EditorGUILayout.LabelField(id + "  /  " + sub, EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.EndVertical();
        }

        void DrawDetail()
        {
            if (currentTab == 0) DrawReference(library.references.FirstOrDefault(x => x.id == selectedId));
            else if (currentTab == 1) DrawObservation(library.observations.FirstOrDefault(x => x.id == selectedId));
            else if (currentTab == 2) DrawRecipe(library.recipes.FirstOrDefault(x => x.id == selectedId));
            else if (currentTab == 3) DrawCapability(library.capabilities.FirstOrDefault(x => x.id == selectedId));
            else DrawFeedback(library.feedback.FirstOrDefault(x => x.id == selectedId));
        }

        static string Area(string label, string value, float height = 45)
        {
            GUILayout.Label(label, EditorStyles.miniBoldLabel);
            return EditorGUILayout.TextArea(value ?? "", GUILayout.MinHeight(height));
        }

        static string Choice(string label, string value, string[] ids, string[] labels)
        {
            int current = Array.IndexOf(ids, value);
            int chosen = EditorGUILayout.Popup(label, Math.Max(0, current), labels);
            return ids[Math.Max(0, Math.Min(chosen, ids.Length - 1))];
        }

        void DrawReference(MotionReference r)
        {
            if (r == null) { EditorGUILayout.LabelField("参考作品を選択するか追加してください。"); return; }
            GUILayout.Label("参考作品  /  " + r.id, EditorStyles.boldLabel);
            EditorGUI.BeginChangeCheck();
            r.work = EditorGUILayout.TextField("作品名", r.work);
            r.creator = EditorGUILayout.TextField("アーティスト・作者", r.creator);
            r.url = EditorGUILayout.TextField("出典URL（https）", r.url);
            r.status = Choice("映像確認状態", r.status, LyricMotionKnowledge.EvidenceStatuses, StatusLabels);
            r.provenance = Area("情報の出どころ（Gemini解析 / 手動観察 / 未確認など）", r.provenance, 55);
            r.note = Area("制作メモ", r.note);
            if (EditorGUI.EndChangeCheck()) dirty = true;
            if (!string.IsNullOrWhiteSpace(r.url))
                if (GUILayout.Button("URLをコピー")) EditorGUIUtility.systemCopyBuffer = r.url;
            if (GUILayout.Button("外部AIへの動画解析依頼文をコピー", GUILayout.Height(25)))
            {
                EditorGUIUtility.systemCopyBuffer = LyricMotionKnowledge.ResearchPrompt(r);
                status = "Geminiなど外部AIへ貼り付ける依頼文をコピーしました。解析結果は未検証として記録してください。";
            }
            GUILayout.Label("観察記録 " + library.observations.Count(x => x.referenceId == r.id) + " 件", EditorStyles.miniLabel);
            if (GUILayout.Button("この作品の観察を追加")) AddObservation(r.id);
            if (GUILayout.Button("作品を削除"))
            {
                if (library.observations.Any(x => x.referenceId == r.id)) status = "観察記録が参照中です。観察を先に整理してください。";
                else if (ConfirmDelete(r.work)) { library.references.Remove(r); selectedId = ""; dirty = true; }
            }
        }

        void DrawObservation(MotionObservation o)
        {
            if (o == null) { EditorGUILayout.LabelField("観察記録を選択するか追加してください。"); return; }
            GUILayout.Label("観察記録  /  " + o.id, EditorStyles.boldLabel);
            EditorGUI.BeginChangeCheck();
            o.referenceId = EditorGUILayout.TextField("参照作品ID", o.referenceId);
            EditorGUILayout.BeginHorizontal();
            o.start = EditorGUILayout.TextField("開始 mm:ss", o.start);
            o.end = EditorGUILayout.TextField("終了 mm:ss", o.end);
            EditorGUILayout.EndHorizontal();
            o.status = Choice("確認状態", o.status, LyricMotionKnowledge.EvidenceStatuses, StatusLabels);
            o.visible = Area("観察した内容 / 外部AIが主張した内容（事実と断定しない）", o.visible, 100);
            o.inference = Area("そこから考えた演出解釈・推測（観察と分離）", o.inference, 70);
            o.note = Area("追加検証事項・不明な点", o.note);
            if (EditorGUI.EndChangeCheck()) dirty = true;
            if (GUILayout.Button("この観察を使うレシピを追加")) AddRecipe(o.id);
            if (GUILayout.Button("観察を削除"))
            {
                if (library.recipes.Any(x => LyricMotionKnowledge.Ids(x.observationIds).Contains(o.id)))
                    status = "レシピが参照中です。先にレシピの観察IDを整理してください。";
                else if (ConfirmDelete(o.id)) { library.observations.Remove(o); selectedId = ""; dirty = true; }
            }
        }

        void DrawRecipe(MotionRecipe r)
        {
            if (r == null) { EditorGUILayout.LabelField("レシピを選択するか追加してください。"); return; }
            GUILayout.Label("演出レシピ  /  " + r.id, EditorStyles.boldLabel);
            EditorGUI.BeginChangeCheck();
            r.title = EditorGUILayout.TextField("レシピ名", r.title);
            r.family = EditorGUILayout.TextField("演出系統", r.family);
            r.status = Choice("根拠の状態", r.status, LyricMotionKnowledge.EvidenceStatuses, StatusLabels);
            r.capability = Choice("現行実装への対応", r.capability, LyricMotionKnowledge.CapabilityStatuses, CapabilityLabels);
            r.observationIds = EditorGUILayout.TextField("関連する観察ID（カンマ区切り）", r.observationIds);
            r.capabilityIds = EditorGUILayout.TextField("関連するCapability ID（カンマ区切り）", r.capabilityIds);
            r.intention = Area("使う場面・狙い", r.intention);
            r.motion = Area("文字の動き（登場/中間/退場）", r.motion, 70);
            r.typography = Area("文字・レイアウト", r.typography);
            r.particles = Area("Particle / Shader / Spatial FX", r.particles);
            r.timing = Area("タイミング（仮値は仮値と記載）", r.timing);
            r.safety = Area("VR視認性・負荷・点滅などの注意", r.safety);
            if (EditorGUI.EndChangeCheck()) dirty = true;
            if (GUILayout.Button("AI Director用の指示文をコピー", GUILayout.Height(27)))
            {
                EditorGUIUtility.systemCopyBuffer = LyricMotionKnowledge.ForAiDirector(r, library);
                status = "安全な自然言語のレシピ指示をコピーしました。show/1 JSONではありません。";
            }
            if (GUILayout.Button("AI Directorの演出希望に追加", GUILayout.Height(27)))
            {
                LyricShowWindow.OpenWithMotionRecipeGuidance(LyricMotionKnowledge.ForAiDirector(r, library));
                status = "AI Directorを開き、演出希望にレシピを渡しました（自動適用はしません）。";
            }
            GUILayout.Label("検証記録 " + library.feedback.Count(x => x.recipeId == r.id) + " 件", EditorStyles.miniLabel);
            if (GUILayout.Button("関連Capabilityを開く"))
            {
                string cap = LyricMotionKnowledge.Ids(r.capabilityIds).FirstOrDefault();
                if (!string.IsNullOrEmpty(cap)) { currentTab = 3; selectedId = cap; }
                else status = "このレシピにはCapabilityの紐付けがありません。";
            }
            if (GUILayout.Button("このレシピのUnity検証記録を追加")) AddFeedback(r.id);
            if (GUILayout.Button("レシピを削除"))
            {
                if (library.feedback.Any(x => x.recipeId == r.id)) status = "検証記録から参照中です。先に検証記録を整理してください。";
                else if (ConfirmDelete(r.title)) { library.recipes.Remove(r); selectedId = ""; dirty = true; }
            }
        }

        void DrawCapability(MotionCapability c)
        {
            if (c == null) { EditorGUILayout.LabelField("実装対応を選択するか追加してください。"); return; }
            GUILayout.Label("実装対応  /  " + c.id, EditorStyles.boldLabel);
            EditorGUI.BeginChangeCheck();
            c.feature = EditorGUILayout.TextField("Unity機能名", c.feature);
            c.status = Choice("現行の実装状態", c.status, LyricMotionKnowledge.CapabilityStatuses, CapabilityLabels);
            c.mapping = Area("現在のAPI・show/1項目との対応（正確なIDのみ記載）", c.mapping, 85);
            c.limits = Area("できないこと・VRChatの負荷や制約", c.limits, 85);
            c.note = Area("Unity実機の検証メモ", c.note, 65);
            if (EditorGUI.EndChangeCheck()) dirty = true;
            GUILayout.Label("このCapabilityを参照するレシピ " +
                library.recipes.Count(r => LyricMotionKnowledge.Ids(r.capabilityIds).Contains(c.id)) + " 件",
                EditorStyles.miniLabel);
            if (GUILayout.Button("Capabilityを削除"))
            {
                if (library.recipes.Any(r => LyricMotionKnowledge.Ids(r.capabilityIds).Contains(c.id)))
                    status = "レシピがこのCapabilityを参照しています。レシピとの紐付けを整理してください。";
                else if (ConfirmDelete(c.feature)) { library.capabilities.Remove(c); selectedId = ""; dirty = true; }
            }
        }

        void DrawFeedback(MotionFeedback f)
        {
            if (f == null) { EditorGUILayout.LabelField("検証記録を選択するか追加してください。"); return; }
            GUILayout.Label("Unity/VRChat検証  /  " + f.id, EditorStyles.boldLabel);
            EditorGUI.BeginChangeCheck();
            f.recipeId = EditorGUILayout.TextField("レシピID", f.recipeId);
            f.project = EditorGUILayout.TextField("制作曲・環境", f.project);
            f.status = Choice("検証状態", f.status, LyricMotionKnowledge.TestStatuses, TestLabels);
            f.result = Area("できたこと・再現できた部分", f.result, 85);
            f.problems = Area("未再現・性能・視認性の問題", f.problems, 85);
            f.note = Area("数値・Unity確認手順など", f.note, 60);
            if (EditorGUI.EndChangeCheck()) dirty = true;
            if (GUILayout.Button("検証記録を削除") && ConfirmDelete(f.id))
            { library.feedback.Remove(f); selectedId = ""; dirty = true; }
        }

        bool ConfirmDelete(string text)
        {
            return EditorUtility.DisplayDialog("削除の確認", "「" + text + "」をライブラリから削除します。元の歌詞やPrefabは変更しません。", "削除", "戻る");
        }

        void Add()
        {
            if (currentTab == 0) AddReference();
            else if (currentTab == 1) AddObservation("");
            else if (currentTab == 2) AddRecipe("");
            else if (currentTab == 3) AddCapability();
            else AddFeedback("");
        }

        void AddReference()
        {
            var r = new MotionReference { id = LyricMotionKnowledge.UniqueId(library.references.Select(x => x.id), "ref"), work = "新しい参考作品" };
            library.references.Add(r); currentTab = 0; selectedId = r.id; dirty = true;
        }

        void AddObservation(string referenceId)
        {
            if (library.references.Count == 0) { status = "先に参考作品を作成してください。"; return; }
            var o = new MotionObservation {
                id = LyricMotionKnowledge.UniqueId(library.observations.Select(x => x.id), "obs"),
                referenceId = string.IsNullOrEmpty(referenceId) ? library.references[0].id : referenceId,
                visible = "観察内容を記入してください（未検証）。"
            };
            library.observations.Add(o); currentTab = 1; selectedId = o.id; dirty = true;
        }

        void AddRecipe(string observationId)
        {
            var r = new MotionRecipe {
                id = LyricMotionKnowledge.UniqueId(library.recipes.Select(x => x.id), "recipe"),
                title = "新しい演出レシピ", family = "Custom",
                observationIds = observationId
            };
            library.recipes.Add(r); currentTab = 2; selectedId = r.id; dirty = true;
        }

        void AddCapability()
        {
            var c = new MotionCapability {
                id = LyricMotionKnowledge.UniqueId(library.capabilities.Select(x => x.id), "cap"),
                feature = "新しい技術対応", status = "future"
            };
            library.capabilities.Add(c); currentTab = 3; selectedId = c.id; dirty = true;
        }

        void AddFeedback(string recipeId)
        {
            if (library.recipes.Count == 0) { status = "先にレシピを作成してください。"; return; }
            var f = new MotionFeedback {
                id = LyricMotionKnowledge.UniqueId(library.feedback.Select(x => x.id), "test"),
                recipeId = string.IsNullOrEmpty(recipeId) ? library.recipes[0].id : recipeId,
                project = "制作曲 / Unity 2022.3", status = "not_tested"
            };
            library.feedback.Add(f); currentTab = 4; selectedId = f.id; dirty = true;
        }

        void MergeStarter()
        {
            try
            {
                var imported = LyricMotionKnowledge.Deserialize(LyricMotionKnowledge.Serialize(LyricMotionKnowledgeSeeds.Create()));
                int n = LyricMotionKnowledge.MergeMissing(library, imported);
                dirty |= n > 0;
                status = "追加候補を統合しました: " + n + " 件（同じIDの既存の編集は上書きしません）。";
            }
            catch (Exception ex) { status = "統合失敗: " + ex.GetBaseException().Message; }
        }

        void ImportFile()
        {
            string picked = EditorUtility.OpenFilePanel("Motion Knowledge Library JSONを取り込む", "", "json");
            if (string.IsNullOrEmpty(picked)) return;
            try
            {
                var candidate = LyricMotionKnowledge.Deserialize(File.ReadAllText(picked));
                // Clone first to make failed imports transactional; never change the working document halfway.
                var merged = LyricMotionKnowledge.Deserialize(LyricMotionKnowledge.Serialize(library));
                int n = LyricMotionKnowledge.MergeMissing(merged, candidate);
                library = merged; dirty |= n > 0;
                status = "取り込みました: " + n + " 件。同じIDの既存の編集は保持しています。";
            }
            catch (Exception ex) { status = "取り込みできません: " + ex.GetBaseException().Message; }
        }

        void ExportFile()
        {
            try
            {
                string content = LyricMotionKnowledge.Serialize(library);
                string path = EditorUtility.SaveFilePanel("ライブラリJSONを書き出し", "", "MotionKnowledge.json", "json");
                if (string.IsNullOrEmpty(path)) return;
                if (Path.GetFullPath(path) == Path.GetFullPath(AbsolutePath()))
                    throw new InvalidOperationException("ライブラリ本体への上書きは「保存」を使ってください。");
                File.WriteAllText(path, content, new UTF8Encoding(false));
                status = "JSONを書き出しました（show/1ではありません）。";
            }
            catch (Exception ex) { status = "書き出しできません: " + ex.GetBaseException().Message; }
        }
    }
}
