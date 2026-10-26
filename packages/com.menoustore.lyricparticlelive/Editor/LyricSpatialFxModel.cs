using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace LyricParticleLive
{
    // Spatial FX (Phase D1), Unity-independent half: event data, validation, line-time resolution, the static mesh data of ALL effects,
    // the CPU reference of the shader envelope, the output-size report and the parameter table a future AI Director may use.
    // Nothing here touches LyricSong / LyricPerformance / mood/1 / direction/1 data; those are only read.
    //
    // Output model: ONE mesh (one quad per event, position / rotation / size baked in), ONE material, ONE MeshRenderer, no Particle System.
    // The only animated value is material._SongTime (the same single time axis as the GPU lyric); every event reads its own
    // start / duration from the vertex data, so any number of effects costs vertices, not Renderers, Materials or clips.

    public enum LyricSpatialFxType { Ripple = 0, MagicCircle = 1 }
    public enum LyricSpatialFxAnchor { Absolute = 0, LineStart = 1, LineEnd = 2 }

    // One effect occurrence. Time is in seconds on the shared performance axis (the same axis as LyricTrack.timeOffset + line times).
    [Serializable]
    public class LyricSpatialFxEvent
    {
        public string label = "";
        // D2: non-empty = created from an AI Director suggestion (key of LyricMoodSpatialFx). Empty = made by hand and never touched by the AI apply.
        public string aiKey = "";
        public LyricSpatialFxType type = LyricSpatialFxType.Ripple;
        // Timing. Absolute: start = performance seconds. LineStart / LineEnd: start = seconds relative to the line's time on that track.
        public LyricSpatialFxAnchor anchor = LyricSpatialFxAnchor.Absolute;
        public int trackIndex;                 // index in LyricPerformance.tracks (line anchors only)
        public int lineIndex;                  // index in that track's LyricSong.lines (line anchors only)
        public float start;
        public float duration = 2;
        public bool matchLineLength;           // line anchors only: duration = the line's own length
        // Placement in the live origin space (the space the GPU lyric prefab root lives in). Rotation = Euler degrees.
        // The effect disc lies in the local XY plane facing -Z like a Unity Quad; a floor circle needs rotation X = 90.
        public Vector3 position = new Vector3(0, 1.2f, 1);
        public Vector3 rotation;
        public float radius = 1.5f;            // m, outer radius of the quad
        public Color color = new Color(.45f, .85f, 1, 1);
        public float intensity = 1.5f;         // HDR multiplier on the colour
        public float opacity = 1;
        // Meaning depends on the type (see LyricSpatialFxParams): ripple = ring spacing, circle = rotation turns / second.
        public float motion = .5f;
        // ripple = final radius as a fraction of radius, circle = appear / vanish scale pop.
        public float expansion = .9f;
        // ripple = number of rings, circle = polygon sides / symbol count.
        public int count = 3;

        public LyricSpatialFxEvent Copy() { return (LyricSpatialFxEvent)MemberwiseClone(); }
        public float End { get { return start + duration; } }
    }

    // Allowed values per parameter. The single source for Validate, the editor window and the table an AI Director can read.
    public sealed class LyricSpatialFxParam
    {
        public string id, meaning;
        public float min, max;
        public bool integer;
        public LyricSpatialFxParam(string id, float min, float max, bool integer, string meaning) { this.id = id; this.min = min; this.max = max; this.integer = integer; this.meaning = meaning; }
    }

    public static class LyricSpatialFxParams
    {
        public const int MaxEvents = 128, SoftMaxEvents = 32;
        public const float MaxTime = 86400, MaxDuration = 60, MinDuration = .1f, MaxRadius = 20, MaxCoordinate = 1000;
        public const string TypeRipple = "ripple", TypeMagicCircle = "magicCircle";   // same ids as LyricMoodSchema.FutureEffectIds

        // Fixed ids, append-only. Order = LyricSpatialFxType.
        public static readonly string[] TypeIds = { TypeRipple, TypeMagicCircle };
        public static readonly string[] AnchorIds = { "absolute", "lineStart", "lineEnd" };

        public static string IdOf(LyricSpatialFxType t) { return TypeIds[(int)t]; }
        public static bool TryParseType(string id, out LyricSpatialFxType type)
        {
            for (int i = 0; i < TypeIds.Length; i++) if (TypeIds[i] == id) { type = (LyricSpatialFxType)i; return true; }
            type = LyricSpatialFxType.Ripple; return false;
        }

        // Common parameters: valid for every type.
        public static readonly LyricSpatialFxParam[] Common =
        {
            new LyricSpatialFxParam("start", 0, MaxTime, false, "開始秒（Absolute）または行基準からの相対秒（Line*）"),
            new LyricSpatialFxParam("duration", MinDuration, MaxDuration, false, "表示の長さ（秒）"),
            new LyricSpatialFxParam("radius", .05f, MaxRadius, false, "外周半径（m）"),
            new LyricSpatialFxParam("intensity", 0, 8, false, "発光倍率（HDR）"),
            new LyricSpatialFxParam("opacity", 0, 1, false, "不透明度"),
            new LyricSpatialFxParam("position", -MaxCoordinate, MaxCoordinate, false, "ライブ原点基準のローカル座標（m）"),
            new LyricSpatialFxParam("rotation", -3600, 3600, false, "Euler角（度）")
        };

        // Type specific parameters.
        public static LyricSpatialFxParam[] ForType(LyricSpatialFxType t)
        {
            if (t == LyricSpatialFxType.Ripple)
                return new[]
                {
                    new LyricSpatialFxParam("count", 1, 4, true, "リング数"),
                    new LyricSpatialFxParam("motion", 0, 1, false, "リング間隔（0=詰める, 1=開ける）"),
                    new LyricSpatialFxParam("expansion", .1f, .9f, false, "最終半径（radiusに対する割合）")
                };
            return new[]
            {
                new LyricSpatialFxParam("count", 3, 12, true, "多角形の辺数・シンボル数"),
                new LyricSpatialFxParam("motion", -2, 2, false, "回転速度（回/秒、負で逆回転）"),
                new LyricSpatialFxParam("expansion", 0, 1, false, "出現・消失時の拡縮の強さ")
            };
        }

        // What an AI Director may set later (D1 only documents this; mood/1 is not extended). Everything listed here is range-checked by Validate.
        public static string DescribeForDirector()
        {
            var sb = new StringBuilder();
            sb.Append("Spatial FX（D1）で設定できる項目。mood/1 には未接続（将来Phase）。\n");
            sb.Append("effect: " + string.Join(" | ", TypeIds) + "\n");
            sb.Append("anchor: " + string.Join(" | ", AnchorIds) + "（line系は track / line を指定）\n");
            sb.Append("共通:\n"); foreach (var p in Common) sb.Append("  " + Format(p) + "\n");
            foreach (LyricSpatialFxType t in Enum.GetValues(typeof(LyricSpatialFxType)))
            { sb.Append(IdOf(t) + ":\n"); foreach (var p in ForType(t)) sb.Append("  " + Format(p) + "\n"); }
            sb.Append("color: rgb 0..1\n上限: 1出力あたり " + MaxEvents + " 件（" + SoftMaxEvents + " 件を超えると警告）\n");
            return sb.ToString();
        }

        static string Format(LyricSpatialFxParam p)
        {
            var c = System.Globalization.CultureInfo.InvariantCulture;
            return p.id + " [" + p.min.ToString("0.###", c) + " .. " + p.max.ToString("0.###", c) + "]" + (p.integer ? " int" : "") + " — " + p.meaning;
        }
    }

    // An event with its time resolved onto the performance axis.
    public sealed class LyricSpatialFxResolved
    {
        public int sourceIndex;
        public LyricSpatialFxEvent ev;
        public float start, duration;
        public float End { get { return start + duration; } }
    }

    public sealed class LyricSpatialFxPlan
    {
        public float duration;                  // length of the output clip
        public readonly List<LyricSpatialFxResolved> events = new List<LyricSpatialFxResolved>();
        public readonly List<string> errors = new List<string>();
        public readonly List<string> warnings = new List<string>();
        public bool IsValid { get { return errors.Count == 0 && events.Count > 0; } }

        // Planned output size. Fixed by design: more events only add vertices.
        public int renderers { get { return events.Count > 0 ? 1 : 0; } }
        public int materials { get { return events.Count > 0 ? 1 : 0; } }
        public int meshes { get { return events.Count > 0 ? 1 : 0; } }
        public int particleSystems { get { return 0; } }
        public int animationBindings { get { return events.Count > 0 ? 2 : 0; } }
        public int vertices { get { return events.Count * 4; } }
        public int triangles { get { return events.Count * 2; } }
        public int ripples, magicCircles;
        public int peakSimultaneous;            // most events visible at the same moment
        public float peakAreaSum;               // at that moment: sum of (2 * radius)^2 in m^2 = quad area the fragment shader has to cover (upper bound)
    }

    public static class LyricSpatialFxPlanner
    {
        static bool Finite(float f) { return !float.IsNaN(f) && !float.IsInfinity(f); }
        static bool Finite(Vector3 v) { return Finite(v.x) && Finite(v.y) && Finite(v.z); }

        // Pure range check of one event (no performance needed). `label` prefixes every message.
        public static void ValidateEvent(LyricSpatialFxEvent e, string label, List<string> errors)
        {
            if (e == null) { errors.Add(label + "空のイベントです。"); return; }
            if (!Enum.IsDefined(typeof(LyricSpatialFxType), e.type)) { errors.Add(label + "不明な演出タイプです。"); return; }
            if (!Enum.IsDefined(typeof(LyricSpatialFxAnchor), e.anchor)) errors.Add(label + "不明な時刻基準です。");
            bool lineBased = e.anchor != LyricSpatialFxAnchor.Absolute;
            if (!Finite(e.start)) errors.Add(label + "開始時刻が不正です。");
            else if (!lineBased && (e.start < 0 || e.start > LyricSpatialFxParams.MaxTime)) errors.Add(label + "開始時刻は0〜" + LyricSpatialFxParams.MaxTime + "秒にしてください。");
            else if (lineBased && Math.Abs(e.start) > LyricSpatialFxParams.MaxTime) errors.Add(label + "行基準の時刻差が大きすぎます。");
            if (!(lineBased && e.matchLineLength))
                if (!Finite(e.duration) || e.duration < LyricSpatialFxParams.MinDuration || e.duration > LyricSpatialFxParams.MaxDuration)
                    errors.Add(label + "長さは" + LyricSpatialFxParams.MinDuration + "〜" + LyricSpatialFxParams.MaxDuration + "秒にしてください。");
            if (!Finite(e.position) || Math.Abs(e.position.x) > LyricSpatialFxParams.MaxCoordinate || Math.Abs(e.position.y) > LyricSpatialFxParams.MaxCoordinate || Math.Abs(e.position.z) > LyricSpatialFxParams.MaxCoordinate)
                errors.Add(label + "位置が不正です。");
            if (!Finite(e.rotation) || Math.Abs(e.rotation.x) > 3600 || Math.Abs(e.rotation.y) > 3600 || Math.Abs(e.rotation.z) > 3600) errors.Add(label + "回転が不正です。");
            if (!Finite(e.radius) || e.radius < .05f || e.radius > LyricSpatialFxParams.MaxRadius) errors.Add(label + "半径は0.05〜" + LyricSpatialFxParams.MaxRadius + "mにしてください。");
            if (!Finite(e.color.r + e.color.g + e.color.b) || e.color.r < 0 || e.color.g < 0 || e.color.b < 0 || e.color.r > 1 || e.color.g > 1 || e.color.b > 1) errors.Add(label + "色は0〜1にしてください。");
            if (!Finite(e.intensity) || e.intensity < 0 || e.intensity > 8) errors.Add(label + "発光倍率は0〜8にしてください。");
            if (!Finite(e.opacity) || e.opacity < 0 || e.opacity > 1) errors.Add(label + "不透明度は0〜1にしてください。");
            foreach (var p in LyricSpatialFxParams.ForType(e.type))
            {
                float v = p.id == "count" ? e.count : p.id == "motion" ? e.motion : e.expansion;
                if (!Finite(v) || v < p.min || v > p.max) errors.Add(label + p.id + "は" + p.min.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + "〜" + p.max.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + "にしてください。");
            }
        }

        // Resolves line references against the performance (track time offset + line time + relative start) and checks the whole set.
        // `songDuration` > 0 fixes the output length; 0 = the performance's length when one is given, else the end of the last event.
        // An event that would end after that length is rejected: nothing may stay visible after the song.
        public static LyricSpatialFxPlan Plan(IList<LyricSpatialFxEvent> events, LyricPerformance performance, float songDuration)
        {
            var plan = new LyricSpatialFxPlan();
            if (events == null || events.Count == 0) { plan.errors.Add("イベントがありません。"); return plan; }
            if (events.Count > LyricSpatialFxParams.MaxEvents) plan.errors.Add("イベントが多すぎます（最大 " + LyricSpatialFxParams.MaxEvents + " 件）。");
            if (!Finite(songDuration) || songDuration < 0 || songDuration > LyricSpatialFxParams.MaxTime) plan.errors.Add("曲の長さが不正です。");
            for (int i = 0; i < events.Count; i++)
            {
                var e = events[i];
                string label = "イベント" + (i + 1) + (e != null && !string.IsNullOrEmpty(e.label) ? "「" + e.label + "」" : "") + "：";
                int before = plan.errors.Count;
                ValidateEvent(e, label, plan.errors);
                if (plan.errors.Count != before) continue;
                var r = new LyricSpatialFxResolved { sourceIndex = i, ev = e, start = e.start, duration = e.duration };
                if (e.anchor != LyricSpatialFxAnchor.Absolute && !ResolveLine(e, performance, label, r, plan.errors)) continue;
                if (!Finite(r.start) || r.start < 0) { plan.errors.Add(label + "開始時刻が0秒より前になります（" + r.start.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + "秒）。"); continue; }
                if (!Finite(r.duration) || r.duration < LyricSpatialFxParams.MinDuration || r.duration > LyricSpatialFxParams.MaxDuration) { plan.errors.Add(label + "長さが範囲外です（行の長さ " + r.duration.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + "秒）。"); continue; }
                plan.events.Add(r);
            }
            if (plan.errors.Count > 0) { plan.events.Clear(); return plan; }

            float lastEnd = 0;
            foreach (var r in plan.events) lastEnd = Math.Max(lastEnd, r.End);
            plan.duration = songDuration > 0 ? songDuration : performance ? performance.Duration : lastEnd;
            if (!(plan.duration > 0)) { plan.errors.Add("出力の長さが0以下です。"); plan.events.Clear(); return plan; }
            foreach (var r in plan.events)
                if (r.End > plan.duration + 1e-4f)
                    plan.errors.Add("イベント" + (r.sourceIndex + 1) + "は曲の終了（" + plan.duration.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + "秒）より後（" + r.End.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + "秒）まで続きます。曲終了後に表示が残るため、開始か長さを調整してください。");
            if (plan.errors.Count > 0) { plan.events.Clear(); return plan; }

            plan.events.Sort(delegate(LyricSpatialFxResolved a, LyricSpatialFxResolved b)
            {
                int c = a.start.CompareTo(b.start);
                return c != 0 ? c : a.sourceIndex.CompareTo(b.sourceIndex);   // stable: same input -> same mesh
            });
            foreach (var r in plan.events) { if (r.ev.type == LyricSpatialFxType.Ripple) plan.ripples++; else plan.magicCircles++; }
            Peak(plan);
            if (plan.events.Count > LyricSpatialFxParams.SoftMaxEvents) plan.warnings.Add("イベントが " + plan.events.Count + " 件あります（目安 " + LyricSpatialFxParams.SoftMaxEvents + " 件）。同時に重なる数と半径を確認してください。");
            if (plan.peakSimultaneous > 8) plan.warnings.Add("同時に " + plan.peakSimultaneous + " 個が重なる瞬間があります。画面を覆う面積が大きいとフィルレートに効きます（実負荷は未測定）。");
            return plan;
        }

        static bool ResolveLine(LyricSpatialFxEvent e, LyricPerformance performance, string label, LyricSpatialFxResolved r, List<string> errors)
        {
            if (!performance) { errors.Add(label + "歌詞行を参照するにはLyricPerformanceが必要です。"); return false; }
            if (e.trackIndex < 0 || e.trackIndex >= performance.tracks.Count || performance.tracks[e.trackIndex] == null) { errors.Add(label + "トラック " + e.trackIndex + " がありません。"); return false; }
            var t = performance.tracks[e.trackIndex];
            if (!t.enabled || !t.song) { errors.Add(label + "トラック「" + t.name + "」は無効、またはLyricSongがありません。"); return false; }
            if (!Finite(t.timeOffset)) { errors.Add(label + "トラック「" + t.name + "」のTime Offsetが不正です。"); return false; }
            if (e.lineIndex < 0 || e.lineIndex >= t.song.lines.Count || t.song.lines[e.lineIndex] == null) { errors.Add(label + "トラック「" + t.name + "」に " + e.lineIndex + " 行目がありません。"); return false; }
            var line = t.song.lines[e.lineIndex];
            if (!Finite(line.start) || !Finite(line.end)) { errors.Add(label + "行の時刻が不正です。"); return false; }
            // Same arithmetic as the GPU layout: output time = LyricTrack.timeOffset + the line's own time.
            r.start = t.timeOffset + (e.anchor == LyricSpatialFxAnchor.LineEnd ? line.end : line.start) + e.start;
            if (e.matchLineLength) r.duration = line.end - line.start;
            return true;
        }

        static void Peak(LyricSpatialFxPlan plan)
        {
            // The count of visible events only changes at a start; check each start (visible = start <= t < end).
            foreach (var probe in plan.events)
            {
                int n = 0; float area = 0;
                foreach (var r in plan.events)
                    if (r.start <= probe.start && probe.start < r.End) { n++; float side = 2 * r.ev.radius; area += side * side; }
                if (n > plan.peakSimultaneous || (n == plan.peakSimultaneous && area > plan.peakAreaSum)) { plan.peakSimultaneous = n; plan.peakAreaSum = area; }
            }
        }

        // Output size report. Counts are planned values; the shader / GPU cost has not been measured.
        public static string Report(LyricSpatialFxPlan plan)
        {
            var c = System.Globalization.CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            sb.Append("Spatial FX（D1）規模（計画値。見た目・GPU負荷・VRChat実機は未測定）\n");
            sb.Append("イベント " + plan.events.Count + "（ripple " + plan.ripples + " / magicCircle " + plan.magicCircles + "）  出力の長さ " + plan.duration.ToString("0.##", c) + "秒\n");
            sb.Append("Renderer " + plan.renderers + " / Material " + plan.materials + " / Mesh " + plan.meshes + " / Particle System " + plan.particleSystems + " / Animationバインド " + plan.animationBindings + "\n");
            sb.Append("頂点 " + plan.vertices + " / 三角形 " + plan.triangles + "\n");
            sb.Append("同時表示の最大 " + plan.peakSimultaneous + " 個（四角形の面積合計 " + plan.peakAreaSum.ToString("0.#", c) + " m²。画面に占める割合ではなく上限の目安）\n");
            foreach (var w in plan.warnings) sb.Append("注意: " + w + "\n");
            return sb.ToString();
        }
    }

    // Static vertex data of every event. Unity half: LyricSpatialFxExporter copies these arrays into a Mesh unchanged.
    // Per vertex:  uv0 = disc coordinate in [-1,1]^2 (shader works in this space, 1 = radius)
    //              uv1 = (start, duration, type, count)      uv2 = (intensity, opacity, motion, expansion)      colour = event colour (rgb)
    public sealed class LyricSpatialFxMeshData
    {
        public Vector3[] positions;
        public Vector2[] uv0;
        public Vector4[] uv1, uv2;
        public Color[] colors;
        public int[] indices;
        public int EventCount { get { return indices == null ? 0 : indices.Length / 6; } }

        static readonly float[] CornerX = { -1, 1, 1, -1 }, CornerY = { -1, -1, 1, 1 };

        public static LyricSpatialFxMeshData Build(LyricSpatialFxPlan plan)
        {
            int n = plan.events.Count;
            var d = new LyricSpatialFxMeshData
            {
                positions = new Vector3[n * 4], uv0 = new Vector2[n * 4], uv1 = new Vector4[n * 4], uv2 = new Vector4[n * 4], colors = new Color[n * 4], indices = new int[n * 6]
            };
            for (int i = 0; i < n; i++)
            {
                var r = plan.events[i]; var e = r.ev;
                var q = Quaternion.Euler(e.rotation);
                for (int k = 0; k < 4; k++)
                {
                    int v = i * 4 + k;
                    d.positions[v] = e.position + q * new Vector3(CornerX[k] * e.radius, CornerY[k] * e.radius, 0);
                    d.uv0[v] = new Vector2(CornerX[k], CornerY[k]);
                    d.uv1[v] = new Vector4(r.start, r.duration, (int)e.type, e.count);
                    d.uv2[v] = new Vector4(e.intensity, e.opacity, e.motion, e.expansion);
                    d.colors[v] = new Color(e.color.r, e.color.g, e.color.b, 1);
                }
                int b = i * 4, t = i * 6;
                d.indices[t] = b; d.indices[t + 1] = b + 2; d.indices[t + 2] = b + 1;
                d.indices[t + 3] = b; d.indices[t + 4] = b + 3; d.indices[t + 5] = b + 2;
            }
            return d;
        }
    }

    // CPU reference of SpatialFx.shader's time envelope and ripple rings. Same formulas, same order; the fragment-level magic circle drawing
    // (rings, polygons, ticks) exists only in the shader and is not reproduced here.
    public static class LyricSpatialFxEval
    {
        public const float RippleGapBase = .05f, RippleGapRange = .1f;

        static float Smooth(float a, float b, float x) { float t = Mathf.Clamp01((x - a) / (b - a)); return t * t * (3 - 2 * t); }

        // Visible window: start <= time < start + duration. Outside it the shader moves the quad out of the clip volume.
        public static bool Active(float start, float duration, float time) { return time >= 0 && time >= start && time < start + duration; }

        // Magic circle appear / vanish lengths (seconds): proportional with a cap, shrunk so that appear + vanish never exceed the duration.
        public static void CircleTimes(float duration, out float appear, out float vanish)
        {
            appear = Mathf.Min(.3f * duration, .6f); vanish = Mathf.Min(.3f * duration, .8f);
            float sum = appear + vanish;
            if (sum > duration) { appear *= duration / sum; vanish *= duration / sum; }
        }

        public struct CircleState { public float alpha, reveal, scale, angle; }

        // alpha = overall envelope, reveal = 0..1 sweep of the drawn angle (appear), scale = pop factor of the pattern, angle = base rotation (radians).
        public static CircleState Circle(float start, float duration, float motion, float expansion, float time)
        {
            float appear, vanish; CircleTimes(duration, out appear, out vanish);
            float age = Mathf.Clamp(time - start, 0, duration);
            float a = appear > 0 ? Smooth(0, appear, age) : 1;
            float v = vanish > 0 ? 1 - Smooth(duration - vanish, duration, age) : 1;
            return new CircleState { alpha = a * v, reveal = a, scale = 1 - expansion * .35f * (1 - a) + expansion * .35f * (1 - v), angle = motion * age * 2 * Mathf.PI };
        }

        public static float RippleGap(float motion) { return RippleGapBase + RippleGapRange * Mathf.Clamp01(motion); }

        // Ring i of a ripple at progress p (0..1 over the duration). Returns false while the ring is not alive.
        public static bool Ring(int i, int count, float motion, float expansion, float p, out float radius, out float alpha, out float width)
        {
            float gap = RippleGap(motion), life = 1 - gap * (count - 1);
            float q = (p - i * gap) / life;
            radius = alpha = width = 0;
            if (q < 0 || q > 1) return false;
            float ease = 1 - (1 - q) * (1 - q);
            radius = expansion * ease;
            alpha = Mathf.Pow(1 - q, 1.5f) * Smooth(0, .1f, q);
            width = .03f + .03f * q;
            return true;
        }

        // Ripple brightness at disc radius r (0..1) and progress p, before colour / intensity / opacity. Core line plus a soft halo, summed over the rings.
        public static float RippleValue(int count, float motion, float expansion, float p, float r)
        {
            float sum = 0;
            for (int i = 0; i < count; i++)
            {
                float radius, alpha, width;
                if (!Ring(i, count, motion, expansion, p, out radius, out alpha, out width)) continue;
                float d = Mathf.Abs(r - radius);
                float core = 1 - Smooth(0, width, d);
                float halo = .35f * (float)System.Math.Exp(-(d * d) / (width * width * 9));
                sum += alpha * (core + halo);
            }
            return Mathf.Clamp01(sum) * (1 - Smooth(.9f, 1, r));
        }

        // Overall alpha envelope of an event at `time` (0 when inactive). Ripple: peak ring value is applied per pixel, so this is only the gate.
        public static float Envelope(LyricSpatialFxEvent e, float start, float duration, float time)
        {
            if (!Active(start, duration, time)) return 0;
            if (e.type == LyricSpatialFxType.MagicCircle) return Circle(start, duration, e.motion, e.expansion, time).alpha * e.opacity;
            return e.opacity;
        }
    }

    // Dedicated demo data (no EPHEMERA, no fonts): both effects, simultaneous, repeated, placed and rotated differently.
    public static class LyricSpatialFxDemoData
    {
        public const float DemoDuration = 12;

        public static List<LyricSpatialFxEvent> Create()
        {
            var list = new List<LyricSpatialFxEvent>();
            // 1. Ripple alone, floor plane (rotation X = 90).
            list.Add(new LyricSpatialFxEvent { label = "Ripple floor", type = LyricSpatialFxType.Ripple, start = .5f, duration = 2.5f, position = new Vector3(0, .02f, 1.2f), rotation = new Vector3(90, 0, 0), radius = 1.6f, count = 3, motion = .5f, expansion = .9f });
            // 2. Magic circle alone, upright behind the lyric.
            list.Add(new LyricSpatialFxEvent { label = "Circle back", type = LyricSpatialFxType.MagicCircle, start = 3.5f, duration = 4, position = new Vector3(0, 1.4f, 1.6f), rotation = new Vector3(0, 0, 0), radius = 1.1f, color = new Color(.85f, .55f, 1, 1), intensity = 2, count = 6, motion = .15f, expansion = .6f });
            // 3. Both at once (floor circle + ripple at the same spot, tilted).
            list.Add(new LyricSpatialFxEvent { label = "Circle floor", type = LyricSpatialFxType.MagicCircle, start = 7.5f, duration = 3.5f, position = new Vector3(0, .03f, 1), rotation = new Vector3(90, 0, 0), radius = 1.3f, color = new Color(1, .75f, .35f, 1), intensity = 2, count = 8, motion = -.2f, expansion = .5f });
            list.Add(new LyricSpatialFxEvent { label = "Ripple on circle", type = LyricSpatialFxType.Ripple, start = 7.8f, duration = 2.2f, position = new Vector3(0, .04f, 1), rotation = new Vector3(90, 0, 0), radius = 2.2f, color = new Color(1, .9f, .6f, 1), count = 4, motion = .3f, expansion = .85f });
            // 4. Repeated ripples at several times, different positions / tilt / colour / size.
            list.Add(new LyricSpatialFxEvent { label = "Ripple L", type = LyricSpatialFxType.Ripple, start = 9, duration = 1.8f, position = new Vector3(-.8f, 1.1f, 1.2f), rotation = new Vector3(0, 30, 0), radius = .7f, color = new Color(.5f, 1, .7f, 1), count = 2, motion = .6f, expansion = .8f });
            list.Add(new LyricSpatialFxEvent { label = "Ripple R", type = LyricSpatialFxType.Ripple, start = 9.8f, duration = 1.8f, position = new Vector3(.8f, 1.1f, 1.2f), rotation = new Vector3(0, -30, 0), radius = .7f, color = new Color(1, .5f, .6f, 1), count = 2, motion = .6f, expansion = .8f });
            return list;
        }
    }
}
