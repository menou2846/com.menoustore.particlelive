using System.Collections.Generic;
using UnityEngine;

namespace LyricParticleLive
{
    // Dedicated demo for Glow / Color / Outline (D3B-1). One English track, eight scenes one after another, meant to be judged WITHOUT any Bloom:
    // 1 plain white lyric, 2 soft glow, 3 blue-violet with a few pink characters, 4 one character shining strongly, 5 giant thin outline word,
    // 6 foreground and background lines with different glow, 7 flash on appearance that settles, 8 glowing while disappearing.
    // Scenes 5 and 6 borrow the D3A layout presets; the other lines keep the legacy layout. Built in memory; EPHEMERA data is never read or changed.
    public static class LyricVisualDemoData
    {
        public static readonly string[] Scenes =
        {
            "1 白い通常歌詞", "2 柔らかなGlow", "3 青紫＋部分的なピンク", "4 特定の文字だけ強く発光", "5 巨大な薄いOutline文字", "6 前景と背景で発光量を変える", "7 出現時に光って落ち着く", "8 発光しながら消える"
        };

        public static LyricVisualSettings Create(string windowsFont, out LyricPerformance performance, out LyricSong song, out LyricTypographySettings typography)
        {
            song = ScriptableObject.CreateInstance<LyricSong>();
            song.name = "GlowDemo_EN"; song.useWindowsFont = true; song.windowsFont = windowsFont;
            song.includeMusic = false; song.divisions = 6; song.height = .22f; song.scatterDistance = .65f;
            Line(song, "Plain white", .5f, 4f, .8f);                  // 0: scene 1
            Line(song, "Soft glow", 5f, 9f, .8f);                     // 1: scene 2
            Line(song, "Violet night", 10f, 14f, .8f);                // 2: scene 3
            Line(song, "Shine on you", 15f, 19f, .8f);                // 3: scene 4
            Line(song, "DREAM", 20f, 25f, .8f);                       // 4: scene 5
            Line(song, "FRONT", 26f, 30f, .8f);                       // 5: scene 6 (foreground)
            Line(song, "back light", 26f, 30f, .8f);                  // 6: scene 6 (background)
            Line(song, "Flash in", 31f, 35f, .8f);                    // 7: scene 7
            Line(song, "Fade away", 36f, 40f, 1.8f);                  // 8: scene 8 (long exit so the glow can outlive the body)

            performance = ScriptableObject.CreateInstance<LyricPerformance>();
            performance.name = "GlowDemo";
            var track = performance.Add(song, LyricTrackRole.Original); track.positionOffset = Vector3.zero; track.scale = 1;

            typography = ScriptableObject.CreateInstance<LyricTypographySettings>();
            typography.name = "GlowDemo_Typography"; typography.performance = performance;
            typography.lines.Add(new LyricLineLayout { trackIndex = 0, lineIndex = 4, preset = LyricLayoutPreset.BackgroundGiant });
            typography.lines.Add(new LyricLineLayout { trackIndex = 0, lineIndex = 5, preset = LyricLayoutPreset.ForegroundEmphasis, scale = .9f });
            typography.lines.Add(new LyricLineLayout { trackIndex = 0, lineIndex = 6, preset = LyricLayoutPreset.Layered, depth = LyricDepthLayer.Background });

            var violet = new Color(.55f, .5f, 1f); var pink = new Color(1f, .55f, .8f);
            var s = ScriptableObject.CreateInstance<LyricVisualSettings>();
            s.name = "GlowDemo_Visual"; s.performance = performance; s.typography = typography;
            s.lines.Add(new LyricLineVisual { trackIndex = 0, lineIndex = 0, style = LyricGlyphStyle.Normal, hasColor = true, color = new Color(.96f, .96f, 1f) });
            s.lines.Add(new LyricLineVisual { trackIndex = 0, lineIndex = 1, style = LyricGlyphStyle.Glow, glow = 1f, haloWidth = .3f, coreWhite = .7f, core = 1.2f });
            var night = new LyricLineVisual { trackIndex = 0, lineIndex = 2, style = LyricGlyphStyle.Glow, hasColor = true, color = violet, glow = 1.2f, haloWidth = .28f, coreWhite = .25f };
            for (int i = 7; i <= 11; i++) night.chars.Add(new LyricCharVisual { index = i, hasColor = true, color = pink });   // "night"

            s.lines.Add(night);
            var shine = new LyricLineVisual { trackIndex = 0, lineIndex = 3, style = LyricGlyphStyle.Glow, glow = .35f, haloWidth = .22f, coreWhite = .5f };
            shine.chars.Add(new LyricCharVisual { index = 9, glowMultiplier = 5, haloWidthMultiplier = 1.5f });
            s.lines.Add(shine);
            s.lines.Add(new LyricLineVisual { trackIndex = 0, lineIndex = 4, style = LyricGlyphStyle.Outline, hasColor = true, color = new Color(.8f, .85f, 1f), opacity = .45f, fillOpacity = 0, outlineWidth = .012f });
            s.lines.Add(new LyricLineVisual { trackIndex = 0, lineIndex = 5, style = LyricGlyphStyle.Glow, glow = 1.8f, haloWidth = .3f, coreWhite = .8f, core = 1.4f });
            s.lines.Add(new LyricLineVisual { trackIndex = 0, lineIndex = 6, style = LyricGlyphStyle.Glow, hasColor = true, color = violet, glow = .5f, haloWidth = .2f, opacity = .8f });
            s.lines.Add(new LyricLineVisual { trackIndex = 0, lineIndex = 7, style = LyricGlyphStyle.Glow, glow = .6f, haloWidth = .3f, coreWhite = .6f, flash = 3f, flashSeconds = .8f });
            s.lines.Add(new LyricLineVisual { trackIndex = 0, lineIndex = 8, style = LyricGlyphStyle.Glow, glow = 1.5f, haloWidth = .3f, coreWhite = .6f, glowEnd = .6f, glowOut = 1.2f });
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
