using System;
using System.Collections.Generic;
using UnityEngine;

namespace LyricParticleLive
{
    // Particle Fusion V1 (Phase B2), Unity-independent half 1/2: the DIRECTION data (what particle look is attached to which lyric event).
    // It is deliberately separate from the events (LyricGpuEvent: when / where) so that a future AI Director can pick or edit presets
    // without touching the event generation. Nothing here changes LyricSong / LyricPerformance or the GPU lyric output.

    public enum LyricParticleStyle
    {
        Dust,     // soft particles that drift slowly in the region
        Sparks,   // fast, short particles that fly outward from the region centre
        Gather,   // particles on the region shell that converge inward
        Flash     // a few large, short-lived soft glows
    }

    // Where a layer's particle colour comes from. Fixed = the layer's own colour (every existing asset and preset). FollowLyric = the final colour of the
    // glyph the event belongs to (Visual character colour > line colour > lyric colour, as baked into the GPU lyric), hue-preserving; see LyricParticleHdr.FollowHue.
    public enum LyricParticleColorMode
    {
        Fixed,
        FollowLyric
    }

    public enum LyricParticleGrouping
    {
        PerLayer,   // one emitter per layer (fewest Particle Systems)
        PerTrack,   // one emitter per layer and track (default)
        PerLine     // one emitter per layer, track and line (closest to the glyphs)
    }

    // Output size presets (Phase B3B). Full = every event (identical to B2.1). Balanced / Light thin events on purpose and record it.
    // Custom = the thinning list was edited by hand after (or without) applying a preset.
    public enum LyricParticleBudgetPreset
    {
        Full,
        Balanced,
        Light,
        Custom
    }

    // Deterministic, per-layer event thinning. All rules are plain functions of the event times / track / line / character order,
    // never of text analysis, so the same input and settings always give the same events (see LyricFusionBudget.Select).
    [Serializable]
    public class LyricLayerThinning
    {
        public string layer = "";       // LyricParticleLayer.name this entry belongs to
        public int keepEvery = 1;       // 1 = every event; N = every Nth event of each (track, line) in time order (the first is always kept); 0 = none
        public float minSpacing;        // seconds; an event closer than this to the previous kept event of the same layer and track is omitted (0 = off)
        public int maxPerLine;          // 0 = unlimited; otherwise at most this many per (track, line), spread evenly including first and last
        public float countScale = 1;    // multiplies the particles per burst, to keep the look when events are fewer

        public LyricLayerThinning Copy() { return (LyricLayerThinning)MemberwiseClone(); }
    }

    // A time range in which thinning is lifted (chorus, key phrases): every event of the layer inside it is kept, even if the preset removes the layer.
    [Serializable]
    public class LyricParticleAccent
    {
        public float start, end;        // seconds on the shared _SongTime axis, start <= time <= end
        public string layer = "";       // layer name; empty = every layer
        public float hdrBoost = 1;      // D3B-4A: multiplies the HDR intensity of HDR layers' bursts inside the range (emphasis lines glow harder). 1 = off

        public LyricParticleAccent Copy() { return (LyricParticleAccent)MemberwiseClone(); }
    }

    // Where the particles of a layer are placed: at the position the trigger event itself reports, or where the same glyph is
    // when its entrance has finished (an Appear event is reported at the glyph's displaced entrance position, e.g. far behind it).
    public enum LyricParticleAnchor
    {
        Event,
        Assembled
    }

    // When the burst of a layer happens relative to its trigger event (D3B-4A).
    public enum LyricParticleTiming
    {
        Event,               // at the trigger event time (B2 behaviour)
        ArriveAtAssembled    // the particles are timed so that they END at the glyph's Assembled time (burst = Assembled - lifetime, never before the Appear event)
    }

    // Shape of the region the particles of a window start in (D3B-4A.2). Sphere = B2 / D3B-4A (default). Box = a thin box over the glyph row
    // with the direction blended to radial, so a burst leaves the whole line instead of one point.
    public enum LyricParticleShape
    {
        Sphere,
        Box,
        InkMesh   // D3B-4B: points sampled on the real ink of the glyphs (a baked Mesh per window, Vertex emission along the tile scatter directions)
    }

    // Keys of the Size / Alpha curves over the particle's normalised lifetime (0..1). Plain numbers so they edit in the Inspector and survive Clone.
    [Serializable]
    public struct LyricParticleKey
    {
        public float time, value;
        public LyricParticleKey(float time, float value) { this.time = time; this.value = value; }
    }

    [Serializable]
    public struct LyricParticleColorKey
    {
        public float time;
        public Color color;
        public LyricParticleColorKey(float time, Color color) { this.time = time; this.color = color; }
    }

    // One particle look bound to one lyric event kind. Values are plain numbers so they can be edited in the Inspector.
    [Serializable]
    public class LyricParticleLayer
    {
        public string name = "Layer";
        public bool enabled = true;
        public LyricGpuEventKind trigger = LyricGpuEventKind.Appear;
        public int track = -1;                 // plan track index (order of the enabled tracks in the export); -1 = every track
        public LyricParticleStyle style = LyricParticleStyle.Dust;
        public LyricParticleAnchor anchor = LyricParticleAnchor.Event;
        public Color color = new Color(.7f, .9f, 1f, 1f);
        public float brightness = 1;           // multiplies the colour (HDR-ish glow)
        public int count = 6;                  // particles per event
        public float size = .03f;              // start size (m)
        public float sizeVariation = .5f;      // 0..1, smaller random size down to size * (1 - variation)
        public float lifetime = 1.2f;          // seconds (the maximum; the minimum is lifetime * (1 - lifetimeVariation))
        public float lifetimeVariation = .3f;
        public float speed = .1f;              // m/s, >= 0. Gather uses it inward.
        public float spread = 1;               // multiplies the region padding around the glyph events
        public float gravity;                  // Particle System gravity modifier (negative = rise)
        public bool stretch;                   // stretched billboard (sparks)
        // D3B-4A. The defaults reproduce the B2/B3B output exactly.
        public float hdr;                      // 0 = legacy Additive shader with clamped colour. > 0 = HDR particle shader, this is its _HdrIntensity (unclamped light multiplier)
        public LyricParticleTiming timing = LyricParticleTiming.Event;
        public float maxSpan;                  // m; 0 = off. A Particle System window is closed when its bursts would spread wider than this, so the particles stay near their glyphs
        public Vector3 drift;                  // m/s, constant extra velocity in the output's space (zero = off): gives sparks a direction
        // D3B-4A.2. Empty lists / 0 = the previous behaviour (see LyricParticleHdr.ResolveSize / ResolveAlpha / ResolveColor).
        public List<LyricParticleKey> sizeKeys = new List<LyricParticleKey>();         // size multiplier over lifetime
        public List<LyricParticleKey> alphaKeys = new List<LyricParticleKey>();        // alpha over lifetime
        public List<LyricParticleColorKey> colorKeys = new List<LyricParticleColorKey>();   // RGB over lifetime (multiplies the layer colour; the HDR factor stays in the material)
        public LyricParticleShape shape = LyricParticleShape.Sphere;
        public float noiseStrength;            // 0 = off. Unity Noise Module strength (m)
        public float noiseFrequency = .5f;     // Noise Module frequency (low = large slow wobble)
        public float noiseScroll;              // Noise Module scroll speed
        public int noiseOctaves = 1;           // 1..3 (more = finer detail on top)
        public float noiseFadeOut;             // 0..1: over the last part of the lifetime the noise strength falls to 0 (Gather keeps its final convergence)
        // D3B-4B (only used with shape == InkMesh)
        public int inkPoints = 96;             // ink points baked per glyph (the Mesh vertices of the window)
        public float inkTimeTolerance = .05f;  // s; events of one window may differ by at most this much (their glyphs share one Mesh, see the doc)
        public float inkRadius = .1f;          // m; Gather: particles start this far out along the tile direction and fly in to the ink point
        // Particle Color Follow V1 (appended: older assets load as Fixed). FollowLyric = the colour of the glyph each event belongs to; `color` is then unused.
        public LyricParticleColorMode colorMode = LyricParticleColorMode.Fixed;
        // Ink Entrance / Exit V1 (appended: older assets load as off). On = a Particle System holds ONE glyph only, so its bursts emit from that glyph's ink alone,
        // at the price of more systems. Off = glyphs share a Mesh per window (D3B-4B: a burst may emit from a neighbour's ink).
        public bool inkPerGlyph;

        public LyricParticleLayer Copy()
        {
            var c = (LyricParticleLayer)MemberwiseClone();
            c.sizeKeys = sizeKeys == null ? new List<LyricParticleKey>() : new List<LyricParticleKey>(sizeKeys);
            c.alphaKeys = alphaKeys == null ? new List<LyricParticleKey>() : new List<LyricParticleKey>(alphaKeys);
            c.colorKeys = colorKeys == null ? new List<LyricParticleColorKey>() : new List<LyricParticleColorKey>(colorKeys);
            return c;
        }
    }

    // The three V1 looks. Each returns fresh layers (never shared), so a preset can be copied into a settings asset and edited freely.
    public static class LyricParticlePresets
    {
        // Appear Dust: soft light dust around the lyric when each glyph appears.
        public static List<LyricParticleLayer> AppearDust()
        {
            return new List<LyricParticleLayer>
            {
                new LyricParticleLayer { name = "AppearDust", trigger = LyricGpuEventKind.Appear, style = LyricParticleStyle.Dust,
                    anchor = LyricParticleAnchor.Assembled, color = new Color(.75f, .92f, 1f, 1f), brightness = 1, count = 5, size = .035f, sizeVariation = .6f, lifetime = 1.4f, lifetimeVariation = .4f,
                    speed = .06f, spread = 1.2f, gravity = -.02f }
            };
        }

        // Scatter Sparks: small fast sparks flying outward the moment the glyph scatters.
        public static List<LyricParticleLayer> ScatterSparks()
        {
            return new List<LyricParticleLayer>
            {
                new LyricParticleLayer { name = "ScatterSparks", trigger = LyricGpuEventKind.ScatterStart, style = LyricParticleStyle.Sparks,
                    color = new Color(1f, .85f, .5f, 1f), brightness = 1.5f, count = 8, size = .018f, sizeVariation = .5f, lifetime = .7f, lifetimeVariation = .4f,
                    speed = .9f, spread = 1.5f, gravity = .15f, stretch = true }
            };
        }

        // Rebuild Glow: particles converge while the glyph rebuilds, then a soft flash when it is complete.
        public static List<LyricParticleLayer> RebuildGlow()
        {
            return new List<LyricParticleLayer>
            {
                new LyricParticleLayer { name = "RebuildGather", trigger = LyricGpuEventKind.RebuildStart, style = LyricParticleStyle.Gather,
                    color = new Color(.6f, .8f, 1f, 1f), brightness = 1.2f, count = 6, size = .025f, sizeVariation = .5f, lifetime = .8f, lifetimeVariation = .2f,
                    speed = .35f, spread = 1.5f },
                new LyricParticleLayer { name = "RebuildFlash", trigger = LyricGpuEventKind.RebuildEnd, style = LyricParticleStyle.Flash,
                    color = new Color(1f, 1f, .9f, 1f), brightness = 2, count = 1, size = .22f, sizeVariation = .3f, lifetime = .4f, lifetimeVariation = 0,
                    speed = 0, spread = .6f }
            };
        }
    }
}
