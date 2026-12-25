using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace LyricParticleLive
{
    // AI Director V2 (Phase 1), Unity-independent half 1/3: the integrated show document "lyricparticlelive.show/1".
    // One AI answer describes the whole show: the song-wide policy and only the places that need an individual value. Nothing is re-implemented here;
    // every section is converted into the settings the existing features already own:
    //   mood        -> lyricparticlelive.mood/1  (parsed by LyricMoodSchema, embedded unchanged)
    //   tracks[]    -> lyricparticlelive.direction/1 per track (parsed by LyricDirectionSchema, embedded unchanged)
    //   typography  -> LyricTypographySettings (D3A)          visual   -> LyricVisualSettings (D3B / D3B-3 HDR)
    //   particles   -> LyricParticleFusionSettings (Particle Fusion / Ink / Gather / accents)
    //   spatialFx   -> LyricSpatialFxSettings (D1 Ripple / Magic Circle)
    // mood/1 and direction/1 stay valid on their own and are never changed. Reading a show document writes nothing.
    // Ranges come from the same constants the existing Validate() methods use; LyricShowPlanner additionally runs those Validate() methods on the planned result.

    public enum ShowFieldKind { Float, Int, Bool, Vec3, Color, Enum }

    public sealed class ShowField
    {
        public string Name, Meaning;
        public ShowFieldKind Kind;
        public float Min, Max;
        public string[] Ids;
        public bool HasAlso; public float Also;      // one extra accepted value outside Min..Max (e.g. -1 = "follow the export option")
        public bool Alpha;                           // Color: [r,g,b,a] / #RRGGBBAA allowed (otherwise rgb)
    }

    public sealed class ShowOp
    {
        public ShowField Field;
        public float[] Numbers;                      // Float/Int:1, Vec3:3, Color:4
        public bool Bool;
        public int EnumIndex;
        public string Name { get { return Field.Name; } }
        public float Number { get { return Numbers[0]; } }
        public string Id { get { return Field.Ids[EnumIndex]; } }
    }

    public sealed class ShowOpSet : List<ShowOp>
    {
        public ShowOp Get(string name) { foreach (var o in this) if (o.Field.Name == name) return o; return null; }
        public bool Has(string name) { return Get(name) != null; }
    }

    // The tables. Names match the public fields of the settings classes they are applied to (LyricShowPlanner maps the few exceptions explicitly).
    public static class LyricShowFields
    {
        public const int MaxItems = 512, MaxChars = 64, MaxTracks = 16, MaxLayers = 16, MaxAccents = 256, MaxSpatial = LyricSpatialFxParams.MaxEvents;

        public static readonly string[] VisualStyleIds = { "normal", "glow", "outline", "outlineGlow" };   // order = LyricGlyphStyle
        public static readonly string[] DensityIds = { "standard5k", "high10k", "large30k", "huge50k" };   // order = LyricParticleHdrPresets.Density
        public static readonly string[] ColorModeIds = { "fixed", "followLyric" };   // order = LyricParticleColorMode
        public static readonly string[] BudgetIds = LyricMoodSchema.BudgetIds;
        public static readonly string[] LookIds = LyricMoodSchema.LookIds;

        static ShowField F(string n, float min, float max, string meaning) { return new ShowField { Name = n, Kind = ShowFieldKind.Float, Min = min, Max = max, Meaning = meaning }; }
        static ShowField FA(string n, float min, float max, float also, string meaning) { var f = F(n, min, max, meaning); f.HasAlso = true; f.Also = also; return f; }
        static ShowField I(string n, int min, int max, string meaning) { return new ShowField { Name = n, Kind = ShowFieldKind.Int, Min = min, Max = max, Meaning = meaning }; }
        static ShowField B(string n, string meaning) { return new ShowField { Name = n, Kind = ShowFieldKind.Bool, Meaning = meaning }; }
        static ShowField V(string n, float lim, string meaning) { return new ShowField { Name = n, Kind = ShowFieldKind.Vec3, Min = -lim, Max = lim, Meaning = meaning }; }
        static ShowField C(string n, bool alpha, string meaning) { return new ShowField { Name = n, Kind = ShowFieldKind.Color, Min = 0, Max = 1, Alpha = alpha, Meaning = meaning }; }
        static ShowField E(string n, string[] ids, string meaning) { return new ShowField { Name = n, Kind = ShowFieldKind.Enum, Ids = ids, Meaning = meaning }; }

        // ---- D3A Typography ----
        public static readonly ShowField[] TypographyLine =
        {
            E("preset", LyricTypographyParams.PresetIds, "行の配置（left/right=左右、diagonal=斜め、verticalLeft/verticalRight=縦書き、backgroundGiant=巨大な背景文字、foregroundEmphasis=手前の強調、layered=重ね）"),
            E("side", LyricTypographyParams.SideIds, "左右の向き（観客から見て）。auto=自動"),
            E("overlap", LyricTypographyParams.OverlapIds, "アバターとの重なり。auto=プリセット既定"),
            E("depth", LyricTypographyParams.DepthIds, "奥行きレイヤー。auto=プリセット既定"),
            E("alignment", LyricTypographyParams.AlignmentIds, "行の揃え"),
            F("scale", LyricTypographyParams.MinScale, LyricTypographyParams.MaxScale, "行の大きさ。通常はプリセット基準の倍率（scaleAbsolute=true で絶対値）"),
            B("scaleAbsolute", "true で scale をプリセットの基準に掛けず絶対値として使う"),
            V("position", LyricTypographyParams.MaxCoordinate, "行の中心のライブ空間座標（m）。指定すると自動配置より優先"),
            V("rotation", 3600, "Euler角（度）。指定するとプリセットの回転を置き換える"),
            F("charSpacing", 0, LyricTypographyParams.MaxSpacing, "文字間隔（m）")
        };
        // 2.1 Echo Typography: typography.lines[].echo = [{offset, scale, delay, alpha}] (max LyricEchoCopy.MaxCopies). [] removes the line's echo.
        public static readonly ShowField[] EchoCopy =
        {
            V("offset", LyricEchoCopy.MaxOffset, "主役の行からのずれ（m、観客から見て +x=右・+y=上・+z=奥）。奥（z>0）に置いて背景にする"),
            F("scale", LyricEchoCopy.MinScale, LyricEchoCopy.MaxScale, "主役に対する大きさ（行の中心基準）"),
            F("delay", 0, LyricEchoCopy.MaxDelay, "主役の文字より遅れて現れる秒数（退場は主役と同時）"),
            F("alpha", 0, LyricEchoCopy.MaxAlpha, "主役に対する不透明度（薄い残像は 0.08〜0.25）")
        };
        public static readonly ShowField[] TypographyEmphasis = { F("scale", LyricTypographyParams.MinEmphasis, LyricTypographyParams.MaxEmphasisScale, "文字の拡大率（" + LyricTypographyParams.SoftEmphasis + "を超えると警告）") };
        public static readonly ShowField[] Stage =
        {
            V("center", LyricTypographyParams.MaxCoordinate, "アバターの足元のライブ空間座標"),
            F("avatarHeight", .3f, 4, "アバターの高さ（m）"), F("avatarRadius", .05f, 2, "アバターの半径（m）"),
            F("topGap", 0, 10, "頭上の余白"), F("sideGap", 0, 10, "左右の余白"), F("sideHeight", 0, 1.2f, "左右の文字の高さ（アバターの高さに対する割合）"),
            F("midDistance", 0, 20, "中景の距離"), F("frontDistance", 0, 20, "前景の距離"), F("backDistance", 0, 20, "背景の距離"),
            F("diagonalAngle", -60, 60, "斜め配置の角度（度）"), F("stackStep", .1f, 3, "重ね配置の縦間隔（行の高さに対する割合）")
        };

        // ---- D3B Visual / HDR ----
        public static readonly ShowField[] VisualLine =
        {
            E("style", VisualStyleIds, "表示スタイル"),
            C("color", true, "行の色（文字スタイルの色を置き換える）"),
            F("opacity", 0, 1, "不透明度"),
            F("glow", 0, LyricVisualParams.MaxGlow, "Glow Intensity（halo全体の強さ。0=halo無し）"),
            F("core", 0, LyricVisualParams.MaxCore, "Core Intensity（文字本体のHDR倍率。1超でBloomに乗る）"),
            F("halo", 0, LyricVisualParams.MaxHalo, "Halo Intensity"),
            F("haloWidth", 0, LyricVisualParams.MaxHaloWidth, "Halo Width（em）"),
            F("coreWhite", 0, 1, "文字の芯を白へ混ぜる量"),
            F("fillOpacity", 0, 1, "塗りの不透明度（Outline系で0=輪郭のみ）"),
            F("outlineWidth", 0, LyricVisualParams.MaxOutlineWidth, "輪郭の幅（em）"),
            C("outlineColor", false, "輪郭の色"),
            F("glowDelay", 0, LyricVisualParams.MaxTime, "発光開始（文字の開始からの秒）"),
            F("glowIn", 0, LyricVisualParams.MaxTime, "発光フェードイン（秒。0=文字の登場と同じ長さ）"),
            F("glowEnd", -LyricVisualParams.MaxTime, LyricVisualParams.MaxTime, "発光が薄れ始める時刻（文字の終了基準・負も可）"),
            F("glowOut", 0, LyricVisualParams.MaxTime, "発光フェードアウト（秒。0=消えるまで）"),
            F("flash", 0, LyricVisualParams.MaxFlash, "登場の瞬間の追加発光"),
            F("flashSeconds", LyricVisualParams.MinFlashSeconds, 10, "Flashが静的なGlowへ落ち着く秒数"),
            F("sparkle", 0, 1, "きらめきの量"),
            F("sparkleSize", .003f, LyricVisualParams.MaxSparkleSize, "きらめき1個の半径（em）"),
            F("sparkleSpeed", 0, LyricVisualParams.MaxSparkleSpeed, "きらめきの速さ（回/秒）"),
            F("sparkleReach", 0, LyricVisualParams.MaxReach, "文字の外側へきらめきが出る範囲（em）"),
            F("dissolve", 0, 1, "退場を散らばりではなく溶けるように見せる量"),
            F("dissolveEdge", .02f, .5f, "Dissolveの縁幅"),
            F("dissolveDrift", 0, LyricVisualParams.MaxDrift, "Dissolve中に粒が昇る量（em）"),
            F("mist", 0, 1, "広いhaloのむら（霧感）"),
            F("sharpness", 0, 1, "輪郭のシャープさ（大きく表示する文字のぼやけを抑える。0=従来どおり）"),
            F("bodyLimit", 0, LyricVisualParams.MaxBodyLimit, "文字本体の明るさ上限（HDR値。0=無制限。1 前後にすると強いBloomでも文字の形が残り、光は周囲のhaloに出る）"),
            F("arriveBoost", 0, LyricVisualParams.MaxBoost, "HDR: 集合中の加算"),
            F("burstBoost", 0, LyricVisualParams.MaxBoost, "HDR: 破裂付近の加算"),
            F("exitBoost", 0, LyricVisualParams.MaxBoost, "HDR: 散る間の加算"),
            F("stateDust", 0, 1, "HDR: 登場時に流れ込み、破裂・退場で流れ出る星の量"),
            FA("burstAt", 0, 1, -1, "この行の散り→再構成の破裂位置（行の長さに対する割合）。-1=出力オプションに従う"),
            F("burstSeconds", .05f, 10, "破裂の長さ（秒）"),
            FA("farCloud", 0, 1, -1, "広い解析的な雲の強さ。-1=従来値")
        };
        public static readonly ShowField[] VisualChar =
        {
            C("color", true, "この文字の色（行の色を置き換える）"),
            E("style", VisualStyleIds, "この文字だけの表示スタイル"),
            F("glowMultiplier", 0, 8, "Glow倍率"), F("haloWidthMultiplier", 0, 4, "Halo Width倍率"), F("opacityMultiplier", 0, 1, "不透明度倍率"),
            F("flashMultiplier", 0, 8, "Flash倍率"), F("sparkleMultiplier", 0, 8, "Sparkle倍率"),
            F("coreBoost", 0, LyricVisualParams.MaxBoost, "Core Intensityへの加算（重要文字を強く光らせる）"),
            F("boostMultiplier", 0, 8, "集合・破裂・退場ブーストの倍率")
        };

        // ---- Particle Fusion ----
        public static readonly ShowField[] Layer =
        {
            B("enabled", "レイヤーの有効/無効"),
            I("track", -1, 1000, "対象トラック。-1=全トラック。showのtracks[].trackと同じ番号"),
            E("colorMode", ColorModeIds, "粒子の色の決め方。fixed=color の固定色（従来）、followLyric=元の歌詞文字の最終色に自動で追従（色相を保つ。color は使われない）"),
            C("color", true, "粒子の色（colorMode が fixed のとき）"), F("brightness", 0, 8, "色の明るさ倍率"),
            I("count", 0, 500, "1イベントあたりの粒子数"),
            F("size", .001f, 2, "粒子の大きさ（m）"), F("sizeVariation", 0, 1, "大きさのばらつき"),
            F("lifetime", .02f, 10, "寿命（秒）"), F("lifetimeVariation", 0, 1, "寿命のばらつき"),
            F("speed", 0, 20, "速さ（m/s。Gatherでは内向き）"), F("spread", 0, 10, "広がり"), F("gravity", -2, 2, "重力（負で上昇）"),
            F("hdr", 0, LyricParticleHdr.MaxIntensity, "HDR強度（0=従来のAdditive）"),
            B("stretch", "ストレッチ（細い光の筋）"), F("maxSpan", 0, 20, "1つのParticle Systemがまとめる範囲（m）"),
            F("noiseStrength", 0, 2, "Noiseの強さ"), F("noiseFrequency", .01f, 10, "Noiseの周波数"), F("noiseScroll", 0, 5, "Noiseのスクロール"),
            I("noiseOctaves", 1, 3, "Noiseのオクターブ"), F("noiseFadeOut", 0, 1, "寿命の終盤でNoiseを0へ落とす割合"),
            I("inkPoints", 8, 1024, "文字のInk部分から作る発生点数（グリフ当たり）"), F("inkTimeTolerance", 0, 1, "1つのInk Meshを共有できるイベント時刻差（秒）"),
            F("inkRadius", 0, 2, "Gatherの開始距離（m）"),
            B("inkPerGlyph", "InkMeshの発生点を文字単位で分離する。true=各Burstが対象文字のインクから発生（System数増加あり）、false=従来の混合窓")
        };

        // ---- Spatial FX ----
        public static readonly ShowField[] Spatial =
        {
            E("effect", LyricSpatialFxParams.TypeIds, "ripple=床に広がる波紋、magicCircle=魔法陣"),
            E("anchor", LyricSpatialFxParams.AnchorIds, "absolute=曲全体の秒、lineStart/lineEnd=行の開始/終了からの相対秒"),
            I("track", 0, 1000, "line系のトラック番号"), I("line", 0, 5000, "line系の行 index"),
            F("start", -LyricSpatialFxParams.MaxTime, LyricSpatialFxParams.MaxTime, "開始秒（absolute）または行基準からの相対秒"),
            F("duration", LyricSpatialFxParams.MinDuration, LyricSpatialFxParams.MaxDuration, "長さ（秒）"),
            B("matchLineLength", "line系で、長さを行の長さに合わせる"),
            V("position", LyricSpatialFxParams.MaxCoordinate, "ライブ原点基準の座標（m）"), V("rotation", 3600, "Euler角（度）。床の円は [90,0,0]"),
            F("radius", .05f, LyricSpatialFxParams.MaxRadius, "外周半径（m）"), C("color", false, "色"),
            F("intensity", 0, 8, "発光倍率（HDR）"), F("opacity", 0, 1, "不透明度"),
            F("motion", -2, 2, "ripple=リング間隔(0〜1) / magicCircle=回転速度(-2〜2)"),
            F("expansion", 0, .9f, "ripple=最終半径の割合(0.1〜0.9) / magicCircle=出現・消失の拡縮(0〜1)"),
            I("count", 1, 12, "ripple=リング数(1〜4) / magicCircle=辺数(3〜12)")
        };

        public static ShowField Find(ShowField[] table, string name)
        {
            foreach (var f in table) if (f.Name == name) return f;
            return null;
        }

        public static string Describe(ShowField f)
        {
            var c = CultureInfo.InvariantCulture; string type;
            switch (f.Kind)
            {
                case ShowFieldKind.Float: type = "数値 " + f.Min.ToString("0.######", c) + "〜" + f.Max.ToString("0.######", c) + (f.HasAlso ? "（または " + f.Also.ToString("0.###", c) + "）" : ""); break;
                case ShowFieldKind.Int: type = "整数 " + f.Min.ToString("0.######", c) + "〜" + f.Max.ToString("0.######", c); break;
                case ShowFieldKind.Bool: type = "true / false"; break;
                case ShowFieldKind.Vec3: type = "[x, y, z] 各 " + f.Min.ToString("0.######", c) + "〜" + f.Max.ToString("0.######", c); break;
                case ShowFieldKind.Color: type = f.Alpha ? "\"#RRGGBB\" / \"#RRGGBBAA\" または [r, g, b, a]（各 0〜1）" : "\"#RRGGBB\" または [r, g, b]（各 0〜1）"; break;
                default: type = "ID文字列: " + string.Join(" | ", f.Ids); break;
            }
            return f.Name + " : " + type + " — " + f.Meaning;
        }
    }

    // ---- the parsed document ----
    public sealed class ShowTrackBlock { public int Track; public string Name; public DirectionDoc Direction; }
    public sealed class ShowEmphasis { public int Index; public string Char; public ShowOpSet Ops = new ShowOpSet(); }
    public sealed class ShowLineEdit
    {
        public int Track, Line; public string Text;
        public ShowOpSet Ops = new ShowOpSet();
        public List<ShowEmphasis> Chars = new List<ShowEmphasis>();   // typography: emphasis (scale); visual: per-character values
        public List<ShowOpSet> Echo;                                  // typography only: null = not written (keep the line's echo), empty = remove it
    }
    public sealed class ShowLayerTune { public string Layer; public ShowOpSet Ops = new ShowOpSet(); }
    public sealed class ShowAccent { public float Start, End, HdrBoost = 1; public string Layer = ""; }
    public sealed class ShowParticles
    {
        public string Budget;                                  // full | balanced | light | null (keep)
        public int InkDensity = -1;                            // index into LyricShowFields.DensityIds, -1 = keep the layers
        public List<string> EnsureLooks = new List<string>();
        public List<ShowLayerTune> Layers = new List<ShowLayerTune>();
        public List<ShowAccent> Accents = new List<ShowAccent>();
        public bool IsEmpty { get { return Budget == null && InkDensity < 0 && EnsureLooks.Count == 0 && Layers.Count == 0 && Accents.Count == 0; } }
    }
    public sealed class ShowSpatialEdit { public string Label = ""; public ShowOpSet Ops = new ShowOpSet(); }

    public sealed class ShowDoc
    {
        public string Notes, SourceKind = "external-ai", SourceName;
        public MoodDoc Mood;                                   // null = not present
        public List<string> MoodWarnings = new List<string>();
        public List<ShowTrackBlock> Tracks = new List<ShowTrackBlock>();
        public bool HasTypography, HasVisual, HasParticles, HasSpatial;
        public ShowOpSet Stage = new ShowOpSet();
        public List<ShowLineEdit> TypographyLines = new List<ShowLineEdit>();
        public List<ShowLineEdit> VisualLines = new List<ShowLineEdit>();
        public ShowParticles Particles = new ShowParticles();
        public List<ShowSpatialEdit> Spatial = new List<ShowSpatialEdit>();
    }

    public sealed class ShowParseResult
    {
        public ShowDoc Doc;
        public readonly List<string> Errors = new List<string>();
        public readonly List<string> Warnings = new List<string>();
        public bool Ok { get { return Errors.Count == 0 && Doc != null; } }
    }

    public static class LyricShowSchema
    {
        public const string SchemaId = "lyricparticlelive.show/1";
        public const int MaxErrors = 40, MaxNotes = 2000, MaxText = 200;
        static readonly string[] TopKeys = { "schema", "notes", "source", "mood", "tracks", "typography", "visual", "particles", "spatialFx" };

        sealed class Ctx
        {
            public ShowParseResult r; public int hidden;
            public void Err(string path, string msg) { if (r.Errors.Count < MaxErrors) r.Errors.Add(path + ": " + msg); else hidden++; }
            public void Raw(string msg) { if (r.Errors.Count < MaxErrors) r.Errors.Add(msg); else hidden++; }
        }

        public static ShowParseResult Parse(string json)
        {
            var result = new ShowParseResult();
            object root;
            try { root = LyricJsonReader.Parse(json); }
            catch (LyricJsonException ex) { result.Errors.Add("JSON構文エラー: " + ex.Message); return result; }
            var top = root as JsonObject;
            if (top == null) { result.Errors.Add("ルートはJSONオブジェクトにしてください。"); return result; }
            var c = new Ctx { r = result };
            var doc = new ShowDoc();

            string schema = null;
            if (!top.Contains("schema")) c.Err("schema", "必須です（\"" + SchemaId + "\"）");
            else if ((schema = top["schema"] as string) == null) c.Err("schema", "文字列にしてください");
            else if (schema != SchemaId)
            {
                if (schema.StartsWith("lyricparticlelive.show/", StringComparison.Ordinal)) c.Err("schema", "未対応のバージョンです: " + schema + "（対応: " + SchemaId + "）");
                else if (schema == LyricMoodSchema.SchemaId || schema == LyricDirectionSchema.SchemaId)
                    c.Err("schema", "これは " + schema + " の文書です。統合演出JSON（" + SchemaId + "）にしてください（mood/1・direction/1 は単独の取り込み画面で使えます）");
                else c.Err("schema", "スキーマIDが違います: " + schema + "（必要: " + SchemaId + "）");
            }

            foreach (string key in top.Keys)
            {
                object v = top[key];
                switch (key)
                {
                    case "schema": break;
                    case "notes":
                    {
                        var s = v as string;
                        if (s == null) c.Err("notes", "文字列にしてください");
                        else if (s.Length > MaxNotes) c.Err("notes", MaxNotes + "文字以内にしてください");
                        else doc.Notes = s;
                        break;
                    }
                    case "source": ParseSource(c, doc, v); break;
                    case "mood": ParseMood(c, doc, v); break;
                    case "tracks": ParseTracks(c, doc, v); break;
                    case "typography": doc.HasTypography = true; ParseTypography(c, doc, v); break;
                    case "visual": doc.HasVisual = true; ParseVisual(c, doc, v); break;
                    case "particles": doc.HasParticles = true; ParseParticles(c, doc, v); break;
                    case "spatialFx": doc.HasSpatial = true; ParseSpatial(c, doc, v); break;
                    default: c.Err(key, "未知の項目です（" + string.Join("/", TopKeys) + " のみ対応）"); break;
                }
            }
            if (c.hidden > 0) result.Errors.Add("ほか " + c.hidden + " 件のエラーを省略しました。");
            if (result.Errors.Count == 0) result.Doc = doc;
            return result;
        }

        // ---------- helpers ----------
        static bool Number(object v, out double d)
        {
            d = 0;
            if (!(v is double)) return false;
            d = (double)v; return !double.IsNaN(d) && !double.IsInfinity(d);
        }

        static bool Index(Ctx c, string path, JsonObject o, string key, int max, out int index)
        {
            index = 0; double d;
            if (!o.Contains(key)) { c.Err(path + "." + key, "必須です"); return false; }
            if (!Number(o[key], out d) || Math.Floor(d) != d) { c.Err(path + "." + key, "整数にしてください"); return false; }
            if (d < 0 || d > max) { c.Err(path + "." + key, "範囲外です（0〜" + max + "）"); return false; }
            index = (int)d; return true;
        }

        static List<object> Array(Ctx c, string path, object v, int max)
        {
            var list = v as List<object>;
            if (list == null) { c.Err(path, "配列にしてください"); return null; }
            if (list.Count > max) { c.Err(path, "項目が多すぎます（最大 " + max + "）"); return null; }
            return list;
        }

        static bool Range(Ctx c, string path, double d, ShowField f)
        {
            if (d >= f.Min && d <= f.Max) return true;
            if (f.HasAlso && d == f.Also) return true;
            var inv = CultureInfo.InvariantCulture;
            c.Err(path, "範囲外です: " + d.ToString("0.######", inv) + "（" + f.Min.ToString("0.######", inv) + "〜" + f.Max.ToString("0.######", inv) + (f.HasAlso ? "、または " + f.Also.ToString("0.###", inv) : "") + "）");
            return false;
        }

        static ShowOp Value(Ctx c, string path, ShowField f, object v)
        {
            var op = new ShowOp { Field = f };
            double d;
            switch (f.Kind)
            {
                case ShowFieldKind.Float:
                    if (!Number(v, out d)) { c.Err(path, "数値にしてください"); return null; }
                    if (!Range(c, path, d, f)) return null;
                    op.Numbers = new[] { (float)d }; return op;
                case ShowFieldKind.Int:
                    if (!Number(v, out d) || Math.Floor(d) != d) { c.Err(path, "整数にしてください"); return null; }
                    if (!Range(c, path, d, f)) return null;
                    op.Numbers = new[] { (float)d }; return op;
                case ShowFieldKind.Bool:
                    if (!(v is bool)) { c.Err(path, "true/false にしてください"); return null; }
                    op.Bool = (bool)v; return op;
                case ShowFieldKind.Vec3:
                {
                    var list = v as List<object>;
                    if (list == null || list.Count != 3) { c.Err(path, "3個の数値の配列にしてください（例: [0, 0, 0]）"); return null; }
                    op.Numbers = new float[3];
                    for (int k = 0; k < 3; k++)
                    {
                        if (!Number(list[k], out d)) { c.Err(path + "[" + k + "]", "数値にしてください"); return null; }
                        if (!Range(c, path + "[" + k + "]", d, f)) return null;
                        op.Numbers[k] = (float)d;
                    }
                    return op;
                }
                case ShowFieldKind.Color: return Color(c, path, f, v, op);
                default:
                {
                    var id = v as string;
                    if (id == null) { c.Err(path, "文字列のIDにしてください（数値は不可）。使用可能: " + string.Join(", ", f.Ids)); return null; }
                    int index = System.Array.IndexOf(f.Ids, id);
                    if (index < 0) { c.Err(path, "未知のID「" + id + "」。使用可能: " + string.Join(", ", f.Ids)); return null; }
                    op.EnumIndex = index; return op;
                }
            }
        }

        static ShowOp Color(Ctx c, string path, ShowField f, object v, ShowOp op)
        {
            string hint = "色は \"#RRGGBB\"" + (f.Alpha ? " / \"#RRGGBBAA\"" : "") + " または [r,g,b" + (f.Alpha ? ",a" : "") + "]（0〜1）で指定してください";
            op.Numbers = new float[] { 0, 0, 0, 1 };
            var text = v as string;
            if (text != null)
            {
                string hex = text.StartsWith("#", StringComparison.Ordinal) ? text.Substring(1) : null;
                if (hex == null || (hex.Length != 6 && !(f.Alpha && hex.Length == 8)) || !hex.All(Uri.IsHexDigit)) { c.Err(path, hint); return null; }
                for (int k = 0; k < hex.Length / 2; k++) op.Numbers[k] = int.Parse(hex.Substring(k * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255f;
                return op;
            }
            var list = v as List<object>;
            if (list == null || (list.Count != 3 && !(f.Alpha && list.Count == 4))) { c.Err(path, hint); return null; }
            for (int k = 0; k < list.Count; k++)
            {
                double d;
                if (!Number(list[k], out d)) { c.Err(path + "[" + k + "]", "数値にしてください"); return null; }
                if (!Range(c, path + "[" + k + "]", d, f)) return null;
                op.Numbers[k] = (float)d;
            }
            return op;
        }

        // Fills `ops` from the keys of `o` that are in `table`; `skip` are keys the caller handles itself.
        static void Fields(Ctx c, string path, JsonObject o, ShowField[] table, ShowOpSet ops, params string[] skip)
        {
            foreach (string key in o.Keys)
            {
                if (System.Array.IndexOf(skip, key) >= 0) continue;
                var f = LyricShowFields.Find(table, key);
                if (f == null) { c.Err(path + "." + key, "未知の項目です"); continue; }
                var op = Value(c, path + "." + key, f, o[key]);
                if (op != null) ops.Add(op);
            }
        }

        static string Text(Ctx c, string path, JsonObject o, string key, bool required, out bool ok)
        {
            ok = false;
            if (!o.Contains(key)) { if (required) c.Err(path + "." + key, "必須です（元の歌詞と照合します）"); return null; }
            var s = o[key] as string;
            if (s == null) { c.Err(path + "." + key, "文字列にしてください"); return null; }
            ok = true; return s;
        }

        // ---------- sections ----------
        static void ParseSource(Ctx c, ShowDoc doc, object v)
        {
            var o = v as JsonObject;
            if (o == null) { c.Err("source", "オブジェクトにしてください"); return; }
            foreach (string key in o.Keys)
            {
                var s = o[key] as string;
                if (key != "kind" && key != "name" && key != "note") { c.Err("source." + key, "未知の項目です（kind/name/note）"); continue; }
                if (s == null) { c.Err("source." + key, "文字列にしてください"); continue; }
                if (s.Length > MaxText) { c.Err("source." + key, MaxText + "文字以内にしてください"); continue; }
                if (key == "kind") { if (System.Array.IndexOf(LyricMoodSchema.SourceKindIds, s) < 0) c.Err("source.kind", "未知のID「" + s + "」。使用可能: " + string.Join(", ", LyricMoodSchema.SourceKindIds)); else doc.SourceKind = s; }
                else if (key == "name") doc.SourceName = s;
            }
        }

        // Embeds a document of another schema unchanged: the body may carry its own "schema" (it must then be the expected one) or omit it.
        static JsonObject Embed(Ctx c, string path, object v, string schemaId)
        {
            var o = v as JsonObject;
            if (o == null) { c.Err(path, "オブジェクトにしてください"); return null; }
            var copy = new JsonObject();
            copy.Add("schema", schemaId);
            foreach (string key in o.Keys)
            {
                if (key == "schema") { if (!(o[key] is string) || (string)o[key] != schemaId) c.Err(path + ".schema", "\"" + schemaId + "\" にするか、省略してください"); continue; }
                copy.Add(key, o[key]);
            }
            return copy;
        }

        static void ParseMood(Ctx c, ShowDoc doc, object v)
        {
            var body = Embed(c, "mood", v, LyricMoodSchema.SchemaId);
            if (body == null) return;
            var r = LyricMoodSchema.Parse(LyricJsonWriter.Write(body));
            foreach (string e in r.Errors) c.Raw("mood." + e);
            foreach (string w in r.Warnings) doc.MoodWarnings.Add("mood." + w);
            if (r.Ok) doc.Mood = r.Doc;
        }

        static void ParseTracks(Ctx c, ShowDoc doc, object v)
        {
            var list = Array(c, "tracks", v, LyricShowFields.MaxTracks);
            if (list == null) return;
            var seen = new HashSet<int>();
            for (int n = 0; n < list.Count; n++)
            {
                string path = "tracks[" + n + "]";
                var o = list[n] as JsonObject;
                if (o == null) { c.Err(path, "オブジェクトにしてください"); continue; }
                var t = new ShowTrackBlock();
                bool ok = Index(c, path, o, "track", 1000, out t.Track);
                if (ok && !seen.Add(t.Track)) { c.Err(path + ".track", "トラック " + t.Track + " が重複しています"); ok = false; }
                foreach (string key in o.Keys)
                {
                    if (key == "track") continue;
                    if (key == "name") { t.Name = o[key] as string; if (t.Name == null) c.Err(path + ".name", "文字列にしてください"); }
                    else if (key == "direction")
                    {
                        var body = Embed(c, path + ".direction", o[key], LyricDirectionSchema.SchemaId);
                        if (body == null) continue;
                        var r = LyricDirectionSchema.Parse(LyricJsonWriter.Write(body));
                        foreach (string e in r.Errors) c.Raw(path + ".direction." + e);
                        if (r.Ok) t.Direction = r.Doc;
                    }
                    else c.Err(path + "." + key, "未知の項目です（track/name/direction のみ対応）");
                }
                if (!o.Contains("direction")) c.Err(path + ".direction", "必須です");
                if (ok) doc.Tracks.Add(t);
            }
        }

        static void ParseTypography(Ctx c, ShowDoc doc, object v)
        {
            var o = v as JsonObject;
            if (o == null) { c.Err("typography", "オブジェクトにしてください"); return; }
            foreach (string key in o.Keys)
            {
                if (key == "stage") { var s = o[key] as JsonObject; if (s == null) c.Err("typography.stage", "オブジェクトにしてください"); else Fields(c, "typography.stage", s, LyricShowFields.Stage, doc.Stage); }
                else if (key == "lines") Lines(c, "typography.lines", o[key], doc.TypographyLines, LyricShowFields.TypographyLine, "emphasis", LyricShowFields.TypographyEmphasis, "emphasis");
                else c.Err("typography." + key, "未知の項目です（stage/lines のみ対応）");
            }
        }

        static void ParseVisual(Ctx c, ShowDoc doc, object v)
        {
            var o = v as JsonObject;
            if (o == null) { c.Err("visual", "オブジェクトにしてください"); return; }
            foreach (string key in o.Keys)
            {
                if (key == "lines") Lines(c, "visual.lines", o[key], doc.VisualLines, LyricShowFields.VisualLine, "characters", LyricShowFields.VisualChar, "characters");
                else c.Err("visual." + key, "未知の項目です（lines のみ対応）");
            }
        }

        // A line list shared by typography and visual: {track, line, text, <line fields>, <charsKey>:[{index, char, <char fields>}]}
        static void Lines(Ctx c, string listPath, object v, List<ShowLineEdit> into, ShowField[] lineTable, string charsKey, ShowField[] charTable, string charsLabel)
        {
            var list = Array(c, listPath, v, LyricShowFields.MaxItems);
            if (list == null) return;
            var seen = new HashSet<string>();
            for (int n = 0; n < list.Count; n++)
            {
                string path = listPath + "[" + n + "]";
                var o = list[n] as JsonObject;
                if (o == null) { c.Err(path, "オブジェクトにしてください"); continue; }
                var line = new ShowLineEdit();
                bool ok = Index(c, path, o, "track", 1000, out line.Track);
                ok &= Index(c, path, o, "line", 5000, out line.Line);
                bool tok; line.Text = Text(c, path, o, "text", true, out tok); ok &= tok;
                if (ok && !seen.Add(line.Track + "/" + line.Line)) { c.Err(path, "トラック " + line.Track + " の行 " + line.Line + " が重複しています"); ok = false; }
                foreach (string key in o.Keys)
                {
                    if (key == "track" || key == "line" || key == "text") continue;
                    if (key == charsKey) Chars(c, path + "." + key, o[key], line, charTable);
                    else if (key == "echo" && lineTable == LyricShowFields.TypographyLine) Echo(c, path + ".echo", o[key], line);
                    else
                    {
                        var f = LyricShowFields.Find(lineTable, key);
                        if (f == null) { c.Err(path + "." + key, "未知の項目です"); continue; }
                        var op = Value(c, path + "." + key, f, o[key]);
                        if (op != null) line.Ops.Add(op);
                    }
                }
                if (ok) into.Add(line);
            }
        }

        static void Echo(Ctx c, string path, object v, ShowLineEdit line)
        {
            var list = Array(c, path, v, LyricEchoCopy.MaxCopies);
            if (list == null) return;
            line.Echo = new List<ShowOpSet>();
            for (int n = 0; n < list.Count; n++)
            {
                var o = list[n] as JsonObject;
                if (o == null) { c.Err(path + "[" + n + "]", "オブジェクトにしてください"); continue; }
                var ops = new ShowOpSet();
                Fields(c, path + "[" + n + "]", o, LyricShowFields.EchoCopy, ops);
                line.Echo.Add(ops);
            }
        }

        static void Chars(Ctx c, string path, object v, ShowLineEdit line, ShowField[] table)
        {
            var list = Array(c, path, v, LyricShowFields.MaxChars);
            if (list == null) return;
            var seen = new HashSet<int>();
            for (int n = 0; n < list.Count; n++)
            {
                string p = path + "[" + n + "]";
                var o = list[n] as JsonObject;
                if (o == null) { c.Err(p, "オブジェクトにしてください"); continue; }
                var ch = new ShowEmphasis();
                bool ok = Index(c, p, o, "index", 5000, out ch.Index);
                if (ok && !seen.Add(ch.Index)) { c.Err(p + ".index", "文字 index " + ch.Index + " が重複しています"); ok = false; }
                bool tok; ch.Char = Text(c, p, o, "char", true, out tok); ok &= tok;
                if (tok && ch.Char.Length == 0) { c.Err(p + ".char", "1文字の文字列にしてください"); ok = false; }
                Fields(c, p, o, table, ch.Ops, "index", "char");
                if (ok) line.Chars.Add(ch);
            }
        }

        static void ParseParticles(Ctx c, ShowDoc doc, object v)
        {
            var o = v as JsonObject;
            if (o == null) { c.Err("particles", "オブジェクトにしてください"); return; }
            var p = doc.Particles;
            foreach (string key in o.Keys)
            {
                object val = o[key];
                if (key == "budget")
                {
                    var s = val as string;
                    if (s == null || System.Array.IndexOf(LyricShowFields.BudgetIds, s) < 0) c.Err("particles.budget", "使用可能: " + string.Join(", ", LyricShowFields.BudgetIds)); else p.Budget = s;
                }
                else if (key == "inkDensity")
                {
                    var s = val as string; int at = s == null ? -1 : System.Array.IndexOf(LyricShowFields.DensityIds, s);
                    if (at < 0) c.Err("particles.inkDensity", "使用可能: " + string.Join(", ", LyricShowFields.DensityIds)); else p.InkDensity = at;
                }
                else if (key == "ensureLooks")
                {
                    var list = Array(c, "particles.ensureLooks", val, 8);
                    if (list == null) continue;
                    for (int n = 0; n < list.Count; n++)
                    {
                        var s = list[n] as string;
                        if (s == null || System.Array.IndexOf(LyricShowFields.LookIds, s) < 0) c.Err("particles.ensureLooks[" + n + "]", "使用可能: " + string.Join(", ", LyricShowFields.LookIds)); else p.EnsureLooks.Add(s);
                    }
                }
                else if (key == "layers")
                {
                    var list = Array(c, "particles.layers", val, LyricShowFields.MaxLayers);
                    if (list == null) continue;
                    var seen = new HashSet<string>();
                    for (int n = 0; n < list.Count; n++)
                    {
                        string path = "particles.layers[" + n + "]";
                        var lo = list[n] as JsonObject;
                        if (lo == null) { c.Err(path, "オブジェクトにしてください"); continue; }
                        var t = new ShowLayerTune();
                        bool ok;
                        t.Layer = Text(c, path, lo, "layer", true, out ok);
                        if (ok && !seen.Add(t.Layer)) { c.Err(path + ".layer", "レイヤー「" + t.Layer + "」が重複しています"); ok = false; }
                        Fields(c, path, lo, LyricShowFields.Layer, t.Ops, "layer");
                        if (ok) p.Layers.Add(t);
                    }
                }
                else if (key == "accents")
                {
                    var list = Array(c, "particles.accents", val, LyricShowFields.MaxAccents);
                    if (list == null) continue;
                    for (int n = 0; n < list.Count; n++)
                    {
                        string path = "particles.accents[" + n + "]";
                        var ao = list[n] as JsonObject;
                        if (ao == null) { c.Err(path, "オブジェクトにしてください"); continue; }
                        var a = new ShowAccent(); bool ok = true; double d;
                        foreach (string k in ao.Keys)
                        {
                            if (k == "start" || k == "end" || k == "hdrBoost")
                            {
                                if (!Number(ao[k], out d)) { c.Err(path + "." + k, "数値にしてください"); ok = false; continue; }
                                if (k == "start") a.Start = (float)d; else if (k == "end") a.End = (float)d; else a.HdrBoost = (float)d;
                            }
                            else if (k == "layer") { a.Layer = ao[k] as string; if (a.Layer == null) { c.Err(path + ".layer", "文字列にしてください"); ok = false; } }
                            else { c.Err(path + "." + k, "未知の項目です（start/end/layer/hdrBoost）"); ok = false; }
                        }
                        if (!ao.Contains("start") || !ao.Contains("end")) { c.Err(path, "start と end が必要です"); ok = false; }
                        if (ok && (a.Start < 0 || a.Start > LyricSpatialFxParams.MaxTime || !(a.End > a.Start) || a.End > LyricSpatialFxParams.MaxTime)) { c.Err(path, "開始は0以上、終了は開始より後にしてください"); ok = false; }
                        if (ok && (a.HdrBoost < 1 || a.HdrBoost > 8)) { c.Err(path + ".hdrBoost", "範囲外です（1〜8）"); ok = false; }
                        if (ok) p.Accents.Add(a);
                    }
                }
                else c.Err("particles." + key, "未知の項目です（budget/inkDensity/ensureLooks/layers/accents のみ対応）");
            }
        }

        static void ParseSpatial(Ctx c, ShowDoc doc, object v)
        {
            var o = v as JsonObject;
            if (o == null) { c.Err("spatialFx", "オブジェクトにしてください"); return; }
            foreach (string key in o.Keys)
            {
                if (key != "events") { c.Err("spatialFx." + key, "未知の項目です（events のみ対応）"); continue; }
                var list = Array(c, "spatialFx.events", o[key], LyricShowFields.MaxSpatial);
                if (list == null) continue;
                for (int n = 0; n < list.Count; n++)
                {
                    string path = "spatialFx.events[" + n + "]";
                    var eo = list[n] as JsonObject;
                    if (eo == null) { c.Err(path, "オブジェクトにしてください"); continue; }
                    var e = new ShowSpatialEdit();
                    if (eo.Contains("label")) { e.Label = eo["label"] as string; if (e.Label == null || e.Label.Length > MaxText) { c.Err(path + ".label", "文字列（" + MaxText + "文字以内）にしてください"); e.Label = ""; } }
                    Fields(c, path, eo, LyricShowFields.Spatial, e.Ops, "label");
                    var effect = e.Ops.Get("effect"); var anchor = e.Ops.Get("anchor");
                    if (effect == null) c.Err(path + ".effect", "必須です");
                    if (!e.Ops.Has("start")) c.Err(path + ".start", "必須です");
                    bool lineBased = anchor != null && anchor.EnumIndex != 0;
                    if (lineBased && (!e.Ops.Has("track") || !e.Ops.Has("line"))) c.Err(path, "anchor が " + (anchor != null ? anchor.Id : "") + " のときは track と line が必要です");
                    if (!lineBased && (e.Ops.Has("track") || e.Ops.Has("line") || e.Ops.Has("matchLineLength"))) c.Err(path, "track / line / matchLineLength は lineStart / lineEnd のときだけ指定できます");
                    if (!lineBased && !e.Ops.Has("duration")) c.Err(path + ".duration", "absolute のときは必須です");
                    doc.Spatial.Add(e);
                }
            }
        }
    }
}
