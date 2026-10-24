using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace LyricParticleLive
{
    // Strict, data-only JSON reader/writer for the direction file. Nothing here evaluates or executes content.
    public sealed class LyricJsonException : Exception
    {
        public LyricJsonException(string message) : base(message) { }
    }

    // Insertion-ordered object. Duplicate keys are rejected so a later key can never silently override an earlier one.
    public sealed class JsonObject
    {
        readonly List<string> keys = new List<string>();
        readonly Dictionary<string, object> map = new Dictionary<string, object>();
        public IList<string> Keys { get { return keys; } }
        public int Count { get { return keys.Count; } }
        public bool Contains(string key) { return map.ContainsKey(key); }
        public object this[string key] { get { return map[key]; } }
        public void Add(string key, object value)
        {
            if (map.ContainsKey(key)) throw new ArgumentException("duplicate key: " + key);
            keys.Add(key); map.Add(key, value);
        }
    }

    // Values: JsonObject, List<object>, string, double, bool, null.
    public static class LyricJsonReader
    {
        public const int MaxLength = 2 * 1024 * 1024;
        const int MaxDepth = 24;

        public static object Parse(string text)
        {
            if (text == null) throw new LyricJsonException("JSONが空です。");
            if (text.Length > MaxLength) throw new LyricJsonException("JSONが大きすぎます（上限 2MB）。");
            var reader = new Reader { s = text, i = text.Length > 0 && text[0] == '﻿' ? 1 : 0 };
            reader.SkipSpace();
            if (reader.i >= text.Length) throw new LyricJsonException("JSONが空です。");
            object value = reader.Value(0);
            reader.SkipSpace();
            if (reader.i < text.Length) throw reader.Error("JSONの末尾に余分な文字があります");
            return value;
        }

        sealed class Reader
        {
            public string s;
            public int i;

            public LyricJsonException Error(string message)
            {
                int line = 1, col = 1;
                for (int k = 0; k < i && k < s.Length; k++) { if (s[k] == '\n') { line++; col = 1; } else col++; }
                return new LyricJsonException(message + "（" + line + "行目 " + col + "文字目）");
            }

            public void SkipSpace()
            {
                while (i < s.Length && (s[i] == ' ' || s[i] == '\t' || s[i] == '\n' || s[i] == '\r')) i++;
            }

            public object Value(int depth)
            {
                if (depth > MaxDepth) throw Error("入れ子が深すぎます");
                SkipSpace();
                if (i >= s.Length) throw Error("JSONが途中で終わっています");
                char c = s[i];
                if (c == '{') return Obj(depth);
                if (c == '[') return Arr(depth);
                if (c == '"') return Str();
                if (c == '-' || (c >= '0' && c <= '9')) return Num();
                if (Literal("true")) return true;
                if (Literal("false")) return false;
                if (Literal("null")) return null;
                throw Error("認識できない文字です「" + c + "」");
            }

            bool Literal(string word)
            {
                if (string.CompareOrdinal(s, i, word, 0, word.Length) != 0) return false;
                i += word.Length; return true;
            }

            JsonObject Obj(int depth)
            {
                var result = new JsonObject();
                i++; SkipSpace();
                if (i < s.Length && s[i] == '}') { i++; return result; }
                while (true)
                {
                    SkipSpace();
                    if (i >= s.Length || s[i] != '"') throw Error("オブジェクトのキーは文字列にしてください");
                    string key = Str();
                    SkipSpace();
                    if (i >= s.Length || s[i] != ':') throw Error("「:」がありません");
                    i++;
                    object value = Value(depth + 1);
                    if (result.Contains(key)) throw Error("キー「" + key + "」が重複しています");
                    result.Add(key, value);
                    SkipSpace();
                    if (i >= s.Length) throw Error("JSONが途中で終わっています");
                    if (s[i] == ',') { i++; continue; }
                    if (s[i] == '}') { i++; return result; }
                    throw Error("「,」または「}」が必要です");
                }
            }

            List<object> Arr(int depth)
            {
                var result = new List<object>();
                i++; SkipSpace();
                if (i < s.Length && s[i] == ']') { i++; return result; }
                while (true)
                {
                    result.Add(Value(depth + 1));
                    SkipSpace();
                    if (i >= s.Length) throw Error("JSONが途中で終わっています");
                    if (s[i] == ',') { i++; continue; }
                    if (s[i] == ']') { i++; return result; }
                    throw Error("「,」または「]」が必要です");
                }
            }

            string Str()
            {
                i++;
                var sb = new StringBuilder();
                while (true)
                {
                    if (i >= s.Length) throw Error("文字列が閉じられていません");
                    char c = s[i++];
                    if (c == '"') return sb.ToString();
                    if (c < ' ') { i--; throw Error("文字列に制御文字を含められません"); }
                    if (c != '\\') { sb.Append(c); continue; }
                    if (i >= s.Length) throw Error("文字列が閉じられていません");
                    char e = s[i++];
                    switch (e)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (i + 4 > s.Length) throw Error("\\u の後に4桁の16進数が必要です");
                            int code = 0;
                            for (int k = 0; k < 4; k++)
                            {
                                int d = HexValue(s[i + k]);
                                if (d < 0) throw Error("\\u の後に4桁の16進数が必要です");
                                code = code * 16 + d;
                            }
                            i += 4; sb.Append((char)code); break;
                        default: i--; throw Error("不正なエスケープです「\\" + e + "」");
                    }
                }
            }

            static int HexValue(char c)
            {
                if (c >= '0' && c <= '9') return c - '0';
                if (c >= 'a' && c <= 'f') return c - 'a' + 10;
                if (c >= 'A' && c <= 'F') return c - 'A' + 10;
                return -1;
            }

            double Num()
            {
                int start = i;
                if (s[i] == '-') i++;
                if (i >= s.Length) throw Error("数値が不完全です");
                if (s[i] == '0') i++;
                else if (s[i] >= '1' && s[i] <= '9') { while (i < s.Length && s[i] >= '0' && s[i] <= '9') i++; }
                else throw Error("数値が不正です");
                if (i < s.Length && s[i] == '.')
                {
                    i++; int digits = i;
                    while (i < s.Length && s[i] >= '0' && s[i] <= '9') i++;
                    if (i == digits) throw Error("小数点の後に数字が必要です");
                }
                if (i < s.Length && (s[i] == 'e' || s[i] == 'E'))
                {
                    i++;
                    if (i < s.Length && (s[i] == '+' || s[i] == '-')) i++;
                    int digits = i;
                    while (i < s.Length && s[i] >= '0' && s[i] <= '9') i++;
                    if (i == digits) throw Error("指数部に数字が必要です");
                }
                double value;
                if (!double.TryParse(s.Substring(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture, out value) ||
                    double.IsNaN(value) || double.IsInfinity(value))
                    throw Error("数値が範囲外です");
                return value;
            }
        }
    }

    public static class LyricJsonWriter
    {
        // Accepts JsonObject, List<object>, string, bool, int, float, double and null.
        public static string Write(object value)
        {
            var sb = new StringBuilder();
            Append(sb, value, 0);
            sb.Append('\n');
            return sb.ToString();
        }

        static bool IsScalar(object v) { return !(v is JsonObject) && !(v is List<object>); }

        static void Append(StringBuilder sb, object v, int level)
        {
            var obj = v as JsonObject;
            var list = v as List<object>;
            if (obj != null)
            {
                if (obj.Count == 0) { sb.Append("{}"); return; }
                sb.Append("{\n");
                for (int k = 0; k < obj.Keys.Count; k++)
                {
                    Indent(sb, level + 1);
                    String(sb, obj.Keys[k]); sb.Append(": ");
                    Append(sb, obj[obj.Keys[k]], level + 1);
                    sb.Append(k + 1 < obj.Keys.Count ? ",\n" : "\n");
                }
                Indent(sb, level); sb.Append('}');
            }
            else if (list != null)
            {
                bool flat = list.TrueForAll(IsScalar);
                if (list.Count == 0) { sb.Append("[]"); return; }
                if (flat)
                {
                    sb.Append('[');
                    for (int k = 0; k < list.Count; k++) { if (k > 0) sb.Append(", "); Append(sb, list[k], level); }
                    sb.Append(']'); return;
                }
                sb.Append("[\n");
                for (int k = 0; k < list.Count; k++)
                {
                    Indent(sb, level + 1);
                    Append(sb, list[k], level + 1);
                    sb.Append(k + 1 < list.Count ? ",\n" : "\n");
                }
                Indent(sb, level); sb.Append(']');
            }
            else if (v == null) sb.Append("null");
            else if (v is string) String(sb, (string)v);
            else if (v is bool) sb.Append((bool)v ? "true" : "false");
            else if (v is int) sb.Append(((int)v).ToString(CultureInfo.InvariantCulture));
            else if (v is float)
            {
                float f = (float)v;
                if (float.IsNaN(f) || float.IsInfinity(f)) throw new LyricJsonException("NaN/Infinityは書き出せません。");
                sb.Append(f.ToString("R", CultureInfo.InvariantCulture));
            }
            else if (v is double)
            {
                double d = (double)v;
                if (double.IsNaN(d) || double.IsInfinity(d)) throw new LyricJsonException("NaN/Infinityは書き出せません。");
                sb.Append(d.ToString("R", CultureInfo.InvariantCulture));
            }
            else throw new LyricJsonException("書き出せない型です: " + v.GetType().Name);
        }

        static void Indent(StringBuilder sb, int level) { sb.Append(' ', level * 2); }

        static void String(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < ' ') sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }
    }
}
