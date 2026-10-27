using System;
using System.Collections.Generic;
using UnityEngine;

namespace LyricParticleLive
{
    // D3B-4B Phase 1: particle emission from the REAL ink of the glyphs, Unity-independent half. Pure functions + plain data.
    //
    // Sources of truth (all produced by the existing GPU lyric build, nothing new is measured):
    //   - ink coverage : the glyph atlas alpha (the same texel the GpuLyric shader multiplies the fragment with), addressed through the glyph's
    //                    metrics UV rectangle (LyricGpuGlyphMetrics) exactly like the tile mesh does (LyricGpuLayout.Bilerp);
    //   - tiles        : the div x div tile grid of the glyph and its per-tile scatter seed (System.Random(line * 10007 + character), y then x);
    //   - pose         : LyricGpuEval.Evaluate / VertexPosition (the CPU reference of the shader) at the event time.
    // So a point has the position the shader would draw that spot of the glyph at, at that moment, and the direction its tile flies off in.
    public sealed class LyricInkAtlas
    {
        public int width, height;
        public byte[] alpha;                   // width * height, row 0 = bottom (Texture2D order)

        public LyricInkAtlas(int width, int height, byte[] alpha)
        {
            if (width <= 0 || height <= 0 || alpha == null || alpha.Length != width * height) throw new ArgumentException("ink atlas size mismatch");
            this.width = width; this.height = height; this.alpha = alpha;
        }

        // Bilinear coverage 0..1 at uv (clamped), texel centres at (i + .5) / size.
        public float Sample(Vector2 uv)
        {
            float x = Mathf.Clamp(uv.x * width - .5f, 0, width - 1), y = Mathf.Clamp(uv.y * height - .5f, 0, height - 1);
            int x0 = (int)Mathf.Floor(x), y0 = (int)Mathf.Floor(y), x1 = Math.Min(width - 1, x0 + 1), y1 = Math.Min(height - 1, y0 + 1);
            float fx = x - x0, fy = y - y0;
            float a = alpha[y0 * width + x0], b = alpha[y0 * width + x1], c = alpha[y1 * width + x0], d = alpha[y1 * width + x1];
            return (a + (b - a) * fx + (c + (d - c) * fx - (a + (b - a) * fx)) * fy) / 255f;
        }
    }

    public struct LyricInkPoint
    {
        public Vector3 position;     // output-root space, at the pose time
        public Vector3 direction;    // unit; the tile's scatter seed turned by the glyph rotation
        public int tile;             // ty * div + tx of the glyph's tile grid
    }

    // Points of one burst's glyph plus the identity they belong to.
    public sealed class LyricInkCloud
    {
        public Vector3[] positions;        // relative to the window centre (the Particle System's local space)
        public Vector3[] normals;          // unit emission directions
        public int[] glyphOfPoint;         // index into `glyphs`
        public readonly List<string> glyphs = new List<string>();   // "track|line|character" of each glyph in the cloud
        public int Count { get { return positions == null ? 0 : positions.Length; } }
    }

    public static class LyricInkSampler
    {
        public const float Threshold = .35f;      // coverage a cell needs to count as ink
        const int MinGrid = 12, MaxGrid = 48;

        public static string GlyphKey(LyricGpuGlyph g) { return g.planTrack + "|" + g.line + "|" + g.character; }

        // Same sequence as LyricGpuLayout.BuildMesh: three NextDouble() per tile, tiles in y-then-x order.
        public static Vector3[] TileSeeds(LyricGpuGlyph g)
        {
            var rng = new System.Random(g.line * 10007 + g.character);
            var seeds = new Vector3[g.div * g.div];
            for (int i = 0; i < seeds.Length; i++)
                seeds[i] = new Vector3((float)rng.NextDouble() * 2 - 1, (float)rng.NextDouble() * 2 - 1, (float)rng.NextDouble() * 2 - 1);
            return seeds;
        }

        // Atlas UV of a point (x, y in 0..1 over the glyph rectangle), the Bilerp of the tile mesh.
        public static Vector2 Uv(LyricGpuGlyphMetrics m, float x, float y)
        {
            float bx = m.uvBottomLeft.x + (m.uvBottomRight.x - m.uvBottomLeft.x) * x, by = m.uvBottomLeft.y + (m.uvBottomRight.y - m.uvBottomLeft.y) * x;
            float tx = m.uvTopLeft.x + (m.uvTopRight.x - m.uvTopLeft.x) * x, ty = m.uvTopLeft.y + (m.uvTopRight.y - m.uvTopLeft.y) * x;
            return new Vector2(bx + (tx - bx) * y, by + (ty - by) * y);
        }

        static uint Hash(uint x) { x ^= x >> 16; x *= 0x7feb352d; x ^= x >> 15; x *= 0x846ca68b; x ^= x >> 16; return x; }
        static float Unit(uint h) { return (h & 0xFFFFFF) / (float)0x1000000; }

        // `count` points on the ink of the glyph, deterministic, spread over the ink area (jittered cells of an ink-only candidate list that is
        // walked in a hashed order). A glyph without ink (space, empty rectangle) yields no points: nothing is ever emitted on blank area.
        // poseTime = the moment whose pose places the points (ScatterStart time for a burst, Assembled time for an arrival).
        public static List<LyricInkPoint> Sample(LyricGpuGlyph g, LyricInkAtlas atlas, int count, float poseTime)
        {
            var result = new List<LyricInkPoint>();
            if (g == null || atlas == null || count <= 0 || !g.metrics.hasImage || g.div < 1) return result;
            int grid = Math.Max(MinGrid, Math.Min(MaxGrid, g.div * 3));
            var cells = new List<int>();
            for (int cy = 0; cy < grid; cy++)
                for (int cx = 0; cx < grid; cx++)
                    if (atlas.Sample(Uv(g.metrics, (cx + .5f) / grid, (cy + .5f) / grid)) >= Threshold) cells.Add(cy * grid + cx);
            if (cells.Count == 0) return result;

            var pose = LyricGpuEval.Evaluate(g, poseTime);
            var seeds = TileSeeds(g);
            uint seed = (uint)(g.line * 10007 + g.character) * 2654435761u + 12345u;
            // hashed walk through the candidate list: a different cell for every k, each cell again (with a new jitter) once the list is used up
            int n = cells.Count; int offset = (int)(Hash(seed) % (uint)n), stride = 1;
            for (int s = (int)(Hash(seed + 1) % (uint)n) | 1; s < n + 1; s += 2) { if (Gcd(s, n) == 1) { stride = s; break; } }
            for (int k = 0; k < count; k++)
            {
                int cell = cells[(int)(((long)offset + (long)k * stride) % n)];
                int cx = cell % grid, cy = cell / grid;
                float jx = Unit(Hash(seed + (uint)k * 2 + 100)), jy = Unit(Hash(seed + (uint)k * 2 + 101));
                float x = (cx + jx) / grid, y = (cy + jy) / grid;
                if (atlas.Sample(Uv(g.metrics, x, y)) < Threshold * .6f) { x = (cx + .5f) / grid; y = (cy + .5f) / grid; }   // the jitter left the ink: use the cell centre
                int tx = Math.Min(g.div - 1, (int)(x * g.div)), ty = Math.Min(g.div - 1, (int)(y * g.div));
                int tile = ty * g.div + tx;
                float qw = g.QuadW, qh = g.QuadH;
                var vertex = new Vector3((x - .5f) * g.meshW, (y - .5f) * g.meshH, 0);
                var center = new Vector2(((tx + .5f) / g.div - .5f) * qw, ((ty + .5f) / g.div - .5f) * qh);
                var position = LyricGpuEval.VertexPosition(g, pose, vertex, center, seeds[tile]);
                var dir = LyricGpuEval.RotateEuler(pose.euler, seeds[tile]).normalized;
                if (dir.sqrMagnitude < .5f) dir = new Vector3(0, 1, 0);
                result.Add(new LyricInkPoint { position = position, direction = dir, tile = tile });
            }
            return result;
        }

        // Triangle index list for the ink Mesh. Unity's Mesh Shape / Vertex emission does not use a Points-topology mesh (every particle starts at vertex 0,
        // measured in Unity 2022.3.22f1), so the vertices are referenced by Triangles. The list is padded to a multiple of 3 by wrapping around to
        // existing vertices: no vertex is added, none is left out, and the emission stays per vertex (the triangle area is not used).
        public static int[] TriangleIndices(int vertexCount)
        {
            if (vertexCount <= 0) return new int[0];
            var idx = new int[(vertexCount + 2) / 3 * 3];
            for (int i = 0; i < idx.Length; i++) idx[i] = i % vertexCount;
            return idx;
        }

        static int Gcd(int a, int b) { while (b != 0) { int t = a % b; a = b; b = t; } return a; }

        // The cloud of one Particle System window: the points of every glyph that has a burst in it, relative to the window centre.
        // `glyphs` finds the layout glyph of a burst by (track, line, character). Bursts whose glyph is missing are an error (never silently dropped).
        public static LyricInkCloud BuildCloud(LyricFusionWindow window, LyricParticleLayer layer, IDictionary<string, LyricGpuGlyph> glyphs, LyricInkAtlas atlas, List<string> errors)
        {
            var cloud = new LyricInkCloud();
            var pos = new List<Vector3>(); var nor = new List<Vector3>(); var owner = new List<int>();
            var done = new Dictionary<string, int>();
            foreach (var b in window.bursts)
            {
                string key = b.track + "|" + b.line + "|" + b.character;
                if (done.ContainsKey(key)) continue;
                LyricGpuGlyph g;
                if (!glyphs.TryGetValue(key, out g)) { errors.Add("Ink発生: 文字 " + key + " がレイアウトにありません。"); continue; }
                int index = cloud.glyphs.Count; done[key] = index; cloud.glyphs.Add(key);
                foreach (var p in Sample(g, atlas, layer.inkPoints, b.inkTime))
                {
                    pos.Add(p.position - window.center); nor.Add(p.direction); owner.Add(index);
                }
            }
            cloud.positions = pos.ToArray(); cloud.normals = nor.ToArray(); cloud.glyphOfPoint = owner.ToArray();
            return cloud;
        }
    }
}
