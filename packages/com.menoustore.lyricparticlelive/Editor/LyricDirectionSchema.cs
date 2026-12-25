using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace LyricParticleLive
{
    public enum DirectionFieldKind { Float, Vec2, Vec3, Bool, Color, Enum }

    // One whitelisted, typed field. Name matches the public field on CharacterStyle (or LyricSong/LyricLine for layout fields).
    public sealed class DirectionField
    {
        public string Name;
        public DirectionFieldKind Kind;
        public float Min, Max;
        public string[] Ids;
        public bool Layout;      // spacing/stagger: stored on LyricSong/LyricLine, not CharacterStyle
        public bool InCommon;    // may be set at the song-wide level (mirrors LyricSong.DefaultStyle + layout)
        public bool InCharacter; // may be set per character
    }

    public sealed class DirectionOp
    {
        public DirectionField Field;
        public float[] Numbers;  // Float:1, Vec2:2, Vec3:3, Color:4
        public bool Bool;
        public int EnumIndex;
    }

    public sealed class DirectionChar { public int Index; public string Char; public List<DirectionOp> Ops = new List<DirectionOp>(); }
    public sealed class DirectionLine
    {
        public int Index; public string Text;
        public List<DirectionOp> Ops = new List<DirectionOp>();
        public List<DirectionChar> Chars = new List<DirectionChar>();
    }
    public sealed class DirectionDoc
    {
        public string Notes;
        public int InfoLineCount = -1;
        public List<DirectionOp> Common = new List<DirectionOp>();
        public List<DirectionLine> Lines = new List<DirectionLine>();
    }
    public sealed class DirectionParseResult
    {
        public DirectionDoc Doc;
        public readonly List<string> Errors = new List<string>();
        public bool Ok { get { return Errors.Count == 0 && Doc != null; } }
    }

    public static class LyricDirectionSchema
    {
        public const string SchemaId = "lyricparticlelive.direction/1";

        // Stable IDs. The order MUST equal CharacterStyle.EntranceNames / ExitNames and the path popup order (append only).
        public static readonly string[] EntranceIds = {
            "riseFromBelow","flowFromLeft","rotateIn","fadeIn","zoomFromDepth","dropFromAbove","flowFromRight",
            "bounceIn","assemble3D","stretchVertical","stretchHorizontal","unwarp","rotate3D","neonOn","flyIn" };
        public static readonly string[] ExitIds = {
            "scatter","fadeOut","shrink","riseAway","fall","spinShrink","recedeDepth","flowRight","flowLeft","directional" };
        public static readonly string[] PathIds = { "line","bezier","circle","spiral","helix" };
        public static readonly string[] StaggerOrderIds = { "forward","reverse","fromCenter","fromEdges" };
        // Motion Engine 2.0 (order = LyricMotion.EnterEaseNames / ExitEaseNames)
        public static readonly string[] EnterEaseIds = { "auto","easeIn","easeOut","easeInOut","linear","overshoot","bounce" };
        public static readonly string[] ExitEaseIds = { "auto","easeIn","easeOut","easeInOut" };
        // Comfort limits of the fly-in (VR): the planner warns above these, the ranges below are the hard limits.
        public const float MaxEntryOffset = 12, ComfortEntrySpeed = 15;

        static DirectionField F(string name, float min, float max, bool common = false, bool character = true)
        { return new DirectionField { Name = name, Kind = DirectionFieldKind.Float, Min = min, Max = max, InCommon = common, InCharacter = character }; }
        static DirectionField V(string name, DirectionFieldKind kind, float min, float max, bool common = false)
        { return new DirectionField { Name = name, Kind = kind, Min = min, Max = max, InCommon = common, InCharacter = true }; }
        static DirectionField B(string name, bool common = false)
        { return new DirectionField { Name = name, Kind = DirectionFieldKind.Bool, InCommon = common, InCharacter = true }; }
        static DirectionField C(string name, bool common = false)
        { return new DirectionField { Name = name, Kind = DirectionFieldKind.Color, Min = 0, Max = 1, InCommon = common, InCharacter = true }; }
        static DirectionField E(string name, string[] ids, bool common = false)
        { return new DirectionField { Name = name, Kind = DirectionFieldKind.Enum, Ids = ids, InCommon = common, InCharacter = true }; }

        // Every CharacterStyle field, in a stable export order.
        public static readonly DirectionField[] StyleFields = {
            F("height", .001f, 10, true), V("proportions", DirectionFieldKind.Vec2, .01f, 100),
            C("color", true), F("brightness", 0, 100, true),
            V("offset", DirectionFieldKind.Vec3, -100, 100), V("rotation", DirectionFieldKind.Vec3, -3600, 3600),
            E("entrance", EntranceIds, true), E("exit", ExitIds, true),
            B("assembleOnEnter", true), B("scatterWithExit", true), V("exitDirection", DirectionFieldKind.Vec3, -100, 100, true),
            F("enter", .01f, 60, true), F("delay", -60, 600), F("endOffset", -60, 600),
            V("move", DirectionFieldKind.Vec3, -100, 100), F("drift", 0, 10, true),
            F("scatterTime", .01f, 60, true), F("scatterDistance", 0, 100, true),
            E("path", PathIds), V("curveA", DirectionFieldKind.Vec3, -100, 100), V("curveB", DirectionFieldKind.Vec3, -100, 100),
            F("radius", 0, 100), F("turns", -100, 100), F("pathStrength", 0, 5), V("pathRotation", DirectionFieldKind.Vec3, -3600, 3600), F("entryDistance", 0, 100),
            F("jitter", 0, 10), F("frequency", .1f, 15), F("glitch", 0, 1), F("warp", 0, 1),
            B("background"), C("backgroundColor"),
            // Motion Engine 2.0 (GPU lyric output). Line / character values only: the song has no common value for them.
            V("entryOffset", DirectionFieldKind.Vec3, -MaxEntryOffset, MaxEntryOffset), V("entrySpin", DirectionFieldKind.Vec3, -360, 360), F("entryScale", .05f, 4),
            E("enterEase", EnterEaseIds), E("exitEase", ExitEaseIds),
            F("pulseAt", 0, 60), F("pulseTime", 0, 3), F("pulseScale", .5f, 2),
            F("exitStagger", 0, 1, false, false)
        };

        // Line/song-wide spacing. Not allowed per character.
        public static readonly DirectionField[] LayoutFields = {
            new DirectionField { Name = "spacing", Kind = DirectionFieldKind.Float, Min = -1, Max = 10, Layout = true, InCommon = true },
            new DirectionField { Name = "stagger", Kind = DirectionFieldKind.Float, Min = 0, Max = 10, Layout = true, InCommon = true },
            new DirectionField { Name = "staggerOrder", Kind = DirectionFieldKind.Enum, Ids = StaggerOrderIds, Layout = true, InCommon = true }
        };

        public static IEnumerable<DirectionField> AllFields { get { return StyleFields.Concat(LayoutFields); } }

        const int MaxErrors = 40, MaxLines = 5000, MaxChars = 2000, MaxNotes = 2000;

        sealed class Ctx { public DirectionParseResult r; public int hidden;
            public void Err(string path, string msg) { if (r.Errors.Count < MaxErrors) r.Errors.Add(path + ": " + msg); else hidden++; } }

        public static DirectionParseResult Parse(string json)
        {
            var result = new DirectionParseResult();
            object root;
            try { root = LyricJsonReader.Parse(json); }
            catch (LyricJsonException ex) { result.Errors.Add("JSON構文エラー: " + ex.Message); return result; }
            var c = new Ctx { r = result };
            var doc = new DirectionDoc();
            var top = root as JsonObject;
            if (top == null) { result.Errors.Add("ルートはJSONオブジェクトにしてください。"); return result; }

            string schema = null;
            if (!top.Contains("schema")) c.Err("schema", "必須です（\"" + SchemaId + "\"）");
            else if ((schema = top["schema"] as string) == null) c.Err("schema", "文字列にしてください");
            else if (schema != SchemaId)
                c.Err("schema", schema.StartsWith("lyricparticlelive.direction/", StringComparison.Ordinal)
                    ? "未対応のバージョンです: " + schema + "（対応: " + SchemaId + "）"
                    : "スキーマIDが違います: " + schema + "（必要: " + SchemaId + "）");

            foreach (string key in top.Keys)
            {
                if (key == "schema") continue;
                object v = top[key];
                if (key == "notes")
                {
                    var s = v as string;
                    if (s == null) c.Err("notes", "文字列にしてください");
                    else if (s.Length > MaxNotes) c.Err("notes", MaxNotes + "文字以内にしてください");
                    else doc.Notes = s;
                }
                else if (key == "info") ParseInfo(c, doc, v);
                else if (key == "common") { var o = v as JsonObject; if (o == null) c.Err("common", "オブジェクトにしてください"); else ParseStyle(c, "common", o, Scope.Common, doc.Common); }
                else if (key == "lines") ParseLines(c, doc, v);
                else c.Err(key, "未知の項目です（schema/notes/info/common/lines のみ対応）");
            }

            if (c.hidden > 0) result.Errors.Add("ほか " + c.hidden + " 件のエラーを省略しました。");
            if (result.Errors.Count == 0) result.Doc = doc;
            return result;
        }

        enum Scope { Common, Line, Character }

        static bool Number(object v, out double d)
        {
            d = 0;
            if (!(v is double)) return false;
            d = (double)v; return !double.IsNaN(d) && !double.IsInfinity(d);
        }

        static void ParseInfo(Ctx c, DirectionDoc doc, object v)
        {
            var o = v as JsonObject;
            if (o == null) { c.Err("info", "オブジェクトにしてください"); return; }
            foreach (string key in o.Keys)
            {
                double d;
                if (key != "bpm" && key != "lineCount" && key != "duration") { c.Err("info." + key, "未知の項目です（参考情報: bpm/lineCount/duration）"); continue; }
                if (!Number(o[key], out d)) { c.Err("info." + key, "数値にしてください"); continue; }
                if (key == "lineCount" && d >= 0 && d <= MaxLines && Math.Floor(d) == d) doc.InfoLineCount = (int)d;
            }
        }

        static bool Index(Ctx c, string path, JsonObject o, string key, int max, out int index)
        {
            index = 0; double d;
            if (!o.Contains(key)) { c.Err(path + "." + key, "必須です"); return false; }
            if (!Number(o[key], out d) || Math.Floor(d) != d) { c.Err(path + "." + key, "整数にしてください"); return false; }
            if (d < 0 || d > max) { c.Err(path + "." + key, "範囲外です（0〜" + max + "）"); return false; }
            index = (int)d; return true;
        }

        static void ParseLines(Ctx c, DirectionDoc doc, object v)
        {
            var list = v as List<object>;
            if (list == null) { c.Err("lines", "配列にしてください"); return; }
            if (list.Count > MaxLines) { c.Err("lines", "行数が多すぎます（上限 " + MaxLines + "）"); return; }
            var seen = new HashSet<int>();
            for (int n = 0; n < list.Count; n++)
            {
                string path = "lines[" + n + "]";
                var o = list[n] as JsonObject;
                if (o == null) { c.Err(path, "オブジェクトにしてください"); continue; }
                var line = new DirectionLine();
                bool ok = Index(c, path, o, "index", MaxLines, out line.Index);
                if (ok && !seen.Add(line.Index)) { c.Err(path + ".index", "行 index " + line.Index + " が重複しています"); ok = false; }
                if (!o.Contains("text")) c.Err(path + ".text", "必須です（元の歌詞と照合します）");
                else if ((line.Text = o["text"] as string) == null) c.Err(path + ".text", "文字列にしてください");
                foreach (string key in o.Keys)
                {
                    double d;
                    if (key == "index" || key == "text") continue;
                    if (key == "start" || key == "end") { if (!Number(o[key], out d)) c.Err(path + "." + key, "数値にしてください"); }
                    else if (key == "style") { var s = o[key] as JsonObject; if (s == null) c.Err(path + ".style", "オブジェクトにしてください"); else ParseStyle(c, path + ".style", s, Scope.Line, line.Ops); }
                    else if (key == "characters") ParseChars(c, path, line, o[key]);
                    else c.Err(path + "." + key, "未知の項目です（index/text/start/end/style/characters のみ対応）");
                }
                if (ok) doc.Lines.Add(line);
            }
        }

        static void ParseChars(Ctx c, string linePath, DirectionLine line, object v)
        {
            var list = v as List<object>;
            if (list == null) { c.Err(linePath + ".characters", "配列にしてください"); return; }
            if (list.Count > MaxChars) { c.Err(linePath + ".characters", "文字数が多すぎます"); return; }
            var seen = new HashSet<int>();
            for (int n = 0; n < list.Count; n++)
            {
                string path = linePath + ".characters[" + n + "]";
                var o = list[n] as JsonObject;
                if (o == null) { c.Err(path, "オブジェクトにしてください"); continue; }
                var ch = new DirectionChar();
                bool ok = Index(c, path, o, "index", MaxChars, out ch.Index);
                if (ok && !seen.Add(ch.Index)) { c.Err(path + ".index", "文字 index " + ch.Index + " が重複しています"); ok = false; }
                if (!o.Contains("char")) c.Err(path + ".char", "必須です（元の文字と照合します）");
                else if ((ch.Char = o["char"] as string) == null || ch.Char.Length == 0) c.Err(path + ".char", "1文字の文字列にしてください");
                foreach (string key in o.Keys)
                {
                    if (key == "index" || key == "char") continue;
                    if (key == "style") { var s = o[key] as JsonObject; if (s == null) c.Err(path + ".style", "オブジェクトにしてください"); else ParseStyle(c, path + ".style", s, Scope.Character, ch.Ops); }
                    else c.Err(path + "." + key, "未知の項目です（index/char/style のみ対応）");
                }
                if (ok) line.Chars.Add(ch);
            }
        }

        static void ParseStyle(Ctx c, string path, JsonObject o, Scope scope, List<DirectionOp> ops)
        {
            foreach (string key in o.Keys)
            {
                var field = AllFields.FirstOrDefault(f => f.Name == key);
                string where = path + "." + key;
                if (field == null) { c.Err(where, "未知の項目です"); continue; }
                if (scope == Scope.Common && !field.InCommon) { c.Err(where, "共通設定では指定できません（行または文字で指定してください）"); continue; }
                if (scope == Scope.Character && !field.InCharacter) { c.Err(where, "文字単位では指定できません（行で指定してください）"); continue; }
                var op = ParseValue(c, where, field, o[key]);
                if (op != null) ops.Add(op);
            }
        }

        static bool InRange(Ctx c, string path, double d, DirectionField f)
        {
            if (d < f.Min || d > f.Max) { c.Err(path, "範囲外です: " + d.ToString("0.######", CultureInfo.InvariantCulture) + "（" + f.Min.ToString(CultureInfo.InvariantCulture) + "〜" + f.Max.ToString(CultureInfo.InvariantCulture) + "）"); return false; }
            return true;
        }

        static DirectionOp ParseValue(Ctx c, string path, DirectionField f, object v)
        {
            var op = new DirectionOp { Field = f };
            double d;
            switch (f.Kind)
            {
                case DirectionFieldKind.Float:
                    if (!Number(v, out d)) { c.Err(path, "数値にしてください"); return null; }
                    if (!InRange(c, path, d, f)) return null;
                    op.Numbers = new[] { (float)d }; return op;
                case DirectionFieldKind.Vec2:
                case DirectionFieldKind.Vec3:
                {
                    int n = f.Kind == DirectionFieldKind.Vec2 ? 2 : 3;
                    var list = v as List<object>;
                    if (list == null || list.Count != n) { c.Err(path, n + "個の数値の配列にしてください（例: [" + string.Join(", ", Enumerable.Repeat("0", n).ToArray()) + "]）"); return null; }
                    op.Numbers = new float[n];
                    for (int k = 0; k < n; k++)
                    {
                        if (!Number(list[k], out d)) { c.Err(path + "[" + k + "]", "数値にしてください"); return null; }
                        if (!InRange(c, path + "[" + k + "]", d, f)) return null;
                        op.Numbers[k] = (float)d;
                    }
                    return op;
                }
                case DirectionFieldKind.Bool:
                    if (!(v is bool)) { c.Err(path, "true/false にしてください"); return null; }
                    op.Bool = (bool)v; return op;
                case DirectionFieldKind.Color:
                    return ParseColor(c, path, f, v, op);
                case DirectionFieldKind.Enum:
                {
                    var id = v as string;
                    if (id == null) { c.Err(path, "文字列のIDにしてください（数値は不可）。使用可能: " + string.Join(", ", f.Ids)); return null; }
                    int index = Array.IndexOf(f.Ids, id);
                    if (index < 0) { c.Err(path, "未知のID「" + id + "」。使用可能: " + string.Join(", ", f.Ids)); return null; }
                    op.EnumIndex = index; return op;
                }
            }
            return null;
        }

        static DirectionOp ParseColor(Ctx c, string path, DirectionField f, object v, DirectionOp op)
        {
            var text = v as string;
            if (text != null)
            {
                string hex = text.StartsWith("#", StringComparison.Ordinal) ? text.Substring(1) : null;
                if (hex == null || (hex.Length != 6 && hex.Length != 8) || !hex.All(Uri.IsHexDigit))
                { c.Err(path, "色は \"#RRGGBB\" / \"#RRGGBBAA\" または [r,g,b,a]（0〜1）で指定してください"); return null; }
                op.Numbers = new float[4];
                for (int k = 0; k < 4; k++)
                    op.Numbers[k] = k * 2 < hex.Length ? int.Parse(hex.Substring(k * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255f : 1f;
                return op;
            }
            var list = v as List<object>;
            if (list == null || (list.Count != 3 && list.Count != 4)) { c.Err(path, "色は \"#RRGGBB\" / \"#RRGGBBAA\" または [r,g,b,a]（0〜1）で指定してください"); return null; }
            op.Numbers = new float[] { 0, 0, 0, 1 };
            for (int k = 0; k < list.Count; k++)
            {
                double d;
                if (!Number(list[k], out d)) { c.Err(path + "[" + k + "]", "数値にしてください"); return null; }
                if (!InRange(c, path + "[" + k + "]", d, f)) return null;
                op.Numbers[k] = (float)d;
            }
            return op;
        }
    }
}
