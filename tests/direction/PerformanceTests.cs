using System;
using System.Linq;
using LyricParticleLive;
using UnityEngine;

// LyricPerformance Phase 1: multi-track data, shared-time mapping, offsets, visibility, clock.
static class PerformanceTests
{
    static bool Near(float a, float b) { return Math.Abs(a - b) <= 1e-4f; }
    static bool Near(Vector3 a, Vector3 b) { return Near(a.x, b.x) && Near(a.y, b.y) && Near(a.z, b.z); }

    static LyricSong Song(string name, params float[] startEnd)
    {
        var s = ScriptableObject.CreateInstance<LyricSong>(); s.name = name; s.useWindowsFont = true;
        for (int i = 0; i + 1 < startEnd.Length; i += 2) s.lines.Add(new LyricLine { text = name + i, start = startEnd[i], end = startEnd[i + 1] });
        return s;
    }

    public static void Run()
    {
        // Tracks of different line counts / timings are independent
        var en = Song("en", 0, 4, 4, 8, 8, 12);
        var ja = Song("ja", 1, 5, 6, 11);
        var p = ScriptableObject.CreateInstance<LyricPerformance>();
        var t0 = p.Add(en, LyricTrackRole.Original);
        var t1 = p.Add(ja, LyricTrackRole.Translation);
        T.Ok(p.tracks.Count == 2, "perf: two tracks");
        T.Ok(en.lines.Count == 3 && ja.lines.Count == 2, "perf: line counts independent");
        T.Ok(t0.language == "en" && t1.language == "ja", "perf: role default language");
        T.Ok(t0.scale > t1.scale && t0.positionOffset.y > t1.positionOffset.y, "perf: original larger and above translation");
        T.Ok(p.Validate().Count == 0, "perf: valid");

        // Shared time -> per-track song time; lines unchanged
        t1.timeOffset = 2;
        T.Ok(Near(t0.SongTime(5), 5) && Near(t1.SongTime(5), 3), "perf: time offset");
        T.Ok(Near(t1.SongTime(1), -1), "perf: before track start is negative (not yet shown)");
        T.Ok(ja.lines[0].start == 1 && ja.lines[1].end == 11, "perf: song data untouched by offset");
        T.Ok(Near(t1.EndTime, 2 + ja.Duration), "perf: end includes offset");
        T.Ok(Near(p.Duration, Math.Max(t0.EndTime, t1.EndTime)), "perf: duration = max of tracks");

        // Position offset / scale
        t0.positionOffset = new Vector3(0, .5f, 0); t0.scale = 2;
        T.Ok(Near(t0.Place(new Vector3(1, 1, 1)), new Vector3(2, 2.5f, 2)), "perf: place = local*scale+offset");
        T.Ok(Near(t0.Place(new Vector3(0, 0, 0)), t0.positionOffset), "perf: origin maps to offset");

        // Enabled / PreviewVisible
        T.Ok(t0.Visible, "perf: visible");
        t0.previewVisible = false; T.Ok(!t0.Visible, "perf: preview hidden");
        t0.previewVisible = true; t0.enabled = false; T.Ok(!t0.Visible, "perf: disabled");
        T.Ok(Near(p.Duration, t1.EndTime), "perf: disabled track excluded from duration");
        t0.enabled = true;
        var none = new LyricTrack(); T.Ok(!none.Visible, "perf: no song => not visible");

        // Reorder / remove
        T.Ok(p.Move(0, 1) && p.tracks[0] == t1 && p.tracks[1] == t0, "perf: move down");
        T.Ok(!p.Move(1, 1) && !p.Move(0, -1) && !p.Move(5, 1), "perf: move out of range rejected");
        T.Ok(p.Remove(0) && p.tracks.Count == 1 && p.tracks[0] == t0, "perf: remove");
        T.Ok(!p.Remove(3), "perf: remove out of range rejected");

        // Validation
        p.Add(null, LyricTrackRole.Other);
        T.Ok(p.Validate().Count == 1, "perf: missing song reported");
        p.tracks[1].song = en; p.tracks[1].scale = 0; T.Ok(p.Validate().Count == 1, "perf: scale 0 rejected");
        p.tracks[1].scale = float.NaN; T.Ok(p.Validate().Count == 1, "perf: scale NaN rejected");
        p.tracks[1].scale = 1; p.tracks[1].timeOffset = float.PositiveInfinity; T.Ok(p.Validate().Count == 1, "perf: offset inf rejected");

        // Same song referenced twice keeps independent tracks
        var q = ScriptableObject.CreateInstance<LyricPerformance>();
        var a = q.Add(en, LyricTrackRole.Other); var b = q.Add(en, LyricTrackRole.Other);
        b.timeOffset = 1.5f; b.scale = .5f;
        T.Ok(Near(a.SongTime(3), 3) && Near(b.SongTime(3), 1.5f) && a.scale == 1, "perf: same song, independent tracks");

        // Clock: play / stop / seek
        var c = new LyricPerformanceClock { Duration = 10 };
        c.Seek(4, 100); T.Ok(Near(c.Time, 4) && !c.IsPlaying, "clock: seek while stopped");
        c.Seek(99, 100); T.Ok(Near(c.Time, 10), "clock: seek clamped to end");
        c.Seek(-3, 100); T.Ok(Near(c.Time, 0), "clock: seek clamped to 0");
        c.Seek(float.NaN, 100); T.Ok(Near(c.Time, 0), "clock: NaN seek -> 0");
        c.Seek(2, 100); c.Play(100);
        T.Ok(c.IsPlaying && c.Tick(101.5) && Near(c.Time, 3.5f), "clock: advance");
        c.Seek(8, 102); T.Ok(c.IsPlaying && c.Tick(103) && Near(c.Time, 9), "clock: seek while playing continues from new time");
        T.Ok(!c.Tick(105) && !c.IsPlaying && Near(c.Time, 10), "clock: stops at end");
        c.Play(200); T.Ok(c.IsPlaying && Near(c.Time, 0), "clock: replay from end restarts at 0");
        c.Pause(); T.Ok(!c.IsPlaying && !c.Tick(300) && Near(c.Time, 0), "clock: pause freezes time");
        c.Seek(5, 300); c.Stop(); T.Ok(!c.IsPlaying && Near(c.Time, 0), "clock: stop resets");
        // repeated play/stop is stateless
        for (int i = 0; i < 50; i++) { c.Play(i); c.Tick(i + 1); c.Stop(); }
        T.Ok(Near(c.Time, 0) && !c.IsPlaying, "clock: repeated play/stop stable");

        // Existing song serialization surface unchanged (guards against accidental new fields on LyricSong)
        var fields = typeof(LyricSong).GetFields().Select(f => f.Name).ToArray();
        T.Ok(!fields.Contains("tracks") && !fields.Contains("performance"), "song: no performance fields leaked into LyricSong");
    }
}
