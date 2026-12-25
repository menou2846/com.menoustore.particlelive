using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace LyricParticleLive
{
    // Kept in its own file named after the class (see LyricTypographySettings): Unity binds a ScriptableObject asset to the MonoScript of the file with the same name.
    // Editor-side colour / glow / outline asset of a LyricPerformance. LyricSong / LyricPerformance and the typography layout are never changed;
    // a line without an entry (or with an all-default entry) is drawn exactly as before.
    public class LyricVisualSettings : ScriptableObject
    {
        public LyricPerformance performance;                 // optional: used by the editor to list the lines and to export
        public LyricTypographySettings typography;           // optional companion layout (D3A) used at export; the layout itself is never changed here
        public List<LyricLineVisual> lines = new List<LyricLineVisual>();
        // 3.0: pixel size the glyphs are rasterised at for the GPU lyric atlas. 0 = 64 (the previous output, byte for byte). Larger = sharper big text, a larger atlas texture.
        public int glyphPixels;
        public const int DefaultGlyphPixels = 64, MaxGlyphPixels = 256;
        public int GlyphPixels { get { return glyphPixels <= 0 ? DefaultGlyphPixels : Mathf.Clamp(glyphPixels, 32, MaxGlyphPixels); } }

        public LyricLineVisual Find(int trackIndex, int lineIndex)
        {
            foreach (var l in lines) if (l != null && l.trackIndex == trackIndex && l.lineIndex == lineIndex) return l;
            return null;
        }

        // A fresh line made by the editor (menus): Bloom-first defaults - no far cloud, everything else neutral. A line deserialised from an older asset keeps
        // its own values (the far cloud then stays at the legacy strength), so existing settings render as before.
        public static LyricLineVisual NewLine(int trackIndex, int lineIndex)
        {
            return new LyricLineVisual { trackIndex = trackIndex, lineIndex = lineIndex, farCloud = LyricVisualParams.NewFarCloud };
        }

        // Ranges and duplicates only (no performance needed). Existence of tracks / lines / characters is checked against the real data by the layout.
        public List<string> Validate()
        {
            var errors = new List<string>();
            if (lines == null) { errors.Add("行の設定がありません。"); return errors; }
            if (lines.Count > LyricVisualParams.MaxLines) errors.Add("行の設定が多すぎます（最大 " + LyricVisualParams.MaxLines + "）。");
            var seen = new HashSet<string>();
            for (int i = 0; i < lines.Count; i++)
            {
                var l = lines[i];
                string label = "ビジュアル設定" + (i + 1) + (l == null ? "" : "（トラック" + l.trackIndex + " / " + (l.lineIndex + 1) + "行目）") + "：";
                LyricVisualParams.ValidateLine(l, label, errors);
                if (l != null && !seen.Add(l.trackIndex + "/" + l.lineIndex)) errors.Add(label + "同じ行の設定が重複しています。");
            }
            return errors;
        }

        public LyricVisualSettings Clone()
        {
            var c = CreateInstance<LyricVisualSettings>();
            c.name = name; c.performance = performance; c.typography = typography; c.glyphPixels = glyphPixels;
            foreach (var l in lines) c.lines.Add(l == null ? null : l.Copy());
            return c;
        }
    }
}
