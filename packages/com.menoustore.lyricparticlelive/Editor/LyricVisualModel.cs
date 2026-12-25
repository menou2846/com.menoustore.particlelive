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

    // D3B-2 adds three small helpers around the lit glyph, all drawn by the same shader inside the glyph's own (padded) quad - no Particle System, Renderer or script:
    //  sparkle  - tiny twinkling stars around / over the glyph (a hashed cell grid evaluated per pixel, time = _SongTime)
    //  dissolve - on exit the glyph melts away through a noise threshold with a glowing rim, shedding drifting sparkle dust instead of the tile scatter
    //  mist     - the wide soft part of the halo is modulated by slow value noise, so it reads as haze and not as a round plate
    // They do not depend on the style (Normal / Glow / Outline), and a glyph without them is written and drawn exactly as in D3B-1.1.

    // D3B-3 (Bloom-first): the HDR core follows the glyph's state. Per line arriveBoost (while the glyph gathers), burstBoost (charging before the burst, then the
    // burst itself decaying), exitBoost (while it scatters / melts) add to the core gain; per character coreBoost (static) and boostMultiplier pick out the words that
    // shine more. stateDust adds small stars that flow in while the glyph gathers and fly out on the burst / exit. Same shader, same quad, no script.

    public enum LyricGlyphStyle { Normal = 0, Glow, Outline, OutlineGlow }

    // Per-character override on top of its line. Every field that is "multiplier = 1 / has* = false" leaves the line's value alone.
    [Serializable]
    public class LyricCharVisual
    {
        public int index;                              // character index in the line text (the same index D3A emphasis uses)
        public bool hasColor;
        public Color color = Color.white;              // RGBA, each 0..1 (replaces the line colour; alpha replaces the line alpha)
        public float glowMultiplier = 1, haloWidthMultiplier = 1, opacityMultiplier = 1, flashMultiplier = 1, sparkleMultiplier = 1;
        public float coreBoost;                        // D3B-3: static HDR gain added to the line's Core Intensity for this character (0..8)
        public float boostMultiplier = 1;              // D3B-3: scales the line's arrive / burst / exit boosts for this character (0..8)
        public bool hasStyle;
        public LyricGlyphStyle style = LyricGlyphStyle.Glow;
        public LyricCharVisual Copy() { return (LyricCharVisual)MemberwiseClone(); }
        public bool IsDefault { get { return !hasColor && !hasStyle && glowMultiplier == 1 && haloWidthMultiplier == 1 && opacityMultiplier == 1 && flashMultiplier == 1 && sparkleMultiplier == 1 && coreBoost == 0 && boostMultiplier == 1; } }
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
        public float sparkle;                          // D3B-2: 0..1 amount of twinkling sparkles around / over the glyph (0 = none)
        public float sparkleSize = .035f;              // em, radius of one sparkle
        public float sparkleSpeed = 1.2f;              // twinkles per second
        public float sparkleReach = .25f;              // em beyond the glyph rectangle where sparkles may appear (quad padding)
        public float dissolve;                         // D3B-2: 0..1 melt-away on exit instead of the tile scatter (0 = legacy exit), also scales the dust and the rim
        public float dissolveEdge = .18f;              // width of the noise band the glyph melts through
        public float dissolveDrift = .3f;              // em the dust rises while the glyph melts
        public float mist;                             // D3B-2: 0..1 patchiness of the wide halo (0 = smooth cloud)
        public float arriveBoost, burstBoost, exitBoost;   // D3B-3: HDR gain added while gathering / around the burst / while scattering (0..8 each; 0 = off)
        public float stateDust;                        // D3B-3: 0..1 stars flowing in on arrival and out on burst / exit (0 = off)
        public float burstAt = -1, burstSeconds = .8f; // D3B-3: this line's mid-life scatter -> rebuild burst (fraction of the line, -1 = follow the export option)
        public float farCloud = LyricVisualParams.FarCloudLegacy;   // D3B-2.1: strength of the wide analytic cloud, 0..1. -1 = legacy value (0.35); new lines made by the editor start at 0
        // 3.0 readable glyphs. Both 0 = the previous drawing.
        public float sharpness;                        // 0..1: crisper stroke edges when the glyph is magnified (large titles / names); the halo is not affected
        public float bodyLimit;                        // 0 = off. Otherwise the brightest the stroke body may get (HDR level, 0.25 steps): the letter shape survives a strong Bloom, the light stays in the halo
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
                return style == LyricGlyphStyle.Normal && !hasColor && opacity == 1 && glow == 0 && flash == 0 && coreWhite == 0 && core == 1 && fillOpacity == 1 && sparkle == 0 && dissolve == 0 && mist == 0 && arriveBoost == 0 && burstBoost == 0 && exitBoost == 0 && stateDust == 0 && burstAt < 0 && sharpness == 0 && bodyLimit == 0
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
        public float sparkle, sparkleSize = .02f, sparkleSpeed = 1.2f, sparkleReach = .25f, dissolve, dissolveEdge = .18f, dissolveDrift = .3f, mist;   // D3B-2
        public float arriveBoost, burstBoost, exitBoost, stateDust;   // D3B-3 (boost multiplier already applied)
        public float sharpness, bodyLimit;   // 3.0: packed into the style texel (LyricGlowEval.PackStyle); 0 / 0 = the previous drawing
        public float farCloud = LyricVisualParams.FarMass; public bool farLegacy = true;   // D3B-2.1: resolved far cloud strength (farLegacy = the line left it at the legacy value)

        public LyricGpuVisual Clone() { return (LyricGpuVisual)MemberwiseClone(); }
        public bool NeedsHalo { get { return haloWidth > 0 && halo > 0 && (glow > 0 || flash > 0); } }
        public bool NeedsOutline { get { return style >= (int)LyricGlyphStyle.Outline && outlineWidth > 0; } }
        // The quad must reach as far out as the halo so the glow never gets cut by the quad edge (taps never reach further than haloWidth).
        public bool HasSparkle { get { return sparkle > 0 && sparkleSize > 0; } }
        public bool HasDissolve { get { return dissolve > 0; } }
        public bool UsesBoost { get { return arriveBoost > 0 || burstBoost > 0 || exitBoost > 0 || stateDust > 0; } }   // needs texel 20 (data texture 21 wide)
        public bool UsesDust { get { return HasSparkle || HasDissolve || mist > 0 || UsesBoost; } }      // needs texels 18..19 (data texture 20 wide)
        // Sparkles and the dissolve dust live in the padding too (sparkleReach); the halo needs haloWidth. Whichever is larger.
        // D3B-3.2: the HDR rim reaches RimWidth beyond the strokes, so a glyph that can show it (state boosts, flash, or a lit core above 1 with a halo) needs at least that much quad.
        public bool RimPossible { get { return arriveBoost > 0 || burstBoost > 0 || exitBoost > 0 || flash > 0 || (NeedsHalo && core > 1); } }
        public float Pad { get { return Mathf.Max(Mathf.Max(NeedsHalo ? haloWidth : 0, HasSparkle || HasDissolve || stateDust > 0 ? sparkleReach : 0), RimPossible ? LyricVisualParams.RimWidth : 0); } }
    }

    public static class LyricVisualParams
    {
        public const int MaxLines = 512, MaxChars = 64;
        public const float MaxBodyLimit = 3.75f;   // 3.0: bodyLimit is stored in 0.25 steps, 15 levels (0 = off)
        public const float MaxGlow = 4, MaxCore = 8, MaxHalo = 4, MaxHaloWidth = 1, MaxOutlineWidth = .06f, MaxFlash = 8, MaxTime = 60, MinFlashSeconds = .02f;
        public const float FarMass = .35f, NearRadius = .07f;   // halo = near field (sampled, <= NearRadius em) screened with a far cloud (analytic, FarMass at its peak); the shader uses the same values
        public const int NearTaps = 20;
        // D3B-2.1 (Bloom-first). Far cloud: a saved line keeps the legacy strength (farCloud = FarCloudLegacy -> FarMass); lines made by the menus / demos start at NewFarCloud (off),
        // because the wide part of the light is left to the world's Bloom. HDR: gains up to HdrKnee pass through, above it a soft shoulder (cap HdrCap) tames the white-out.
        public const float FarCloudLegacy = -1, NewFarCloud = 0, WhiteHdr = .6f, FlashCore = .9f, HdrKnee = 6, HdrCap = 10, SparkleGain = 2.6f, SparkleTint = .55f, SparkleFarWeight = .25f, ProximityRadius = .05f;
        // D3B-3.1 (strong HDR): the state energy is emitted ADDITIVELY (it no longer fades with the glyph's alpha), tinted EmitWhite towards white; state dust has a minimum size.
        public const float EmitWhite = .35f, EmitFadeStart = .55f, StateDustMinSize = .035f;
        // D3B-3.2: a narrow HDR rim hugging the strokes (existing near-field blur, area-uniform taps, no far cloud). A soft aura (<= RimAura, visible without Bloom) plus a hot edge (the HDR excess, feeds Bloom).
        // Energy = emitted state energy x RimState + (core gain - 1) x RimStatic while the glyph glows. The shader uses the same values; the rim is dropped early while a glyph dissolves (DissolveRimFade).
        public const float RimWidth = .12f, RimState = 3f, RimStatic = 1.2f, RimAura = 1f, RimWhite = .25f, DissolveRimFade = 2.2f;
        public const float BurstCharge = .3f, MaxBoost = 8;      // seconds of pre-burst charge; D3B-3 boost range
        public const float OutlineSparkleReach = .15f;      // an Outline-only line keeps its sparkles close to the strokes (giant background words)
        // D3B-2 (shader twins: SPARK_CELL, SPARK_DENSITY, MIST_FREQ, DISS_FREQ)
        public const float SparkleCell = .14f, SparkleDensity = .45f, MistFreq = 3.2f, DissolveFreq = 9f;
        public const float MaxSparkleSize = .06f, MaxSparkleSpeed = 8, MaxReach = 1, MaxDrift = 2;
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
            Range(l.sparkle, 0, 1, "Sparkle", label, errors);
            Range(l.sparkleSize, .003f, MaxSparkleSize, "Sparkleの大きさ", label, errors);
            Range(l.sparkleSpeed, 0, MaxSparkleSpeed, "Sparkleの速さ", label, errors);
            Range(l.sparkleReach, 0, MaxReach, "Sparkleの範囲", label, errors);
            Range(l.dissolve, 0, 1, "Dissolve", label, errors);
            Range(l.dissolveEdge, .02f, .5f, "Dissolveの縁幅", label, errors);
            Range(l.dissolveDrift, 0, MaxDrift, "Dissolveの上昇量", label, errors);
            Range(l.mist, 0, 1, "Mist", label, errors);
            Range(l.arriveBoost, 0, MaxBoost, "集合ブースト", label, errors);
            Range(l.burstBoost, 0, MaxBoost, "破裂ブースト", label, errors);
            Range(l.exitBoost, 0, MaxBoost, "散りブースト", label, errors);
            Range(l.stateDust, 0, 1, "状態粒", label, errors);
            Range(l.sharpness, 0, 1, "輪郭のシャープさ", label, errors);
            Range(l.bodyLimit, 0, MaxBodyLimit, "文字本体の明るさ上限", label, errors);
            if (l.burstAt != -1) Range(l.burstAt, 0, 1, "破裂位置", label, errors);
            Range(l.burstSeconds, .05f, 10, "破裂時間", label, errors);
            if (l.farCloud != LyricVisualParams.FarCloudLegacy) Range(l.farCloud, 0, 1, "Far Cloud（-1=従来値）", label, errors);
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
                Range(c.sparkleMultiplier, 0, 8, "文字のSparkle倍率", label, errors);
                Range(c.coreBoost, 0, MaxBoost, "文字のCore加算", label, errors);
                Range(c.boostMultiplier, 0, 8, "文字のブースト倍率", label, errors);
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

            float bm = ch == null ? 1 : ch.boostMultiplier;
            bool glows = style == LyricGlyphStyle.Glow || style == LyricGlyphStyle.OutlineGlow;
            bool outlines = style == LyricGlyphStyle.Outline || style == LyricGlyphStyle.OutlineGlow;
            var oc = line.hasOutlineColor ? line.outlineColor : color;
            var v = new LyricGpuVisual
            {
                style = (int)style,
                glow = glows ? line.glow * (ch == null ? 1 : ch.glowMultiplier) : 0,
                core = Mathf.Min(LyricVisualParams.MaxCore + LyricVisualParams.MaxBoost, line.core + (ch == null ? 0 : ch.coreBoost)), halo = line.halo, coreWhite = line.coreWhite,
                arriveBoost = line.arriveBoost * bm, burstBoost = line.burstBoost * bm, exitBoost = line.exitBoost * bm, stateDust = line.stateDust,
                haloWidth = glows ? line.haloWidth * (ch == null ? 1 : ch.haloWidthMultiplier) : 0,
                fillOpacity = line.fillOpacity,
                outlineWidth = outlines ? line.outlineWidth : 0,
                outlineColor = new Color(oc.r * brightness, oc.g * brightness, oc.b * brightness, 1),
                flash = glows ? line.flash * (ch == null ? 1 : ch.flashMultiplier) : 0, flashSeconds = line.flashSeconds,
                sparkle = Mathf.Min(1, line.sparkle * (ch == null ? 1 : ch.sparkleMultiplier)), sparkleSize = line.sparkleSize, sparkleSpeed = line.sparkleSpeed, sparkleReach = line.sparkleReach,
                dissolve = line.dissolve, dissolveEdge = line.dissolveEdge, dissolveDrift = line.dissolveDrift, mist = line.mist,
                sharpness = line.sharpness, bodyLimit = line.bodyLimit,
                farLegacy = line.farCloud == LyricVisualParams.FarCloudLegacy, farCloud = line.farCloud == LyricVisualParams.FarCloudLegacy ? LyricVisualParams.FarMass : line.farCloud,
                glowDelay = line.glowDelay,
                glowIn = line.glowIn > 0 ? line.glowIn : Mathf.Max(enter, .02f)          // 0 = follow the glyph's own entrance
            };
            if (!glows && outlines) v.sparkleReach = Mathf.Min(v.sparkleReach, LyricVisualParams.OutlineSparkleReach);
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
    public struct LyricGlowState { public float glow, coreGain, flash, env, emit; }   // env = glow window (fade-in x fade-out x alive x colour alpha), drives the sparkles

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
            float follow = DissolveFollow(g, songTime);   // D3B-2.1: the halo and sparkles shrink with the melting body
            s.glow = (v.glow * env + flash) * v.halo * live * g.color.a * follow;
            s.coreGain = v.core + flash * LyricVisualParams.FlashCore;
            // D3B-3.1: the state energy is light the glyph emits, not a gain on its body: it does not shrink with the entrance / exit alpha, and fades only over the last part of the exit
            float exitT = Saturate((time - g.end) / g.scatterTime);
            s.emit = StateEnergy(g, time, intro) * EmitFade(exitT) * live * g.color.a;
            s.flash = flash;
            s.env = env * live * g.color.a * follow;
            return s;
        }

        // Is the glyph drawn at all? (legacy rule, plus a glow that outlives the fade of the glyph body)
        public static bool Hidden(LyricGpuGlyph g, LyricGpuPose pose, float songTime)
        {
            var env = Envelope(g, songTime);
            return !(BodyAlpha(g, pose, songTime) > .0001f || env.glow > .0001f || SparkleAmp(g, songTime) > .0001f || env.emit > .0001f);
        }

        // ---- D3B-2: sparkle / dissolve / mist (CPU twins of the shader functions of the same names) ----

        // Body alpha: the legacy rule, except a dissolving glyph does not fade (the fragment melts it) until the exit is over.
        public static float BodyAlpha(LyricGpuGlyph g, LyricGpuPose pose, float songTime)
        {
            if (g.visual == null || !g.visual.HasDissolve) return LyricGpuEval.Alpha(g, pose);
            return songTime >= g.end + g.scatterTime || pose.opacity <= 0 ? 0 : pose.opacity * g.color.a;   // gone when the exit is over (compared on the raw time: no rounding of the progress)
        }

        // Exit progress of a dissolving glyph (0 while it is alive, 1 when gone). 0 for glyphs without dissolve.
        public static float DissolveT(LyricGpuGlyph g, float songTime)
        {
            if (g.visual == null || !g.visual.HasDissolve) return 0;
            return Saturate((Mathf.Min(songTime, g.end + g.scatterTime) - g.end) / g.scatterTime);
        }

        // D3B-3: HDR energy that follows the glyph's state (adds to the core gain). Arrive: strongest while the glyph is still gathering, gone when it has assembled.
        // Burst: charges up over BurstCharge before the burst starts, peaks as it starts and decays over its length. Exit: ramps up fast as the scatter / melt starts,
        // then decays to 0 at its end (so nothing is left over once the glyph is gone). All deterministic in the song time.
        static float Smooth01(float x) { float t = Saturate(x); return t * t * (3 - 2 * t); }
        public static float ArriveEnergy(float intro) { return (float)Math.Pow(1 - intro, .6) * Smooth01(intro / .15f); }
        public static float EmitFade(float exitT) { return 1 - Smooth01((exitT - LyricVisualParams.EmitFadeStart) / (1 - LyricVisualParams.EmitFadeStart)); }
        public static float BurstEnergy(float time, float start, float seconds)
        {
            if (!(seconds > 0)) return 0;
            if (time < start) { float c = Saturate((time - (start - LyricVisualParams.BurstCharge)) / LyricVisualParams.BurstCharge); return c * c; }
            float d = 1 - Saturate((time - start) / seconds); return (float)Math.Pow(d, 1.5);
        }
        public static float ExitEnergy(float exitT) { return (float)Math.Pow(Math.Max(0, 1 - exitT), 1.2) * Saturate(exitT * 6); }
        public static float StateEnergy(LyricGpuGlyph g, float time, float intro)
        {
            var v = g.visual;
            if (v == null || !v.UsesBoost) return 0;
            float exitT = Saturate((time - g.end) / g.scatterTime);
            return v.arriveBoost * ArriveEnergy(intro) + v.burstBoost * BurstEnergy(time, g.rebuildStart, g.rebuildSeconds) + v.exitBoost * ExitEnergy(exitT);
        }
        // Motion dust (shader layers): amplitude 4 a (1 - a), and the coordinate warp that makes the star field flow in (arrival) or out (burst / exit).
        public static float StateDustAmp(float a) { return 4 * a * (1 - a); }
        public static float InflowScale(float arrive) { return 1 - arrive * .55f; }
        public static float OutflowScale(float t) { return 1 - t * .5f; }

        // D3B-2.1: halo / sparkle follow the body while it melts: (1 - progress)^1.5, exactly 0 when the glyph is gone, 1 without dissolve.
        public static float DissolveFollow(LyricGpuGlyph g, float songTime) { return g.visual != null && g.visual.HasDissolve && songTime >= g.end + g.scatterTime ? 0 : (float)Math.Pow(1 - DissolveT(g, songTime), 1.5); }

        // Soft shoulder for HDR gains (D3B-2.1): identical up to HdrKnee, then asymptotically HdrCap. Intentional strong emission stays possible, the white-out does not.
        public static float HdrGain(float g)
        {
            if (g <= LyricVisualParams.HdrKnee) return g;
            float room = LyricVisualParams.HdrCap - LyricVisualParams.HdrKnee;
            return LyricVisualParams.HdrKnee + room * (1 - (float)Math.Exp(-(g - LyricVisualParams.HdrKnee) / room));
        }
        // The white core carries only part of the extra energy so a coloured glyph keeps its hue under Bloom (the colour channels take the full gain).
        public static float WhiteLevel(float gain) { return 1 + (gain - 1) * LyricVisualParams.WhiteHdr; }

        // Sparkle weight (D3B-2.1): the stars gather near the strokes. region = SparkleRegion, proximity = 0..1 (glyph coverage within ProximityRadius).
        public static float SparkleWeight(float region, float proximity) { return region * (LyricVisualParams.SparkleFarWeight + (1 - LyricVisualParams.SparkleFarWeight) * Saturate(proximity)); }

        // Texel 14.w: quad padding (em, 0..1) and the far cloud code in one float. code = floor(w): 0 = legacy strength (also what D3B-2 data holds, w = padding),
        // else 1 + round(farCloud * 100); padding = frac(w) / 0.99.
        // 3.0: texel 13.w = style id + (sharpness in 15 steps * 16 + bodyLimit in 0.25 steps) / 256. A glyph without either is the plain style id, as before.
        // The shader decodes it per pixel (GpuLyric.shader frag: styleId / sharpK / bodyCap).
        public static float PackStyle(LyricGpuVisual v)
        {
            int sharp = Mathf.Clamp(Mathf.RoundToInt(v.sharpness * 15), 0, 15);
            int limit = v.bodyLimit > 0 ? Mathf.Clamp(Mathf.RoundToInt(v.bodyLimit * 4), 1, 15) : 0;
            return v.style + (sharp * 16 + limit) / 256f;
        }
        public static float BodyCap(LyricGpuVisual v) { return v.bodyLimit > 0 ? Mathf.Clamp(Mathf.RoundToInt(v.bodyLimit * 4), 1, 15) * .25f : 0; }

        public static float PackPadFar(float pad, LyricGpuVisual v)
        {
            int code = v == null || v.farLegacy ? 0 : 1 + (int)Math.Round(Saturate(v.farCloud) * 100);
            return code + Mathf.Clamp01(pad) * .99f;
        }
        public static void UnpackPadFar(float w, out float pad, out float far)
        {
            float code = Mathf.Floor(w + .005f);   // the offset keeps the code stable when the GPU interpolates the value a hair low
            pad = Mathf.Max(0, (w - code) / .99f); far = code < 1 ? LyricVisualParams.FarMass : (code - 1) / 100f;
        }

        public static float SparkleAmp(LyricGpuGlyph g, float songTime)
        {
            return g.visual != null && g.visual.HasSparkle ? g.visual.sparkle * Envelope(g, songTime).env : 0;   // env already follows a dissolving body
        }

        static float Frac(float x) { return x - Mathf.Floor(x); }
        public static void Hash22(float px, float py, out float hx, out float hy)   // Dave Hoskins' sine-free hash, the same arithmetic as the shader
        {
            float x = Frac(px * .1031f), y = Frac(py * .1030f), z = Frac(px * .0973f);
            float d = x * (y + 33.33f) + y * (z + 33.33f) + z * (x + 33.33f);
            x += d; y += d; z += d;
            hx = Frac((x + y) * z); hy = Frac((x + z) * y);
        }

        public static float ValueNoise(float px, float py)
        {
            float ix = Mathf.Floor(px), iy = Mathf.Floor(py), fx = px - ix, fy = py - iy;
            fx = fx * fx * (3 - 2 * fx); fy = fy * fy * (3 - 2 * fy);
            float a, b, c, d, u;
            Hash22(ix, iy, out a, out u); Hash22(ix + 1, iy, out b, out u); Hash22(ix, iy + 1, out c, out u); Hash22(ix + 1, iy + 1, out d, out u);
            return (a + (b - a) * fx) + ((c + (d - c) * fx) - (a + (b - a) * fx)) * fy;
        }

        // One pixel of the sparkle field. (px, py) = offset from the glyph centre in em; the field is a grid of SparkleCell cells holding at most one star each
        // (kept in the middle 60% of its cell, so one cell lookup is enough), a fraction `amount` x SparkleDensity of the cells are populated, each twinkles
        // on its own phase. riseEm shifts the whole field upwards (dust). Returns 0..1 before any amplitude. Deterministic in (position, time, seed).
        public static float Sparkle(float px, float py, float time, float seed, float amount, float size, float speed, float riseEm)
        {
            float cell = LyricVisualParams.SparkleCell;
            float gx = px / cell + seed, gy = (py - riseEm) / cell + seed * .731f;
            float cx = Mathf.Floor(gx), cy = Mathf.Floor(gy);
            float h0, h1, h2, h3; Hash22(cx, cy, out h0, out h1); Hash22(cx + 17.3f, cy + 5.1f, out h2, out h3);
            if (!(h2 < amount * LyricVisualParams.SparkleDensity)) return 0;
            float dx = (gx - cx - (.2f + .6f * h0)) * cell, dy = (gy - cy - (.2f + .6f * h1)) * cell;
            float tw = Saturate(.5f + .5f * Mathf.Sin(time * speed * 6.283185307179586f + h3 * 6.283185307179586f)); tw = tw * tw * tw;
            float d = Mathf.Sqrt(dx * dx + dy * dy), m = Mathf.Min(Mathf.Abs(dx), Mathf.Abs(dy));
            float dot = Saturate(1 - d / size); dot *= dot;
            float arm = Saturate(1 - m / (size * .15f)) * Saturate(1 - d / (size * 3));
            return Saturate(dot + .7f * arm) * tw;
        }

        // Where sparkles may appear: the compact elliptical bump of FarCloud with the sparkle reach, opened up so the whole glyph rectangle is covered.
        public static float SparkleRegion(float ex, float ey, float inkW, float inkH, float reach)
        {
            float c = FarCloud(ex, ey, inkW, inkH, reach), t = Saturate(c / .35f);
            return t * t * (3 - 2 * t);
        }

        // Melt-away mask: 1 alive, 0 gone. noise in 0..1, dT = DissolveT, edge = band width. dT = 0 -> 1 everywhere, dT = 1 -> 0 everywhere.
        public static float DissolveAlive(float noise, float dT, float edge)
        {
            float n = Saturate((noise - .2f) / .6f);
            return Saturate((n - (dT * (1 + edge) - edge)) / edge);
        }
        public static float DissolveRim(float alive) { return alive * (1 - alive) * 4; }

        // Mist: modulation of the far cloud by slow value noise (mean ~1 at mist = 1, patchy), identity at mist = 0.
        public static float MistFactor(float ex, float ey, float time, float seed, float mist)
        {
            float n = ValueNoise(ex * LyricVisualParams.MistFreq + time * .07f + seed, ey * LyricVisualParams.MistFreq - time * .05f + seed * .37f);
            return 1 + (Saturate(n * 2) - 1) * mist;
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

        public static float HaloMix(float near, float cloud) { return HaloMix(near, cloud, LyricVisualParams.FarMass); }
        public static float HaloMix(float near, float cloud, float farMass) { return 1 - (1 - HaloShape(near)) * (1 - cloud * farMass); }

        // Fragment side: premultiplied output (rgb already multiplied by its coverage, a = occlusion) of one pixel.
        // cover = glyph coverage (0 outside the glyph rect), near = NearBlur of the coverage, cloud = FarCloud, band = inner outline band (0 without outline).
        public static Color Compose(LyricGpuVisual v, Color glyphColor, LyricGlowState s, float cover, float near, float cloud, float band)
        {
            return Compose(v, glyphColor, s, cover, near, cloud, band, cover, 0, 0);
        }

        // D3B-3.2 narrow HDR rim (CPU twin of the shader block after `lightA`). Input energy: the emitted state energy x RimState plus (core gain - 1) x RimStatic while the glyph
        // glows (halo on); a melting glyph loses it early ((1 - 2.2 dT)^2). Zero below 0.01.
        public static float RimIn(LyricGpuVisual v, LyricGlowState s, float dissolveT)
        {
            float gain = HdrGain(s.coreGain);
            bool halo = s.glow > 0 && v.haloWidth > 0;
            float rimIn = s.emit * LyricVisualParams.RimState + (halo ? Mathf.Max(0, gain - 1) * LyricVisualParams.RimStatic * Saturate(s.glow) : 0);
            if (v.HasDissolve) { float f = Saturate(1 - dissolveT * LyricVisualParams.DissolveRimFade); rimIn *= f * f; }
            return rimIn;
        }

        // Rim light of one pixel: rgb to add to the light, a = the occlusion added. rimBlur = NearBlur of the RAW coverage (before any dissolve threshold) with radius RimWidth,
        // coverRaw = that raw coverage at the pixel (the rim is drawn only outside the strokes, and never fills the holes of a melting glyph).
        public static Color RimLight(Color glyphColor, float rimIn, float rimBlur, float coverRaw)
        {
            if (!(rimIn > .01f)) return new Color(0, 0, 0, 0);
            float sh = Smooth01(rimBlur / .65f);
            float e = HdrGain(rimIn);
            float aura = Mathf.Min(e, LyricVisualParams.RimAura) * sh;
            float hot = Mathf.Max(0, e - LyricVisualParams.RimAura) * Mathf.Pow(sh, 3);
            float rimLight = sh * (1 - coverRaw);
            float k = (aura + hot) * (1 - coverRaw);
            float w = LyricVisualParams.RimWhite;
            return new Color((glyphColor.r + (1 - glyphColor.r) * w) * k, (glyphColor.g + (1 - glyphColor.g) * w) * k, (glyphColor.b + (1 - glyphColor.b) * w) * k, rimLight * Saturate(rimIn) * LyricVisualParams.HaloAlpha);
        }

        public static Color Compose(LyricGpuVisual v, Color glyphColor, LyricGlowState s, float cover, float near, float cloud, float band, float coverRaw, float rimBlur, float dissolveT)
        {
            float alpha = glyphColor.a;
            bool outlined = v.NeedsOutline;
            float fillCover = outlined ? cover * Mathf.Lerp(v.fillOpacity, 1, band) : cover * v.fillOpacity;
            float gain = HdrGain(s.coreGain), white = WhiteLevel(gain);
            var body = new Vector3(glyphColor.r, glyphColor.g, glyphColor.b) * gain;
            body = Vector3.Lerp(body, new Vector3(white, white, white), v.coreWhite);
            if (outlined) body = Vector3.Lerp(body, new Vector3(v.outlineColor.r, v.outlineColor.g, v.outlineColor.b) * gain, band);
            float cap = BodyCap(v);   // 3.0: the stroke body never gets brighter than this (hue kept); halo, rim and state energy are not limited
            if (cap > 0) body = body * Mathf.Min(1, cap / Mathf.Max(Mathf.Max(body.x, Mathf.Max(body.y, body.z)), 1e-4f));
            var emitRgb = Vector3.Lerp(new Vector3(glyphColor.r, glyphColor.g, glyphColor.b), new Vector3(1, 1, 1), LyricVisualParams.EmitWhite) * (HdrGain(s.emit) * fillCover);
            float fillA = fillCover * alpha;
            float haloA = v.NeedsHalo ? Mathf.Min(HaloMix(near, cloud, v.farCloud) * s.glow, 2) * (1 - fillCover) : 0;
            var rgb = body * fillA + new Vector3(glyphColor.r, glyphColor.g, glyphColor.b) * haloA + emitRgb;
            float lightA = fillA + haloA * LyricVisualParams.HaloAlpha + fillCover * Saturate(s.emit) * LyricVisualParams.HaloAlpha;
            var rim = RimLight(glyphColor, RimIn(v, s, dissolveT), rimBlur, coverRaw);
            return new Color(rgb.x + rim.r, rgb.y + rim.g, rgb.z + rim.b, Saturate(lightA + rim.a));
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
