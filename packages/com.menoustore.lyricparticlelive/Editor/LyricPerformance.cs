using System;
using System.Collections.Generic;
using UnityEngine;

namespace LyricParticleLive
{
    public enum LyricTrackRole { Original, Translation, Other }

    // Marks LyricTrack fields that only change how the AI Director lists a track (name shown, singer / part, colour, list visibility).
    // They are never used for export names, AI prompts, previews or the plan digest.
    [AttributeUsage(AttributeTargets.Field)]
    public sealed class LyricDisplayOnlyAttribute : Attribute { }

    // One lyric layer of a performance. Only references a LyricSong; the song asset itself is never modified.
    [Serializable]
    public class LyricTrack
    {
        public LyricSong song;
        public string name = "Track";
        public string language = "";
        public LyricTrackRole role = LyricTrackRole.Other;
        public bool enabled = true;
        public bool previewVisible = true;
        public float timeOffset;
        public Vector3 positionOffset;
        public float scale = 1;
        // AI Director list presentation (added in 2.0). Zero values = the previous behaviour, so older assets need no migration:
        // empty displayName -> name, empty singer -> not shown, listColor.a == 0 -> automatic colour, listHidden false -> listed.
        // Language (language) and singer / part (singer) are separate: several singers can share a language and vice versa.
        [LyricDisplayOnly] public string displayName = "";
        [LyricDisplayOnly] public string singer = "";
        [LyricDisplayOnly] public Color listColor;
        [LyricDisplayOnly] public bool listHidden;

        public string DisplayLabel
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(displayName)) return displayName.Trim();
                if (!string.IsNullOrWhiteSpace(name)) return name;
                return song ? song.name : "Track";
            }
        }

        // Shared performance time -> this song's own time. Lines keep their own start/end.
        public float SongTime(float performanceTime) { return performanceTime - timeOffset; }
        public bool Visible { get { return enabled && previewVisible && song; } }
        // Song-local position -> performance space.
        public Vector3 Place(Vector3 local) { return local * scale + positionOffset; }
        public float EndTime { get { return song ? timeOffset + song.Duration : 0; } }
    }

    // Parent data that manages several LyricSongs on one shared music timeline.
    public class LyricPerformance : ScriptableObject
    {
        public List<LyricTrack> tracks = new List<LyricTrack>();

        public float Duration
        {
            get { float d = 0; foreach (var t in tracks) if (t != null && t.enabled) d = Mathf.Max(d, t.EndTime); return d; }
        }

        public LyricTrack Add(LyricSong song, LyricTrackRole role)
        {
            var track = new LyricTrack { song = song, role = role, name = song ? song.name : "Track" };
            ApplyRoleDefaults(track);
            tracks.Add(track);
            return track;
        }

        // Initial layout: original = centre, translation = below and slightly smaller (subtitle-like pair).
        // New tracks only (stored values are never changed). Translation used to start at 0.6, which made a second language about half the
        // size of the original and hard to read from the audience; original and translation now start as a readable pair (1.0 / 0.9).
        public static void ApplyRoleDefaults(LyricTrack t)
        {
            if (t.role == LyricTrackRole.Original) { t.positionOffset = new Vector3(0, .15f, 0); t.scale = 1f; if (string.IsNullOrEmpty(t.language)) t.language = "en"; }
            else if (t.role == LyricTrackRole.Translation) { t.positionOffset = new Vector3(0, -.3f, 0); t.scale = .9f; if (string.IsNullOrEmpty(t.language)) t.language = "ja"; }
            else { t.positionOffset = new Vector3(0, 0, 0); t.scale = 1; }
        }

        public bool Move(int index, int delta)
        {
            int to = index + delta;
            if (index < 0 || index >= tracks.Count || to < 0 || to >= tracks.Count) return false;
            var t = tracks[index]; tracks.RemoveAt(index); tracks.Insert(to, t);
            return true;
        }

        public bool Remove(int index)
        {
            if (index < 0 || index >= tracks.Count) return false;
            tracks.RemoveAt(index); return true;
        }

        public List<string> Validate()
        {
            var errors = new List<string>();
            for (int i = 0; i < tracks.Count; i++)
            {
                var t = tracks[i];
                if (t == null) { errors.Add((i + 1) + "番目のトラックが空です。"); continue; }
                if (!t.song) errors.Add("トラック「" + t.name + "」にLyricSongが設定されていません。");
                if (float.IsNaN(t.timeOffset) || float.IsInfinity(t.timeOffset)) errors.Add("トラック「" + t.name + "」のTime Offsetが不正です。");
                if (float.IsNaN(t.scale) || float.IsInfinity(t.scale) || !(t.scale > 0)) errors.Add("トラック「" + t.name + "」のScaleは正の値にしてください。");
            }
            return errors;
        }
    }

    // Shared performance clock: play / stop / seek over one time axis (Unity-independent, driven by a caller-supplied time).
    public sealed class LyricPerformanceClock
    {
        public float Time { get; private set; }
        public bool IsPlaying { get; private set; }
        public float Duration;
        double last;

        public void Play(double now) { if (Time >= Duration) Time = 0; last = now; IsPlaying = true; }
        public void Pause() { IsPlaying = false; }
        public void Stop() { IsPlaying = false; Time = 0; }
        public void Seek(float t, double now)
        {
            if (float.IsNaN(t) || float.IsInfinity(t)) t = 0;
            Time = Mathf.Clamp(t, 0, Mathf.Max(0, Duration)); last = now;
        }
        // Returns true while still playing; reaching the end stops playback and keeps the end time.
        public bool Tick(double now)
        {
            if (!IsPlaying) return false;
            Time += (float)(now - last); last = now;
            if (Time >= Duration) { Time = Duration; IsPlaying = false; return false; }
            return true;
        }
    }

    // Editor-view-only zoom math for the performance preview. Never touches track Scale / Position Offset.
    public static class LyricPreviewZoom
    {
        public const float Min = .2f, Max = 4, WheelSpeed = .08f;
        // IMGUI ScrollWheel: delta.y < 0 = wheel up. The value is the camera size factor, so wheel up (zoom in) lowers it.
        public static float Step(float zoom, float wheelDeltaY)
        {
            if (float.IsNaN(wheelDeltaY) || float.IsInfinity(wheelDeltaY)) return Mathf.Clamp(zoom, Min, Max);
            return Mathf.Clamp(zoom * (float)System.Math.Exp(wheelDeltaY * WheelSpeed), Min, Max);
        }
        // Keeps the world point under the cursor fixed. ndc = cursor in [-1,1] from the preview centre (y up).
        public static void PanForCursor(float ndcX, float ndcY, float aspect, float oldSize, float newSize, ref float panX, ref float panY)
        {
            panX += ndcX * aspect * (oldSize - newSize);
            panY += ndcY * (oldSize - newSize);
        }
    }
}
