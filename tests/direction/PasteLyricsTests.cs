using System;
using System.Linq;
using LyricParticleLive;
using UnityEngine;

// AI Director 素材 → 歌詞・タイミング: pasted lyrics become one line each, appended without touching existing lines.
static class PasteLyricsTests
{
    public static void Run()
    {
        float p = LyricSong.ProvisionalLineSeconds;
        var lines = LyricSong.ParsePasted("ここから始まる\r\n\n   \nAnother night, adrift\n\t光の向こうへ  \n", 10f);
        T.Ok(lines.Count == 3, "paste: one line per non-blank line");
        T.Ok(lines[0].text == "ここから始まる" && lines[1].text == "Another night, adrift" && lines[2].text == "光の向こうへ", "paste: paste order, any language, trimmed");
        T.Ok(lines[0].start == 10f && lines[0].end == 10f + p && lines[1].start == 10f + p && lines[2].end == 10f + 3 * p, "paste: untimed lines placed provisionally after startAt without overlap");
        T.Ok(lines.All(l => l.characters.Count == l.text.Length), "paste: characters synced");
        T.Ok(LyricSong.ParsePasted("", 0).Count == 0 && LyricSong.ParsePasted("\n \n", 0).Count == 0, "paste: blank input adds nothing");

        var lrc = LyricSong.ParsePasted("[00:12.50]Here\n[00:14.00]Again\n[00:20.00]", 0f);
        T.Ok(lrc.Count == 2 && lrc[0].start == 12.5f && lrc[0].end == 14f && lrc[1].start == 14f && lrc[1].end == 14f + p, "paste: LRC stamps used, end clipped to next stamp, empty stamp skipped");

        var s = Program.MakeSong();
        var before = s.lines.Select(Program.Dump).ToArray();
        float last = s.lines.Max(l => l.end);
        var add = LyricSong.ParsePasted("新しい行\nnext line", last);
        s.lines.AddRange(add);
        T.Ok(s.lines.Take(before.Length).Select(Program.Dump).SequenceEqual(before), "paste: append leaves existing lines unchanged");
        T.Ok(add[0].start >= last, "paste: appended lines start after the existing lines");
    }
}
