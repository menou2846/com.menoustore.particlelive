using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace LyricParticleLive
{
    // An independent research library, NOT lyricparticlelive.show/1. No asset mutation or network IO.
    [Serializable] public sealed class MotionReference
    {
        public string id = "", work = "", creator = "", url = "", status = "candidate",
            provenance = "", note = "";
    }

    [Serializable] public sealed class MotionObservation
    {
        public string id = "", referenceId = "", start = "", end = "",
            visible = "", inference = "", status = "candidate", note = "";
    }

    [Serializable] public sealed class MotionCapability
    {
        // A reusable technical mapping; recipes refer to these IDs rather than duplicating
        // current implementation assumptions in every observation.
        public string id = "", feature = "", status = "partial", mapping = "",
            limits = "", note = "";
    }

    [Serializable] public sealed class MotionRecipe
    {
        public string id = "", title = "", family = "", intention = "",
            motion = "", typography = "", particles = "", timing = "",
            capability = "partial", safety = "", status = "candidate",
            observationIds = "", capabilityIds = "";
    }

    [Serializable] public sealed class MotionFeedback
    {
        public string id = "", recipeId = "", project = "", result = "",
            problems = "", status = "not_tested", note = "";
    }

    [Serializable] public sealed class MotionKnowledgeDocument
    {
        public string schema = LyricMotionKnowledge.Schema;
        public List<MotionReference> references = new List<MotionReference>();
        public List<MotionObservation> observations = new List<MotionObservation>();
        public List<MotionCapability> capabilities = new List<MotionCapability>();
        public List<MotionRecipe> recipes = new List<MotionRecipe>();
        public List<MotionFeedback> feedback = new List<MotionFeedback>();
    }

    public static class LyricMotionKnowledge
    {
        public const string Schema = "lyricparticlelive.motion-library/1";
        public const int MaxEntries = 1000, MaxText = 4000, MaxGuidance = 940;
        public static readonly string[] EvidenceStatuses = { "candidate", "external_ai", "user_checked" };
        public static readonly string[] CapabilityStatuses = { "supported", "partial", "future" };
        public static readonly string[] TestStatuses = { "not_tested", "editor_checked", "vrchat_checked" };
        public static readonly string[] Families = {
            "Cyber / Glitch", "Stellar / Emotional", "Minimal / Elegant",
            "Mathematical / Digital", "Kanji / Impact", "Mythic / Dust",
            "Celestial / Geometric"
        };

        public static IEnumerable<string> Ids(string csv)
        {
            return (csv ?? "").Split(',').Select(x => x.Trim()).Where(x => x.Length != 0);
        }

        static bool Has(string value, string[] allowed) { return allowed.Contains(value ?? ""); }

        static void Error(List<string> list, string owner, string field, string value, int limit)
        {
            if (value != null && value.Length > limit)
                list.Add(owner + "." + field + " が長すぎます（" + limit + "文字以内）。");
        }

        static void CheckId(List<string> errors, string kind, string id, HashSet<string> seen)
        {
            if (string.IsNullOrEmpty(id) || id.Length > 72 || !id.All(c =>
                c >= 'a' && c <= 'z' || c >= '0' && c <= '9' || c == '-' || c == '_'))
            {
                errors.Add(kind + " のID「" + id + "」は英小文字・数字・-・_ で1〜72文字にしてください。");
                return;
            }
            if (!seen.Add(id)) errors.Add(kind + " IDが重複しています: " + id);
        }

        // Errors block Save/Import. Unverified sources are allowed but NEVER upgraded automatically.
        public static List<string> Validate(MotionKnowledgeDocument doc)
        {
            var e = new List<string>();
            if (doc == null || doc.schema != Schema) { e.Add("Motion Knowledge Libraryのschemaが違います（show/1とは別形式です）。"); return e; }
            if (doc.references == null || doc.observations == null || doc.capabilities == null ||
                doc.recipes == null || doc.feedback == null)
            { e.Add("references/observations/capabilities/recipes/feedback は配列が必要です。"); return e; }
            if (doc.references.Count > MaxEntries || doc.observations.Count > MaxEntries ||
                doc.capabilities.Count > MaxEntries || doc.recipes.Count > MaxEntries || doc.feedback.Count > MaxEntries)
            { e.Add("項目数の上限（各1000件）を超えています。"); return e; }
            var refs = new HashSet<string>(); var obs = new HashSet<string>(); var caps = new HashSet<string>();
            var recipes = new HashSet<string>(); var feedback = new HashSet<string>();
            foreach (var s in doc.references)
            {
                if (s == null) { e.Add("referencesにnullがあります。"); continue; }
                CheckId(e, "作品", s.id, refs);
                if (string.IsNullOrWhiteSpace(s.work)) e.Add("作品名が空です: " + s.id);
                if (!Has(s.status, EvidenceStatuses)) e.Add("作品の確認状態が不正です: " + s.id);
                if (!string.IsNullOrWhiteSpace(s.url) && !s.url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                    e.Add("作品URLはhttps://で始めてください: " + s.id);
                foreach (var v in new[] { s.work, s.creator, s.url, s.provenance, s.note })
                    Error(e, s.id, "text", v, MaxText);
            }
            foreach (var o in doc.observations)
            {
                if (o == null) { e.Add("observationsにnullがあります。"); continue; }
                CheckId(e, "観察", o.id, obs);
                if (!refs.Contains(o.referenceId)) e.Add(o.id + ": 参照作品がありません: " + o.referenceId);
                if (string.IsNullOrWhiteSpace(o.visible)) e.Add(o.id + ": 観察記述（提供された候補内容）が空です。");
                if (!Has(o.status, EvidenceStatuses)) e.Add(o.id + ": 観察の確認状態が不正です。");
                if (!TimeCode(o.start) || !TimeCode(o.end)) e.Add(o.id + ": 時刻はmm:ssまたはhh:mm:ss（または空欄）で記入してください。");
                foreach (var v in new[] { o.visible, o.inference, o.note }) Error(e, o.id, "text", v, MaxText);
            }
            foreach (var c in doc.capabilities)
            {
                if (c == null) { e.Add("capabilitiesにnullがあります。"); continue; }
                CheckId(e, "実装対応", c.id, caps);
                if (string.IsNullOrWhiteSpace(c.feature)) e.Add(c.id + ": 対応機能名が空です。");
                if (!Has(c.status, CapabilityStatuses)) e.Add(c.id + ": 実装対応状態が不正です。");
                foreach (var v in new[] { c.feature, c.mapping, c.limits, c.note })
                    Error(e, c.id, "text", v, MaxText);
            }
            foreach (var r in doc.recipes)
            {
                if (r == null) { e.Add("recipesにnullがあります。"); continue; }
                CheckId(e, "レシピ", r.id, recipes);
                if (string.IsNullOrWhiteSpace(r.title)) e.Add(r.id + ": レシピ名が空です。");
                if (!Has(r.status, EvidenceStatuses)) e.Add(r.id + ": レシピの確認状態が不正です。");
                if (!Has(r.capability, CapabilityStatuses)) e.Add(r.id + ": 実装状態はsupported/partial/futureです。");
                foreach (var v in new[] { r.title, r.family, r.intention, r.motion, r.typography, r.particles, r.timing, r.safety, r.observationIds, r.capabilityIds })
                    Error(e, r.id, "text", v, MaxText);
                var seen = new HashSet<string>();
                foreach (string id in Ids(r.observationIds))
                {
                    if (!seen.Add(id)) e.Add(r.id + ": 観察IDが重複しています: " + id);
                    if (!obs.Contains(id)) e.Add(r.id + ": 観察IDが見つかりません: " + id);
                }
                seen.Clear();
                foreach (string id in Ids(r.capabilityIds))
                {
                    if (!seen.Add(id)) e.Add(r.id + ": Capability IDが重複しています: " + id);
                    if (!caps.Contains(id)) e.Add(r.id + ": Capability IDが見つかりません: " + id);
                }
            }
            foreach (var f in doc.feedback)
            {
                if (f == null) { e.Add("feedbackにnullがあります。"); continue; }
                CheckId(e, "検証", f.id, feedback);
                if (!recipes.Contains(f.recipeId)) e.Add(f.id + ": レシピIDが見つかりません: " + f.recipeId);
                if (!Has(f.status, TestStatuses)) e.Add(f.id + ": 検証状態が不正です。");
                foreach (var v in new[] { f.project, f.result, f.problems, f.note })
                    Error(e, f.id, "text", v, MaxText);
            }
            return e;
        }

        static bool TimeCode(string v)
        {
            if (string.IsNullOrWhiteSpace(v)) return true;
            var parts = v.Split(':');
            if (parts.Length < 2 || parts.Length > 3) return false;
            for (int i = 0; i < parts.Length; i++)
            {
                int n;
                if (!int.TryParse(parts[i], out n) || n < 0 || (i > 0 && n > 59)) return false;
            }
            return true;
        }

        // Exact JSON keys, explicit schema, bounded text, duplicate-key rejection via LyricJsonReader.
        static JsonObject Obj(params object[] fields)
        {
            var v = new JsonObject();
            for (int i = 0; i < fields.Length; i += 2) v.Add((string)fields[i], fields[i + 1] ?? "");
            return v;
        }

        static List<object> WriteArray<T>(IEnumerable<T> values, Func<T, JsonObject> writer)
        {
            return values.Select(v => (object)writer(v)).ToList();
        }

        public static string Serialize(MotionKnowledgeDocument d)
        {
            var e = Validate(d); if (e.Count > 0) throw new InvalidOperationException(string.Join("\n", e.ToArray()));
            var result = Obj("schema", Schema);
            result.Add("references", WriteArray(d.references, r => Obj("id", r.id, "work", r.work, "creator", r.creator, "url", r.url, "status", r.status, "provenance", r.provenance, "note", r.note)));
            result.Add("observations", WriteArray(d.observations, r => Obj("id", r.id, "referenceId", r.referenceId, "start", r.start, "end", r.end, "visible", r.visible, "inference", r.inference, "status", r.status, "note", r.note)));
            result.Add("capabilities", WriteArray(d.capabilities, r => Obj("id", r.id, "feature", r.feature, "status", r.status, "mapping", r.mapping, "limits", r.limits, "note", r.note)));
            result.Add("recipes", WriteArray(d.recipes, r => Obj("id", r.id, "title", r.title, "family", r.family, "intention", r.intention, "motion", r.motion, "typography", r.typography, "particles", r.particles, "timing", r.timing, "capability", r.capability, "safety", r.safety, "status", r.status, "observationIds", r.observationIds, "capabilityIds", r.capabilityIds)));
            result.Add("feedback", WriteArray(d.feedback, r => Obj("id", r.id, "recipeId", r.recipeId, "project", r.project, "result", r.result, "problems", r.problems, "status", r.status, "note", r.note)));
            string json = LyricJsonWriter.Write(result);
            // The shared strict parser has a 2MB limit: never save a library that it cannot reopen.
            if (json.Length > LyricJsonReader.MaxLength)
                throw new InvalidOperationException("ライブラリJSONが2MBを超えています。分割してエクスポートしてください。");
            return json;
        }

        static JsonObject Object(object value, string context)
        {
            var o = value as JsonObject;
            if (o == null) throw new LyricJsonException(context + " はオブジェクトである必要があります。");
            return o;
        }
        static string String(JsonObject o, string name)
        {
            if (!o.Contains(name)) throw new LyricJsonException(name + " がありません。");
            var s = o[name] as string;
            if (s == null) throw new LyricJsonException(name + " は文字列にしてください。");
            return s;
        }
        static List<object> Array(JsonObject o, string name)
        {
            if (!o.Contains(name) || !(o[name] is List<object>)) throw new LyricJsonException(name + " は配列にしてください。");
            var v = (List<object>)o[name];
            if (v.Count > MaxEntries) throw new LyricJsonException(name + " が多すぎます。");
            return v;
        }
        static void Keys(JsonObject o, params string[] allowed)
        {
            foreach (string key in o.Keys)
                if (!allowed.Contains(key)) throw new LyricJsonException("不明な項目: " + key);
        }

        public static MotionKnowledgeDocument Deserialize(string json)
        {
            var root = Object(LyricJsonReader.Parse(json), "root");
            Keys(root, "schema", "references", "observations", "capabilities", "recipes", "feedback");
            if (String(root, "schema") != Schema) throw new LyricJsonException("schemaが違います。show/1をここへ入力しないでください。");
            var d = new MotionKnowledgeDocument();
            foreach (var item in Array(root, "references"))
            {
                var o = Object(item, "reference");
                Keys(o, "id", "work", "creator", "url", "status", "provenance", "note");
                d.references.Add(new MotionReference {
                    id = String(o, "id"), work = String(o, "work"), creator = String(o, "creator"),
                    url = String(o, "url"), status = String(o, "status"), provenance = String(o, "provenance"), note = String(o, "note")
                });
            }
            foreach (var item in Array(root, "observations"))
            {
                var o = Object(item, "observation");
                Keys(o, "id", "referenceId", "start", "end", "visible", "inference", "status", "note");
                d.observations.Add(new MotionObservation {
                    id = String(o, "id"), referenceId = String(o, "referenceId"), start = String(o, "start"),
                    end = String(o, "end"), visible = String(o, "visible"), inference = String(o, "inference"),
                    status = String(o, "status"), note = String(o, "note")
                });
            }
            // Allow early motion-library/1 files without the optional capability table.
            if (root.Contains("capabilities"))
                foreach (var item in Array(root, "capabilities"))
                {
                    var o = Object(item, "capability");
                    Keys(o, "id", "feature", "status", "mapping", "limits", "note");
                    d.capabilities.Add(new MotionCapability {
                        id = String(o, "id"), feature = String(o, "feature"), status = String(o, "status"),
                        mapping = String(o, "mapping"), limits = String(o, "limits"), note = String(o, "note")
                    });
                }
            foreach (var item in Array(root, "recipes"))
            {
                var o = Object(item, "recipe");
                Keys(o, "id", "title", "family", "intention", "motion", "typography", "particles", "timing", "capability", "safety", "status", "observationIds", "capabilityIds");
                d.recipes.Add(new MotionRecipe {
                    id = String(o, "id"), title = String(o, "title"), family = String(o, "family"),
                    intention = String(o, "intention"), motion = String(o, "motion"), typography = String(o, "typography"),
                    particles = String(o, "particles"), timing = String(o, "timing"), capability = String(o, "capability"),
                    safety = String(o, "safety"), status = String(o, "status"), observationIds = String(o, "observationIds"),
                    capabilityIds = o.Contains("capabilityIds") ? String(o, "capabilityIds") : ""
                });
            }
            foreach (var item in Array(root, "feedback"))
            {
                var o = Object(item, "feedback");
                Keys(o, "id", "recipeId", "project", "result", "problems", "status", "note");
                d.feedback.Add(new MotionFeedback {
                    id = String(o, "id"), recipeId = String(o, "recipeId"), project = String(o, "project"),
                    result = String(o, "result"), problems = String(o, "problems"), status = String(o, "status"),
                    note = String(o, "note")
                });
            }
            var issues = Validate(d);
            if (issues.Count > 0) throw new LyricJsonException(string.Join("\n", issues.ToArray()));
            return d;
        }

        // Exported advice is natural-language guidance, NOT a new show/1 field or trusted video fact.
        // The AI Director separately publishes its exact valid field names and value bounds.
        public static string ForAiDirector(MotionRecipe r, MotionKnowledgeDocument library)
        {
            if (r == null) throw new ArgumentNullException("r");
            // Keep the trusted instructions at the front so a long user-entered recipe
            // cannot truncate the crucial 'not verified / valid show/1 only' boundary.
            bool unverified = r.status != "user_checked" || library == null ||
                !Ids(r.observationIds).Any() ||
                Ids(r.observationIds).Any(id => library.observations == null ||
                    !library.observations.Any(o => o != null && o.id == id && o.status == "user_checked"));
            var note = new StringBuilder();
            note.Append("参考演出候補（観察を自動検証したものではありません）。")
                .Append("このレシピは").Append(r.capability).Append(" / ")
                .Append(unverified ? "出典・映像の未検証情報を含む。" : "紐付けられた観察はユーザー確認済み。")
                .Append("現行show/1で許可された項目だけで再現可能な部分を選び、未対応はnotesに明記。")
                .Append("歌詞本文は変更せず、VR負荷・眩しさ・点滅を抑える。");
            AppendHint(note, "名前", r.title, 90);
            AppendHint(note, "系統", r.family, 70);
            AppendHint(note, "目的", r.intention, 120);
            AppendHint(note, "動き", r.motion, 180);
            AppendHint(note, "文字", r.typography, 120);
            AppendHint(note, "粒子", r.particles, 120);
            AppendHint(note, "タイミング", r.timing, 80);
            AppendHint(note, "VR安全", r.safety, 110);
            string value = note.ToString().Replace('\r', ' ').Replace('\n', ' ');
            if (value.Length > MaxGuidance) value = value.Substring(0, MaxGuidance - 1) + "…";
            return value;
        }

        static void AppendHint(StringBuilder b, string label, string text, int limit)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            string clean = text.Trim().Replace('\r', ' ').Replace('\n', ' ');
            if (clean.Length > limit) clean = clean.Substring(0, limit - 1) + "…";
            b.Append(' ').Append(label).Append(':').Append(clean).Append('。');
        }


        // Copy-only guidance for Gemini or another external video research tool.
        // The model must say when it could not actually watch the video. No YouTube
        // access, frame extraction or AI API is implemented in the Unity package.
        public static string ResearchPrompt(MotionReference reference)
        {
            if (reference == null) throw new ArgumentNullException("reference");
            var b = new StringBuilder();
            b.Append("次の参考MVについて、視聴可能な場合だけ時間帯別の演出観察記録を作成してください。\n");
            b.Append("作品: ").Append(reference.work).Append("\n作者: ").Append(reference.creator).Append("\n");
            if (!string.IsNullOrWhiteSpace(reference.url)) b.Append("URL: ").Append(reference.url).Append("\n");
            else b.Append("URL: 未特定。映像を特定できない場合は推測で埋めないでください。\n");
            b.Append("重要: 動画を直接視聴できなかった場合、視聴済みやフレーム確認済みと名乗らず「映像未確認」と明記してください。\n");
            b.Append("出力: 各シーンの開始/終了mm:ss、観察できた文字の動き・配置・色・粒子、そこから推測した制作方法、確かめるべき点を別欄に記載。\n");
            b.Append("文字が見えた事実と演出上の推測を混ぜず、実際に確認できなかった時間・速度・BPM・数値を創作しないでください。\n");
            b.Append("VRChat用途: 歌詞の可読性・視界遮断・強い連続点滅・HDR白飛び・粒子の負荷についても指摘してください。\n");
            b.Append("歌詞本文の長い転載は不要です。解析結果は未検証の候補としてMotion Knowledge Libraryへ取り込み、ユーザーが後で原映像と照合します。");
            return b.ToString();
        }

        // Safe merge is additive: existing IDs and their user edits always win.
        public static int MergeMissing(MotionKnowledgeDocument target, MotionKnowledgeDocument incoming)
        {
            if (Validate(target).Count != 0 || Validate(incoming).Count != 0)
                throw new InvalidOperationException("統合する前に両方のライブラリを検証してください。");
            int added = 0;
            foreach (var r in incoming.references)
                if (!target.references.Any(x => x.id == r.id)) { target.references.Add(r); added++; }
            foreach (var r in incoming.observations)
                if (!target.observations.Any(x => x.id == r.id)) { target.observations.Add(r); added++; }
            foreach (var r in incoming.capabilities)
                if (!target.capabilities.Any(x => x.id == r.id)) { target.capabilities.Add(r); added++; }
            foreach (var r in incoming.recipes)
                if (!target.recipes.Any(x => x.id == r.id)) { target.recipes.Add(r); added++; }
            foreach (var r in incoming.feedback)
                if (!target.feedback.Any(x => x.id == r.id)) { target.feedback.Add(r); added++; }
            var errors = Validate(target);
            if (errors.Count != 0) throw new InvalidOperationException(string.Join("\n", errors.ToArray()));
            return added;
        }

        public static string UniqueId(IEnumerable<string> existing, string prefix)
        {
            var ids = new HashSet<string>(existing);
            for (int i = 1; i <= MaxEntries + 1; i++)
            {
                string id = prefix + "-" + i.ToString("000");
                if (!ids.Contains(id)) return id;
            }
            throw new InvalidOperationException("新しいIDを発行できません。");
        }
    }
}
