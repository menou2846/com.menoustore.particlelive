using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace LyricParticleLive
{
    // Lyric Glow / Color / Outline Foundation (Phase D3B-1), Unity-independent. Per-line and per-character colour, glow (soft halo + white core), outline and
    // a glow envelope on the shared _SongTime axis. It only decides HOW a glyph is drawn; WHERE it rests is Typography Layout (D3A) and is never touched here.
    // The result is baked into the existing GPU lyric glyph data (colour texel + 6 extra texels), so no Renderer, Material, GameObject, Particle System
    // or script is added. Without a visual entry a glyph is written and drawn exactly as before.
    //
    // Units: haloWidth / outlineWidth are in "em" = mesh units (1 = the glyph's font size, 64px of the atlas), so a glyph scaled by an emphasis or a giant
    // layout gets a proportionally larger halo. Times are seconds on the output axis (relative to the glyph's own start / end).

    public enum LyricGlyphStyle { Normal = 0, Glow, Outline, OutlineGlow }

    // Per-character override on top of its line. Every field that is "multiplier = 1 / has* = false" leaves the line's value alone.
    [Serializable]
    public class LyricCharVisual
    {
        public int index;                              // character index in the line text (the same index D3A emphasis uses)
        public bool hasColor;
        public Color color = Color.white;              // RGBA, each 0..1 (replaces the line colour; alpha replaces the line alpha)
        public float glowMultiplier = 1, haloWidthMultiplier = 1, opacityMultiplier = 1, flashMultiplier = 1;
        public bool hasStyle;
        public LyricGlyphStyle style = LyricGlyphStyle.Glow;
        public LyricCharVisual Copy() { return (LyricCharVisual)MemberwiseClone(); }
        public bool IsDefault { get { return !hasColor && !hasStyle && glowMultiplier == 1 && haloWidthMultiplier == 1 && opacityMultiplier == 1 && flashMultiplier == 1; } }
    }

    // Visual of ONE lyric line, keyed (like the typography layout) by the track's index in LyricPerformance.tracks and the line index in that track's song.
    // The LyricSong itself is never changed. All defaults reproduce the legacy drawing.
    [Serializable]
    public class LyricLineVisual
    {
        public int trackIndex, lineIndex;
        public LyricGlyphStyle style = LyricGlyphStyle.Normal;
        public bool hasColor;
        public Color color = Color.white;              // RGBA 0..1; replaces the song / character style colour (brightness still applies)
        public float opacity = 1;                      // 0..1, multiplies the alpha of the glyph and of its halo
        public float glow;                             // Glow Intensity: overall halo strength (0 = no halo). Used by the Glow / OutlineGlow styles
        public float core = 1;                         // Core Intensity: HDR gain of the glyph itself (> 1 feeds the world's Bloom, if there is one)
        public float halo = 1;                         // Halo Intensity: strength of the halo layer relative to Glow Intensity
        public float haloWidth = .25f;                 // Halo Width in em: how far the halo reaches out of the glyph
        public float coreWhite;                        // 0..1: glyph body mixed to white (white core inside a coloured halo)
        public float fillOpacity = 1;                  // 0..1: opacity of the filled body (Outline styles: 0 = outline only)
        public float outlineWidth = .02f;              // em, drawn INSIDE the glyph edge so size / position never change
        public bool hasOutlineColor;
        public Color outlineColor = Color.white;
        public float glowDelay;                        // s after the glyph's start, when the glow begins
        public float glowIn;                           // s fade-in; 0 = as long as the glyph's own entrance
        public float glowEnd;                          // s relative to the glyph's end when the glow starts to fade (may be negative)
        public float glowOut;                          // s fade-out; 0 = until the glyph is gone
        public float flash;                            // extra glow at the moment the glyph has appeared, settling to the static glow
        public float flashSeconds = .4f;               // settle time of the flash
        public List<LyricCharVisual> chars = new List<LyricCharVisual>();

        public LyricLineVisual Copy()
        {
            var c = (LyricLineVisual)MemberwiseClone();
            c.chars = chars == null ? new List<LyricCharVisual>() : chars.Select(e => e == null ? null : e.Copy()).ToList();
            return c;
        }

        public bool IsDefault
        {
            get
            {
                return style == LyricGlyphStyle.Normal && !hasColor && opacity == 1 && glow == 0 && flash == 0 && coreWhite == 0 && core == 1 && fillOpacity == 1
                    && (chars == null || chars.All(e => e == null || e.IsDefault));
            }
        }
    }

    // Resolved, validated values of one glyph exactly as they are written into the data texture (see LyricGpuFormat, texels 12..17).
    public sealed class LyricGpuVisual
    {
        public int style;
        public float glow, core = 1, halo = 1, haloWidth, coreWhite, fillOpacity = 1, outlineWidth;
        public Color outlineColor = Color.white;           // rgb with the glyph's brightness applied
        public float glowDelay, glowIn, glowEnd, glowOut, flash, flashSeconds = .4f;

        public bool NeedsHalo { get { return haloWidth > 0 && halo > 0 && (glow > 0 || flash > 0); } }
        public bool NeedsOutline { get { return style >= (int)LyricGlyphStyle.Outline && outlineWidth > 0; } }
        // The quad must reach as far out as the halo so the glow never gets cut by the quad edge (taps never reach further than haloWidth).
        public float Pad { get { return NeedsHalo ? haloWidth : 0; } }
    }

    public static class LyricVisualParams
    {
        public const int MaxLines = 512, MaxChars = 64;
        public const float MaxGlow = 4, MaxCore = 8, MaxHalo = 4, MaxHaloWidth = 1, MaxOutlineWidth = .06f, MaxFlash = 8, MaxTime = 60, MinFlashSeconds = .02f;
        public const float FarMass = .35f, NearRadius = .07f;   // halo = near field (sampled, <= NearRadius em) screened with a far cloud (analytic, FarMass at its peak); the shader uses the same values
        public const int NearTaps = 20;
        public const float HaloAlpha = .25f;               // how much of the halo occludes what is behind it (0 = purely additive); GpuLyric.shader uses the same value
        public static readonly string[] StyleNames = { "Normal", "Glow", "Outline", "Outline + Glow" };

        static bool Bad(float v) { return float.IsNaN(v) || float.IsInfinity(v); }
        static bool BadColor(Color c) { return Bad(c.r) || Bad(c.g) || Bad(c.b) || Bad(c.a) || c.r < 0 || c.r > 1 || c.g < 0 || c.g > 1 || c.b < 0 || c.b > 1 || c.a < 0 || c.a > 1; }
        static void Range(float v, float min, float max, string name, string label, List<string> errors)
        {
            if (Bad(v) || v < min || v > max) errors.Add(label + name + "は " + min.ToString("0.###") + "〜" + max.ToString("0.###") + " にしてください。");
        }

        public static void ValidateLine(LyricLineVisual l, string label, List<string> errors)
        {
            if (l == null) { errors.Add(label + "設定がありません。"); return; }
            if (l.trackIndex < 0 || l.lineIndex < 0) errors.Add(label + "トラック・行の番号が不正です。");
            if (!Enum.IsDefined(typeof(LyricGlyphStyle), l.style)) errors.Add(label + "表示スタイルが不正です。");
            if (BadColor(l.color) || BadColor(l.outlineColor)) errors.Add(label + "色のRGBAは 0〜1 にしてください。");
            Range(l.opacity, 0, 1, "不透明度", label, errors);
            Range(l.glow, 0, MaxGlow, "Glow Intensity", label, errors);
            Range(l.core, 0, MaxCore, "Core Intensity", label, errors);
            Range(l.halo, 0, MaxHalo, "Halo Intensity", label, errors);
            Range(l.haloWidth, 0, MaxHaloWidth, "Halo Width", label, errors);
            Range(l.coreWhite, 0, 1, "White Core", label, errors);
            Range(l.fillOpacity, 0, 1, "Fill Opacity", label, errors);
            Range(l.outlineWidth, 0, MaxOutlineWidth, "Outline Width", label, errors);
            Range(l.glowDelay, 0, MaxTime, "発光開始", label, errors);
            Range(l.glowIn, 0, MaxTime, "発光フェードイン", label, errors);
            Range(l.glowEnd, -MaxTime, MaxTime, "発光終了", label, errors);
            Range(l.glowOut, 0, MaxTime, "発光フェードアウト", label, errors);
            Range(l.flash, 0, MaxFlash, "Flash", label, errors);
            Range(l.flashSeconds, MinFlashSeconds, 10, "Flash時間", label, errors);
            if (l.chars == null) { errors.Add(label + "文字設定のリストがありません。"); return; }
            if (l.chars.Count > MaxChars) errors.Add(label + "文字単位の設定が多すぎます（最大 " + MaxChars + "）。");
            var seen = new HashSet<int>();
            foreach (var c in l.chars)
            {
                if (c == null) { errors.Add(label + "文字設定が空です。"); continue; }
                if (c.index < 0) errors.Add(label + "文字番号が不正です。");
                else if (!seen.Add(c.index)) errors.Add(label + (c.index + 1) + "文字目の設定が重複しています。");
                if (BadColor(c.color)) errors.Add(label + (c.index + 1) + "文字目の色のRGBAは 0〜1 にしてください。");
                if (!Enum.IsDefined(typeof(LyricGlyphStyle), c.style)) errors.Add(label + (c.index + 1) + "文字目の表示スタイルが不正です。");
                Range(c.glowMultiplier, 0, 8, "文字のGlow倍率", label, errors);
                Range(c.haloWidthMultiplier, 0, 4, "文字のHalo Width倍率", label, errors);
                Range(c.opacityMultiplier, 0, 1, "文字の不透明度倍率", label, errors);
                Range(c.flashMultiplier, 0, 8, "文字のFlash倍率", label, errors);
            }
        }

        // Resolves one glyph. `brightness` is the character style's brightness (kept applied to the colour exactly like the legacy path),
        // `baseColor` its colour. Returns the visual and writes the final glyph colour (rgb already x brightness, a = alpha x opacity).
        public static LyricGpuVisual Resolve(LyricLineVisual line, LyricCharVisual ch, Color baseColor, float brightness, float enter, float scatterTime, out Color finalColor, out bool clampedEnd)
        {
            var color = line.hasColor ? line.color : baseColor;
            if (ch != null && ch.hasColor) color = ch.color;
            var style = ch != null && ch.hasStyle ? ch.style : line.style;
            float opacity = line.opacity * (ch == null ? 1 : ch.opacityMultiplier);
            finalColor = new Color(color.r * brightness, color.g * brightness, color.b * brightness, color.a * opacity);

            bool glows = style == LyricGlyphStyle.Glow || style == LyricGlyphStyle.OutlineGlow;
            bool outlines = style == LyricGlyphStyle.Outline || style == LyricGlyphStyle.OutlineGlow;
            var oc = line.hasOutlineColor ? line.outlineColor : color;
            var v = new LyricGpuVisual
            {
                style = (int)style,
                glow = glows ? line.glow * (ch == null ? 1 : ch.glowMultiplier) : 0,
                core = line.core, halo = line.halo, coreWhite = line.coreWhite,
                haloWidth = glows ? line.haloWidth * (ch == null ? 1 : ch.haloWidthMultiplier) : 0,
                fillOpacity = line.fillOpacity,
                outlineWidth = outlines ? line.outlineWidth : 0,
                outlineColor = new Color(oc.r * brightness, oc.g * brightness, oc.b * brightness, 1),
                flash = glows ? line.flash * (ch == null ? 1 : ch.flashMultiplier) : 0, flashSeconds = line.flashSeconds,
                glowDelay = line.glowDelay,
                glowIn = line.glowIn > 0 ? line.glowIn : Mathf.Max(enter, .02f)          // 0 = follow the glyph's own entrance
            };
            // The glow must be over when the glyph is gone (the shader freezes the pose at end + scatterTime). Fade-out 0 = until it is gone.
            float end = Mathf.Min(line.glowEnd, scatterTime);
            clampedEnd = end != line.glowEnd;
            float room = Mathf.Max(0, scatterTime - end);
            float fadeOut = line.glowOut > 0 ? Mathf.Min(line.glowOut, room) : room;
            v.glowEnd = end; v.glowOut = Mathf.Max(fadeOut, .02f);
            if (v.glowEnd + v.glowOut > scatterTime) v.glowEnd = scatterTime - v.glowOut;
            return v;
        }
    }

    // CPU reference of the glow part of GpuLyric.shader (vertex envelope + fragment composition). Same-named functions exist in the shader.
    public struct LyricGlowState { public float glow, coreGain, flash; }

    public static class LyricGlowEval
    {
        static float Saturate(float x) { return Mathf.Clamp01(x); }

        // Vertex side. `songTime` is the raw _SongTime; the pose time is clamped like LyricGpuEval.Evaluate. Deterministic: depends on (glyph, songTime) only.
        public static LyricGlowState Envelope(LyricGpuGlyph g, float songTime)
        {
            var s = new LyricGlowState { glow = 0, coreGain = 1, flash = 0 };
            var v = g.visual;
            if (v == null) return s;
            float time = Mathf.Min(songTime, g.end + g.scatterTime);
            float age = time - g.start;
            float enter = Mathf.Min(g.enter, g.end - g.start);
            float intro = Saturate(age / enter);
            float fin = Saturate((time - (g.start + v.glowDelay)) / Mathf.Max(v.glowIn, 1e-4f));
            float fout = 1 - Saturate((time - (g.end + v.glowEnd)) / Mathf.Max(v.glowOut, 1e-4f));
            float env = fin * fout;
            float fa = Saturate((age - enter) / Mathf.Max(v.flashSeconds, 1e-4f));
            float flash = v.flash * intro * (1 - fa) * (1 - fa);
            float live = songTime < g.end + g.scatterTime ? 1 : 0;
            s.glow = (v.glow * env + flash) * v.halo * live * g.color.a;
            s.coreGain = v.core + flash;
            s.flash = flash;
            return s;
        }

        // Is the glyph drawn at all? (legacy rule, plus a glow that outlives the fade of the glyph body)
        public static bool Hidden(LyricGpuGlyph g, LyricGpuPose pose, float songTime)
        {
            return !(LyricGpuEval.Alpha(g, pose) > .0001f || Envelope(g, songTime).glow > .0001f);
        }

        public static float HaloShape(float blur) { float t = Saturate(blur / .5f); return t * t * (3 - 2 * t); }

        // Near field of the halo (D3B-1.1): NearTaps taps on an area-uniform golden-angle disc of radius rn (em), weight (1 - u)^2. Offsets in em.
        public static void NearTap(int k, float rn, out float dx, out float dy, out float weight)
        {
            float u = (k + .5f) / LyricVisualParams.NearTaps, a = k * 2.399963229728653f, r = rn * Mathf.Sqrt(u);
            dx = Mathf.Cos(a) * r; dy = Mathf.Sin(a) * r; weight = (1 - u) * (1 - u);
        }

        // Weighted mean of `coverage` (glyph coverage at an offset in em from the pixel, 0 outside the glyph rectangle) over the near disc.
        public static float NearBlur(Func<float, float, float> coverage, float rn)
        {
            float sum = 0, wsum = 0;
            for (int k = 0; k < LyricVisualParams.NearTaps; k++)
            {
                float dx, dy, w; NearTap(k, rn, out dx, out dy, out w);
                sum += w * coverage(dx, dy); wsum += w;
            }
            return sum / wsum;
        }

        // Far field: compact elliptical bump (1 - t^2)^2 centred on the glyph rectangle (ink size inkW x inkH em), zero exactly haloWidth beyond it.
        // (ex, ey) = the pixel's offset from the rectangle centre in em.
        public static float FarCloud(float ex, float ey, float inkW, float inkH, float haloWidth)
        {
            float qx = ex / (inkW / 2 + haloWidth), qy = ey / (inkH / 2 + haloWidth);
            float t = Saturate(qx * qx + qy * qy);
            return (1 - t) * (1 - t);
        }

        public static float HaloMix(float near, float cloud) { return 1 - (1 - HaloShape(near)) * (1 - cloud * LyricVisualParams.FarMass); }

        // Fragment side: premultiplied output (rgb already multiplied by its coverage, a = occlusion) of one pixel.
        // cover = glyph coverage (0 outside the glyph rect), near = NearBlur of the coverage, cloud = FarCloud, band = inner outline band (0 without outline).
        public static Color Compose(LyricGpuVisual v, Color glyphColor, LyricGlowState s, float cover, float near, float cloud, float band)
        {
            float alpha = glyphColor.a;
            bool outlined = v.NeedsOutline;
            float fillCover = outlined ? cover * Mathf.Lerp(v.fillOpacity, 1, band) : cover * v.fillOpacity;
            var body = new Vector3(glyphColor.r, glyphColor.g, glyphColor.b) * s.coreGain;
            body = Vector3.Lerp(body, new Vector3(s.coreGain, s.coreGain, s.coreGain), v.coreWhite);
            if (outlined) body = Vector3.Lerp(body, new Vector3(v.outlineColor.r, v.outlineColor.g, v.outlineColor.b) * s.coreGain, band);
            float fillA = fillCover * alpha;
            float haloA = v.NeedsHalo ? Mathf.Min(HaloMix(near, cloud) * s.glow, 2) * (1 - fillCover) : 0;
            var rgb = body * fillA + new Vector3(glyphColor.r, glyphColor.g, glyphColor.b) * haloA;
            return new Color(rgb.x, rgb.y, rgb.z, Saturate(fillA + haloA * LyricVisualParams.HaloAlpha));
        }
    }

    // Applies a LyricVisualSettings entry to the glyphs of one line during LyricGpuLayout (LayoutLine). Pure.
    public sealed class LyricVisualContext
    {
        readonly Dictionary<string, LyricLineVisual> entries = new Dictionary<string, LyricLineVisual>();

        public static LyricVisualContext Create(LyricVisualSettings settings)
        {
            if (settings == null) return null;
            var errors = settings.Validate();
            if (errors.Count > 0) throw new InvalidOperationException("ビジュアル設定が不正です：\n" + string.Join("\n", errors.ToArray()));
            var c = new LyricVisualContext();
            foreach (var l in settings.lines) if (l != null) c.entries[l.trackIndex + "/" + l.lineIndex] = l;
            return c;
        }

        public LyricLineVisual Entry(int trackIndex, int lineIndex)
        {
            LyricLineVisual e;
            return entries.TryGetValue(trackIndex + "/" + lineIndex, out e) && !e.IsDefault ? e : null;
        }

        public static void CheckChars(LyricLineVisual entry, int lineLength, string label)
        {
            foreach (var c in entry.chars) if (c != null && c.index >= lineLength) throw new InvalidOperationException(label + (c.index + 1) + "文字目の色・発光設定は、行の文字数（" + lineLength + "）を超えています。");
        }

        public static LyricCharVisual Char(LyricLineVisual entry, int index)
        {
            foreach (var c in entry.chars) if (c != null && c.index == index) return c;
            return null;
        }

        // Bakes the visual into the glyph: colour, resolved values and the quad padding the halo needs.
        public static bool Apply(LyricGpuGlyph g, LyricLineVisual entry, Color baseColor, float brightness)
        {
            Color final; bool clamped;
            g.visual = LyricVisualParams.Resolve(entry, Char(entry, g.character), baseColor, brightness, g.enter, g.scatterTime, out final, out clamped);
            g.color = final;
            g.pad = g.visual.Pad;
            return clamped;
        }
    }
}
