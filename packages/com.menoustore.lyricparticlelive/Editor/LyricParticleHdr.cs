using System;
using System.Collections.Generic;
using UnityEngine;

namespace LyricParticleLive
{
    // D3B-4A: HDR light particles for Particle Fusion, Unity-independent half. Pure functions shared by the planner, the exporter and the tests.
    // Why a shader and not startColor: a Particle System vertex colour is 8 bit (0..1), so no brightness can be stored in it. The HDR factor
    // therefore lives in the MATERIAL (_HdrIntensity of Shaders/ParticleHdr.shader) and the shader multiplies it AFTER the vertex colour, with no clamp.
    // A layer with hdr == 0 keeps the B2/B3B output exactly (Legacy Additive shader, clamped startColor), so old settings export as before.
    public static class LyricParticleHdr
    {
        public const string ShaderName = "LyricParticleLive/Particle HDR (D3B-4A)";
        public const string LegacyKey = "legacy";
        public const float MaxIntensity = 32f;

        // The soft round sprite of ParticleHdr.shader, as a function of the distance r from the centre (0 centre, 1 edge). Mirrors the shader's
        // profile() line by line: a wide soft halo plus a hot core, both reaching exactly 0 at r = 1 (transparent edge, so no black quad).
        public static float Profile(float r)
        {
            if (r >= 1f) return 0f;
            if (r < 0f) r = 0f;
            float m = 1f - r;
            float m2 = m * m, m3 = m2 * m;
            return .55f * m2 + 1.6f * m3 * m3;
        }

        // The pixel the shader adds to the frame (Blend One One, premultiplied): vertex colour rgb x _HdrIntensity x profile x vertex alpha. NOT clamped.
        public static Color Output(Color vertexColor, float hdrIntensity, float r)
        {
            float k = hdrIntensity * Profile(r) * vertexColor.a;
            return new Color(vertexColor.r * k, vertexColor.g * k, vertexColor.b * k, 1f);
        }

        // Particle Systems write this into startColor. HDR path: the plain hue (the HDR factor goes to the material, nothing is clamped away).
        // Legacy path: exactly the B2 formula (brightness only lifts channels that are below 1).
        public static Color StartColor(LyricParticleLayer layer, bool hdrPath)
        {
            if (hdrPath) return new Color(Mathf.Clamp01(layer.color.r), Mathf.Clamp01(layer.color.g), Mathf.Clamp01(layer.color.b), layer.color.a);
            float b = layer.brightness;
            return new Color(Mathf.Clamp01(layer.color.r * b), Mathf.Clamp01(layer.color.g * b), Mathf.Clamp01(layer.color.b * b), layer.color.a);
        }

        // FollowLyric: the particle hue of a glyph. The glyph colour carries the song brightness (it may exceed 1), so it is scaled down by its largest
        // channel instead of being clamped per channel (a clamp would shift the hue: (1.5, 0.6, 0.99) -> (1, 0.6, 0.99) is a different colour than (1, 0.4, 0.66)).
        // Values that are already within 0..1 are kept as they are. Alpha is the layer's own (the glyph's alpha is its opacity, not a particle property).
        public static Color FollowHue(Color glyph)
        {
            float r = Mathf.Max(0f, glyph.r), g = Mathf.Max(0f, glyph.g), b = Mathf.Max(0f, glyph.b);
            float m = Mathf.Max(r, Mathf.Max(g, b));
            if (m > 1f) { r /= m; g /= m; b /= m; }
            return new Color(r, g, b, 1f);
        }

        // Start colour of a FollowLyric window. HDR path: the plain hue (the HDR factor goes to the material). Legacy path: hue x brightness, brought back
        // into 0..1 by the largest channel so the hue never shifts.
        public static Color StartColor(LyricParticleLayer layer, bool hdrPath, Color hue)
        {
            if (hdrPath) return new Color(Mathf.Clamp01(hue.r), Mathf.Clamp01(hue.g), Mathf.Clamp01(hue.b), layer.color.a);
            float b = layer.brightness;
            float r = hue.r * b, g = hue.g * b, bl = hue.b * b, m = Mathf.Max(r, Mathf.Max(g, bl));
            if (m > 1f) { r /= m; g /= m; bl /= m; }
            return new Color(r, g, bl, layer.color.a);
        }

        // Rounded to 1/255 per channel: events whose glyph colours are the same to the eye share a Particle System.
        public static string ColorKey(Color c)
        {
            return Mathf.Floor(c.r * 255f + .5f).ToString("0") + "," + Mathf.Floor(c.g * 255f + .5f).ToString("0") + "," + Mathf.Floor(c.b * 255f + .5f).ToString("0");
        }

        // _HdrIntensity of one window: the layer's hdr times the strongest accent boost that covers one of its bursts. 0 = legacy path.
        public static float WindowIntensity(LyricParticleLayer layer, IList<LyricParticleAccent> accents, IList<LyricFusionBurst> bursts)
        {
            if (layer == null || !(layer.hdr > 0)) return 0f;
            float boost = 1f;
            if (accents != null)
                foreach (var b in bursts)
                    foreach (var a in accents)
                        if (a != null && a.hdrBoost > boost && b.absolute >= a.start && b.absolute <= a.end && (string.IsNullOrEmpty(a.layer) || a.layer == layer.name)) boost = a.hdrBoost;
            return Mathf.Min(MaxIntensity, layer.hdr * boost);
        }

        // One material per distinct intensity (rounded to 0.01); every legacy window shares the single legacy material.
        public static string MaterialKey(float intensity)
        {
            if (!(intensity > 0)) return LegacyKey;
            return "hdr" + ((int)Math.Round(intensity * 100.0)).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        public static float IntensityOfKey(string key)
        {
            int v;
            return key != null && key.StartsWith("hdr", StringComparison.Ordinal) && int.TryParse(key.Substring(3), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out v) ? v / 100f : 0f;
        }

        // ---- D3B-4A.2: curves over the particle lifetime --------------------------------------------------------------------------------

        public const int MaxKeys = 8;   // Unity's Gradient holds at most 8 colour and 8 alpha keys

        static List<LyricParticleKey> K(params float[] tv)
        {
            var l = new List<LyricParticleKey>();
            for (int i = 0; i + 1 < tv.Length; i += 2) l.Add(new LyricParticleKey(tv[i], tv[i + 1]));
            return l;
        }

        static bool Arrives(LyricParticleLayer l) { return l.style == LyricParticleStyle.Gather && l.timing == LyricParticleTiming.ArriveAtAssembled; }

        // Alpha over lifetime. Own keys win; otherwise D3B-4A.1 (local Unity-verified) for arrival Gather: rises early, stays 1 from 80% to 96% so the
        // landing is seen, then vanishes at the very end; every other layer keeps the B2 fade (0 -> 1 at 15% -> 0).
        public static List<LyricParticleKey> ResolveAlpha(LyricParticleLayer layer)
        {
            if (layer.alphaKeys != null && layer.alphaKeys.Count > 0) return layer.alphaKeys;
            return Arrives(layer) ? K(0, 0, .25f, .4f, .8f, 1, .96f, 1, 1, 0) : K(0, 0, .15f, 1, 1, 0);
        }

        // Size multiplier over lifetime, or null when the Size over Lifetime module stays off (Dust / Flash-less B2 layers). `smooth` = the old
        // Flash curve (flat tangents); everything else is piecewise linear. Arrival Gather (D3B-4A.1): 0.7 -> 1.0, it never shrinks before landing.
        public static List<LyricParticleKey> ResolveSize(LyricParticleLayer layer, out bool smooth)
        {
            smooth = false;
            if (layer.sizeKeys != null && layer.sizeKeys.Count > 0) return layer.sizeKeys;
            if (layer.style == LyricParticleStyle.Flash) { smooth = true; return K(0, 0, .25f, 1, 1, 0); }
            if (Arrives(layer)) return K(0, .7f, 1, 1f);
            if (layer.style == LyricParticleStyle.Sparks || layer.style == LyricParticleStyle.Gather) return K(0, 1, 1, .2f);
            return null;
        }

        public static List<LyricParticleColorKey> ResolveColor(LyricParticleLayer layer)
        {
            if (layer.colorKeys != null && layer.colorKeys.Count > 0) return layer.colorKeys;
            return new List<LyricParticleColorKey> { new LyricParticleColorKey(0, Color.white), new LyricParticleColorKey(1, Color.white) };
        }

        // Piecewise linear value at t (end keys are held outside their range).
        public static float EvalKeys(IList<LyricParticleKey> keys, float t)
        {
            if (keys == null || keys.Count == 0) return 1f;
            if (t <= keys[0].time) return keys[0].value;
            for (int i = 1; i < keys.Count; i++)
                if (t <= keys[i].time)
                {
                    float span = keys[i].time - keys[i - 1].time;
                    return span <= 0 ? keys[i].value : Mathf.Lerp(keys[i - 1].value, keys[i].value, (t - keys[i - 1].time) / span);
                }
            return keys[keys.Count - 1].value;
        }

        public static Color EvalColor(IList<LyricParticleColorKey> keys, float t)
        {
            if (keys == null || keys.Count == 0) return Color.white;
            if (t <= keys[0].time) return keys[0].color;
            for (int i = 1; i < keys.Count; i++)
                if (t <= keys[i].time)
                {
                    float span = keys[i].time - keys[i - 1].time, u = span <= 0 ? 1 : (t - keys[i - 1].time) / span;
                    var a = keys[i - 1].color; var b = keys[i].color;
                    return new Color(Mathf.Lerp(a.r, b.r, u), Mathf.Lerp(a.g, b.g, u), Mathf.Lerp(a.b, b.b, u), 1f);
                }
            return keys[keys.Count - 1].color;
        }

        // The vertex colour (before the HDR multiply) of a particle at normalised age t: hue x colour gradient, alpha from the alpha curve.
        public static Color LifeColor(LyricParticleLayer layer, bool hdrPath, float t)
        {
            var start = StartColor(layer, hdrPath); var tint = EvalColor(ResolveColor(layer), t);
            return new Color(start.r * tint.r, start.g * tint.g, start.b * tint.b, start.a * Mathf.Clamp01(EvalKeys(ResolveAlpha(layer), t)));
        }

        // Noise strength multiplier over lifetime: 1 until (1 - noiseFadeOut), then linearly to 0 at the end (so an arrival lands exactly).
        public static List<LyricParticleKey> NoiseKeys(LyricParticleLayer layer)
        {
            float f = Mathf.Clamp01(layer.noiseFadeOut);
            return f <= 0 ? K(0, 1, 1, 1) : K(0, 1, 1 - f, 1, 1, 0);
        }

        public static void ValidateLook(LyricParticleLayer l, string p, List<string> errors)
        {
            CheckKeys(l.sizeKeys, "サイズカーブ", 0, 4, p, errors);
            CheckKeys(l.alphaKeys, "アルファカーブ", 0, 1, p, errors);
            if (l.colorKeys != null && l.colorKeys.Count > 0)
            {
                if (l.colorKeys.Count > MaxKeys) errors.Add(p + "カラーキーは" + MaxKeys + "個までです。");
                float prev = -1;
                foreach (var k in l.colorKeys)
                {
                    if (!Fin(k.time) || k.time < 0 || k.time > 1 || k.time < prev) { errors.Add(p + "カラーキーの時刻は0〜1で昇順にしてください。"); break; }
                    if (!Fin(k.color.r + k.color.g + k.color.b) || k.color.r < 0 || k.color.g < 0 || k.color.b < 0 || k.color.r > 1 || k.color.g > 1 || k.color.b > 1) { errors.Add(p + "カラーキーのRGBは0〜1にしてください（明るさはHDR強度で上げます）。"); break; }
                    prev = k.time;
                }
            }
            if (!Enum.IsDefined(typeof(LyricParticleShape), l.shape)) errors.Add(p + "不明な発生形状です。");
            if (!Fin(l.noiseStrength) || l.noiseStrength < 0 || l.noiseStrength > 2) errors.Add(p + "Noise Strengthは0〜2にしてください。");
            if (!Fin(l.noiseFrequency) || l.noiseFrequency < .01f || l.noiseFrequency > 10) errors.Add(p + "Noise Frequencyは0.01〜10にしてください。");
            if (!Fin(l.noiseScroll) || l.noiseScroll < 0 || l.noiseScroll > 5) errors.Add(p + "Noise Scrollは0〜5にしてください。");
            if (l.noiseOctaves < 1 || l.noiseOctaves > 3) errors.Add(p + "Noise Octavesは1〜3にしてください。");
            if (!Fin(l.noiseFadeOut) || l.noiseFadeOut < 0 || l.noiseFadeOut > 1) errors.Add(p + "Noise Fade Outは0〜1にしてください。");
        }

        static bool Fin(float f) { return !float.IsNaN(f) && !float.IsInfinity(f); }

        static void CheckKeys(List<LyricParticleKey> keys, string what, float min, float max, string p, List<string> errors)
        {
            if (keys == null || keys.Count == 0) return;
            if (keys.Count > MaxKeys) { errors.Add(p + what + "のキーは" + MaxKeys + "個までです。"); return; }
            float prev = -1;
            foreach (var k in keys)
            {
                if (!Fin(k.time) || k.time < 0 || k.time > 1 || k.time < prev) { errors.Add(p + what + "の時刻は0〜1で昇順にしてください。"); return; }
                if (!Fin(k.value) || k.value < min || k.value > max) { errors.Add(p + what + "の値は" + min + "〜" + max + "にしてください。"); return; }
                prev = k.time;
            }
        }

        // ---- arrival (Gather that ends on the glyph) ----------------------------------------------------------------------------------

        // Arrival windows use a sphere (all semi-axes equal) so that the radial start velocity points exactly at the centre; the radius is the largest semi-axis.
        public static Vector3 WindowScale(LyricFusionWindow w, LyricParticleLayer layer)
        {
            if (layer.shape == LyricParticleShape.InkMesh) return new Vector3(1, 1, 1);   // the Mesh is baked in world scale around the window centre
            if (layer.shape == LyricParticleShape.Box && layer.timing != LyricParticleTiming.ArriveAtAssembled) return new Vector3(w.halfExtent.x, w.halfExtent.y, Mathf.Min(w.halfExtent.z, .04f));   // thin box over the glyph row
            if (layer.timing != LyricParticleTiming.ArriveAtAssembled) return w.halfExtent;
            float r = Mathf.Max(w.halfExtent.x, Mathf.Max(w.halfExtent.y, w.halfExtent.z));
            return new Vector3(r, r, r);
        }

        // Inward speed (m/s) that carries a shell particle to the centre in exactly `lifetime` seconds. Other layers keep their own speed.
        public static float StartSpeed(LyricFusionWindow w, LyricParticleLayer layer)
        {
            if (layer.style == LyricParticleStyle.Gather && layer.shape == LyricParticleShape.InkMesh)
                return -(layer.timing == LyricParticleTiming.ArriveAtAssembled ? layer.inkRadius / Mathf.Max(.01f, layer.lifetime) : layer.speed);   // starts inkRadius out along the normal, lands on the ink point
            if (layer.style == LyricParticleStyle.Gather)
                return -(layer.timing == LyricParticleTiming.ArriveAtAssembled ? WindowScale(w, layer).x / Mathf.Max(.01f, layer.lifetime) : layer.speed);
            return layer.speed;
        }
    }

    public enum LyricParticleHdrDemo { None, Gather, Burst, Both }

    // The four looks of the D3B-4A comparison demo. Fresh layers each call (never shared).
    public static class LyricParticleHdrPresets
    {
        public static readonly string[] DemoNames = { "3D粒子なし", "集合HDR粒子", "破裂HDR粒子", "集合＋破裂" };

        // Light that flies in and ends on the glyph the moment it is assembled, then a small twinkle on the finished glyph.
        public static List<LyricParticleLayer> Arrival()
        {
            return new List<LyricParticleLayer>
            {
                new LyricParticleLayer { name = "HdrArrive", trigger = LyricGpuEventKind.Appear, style = LyricParticleStyle.Gather, anchor = LyricParticleAnchor.Assembled,
                    timing = LyricParticleTiming.ArriveAtAssembled, maxSpan = .45f, hdr = 3.5f, color = new Color(.72f, .95f, 1f, 1f), count = 5, size = .028f, sizeVariation = .4f,
                    lifetime = .7f, lifetimeVariation = 0, spread = 1.1f },
                new LyricParticleLayer { name = "HdrTwinkle", trigger = LyricGpuEventKind.Assembled, style = LyricParticleStyle.Flash, anchor = LyricParticleAnchor.Assembled,
                    maxSpan = .45f, hdr = 6f, color = new Color(.95f, .9f, 1f, 1f), count = 1, size = .13f, sizeVariation = .3f, lifetime = .35f, lifetimeVariation = 0, spread = .5f }
            };
        }

        // Directional sparkles and larger soft glows on the burst, plus a small pop when the glyph is rebuilt. They outlive the glyph a little.
        public static List<LyricParticleLayer> Burst()
        {
            return new List<LyricParticleLayer>
            {
                new LyricParticleLayer { name = "HdrSparkle", trigger = LyricGpuEventKind.ScatterStart, style = LyricParticleStyle.Sparks, hdr = 5f, color = new Color(.85f, 1f, 1f, 1f),
                    count = 10, size = .012f, sizeVariation = .5f, lifetime = .85f, lifetimeVariation = .4f, speed = 1.2f, spread = 1.4f, gravity = -.08f, stretch = true, drift = new Vector3(0, .15f, 0) },
                new LyricParticleLayer { name = "HdrGlow", trigger = LyricGpuEventKind.ScatterStart, style = LyricParticleStyle.Dust, hdr = 3f, color = new Color(.78f, .7f, 1f, 1f),
                    count = 3, size = .085f, sizeVariation = .4f, lifetime = 1.1f, lifetimeVariation = .3f, speed = .3f, spread = 1.4f, gravity = -.03f },
                new LyricParticleLayer { name = "HdrRebuildPop", trigger = LyricGpuEventKind.RebuildEnd, style = LyricParticleStyle.Flash, hdr = 5f, color = new Color(1f, .97f, .9f, 1f),
                    count = 1, size = .18f, sizeVariation = .3f, lifetime = .4f, lifetimeVariation = 0, spread = .6f }
            };
        }

        // ---- D3B-4A.2: independent Size / Color curves and noise per look, and the density presets -----------------------------------------

        static void Keys(List<LyricParticleKey> l, params float[] tv) { for (int i = 0; i + 1 < tv.Length; i += 2) l.Add(new LyricParticleKey(tv[i], tv[i + 1])); }
        static LyricParticleColorKey C(float t, float r, float g, float b) { return new LyricParticleColorKey(t, new Color(r, g, b, 1)); }

        // Gather: small, grows on the way, clearly visible to the very end, gone quickly. Pale cyan / violet -> bright. Weak noise that fades out before landing.
        public static void GatherLook(LyricParticleLayer l)
        {
            l.sizeKeys.Clear(); Keys(l.sizeKeys, 0, .6f, .9f, 1f, .97f, 1f, 1, .1f);
            l.alphaKeys.Clear(); Keys(l.alphaKeys, 0, 0, .25f, .4f, .8f, 1f, .96f, 1f, 1, 0);   // the D3B-4A.1 alpha curve
            l.colorKeys.Clear(); l.colorKeys.Add(C(0, .6f, .68f, 1f)); l.colorKeys.Add(C(.7f, .72f, .9f, 1f)); l.colorKeys.Add(C(1, .88f, 1f, 1f));
            l.noiseStrength = .03f; l.noiseFrequency = .6f; l.noiseOctaves = 2; l.noiseFadeOut = .3f;
        }

        // Burst: tiny and white at birth, swells briefly, thins while flying, fades out through cyan / lilac to dark. A little more noise than Gather.
        public static void BurstLook(LyricParticleLayer l)
        {
            l.sizeKeys.Clear(); Keys(l.sizeKeys, 0, .15f, .12f, 1f, .6f, .5f, 1, 0);
            l.alphaKeys.Clear(); Keys(l.alphaKeys, 0, 0, .04f, 1f, .7f, .8f, 1, 0);
            l.colorKeys.Clear(); l.colorKeys.Add(C(0, 1f, 1f, 1f)); l.colorKeys.Add(C(.4f, .6f, .95f, 1f)); l.colorKeys.Add(C(.75f, .8f, .7f, 1f)); l.colorKeys.Add(C(1, .35f, .3f, .6f));
            l.noiseStrength = .06f; l.noiseFrequency = .8f; l.noiseOctaves = 2; l.noiseFadeOut = 0;
        }

        // Dust: stays small, changes softly white -> blue -> violet, no big blob and no long tail.
        public static void DustLook(LyricParticleLayer l)
        {
            l.sizeKeys.Clear(); Keys(l.sizeKeys, 0, .4f, .35f, 1f, 1, .3f);
            l.alphaKeys.Clear(); Keys(l.alphaKeys, 0, 0, .2f, .8f, .7f, .6f, 1, 0);
            l.colorKeys.Clear(); l.colorKeys.Add(C(0, 1f, 1f, 1f)); l.colorKeys.Add(C(.5f, .7f, .85f, 1f)); l.colorKeys.Add(C(1, .65f, .55f, 1f));
            l.noiseStrength = .04f; l.noiseFrequency = .35f; l.noiseScroll = .1f; l.noiseOctaves = 1; l.noiseFadeOut = 0;
        }

        // Same-count presets of D3B-4A with the new looks applied (their counts / sizes are unchanged).
        public static List<LyricParticleLayer> ArrivalLooked() { var l = Arrival(); GatherLook(l[0]); return l; }
        public static List<LyricParticleLayer> BurstLooked() { var l = Burst(); BurstLook(l[0]); BurstLook(l[1]); l[1].noiseStrength = .03f; return l; }

        // Simultaneous-alive-particle guide of the density presets and the HDR factor that keeps the sum from blowing out (local Unity guide values of
        // D3B-4A.1; the final choice is made on the next real render). Count multiplier x the base counts below.
        public enum Density { Standard5k, High10k, Large30k, Huge50k }
        public static readonly float[] DensityHdrScale = { 1f, .7f, .35f, .25f };
        public static readonly int[] DensityCountScale = { 1, 2, 6, 10 };
        public static readonly int[] DensityPeakGuide = { 5000, 10000, 30000, 50000 };

        // Dense live look: tiny HDR particles, every layer with its own curves. Base counts are tuned for the Standard (about 5,000 alive) preset and
        // multiplied for the others (per-burst count stays within the 500 limit of the settings). Nothing is thinned: the budget presets still apply on top.
        public static List<LyricParticleLayer> Live(Density density)
        {
            int d = (int)density; float hdr = DensityHdrScale[d]; int m = DensityCountScale[d];
            var arrive = new LyricParticleLayer { name = "LiveArrive", trigger = LyricGpuEventKind.Appear, style = LyricParticleStyle.Gather, anchor = LyricParticleAnchor.Assembled,
                timing = LyricParticleTiming.ArriveAtAssembled, maxSpan = .45f, hdr = 4f * hdr, color = new Color(.8f, .95f, 1f, 1f), count = 24 * m, size = .010f, sizeVariation = .5f,
                lifetime = .8f, lifetimeVariation = 0, spread = 1.1f };
            GatherLook(arrive);
            var twinkle = new LyricParticleLayer { name = "LiveTwinkle", trigger = LyricGpuEventKind.Assembled, style = LyricParticleStyle.Flash, anchor = LyricParticleAnchor.Assembled,
                maxSpan = .45f, hdr = 6f * hdr, color = new Color(.95f, .9f, 1f, 1f), count = 3 * m, size = .05f, sizeVariation = .4f, lifetime = .35f, lifetimeVariation = 0, spread = .5f };
            var sparkle = new LyricParticleLayer { name = "LiveSparkle", trigger = LyricGpuEventKind.ScatterStart, style = LyricParticleStyle.Sparks, shape = LyricParticleShape.Box, maxSpan = .45f,
                hdr = 5f * hdr, color = new Color(.9f, 1f, 1f, 1f), count = 48 * m, size = .007f, sizeVariation = .5f, lifetime = .9f, lifetimeVariation = .4f, speed = 1.3f, spread = .5f,
                gravity = -.06f, stretch = true, drift = new Vector3(0, .12f, 0) };
            BurstLook(sparkle);
            var glow = new LyricParticleLayer { name = "LiveGlow", trigger = LyricGpuEventKind.ScatterStart, style = LyricParticleStyle.Dust, shape = LyricParticleShape.Box, maxSpan = .45f,
                hdr = 3f * hdr, color = new Color(.8f, .72f, 1f, 1f), count = 12 * m, size = .03f, sizeVariation = .4f, lifetime = 1.1f, lifetimeVariation = .3f, speed = .3f, spread = .5f, gravity = -.03f };
            BurstLook(glow); glow.noiseStrength = .03f;
            var pop = new LyricParticleLayer { name = "LivePop", trigger = LyricGpuEventKind.RebuildEnd, style = LyricParticleStyle.Flash, hdr = 5f * hdr, color = new Color(1f, .97f, .9f, 1f),
                count = 6 * m, size = .06f, sizeVariation = .3f, lifetime = .4f, lifetimeVariation = 0, spread = .6f };
            var dust = new LyricParticleLayer { name = "LiveDust", trigger = LyricGpuEventKind.Appear, style = LyricParticleStyle.Dust, anchor = LyricParticleAnchor.Assembled, maxSpan = .45f,
                hdr = 2f * hdr, color = new Color(.85f, .92f, 1f, 1f), count = 8 * m, size = .009f, sizeVariation = .5f, lifetime = 1.4f, lifetimeVariation = .4f, speed = .06f, spread = 1.2f, gravity = -.02f };
            DustLook(dust);
            return new List<LyricParticleLayer> { arrive, twinkle, sparkle, glow, pop, dust };
        }

        // D3B-4B: the Live look with the Gather landing and the Burst / Glow start on the real ink of the glyphs (Mesh per window). Everything else is
        // unchanged, so Size / Colour / Noise / density work as before. Twinkle / Pop / Dust keep their point or area emission.
        public static List<LyricParticleLayer> LiveInk(Density density)
        {
            var layers = Live(density);
            foreach (var l in layers)
                if (l.name == "LiveArrive" || l.name == "LiveSparkle" || l.name == "LiveGlow")
                {
                    l.shape = LyricParticleShape.InkMesh; l.inkPoints = l.name == "LiveGlow" ? 48 : 96;
                    l.inkTimeTolerance = l.name == "LiveArrive" ? .08f : .05f; l.inkRadius = .1f; l.spread = .5f;
                    // Noise displaces a landing particle and the offset does not fade out (measured: ~0.045 m mean landing error at 0.03); off until a position correction exists.
                    if (l.name == "LiveArrive") { l.noiseStrength = 0f; l.lifetime = .35f; }   // .35 s: the lifetime verified on the 52-glyph demo, where Appear -> Assembled is 0.35 / 0.5 / 0.6 s (every landing on time). Not a universal value: the plan checks it per song.
                    // C15 (local Unity, D3B-4B 1.3A): finer, brighter, stretched Gather that starts further out. Standard = size .013 / count 48 / hdr 6 / radius .15;
                    // the density presets keep their multipliers (hdr x DensityHdrScale, count x DensityCountScale: Huge50k = 480 per event, within the 500 limit).
                    if (l.name == "LiveArrive") { l.size = .013f; l.count = 48 * DensityCountScale[(int)density]; l.hdr = 6f * DensityHdrScale[(int)density]; l.inkRadius = .15f; l.stretch = true; }
                }
            return layers;
        }

        public static void ApplyInkDensity(LyricParticleFusionSettings s, Density density)
        {
            ApplyDensity(s, density);
            s.layers.Clear(); s.layers.AddRange(LiveInk(density));
        }

        // Settings for a density preset: the layers above plus particle limits that fit the guide (the defaults of 3000 would refuse them).
        // Budget presets (Full / Balanced / Light) are NOT applied here; the layers are never thinned by this call.
        public static void ApplyDensity(LyricParticleFusionSettings s, Density density)
        {
            s.layers.Clear(); s.layers.AddRange(Live(density));
            s.maxParticlesTotal = Math.Max(s.maxParticlesTotal, DensityPeakGuide[(int)density] * 3);
            s.maxBurstsTotal = Math.Max(s.maxBurstsTotal, 20000);
        }

        public static List<LyricParticleLayer> Layers(LyricParticleHdrDemo demo)
        {
            var list = new List<LyricParticleLayer>();
            if (demo == LyricParticleHdrDemo.Gather || demo == LyricParticleHdrDemo.Both) list.AddRange(Arrival());
            if (demo == LyricParticleHdrDemo.Burst || demo == LyricParticleHdrDemo.Both) list.AddRange(Burst());
            return list;
        }
    }
}
