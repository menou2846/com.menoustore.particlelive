using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace LyricParticleLive
{
    // Music & Lyrics AI Director (Phase C1A), Unity-independent half 1/3: the music / lyric ANALYSIS document.
    // It is a separate, versioned schema ("lyricparticlelive.mood/1") that lives next to lyricparticlelive.direction/1 and never replaces it.
    // The document keeps what can be checked ("facts") apart from what the AI only guesses ("interpretation"); Unity never turns a guess into a fact.
    // Times are seconds on the shared performance axis (_SongTime). Bars and beats are NOT part of this schema on purpose.

    public sealed class MoodSource { public string Kind = "external-ai", Name, Note; }

    // Objective part. Duration / line count are cross-checked against the project. BPM is only kept when it comes with evidence, and is never applied.
    public sealed class MoodFacts
    {
        public bool HasDuration; public float Duration;
        public int LineCount = -1;
        public bool HasBpm; public float Bpm; public string BpmEvidence;
    }

    // Subjective part: the AI's reading of the song. Displayed, never applied by itself.
    public sealed class MoodInterpretation
    {
        public string Overall, Genre, Texture, Theme, Story;
        public bool HasIntensity; public float Intensity;
        public bool HasConfidence; public float Confidence;
        public List<string> Avoid = new List<string>(), Wishes = new List<string>();
    }

    public sealed class MoodParticles
    {
        public bool? Accent;                                   // null = decide from the section (kind / energy / calm)
        public List<int> Emphasize = new List<int>();          // indexes into LyricMoodSchema.StyleIds; empty = every layer
    }

    public sealed class MoodSection
    {
        public string Id, Kind, Label, Emotion, Reason, Motion; // Kind / Motion are schema ids or null
        public float Start, End, Energy;
        public bool? Calm;                                      // null = Energy < CalmEnergy
        public bool HasDepth; public float Depth;               // -1 (far) .. 1 (near)
        public float[] Color;                                   // r,g,b,a or null
        public MoodParticles Particles = new MoodParticles();
        // C1B (all optional, all AI interpretation): music mood vs lyric emotion, lyric intensity, and an explicit repeat group.
        public string MusicMood, LyricEmotion, Group;
        public bool HasLyricIntensity; public float LyricIntensity;
        public bool IsCalm { get { return Calm.HasValue ? Calm.Value : Energy < LyricMoodSchema.CalmEnergy; } }
    }

    public sealed class MoodKeyLine
    {
        public string Track, Text, Reason, Emphasis = "soft";
        public int Index;
        public List<string> Keywords = new List<string>();
    }

    public sealed class MoodLayerTuning
    {
        public int Style;                                       // index into LyricMoodSchema.StyleIds
        public float[] Color;                                   // r,g,b,a or null
        public bool HasBrightness, HasSize, HasLifetime, HasSpeed, HasCount;
        public float Brightness, Size, Lifetime, Speed; public int Count;
    }

    public sealed class MoodFusion
    {
        public string Budget;                                   // "full" | "balanced" | "light" | null (keep)
        public List<string> EnsureLooks = new List<string>();
        public List<MoodLayerTuning> Layers = new List<MoodLayerTuning>();
        public bool IsEmpty { get { return Budget == null && EnsureLooks.Count == 0 && Layers.Count == 0; } }
    }

    public sealed class MoodSuggestion { public string Effect, Note; public bool HasRange; public float Start, End; }

    public sealed class MoodDoc
    {
        public string Notes;
        public MoodSource Source = new MoodSource();
        public MoodFacts Facts = new MoodFacts();
        public MoodInterpretation Interpretation = new MoodInterpretation();
        public List<MoodSection> Sections = new List<MoodSection>();
        public List<MoodKeyLine> KeyLines = new List<MoodKeyLine>();
        public MoodFusion Fusion = new MoodFusion();
        public List<MoodSuggestion> Suggestions = new List<MoodSuggestion>();
    }

    public sealed class MoodParseResult
    {
        public MoodDoc Doc;
        public readonly List<string> Errors = new List<string>();
        public readonly List<string> Warnings = new List<string>();
        public bool Ok { get { return Errors.Count == 0 && Doc != null; } }
    }

    public static class LyricMoodSchema
    {
        public const string SchemaId = "lyricparticlelive.mood/1";
        public const float CalmEnergy = .3f, AccentEnergy = .7f;

        // Stable IDs (append only). Motion profiles are mapped onto lyricparticlelive.direction/1 fields by LyricMoodMotion.
        public static readonly string[] KindIds = { "intro", "verse", "preChorus", "chorus", "interlude", "bridge", "climax", "outro", "quiet" };
        public static readonly string[] MotionIds = { "none", "hush", "float", "tension", "bloom", "afterglow" };
        // Order = LyricParticleStyle (Dust, Sparks, Gather, Flash).
        public static readonly string[] StyleIds = { "dust", "sparks", "gather", "flash" };
        public static readonly string[] BudgetIds = { "full", "balanced", "light" };
        public static readonly string[] LookIds = { "appearDust", "scatterSparks", "rebuildGlow" };
        public static readonly string[] EmphasisIds = { "soft", "strong" };
        public static readonly string[] BpmEvidenceIds = { "audio-analysis", "metadata", "user" };
        // C1B: the music's colour vs. what the lyric says (both are the AI's reading, never facts).
        public static readonly string[] MusicMoodIds = { "bright", "calm", "dark", "tense", "neutral" };
        public static readonly string[] LyricEmotionIds = { "sad", "anxious", "angry", "hopeful", "joyful", "serene", "neutral" };
        public static readonly string[] SourceKindIds = { "external-ai", "manual" };

        // Ideas the tool does NOT implement. They are listed in the preview as suggestions and never applied.
        public static readonly string[] FutureEffectIds = { "magicCircle", "trail", "ripple" };
        // Screen-level effects (view takeover). Supported by nothing here; kept few on purpose.
        public static readonly string[] ScreenEffectIds = { "blackout", "mask", "screenSplit", "viewTakeover" };

        public const int MaxErrors = 40, MaxSections = 64, MaxKeyLines = 200, MaxSuggestions = 40, MaxList = 20, MaxText = 200, MaxLongText = 1500;
        public const float MaxTime = 86400f;

        sealed class Ctx
        {
            public MoodParseResult r; public int hidden;
            public void Err(string path, string msg) { if (r.Errors.Count < MaxErrors) r.Errors.Add(path + ": " + msg); else hidden++; }
            public void Warn(string path, string msg) { r.Warnings.Add(path + ": " + msg); }
        }

        public static MoodParseResult Parse(string json)
        {
            var result = new MoodParseResult();
            object root;
            try { root = LyricJsonReader.Parse(json); }
            catch (LyricJsonException ex) { result.Errors.Add("JSON構文エラー: " + ex.Message); return result; }
            var top = root as JsonObject;
            if (top == null) { result.Errors.Add("ルートはJSONオブジェクトにしてください。"); return result; }
            var c = new Ctx { r = result };
            var doc = new MoodDoc();

            string schema = null;
            if (!top.Contains("schema")) c.Err("schema", "必須です（\"" + SchemaId + "\"）");
            else if ((schema = top["schema"] as string) == null) c.Err("schema", "文字列にしてください");
            else if (schema != SchemaId)
                c.Err("schema", schema.StartsWith("lyricparticlelive.mood/", StringComparison.Ordinal)
                    ? "未対応のバージョンです: " + schema + "（対応: " + SchemaId + "）"
                    : schema.StartsWith("lyricparticlelive.direction/", StringComparison.Ordinal)
                        ? "これは演出JSON（direction）です。曲・歌詞の分析JSON（" + SchemaId + "）を貼り付けてください。"
                        : "スキーマIDが違います: " + schema + "（必要: " + SchemaId + "）");

            foreach (string key in top.Keys)
            {
                object v = top[key];
                switch (key)
                {
                    case "schema": break;
                    case "notes": doc.Notes = Text(c, "notes", v, MaxLongText); break;
                    case "source": ParseSource(c, doc, v); break;
                    case "facts": ParseFacts(c, doc, v); break;
                    case "interpretation": ParseInterpretation(c, doc, v); break;
                    case "sections": ParseSections(c, doc, v); break;
                    case "keyLines": ParseKeyLines(c, doc, v); break;
                    case "fusion": ParseFusion(c, doc, v); break;
                    case "suggestions": ParseSuggestions(c, doc, v); break;
                    default: c.Err(key, UnknownKeyHint(key, "schema/notes/source/facts/interpretation/sections/keyLines/fusion/suggestions")); break;
                }
            }
            if (doc.Sections.Count == 0 && !top.Contains("sections")) c.Err("sections", "必須です（時間帯ごとの演出方針）");
            if (doc.Sections.Count == 0 && top.Contains("sections") && result.Errors.Count == 0) c.Err("sections", "区間が1つもありません");
            CheckOverlap(c, doc);

            if (c.hidden > 0) result.Errors.Add("ほか " + c.hidden + " 件のエラーを省略しました。");
            if (result.Errors.Count == 0) result.Doc = doc;
            return result;
        }

        static string UnknownKeyHint(string key, string allowed)
        {
            string k = key.ToLowerInvariant();
            if (k == "bar" || k == "bars" || k == "beat" || k == "beats" || k == "measure" || k == "downbeat")
                return "小節・拍位置は未対応です（時刻は秒で指定してください）";
            return "未知の項目です（" + allowed + " のみ対応）";
        }

        // ---------- primitives ----------

        static bool Number(object v, out double d)
        {
            d = 0;
            if (!(v is double)) return false;
            d = (double)v; return !double.IsNaN(d) && !double.IsInfinity(d);
        }

        static string Text(Ctx c, string path, object v, int max)
        {
            var s = v as string;
            if (s == null) { c.Err(path, "文字列にしてください"); return null; }
            if (s.Length > max) { c.Err(path, max + "文字以内にしてください"); return null; }
            foreach (char ch in s) if (ch < ' ' && ch != '\n') { c.Err(path, "制御文字は使えません"); return null; }
            return s;
        }

        static bool Float(Ctx c, string path, object v, float min, float max, out float value)
        {
            value = 0; double d;
            if (!Number(v, out d)) { c.Err(path, "数値にしてください"); return false; }
            if (d < min || d > max) { c.Err(path, "範囲外です: " + d.ToString("0.######", CultureInfo.InvariantCulture) + "（" + min.ToString(CultureInfo.InvariantCulture) + "〜" + max.ToString(CultureInfo.InvariantCulture) + "）"); return false; }
            value = (float)d; return true;
        }

        static int IdIndex(Ctx c, string path, object v, string[] ids)
        {
            var id = v as string;
            if (id == null) { c.Err(path, "文字列のIDにしてください。使用可能: " + string.Join(", ", ids)); return -1; }
            int i = Array.IndexOf(ids, id);
            if (i < 0) c.Err(path, "未知のID「" + Clip(id) + "」。使用可能: " + string.Join(", ", ids));
            return i;
        }

        static string Clip(string s) { return s.Length > 24 ? s.Substring(0, 24) + "…" : s; }

        static List<string> StringList(Ctx c, string path, object v)
        {
            var list = v as List<object>;
            var result = new List<string>();
            if (list == null) { c.Err(path, "配列にしてください"); return result; }
            if (list.Count > MaxList) { c.Err(path, "項目が多すぎます（上限 " + MaxList + "）"); return result; }
            for (int i = 0; i < list.Count; i++)
            {
                var s = Text(c, path + "[" + i + "]", list[i], MaxText);
                if (s != null) result.Add(s);
            }
            return result;
        }

        static float[] Color(Ctx c, string path, object v)
        {
            var text = v as string;
            if (text != null)
            {
                string hex = text.StartsWith("#", StringComparison.Ordinal) ? text.Substring(1) : null;
                if (hex == null || (hex.Length != 6 && hex.Length != 8) || !hex.All(Uri.IsHexDigit)) { c.Err(path, "色は \"#RRGGBB\" / \"#RRGGBBAA\" または [r,g,b,a]（0〜1）で指定してください"); return null; }
                var rgba = new float[4];
                for (int k = 0; k < 4; k++)
                    rgba[k] = k * 2 < hex.Length ? int.Parse(hex.Substring(k * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255f : 1f;
                return rgba;
            }
            var list = v as List<object>;
            if (list == null || (list.Count != 3 && list.Count != 4)) { c.Err(path, "色は \"#RRGGBB\" / \"#RRGGBBAA\" または [r,g,b,a]（0〜1）で指定してください"); return null; }
            var o = new float[] { 0, 0, 0, 1 };
            for (int k = 0; k < list.Count; k++) if (!Float(c, path + "[" + k + "]", list[k], 0, 1, out o[k])) return null;
            return o;
        }

        // ---------- sections ----------

        static void ParseSource(Ctx c, MoodDoc doc, object v)
        {
            var o = v as JsonObject;
            if (o == null) { c.Err("source", "オブジェクトにしてください"); return; }
            foreach (string key in o.Keys)
            {
                string p = "source." + key;
                if (key == "kind") { int i = IdIndex(c, p, o[key], SourceKindIds); if (i >= 0) doc.Source.Kind = SourceKindIds[i]; }
                else if (key == "name") doc.Source.Name = Text(c, p, o[key], MaxText);
                else if (key == "note") doc.Source.Note = Text(c, p, o[key], MaxLongText);
                else c.Err(p, "未知の項目です（kind/name/note のみ対応）");
            }
        }

        static void ParseFacts(Ctx c, MoodDoc doc, object v)
        {
            var o = v as JsonObject;
            if (o == null) { c.Err("facts", "オブジェクトにしてください"); return; }
            foreach (string key in o.Keys)
            {
                string p = "facts." + key; float f; double d;
                if (key == "duration") { if (Float(c, p, o[key], 0, MaxTime, out f)) { doc.Facts.HasDuration = true; doc.Facts.Duration = f; } }
                else if (key == "lineCount") { if (Number(o[key], out d) && d >= 0 && d <= 100000 && Math.Floor(d) == d) doc.Facts.LineCount = (int)d; else c.Err(p, "0以上の整数にしてください"); }
                else if (key == "bpm") ParseBpm(c, doc, o[key]);
                else c.Err(p, UnknownKeyHint(key, "duration/lineCount/bpm"));
            }
        }

        // BPM is only trusted with evidence. Without it the value is dropped (warning); with it, it is shown and compared but never applied.
        static void ParseBpm(Ctx c, MoodDoc doc, object v)
        {
            var o = v as JsonObject;
            if (o == null)
            {
                double bare;
                if (Number(v, out bare)) c.Warn("facts.bpm", "根拠（evidence）が無いため、BPMは採用しません。{\"value\":..,\"evidence\":\"audio-analysis\"} の形式で指定してください。");
                else c.Err("facts.bpm", "オブジェクト {\"value\":数値,\"evidence\":ID} にしてください");
                return;
            }
            float value = 0; bool okValue = false; string evidence = null; bool bad = false;
            foreach (string key in o.Keys)
            {
                string p = "facts.bpm." + key;
                if (key == "value") { okValue = Float(c, p, o[key], 20, 400, out value); bad |= !okValue; }
                else if (key == "evidence")
                {
                    var s = o[key] as string;
                    if (s == null) { c.Err(p, "文字列のIDにしてください。使用可能: " + string.Join(", ", BpmEvidenceIds)); bad = true; }
                    else if (Array.IndexOf(BpmEvidenceIds, s) < 0) { c.Err(p, "未知の根拠ID「" + Clip(s) + "」。使用可能: " + string.Join(", ", BpmEvidenceIds)); bad = true; }
                    else evidence = s;
                }
                else { c.Err(p, "未知の項目です（value/evidence のみ対応）。小節・拍位置は未対応です"); bad = true; }
            }
            if (bad) return;
            if (!okValue) { c.Err("facts.bpm.value", "必須です"); return; }
            if (evidence == null) { c.Warn("facts.bpm", "根拠（evidence）が無いため、BPM " + value.ToString("0.###", CultureInfo.InvariantCulture) + " は採用しません。"); return; }
            doc.Facts.HasBpm = true; doc.Facts.Bpm = value; doc.Facts.BpmEvidence = evidence;
        }

        static void ParseInterpretation(Ctx c, MoodDoc doc, object v)
        {
            var o = v as JsonObject;
            if (o == null) { c.Err("interpretation", "オブジェクトにしてください"); return; }
            var it = doc.Interpretation;
            foreach (string key in o.Keys)
            {
                string p = "interpretation." + key; float f;
                switch (key)
                {
                    case "overallMood": it.Overall = Text(c, p, o[key], MaxText); break;
                    case "genre": it.Genre = Text(c, p, o[key], MaxText); break;
                    case "texture": it.Texture = Text(c, p, o[key], MaxText); break;
                    case "theme": it.Theme = Text(c, p, o[key], MaxText); break;
                    case "story": it.Story = Text(c, p, o[key], MaxLongText); break;
                    case "intensity": if (Float(c, p, o[key], 0, 1, out f)) { it.HasIntensity = true; it.Intensity = f; } break;
                    case "confidence": if (Float(c, p, o[key], 0, 1, out f)) { it.HasConfidence = true; it.Confidence = f; } break;
                    case "avoid": it.Avoid = StringList(c, p, o[key]); break;
                    case "wishes": it.Wishes = StringList(c, p, o[key]); break;
                    default: c.Err(p, UnknownKeyHint(key, "overallMood/genre/texture/theme/story/intensity/confidence/avoid/wishes")); break;
                }
            }
        }

        static void ParseSections(Ctx c, MoodDoc doc, object v)
        {
            var list = v as List<object>;
            if (list == null) { c.Err("sections", "配列にしてください"); return; }
            if (list.Count > MaxSections) { c.Err("sections", "区間が多すぎます（上限 " + MaxSections + "）"); return; }
            var ids = new HashSet<string>();
            for (int n = 0; n < list.Count; n++)
            {
                string path = "sections[" + n + "]";
                var o = list[n] as JsonObject;
                if (o == null) { c.Err(path, "オブジェクトにしてください"); continue; }
                var s = new MoodSection(); bool hasStart = false, hasEnd = false, hasEnergy = false, ok = true; int before = c.r.Errors.Count + c.hidden;
                foreach (string key in o.Keys)
                {
                    string p = path + "." + key; float f; int i;
                    switch (key)
                    {
                        case "id": s.Id = Text(c, p, o[key], 40); if (s.Id != null && !ids.Add(s.Id)) c.Err(p, "区間ID「" + s.Id + "」が重複しています"); break;
                        case "start": hasStart = Float(c, p, o[key], 0, MaxTime, out s.Start); break;
                        case "end": hasEnd = Float(c, p, o[key], 0, MaxTime, out s.End); break;
                        case "kind": i = IdIndex(c, p, o[key], KindIds); if (i >= 0) s.Kind = KindIds[i]; break;
                        case "label": s.Label = Text(c, p, o[key], MaxText); break;
                        case "emotion": s.Emotion = Text(c, p, o[key], MaxText); break;
                        case "reason": s.Reason = Text(c, p, o[key], MaxLongText); break;
                        case "energy": hasEnergy = Float(c, p, o[key], 0, 1, out s.Energy); break;
                        case "calm": if (o[key] is bool) s.Calm = (bool)o[key]; else c.Err(p, "true/false にしてください"); break;
                        case "motion": i = IdIndex(c, p, o[key], MotionIds); if (i >= 0) s.Motion = MotionIds[i]; break;
                        case "depth": if (Float(c, p, o[key], -1, 1, out f)) { s.HasDepth = true; s.Depth = f; } break;
                        case "color": s.Color = Color(c, p, o[key]); break;
                        case "particles": ParseParticles(c, p, o[key], s.Particles); break;
                        case "musicMood": i = IdIndex(c, p, o[key], MusicMoodIds); if (i >= 0) s.MusicMood = MusicMoodIds[i]; break;
                        case "lyricEmotion": i = IdIndex(c, p, o[key], LyricEmotionIds); if (i >= 0) s.LyricEmotion = LyricEmotionIds[i]; break;
                        case "lyricIntensity": if (Float(c, p, o[key], 0, 1, out f)) { s.HasLyricIntensity = true; s.LyricIntensity = f; } break;
                        case "group": s.Group = Text(c, p, o[key], 40); break;
                        default: c.Err(p, UnknownKeyHint(key, "id/start/end/kind/label/emotion/reason/energy/calm/motion/depth/color/particles/musicMood/lyricEmotion/lyricIntensity/group")); break;
                    }
                }
                if (!o.Contains("start")) c.Err(path + ".start", "必須です（秒）");
                if (!o.Contains("end")) c.Err(path + ".end", "必須です（秒）");
                if (!o.Contains("energy")) c.Err(path + ".energy", "必須です（0〜1）");
                if (hasStart && hasEnd && !(s.End > s.Start)) { c.Err(path + ".end", "end は start より後にしてください"); ok = false; }
                ok &= hasStart && hasEnd && hasEnergy && (c.r.Errors.Count + c.hidden) == before;
                if (ok) doc.Sections.Add(s);
            }
        }

        static void ParseParticles(Ctx c, string path, object v, MoodParticles p)
        {
            var o = v as JsonObject;
            if (o == null) { c.Err(path, "オブジェクトにしてください"); return; }
            foreach (string key in o.Keys)
            {
                string w = path + "." + key;
                if (key == "accent") { if (o[key] is bool) p.Accent = (bool)o[key]; else c.Err(w, "true/false にしてください"); }
                else if (key == "emphasize")
                {
                    var list = o[key] as List<object>;
                    if (list == null) { c.Err(w, "配列にしてください（使用可能: " + string.Join(", ", StyleIds) + "）"); continue; }
                    if (list.Count > StyleIds.Length) { c.Err(w, "項目が多すぎます"); continue; }
                    for (int i = 0; i < list.Count; i++)
                    {
                        int idx = IdIndex(c, w + "[" + i + "]", list[i], StyleIds);
                        if (idx >= 0 && !p.Emphasize.Contains(idx)) p.Emphasize.Add(idx);
                    }
                }
                else c.Err(w, "未知の項目です（accent/emphasize のみ対応）");
            }
        }

        static void CheckOverlap(Ctx c, MoodDoc doc)
        {
            var sorted = doc.Sections.OrderBy(s => s.Start).ThenBy(s => s.End).ToList();
            for (int i = 1; i < sorted.Count; i++)
                if (sorted[i].Start < sorted[i - 1].End)
                    c.Err("sections", "区間が重複しています: " + Range(sorted[i - 1]) + " と " + Range(sorted[i]));
        }

        static string Range(MoodSection s) { return s.Start.ToString("0.###", CultureInfo.InvariantCulture) + "〜" + s.End.ToString("0.###", CultureInfo.InvariantCulture) + "秒"; }

        // ---------- key lines ----------

        static void ParseKeyLines(Ctx c, MoodDoc doc, object v)
        {
            var list = v as List<object>;
            if (list == null) { c.Err("keyLines", "配列にしてください"); return; }
            if (list.Count > MaxKeyLines) { c.Err("keyLines", "重要行が多すぎます（上限 " + MaxKeyLines + "）"); return; }
            var seen = new HashSet<string>();
            for (int n = 0; n < list.Count; n++)
            {
                string path = "keyLines[" + n + "]";
                var o = list[n] as JsonObject;
                if (o == null) { c.Err(path, "オブジェクトにしてください"); continue; }
                var k = new MoodKeyLine(); bool hasIndex = false; int before = c.r.Errors.Count + c.hidden;
                foreach (string key in o.Keys)
                {
                    string p = path + "." + key; double d; int i;
                    switch (key)
                    {
                        case "track": k.Track = Text(c, p, o[key], 80); break;
                        case "index":
                            if (Number(o[key], out d) && Math.Floor(d) == d && d >= 0 && d <= 100000) { k.Index = (int)d; hasIndex = true; }
                            else c.Err(p, "0以上の整数にしてください");
                            break;
                        case "text": k.Text = Text(c, p, o[key], 2000); break;
                        case "reason": k.Reason = Text(c, p, o[key], MaxLongText); break;
                        case "keywords": k.Keywords = StringList(c, p, o[key]); break;
                        case "emphasis": i = IdIndex(c, p, o[key], EmphasisIds); if (i >= 0) k.Emphasis = EmphasisIds[i]; break;
                        default: c.Err(p, UnknownKeyHint(key, "track/index/text/keywords/reason/emphasis")); break;
                    }
                }
                if (!o.Contains("index")) c.Err(path + ".index", "必須です");
                if (!o.Contains("text")) c.Err(path + ".text", "必須です（元の歌詞と照合します）");
                if (hasIndex && !seen.Add((k.Track ?? "") + "|" + k.Index)) c.Err(path + ".index", "同じ行（index " + k.Index + "）が重複しています");
                if ((c.r.Errors.Count + c.hidden) == before) doc.KeyLines.Add(k);
            }
        }

        // ---------- fusion ----------

        static void ParseFusion(Ctx c, MoodDoc doc, object v)
        {
            var o = v as JsonObject;
            if (o == null) { c.Err("fusion", "オブジェクトにしてください"); return; }
            foreach (string key in o.Keys)
            {
                string p = "fusion." + key;
                if (key == "budget") { int i = IdIndex(c, p, o[key], BudgetIds); if (i >= 0) doc.Fusion.Budget = BudgetIds[i]; }
                else if (key == "ensureLooks")
                {
                    var list = o[key] as List<object>;
                    if (list == null) { c.Err(p, "配列にしてください"); continue; }
                    if (list.Count > LookIds.Length) { c.Err(p, "項目が多すぎます"); continue; }
                    for (int i = 0; i < list.Count; i++)
                    {
                        int idx = IdIndex(c, p + "[" + i + "]", list[i], LookIds);
                        if (idx >= 0 && !doc.Fusion.EnsureLooks.Contains(LookIds[idx])) doc.Fusion.EnsureLooks.Add(LookIds[idx]);
                    }
                }
                else if (key == "layers") ParseLayerTunings(c, doc, o[key]);
                else c.Err(p, "未知の項目です（budget/ensureLooks/layers のみ対応）");
            }
        }

        static void ParseLayerTunings(Ctx c, MoodDoc doc, object v)
        {
            var list = v as List<object>;
            if (list == null) { c.Err("fusion.layers", "配列にしてください"); return; }
            if (list.Count > StyleIds.Length) { c.Err("fusion.layers", "スタイルごとに1つ（最大 " + StyleIds.Length + "）にしてください"); return; }
            var seen = new HashSet<int>();
            for (int n = 0; n < list.Count; n++)
            {
                string path = "fusion.layers[" + n + "]";
                var o = list[n] as JsonObject;
                if (o == null) { c.Err(path, "オブジェクトにしてください"); continue; }
                var t = new MoodLayerTuning { Style = -1 }; int before = c.r.Errors.Count + c.hidden;
                foreach (string key in o.Keys)
                {
                    string p = path + "." + key; double d;
                    switch (key)
                    {
                        case "style": t.Style = IdIndex(c, p, o[key], StyleIds); break;
                        case "color": t.Color = Color(c, p, o[key]); break;
                        // Same ranges as LyricParticleFusionSettings.Validate().
                        case "brightness": t.HasBrightness = Float(c, p, o[key], 0, 8, out t.Brightness); break;
                        case "size": t.HasSize = Float(c, p, o[key], .001f, 2, out t.Size); break;
                        case "lifetime": t.HasLifetime = Float(c, p, o[key], .05f, 10, out t.Lifetime); break;
                        case "speed": t.HasSpeed = Float(c, p, o[key], 0, 20, out t.Speed); break;
                        case "count":
                            if (Number(o[key], out d) && Math.Floor(d) == d && d >= 0 && d <= 500) { t.HasCount = true; t.Count = (int)d; }
                            else c.Err(p, "0〜500の整数にしてください");
                            break;
                        default: c.Err(p, "未知の項目です（style/color/brightness/size/lifetime/speed/count のみ対応）"); break;
                    }
                }
                if (!o.Contains("style")) c.Err(path + ".style", "必須です。使用可能: " + string.Join(", ", StyleIds));
                else if (t.Style >= 0 && !seen.Add(t.Style)) c.Err(path + ".style", "同じスタイルが重複しています");
                if ((c.r.Errors.Count + c.hidden) == before) doc.Fusion.Layers.Add(t);
            }
        }

        // ---------- suggestions (never applied) ----------

        static void ParseSuggestions(Ctx c, MoodDoc doc, object v)
        {
            var list = v as List<object>;
            if (list == null) { c.Err("suggestions", "配列にしてください"); return; }
            if (list.Count > MaxSuggestions) { c.Err("suggestions", "提案が多すぎます（上限 " + MaxSuggestions + "）"); return; }
            for (int n = 0; n < list.Count; n++)
            {
                string path = "suggestions[" + n + "]";
                var o = list[n] as JsonObject;
                if (o == null) { c.Err(path, "オブジェクトにしてください"); continue; }
                var s = new MoodSuggestion(); bool hasStart = false, hasEnd = false; int before = c.r.Errors.Count + c.hidden;
                foreach (string key in o.Keys)
                {
                    string p = path + "." + key;
                    switch (key)
                    {
                        case "effect": s.Effect = Text(c, p, o[key], 60); break;
                        case "note": s.Note = Text(c, p, o[key], MaxLongText); break;
                        case "start": hasStart = Float(c, p, o[key], 0, MaxTime, out s.Start); break;
                        case "end": hasEnd = Float(c, p, o[key], 0, MaxTime, out s.End); break;
                        default: c.Err(p, "未知の項目です（effect/note/start/end のみ対応）"); break;
                    }
                }
                if (!o.Contains("effect")) c.Err(path + ".effect", "必須です");
                if (hasStart != hasEnd) c.Err(path, "start と end は両方指定してください");
                else if (hasStart) { if (!(s.End > s.Start)) c.Err(path + ".end", "end は start より後にしてください"); s.HasRange = true; }
                if ((c.r.Errors.Count + c.hidden) == before) doc.Suggestions.Add(s);
            }
        }
    }
}
