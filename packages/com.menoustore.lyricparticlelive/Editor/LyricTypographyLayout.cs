using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace LyricParticleLive
{
    // D3A, Unity-independent: connects a LyricTypographySettings to the GPU layout. One context per Build. It checks the settings against the real
    // export plan, converts live space to the lyric root's frame and bakes a line's composition into the glyph data the shader already reads.
    public sealed class LyricTypographyLine
    {
        public LyricLineLayout entry;
        public LyricLinePlacement placement;
        public LyricFlowResult flow;
        public float[] emphasis;                       // per character scale (1 = none)
        public LyricMat3 rotation;                     // line frame -> song-local frame
        public Vector3 offset;                         // song-local position of the line box centre
        public float scale;
    }

    public sealed class LyricTypographyContext
    {
        readonly LyricTypographySettings settings;
        readonly LyricTypographyAnalysis analysis;
        readonly LyricMat3 rootRotation;
        readonly Vector3 rootPosition;

        LyricTypographyContext(LyricTypographySettings s, LyricTypographyAnalysis a, LyricMat3 rootRotation, Vector3 rootPosition)
        { settings = s; analysis = a; this.rootRotation = rootRotation; this.rootPosition = rootPosition; }

        // Null when there is nothing to do (no settings, or every entry is the Default preset without manual values): the legacy layout then runs untouched.
        // Throws when the settings are invalid or point at lines / characters that do not exist (all-or-nothing).
        public static LyricTypographyContext Create(LyricPerformanceExportPlan plan, LyricTypographySettings settings)
        {
            if (settings == null) return null;
            var errors = settings.Validate();
            var slots = new List<LyricLineSlot>();
            var byTrack = new Dictionary<int, LyricExportTrackPlan>();
            foreach (var tp in plan.tracks)
            {
                byTrack[tp.trackIndex] = tp;
                for (int li = 0; li < tp.track.song.lines.Count; li++)
                {
                    var line = tp.track.song.lines[li];
                    if (line != null) slots.Add(new LyricLineSlot { track = tp.trackIndex, line = li, start = tp.timeOffset + line.start, end = tp.timeOffset + line.end });
                }
            }
            foreach (var l in settings.lines)
            {
                if (l == null || l.IsDefault && !l.positionOverride) continue;
                string label = "行設定（トラック" + l.trackIndex + " / " + (l.lineIndex + 1) + "行目）：";
                LyricExportTrackPlan tp;
                if (!byTrack.TryGetValue(l.trackIndex, out tp)) { errors.Add(label + "このトラックは出力されません（無効、または存在しません）。"); continue; }
                var lines = tp.track.song.lines;
                if (l.lineIndex >= lines.Count || lines[l.lineIndex] == null) { errors.Add(label + "この行がありません。"); continue; }
                int length = (lines[l.lineIndex].text ?? "").Length;
                if (l.emphasis != null)
                    foreach (var e in l.emphasis) if (e != null && e.index >= length) errors.Add(label + "強調文字 " + e.index + " は行の文字数（" + length + "）の外です。");
            }
            if (errors.Count > 0) throw new InvalidOperationException("Typography Layoutの設定に問題があります。\n" + string.Join("\n", errors.ToArray()));
            if (!settings.lines.Any(l => l != null && !l.IsDefault)) return null;
            var stage = plan.tracks[0].track.song;   // the lyric root sits at the first track's stage, like the exporter
            return new LyricTypographyContext(settings, LyricTypographyAnalysis.Build(settings.lines, slots), LyricMat3.FromEuler(stage.rotation), stage.position);
        }

        public LyricLineLayout Entry(int trackIndex, int lineIndex)
        {
            var l = settings.Find(trackIndex, lineIndex);
            return l == null || l.IsDefault ? null : l;
        }

        // `chars` are measured with the emphasis already applied. trackScale / trackOffset are the track's own (world = offset + scale * local).
        public LyricTypographyLine Prepare(LyricLineLayout entry, IList<LyricFlowChar> chars, float spacing, float trackScale, Vector3 trackOffset, float[] emphasis)
        {
            var line = new LyricTypographyLine { entry = entry, emphasis = emphasis };
            bool vertical = LyricTypographyParams.IsVertical(entry.preset);
            line.flow = LyricTypographyFlow.Layout(chars, vertical, spacing);
            if (entry.preset == LyricLayoutPreset.Default && !entry.positionOverride)
            {
                // Default preset with only tweaks (emphasis / spacing / scale / rotation): the line keeps its legacy place, centred on the song-local origin.
                line.placement = new LyricLinePlacement { layout = entry, preset = entry.preset, scale = entry.scale, euler = entry.rotation };
                line.rotation = entry.rotationOverride ? LyricMat3.FromEuler(entry.rotation) : LyricMat3.Identity;
                line.offset = new Vector3(0, 0, 0); line.scale = entry.scale;
                return line;
            }
            line.placement = LyricTypography.Place(settings.stage, entry, analysis, line.flow.width * trackScale, line.flow.height * trackScale);
            var live = LyricTypography.LiveRotation(line.placement.euler);
            line.rotation = rootRotation.Transpose() * live;
            var rootLocal = rootRotation.Transpose().Apply(line.placement.center - rootPosition);
            line.offset = (rootLocal - trackOffset) * (1f / trackScale);
            line.scale = line.placement.scale;
            return line;
        }

        // Moves one glyph from the line's own frame into the song-local frame the shader uses. The motion (move / exit / path) turns with the line.
        public static void Bake(LyricGpuGlyph g, LyricTypographyLine line)
        {
            var r = line.rotation; float s = line.scale;
            g.rest = line.offset + r.Apply(g.rest * s);
            g.scale = g.scale * s;
            g.rotation = (r * LyricMat3.FromEuler(g.rotation)).ToEuler();
            g.move = r.Apply(g.move * s);
            g.exitDirection = r.Apply(g.exitDirection);
            g.entryOffset = r.Apply(g.entryOffset);
            g.pathRotation = (r * LyricMat3.FromEuler(g.pathRotation)).ToEuler();
            g.radius *= s; g.entryDistance *= s; g.drift *= s; g.jitter *= s;
        }
    }
}
