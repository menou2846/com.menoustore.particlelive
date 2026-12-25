using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using UnityEngine;

namespace LyricParticleLive
{
    // Lyric Spatial Composition / Typography Layout (Phase D3A), Unity-independent. Free 3D placement of whole lyric lines around a configurable
    // stage centre (the avatar's assumed position): top, left / right, vertical writing, diagonal, giant background, foreground, layered.
    // It only decides WHERE each line's characters rest. The result is baked into the existing GPU lyric glyph data (rest / scale / rotation / move),
    // so no Renderer, Material, GameObject or script is added, and a line without a layout entry is laid out exactly as before.
    //
    // Coordinates ("live space"): the world-fixed live origin, avatar at the stage centre, the AUDIENCE on +Z (the avatar faces +Z), +Y up.
    // "Left" / "Right" are as the audience sees them: screen-left = +X, screen-right = -X. A line's default orientation faces the audience
    // (Y 180 degrees); `rotation` is applied on top of that. LyricGpuLayout converts live space to the lyric root's own frame.

    public enum LyricLayoutPreset { Default = 0, TopCenter, Left, Right, Alternate, VerticalLeft, VerticalRight, Diagonal, BackgroundGiant, ForegroundEmphasis, Layered }
    public enum LyricAlignment { Center = 0, Start, End }
    public enum LyricAvatarOverlap { Auto = 0, Avoid, Soft, Dramatic }
    public enum LyricDepthLayer { Auto = 0, Foreground, Mid, Background }
    public enum LyricSide { Auto = 0, Left, Right }

    [Serializable]
    public class LyricCharEmphasis
    {
        public int index;
        public float scale = 1.5f;
        public LyricCharEmphasis Copy() { return (LyricCharEmphasis)MemberwiseClone(); }
    }

    // Layout of ONE lyric line. Keyed by the track's index in LyricPerformance.tracks and the line index in that track's LyricSong.
    // The LyricSong itself is never changed.
    [Serializable]
    public class LyricLineLayout
    {
        public int trackIndex, lineIndex;
        public LyricLayoutPreset preset = LyricLayoutPreset.Default;
        public LyricSide side = LyricSide.Auto;                       // Left / Right / Alternate / Diagonal: overrides the automatic side
        public LyricAvatarOverlap overlap = LyricAvatarOverlap.Auto;
        public LyricDepthLayer depth = LyricDepthLayer.Auto;
        public LyricAlignment alignment = LyricAlignment.Center;
        public float scale = 1;                                       // x the preset's base scale (or absolute with scaleOverride)
        public bool scaleOverride;
        public bool positionOverride;                                 // manual: `position` is the anchor point in live space (wins over the preset)
        public Vector3 position;
        public bool rotationOverride;                                 // manual: `rotation` replaces the preset's rotation
        public Vector3 rotation;                                      // Euler degrees on top of the audience-facing orientation
        public bool spacingOverride;
        public float charSpacing;                                     // m, between characters (song-local units); used when spacingOverride
        public List<LyricCharEmphasis> emphasis = new List<LyricCharEmphasis>();
        public bool echoEnabled;                                      // 2.1 Echo Typography: faint display-only copies of this line (off = the copies are kept but not drawn)
        public List<LyricEchoCopy> echoes = new List<LyricEchoCopy>();

        public LyricLineLayout Copy()
        {
            var c = (LyricLineLayout)MemberwiseClone();
            c.emphasis = emphasis == null ? new List<LyricCharEmphasis>() : emphasis.Select(e => e == null ? null : e.Copy()).ToList();
            c.echoes = echoes == null ? new List<LyricEchoCopy>() : echoes.Select(e => e == null ? null : e.Copy()).ToList();
            return c;
        }
        public bool HasEcho { get { return echoEnabled && echoes != null && echoes.Count > 0; } }
        public string EchoText
        {
            get
            {
                int n = echoes == null ? 0 : echoes.Count;
                if (n == 0) return "なし";
                if (!echoEnabled) return "OFF（" + n + "個保持）";
                return string.Join(" / ", echoes.Select(e => e == null ? "?" : e.Summary()).ToArray());
            }
        }
        public bool IsDefault { get { return preset == LyricLayoutPreset.Default && !positionOverride && !rotationOverride && !scaleOverride && !spacingOverride && scale == 1 && (emphasis == null || emphasis.Count == 0) && !echoEnabled && (echoes == null || echoes.Count == 0); } }
    }

    // The stage: where the avatar is assumed to stand, and the distances the presets use. All in live space, metres.
    [Serializable]
    public class LyricStageComposition
    {
        public Vector3 center = new Vector3(0, 0, 0);       // feet / floor point under the avatar
        public float avatarHeight = 1.6f, avatarRadius = .35f;
        public float topGap = .3f, sideGap = .35f, sideHeight = .6f;   // sideHeight: fraction of the avatar height
        public float midDistance = .6f, frontDistance = 1.3f, backDistance = 1.8f;
        public float diagonalAngle = 18;                      // degrees, rising towards the chosen side
        public float stackStep = .9f;                         // Layered: vertical spacing as a fraction of a line's height

        public Vector3 BodyCenter { get { return new Vector3(center.x, center.y + avatarHeight * .55f, center.z); } }
    }

    // One line's resolved composition (live space).
    public sealed class LyricLinePlacement
    {
        public LyricLineLayout layout;
        public LyricLayoutPreset preset;
        public bool vertical;
        public Vector3 center;           // centre of the line's box, live space
        public Vector3 euler;            // rotation on top of the audience-facing orientation
        public float scale;              // relative size factor (1 = the size the track gives the line)
        public LyricDepthLayer layer;
        public LyricAvatarOverlap overlap;
        public LyricSide side;
        public string note;
    }

    // 3x3 rotation matrix with Unity's Euler convention (Z, then X, then Y; degrees). Independent of the stub / real Quaternion.
    public struct LyricMat3
    {
        public float m00, m01, m02, m10, m11, m12, m20, m21, m22;
        public static LyricMat3 Identity { get { return new LyricMat3 { m00 = 1, m11 = 1, m22 = 1 }; } }

        public static LyricMat3 FromEuler(Vector3 deg)
        {
            float x = deg.x * Mathf.Deg2Rad, y = deg.y * Mathf.Deg2Rad, z = deg.z * Mathf.Deg2Rad;
            float sx = Mathf.Sin(x), cx = Mathf.Cos(x), sy = Mathf.Sin(y), cy = Mathf.Cos(y), sz = Mathf.Sin(z), cz = Mathf.Cos(z);
            return new LyricMat3
            {
                m00 = cy * cz + sy * sx * sz, m01 = -cy * sz + sy * sx * cz, m02 = sy * cx,
                m10 = cx * sz, m11 = cx * cz, m12 = -sx,
                m20 = -sy * cz + cy * sx * sz, m21 = sy * sz + cy * sx * cz, m22 = cy * cx
            };
        }

        public static LyricMat3 operator *(LyricMat3 a, LyricMat3 b)
        {
            return new LyricMat3
            {
                m00 = a.m00 * b.m00 + a.m01 * b.m10 + a.m02 * b.m20, m01 = a.m00 * b.m01 + a.m01 * b.m11 + a.m02 * b.m21, m02 = a.m00 * b.m02 + a.m01 * b.m12 + a.m02 * b.m22,
                m10 = a.m10 * b.m00 + a.m11 * b.m10 + a.m12 * b.m20, m11 = a.m10 * b.m01 + a.m11 * b.m11 + a.m12 * b.m21, m12 = a.m10 * b.m02 + a.m11 * b.m12 + a.m12 * b.m22,
                m20 = a.m20 * b.m00 + a.m21 * b.m10 + a.m22 * b.m20, m21 = a.m20 * b.m01 + a.m21 * b.m11 + a.m22 * b.m21, m22 = a.m20 * b.m02 + a.m21 * b.m12 + a.m22 * b.m22
            };
        }

        public LyricMat3 Transpose() { return new LyricMat3 { m00 = m00, m01 = m10, m02 = m20, m10 = m01, m11 = m11, m12 = m21, m20 = m02, m21 = m12, m22 = m22 }; }

        public Vector3 Apply(Vector3 v) { return new Vector3(m00 * v.x + m01 * v.y + m02 * v.z, m10 * v.x + m11 * v.y + m12 * v.z, m20 * v.x + m21 * v.y + m22 * v.z); }

        // Inverse of FromEuler (x in -90..90). At gimbal lock z is set to 0.
        public Vector3 ToEuler()
        {
            float sx = Mathf.Clamp(-m12, -1, 1);
            float x = (float)Math.Asin(sx), y, z;
            if (Math.Abs(m12) < .999999f) { y = (float)Math.Atan2(m02, m22); z = (float)Math.Atan2(m10, m11); }
            else { z = 0; y = (float)Math.Atan2(-m20, m00); }
            return new Vector3(x / Mathf.Deg2Rad, y / Mathf.Deg2Rad, z / Mathf.Deg2Rad);
        }
    }

    // Allowed values per setting: the single source for Validate, the editor and the table a future AI Director can read.
    public static class LyricTypographyParams
    {
        public const int MaxLines = 512, MaxEmphasis = 64;
        public const float MinScale = .05f, MaxScale = 50, MinEmphasis = .5f, MaxEmphasisScale = 4, MaxSpacing = 2, MaxCoordinate = 1000, SoftEmphasis = 2.5f;

        public static readonly string[] PresetIds = { "default", "topCenter", "left", "right", "alternate", "verticalLeft", "verticalRight", "diagonal", "backgroundGiant", "foregroundEmphasis", "layered" };
        public static readonly string[] OverlapIds = { "auto", "avoid", "soft", "dramatic" };
        public static readonly string[] DepthIds = { "auto", "foreground", "mid", "background" };
        public static readonly string[] AlignmentIds = { "center", "start", "end" };
        public static readonly string[] SideIds = { "auto", "left", "right" };

        // Presets that lay the characters out downwards instead of along the reading direction.
        public static bool IsVertical(LyricLayoutPreset p) { return p == LyricLayoutPreset.VerticalLeft || p == LyricLayoutPreset.VerticalRight; }

        // Size multiplier each preset starts from (the line's `scale` multiplies it).
        public static float BaseScale(LyricLayoutPreset p)
        {
            return p == LyricLayoutPreset.BackgroundGiant ? 4f : p == LyricLayoutPreset.ForegroundEmphasis ? 1.5f : 1f;
        }

        // Overlap mode a preset uses when the line says Auto. Composition rules, not an occlusion test.
        public static LyricAvatarOverlap DefaultOverlap(LyricLayoutPreset p)
        {
            switch (p)
            {
                case LyricLayoutPreset.Diagonal: case LyricLayoutPreset.Layered: return LyricAvatarOverlap.Soft;
                case LyricLayoutPreset.BackgroundGiant: case LyricLayoutPreset.ForegroundEmphasis: return LyricAvatarOverlap.Dramatic;
                default: return LyricAvatarOverlap.Avoid;
            }
        }

        // 0 = keep clear of the avatar, 1 = centred on the avatar.
        public static float OverlapFraction(LyricAvatarOverlap o) { return o == LyricAvatarOverlap.Soft ? .5f : o == LyricAvatarOverlap.Dramatic ? 1f : 0f; }

        public static LyricDepthLayer DefaultLayer(LyricLayoutPreset p)
        {
            return p == LyricLayoutPreset.BackgroundGiant ? LyricDepthLayer.Background : p == LyricLayoutPreset.ForegroundEmphasis ? LyricDepthLayer.Foreground : LyricDepthLayer.Mid;
        }

        static bool Finite(float f) { return !float.IsNaN(f) && !float.IsInfinity(f); }
        static bool Finite(Vector3 v) { return Finite(v.x) && Finite(v.y) && Finite(v.z); }
        static bool Within(Vector3 v, float limit) { return Math.Abs(v.x) <= limit && Math.Abs(v.y) <= limit && Math.Abs(v.z) <= limit; }

        public static void ValidateStage(LyricStageComposition s, List<string> errors)
        {
            if (s == null) { errors.Add("ステージ設定がありません。"); return; }
            if (!Finite(s.center) || !Within(s.center, MaxCoordinate)) errors.Add("ステージ中心の座標が不正です。");
            Range(errors, "アバターの高さ", s.avatarHeight, .3f, 4); Range(errors, "アバターの半径", s.avatarRadius, .05f, 2);
            Range(errors, "上の余白", s.topGap, 0, 10); Range(errors, "左右の余白", s.sideGap, 0, 10); Range(errors, "左右の高さ", s.sideHeight, 0, 1.2f);
            Range(errors, "中景の距離", s.midDistance, 0, 20); Range(errors, "前景の距離", s.frontDistance, 0, 20); Range(errors, "背景の距離", s.backDistance, 0, 20);
            Range(errors, "斜めの角度", s.diagonalAngle, -60, 60); Range(errors, "重なりの間隔", s.stackStep, .1f, 3);
        }

        static void Range(List<string> errors, string name, float v, float min, float max)
        {
            if (!Finite(v) || v < min || v > max) errors.Add(name + "は " + min.ToString("0.###", CultureInfo.InvariantCulture) + "〜" + max.ToString("0.###", CultureInfo.InvariantCulture) + " にしてください。");
        }

        // Range check of one line layout. `label` prefixes every message.
        public static void ValidateLine(LyricLineLayout l, string label, List<string> errors)
        {
            if (l == null) { errors.Add(label + "空の設定です。"); return; }
            if (l.trackIndex < 0 || l.lineIndex < 0) errors.Add(label + "トラック番号・行番号は0以上にしてください。");
            if (!Enum.IsDefined(typeof(LyricLayoutPreset), l.preset)) errors.Add(label + "不明なレイアウトです。");
            if (!Enum.IsDefined(typeof(LyricAvatarOverlap), l.overlap)) errors.Add(label + "不明な重なりモードです。");
            if (!Enum.IsDefined(typeof(LyricDepthLayer), l.depth)) errors.Add(label + "不明な奥行きレイヤーです。");
            if (!Enum.IsDefined(typeof(LyricAlignment), l.alignment)) errors.Add(label + "不明な配置揃えです。");
            if (!Enum.IsDefined(typeof(LyricSide), l.side)) errors.Add(label + "不明な左右指定です。");
            if (!Finite(l.scale) || l.scale < MinScale || l.scale > MaxScale) errors.Add(label + "Scaleは" + MinScale + "〜" + MaxScale + "にしてください。");
            if (!Finite(l.rotation) || !Within(l.rotation, 3600)) errors.Add(label + "回転が不正です。");
            if (!Finite(l.position) || !Within(l.position, MaxCoordinate)) errors.Add(label + "位置が不正です。");
            if (l.spacingOverride && (!Finite(l.charSpacing) || l.charSpacing < 0 || l.charSpacing > MaxSpacing)) errors.Add(label + "文字間隔は0〜" + MaxSpacing + "mにしてください。");
            if (l.echoes != null)
            {
                if (l.echoes.Count > LyricEchoCopy.MaxCopies) errors.Add(label + "Echoのコピーは最大 " + LyricEchoCopy.MaxCopies + " 個です。");
                foreach (var e in l.echoes)
                {
                    if (e == null) { errors.Add(label + "Echoに空の項目があります。"); continue; }
                    if (!Finite(e.offset) || !Within(e.offset, LyricEchoCopy.MaxOffset)) errors.Add(label + "Echoの位置は各軸 ±" + LyricEchoCopy.MaxOffset + "m 以内にしてください。");
                    if (!Finite(e.scale) || e.scale < LyricEchoCopy.MinScale || e.scale > LyricEchoCopy.MaxScale) errors.Add(label + "Echoの大きさは" + LyricEchoCopy.MinScale + "〜" + LyricEchoCopy.MaxScale + "にしてください。");
                    if (!Finite(e.delay) || e.delay < 0 || e.delay > LyricEchoCopy.MaxDelay) errors.Add(label + "Echoの遅れは0〜" + LyricEchoCopy.MaxDelay + "秒にしてください。");
                    if (!Finite(e.alpha) || e.alpha < 0 || e.alpha > LyricEchoCopy.MaxAlpha) errors.Add(label + "Echoの透明度は0〜" + LyricEchoCopy.MaxAlpha + "にしてください（主役より薄く）。");
                }
            }
            if (l.emphasis == null) { errors.Add(label + "強調文字の一覧がありません。"); return; }
            if (l.emphasis.Count > MaxEmphasis) errors.Add(label + "強調文字が多すぎます（最大 " + MaxEmphasis + "）。");
            var seen = new HashSet<int>();
            foreach (var e in l.emphasis)
            {
                if (e == null) { errors.Add(label + "強調文字に空の項目があります。"); continue; }
                if (e.index < 0) errors.Add(label + "強調文字の位置は0以上にしてください。");
                else if (!seen.Add(e.index)) errors.Add(label + "強調文字 " + e.index + " が重複しています。");
                if (!Finite(e.scale) || e.scale < MinEmphasis || e.scale > MaxEmphasisScale) errors.Add(label + "強調文字の倍率は" + MinEmphasis + "〜" + MaxEmphasisScale + "にしてください。");
            }
        }

        // What an AI Director may set later (D3A documents this only; mood/1 is not extended and nothing is applied automatically).
        public static string DescribeForDirector()
        {
            var c = CultureInfo.InvariantCulture; var sb = new StringBuilder();
            sb.Append("Typography Layout（D3A）で設定できる項目。mood/1 には未接続（将来Phase）。座標はライブ空間（アバター=ステージ中心、観客は+Z、Left/Rightは観客から見た向き）。\n");
            sb.Append("preset: " + string.Join(" | ", PresetIds) + "\n");
            sb.Append("overlap（アバターとの重なり）: " + string.Join(" | ", OverlapIds) + "（auto=プリセット既定。avoid=避ける / soft=一部重ねる / dramatic=大きく重ねる。構図の規則であり遮蔽判定ではない）\n");
            sb.Append("depth: " + string.Join(" | ", DepthIds) + "\nalignment: " + string.Join(" | ", AlignmentIds) + "\nside: " + string.Join(" | ", SideIds) + "\n");
            sb.Append("scale [" + MinScale.ToString("0.##", c) + " .. " + MaxScale.ToString("0.##", c) + "]  position / rotation（手動指定。自動配置より優先）[±" + MaxCoordinate + " / ±3600]\n");
            sb.Append("charSpacing [0 .. " + MaxSpacing + "] m\nemphasis[].index >= 0, scale [" + MinEmphasis + " .. " + MaxEmphasisScale + "]（" + SoftEmphasis + "を超えると警告）, 最大 " + MaxEmphasis + " 件/行\n");
            sb.Append("stage: center, avatarHeight [0.3 .. 4], avatarRadius [0.05 .. 2], topGap / sideGap [0 .. 10], midDistance / frontDistance / backDistance [0 .. 20], diagonalAngle [-60 .. 60]\n");
            sb.Append("1設定あたり最大 " + MaxLines + " 行。文字ごとの色・発光・輪郭はD3B。\n");
            return sb.ToString();
        }
    }

    // One character as the flow sees it (units: song-local metres, emphasis already applied).
    public struct LyricFlowChar { public float advance, cellW, cellH, inkCx, inkCy; }

    public sealed class LyricFlowResult
    {
        public Vector3[] offsets;         // rest position of every character in the line's own frame (box centre = origin)
        public float width, height;       // box extents in the same units
    }

    public static class LyricTypographyFlow
    {
        // Horizontal: characters advance along +x (the same arithmetic as the legacy layout). Vertical: one character per cell, downwards,
        // centred on the column axis. The box is centred on the origin either way.
        public static LyricFlowResult Layout(IList<LyricFlowChar> chars, bool vertical, float spacing)
        {
            int n = chars.Count;
            var r = new LyricFlowResult { offsets = new Vector3[n] };
            if (!vertical)
            {
                float width = 0, height = 0;
                for (int i = 0; i < n; i++) { width += chars[i].advance; if (i + 1 < n) width += spacing; height = Mathf.Max(height, chars[i].cellH); }
                float x = -width / 2;
                for (int i = 0; i < n; i++) { r.offsets[i] = new Vector3(x + chars[i].inkCx, chars[i].inkCy, 0); x += chars[i].advance + spacing; }
                r.width = width; r.height = height;
            }
            else
            {
                float total = 0, column = 0;
                for (int i = 0; i < n; i++) { total += chars[i].cellH; if (i + 1 < n) total += spacing; column = Mathf.Max(column, chars[i].cellW); }
                float y = total / 2;
                for (int i = 0; i < n; i++) { r.offsets[i] = new Vector3(0, y - chars[i].cellH / 2, 0); y -= chars[i].cellH + spacing; }
                r.width = column; r.height = total;
            }
            return r;
        }

        // Characters V1 keeps upright and unadjusted in vertical writing (punctuation, long-vowel mark, brackets, Latin letters / digits).
        public static bool IsVerticalSensitive(char c)
        {
            if (c >= '0' && c <= '9' || c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z') return true;
            return "、。，．・ー〜～…‥「」『』（）()[]{}-—―:;,.!?！？".IndexOf(c) >= 0;
        }
    }

    // A line's time window and identity, for the analysis of simultaneous lines.
    public struct LyricLineSlot { public int track, line; public float start, end; }

    public sealed class LyricTypographyAnalysis
    {
        readonly Dictionary<long, int> alternate = new Dictionary<long, int>(), rank = new Dictionary<long, int>(), size = new Dictionary<long, int>();
        static long Key(int t, int l) { return ((long)t << 32) | (uint)l; }
        public int AlternateIndex(int t, int l) { int v; return alternate.TryGetValue(Key(t, l), out v) ? v : 0; }
        public int LayerRank(int t, int l) { int v; return rank.TryGetValue(Key(t, l), out v) ? v : 0; }
        public int LayerGroupSize(int t, int l) { int v; return size.TryGetValue(Key(t, l), out v) ? v : 1; }

        // Alternate: per track, in line order, counting EVERY Alternate line (a manual side on one line never reshuffles the others).
        // Layered: lines whose time windows overlap form a stack; rank = order by (start, track, line).
        public static LyricTypographyAnalysis Build(IList<LyricLineLayout> layouts, IList<LyricLineSlot> slots)
        {
            var a = new LyricTypographyAnalysis();
            var slotOf = new Dictionary<long, LyricLineSlot>();
            foreach (var s in slots) slotOf[Key(s.track, s.line)] = s;
            var counters = new Dictionary<int, int>();
            foreach (var l in layouts.Where(x => x != null && x.preset == LyricLayoutPreset.Alternate).OrderBy(x => x.trackIndex).ThenBy(x => x.lineIndex))
            {
                int k; counters.TryGetValue(l.trackIndex, out k); counters[l.trackIndex] = k + 1;
                a.alternate[Key(l.trackIndex, l.lineIndex)] = k;
            }
            var layered = layouts.Where(x => x != null && x.preset == LyricLayoutPreset.Layered && slotOf.ContainsKey(Key(x.trackIndex, x.lineIndex)))
                .Select(x => slotOf[Key(x.trackIndex, x.lineIndex)]).OrderBy(s => s.start).ThenBy(s => s.track).ThenBy(s => s.line).ToList();
            foreach (var s in layered)
            {
                var members = layered.Where(o => o.start < s.end && s.start < o.end).ToList();   // includes s itself
                a.rank[Key(s.track, s.line)] = members.IndexOf(s); a.size[Key(s.track, s.line)] = members.Count;
            }
            return a;
        }
    }

    public static class LyricTypography
    {
        public const float ScreenRightX = -1;   // screen-right (audience) = -X, screen-left = +X

        // The orientation every line starts from: facing the audience on +Z. `euler` is applied on top.
        public static LyricMat3 LiveRotation(Vector3 euler) { return LyricMat3.FromEuler(new Vector3(0, 180, 0)) * LyricMat3.FromEuler(euler); }

        // Resolves the composition of one line. `extentW` / `extentH` = the line box in live-space metres at scale 1 (song-local extents x track scale),
        // flowed in the line's own direction (vertical lines: width = one column, height = the text length).
        public static LyricLinePlacement Place(LyricStageComposition st, LyricLineLayout e, LyricTypographyAnalysis an, float extentW, float extentH)
        {
            var p = new LyricLinePlacement { layout = e, preset = e.preset, vertical = LyricTypographyParams.IsVertical(e.preset) };
            var preset = e.preset == LyricLayoutPreset.Default ? LyricLayoutPreset.TopCenter : e.preset;
            p.overlap = e.overlap != LyricAvatarOverlap.Auto ? e.overlap : LyricTypographyParams.DefaultOverlap(preset);
            float f = LyricTypographyParams.OverlapFraction(p.overlap);

            // layer
            int rank = an == null ? 0 : an.LayerRank(e.trackIndex, e.lineIndex);
            if (e.depth != LyricDepthLayer.Auto) p.layer = e.depth;
            else if (preset == LyricLayoutPreset.Layered) p.layer = rank % 3 == 0 ? LyricDepthLayer.Background : rank % 3 == 1 ? LyricDepthLayer.Mid : LyricDepthLayer.Foreground;
            else p.layer = LyricTypographyParams.DefaultLayer(preset);
            float z = st.center.z + (p.layer == LyricDepthLayer.Foreground ? st.frontDistance : p.layer == LyricDepthLayer.Background ? -st.backDistance : st.midDistance);

            // size and rotation
            p.scale = e.scaleOverride ? e.scale : e.scale * LyricTypographyParams.BaseScale(preset);
            Vector3 euler = e.rotation;   // rotationOverride: this is the whole rotation; otherwise it is added to the preset's own (Diagonal)
            // side
            int alt = an == null ? 0 : an.AlternateIndex(e.trackIndex, e.lineIndex);
            LyricSide side = e.side;
            if (side == LyricSide.Auto)
                side = preset == LyricLayoutPreset.Left || preset == LyricLayoutPreset.VerticalLeft ? LyricSide.Left
                    : preset == LyricLayoutPreset.Right || preset == LyricLayoutPreset.VerticalRight || preset == LyricLayoutPreset.Diagonal ? LyricSide.Right
                    : preset == LyricLayoutPreset.Alternate ? (alt % 2 == 0 ? LyricSide.Left : LyricSide.Right) : LyricSide.Auto;
            p.side = side;
            float sign = side == LyricSide.Left ? 1 : -1;   // world +X = screen-left
            if (!e.rotationOverride && preset == LyricLayoutPreset.Diagonal) euler.z += (side == LyricSide.Right ? 1 : -1) * st.diagonalAngle;   // rises towards its side

            // box half extents (rotation about the viewing axis only)
            float w = extentW * p.scale, h = extentH * p.scale;
            float rz = euler.z * Mathf.Deg2Rad, cs = Mathf.Abs(Mathf.Cos(rz)), sn = Mathf.Abs(Mathf.Sin(rz));
            float ex = (w * cs + h * sn) / 2, ey = (w * sn + h * cs) / 2;

            var center = st.BodyCenter;
            float top = st.center.y + st.avatarHeight + st.topGap + ey;
            float torso = center.y;
            float bodyY = st.center.y + st.avatarHeight * st.sideHeight;
            float cx = st.center.x, cy;
            switch (preset)
            {
                case LyricLayoutPreset.TopCenter: cy = Mathf.Lerp(top, torso, f); break;
                case LyricLayoutPreset.Left: case LyricLayoutPreset.Right: case LyricLayoutPreset.Alternate: case LyricLayoutPreset.VerticalLeft: case LyricLayoutPreset.VerticalRight:
                    cx = st.center.x + sign * (st.avatarRadius + st.sideGap + ex) * (1 - f); cy = bodyY; break;
                case LyricLayoutPreset.Diagonal:
                    cx = st.center.x + sign * (st.avatarRadius + st.sideGap + ex) * (1 - f); cy = Mathf.Max(bodyY, st.center.y + st.avatarHeight * .75f); break;
                case LyricLayoutPreset.BackgroundGiant: case LyricLayoutPreset.ForegroundEmphasis: cy = Mathf.Lerp(top, torso, f); break;
                default: // Layered: stacked around the preset height, spread by the line's rank in its stack
                    {
                        cy = Mathf.Lerp(top, torso, f);
                        int n = an == null ? 1 : an.LayerGroupSize(e.trackIndex, e.lineIndex);
                        cy += ((n - 1) / 2f - rank) * 2 * ey * st.stackStep;
                        break;
                    }
            }
            var pos = new Vector3(cx, cy, z);
            if (e.positionOverride) pos = e.position;

            // alignment: the anchor is the point the line is aligned on (centre / start / end along its reading direction)
            bool anchored = e.positionOverride || preset == LyricLayoutPreset.TopCenter || preset == LyricLayoutPreset.BackgroundGiant || preset == LyricLayoutPreset.ForegroundEmphasis || preset == LyricLayoutPreset.Layered;
            if (anchored && e.alignment != LyricAlignment.Center)
            {
                var dir = LiveRotation(euler).Apply(p.vertical ? new Vector3(0, -1, 0) : new Vector3(1, 0, 0));
                float along = p.vertical ? h : w;
                pos = pos + dir * (along / 2 * (e.alignment == LyricAlignment.Start ? 1 : -1));
            }
            p.center = pos; p.euler = euler;
            return p;
        }
    }
}
