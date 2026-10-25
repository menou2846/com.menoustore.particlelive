using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace LyricParticleLive
{
    // Unity-independent half of the multi-track export: decides WHAT gets exported (tracks, object names, time axis)
    // and how single-song curves are moved onto the shared time axis. No assets are touched here, so it is unit-testable under Mono.

    // One exported track. Values are snapshots of the LyricTrack at plan time; the LyricSong itself is only read.
    public sealed class LyricExportTrackPlan
    {
        public LyricTrack track;
        public int trackIndex;          // index in LyricPerformance.tracks
        public string objectName;       // child of the output root; also the animation path prefix and the asset sub-folder
        public float timeOffset, scale, songDuration;
        public Vector3 positionOffset;
        public int glyphEstimate;       // non-whitespace characters (upper bound of generated glyph objects)
    }

    public sealed class LyricPerformanceExportPlan
    {
        public const string DefaultRootName = "LyricPerformance_Output";
        public const int MaxTracks = 8;
        public const int LargeGlyphCount = 2000;   // the window asks for confirmation above this

        public string rootName = DefaultRootName;
        public float duration;
        public int estimatedGlyphs;
        public readonly List<LyricExportTrackPlan> tracks = new List<LyricExportTrackPlan>();
        public readonly List<string> skipped = new List<string>();
        public readonly List<string> errors = new List<string>();
        public bool IsValid { get { return errors.Count == 0 && tracks.Count > 0; } }
        public bool IsLarge { get { return estimatedGlyphs > LargeGlyphCount; } }

        // Only enabled tracks are exported (PreviewVisible is preview-only and ignored). Disabled tracks are skipped silently
        // and never block the export, even if they have no song.
        public static LyricPerformanceExportPlan Create(LyricPerformance performance, string rootName = null)
        {
            var plan = new LyricPerformanceExportPlan();
            if (!string.IsNullOrEmpty(rootName)) plan.rootName = LyricExportNaming.Sanitize(rootName, DefaultRootName);
            if (!performance) { plan.errors.Add("LyricPerformanceが選択されていません。"); return plan; }
            var used = new List<string>();
            for (int i = 0; i < performance.tracks.Count; i++)
            {
                var t = performance.tracks[i];
                if (t == null) { plan.skipped.Add((i + 1) + "番目のトラック（空）"); continue; }
                if (!t.enabled) { plan.skipped.Add("「" + t.name + "」（無効）"); continue; }
                string label = "トラック「" + t.name + "」";
                if (!t.song) { plan.errors.Add(label + "にLyricSongが設定されていません。"); continue; }
                if (!Finite(t.timeOffset)) plan.errors.Add(label + "のTime Offsetが不正です。");
                if (!Finite(t.scale) || !(t.scale > 0)) plan.errors.Add(label + "のScaleは正の値にしてください。");
                var p = t.positionOffset;
                if (!Finite(p.x) || !Finite(p.y) || !Finite(p.z)) plan.errors.Add(label + "のPosition Offsetが不正です。");
                float songDuration = t.song.Duration;
                if (!Finite(songDuration) || !(songDuration > 0)) plan.errors.Add(label + "の曲の長さが不正です。");
                int glyphs = 0;
                foreach (var line in t.song.lines)
                    if (line != null && line.text != null)
                        foreach (char c in line.text) if (!char.IsWhiteSpace(c)) glyphs++;
                plan.tracks.Add(new LyricExportTrackPlan
                {
                    track = t, trackIndex = i, objectName = LyricExportNaming.Unique(LyricExportNaming.TrackObjectName(t), used),
                    timeOffset = t.timeOffset, scale = t.scale, positionOffset = p, songDuration = songDuration, glyphEstimate = glyphs
                });
                plan.estimatedGlyphs += glyphs;
            }
            if (plan.tracks.Count == 0 && plan.errors.Count == 0) plan.errors.Add("出力できる有効なトラックがありません。");
            if (plan.tracks.Count > MaxTracks) plan.errors.Add("トラックが多すぎます（最大" + MaxTracks + "）。不要なトラックを無効にしてください。");
            foreach (var t in plan.tracks)
            {
                float end = t.timeOffset + t.songDuration;
                if (end > plan.duration) plan.duration = end;
            }
            if (plan.errors.Count == 0 && !(plan.duration > 0)) plan.errors.Add("出力の長さが0以下です。Time Offsetを確認してください。");
            return plan;
        }

        static bool Finite(float f) { return !float.IsNaN(f) && !float.IsInfinity(f); }
    }

    public static class LyricExportNaming
    {
        // Name of the track's object under the output root. Original_EN / Translation_JA style; "Other" or language-less tracks use the track name.
        public static string TrackObjectName(LyricTrack t)
        {
            string role = t.role == LyricTrackRole.Original ? "Original" : t.role == LyricTrackRole.Translation ? "Translation" : null;
            string lang = string.IsNullOrEmpty(t.language) ? null : Sanitize(t.language, null);
            if (role != null && lang != null) return role + "_" + lang.ToUpperInvariant();
            if (role != null) return Sanitize(t.name, role);
            return Sanitize(t.name, "Track");
        }

        // Safe as a GameObject name, animation path segment and file name: letters/digits (any script), '_' and '-' only.
        public static string Sanitize(string name, string fallback)
        {
            var sb = new StringBuilder();
            if (name != null)
                foreach (char c in name)
                {
                    if (char.IsLetterOrDigit(c) || c == '-') sb.Append(c);
                    else if (sb.Length > 0 && sb[sb.Length - 1] != '_') sb.Append('_');
                }
            string s = sb.ToString().Trim('_');
            if (s.Length > 40) s = s.Substring(0, 40).Trim('_');
            return s.Length == 0 ? fallback : s;
        }

        // Case-insensitive (asset folders on Windows/macOS are), adds the result to 'used'.
        public static string Unique(string name, List<string> used)
        {
            string candidate = name;
            for (int n = 2; Contains(used, candidate); n++) candidate = name + "_" + n;
            used.Add(candidate);
            return candidate;
        }

        static bool Contains(List<string> used, string name)
        {
            foreach (var u in used) if (string.Equals(u, name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
    }

    public struct ClipKey
    {
        public float time, value;
        public ClipKey(float time, float value) { this.time = time; this.value = value; }
    }

    // Moves one song-local curve onto the shared performance time axis (performance time = song time + offset).
    public static class LyricClipRemap
    {
        // keys: sorted by time. stepped: constant-tangent curve (the m_Enabled visibility curve); otherwise linear.
        // offset >= 0: every key moves later (Unity holds the first value before the first key).
        // offset <  0: the part before performance time 0 is cut and a key at 0 carries the value at the cut.
        public static List<ClipKey> Shift(IList<ClipKey> keys, float offset, bool stepped)
        {
            var result = new List<ClipKey>();
            if (keys == null || keys.Count == 0) return result;
            if (!(offset < 0))
            {
                foreach (var k in keys) result.Add(new ClipKey(k.time + offset, k.value));
                return result;
            }
            float cut = -offset;
            int first = -1;
            for (int i = 0; i < keys.Count; i++) if (keys[i].time >= cut) { first = i; break; }
            if (first < 0) { result.Add(new ClipKey(0, keys[keys.Count - 1].value)); return result; }
            if (first > 0 && keys[first].time > cut)
            {
                var a = keys[first - 1]; var b = keys[first];
                float value = stepped || !(b.time > a.time) ? a.value : a.value + (b.value - a.value) * (cut - a.time) / (b.time - a.time);
                result.Add(new ClipKey(0, value));
            }
            for (int i = first; i < keys.Count; i++) result.Add(new ClipKey(keys[i].time + offset, keys[i].value));
            return result;
        }

        // Animation path of a track's curve inside the combined clip (the clip's root is the output root).
        public static string Path(string trackObject, string songLocalPath)
        {
            return string.IsNullOrEmpty(songLocalPath) ? trackObject : trackObject + "/" + songLocalPath;
        }
    }

    public static class LyricExportPaths
    {
        // Output must stay inside the project's Assets folder.
        public static string NormalizeFolder(string folder)
        {
            if (string.IsNullOrEmpty(folder)) throw new InvalidOperationException("出力先フォルダーを選択してください。");
            string f = folder.Replace('\\', '/').TrimEnd('/');
            bool inside = f == "Assets" || f.StartsWith("Assets/", StringComparison.Ordinal);
            foreach (string part in f.Split('/')) if (part == ".." || part == ".") inside = false;
            if (!inside) throw new InvalidOperationException("Assets内のフォルダーを選択してください。");
            return f;
        }
    }
}
