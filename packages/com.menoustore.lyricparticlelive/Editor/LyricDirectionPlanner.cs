using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace LyricParticleLive
{
    public sealed class DirectionChange
    {
        public string Scope, Field, Before, After;
    }

    public sealed class DirectionPlan
    {
        public DirectionDoc Doc;
        public readonly List<string> Errors = new List<string>();
        public readonly List<string> Warnings = new List<string>();
        public readonly List<DirectionChange> Changes = new List<DirectionChange>();
        public int UnchangedCount;
        public bool CanApply { get { return Errors.Count == 0 && Changes.Count > 0; } }
    }

    // Export / validate / diff / apply for direction JSON.
    // Partial-apply safety: unspecified fields keep their current *resolved* value. A line or character is only switched to
    // its own style (customStyle/custom) via exactly the same copy that the editor UI performs (song.LineStyle), so what
    // Build() sees for every unspecified field is unchanged. The only side effect is that a touched line/character stops
    // following later changes to the common settings; this is reported in the plan.
    public static class LyricDirectionPlanner
    {
        static readonly FieldInfo[] StyleInfo = typeof(CharacterStyle).GetFields(BindingFlags.Public | BindingFlags.Instance);

        // ---------- export ----------

        public static string Export(LyricSong song)
        {
            if (song == null) throw new ArgumentNullException("song");
            var root = new JsonObject();
            root.Add("schema", LyricDirectionSchema.SchemaId);
            var info = new JsonObject();
            info.Add("bpm", song.bpm); info.Add("lineCount", song.lines.Count); info.Add("duration", song.Duration);
            root.Add("info", info);

            var common = new JsonObject();
            foreach (var f in LyricDirectionSchema.AllFields.Where(f => f.InCommon)) common.Add(f.Name, ToJson(f, Get(song, f)));
            root.Add("common", common);

            var lines = new List<object>();
            for (int li = 0; li < song.lines.Count; li++)
            {
                var line = song.lines[li];
                var o = new JsonObject();
                o.Add("index", li); o.Add("text", line.text ?? ""); o.Add("start", line.start); o.Add("end", line.end);
                if (line.customStyle)
                {
                    var style = new JsonObject();
                    foreach (var f in LyricDirectionSchema.StyleFields) style.Add(f.Name, ToJson(f, Get(line.style, f)));
                    foreach (var f in LyricDirectionSchema.LayoutFields) style.Add(f.Name, ToJson(f, Get(line, f)));
                    o.Add("style", style);
                }
                if (InSync(line))
                {
                    var chars = new List<object>();
                    for (int ci = 0; ci < line.characters.Count; ci++)
                    {
                        var c = line.characters[ci];
                        if (!c.custom) continue;
                        var co = new JsonObject();
                        co.Add("index", ci); co.Add("char", line.text[ci].ToString());
                        var style = new JsonObject();
                        foreach (var f in LyricDirectionSchema.StyleFields) if (f.InCharacter) style.Add(f.Name, ToJson(f, Get(c.style, f)));
                        co.Add("style", style);
                        chars.Add(co);
                    }
                    if (chars.Count > 0) o.Add("characters", chars);
                }
                lines.Add(o);
            }
            root.Add("lines", lines);
            return LyricJsonWriter.Write(root);
        }

        static object ToJson(DirectionField f, object value)
        {
            switch (f.Kind)
            {
                case DirectionFieldKind.Float: return (float)value;
                case DirectionFieldKind.Bool: return (bool)value;
                case DirectionFieldKind.Vec2: { var v = (Vector2)value; return new List<object> { v.x, v.y }; }
                case DirectionFieldKind.Vec3: { var v = (Vector3)value; return new List<object> { v.x, v.y, v.z }; }
                case DirectionFieldKind.Color: { var v = (Color)value; return new List<object> { v.r, v.g, v.b, v.a }; }
                default:
                {
                    int i = (int)value;
                    if (i < 0 || i >= f.Ids.Length) throw new InvalidOperationException("「" + f.Name + "」に未対応の値 " + i + " があるため書き出せません。");
                    return f.Ids[i];
                }
            }
        }

        // ---------- field access (whitelisted fields only) ----------

        static object Get(object target, DirectionField f)
        {
            var info = target.GetType().GetField(f.Name, BindingFlags.Public | BindingFlags.Instance);
            if (info == null) throw new InvalidOperationException(target.GetType().Name + " に " + f.Name + " がありません。");
            return info.GetValue(target);
        }

        static void Set(object target, DirectionField f, DirectionOp op)
        {
            var info = target.GetType().GetField(f.Name, BindingFlags.Public | BindingFlags.Instance);
            if (info == null) throw new InvalidOperationException(target.GetType().Name + " に " + f.Name + " がありません。");
            info.SetValue(target, Value(op));
        }

        static object Value(DirectionOp op)
        {
            var n = op.Numbers;
            switch (op.Field.Kind)
            {
                case DirectionFieldKind.Float: return n[0];
                case DirectionFieldKind.Vec2: return new Vector2(n[0], n[1]);
                case DirectionFieldKind.Vec3: return new Vector3(n[0], n[1], n[2]);
                case DirectionFieldKind.Color: return new Color(n[0], n[1], n[2], n[3]);
                case DirectionFieldKind.Bool: return op.Bool;
                default: return op.EnumIndex;
            }
        }

        static string Format(DirectionField f, object v)
        {
            Func<float, string> n = x => x.ToString("0.######", CultureInfo.InvariantCulture);
            switch (f.Kind)
            {
                case DirectionFieldKind.Float: return n((float)v);
                case DirectionFieldKind.Vec2: { var a = (Vector2)v; return "[" + n(a.x) + ", " + n(a.y) + "]"; }
                case DirectionFieldKind.Vec3: { var a = (Vector3)v; return "[" + n(a.x) + ", " + n(a.y) + ", " + n(a.z) + "]"; }
                case DirectionFieldKind.Color: { var a = (Color)v; return "[" + n(a.r) + ", " + n(a.g) + ", " + n(a.b) + ", " + n(a.a) + "]"; }
                case DirectionFieldKind.Bool: return (bool)v ? "true" : "false";
                default: { int i = (int)v; return i >= 0 && i < f.Ids.Length ? f.Ids[i] : "#" + i; }
            }
        }

        // ---------- resolved (effective) values, identical to what LyricTimelineBuilder.Build uses ----------

        static bool InSync(LyricLine line)
        {
            if (line.characters == null) return false;
            string text = line.text ?? "";
            if (line.characters.Count != text.Length) return false;
            for (int i = 0; i < text.Length; i++) if (line.characters[i].character != text[i].ToString()) return false;
            return true;
        }

        static object LineValue(LyricSong song, LyricLine line, DirectionField f)
        {
            if (f.Layout) return Get(line.customStyle ? (object)line : song, f);
            return Get(line.customStyle ? line.style : song.DefaultStyle(), f);
        }

        static CharacterStyle CharStyle(LyricSong song, LyricLine line, int ci)
        {
            return line.characters[ci].custom ? line.characters[ci].style : song.LineStyle(line);
        }

        static object CharValue(LyricSong song, LyricLine line, int ci, DirectionField f)
        {
            return Get(CharStyle(song, line, ci), f);
        }

        // The resolved values of one line in the JSON form of lines[].style (prompt reference for a limited re-proposal: what the line looks like now).
        internal static JsonObject ResolvedLineStyle(LyricSong song, LyricLine line)
        {
            var style = new JsonObject();
            foreach (var f in LyricDirectionSchema.StyleFields) style.Add(f.Name, ToJson(f, LineValue(song, line, f)));
            foreach (var f in LyricDirectionSchema.LayoutFields) style.Add(f.Name, ToJson(f, LineValue(song, line, f)));
            return style;
        }

        // ---------- plan ----------

        public static DirectionPlan Plan(LyricSong song, DirectionDoc doc)
        {
            var plan = new DirectionPlan { Doc = doc };
            if (song == null) { plan.Errors.Add("対象の歌詞プロジェクトがありません。"); return plan; }
            if (doc == null) { plan.Errors.Add("検証済みのJSONがありません。"); return plan; }
            CheckTargets(song, doc, plan);
            if (plan.Errors.Count > 0) return plan;

            LyricSong clone = null;
            try
            {
                clone = UnityEngine.Object.Instantiate(song);
                clone.hideFlags = HideFlags.HideAndDontSave;
                ApplyCore(clone, doc);
                BuildChanges(song, clone, doc, plan);
                SelfCheck(song, clone, doc, plan);
                TimingCheck(song, clone, plan);
                MotionCheck(clone, doc, plan);
            }
            catch (Exception ex) { plan.Errors.Add("内部エラー: " + ex.Message); }
            finally { if (clone != null) UnityEngine.Object.DestroyImmediate(clone); }
            if (plan.Errors.Count > 0) plan.Changes.Clear();
            return plan;
        }

        // Validates, then (only if everything is valid) runs beforeMutate and mutates. Never partially applies.
        public static DirectionPlan ApplyChecked(LyricSong song, DirectionDoc doc, Action beforeMutate)
        {
            var plan = Plan(song, doc);
            if (!plan.CanApply) return plan;
            if (beforeMutate != null) beforeMutate();
            ApplyCore(song, doc);
            return plan;
        }

        static string Preview(string s) { s = s ?? ""; return s.Length > 12 ? s.Substring(0, 12) + "…" : s; }
        static string LineLabel(int li, LyricLine line) { return "行 " + (li + 1) + "（index " + li + "）「" + Preview(line.text) + "」"; }

        static void CheckTargets(LyricSong song, DirectionDoc doc, DirectionPlan plan)
        {
            if (doc.InfoLineCount >= 0 && doc.InfoLineCount != song.lines.Count)
                plan.Warnings.Add("info.lineCount（" + doc.InfoLineCount + "）と現在の行数（" + song.lines.Count + "）が異なります。行はindexと歌詞で照合します。");
            foreach (var dl in doc.Lines)
            {
                if (dl.Index >= song.lines.Count) { plan.Errors.Add("lines index " + dl.Index + ": この歌詞プロジェクトには行 index 0〜" + (song.lines.Count - 1) + " しかありません。"); continue; }
                var line = song.lines[dl.Index];
                if (!string.Equals(line.text ?? "", dl.Text, StringComparison.Ordinal))
                {
                    plan.Errors.Add("lines index " + dl.Index + ": 歌詞が一致しません。現在「" + Preview(line.text) + "」/ JSON「" + Preview(dl.Text) + "」");
                    continue;
                }
                if (dl.Chars.Count == 0) continue;
                if (!InSync(line)) { plan.Errors.Add("lines index " + dl.Index + ": 文字データが歌詞と同期していません。AI Directorの「手動仕上げ」でその行の「詳細」タブを一度開いてから再実行してください。"); continue; }
                foreach (var dc in dl.Chars)
                {
                    if (dc.Index >= line.text.Length) { plan.Errors.Add("lines index " + dl.Index + " 文字 index " + dc.Index + ": 範囲外です（0〜" + (line.text.Length - 1) + "）。"); continue; }
                    if (line.text[dc.Index].ToString() != dc.Char)
                        plan.Errors.Add("lines index " + dl.Index + " 文字 index " + dc.Index + ": 文字が一致しません。現在「" + line.text[dc.Index] + "」/ JSON「" + Preview(dc.Char) + "」");
                }
            }
        }

        // ---------- apply core (used on a clone for planning and on the real song when applying) ----------

        static bool Differs(object current, DirectionOp op) { return !current.Equals(Value(op)); }

        static void ApplyCore(LyricSong song, DirectionDoc doc)
        {
            foreach (var op in doc.Common) if (Differs(Get(song, op.Field), op)) Set(song, op.Field, op);
            foreach (var dl in doc.Lines.OrderBy(l => l.Index))
            {
                var line = song.lines[dl.Index];
                List<float> delaysBefore, endsBefore;
                ResolvedTiming(song, line, out delaysBefore, out endsBefore);
                ApplyLine(song, line, dl);
                // A new AI timing becomes the new baseline: forget the manual nudge only for the side the AI actually changed.
                List<float> delaysAfter, endsAfter;
                ResolvedTiming(song, line, out delaysAfter, out endsAfter);
                if (!delaysBefore.SequenceEqual(delaysAfter)) line.manualAppearShift = 0;
                if (!endsBefore.SequenceEqual(endsAfter)) line.manualExitShift = 0;
                // Same for the motion / look / particle fields edited by hand: what the AI specifies becomes the new baseline.
                LyricManualStyle.OnDirectionApplied(line, dl.Ops.Select(op => op.Field.Name));
            }
        }

        static void ResolvedTiming(LyricSong song, LyricLine line, out List<float> delays, out List<float> ends)
        {
            var lineStyle = song.LineStyle(line);
            delays = new List<float> { lineStyle.delay }; ends = new List<float> { lineStyle.endOffset };
            if (line.characters == null) return;
            foreach (var c in line.characters)
            {
                var s = c.custom ? c.style : lineStyle;
                delays.Add(s.delay); ends.Add(s.endOffset);
            }
        }

        static void ApplyLine(LyricSong song, LyricLine line, DirectionLine dl)
        {
            if (dl.Ops.Any(op => Differs(LineValue(song, line, op.Field), op)))
            {
                if (!line.customStyle)
                {
                    // Same sequence as the old lyric editor's SaveLineStyle: freeze the current resolved values.
                    line.spacing = song.spacing; line.stagger = song.stagger; line.staggerOrder = song.staggerOrder;
                    line.style = song.LineStyle(line);
                    line.customStyle = true;
                }
                foreach (var op in dl.Ops) Set(op.Field.Layout ? (object)line : line.style, op.Field, op);
            }
            foreach (var dc in dl.Chars.OrderBy(c => c.Index))
            {
                var character = line.characters[dc.Index];
                var current = CharStyle(song, line, dc.Index);
                if (!dc.Ops.Any(op => Differs(Get(current, op.Field), op))) continue;
                if (!character.custom) { character.style = song.LineStyle(line); character.custom = true; }
                foreach (var op in dc.Ops) Set(character.style, op.Field, op);
            }
        }

        // ---------- diff ----------

        static void AddChange(DirectionPlan plan, string scope, DirectionField f, object before, object after)
        {
            if (before.Equals(after)) { plan.UnchangedCount++; return; }
            plan.Changes.Add(new DirectionChange { Scope = scope, Field = f.Name, Before = Format(f, before), After = Format(f, after) });
        }

        static void BuildChanges(LyricSong song, LyricSong clone, DirectionDoc doc, DirectionPlan plan)
        {
            int before = plan.Changes.Count;
            foreach (var op in doc.Common) AddChange(plan, "共通", op.Field, Get(song, op.Field), Get(clone, op.Field));
            if (plan.Changes.Count > before)
            {
                int custom = song.lines.Count(l => l.customStyle);
                if (custom > 0) plan.Warnings.Add("共通設定の変更は、行設定を持つ " + custom + " 行には反映されません（その行の値が優先されます）。");
            }
            foreach (var dl in doc.Lines.OrderBy(l => l.Index))
            {
                var line = song.lines[dl.Index]; var newLine = clone.lines[dl.Index];
                int start = plan.Changes.Count;
                foreach (var op in dl.Ops) AddChange(plan, LineLabel(dl.Index, line), op.Field, LineValue(song, line, op.Field), LineValue(clone, newLine, op.Field));
                if (plan.Changes.Count > start && !line.customStyle)
                    plan.Warnings.Add(LineLabel(dl.Index, line) + ": 未指定の項目は現在値のまま維持し、この行は以降、共通設定の変更に追従しなくなります。");
                foreach (var dc in dl.Chars.OrderBy(c => c.Index))
                {
                    string label = "行 " + (dl.Index + 1) + " 文字 " + (dc.Index + 1) + "（index " + dc.Index + "）「" + dc.Char + "」";
                    int cs = plan.Changes.Count;
                    foreach (var op in dc.Ops) AddChange(plan, label, op.Field, CharValue(song, line, dc.Index, op.Field), CharValue(clone, newLine, dc.Index, op.Field));
                    if (plan.Changes.Count > cs && !line.characters[dc.Index].custom)
                        plan.Warnings.Add(label + ": 未指定の項目は行の現在値のまま維持し、この文字は以降、行設定の変更に追従しなくなります。");
                }
            }
            if (plan.Changes.Count == 0) plan.Warnings.Add("現在の設定と差がありません（変更なし）。");
        }

        // ---------- safety nets ----------

        // UnityEngine.Object fields (music / previewProfile / font) are compared with Unity's own == so that null and a destroyed ("fake null")
        // reference are the same, and two real references are the same only when they point to the same object. Everything else uses Equals.
        internal static bool SameValue(object a, object b)
        {
            if (a is UnityEngine.Object || b is UnityEngine.Object) return (a as UnityEngine.Object) == (b as UnityEngine.Object);
            return Equals(a, b);
        }

        static List<string> ChangedStyleFields(CharacterStyle a, CharacterStyle b)
        {
            return StyleInfo.Where(f => !f.GetValue(a).Equals(f.GetValue(b))).Select(f => f.Name).ToList();
        }

        // Any change that no op asked for (wrong line/character touched, non-whitelisted field changed) blocks the apply.
        static void SelfCheck(LyricSong song, LyricSong clone, DirectionDoc doc, DirectionPlan plan)
        {
            var common = new HashSet<string>(doc.Common.Select(o => o.Field.Name));
            var lineNames = doc.Lines.ToDictionary(l => l.Index, l => new HashSet<string>(l.Ops.Select(o => o.Field.Name)));
            var charNames = new Dictionary<long, HashSet<string>>();
            foreach (var l in doc.Lines) foreach (var c in l.Chars) charNames[(long)l.Index * 100000 + c.Index] = new HashSet<string>(c.Ops.Select(o => o.Field.Name));

            foreach (var f in typeof(LyricSong).GetFields(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                if (f.Name == "lines" || common.Contains(f.Name)) continue;
                if (!SameValue(f.GetValue(song), f.GetValue(clone))) plan.Errors.Add("整合性エラー: 指定されていない共通項目「" + f.Name + "」が変わります。適用を中止しました。");
            }
            if (song.lines.Count != clone.lines.Count) { plan.Errors.Add("整合性エラー: 行数が変わります。"); return; }
            for (int li = 0; li < song.lines.Count; li++)
            {
                var a = song.lines[li]; var b = clone.lines[li];
                HashSet<string> own; if (!lineNames.TryGetValue(li, out own)) own = new HashSet<string>();
                if (a.text != b.text || a.start != b.start || a.end != b.end || a.customFont != b.customFont || a.windowsFont != b.windowsFont || a.useWindowsFont != b.useWindowsFont || a.font != b.font)
                { plan.Errors.Add("整合性エラー: " + LineLabel(li, a) + " の歌詞・時刻・フォントが変わります。"); continue; }
                var lineChanged = ChangedStyleFields(song.LineStyle(a), clone.LineStyle(b));
                if (a.customStyle ? a.spacing != b.spacing : song.spacing != clone.spacing) lineChanged.Add("spacing");
                if (a.customStyle ? a.stagger != b.stagger : song.stagger != clone.stagger) lineChanged.Add("stagger");
                if (a.customStyle ? a.staggerOrder != b.staggerOrder : song.staggerOrder != clone.staggerOrder) lineChanged.Add("staggerOrder");
                foreach (string name in lineChanged)
                    if (!common.Contains(name) && !own.Contains(name)) plan.Errors.Add("整合性エラー: " + LineLabel(li, a) + " の指定外の項目「" + name + "」が変わります。");
                if (a.characters.Count != b.characters.Count) { plan.Errors.Add("整合性エラー: " + LineLabel(li, a) + " の文字数が変わります。"); continue; }
                for (int ci = 0; ci < a.characters.Count; ci++)
                {
                    HashSet<string> chr; if (!charNames.TryGetValue((long)li * 100000 + ci, out chr)) chr = new HashSet<string>();
                    foreach (string name in ChangedStyleFields(CharStyle(song, a, ci), CharStyle(clone, b, ci)))
                        if (!common.Contains(name) && !own.Contains(name) && !chr.Contains(name))
                            plan.Errors.Add("整合性エラー: " + LineLabel(li, a) + " 文字 index " + ci + " の指定外の項目「" + name + "」が変わります。");
                }
            }
        }

        // Mirrors the start/end checks in LyricTimelineBuilder.Build so a bad value is rejected now, not at generation time.
        // Only lines that were valid before and become invalid are reported (already-broken lines are not this file's fault).
        static bool TimingInvalid(LyricSong song, LyricLine line)
        {
            if (!InSync(line) || line.text.Length == 0) return false;
            float enter = song.LineStyle(line).enter;
            float stagger = line.customStyle ? line.stagger : song.stagger;
            float gap = Mathf.Min(stagger, Mathf.Max(0, line.end - line.start - enter) / Mathf.Max(1, line.text.Length - 1));
            int order = line.customStyle ? line.staggerOrder : song.staggerOrder;
            for (int ci = 0; ci < line.text.Length; ci++)
            {
                if (char.IsWhiteSpace(line.text[ci])) continue;
                var s = CharStyle(song, line, ci);
                float start = line.start + LyricMotion.StaggerSlot(ci, line.text.Length, order) * gap + s.delay, end = line.end + s.endOffset;
                if (start < 0 || end <= start) return true;
            }
            return false;
        }

        // Motion Engine 2.0: comfort warnings for the lines this document writes (never an error: the values are inside the schema ranges).
        static void MotionCheck(LyricSong clone, DirectionDoc doc, DirectionPlan plan)
        {
            foreach (var dl in doc.Lines)
            {
                var line = clone.lines[dl.Index]; var s = clone.LineStyle(line);
                bool wrote = dl.Ops.Any(o => o.Field.Name == "entrance" || o.Field.Name == "entryOffset" || o.Field.Name == "enter" || o.Field.Name == "enterEase" || o.Field.Name.StartsWith("pulse", StringComparison.Ordinal) || o.Field.Name == "exitStagger");
                if (!wrote) continue;
                string label = LineLabel(dl.Index, line);
                if (s.entrance == LyricMotion.EntranceFly)
                {
                    float distance = s.entryOffset.magnitude, speed = distance / Mathf.Max(.01f, s.enter);
                    if (distance < .05f) plan.Warnings.Add(label + ": flyIn の entryOffset がほぼ0です。その場でフェードして現れます。");
                    else if (speed > LyricDirectionSchema.ComfortEntrySpeed)
                        plan.Warnings.Add(label + ": 登場が速すぎます（" + distance.ToString("0.#", CultureInfo.InvariantCulture) + "m を " + s.enter.ToString("0.##", CultureInfo.InvariantCulture) + "秒 = 約" + speed.ToString("0", CultureInfo.InvariantCulture) + "m/秒）。VRでは " + LyricDirectionSchema.ComfortEntrySpeed + "m/秒以下が目安です。enter を長くするか距離を短くしてください。");
                }
                else if (dl.Ops.Any(o => o.Field.Name == "entryOffset" || o.Field.Name == "entrySpin" || o.Field.Name == "entryScale"))
                    plan.Warnings.Add(label + ": entryOffset / entrySpin / entryScale は entrance が flyIn のときだけ使われます。");
                if (s.pulseTime > 0 && s.pulseTime < .15f && s.pulseScale != 1) plan.Warnings.Add(label + ": pulseTime が短すぎます（" + s.pulseTime.ToString("0.##", CultureInfo.InvariantCulture) + "秒）。点滅のように見えるため 0.2 秒以上にしてください。");
                if (s.pulseTime > 0 && s.pulseAt + .01f < s.enter) plan.Warnings.Add(label + ": pulseAt が登場時間（enter）より前です。強調は登場が終わってから始まります。");
                float hold = line.end + s.endOffset - (line.start + s.delay) - s.enter;
                if ((s.enterEase == 5 || s.enterEase == 6) && hold < .4f) plan.Warnings.Add(label + ": overshoot / bounce の後に読む時間がほとんどありません（保持 " + hold.ToString("0.##", CultureInfo.InvariantCulture) + "秒）。");
            }
        }

        static void TimingCheck(LyricSong song, LyricSong clone, DirectionPlan plan)
        {
            for (int li = 0; li < clone.lines.Count; li++)
                if (TimingInvalid(clone, clone.lines[li]) && !TimingInvalid(song, song.lines[li]))
                    plan.Errors.Add(LineLabel(li, song.lines[li]) + ": 適用後に文字の表示開始が0未満、または終了が開始以前になります（delay/endOffset/stagger/enterを確認）。");
        }
    }
}
