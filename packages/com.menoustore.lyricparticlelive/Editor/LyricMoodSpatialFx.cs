using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using UnityEngine;

namespace LyricParticleLive
{
    // AI Director x Spatial FX (Phase D2), Unity-independent. Turns the `ripple` / `magicCircle` entries of mood/1 `suggestions` into D1 Spatial FX
    // events, previews them against a Spatial FX settings asset, and applies them only on request (all-or-nothing, caller records Undo).
    // mood/1 is not changed: a suggestion only carries effect / start / end / note, so everything else comes from the explicit defaults below
    // and is reported as a default, never as something the AI decided. Reading a mood/1 document never writes anything.
    public enum MoodSpatialFxChange { Add, Update, Remove, Unchanged }

    public sealed class MoodSpatialFxRow
    {
        public MoodSpatialFxChange Change;
        public string Key, Note;                          // Note = the AI's own text of the suggestion (if any)
        public LyricSpatialFxEvent Event;                 // the event as it will be after applying (null for Remove: the event being removed)
        public LyricSpatialFxEvent Existing;              // current event this row refers to (Update / Remove / Unchanged)
        public float AiStart, AiEnd;                      // what the AI said (Add / Update / Unchanged)
        public readonly List<string> AiFields = new List<string>(), DefaultFields = new List<string>();
        public string Detail;                             // one line on what changes
    }

    public sealed class MoodSpatialFxPlan
    {
        public readonly List<MoodSpatialFxRow> Rows = new List<MoodSpatialFxRow>();
        public readonly List<string> Errors = new List<string>(), Warnings = new List<string>();
        public List<LyricSpatialFxEvent> Result;          // the whole event list after applying (only when there are no errors)
        public int Suggestions;                           // ripple / magicCircle entries found in the document
        public bool HasSettings, RemoveStale;
        public int Count(MoodSpatialFxChange c) { return Rows.Count(r => r.Change == c); }
        public int Changes { get { return Rows.Count(r => r.Change != MoodSpatialFxChange.Unchanged); } }
        public bool CanApply { get { return HasSettings && Errors.Count == 0 && Changes > 0 && Result != null; } }
    }

    public static class LyricMoodSpatialFx
    {
        // Fields the AI never sets (suggestions only have effect / start / end). Shown as "default" in the preview.
        public static readonly string[] DefaultFieldNames = { "位置", "回転", "半径", "色", "発光倍率", "不透明度", "count", "motion", "expansion" };
        public static readonly string[] AiFieldNames = { "effect", "start", "end（長さ）" };
        const float Eps = 1e-4f;

        public static bool IsSpatialFxId(string effect) { return Array.IndexOf(LyricSpatialFxParams.TypeIds, effect) >= 0; }

        // The explicit default look of each effect (the D1 demo placement: floor ripple under the lyric / upright circle behind it, live-origin space).
        // Fixed constants: the same suggestion always gives the same event.
        public static LyricSpatialFxEvent Defaults(LyricSpatialFxType type)
        {
            if (type == LyricSpatialFxType.Ripple)
                return new LyricSpatialFxEvent { type = type, position = new Vector3(0, .02f, 1.2f), rotation = new Vector3(90, 0, 0), radius = 1.6f, color = new Color(.45f, .85f, 1, 1), intensity = 1.5f, opacity = 1, count = 3, motion = .5f, expansion = .9f };
            return new LyricSpatialFxEvent { type = type, position = new Vector3(0, 1.4f, 1.6f), rotation = new Vector3(0, 0, 0), radius = 1.1f, color = new Color(.85f, .55f, 1, 1), intensity = 2, opacity = 1, count = 6, motion = .15f, expansion = .6f };
        }

        static string F(float v) { return v.ToString("0.###", CultureInfo.InvariantCulture); }

        // Stable identity of a suggestion: effect | start | ordinal among suggestions with the same effect and start.
        // The end is not part of it, so a changed length updates the event instead of adding a second one.
        static string Key(string effect, float start, int ordinal) { return effect + "|" + F(start) + "|#" + ordinal; }

        public static MoodSpatialFxPlan Plan(MoodDoc doc, LyricSpatialFxSettings settings, LyricPerformance performance, float duration, bool removeStale)
        {
            var plan = new MoodSpatialFxPlan { HasSettings = settings != null, RemoveStale = removeStale };
            if (doc == null) { plan.Errors.Add("検証済みの分析JSONがありません。"); return plan; }
            var existing = settings != null ? settings.events : new List<LyricSpatialFxEvent>();
            var result = existing.Select(e => e).ToList();   // same objects until a row replaces them
            var ordinals = new Dictionary<string, int>();
            var keys = new HashSet<string>();
            var adds = new List<LyricSpatialFxEvent>();
            var removed = new List<int>();
            var updated = new Dictionary<int, LyricSpatialFxEvent>();

            foreach (var s in doc.Suggestions)
            {
                if (!IsSpatialFxId(s.Effect)) continue;
                plan.Suggestions++;
                string name = "提案「" + s.Effect + "」" + (s.HasRange ? " " + F(s.Start) + "〜" + F(s.End) + "秒" : "");
                if (!s.HasRange) { plan.Errors.Add(name + ": start と end がありません。Spatial FXには時刻が必要です。"); continue; }
                float len = s.End - s.Start;
                if (float.IsNaN(len) || float.IsInfinity(len) || s.Start < 0) { plan.Errors.Add(name + ": 時刻が不正です。"); continue; }
                if (duration > 0 && s.Start >= duration) { plan.Errors.Add(name + ": 開始が曲の長さ（" + F(duration) + "秒）以降です。"); continue; }
                if (duration > 0 && s.End > duration + .001f) { plan.Errors.Add(name + ": 終了が曲の長さ（" + F(duration) + "秒）を超えています。"); continue; }
                if (len < LyricSpatialFxParams.MinDuration || len > LyricSpatialFxParams.MaxDuration)
                { plan.Errors.Add(name + ": 長さは " + LyricSpatialFxParams.MinDuration + "〜" + LyricSpatialFxParams.MaxDuration + " 秒にしてください（" + F(len) + "秒）。"); continue; }

                LyricSpatialFxType type; LyricSpatialFxParams.TryParseType(s.Effect, out type);
                string group = s.Effect + "|" + F(s.Start);
                int ordinal; ordinals.TryGetValue(group, out ordinal); ordinals[group] = ordinal + 1;
                string key = Key(s.Effect, s.Start, ordinal);
                keys.Add(key);
                var row = new MoodSpatialFxRow { Key = key, Note = s.Note, AiStart = s.Start, AiEnd = s.End };
                row.AiFields.AddRange(AiFieldNames); row.DefaultFields.AddRange(DefaultFieldNames);
                if (ordinal > 0) plan.Warnings.Add(name + ": 同じ種類・同じ開始時刻の提案が重なっています（" + (ordinal + 1) + "件目）。既定の位置が同じなので、配置を調整してください。");

                int at = existing.FindIndex(e => e != null && e.aiKey == key);
                if (at < 0)
                {
                    var ev = Defaults(type);
                    ev.aiKey = key; ev.label = "AI提案 " + s.Effect + " " + F(s.Start) + "秒"; ev.start = s.Start; ev.duration = len;
                    row.Change = MoodSpatialFxChange.Add; row.Event = ev;
                    row.Detail = "追加: " + F(s.Start) + "〜" + F(s.End) + "秒（位置・半径・色などは既定値）";
                    adds.Add(ev);
                }
                else
                {
                    var cur = existing[at];
                    row.Existing = cur; row.Event = cur;
                    row.DefaultFields.Clear(); row.DefaultFields.Add("（既に追加済み。位置・色などは現在の値を保持）");
                    if (cur.anchor != LyricSpatialFxAnchor.Absolute)
                    { row.Change = MoodSpatialFxChange.Unchanged; row.Detail = "変更なし（行基準に変更済みのため時刻は触りません）"; }
                    else if (Math.Abs(cur.start - s.Start) <= Eps && Math.Abs(cur.duration - len) <= Eps)
                    { row.Change = MoodSpatialFxChange.Unchanged; row.Detail = "変更なし（同じ提案を適用済み）"; }
                    else
                    {
                        var ev = cur.Copy(); ev.start = s.Start; ev.duration = len;
                        row.Change = MoodSpatialFxChange.Update; row.Event = ev;
                        row.Detail = "更新: " + F(cur.start) + "+" + F(cur.duration) + "秒 → " + F(s.Start) + "+" + F(len) + "秒（時刻と長さだけ。位置・色などは保持）";
                        updated[at] = ev;
                    }
                }
                plan.Rows.Add(row);
            }

            // Events an earlier AI apply created that this document no longer proposes. Hand-made events (empty aiKey) are never candidates.
            for (int i = 0; i < existing.Count; i++)
            {
                var e = existing[i];
                if (e == null || string.IsNullOrEmpty(e.aiKey) || keys.Contains(e.aiKey)) continue;
                var row = new MoodSpatialFxRow { Key = e.aiKey, Existing = e, Event = e };
                if (removeStale)
                {
                    row.Change = MoodSpatialFxChange.Remove; row.Detail = "削除: 以前のAI提案で追加され、今回の提案にないイベント";
                    removed.Add(i); plan.Rows.Add(row);
                }
                else plan.Warnings.Add("以前のAI提案で追加したイベント「" + e.label + "」は、今回の提案にありません。残します（削除するには「今回の提案にないAI追加分も削除」を有効にしてください）。");
            }

            if (plan.Suggestions == 0) return plan;
            if (settings == null) { plan.Errors.Add("Spatial FX設定が指定されていません。"); return plan; }
            if (plan.Errors.Count > 0) return plan;

            for (int i = existing.Count - 1; i >= 0; i--)
            {
                if (removed.Contains(i)) result.RemoveAt(i);
                else if (updated.ContainsKey(i)) result[i] = updated[i];
            }
            result.AddRange(adds);

            // The whole resulting list must be a valid D1 plan (ranges, count limit, ends inside the song). Nothing is applied otherwise.
            if (result.Count > 0 && plan.Changes > 0)
            {
                var check = LyricSpatialFxPlanner.Plan(result, performance, settings.songDuration);
                foreach (string e in check.errors) plan.Errors.Add("適用後のSpatial FX設定が出力できません: " + e);
                foreach (string w in check.warnings) plan.Warnings.Add(w);
            }
            if (plan.Errors.Count == 0) plan.Result = result;
            return plan;
        }

        // Re-plans and mutates only when everything is valid and something changes. `beforeMutate` runs first (Undo.RecordObject); the settings are
        // replaced in one step, so a failure before that point changes nothing.
        public static MoodSpatialFxPlan ApplyChecked(MoodDoc doc, LyricSpatialFxSettings settings, LyricPerformance performance, float duration, bool removeStale, Action<LyricSpatialFxSettings> beforeMutate)
        {
            var plan = Plan(doc, settings, performance, duration, removeStale);
            if (!plan.CanApply) return plan;
            if (beforeMutate != null) beforeMutate(settings);
            settings.events = new List<LyricSpatialFxEvent>(plan.Result);
            return plan;
        }

        // Display helpers (the window only formats these).
        public static string Describe(LyricSpatialFxEvent e)
        {
            var c = CultureInfo.InvariantCulture;
            return LyricSpatialFxParams.IdOf(e.type) + " " + F(e.start) + "〜" + F(e.End) + "秒（" + F(e.duration) + "秒） 位置 (" + F(e.position.x) + ", " + F(e.position.y) + ", " + F(e.position.z) + ") 回転 (" + F(e.rotation.x) + ", " + F(e.rotation.y) + ", " + F(e.rotation.z) + ") 半径 " + F(e.radius) + "m 色 (" + F(e.color.r) + ", " + F(e.color.g) + ", " + F(e.color.b) + ")";
        }
    }
}
