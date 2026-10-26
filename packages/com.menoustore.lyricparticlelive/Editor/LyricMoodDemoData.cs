using UnityEngine;

namespace LyricParticleLive
{
    // Dedicated small test data for the AI Director (Phase C1A): four short EN / JA lines on one time axis, and a hand-written analysis of it.
    // Built in memory (ScriptableObject.CreateInstance); EPHEMERA.asset / EPHEMERA_日本語.asset are never read or changed.
    // The analysis below is an EXAMPLE of what an external AI could return; nobody listened to any audio.
    public static class LyricMoodDemoData
    {
        public const float SectionSeconds = 4f;

        public static LyricPerformance Create(string windowsFont, out LyricSong english, out LyricSong japanese)
        {
            english = NewSong("MoodDemo_EN", windowsFont, new[] { "Quiet light, fading slow", "Something trembles in the dark", "Open your wings, we rise", "Only echoes remain" });
            japanese = NewSong("MoodDemo_JA", windowsFont, new[] { "静かな光がゆっくり消える", "暗闇の中で何かが震える", "翼をひらいて、飛び立とう", "響きだけが残る" });
            var performance = ScriptableObject.CreateInstance<LyricPerformance>();
            performance.name = "MoodDemo";
            var original = performance.Add(english, LyricTrackRole.Original);
            original.name = "Original_EN"; original.positionOffset = new Vector3(0, .2f, 0); original.scale = 1.1f;
            var translation = performance.Add(japanese, LyricTrackRole.Translation);
            translation.name = "Translation_JA"; translation.positionOffset = new Vector3(0, -.25f, .45f); translation.scale = .6f;
            return performance;
        }

        // C1B demo: five lines per track. Lines 2 and 3 are the SAME words (a repeated chorus). Line i = seconds [4i, 4i + 3.5].
        public static LyricPerformance CreateC1b(string windowsFont, out LyricSong english, out LyricSong japanese)
        {
            english = NewSong("MoodDemoC1b_EN", windowsFont, new[] { "Quiet light, fading slow", "Smiling through the rain", "Open your wings, we rise", "Open your wings, we rise", "Only echoes remain" });
            japanese = NewSong("MoodDemoC1b_JA", windowsFont, new[] { "静かな光がゆっくり消える", "雨の中で笑っている", "翼をひらいて、飛び立とう", "翼をひらいて、飛び立とう", "響きだけが残る" });
            var performance = ScriptableObject.CreateInstance<LyricPerformance>();
            performance.name = "MoodDemoC1b";
            var original = performance.Add(english, LyricTrackRole.Original);
            original.name = "Original_EN"; original.positionOffset = new Vector3(0, .2f, 0); original.scale = 1.1f;
            var translation = performance.Add(japanese, LyricTrackRole.Translation);
            translation.name = "Translation_JA"; translation.positionOffset = new Vector3(0, -.25f, .45f); translation.scale = .6f;
            return performance;
        }

        // 4 lines, line i = seconds [4i, 4i + 3.5]. A line starts inside exactly one of the four demo sections.
        static LyricSong NewSong(string name, string windowsFont, string[] texts)
        {
            var song = ScriptableObject.CreateInstance<LyricSong>();
            song.name = name; song.useWindowsFont = true; song.windowsFont = windowsFont;
            song.includeMusic = false; song.divisions = 6; song.height = .22f; song.scatterDistance = .65f;
            for (int i = 0; i < texts.Length; i++)
            {
                var line = new LyricLine { text = texts[i], start = i * SectionSeconds, end = i * SectionSeconds + 3.5f };
                line.SyncCharacters();
                song.lines.Add(line);
            }
            return song;
        }

        // Quiet and fragile -> uneasy -> hope and release -> quiet afterglow. Times are on the shared axis; the project is 16.35 seconds long.
        public const string DemoJson = @"{
  ""schema"": ""lyricparticlelive.mood/1"",
  ""notes"": ""C1A demo: hand-written example of an external AI answer"",
  ""source"": { ""kind"": ""manual"", ""name"": ""demo"" },
  ""facts"": { ""lineCount"": 4 },
  ""interpretation"": {
    ""overallMood"": ""静かに始まり、不安を越えて光に解放され、余韻で終わる"",
    ""genre"": ""ballad"",
    ""texture"": ""soft, airy"",
    ""theme"": ""喪失と再生"",
    ""story"": ""消えかけた光が、暗闇の震えを抜けて翼になり、最後は余韻だけが残る。"",
    ""intensity"": 0.55,
    ""confidence"": 0.5,
    ""avoid"": [""blackout""],
    ""wishes"": [""サビで空間に大きく広がる"", ""終盤は静かに""]
  },
  ""sections"": [
    { ""id"": ""s1"", ""start"": 0, ""end"": 4, ""kind"": ""intro"", ""label"": ""静かで儚い"", ""emotion"": ""儚い"", ""energy"": 0.15, ""calm"": true, ""depth"": -0.5, ""color"": ""#9FC8FF"", ""reason"": ""消えゆく光の歌詞""},
    { ""id"": ""s2"", ""start"": 4, ""end"": 8, ""kind"": ""bridge"", ""label"": ""不安・緊張"", ""emotion"": ""不安"", ""energy"": 0.55, ""motion"": ""tension"", ""depth"": 0, ""reason"": ""震えるという歌詞"" },
    { ""id"": ""s3"", ""start"": 8, ""end"": 12, ""kind"": ""chorus"", ""label"": ""希望と解放"", ""emotion"": ""希望"", ""energy"": 0.9, ""motion"": ""bloom"", ""depth"": 0.6, ""color"": ""#FFE9A8"", ""particles"": { ""accent"": true, ""emphasize"": [""sparks"", ""flash"", ""dust""] }, ""reason"": ""翼をひらいて飛び立つ"" },
    { ""id"": ""s4"", ""start"": 12, ""end"": 16, ""kind"": ""outro"", ""label"": ""静かな余韻"", ""emotion"": ""余韻"", ""energy"": 0.12, ""calm"": true, ""color"": ""#B8C4D8"", ""reason"": ""響きだけが残る"" }
  ],
  ""keyLines"": [
    { ""track"": ""Original_EN"", ""index"": 2, ""text"": ""Open your wings, we rise"", ""keywords"": [""wings"", ""rise""], ""reason"": ""曲の頂点"", ""emphasis"": ""strong"" },
    { ""track"": ""Original_EN"", ""index"": 1, ""text"": ""Something trembles in the dark"", ""keywords"": [""trembles""], ""emphasis"": ""soft"" }
  ],
  ""fusion"": {
    ""budget"": ""light"",
    ""ensureLooks"": [""appearDust"", ""scatterSparks"", ""rebuildGlow""],
    ""layers"": [ { ""style"": ""dust"", ""color"": ""#BFD8FF"", ""brightness"": 0.9 }, { ""style"": ""sparks"", ""color"": ""#FFE08A"", ""count"": 10 } ]
  },
  ""suggestions"": [
    { ""effect"": ""magicCircle"", ""start"": 8, ""end"": 12, ""note"": ""サビで足元に魔法陣（将来拡張）"" },
    { ""effect"": ""ripple"", ""start"": 12, ""end"": 16, ""note"": ""余韻で波紋（将来拡張）"" },
    { ""effect"": ""blackout"", ""start"": 15, ""end"": 16, ""note"": ""最後の一瞬だけ暗転（特殊演出）"" }
  ]
}";

        // C1B example: quiet intro -> bright music with a sad lyric (contrast) -> chorus -> the same chorus again (no differences written, so the
        // director varies it) -> quiet outro. Hand-written; nobody listened to any audio.
        public const string DemoJsonC1b = @"{
  ""schema"": ""lyricparticlelive.mood/1"",
  ""notes"": ""C1B demo: contrast and repeated chorus"",
  ""source"": { ""kind"": ""manual"", ""name"": ""demo"" },
  ""facts"": { ""lineCount"": 5 },
  ""interpretation"": {
    ""overallMood"": ""明るい曲調の中に切なさがあり、サビで解放される"",
    ""theme"": ""笑顔の裏の悲しみと、飛び立つ決意"",
    ""intensity"": 0.6, ""confidence"": 0.5, ""avoid"": [""blackout""]
  },
  ""sections"": [
    { ""id"": ""intro"", ""start"": 0, ""end"": 4, ""kind"": ""intro"", ""label"": ""静かな導入"", ""energy"": 0.15, ""calm"": true, ""musicMood"": ""calm"", ""lyricEmotion"": ""serene"", ""lyricIntensity"": 0.2, ""depth"": -0.5, ""color"": ""#9FC8FF"" },
    { ""id"": ""verse"", ""start"": 4, ""end"": 8, ""kind"": ""verse"", ""label"": ""明るい曲調・切ない歌詞"", ""energy"": 0.6, ""musicMood"": ""bright"", ""lyricEmotion"": ""sad"", ""lyricIntensity"": 0.45, ""particles"": { ""accent"": true } },
    { ""id"": ""chorus1"", ""start"": 8, ""end"": 12, ""kind"": ""chorus"", ""label"": ""サビ1回目"", ""energy"": 0.85, ""musicMood"": ""bright"", ""lyricEmotion"": ""hopeful"", ""lyricIntensity"": 0.85, ""color"": ""#FFE9A8"", ""depth"": 0.3, ""particles"": { ""emphasize"": [""sparks"", ""flash""] } },
    { ""id"": ""chorus2"", ""start"": 12, ""end"": 16, ""kind"": ""chorus"", ""label"": ""サビ2回目"", ""energy"": 0.85, ""musicMood"": ""bright"", ""lyricEmotion"": ""hopeful"", ""lyricIntensity"": 0.85, ""color"": ""#FFE9A8"", ""depth"": 0.3, ""particles"": { ""emphasize"": [""sparks"", ""flash""] } },
    { ""id"": ""outro"", ""start"": 16, ""end"": 20, ""kind"": ""outro"", ""label"": ""静かなアウトロ"", ""energy"": 0.12, ""calm"": true, ""musicMood"": ""calm"", ""lyricEmotion"": ""serene"", ""lyricIntensity"": 0.15, ""color"": ""#B8C4D8"" }
  ],
  ""fusion"": { ""budget"": ""light"", ""ensureLooks"": [""appearDust"", ""scatterSparks"", ""rebuildGlow""] },
  ""suggestions"": [ { ""effect"": ""ripple"", ""start"": 16, ""end"": 20, ""note"": ""余韻で波紋（将来拡張）"" } ]
}";

        // ---- C1C: a synthetic ~3:54 song (intro, verse A, verse B, chorus x2 around an interlude, climax, outro), EN + JA tracks, 30 lines each ----
        // Section layout: (start, end, lines). The interlude has no lyric. Choruses repeat the same words; everything else is unique.
        public static readonly float[][] LongSections = {
            new[] { 0f, 18f, 2f }, new[] { 20f, 60f, 6f }, new[] { 60f, 90f, 5f }, new[] { 90f, 120f, 5f },
            new[] { 120f, 150f, 0f }, new[] { 150f, 180f, 5f }, new[] { 180f, 210f, 5f }, new[] { 210f, 236f, 2f } };

        public static LyricPerformance CreateLong(string windowsFont, out LyricSong english, out LyricSong japanese)
        {
            english = NewLongSong("MoodLong_EN", windowsFont, true);
            japanese = NewLongSong("MoodLong_JA", windowsFont, false);
            var performance = ScriptableObject.CreateInstance<LyricPerformance>();
            performance.name = "MoodLong";
            var original = performance.Add(english, LyricTrackRole.Original);
            original.name = "Original_EN"; original.positionOffset = new Vector3(0, .2f, 0); original.scale = 1.1f;
            var translation = performance.Add(japanese, LyricTrackRole.Translation);
            translation.name = "Translation_JA"; translation.positionOffset = new Vector3(0, -.25f, .45f); translation.scale = .6f;
            return performance;
        }

        public static string LongLineText(int section, int index, bool english)
        {
            string[] en = { "Intro", "Verse A", "Verse B", "Rise above the sky", "-", "Rise above the sky", "Climax", "Outro" };
            string[] ja = { "イントロ", "Aメロ", "Bメロ", "空の向こうへ", "-", "空の向こうへ", "クライマックス", "アウトロ" };
            bool repeated = section == 3 || section == 5;
            return (english ? en[section] : ja[section]) + (english ? ", line " : "、第") + (index + 1) + (english ? "" : "行") + (repeated ? "" : (english ? " (" + section + ")" : "（" + section + "）"));
        }

        static LyricSong NewLongSong(string name, string windowsFont, bool english)
        {
            var song = ScriptableObject.CreateInstance<LyricSong>();
            song.name = name; song.useWindowsFont = true; song.windowsFont = windowsFont;
            song.includeMusic = false; song.divisions = 6; song.height = .22f; song.scatterDistance = .65f;
            for (int sec = 0; sec < LongSections.Length; sec++)
            {
                var d = LongSections[sec]; int n = (int)d[2];
                if (n == 0) continue;
                float step = (d[1] - d[0] - 4) / n;
                for (int i = 0; i < n; i++)
                {
                    float start = d[0] + 2 + i * step;
                    var line = new LyricLine { text = LongLineText(sec, i, english), start = start, end = start + step - .5f };
                    line.SyncCharacters();
                    song.lines.Add(line);
                }
            }
            return song;
        }

        // A first answer from an external AI for the long song, with the kind of weaknesses the review should notice: verse A + B are one long "float"
        // with a particle accent in a quiet verse, four "strong" key lines inside chorus 1, an unspecified (Full) budget on a long song, many
        // unimplemented suggestions. Choruses 1 and 2 are written identically on purpose.
        public const string LongDemoJson = @"{
  ""schema"": ""lyricparticlelive.mood/1"",
  ""notes"": ""C1C long demo (synthetic): a first draft with weaknesses to review"",
  ""source"": { ""kind"": ""manual"", ""name"": ""demo"" },
  ""facts"": { ""lineCount"": 30 },
  ""interpretation"": { ""overallMood"": ""静かに始まり、サビで解放され、余韻で終わる"", ""intensity"": 0.6 },
  ""sections"": [
    { ""id"": ""intro"", ""start"": 0, ""end"": 18, ""kind"": ""intro"", ""energy"": 0.1, ""calm"": true, ""musicMood"": ""calm"", ""lyricEmotion"": ""serene"", ""lyricIntensity"": 0.15, ""depth"": -0.4 },
    { ""id"": ""verseA"", ""start"": 20, ""end"": 60, ""kind"": ""verse"", ""label"": ""Aメロ"", ""energy"": 0.35, ""motion"": ""float"", ""particles"": { ""accent"": true } },
    { ""id"": ""verseB"", ""start"": 60, ""end"": 90, ""kind"": ""preChorus"", ""label"": ""Bメロ"", ""energy"": 0.5, ""motion"": ""float"" },
    { ""id"": ""chorus1"", ""start"": 90, ""end"": 120, ""kind"": ""chorus"", ""label"": ""サビ1回目"", ""energy"": 0.85, ""musicMood"": ""bright"", ""lyricEmotion"": ""hopeful"", ""lyricIntensity"": 0.85, ""particles"": { ""emphasize"": [""sparks"", ""flash""] } },
    { ""id"": ""interlude"", ""start"": 120, ""end"": 150, ""kind"": ""interlude"", ""energy"": 0.4, ""motion"": ""none"" },
    { ""id"": ""chorus2"", ""start"": 150, ""end"": 180, ""kind"": ""chorus"", ""label"": ""サビ2回目"", ""energy"": 0.85, ""musicMood"": ""bright"", ""lyricEmotion"": ""hopeful"", ""lyricIntensity"": 0.85, ""particles"": { ""emphasize"": [""sparks"", ""flash""] } },
    { ""id"": ""climax"", ""start"": 180, ""end"": 210, ""kind"": ""climax"", ""label"": ""クライマックス"", ""energy"": 0.95, ""motion"": ""bloom"", ""depth"": 0.5 },
    { ""id"": ""outro"", ""start"": 210, ""end"": 234, ""kind"": ""outro"", ""energy"": 0.1, ""calm"": true, ""lyricEmotion"": ""serene"", ""lyricIntensity"": 0.1 }
  ],
  ""keyLines"": [
    { ""track"": ""Original_EN"", ""index"": 13, ""text"": ""Rise above the sky, line 1"", ""emphasis"": ""strong"" },
    { ""track"": ""Original_EN"", ""index"": 14, ""text"": ""Rise above the sky, line 2"", ""emphasis"": ""strong"" },
    { ""track"": ""Original_EN"", ""index"": 15, ""text"": ""Rise above the sky, line 3"", ""emphasis"": ""strong"" },
    { ""track"": ""Original_EN"", ""index"": 16, ""text"": ""Rise above the sky, line 4"", ""emphasis"": ""strong"" }
  ],
  ""suggestions"": [
    { ""effect"": ""magicCircle"", ""start"": 90, ""end"": 120 }, { ""effect"": ""trail"", ""start"": 150, ""end"": 180 },
    { ""effect"": ""ripple"", ""start"": 210, ""end"": 234 }, { ""effect"": ""laserShow"", ""start"": 180, ""end"": 210 }
  ]
}";

        // C1D: an improved answer for the same song (what an AI might return after the C1C fix request), for the Before / After comparison.
        // Fixed: the quiet accent in verse A, the 70s run of "float" (verse B now builds with "tension"), the Full budget on a long song, the
        // four strong key lines (now three) and two of the unimplemented suggestions. Left on purpose: three strong key lines in chorus 1.
        // New on purpose: a particle accent in the quiet interlude. Section ids and time ranges are unchanged, so every section can be compared.
        public const string LongDemoJsonRevised = @"{
  ""schema"": ""lyricparticlelive.mood/1"",
  ""notes"": ""C1D long demo (synthetic): the revised answer"",
  ""source"": { ""kind"": ""manual"", ""name"": ""demo-revised"" },
  ""facts"": { ""lineCount"": 30 },
  ""interpretation"": { ""overallMood"": ""静かに始まり、サビで解放され、余韻で終わる"", ""intensity"": 0.6 },
  ""sections"": [
    { ""id"": ""intro"", ""start"": 0, ""end"": 18, ""kind"": ""intro"", ""energy"": 0.1, ""calm"": true, ""musicMood"": ""calm"", ""lyricEmotion"": ""serene"", ""lyricIntensity"": 0.15, ""depth"": -0.4 },
    { ""id"": ""verseA"", ""start"": 20, ""end"": 60, ""kind"": ""verse"", ""label"": ""Aメロ"", ""energy"": 0.35, ""motion"": ""hush"" },
    { ""id"": ""verseB"", ""start"": 60, ""end"": 90, ""kind"": ""preChorus"", ""label"": ""Bメロ"", ""energy"": 0.55, ""motion"": ""tension"", ""depth"": 0.2 },
    { ""id"": ""chorus1"", ""start"": 90, ""end"": 120, ""kind"": ""chorus"", ""label"": ""サビ1回目"", ""energy"": 0.85, ""musicMood"": ""bright"", ""lyricEmotion"": ""hopeful"", ""lyricIntensity"": 0.85, ""particles"": { ""emphasize"": [""sparks"", ""flash""] } },
    { ""id"": ""interlude"", ""start"": 120, ""end"": 150, ""kind"": ""interlude"", ""energy"": 0.35, ""motion"": ""none"", ""particles"": { ""accent"": true } },
    { ""id"": ""chorus2"", ""start"": 150, ""end"": 180, ""kind"": ""chorus"", ""label"": ""サビ2回目"", ""energy"": 0.85, ""musicMood"": ""bright"", ""lyricEmotion"": ""hopeful"", ""lyricIntensity"": 0.85, ""particles"": { ""emphasize"": [""sparks"", ""flash""] } },
    { ""id"": ""climax"", ""start"": 180, ""end"": 210, ""kind"": ""climax"", ""label"": ""クライマックス"", ""energy"": 0.95, ""motion"": ""bloom"", ""depth"": 0.5 },
    { ""id"": ""outro"", ""start"": 210, ""end"": 234, ""kind"": ""outro"", ""energy"": 0.1, ""calm"": true, ""lyricEmotion"": ""serene"", ""lyricIntensity"": 0.1 }
  ],
  ""keyLines"": [
    { ""track"": ""Original_EN"", ""index"": 13, ""text"": ""Rise above the sky, line 1"", ""emphasis"": ""strong"" },
    { ""track"": ""Original_EN"", ""index"": 14, ""text"": ""Rise above the sky, line 2"", ""emphasis"": ""strong"" },
    { ""track"": ""Original_EN"", ""index"": 16, ""text"": ""Rise above the sky, line 4"", ""emphasis"": ""strong"" }
  ],
  ""fusion"": { ""budget"": ""balanced"" },
  ""suggestions"": [
    { ""effect"": ""ripple"", ""start"": 210, ""end"": 234 }, { ""effect"": ""laserShow"", ""start"": 180, ""end"": 210 }
  ]
}";
    }
}
