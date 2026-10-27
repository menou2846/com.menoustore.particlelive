using UnityEngine;

namespace LyricParticleLive
{
    // Unity half of the ink atlas: copies the alpha channel of the (readable) glyph atlas, bottom row first like Texture2D.GetPixels32.
    public static class LyricInkAtlasReader
    {
        public static LyricInkAtlas FromTexture(Texture2D atlas)
        {
            var pixels = atlas.GetPixels32();
            var alpha = new byte[pixels.Length];
            for (int i = 0; i < pixels.Length; i++) alpha[i] = pixels[i].a;
            return new LyricInkAtlas(atlas.width, atlas.height, alpha);
        }
    }
}
