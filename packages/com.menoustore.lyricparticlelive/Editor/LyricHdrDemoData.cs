using System.Collections.Generic;
using UnityEngine;

namespace LyricParticleLive
{
    // Dedicated demo for D3B-3 (Bloom-first): the HDR core follows the glyph's state. Judge it with the world's Bloom ON (Threshold 1, Intensity 1, Soft Knee 0.5,
    // Diffusion 7): every value above 1 here is meant to bloom. Six scenes: 1 per-character HDR levels, 2 gathering glyph that shines and settles, 3 charge and burst,
    // 4 scattering exit that keeps glowing while it fades, 5 melting away, 6 a diagonal line with an emphasised word and a bigger boost for it.
    // Built in memory; EPHEMERA data is never read or changed. The other demos are untouched.
    public static class LyricHdrDemoData
    {
        public static readonly string[] Scenes =
        {
            "1 文字ごとのHDR強度", "2 集まって光り、落ち着く", "3 溜めて弾ける", "4 散りながら光を残して消える", "5 Dissolveで溶ける", "6 斜め配置の強調語"
        };

        public static LyricVisualSettings Create(string windowsFont, out LyricPerformance performance, out LyricSong song, out LyricTypographySettings typography)
        {
            song = ScriptableObject.CreateInstance<LyricSong>();
            song.name = "HdrDemo_EN"; song.useWindowsFont = true; song.windowsFont = windowsFont;
            song.includeMusic = false; song.divisions = 6; song.height = .22f; song.scatterDistance = .65f;
            Line(song, "Soft Bright Shine", .5f, 4.5f, 1f, false);        // 0: scene 1
            Line(song, "Gather the light", 5.5f, 10f, 1f, true);          // 1: scene 2
            Line(song, "Burst of stars", 11f, 16f, 1f, true);             // 2: scene 3
            Line(song, "Scatter away", 17f, 21f, 1.6f, true);             // 3: scene 4
            Line(song, "Melt into night", 22f, 26.5f, 1.8f, true);        // 4: scene 5
            Line(song, "Shine on you tonight", 28f, 33f, 1.2f, true);     // 5: scene 6

            performance = ScriptableObject.CreateInstance<LyricPerformance>();
            performance.name = "HdrDemo";
            var track = performance.Add(song, LyricTrackRole.Original); track.positionOffset = Vector3.zero; track.scale = 1;

            typography = ScriptableObject.CreateInstance<LyricTypographySettings>();
            typography.name = "HdrDemo_Typography"; typography.performance = performance;
            typography.lines.Add(new LyricLineLayout { trackIndex = 0, lineIndex = 5, preset = LyricLayoutPreset.Diagonal, emphasis = new List<LyricCharEmphasis> { new LyricCharEmphasis { index = 6, scale = 1.5f }, new LyricCharEmphasis { index = 7, scale = 1.5f }, new LyricCharEmphasis { index = 8, scale = 1.5f } } });

            var s = ScriptableObject.CreateInstance<LyricVisualSettings>();
            s.name = "HdrDemo_Visual"; s.performance = performance; s.typography = typography;
            // scene 1: the three words shine at three levels (static HDR core per character)
            var levels = Base(0, 1.2f);
            for (int i = 5; i <= 10; i++) levels.chars.Add(new LyricCharVisual { index = i, coreBoost = 1.2f });     // "Bright"
            for (int i = 12; i <= 16; i++) levels.chars.Add(new LyricCharVisual { index = i, coreBoost = 2.8f });    // "Shine"
            s.lines.Add(levels);
            var gather = Base(1, 1.6f); gather.arriveBoost = 2.5f; gather.flash = 1.8f; gather.flashSeconds = .6f; gather.stateDust = .5f; s.lines.Add(gather);
            var burst = Base(2, 1.6f); burst.burstAt = .5f; burst.burstSeconds = .9f; burst.burstBoost = 3f; burst.stateDust = .5f; s.lines.Add(burst);
            var scatter = Base(3, 1.6f); scatter.exitBoost = 2.5f; scatter.stateDust = .5f; s.lines.Add(scatter);
            var melt = Base(4, 1.6f); melt.dissolve = 1f; melt.exitBoost = 2f; melt.sparkle = .2f; s.lines.Add(melt);
            var shine = Base(5, 1.4f); shine.hasColor = true; shine.color = new Color(.85f, .85f, 1f); shine.sparkle = .15f; shine.arriveBoost = 1.5f; shine.exitBoost = 1.5f; shine.stateDust = .3f;
            for (int i = 6; i <= 8; i++) shine.chars.Add(new LyricCharVisual { index = i, coreBoost = 1.8f, boostMultiplier = 2f, sparkleMultiplier = 2.5f, glowMultiplier = 1.5f });   // "on y" -> the emphasised word
            s.lines.Add(shine);
            return s;
        }

        // Bloom-first line: near glow only (no far cloud), a white core, the given HDR core.
        static LyricLineVisual Base(int line, float core)
        {
            var l = LyricVisualSettings.NewLine(0, line);
            l.style = LyricGlyphStyle.Glow; l.glow = .8f; l.haloWidth = .15f; l.coreWhite = .5f; l.core = core;
            return l;
        }

        static LyricLine Line(LyricSong song, string text, float start, float end, float scatterTime, bool gather)
        {
            var line = new LyricLine { text = text, start = start, end = end, customStyle = true, style = song.DefaultStyle(), spacing = song.spacing, stagger = .05f };
            line.style.entrance = 4; line.style.exit = 0; line.style.scatterTime = scatterTime; line.style.scatterDistance = .6f; line.style.enter = .8f;
            line.style.assembleOnEnter = gather;
            line.SyncCharacters();
            song.lines.Add(line);
            return line;
        }
    }
}
