using UnityEngine;

namespace LyricParticleLive
{
    // Dedicated test data for the GPU lyric PoC: a short English lyric + Japanese translation on one shared time axis.
    // Built in memory (ScriptableObject.CreateInstance); EPHEMERA.asset / EPHEMERA_日本語.asset are never read or changed.
    public static class LyricGpuDemoData
    {
        public const float RebuildAtFraction = .5f, RebuildSeconds = .9f;

        public static LyricPerformance Create(string windowsFont, out LyricSong english, out LyricSong japanese)
        {
            english = NewSong("GpuDemo_EN", windowsFont);
            japanese = NewSong("GpuDemo_JA", windowsFont);

            // English: the "3D gather" entrance rebuilds the glyph from scattered pieces (assembleOnEnter); the exit scatters it again.
            var l0 = Line(english, "Hello, stardust", .5f, 4f);
            l0.style.entrance = 8; l0.style.entryDistance = 1.2f; l0.style.assembleOnEnter = true; l0.style.enter = .6f;
            l0.style.path = LyricMotion.PathHelix; l0.style.move = new Vector3(0, .1f, 0); l0.style.radius = .06f; l0.style.turns = 1;
            l0.style.exit = 0; l0.style.scatterTime = .9f; l0.style.scatterDistance = .8f;
            var l1 = Line(english, "We scatter, we return", 4.5f, 8.5f);
            l1.style.entrance = 4; l1.style.enter = .5f;
            l1.style.move = new Vector3(0, .1f, 0);
            l1.style.exit = 0; l1.style.scatterTime = .9f; l1.style.scatterDistance = .8f;

            // Japanese: smaller, nearer to the viewer, spiral path in depth.
            var j0 = Line(japanese, "こんにちは、星屑", .8f, 4f);
            j0.style.entrance = 3; j0.style.exit = 1; j0.style.scatterWithExit = false; j0.style.scatterTime = .6f;
            var j1 = Line(japanese, "私たちは散って、また集う", 5f, 8.5f);
            j1.style.entrance = 12; j1.style.enter = .6f;
            j1.style.path = 3; j1.style.radius = .08f; j1.style.turns = 1; j1.style.move = new Vector3(0, 0, .3f);
            j1.style.exit = 0; j1.style.scatterTime = .9f; j1.style.scatterDistance = .6f;

            var performance = ScriptableObject.CreateInstance<LyricPerformance>();
            performance.name = "GpuDemo";
            var original = performance.Add(english, LyricTrackRole.Original);
            original.positionOffset = new Vector3(0, .2f, 0); original.scale = 1.1f;
            var translation = performance.Add(japanese, LyricTrackRole.Translation);
            translation.positionOffset = new Vector3(0, -.25f, .45f); translation.scale = .6f;
            return performance;
        }

        static LyricSong NewSong(string name, string windowsFont)
        {
            var song = ScriptableObject.CreateInstance<LyricSong>();
            song.name = name; song.useWindowsFont = true; song.windowsFont = windowsFont;
            song.includeMusic = false; song.divisions = 6; song.height = .22f; song.scatterDistance = .65f;
            return song;
        }

        // A per-line style (customStyle) starts from the song defaults and only the fields set in Create() are changed.
        static LyricLine Line(LyricSong song, string text, float start, float end)
        {
            var line = new LyricLine { text = text, start = start, end = end, customStyle = true, style = song.DefaultStyle(), spacing = song.spacing, stagger = .05f };
            line.SyncCharacters();
            song.lines.Add(line);
            return line;
        }
    }
}
