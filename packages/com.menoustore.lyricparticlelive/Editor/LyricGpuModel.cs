using System;
using System.Collections.Generic;
using UnityEngine;

namespace LyricParticleLive
{
    // GPU-integrated lyrics (Phase B1 PoC), Unity-independent half 1/2: data model, CPU reference of the shader, events.
    // Nothing here touches LyricSong / LyricPerformance data, and the legacy per-glyph path (LyricTimelineBuilder) is not modified.

    public enum LyricGpuGrouping
    {
        Single,     // the whole performance = 1 Mesh / 1 Material / 1 Renderer
        PerTrack,   // one Renderer per track
        PerLine     // one Renderer per (track, line)
    }

    public sealed class LyricGpuBuildOptions
    {
        public int divisions;                       // tiles per glyph side. 0 = each song's own value (same density as the legacy output)
        public LyricGpuGrouping grouping = LyricGpuGrouping.Single;
        public float rebuildAtFraction = -1;        // < 0 = off. Mid-life "scatter -> rebuild" burst position inside the line (GPU-only effect)
        public float rebuildSeconds = .8f;
        public bool keepInkAtlas;                   // D3B-4B: also return the layout and the atlas alpha in the export result (Particle Fusion ink emission); off = nothing extra is kept
        public LyricTypographySettings typography;  // D3A: free 3D placement of lines. null = the legacy layout, byte for byte
        public LyricVisualSettings visual;          // D3B-1: colour / glow / outline per line and character. null = the legacy drawing, byte for byte
        public List<LyricEchoCopy> echoes;          // 2.1 Phase 2A: display-only faint copies of a line (Echo Typography). null / empty = nothing added; never saved in Song / Typography

        public void Validate()
        {
            if (divisions != 0 && (divisions < 2 || divisions > 16)) throw new InvalidOperationException("GPU方式の分割数は0（曲の設定に従う）または2〜16にしてください。");
            if (float.IsNaN(rebuildAtFraction) || float.IsInfinity(rebuildAtFraction) || float.IsNaN(rebuildSeconds) || float.IsInfinity(rebuildSeconds) || rebuildSeconds < 0)
                throw new InvalidOperationException("再集合の設定が不正です。");
        }
    }

    // 2.1 Phase 2A Echo Typography: one faint display-only copy of an already laid-out line.
    // offset is in performance (Song local) space as the audience sees it: +x screen-right, +y up, +z further from the audience.
    // 2.1 Phase 2B: stored per line in LyricLineLayout.echoes (track / line then come from the entry and are not saved).
    [Serializable]
    public sealed class LyricEchoCopy
    {
        [NonSerialized] public int track, line;          // plan track slot and line index (filled by the layout)
        public Vector3 offset;
        public float scale = 1, delay, alpha = .3f;   // size around the line centre, seconds after the main glyph appears, x the glyph alpha

        public const int MaxCopies = 3;
        public const float MaxOffset = 10, MinScale = .3f, MaxScale = 4, MaxDelay = 3, MaxAlpha = .6f;
        public LyricEchoCopy Copy() { return (LyricEchoCopy)MemberwiseClone(); }

        // The quiet default after-images: further back, larger, later and fainter one after another (never in front of the main line).
        public static LyricEchoCopy Default(int n)
        {
            switch (n)
            {
                case 0: return new LyricEchoCopy { offset = new Vector3(1.2f, .75f, 2.2f), scale = 1.6f, delay = .35f, alpha = .2f };
                case 1: return new LyricEchoCopy { offset = new Vector3(-1.5f, 1.9f, 4.5f), scale = 2.4f, delay = .7f, alpha = .12f };
                default: return new LyricEchoCopy { offset = new Vector3(.3f, 2.8f, 6.5f), scale = 3.0f, delay = 1.0f, alpha = .08f };
            }
        }

        public string Summary()
        {
            Func<float, string> f = v => v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
            return "(" + f(offset.x) + "," + f(offset.y) + "," + f(offset.z) + ") x" + f(scale) + " +" + f(delay) + "s a" + f(alpha);
        }
    }

    // Constants shared by the layout, the data texture and GpuLyric.shader. Keep the texel table in sync with the shader.
    public static class LyricGpuFormat
    {
        public const string ShaderName = "LyricParticleLive/GPU Lyric (PoC)";
        public const int TexelsPerGlyph = 12;
        public const int TexelsPerGlyphBoost = 21;       // D3B-3: texel 20 (state boosts + state dust) only in groups that use them
        public const int TexelsPerGlyphDust = 20;        // D3B-2: texels 18..19 (sparkle / dissolve / mist) only in groups that use them
        public const int TexelsPerGlyphVisual = 18;      // D3B-1: a group with at least one glow / outline glyph carries texels 12..17 as well (the shader reads the width)
        public const int MaxGlyphsPerGroup = 16384;      // data texture height
        public const int MaxVerticesPerGroup = 2000000;
        public const float Pixels = 64;                  // LyricFontAtlas requests glyphs at 64px; metrics are in these pixels

        // Data texture: width = TexelsPerGlyph, height = glyph count, RGBAFloat, point filtered. One row per glyph.
        //  0: rest.xyz, distance (scatterDistance / height, in mesh units)
        //  1: scale.xyz (height*proportions.x, height*proportions.y, height), characterIndex
        //  2: start, end, enter, scatterTime              (seconds on the shared _SongTime axis; Time Offset already added)
        //  3: rotation.xyz (euler degrees), entrance id
        //  4: move.xyz, path id
        //  5: exitDirection.xyz, exit id
        //  6: radius, turns, pathStrength, entryDistance
        //  7: drift, jitter, frequency, flags (bit0 assembleOnEnter, bit1 scatterWithExit)
        //  8: pathRotation.xyz, lineIndex
        //  9: trackOffset.xyz, trackScale                 (LyricTrack.positionOffset / scale: world = offset + scale * songLocal)
        // 10: color.rgb (brightness applied, HDR), color.a
        // 11: rebuildStart, rebuildSeconds, 0, 0          (GPU-only mid-life scatter/rebuild burst)
        // Texels 12..17 exist only when the data texture is TexelsPerGlyphVisual wide (D3B-1). Glyphs without a visual get the neutral defaults.
        // 12: glow, core, halo, haloWidth (em)
        // 13: coreWhite, fillOpacity, outlineWidth (em), style (0 normal, 1 glow, 2 outline, 3 outline + glow)
        // 14: outlineColor.rgb (brightness applied), padding + far cloud in one float: floor = far cloud code (0 = legacy 0.35, else 1 + round(far * 100)),
        //     frac / 0.99 = quad padding in em (the shader's sparkle region ends exactly at the quad). LyricGlowEval.PackPadFar. D3B-2 data (w = padding) decodes as legacy.
        // 15: glowDelay, glowIn, glowEnd, glowOut         (seconds relative to the glyph's start / end, all resolved: no "auto" left)
        // 16: flash, flashSeconds, inkWidth, inkHeight     (ink = the glyph rectangle of the atlas, mesh units; the quad is larger by the halo padding)
        // 17: uvAxisX.xy (bottomRight - bottomLeft), uvAxisY.xy (topLeft - bottomLeft)   (atlas uv per unit of the glyph rectangle, to step around inside it)
        // 18: sparkle, sparkleSize (em), sparkleSpeed, sparkleReach (em)                       (only when the data texture is TexelsPerGlyphDust wide)
        // 19: dissolve, dissolveEdge, dissolveDrift (em), mist
        // 20: arriveBoost, burstBoost, exitBoost (HDR gain added to the core), stateDust             (only when the data texture is TexelsPerGlyphBoost wide)
        // Motion Engine 2.0 (3.0): a group with at least one glyph that uses it carries MotionTexels more texels AFTER everything above, so the
        // texture is 16 / 22 / 24 / 25 wide (never one of the widths above; the shader tells the two apart by the width alone). b = the width without them:
        // b+0: entryOffset.xyz (song-local, typography baked), enterEase + 8 * exitEase
        // b+1: pulseStart (absolute seconds), pulseSeconds (0 = off), pulseScale, 0
        // b+2: entrySpin.xyz (degrees), entryScale
        // b+3: reserved (0)
        public const int MotionTexels = 4;
        public const int FlagAssemble = 1, FlagScatterWithExit = 2;

        // Entrance / path ids the GPU evaluation implements. Everything else falls back (fade / linear) and is reported as a warning.
        public static bool EntranceSupported(int id) { return (id >= 0 && id <= 8) || id == 12 || id == LyricMotion.EntranceFly; }
        public static bool PathSupported(int id) { return id == 0 || id == 2 || id == 3 || id == LyricMotion.PathHelix; }
        public static bool ExitSupported(int id) { return id >= 0 && id <= 9; }
    }

    // Everything the shader reads for one glyph (kept as plain fields so the CPU reference and the texel writer see the same values).
    public sealed class LyricGpuGlyph
    {
        public int planTrack, line, character;           // plan track slot, line index in the song, character index in the line
        public char ch;
        public int group, idInGroup;
        public Vector3 rest, scale, rotation, move, exitDirection, pathRotation;
        public float distance;
        public float start, end, enter, scatterTime;      // output time axis
        public float timeOffset;                          // already included in start / end
        public int entrance, exit, path;
        public bool assembleOnEnter, scatterWithExit;
        public float radius, turns, pathStrength, entryDistance, drift, jitter, frequency;
        public Vector3 trackOffset;
        public float trackScale = 1;
        public Color color;
        public float rebuildStart, rebuildSeconds;
        public int div;
        public float meshW, meshH;                        // glyph ink size in mesh units (em/64px)
        public LyricGpuVisual visual;                     // D3B-1: null = legacy drawing, no extra texels
        public float pad;                                 // D3B-1: quad padding on every side (mesh units) so the halo is not cut at the glyph rectangle
        public bool echo;                                 // 2.1 Phase 2A: a display-only Echo copy (not part of the lyric centre)
        // Motion Engine 2.0 (see LyricGpuFormat.MotionTexels). The defaults draw exactly like before.
        public Vector3 entryOffset, entrySpin;
        public float entryScale = 1;
        public int enterEase, exitEase;
        public float pulseStart, pulseSeconds, pulseScale = 1;
        public bool UsesMotion2 { get { return entrance == LyricMotion.EntranceFly || enterEase != 0 || exitEase != 0 || pulseSeconds > 0; } }
        public LyricGpuGlyph Clone() { return (LyricGpuGlyph)MemberwiseClone(); }
        public float QuadW { get { return meshW + 2 * pad; } }
        public float QuadH { get { return meshH + 2 * pad; } }
        public LyricGpuGlyphMetrics metrics;
        public bool HasRebuild { get { return rebuildSeconds > 0; } }
    }

    public struct LyricGpuPose
    {
        public Vector3 position, euler;                   // song-local, before the track transform
        public float scale;                               // scalar multiplied onto LyricGpuGlyph.scale
        public float opacity, scatter, burst;
    }

    // CPU reference of GpuLyric.shader. Every function has a same-named counterpart in the shader and follows the same order,
    // so the two can be compared line by line. Evaluate() mirrors LyricTimelineBuilder.Evaluate for the supported feature set
    // (the tests extract the real Evaluate from the package source and compare). The mid-life "burst" is a GPU-only addition.
    public static class LyricGpuEval
    {
        public static Vector3 Direction(float n)
        {
            return new Vector3(Mathf.Sin(n * 12.31f + 1.2f), Mathf.Sin(n * 5.17f + 2.5f), Mathf.Sin(n * 8.91f + .7f));
        }

        // Quaternion.Euler(e) * v : Z, then X, then Y (degrees).
        public static Vector3 RotateEuler(Vector3 e, Vector3 v)
        {
            float rx = e.x * Mathf.Deg2Rad, ry = e.y * Mathf.Deg2Rad, rz = e.z * Mathf.Deg2Rad;
            float c = Mathf.Cos(rz), s = Mathf.Sin(rz);
            v = new Vector3(v.x * c - v.y * s, v.x * s + v.y * c, v.z);
            c = Mathf.Cos(rx); s = Mathf.Sin(rx);
            v = new Vector3(v.x, v.y * c - v.z * s, v.y * s + v.z * c);
            c = Mathf.Cos(ry); s = Mathf.Sin(ry);
            return new Vector3(v.x * c + v.z * s, v.y, -v.x * s + v.z * c);
        }

        public static LyricGpuPose Evaluate(LyricGpuGlyph g, float time)
        {
            time = Mathf.Min(time, g.end + g.scatterTime);
            float age = time - g.start;
            float enter = Mathf.Min(g.enter, g.end - g.start);
            float intro = Mathf.Clamp01(age / enter);
            float ease = LyricMotion.EnterEase(g.enterEase, intro);
            float scatter = Mathf.Clamp01((time - g.end) / g.scatterTime);
            float ex = LyricMotion.ExitEase(g.exitEase, scatter);   // the exit MOTION may be eased; fade and tile scatter stay linear
            float progress = Mathf.Clamp01(age / (g.end - g.start));
            var p = g.rest + g.move * progress;
            if (g.path == 2 || g.path == 3)
            {
                float a = progress * g.turns * Mathf.PI * 2;
                var route = new Vector3(Mathf.Sin(a) * g.radius, (Mathf.Cos(a) - 1) * g.radius, g.path == 3 ? progress * g.move.z : 0);
                p = g.rest + RotateEuler(g.pathRotation, route) + (g.path == 2 ? g.move * progress : new Vector3(g.move.x, g.move.y, 0) * progress);
            }
            else if (g.path == LyricMotion.PathHelix) p = g.rest + LyricMotion.Helix(g.move, g.radius, g.pathStrength, g.turns, progress);
            var euler = g.rotation; float scale = 1;
            int e = g.entrance;
            if (e == 0) p.y -= .3f * (1 - ease);
            else if (e == 1) p.x -= .5f * (1 - ease);
            else if (e == 2) { euler.z += (1 - ease) * 70; scale = .2f + .8f * ease; }
            else if (e == 4) { p.z += (1 - ease) * .8f; scale = .05f + .95f * ease; }
            else if (e == 5) p.y += .5f * (1 - ease);
            else if (e == 6) p.x += .5f * (1 - ease);
            else if (e == 7) { float bounce = intro == 1 ? 1 : 1 - Mathf.Pow(2, -8 * intro) * Mathf.Cos(intro * Mathf.PI * 3); scale = Mathf.Max(.05f, bounce); p.y -= .2f * (1 - bounce); }
            else if (e == 8)
            {
                var random = Direction(g.character + g.line * 137);
                p += random * g.entryDistance * (1 - ease); euler += random * 170 * (1 - ease);
            }
            else if (e == 12) euler += new Vector3(80, 130, 40) * (1 - ease);
            else if (e == LyricMotion.EntranceFly) { p += g.entryOffset * (1 - ease); euler += g.entrySpin * (1 - ease); scale = Mathf.Max(.01f, g.entryScale + (1 - g.entryScale) * ease); }
            if (g.pulseSeconds > 0) scale *= 1 + (g.pulseScale - 1) * Mathf.Sin(Mathf.PI * Mathf.Clamp01((time - g.pulseStart) / g.pulseSeconds));
            p.y += Mathf.Sin(Mathf.Max(0, age) * 2 + g.character * .6f) * g.drift * intro;
            float phase = Mathf.Max(0, age) * Mathf.Max(.1f, g.frequency) * Mathf.PI * 2 + g.character * 1.7f;
            p += new Vector3(Mathf.Sin(phase), Mathf.Sin(phase * 1.31f), Mathf.Sin(phase * .79f)) * g.jitter * intro;
            float opacity = age < 0 ? 0 : intro;
            bool dissolve = g.visual != null && g.visual.HasDissolve;      // D3B-2: the fragment melts the glyph in place; no tile scatter / fade on exit
            if (g.exit != 0)
            {
                if (!g.scatterWithExit && !dissolve) opacity *= 1 - scatter;
                if (g.exit == 2) scale *= 1 - ex;
                else if (g.exit == 3) p.y += ex * .7f;
                else if (g.exit == 4) p.y -= ex * ex * .8f;
                else if (g.exit == 5) { euler.z += ex * 180; scale *= 1 - ex; }
                else if (g.exit == 6) { p.z += ex * 1.2f; scale *= 1 - ex * .9f; }
                else if (g.exit == 7) p.x += ex * .8f;
                else if (g.exit == 8) p.x -= ex * .8f;
                else if (g.exit == 9) p += g.exitDirection * ex;
            }
            float burst = g.rebuildSeconds > 0 ? Mathf.Sin(Mathf.PI * Mathf.Clamp01((time - g.rebuildStart) / g.rebuildSeconds)) : 0;
            return new LyricGpuPose
            {
                position = p, euler = euler, scale = scale, opacity = opacity, burst = burst,
                scatter = Mathf.Max(g.assembleOnEnter ? 1 - ease : 0, (g.exit == 0 || g.scatterWithExit) && !dissolve ? scatter : 0)
            };
        }

        // Fragment alpha before the glyph texture: the pieces fade with the exit scatter only (the burst keeps them visible).
        public static float Alpha(LyricGpuGlyph g, LyricGpuPose pose)
        {
            return pose.opacity * (1 - Mathf.Clamp01(pose.scatter)) * g.color.a;
        }

        // CharacterScatter.shader vert(): tile shrinks around its centre, flies along its seed, then falls a little.
        public static Vector3 ScatterVertex(Vector3 vertex, Vector2 center, Vector3 seed, float distance, float s)
        {
            s = Mathf.Clamp01(s);
            var p = vertex;
            p.x = center.x + (p.x - center.x) * (1 - s * .92f);
            p.y = center.y + (p.y - center.y) * (1 - s * .92f);
            p = p + seed * distance * s;
            p.y -= s * s * distance * .35f;
            return p;
        }

        // Final vertex position in the output root's space (what the vertex shader writes before UnityObjectToClipPos).
        public static Vector3 VertexPosition(LyricGpuGlyph g, LyricGpuPose pose, Vector3 meshVertex, Vector2 center, Vector3 seed)
        {
            var p = ScatterVertex(meshVertex, center, seed, g.distance, Mathf.Max(pose.scatter, pose.burst));
            float k = pose.scale;
            p = new Vector3(p.x * g.scale.x * k, p.y * g.scale.y * k, p.z * g.scale.z * k);
            p = RotateEuler(pose.euler, p) + pose.position;
            return g.trackOffset + p * g.trackScale;
        }

        // The glyph is not drawn at all (the shader moves its vertices outside the clip volume).
        public static bool Hidden(LyricGpuGlyph g, LyricGpuPose pose) { return !(Alpha(g, pose) > .0001f); }
    }

    public enum LyricGpuEventKind { Appear, Assembled, RebuildStart, RebuildEnd, ScatterStart, Gone }

    // One moment of one glyph on the shared _SongTime axis. A normal Particle System (light dust, petals, sparks) can be started from these
    // with the same clock: the events are plain (time, position) data, no runtime script is needed (see GpuLyric_PoC_JA.md).
    public struct LyricGpuEvent
    {
        public float time;
        public LyricGpuEventKind kind;
        public int glyph;                    // index in LyricGpuLayoutResult.glyphs
        public int planTrack, line, character;
        public Vector3 position;             // output-root space
    }

    public static class LyricGpuEvents
    {
        public static List<LyricGpuEvent> Build(IList<LyricGpuGlyph> glyphs)
        {
            var list = new List<LyricGpuEvent>();
            for (int i = 0; i < glyphs.Count; i++)
            {
                var g = glyphs[i];
                Add(list, g, i, LyricGpuEventKind.Appear, g.start);
                Add(list, g, i, LyricGpuEventKind.Assembled, g.start + Mathf.Min(g.enter, g.end - g.start));
                if (g.HasRebuild)
                {
                    Add(list, g, i, LyricGpuEventKind.RebuildStart, g.rebuildStart);
                    Add(list, g, i, LyricGpuEventKind.RebuildEnd, g.rebuildStart + g.rebuildSeconds);
                }
                Add(list, g, i, LyricGpuEventKind.ScatterStart, g.end);
                Add(list, g, i, LyricGpuEventKind.Gone, g.end + g.scatterTime);
            }
            list.Sort(delegate (LyricGpuEvent a, LyricGpuEvent b)
            {
                int c = a.time.CompareTo(b.time);
                if (c != 0) return c;
                c = a.glyph.CompareTo(b.glyph);
                return c != 0 ? c : ((int)a.kind).CompareTo((int)b.kind);
            });
            return list;
        }

        static void Add(List<LyricGpuEvent> list, LyricGpuGlyph g, int index, LyricGpuEventKind kind, float time)
        {
            var pose = LyricGpuEval.Evaluate(g, time);
            list.Add(new LyricGpuEvent
            {
                time = time, kind = kind, glyph = index, planTrack = g.planTrack, line = g.line, character = g.character,
                position = g.trackOffset + pose.position * g.trackScale
            });
        }

        // Stepped 0/1 keys for an "m_IsActive" curve that switches an emitter object on for `hold` seconds after each selected event.
        // Overlapping windows are merged; keys outside [0, duration] are dropped.
        public static List<ClipKey> ActiveKeys(IEnumerable<LyricGpuEvent> selected, float hold, float duration)
        {
            var windows = new List<float[]>();
            foreach (var e in selected) windows.Add(new[] { e.time, e.time + Mathf.Max(0, hold) });
            windows.Sort(delegate (float[] a, float[] b) { return a[0].CompareTo(b[0]); });
            var merged = new List<float[]>();
            foreach (var w in windows)
            {
                if (merged.Count > 0 && w[0] <= merged[merged.Count - 1][1]) merged[merged.Count - 1][1] = Mathf.Max(merged[merged.Count - 1][1], w[1]);
                else merged.Add(new[] { w[0], w[1] });
            }
            var keys = new List<ClipKey>();
            bool activeAtZero = merged.Count > 0 && merged[0][0] <= 0 && merged[0][1] > 0;
            keys.Add(new ClipKey(0, activeAtZero ? 1 : 0));
            foreach (var w in merged)
            {
                if (w[1] <= 0 || w[0] > duration) continue;
                if (w[0] > 0) keys.Add(new ClipKey(w[0], 1));
                if (w[1] <= duration) keys.Add(new ClipKey(w[1], 0));
            }
            return keys;
        }

        public static string ToTsv(IList<LyricGpuEvent> events)
        {
            var sb = new System.Text.StringBuilder("time_seconds\tevent\ttrack\tline\tcharacter\tx\ty\tz\n");
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            foreach (var e in events)
                sb.Append(e.time.ToString("R", inv)).Append('\t').Append(e.kind).Append('\t').Append(e.planTrack).Append('\t').Append(e.line).Append('\t').Append(e.character).Append('\t')
                  .Append(e.position.x.ToString("R", inv)).Append('\t').Append(e.position.y.ToString("R", inv)).Append('\t').Append(e.position.z.ToString("R", inv)).Append('\n');
            return sb.ToString();
        }
    }
}
