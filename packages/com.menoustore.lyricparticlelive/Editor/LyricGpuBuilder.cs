using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace LyricParticleLive
{
    // GPU-integrated lyrics (Phase B1 PoC), Unity half 1/2: glyph atlas, merged Mesh, Glyph Data texture, Material.
    // Everything is created in memory (no asset is written here). The legacy LyricTimelineBuilder / LyricBuilder are not touched.
    public sealed class LyricGpuBuild : IDisposable
    {
        public LyricPerformanceExportPlan plan;
        public LyricGpuLayoutResult layout;
        public Texture2D atlas;
        public readonly List<Mesh> meshes = new List<Mesh>();
        public readonly List<Texture2D> dataTextures = new List<Texture2D>();
        public readonly List<Material> materials = new List<Material>();

        public void Dispose()
        {
            foreach (var m in meshes) if (m && !AssetDatabase.Contains(m)) Object.DestroyImmediate(m);
            foreach (var t in dataTextures) if (t && !AssetDatabase.Contains(t)) Object.DestroyImmediate(t);
            foreach (var m in materials) if (m && !AssetDatabase.Contains(m)) Object.DestroyImmediate(m);
            if (atlas && !AssetDatabase.Contains(atlas)) Object.DestroyImmediate(atlas);
        }
    }

    public static class LyricGpuBuilder
    {
        // Glyph metrics from the existing LyricFontAtlas (one per track); the per-line region and the per-track region of the merged atlas are applied to the UVs.
        sealed class AtlasFontSource : ILyricGpuFontSource
        {
            public LyricFontAtlas[] fonts;
            public Rect[] trackRegion;
            public float unit = 1;   // 64 / the pixel size the atlas was rasterised at: metrics stay in the 64 px units the layout expects

            public bool TryGet(int planTrack, int line, char c, out LyricGpuGlyphMetrics m)
            {
                m = default(LyricGpuGlyphMetrics);
                var group = fonts[planTrack].lines[line];
                CharacterInfo info;
                if (!group.characters.TryGetValue(c, out info)) return false;
                var lr = group.region; var tr = trackRegion[planTrack];
                Func<Vector2, Vector2> map = uv =>
                {
                    float u = lr.x + uv.x * lr.width, v = lr.y + uv.y * lr.height;
                    return new Vector2(tr.x + u * tr.width, tr.y + v * tr.height);
                };
                m = new LyricGpuGlyphMetrics
                {
                    advance = info.advance * unit, minX = info.minX * unit, maxX = info.maxX * unit, minY = info.minY * unit, maxY = info.maxY * unit,
                    uvBottomLeft = map(info.uvBottomLeft), uvBottomRight = map(info.uvBottomRight),
                    uvTopLeft = map(info.uvTopLeft), uvTopRight = map(info.uvTopRight),
                    hasImage = info.glyphWidth != 0 && info.glyphHeight != 0
                };
                return true;
            }
        }

        public static LyricGpuBuild Build(LyricPerformance performance, LyricGpuBuildOptions options)
        {
            var plan = LyricPerformanceExportPlan.Create(performance);
            if (!plan.IsValid) throw new InvalidOperationException(string.Join("\n", plan.errors.ToArray()));
            var shader = Shader.Find(LyricGpuFormat.ShaderName);
            if (!shader) throw new InvalidOperationException("GpuLyric.shader が見つかりません。");
            options = options ?? new LyricGpuBuildOptions();
            var build = new LyricGpuBuild { plan = plan };
            var source = new AtlasFontSource { fonts = new LyricFontAtlas[plan.tracks.Count], trackRegion = new Rect[plan.tracks.Count] };
            var textures = new List<Texture2D>();
            int pixels = options.visual ? options.visual.GlyphPixels : LyricVisualSettings.DefaultGlyphPixels;   // 3.0: sharper big text on request; 64 = the previous atlas
            source.unit = LyricGpuFormat.Pixels / pixels;
            try
            {
                // 1. glyph atlas: reuse LyricFontAtlas per track, then pack the tracks into ONE atlas (single Material).
                for (int i = 0; i < plan.tracks.Count; i++)
                {
                    var song = plan.tracks[i].track.song;
                    song.Validate();
                    try { source.fonts[i] = LyricFontAtlas.Build(song, pixels); }
                    catch (Exception ex) { throw new InvalidOperationException("トラック「" + plan.tracks[i].track.name + "」：" + ex.GetBaseException().Message, ex); }
                    textures.Add(source.fonts[i].texture);
                    source.trackRegion[i] = new Rect(0, 0, 1, 1);
                }
                if (textures.Count == 1) { build.atlas = textures[0]; textures.Clear(); }
                else
                {
                    build.atlas = new Texture2D(2, 2, TextureFormat.RGBA32, false, true) { name = "GlyphAtlas", wrapMode = TextureWrapMode.Clamp };
                    var regions = build.atlas.PackTextures(textures.ToArray(), 2, 8192, false);
                    for (int i = 0; i < regions.Length; i++) source.trackRegion[i] = regions[i];
                }

                // 2. layout (pure) -> merged mesh arrays + glyph texels
                build.layout = LyricGpuLayout.Build(plan, source, options);

                // 3. Unity objects, one set per group (Renderer)
                foreach (var group in build.layout.groups)
                {
                    var mesh = new Mesh { name = group.name + "_Mesh", indexFormat = group.VertexCount > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
                    mesh.vertices = group.vertices; mesh.uv = group.uv;
                    mesh.SetUVs(1, new List<Vector3>(group.centerAndId)); mesh.SetUVs(2, new List<Vector3>(group.seeds));
                    mesh.SetTriangles(group.indices, 0);
                    var bounds = new Bounds(); bounds.SetMinMax(group.boundsMin, group.boundsMax);
                    mesh.bounds = bounds;
                    build.meshes.Add(mesh);

                    var data = new Texture2D(group.TexelsPerGlyph, group.glyphs.Count, TextureFormat.RGBAFloat, false, true)
                    { name = group.name + "_GlyphData", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
                    data.SetPixelData(group.texels, 0);
                    data.Apply(false, false);
                    build.dataTextures.Add(data);

                    var material = new Material(shader) { name = group.name + "_Material" };
                    material.SetTexture("_MainTex", build.atlas);
                    material.SetTexture("_GlyphData", data);
                    material.SetFloat("_SongTime", -1);
                    build.materials.Add(material);
                }
                return build;
            }
            catch { build.Dispose(); throw; }
            finally { foreach (var t in textures) if (t) Object.DestroyImmediate(t); }
        }
    }
}
