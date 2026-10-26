using UnityEngine;

namespace LyricParticleLive
{
    // Dedicated demo for the D3B-2 helpers (sparkle / dissolve / mist). Bloom-first (D3B-2.1: HDR core, far cloud off, weak mist): judge it with the world's Bloom ON, the lit glyph is the star and the
    // helpers only add texture. Six scenes one after another: 1 glow only (the reference), 2 a little sparkle, 3 one emphasised word sparkling more,
    // 4 misty halo, 5 melting away with dust, 6 a diagonal line and a giant background word with sparkle + dissolve.
    // Built in memory; EPHEMERA data is never read or changed. The Glow demo (D3B-1) is not touched.
    public static class LyricDustDemoData
    {
        public static readonly string[] Scenes =
        {
            "1 Glowのみ（基準）", "2 少量のSparkle", "3 強調語だけSparkleを増やす", "4 Mistで霞む光", "5 Dissolveで溶けて消える", "6 斜め配置と巨大背景文字"
        };

        public static LyricVisualSettings Create(string windowsFont, out LyricPerformance performance, out LyricSong song, out LyricTypographySettings typography)
        {
            song = ScriptableObject.CreateInstance<LyricSong>();
            song.name = "DustDemo_EN"; song.useWindowsFont = true; song.windowsFont = windowsFont;
            song.includeMusic = false; song.divisions = 6; song.height = .22f; song.scatterDistance = .65f;
            Line(song, "Pure light", .5f, 4f, .8f);                   // 0: scene 1
            Line(song, "Starlit sky", 5f, 9f, .8f);                   // 1: scene 2
            Line(song, "Wish upon a star", 10f, 14.5f, .8f);          // 2: scene 3
            Line(song, "Misty glow", 15.5f, 19.5f, .8f);              // 3: scene 4
            Line(song, "Melt away", 20.5f, 24.5f, 1.8f);              // 4: scene 5 (long exit so the melt can be seen)
            Line(song, "Falling stars", 26f, 31f, 1.6f);              // 5: scene 6 (diagonal)
            Line(song, "NIGHT", 26f, 31f, 1.6f);                      // 6: scene 6 (giant background)

            performance = ScriptableObject.CreateInstance<LyricPerformance>();
            performance.name = "DustDemo";
            var track = performance.Add(song, LyricTrackRole.Original); track.positionOffset = Vector3.zero; track.scale = 1;

            typography = ScriptableObject.CreateInstance<LyricTypographySettings>();
            typography.name = "DustDemo_Typography"; typography.performance = performance;
            typography.lines.Add(new LyricLineLayout { trackIndex = 0, lineIndex = 5, preset = LyricLayoutPreset.Diagonal });
            typography.lines.Add(new LyricLineLayout { trackIndex = 0, lineIndex = 6, preset = LyricLayoutPreset.BackgroundGiant });

            var s = ScriptableObject.CreateInstance<LyricVisualSettings>();
            s.name = "DustDemo_Visual"; s.performance = performance; s.typography = typography;
            s.lines.Add(new LyricLineVisual { trackIndex = 0, lineIndex = 0, style = LyricGlyphStyle.Glow, glow = 1f, haloWidth = .2f, coreWhite = .6f, core = 1.8f, farCloud = 0 });
            s.lines.Add(new LyricLineVisual { trackIndex = 0, lineIndex = 1, style = LyricGlyphStyle.Glow, glow = 1f, haloWidth = .2f, coreWhite = .6f, core = 1.8f, farCloud = 0, sparkle = .35f });
            var wish = new LyricLineVisual { trackIndex = 0, lineIndex = 2, style = LyricGlyphStyle.Glow, glow = .9f, haloWidth = .2f, coreWhite = .5f, core = 1.5f, hasColor = true, color = new Color(.8f, .82f, 1f), sparkle = .2f, farCloud = 0 };
            for (int i = 12; i <= 15; i++) wish.chars.Add(new LyricCharVisual { index = i, glowMultiplier = 2, sparkleMultiplier = 3.5f });   // "star"
            s.lines.Add(wish);
            s.lines.Add(new LyricLineVisual { trackIndex = 0, lineIndex = 3, style = LyricGlyphStyle.Glow, glow = 1.2f, haloWidth = .3f, coreWhite = .6f, core = 1.8f, farCloud = .12f, mist = .25f, sparkle = .15f });
            s.lines.Add(new LyricLineVisual { trackIndex = 0, lineIndex = 4, style = LyricGlyphStyle.Glow, glow = 1f, haloWidth = .2f, coreWhite = .6f, core = 1.8f, farCloud = 0, dissolve = 1f, dissolveEdge = .2f, dissolveDrift = .35f, sparkle = .15f });
            s.lines.Add(new LyricLineVisual { trackIndex = 0, lineIndex = 5, style = LyricGlyphStyle.Glow, glow = 1.1f, haloWidth = .2f, coreWhite = .5f, core = 1.6f, farCloud = 0, hasColor = true, color = new Color(.85f, .8f, 1f), sparkle = .3f, dissolve = .8f });
            s.lines.Add(new LyricLineVisual { trackIndex = 0, lineIndex = 6, style = LyricGlyphStyle.Outline, hasColor = true, color = new Color(.7f, .75f, 1f), opacity = .4f, fillOpacity = 0, outlineWidth = .012f, sparkle = .25f, sparkleReach = .12f, dissolve = 1f, farCloud = 0 });
            return s;
        }

        static LyricLine Line(LyricSong song, string text, float start, float end, float scatterTime)
        {
            var line = new LyricLine { text = text, start = start, end = end, customStyle = true, style = song.DefaultStyle(), spacing = song.spacing, stagger = .05f };
            line.style.entrance = 4; line.style.exit = 0; line.style.scatterTime = scatterTime; line.style.scatterDistance = .6f; line.style.enter = .5f;
            line.SyncCharacters();
            song.lines.Add(line);
            return line;
        }
    }
}
