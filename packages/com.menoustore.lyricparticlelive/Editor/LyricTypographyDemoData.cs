using System.Collections.Generic;
using UnityEngine;

namespace LyricParticleLive
{
    // Dedicated demo for Typography Layout (D3A). The avatar is assumed to stand at the stage centre (the origin); the scenes run one after another:
    // 1 small lyric overhead, 2 vertical Japanese on the left, 3 diagonal lyric on the right, 4 phrases alternating left / right, 5 giant background word,
    // 6 foreground keyword, 7 several overlapping layers. Built in memory; EPHEMERA data is never read or changed.
    public static class LyricTypographyDemoData
    {
        public const float JaTimeOffset = .4f;
        public static readonly string[] Scenes =
        {
            "1 頭上に小さな歌詞", "2 左側に縦書き", "3 右側に斜めの歌詞", "4 左右交互のフレーズ", "5 背景に巨大文字", "6 前景にキーワード", "7 複数行の重なり"
        };

        public static LyricTypographySettings Create(string windowsFont, out LyricPerformance performance, out LyricSong english, out LyricSong japanese)
        {
            english = NewSong("TypoDemo_EN", windowsFont);
            japanese = NewSong("TypoDemo_JA", windowsFont);
            var en = english.lines; var ja = japanese.lines;
            // English track (index 0)
            Line(english, "Above the stars", .5f, 4f, 4);                                       // en 0: scene 1
            var diagonal = Line(english, "Falling light", 8f, 12f, 4);                          // en 1: scene 3 (keeps the 3D helix path)
            diagonal.style.path = LyricMotion.PathHelix; diagonal.style.move = new Vector3(0, .1f, 0); diagonal.style.radius = .05f; diagonal.style.turns = 1;
            Line(english, "One more time", 12.5f, 14.5f, 4);                                    // en 2..4: scene 4
            Line(english, "Hold on", 14.5f, 16.5f, 4);
            Line(english, "Say it loud", 16.5f, 18.5f, 4);
            Line(english, "HOPE", 19.5f, 25f, 4);                                               // en 5: scene 5
            Line(english, "NOW", 25.5f, 29f, 4);                                                // en 6: scene 6
            Line(english, "Layered words", 30f, 35f, 4);                                        // en 7..8: scene 7
            Line(english, "echo", 31f, 35f, 4);
            // Japanese track (index 1), shifted by JaTimeOffset on the shared axis
            Line(japanese, "星屑の夜に", 4.5f, 8f, 3);                                            // ja 0: scene 2 (vertical)
            Line(japanese, "ひかりのかさなり", 30.5f, 35f, 3);                                    // ja 1: scene 7

            performance = ScriptableObject.CreateInstance<LyricPerformance>();
            performance.name = "TypoDemo";
            var original = performance.Add(english, LyricTrackRole.Original); original.positionOffset = new Vector3(0, 0, 0); original.scale = 1;
            var translation = performance.Add(japanese, LyricTrackRole.Translation); translation.positionOffset = new Vector3(0, 0, 0); translation.scale = 1; translation.timeOffset = JaTimeOffset;

            var s = ScriptableObject.CreateInstance<LyricTypographySettings>();
            s.name = "TypographySettings"; s.performance = performance;
            s.lines.Add(new LyricLineLayout { trackIndex = 0, lineIndex = 0, preset = LyricLayoutPreset.TopCenter, scale = .6f });
            s.lines.Add(new LyricLineLayout { trackIndex = 1, lineIndex = 0, preset = LyricLayoutPreset.VerticalLeft, scale = 1.1f });
            s.lines.Add(new LyricLineLayout { trackIndex = 0, lineIndex = 1, preset = LyricLayoutPreset.Diagonal });
            s.lines.Add(new LyricLineLayout { trackIndex = 0, lineIndex = 2, preset = LyricLayoutPreset.Alternate, emphasis = new List<LyricCharEmphasis> { new LyricCharEmphasis { index = 4, scale = 1.6f } } });
            s.lines.Add(new LyricLineLayout { trackIndex = 0, lineIndex = 3, preset = LyricLayoutPreset.Alternate });
            s.lines.Add(new LyricLineLayout { trackIndex = 0, lineIndex = 4, preset = LyricLayoutPreset.Alternate });
            s.lines.Add(new LyricLineLayout { trackIndex = 0, lineIndex = 5, preset = LyricLayoutPreset.BackgroundGiant });
            s.lines.Add(new LyricLineLayout { trackIndex = 0, lineIndex = 6, preset = LyricLayoutPreset.ForegroundEmphasis });
            s.lines.Add(new LyricLineLayout { trackIndex = 0, lineIndex = 7, preset = LyricLayoutPreset.Layered, emphasis = new List<LyricCharEmphasis> { new LyricCharEmphasis { index = 0, scale = 1.8f } } });
            s.lines.Add(new LyricLineLayout { trackIndex = 0, lineIndex = 8, preset = LyricLayoutPreset.Layered });
            s.lines.Add(new LyricLineLayout { trackIndex = 1, lineIndex = 1, preset = LyricLayoutPreset.Layered });
            return s;
        }

        static LyricSong NewSong(string name, string windowsFont)
        {
            var song = ScriptableObject.CreateInstance<LyricSong>();
            song.name = name; song.useWindowsFont = true; song.windowsFont = windowsFont;
            song.includeMusic = false; song.divisions = 6; song.height = .22f; song.scatterDistance = .65f;
            return song;
        }

        static LyricLine Line(LyricSong song, string text, float start, float end, int entrance)
        {
            var line = new LyricLine { text = text, start = start, end = end, customStyle = true, style = song.DefaultStyle(), spacing = song.spacing, stagger = .05f };
            line.style.entrance = entrance; line.style.exit = 0; line.style.scatterTime = .8f; line.style.scatterDistance = .6f; line.style.enter = .5f;
            line.SyncCharacters();
            song.lines.Add(line);
            return line;
        }
    }
}
