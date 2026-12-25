using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace LyricParticleLive
{
    // One lyric line as it is really laid out (GPU glyph layout, performance space, metres).
    public sealed class ReadableLine
    {
        public int Track, Line;                 // LyricPerformance track index / line index in its song
        public string Text;
        public bool Primary, Locked;            // Primary: the main (original) track; Locked: a preset whose size is part of the design
        public float Start, End, CenterX, CenterY, Width, Height;   // Height: tallest glyph ink of the line
        public float Factor = 1;                // result: multiply the line's Typography scale by this
        public bool Recentre;                   // a centre-type line whose manual anchor drifted sideways: put it on the stage centre (x only)
    }

    // Audience-readable sizes from the REAL display width (not the character count). Only ever applied by an explicit user action
    // (Undo-able); loading and exporting never resize anything. Targets are ink heights in metres at the Prefab's scale 1.
    public static class LyricReadableSize
    {
        public const float BodyHeight = .30f;     // a normal line
        public const float ShortHeight = .45f;    // a short line (Time / とき / Here): emphasised while it stays narrow
        public const float ShortWidth = 1.6f;     // ...up to this width
        public const float MaxWidth = 5.0f;       // a long line never gets wider than this (≈ 1/3 of the view width at 7–8 m)
        public const float MinHeight = .20f;      // ...but never smaller than this (it may then stay wider)
        public const float SecondaryRatio = .85f; // other tracks relative to the main one (role based, no language assumption)
        public const float PairGap = .06f;        // vertical clearance between lines of different tracks shown together

        public static void Suggest(IList<ReadableLine> lines)
        {
            foreach (var l in lines)
            {
                l.Factor = 1;
                if (l.Locked || l.Height <= 1e-4f || l.Width <= 1e-4f) continue;
                float ratio = l.Primary ? 1 : SecondaryRatio;
                float k = BodyHeight * ratio / l.Height;
                float emphasis = ShortHeight * ratio / l.Height;
                if (emphasis > k) k = Mathf.Max(k, Mathf.Min(emphasis, ShortWidth / l.Width));
                k = Mathf.Min(k, MaxWidth / l.Width);
                k = Mathf.Max(k, MinHeight * ratio / l.Height);
                l.Factor = k;
            }
            // Lines of different tracks on screen together must not run into each other (each scales about its own centre).
            // ponytail: O(n²) over lines; fine for songs (≈100 lines), index by time if it ever matters.
            for (int i = 0; i < lines.Count; i++)
                for (int j = i + 1; j < lines.Count; j++)
                {
                    var a = lines[i]; var b = lines[j];
                    if (a.Track == b.Track || a.End <= b.Start || b.End <= a.Start) continue;
                    if (Mathf.Abs(a.CenterX - b.CenterX) * 2 >= a.Width * a.Factor + b.Width * b.Factor) continue;
                    float half = (a.Height * a.Factor + b.Height * b.Factor) / 2, dy = Mathf.Abs(a.CenterY - b.CenterY);
                    if (dy >= half + PairGap) continue;
                    float f = Mathf.Max(0, dy - PairGap) / half;   // shrink the pair together (keeps their size ratio), never below today's size
                    if (!a.Locked) a.Factor = Mathf.Max(a.Factor * f, Mathf.Min(a.Factor, 1));
                    if (!b.Locked) b.Factor = Mathf.Max(b.Factor * f, Mathf.Min(b.Factor, 1));
                }
        }

        // Measures every line with the real GPU layout (fonts, spacing, Typography, track scale). Nothing is written.
        public static List<ReadableLine> Measure(LyricPerformance performance, LyricTypographySettings typography, LyricVisualSettings visual)
        {
            var list = new List<ReadableLine>();
            using (var build = LyricGpuBuilder.Build(performance, new LyricGpuBuildOptions { typography = typography, visual = visual }))
            {
                var tracks = build.plan.tracks;
                int primary = tracks.FindIndex(t => t.track.role == LyricTrackRole.Original); if (primary < 0) primary = 0;
                foreach (var grp in build.layout.glyphs.GroupBy(g => new { g.planTrack, g.line }))
                {
                    float x0 = float.MaxValue, x1 = float.MinValue, y0 = float.MaxValue, y1 = float.MinValue, h = 0;
                    foreach (var g in grp)
                    {
                        var c = g.trackOffset + g.rest * g.trackScale;
                        float hx = g.meshW * g.scale.x * g.trackScale / 2, hy = g.meshH * g.scale.y * g.trackScale / 2;
                        x0 = Mathf.Min(x0, c.x - hx); x1 = Mathf.Max(x1, c.x + hx); y0 = Mathf.Min(y0, c.y - hy); y1 = Mathf.Max(y1, c.y + hy);
                        h = Mathf.Max(h, 2 * hy);
                    }
                    var tp = tracks[grp.Key.planTrack];
                    var line = tp.track.song.lines[grp.Key.line];
                    var entry = typography ? typography.Find(tp.trackIndex, grp.Key.line) : null;
                    bool locked = entry != null && (LyricTypographyParams.IsVertical(entry.preset) || LyricTypographyParams.BaseScale(entry.preset) != 1f);
                    bool recentre = entry != null && IsCentred(entry) && Mathf.Abs(entry.position.x - typography.stage.center.x) > .005f;
                    list.Add(new ReadableLine
                    {
                        Track = tp.trackIndex, Line = grp.Key.line, Text = line.text, Primary = grp.Key.planTrack == primary, Locked = locked, Recentre = recentre,
                        Start = tp.timeOffset + line.start, End = tp.timeOffset + line.end,
                        CenterX = (x0 + x1) / 2, CenterY = (y0 + y1) / 2, Width = x1 - x0, Height = h
                    });
                }
            }
            return list;
        }

        // A plain subtitle line meant to sit in the middle: default / topCenter, automatic side, normal depth (auto / mid), centred text, no rotation on any
        // axis, with a manual anchor. Everything else (diagonal / layered / foreground / background / left / right / vertical presets, a
        // chosen side or depth, start/end alignment, any rotation) is a deliberate composition and is never moved.
        public static bool IsCentred(LyricLineLayout e)
        {
            bool plain = e.preset == LyricLayoutPreset.Default || e.preset == LyricLayoutPreset.TopCenter;
            return e.positionOverride && plain && e.side == LyricSide.Auto && (e.depth == LyricDepthLayer.Auto || e.depth == LyricDepthLayer.Mid) && e.alignment == LyricAlignment.Center
                && e.rotation.sqrMagnitude < .25f;
        }

        public static bool Changes(ReadableLine l) { return l.Recentre || (!l.Locked && Mathf.Abs(l.Factor - 1) >= .01f); }

        // Writes the factors into the Typography line scales (one Undo step). Lines without a Typography entry get a Default entry that only
        // carries the scale (the line keeps its place). Returns the number of changed lines.
        public static int Apply(LyricTypographySettings typography, IEnumerable<ReadableLine> lines)
        {
            Undo.RecordObject(typography, "Readable lyric sizes");
            int changed = 0;
            foreach (var l in lines)
            {
                if (!Changes(l)) continue;
                var e = typography.Find(l.Track, l.Line);
                if (e == null) { e = new LyricLineLayout { trackIndex = l.Track, lineIndex = l.Line }; typography.lines.Add(e); }
                if (!l.Locked && Mathf.Abs(l.Factor - 1) >= .01f) e.scale = Mathf.Clamp(e.scale * l.Factor, LyricTypographyParams.MinScale, LyricTypographyParams.MaxScale);
                if (l.Recentre) e.position = new Vector3(typography.stage.center.x, e.position.y, e.position.z);   // height / depth kept
                changed++;
            }
            EditorUtility.SetDirty(typography);
            return changed;
        }

        public static string Summary(IList<ReadableLine> lines)
        {
            Func<IEnumerable<float>, string> range = v => { var a = v.OrderBy(x => x).ToList(); return a.Count == 0 ? "-" : a[0].ToString("0.00") + "〜" + a[a.Count - 1].ToString("0.00") + "m（中央 " + a[a.Count / 2].ToString("0.00") + "）"; };
            var sb = new System.Text.StringBuilder();
            int recentre = lines.Count(l => l.Recentre);
            if (recentre > 0) sb.AppendLine("中央へ戻す行: " + recentre + "（中央揃えの行で、左右に数十cmずれていたもの。高さ・奥行きはそのまま）");
            foreach (var g in lines.GroupBy(l => l.Track).OrderBy(g => g.Key))
                sb.AppendLine("トラック" + g.Key + (g.First().Primary ? "（主）" : "") + "  文字高さ " + range(g.Select(l => l.Height)) + " → " + range(g.Select(l => l.Height * l.Factor))
                    + "\n　最大幅 " + g.Max(l => l.Width).ToString("0.00") + "m → " + g.Max(l => l.Width * l.Factor).ToString("0.00") + "m");
            return sb.ToString();
        }
    }
}
