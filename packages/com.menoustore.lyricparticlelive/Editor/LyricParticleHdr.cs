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

        // ---- arrival (Gather that ends on the glyph) ----------------------------------------------------------------------------------

        // Arrival windows use a sphere (all semi-axes equal) so that the radial start velocity points exactly at the centre; the radius is the largest semi-axis.
        public static Vector3 WindowScale(LyricFusionWindow w, LyricParticleLayer layer)
        {
            if (layer.timing != LyricParticleTiming.ArriveAtAssembled) return w.halfExtent;
            float r = Mathf.Max(w.halfExtent.x, Mathf.Max(w.halfExtent.y, w.halfExtent.z));
            return new Vector3(r, r, r);
        }

        // Inward speed (m/s) that carries a shell particle to the centre in exactly `lifetime` seconds. Other layers keep their own speed.
        public static float StartSpeed(LyricFusionWindow w, LyricParticleLayer layer)
        {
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

        public static List<LyricParticleLayer> Layers(LyricParticleHdrDemo demo)
        {
            var list = new List<LyricParticleLayer>();
            if (demo == LyricParticleHdrDemo.Gather || demo == LyricParticleHdrDemo.Both) list.AddRange(Arrival());
            if (demo == LyricParticleHdrDemo.Burst || demo == LyricParticleHdrDemo.Both) list.AddRange(Burst());
            return list;
        }
    }
}
