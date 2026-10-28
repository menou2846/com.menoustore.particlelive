using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace LyricParticleLive
{
    // Kept in its own file named after the class (see LyricParticleFusionSettings): Unity binds a ScriptableObject asset to the MonoScript of the
    // file with the same name. Editor-side typography layout asset of a LyricPerformance: the stage and the per-line layouts.
    // LyricSong / LyricPerformance are never changed; a line without an entry (or with the Default preset) is laid out exactly as before.
    public class LyricTypographySettings : ScriptableObject
    {
        public LyricPerformance performance;                 // optional: used by the editor to list the lines and to export
        public LyricStageComposition stage = new LyricStageComposition();
        public List<LyricLineLayout> lines = new List<LyricLineLayout>();
        public List<LyricFontRoleEntry> fontRoles = new List<LyricFontRoleEntry>();   // Font Direction V1: the font of each role, per language (ja / en)

        public LyricLineLayout Find(int trackIndex, int lineIndex)
        {
            foreach (var l in lines) if (l != null && l.trackIndex == trackIndex && l.lineIndex == lineIndex) return l;
            return null;
        }

        // Ranges and duplicates only (no performance needed). Existence of tracks / lines / characters is checked against the real data by the layout.
        public List<string> Validate()
        {
            var errors = new List<string>();
            LyricTypographyParams.ValidateStage(stage, errors);
            if (lines == null) { errors.Add("行の設定がありません。"); return errors; }
            if (lines.Count > LyricTypographyParams.MaxLines) errors.Add("行の設定が多すぎます（最大 " + LyricTypographyParams.MaxLines + "）。");
            var seen = new HashSet<string>();
            for (int i = 0; i < lines.Count; i++)
            {
                var l = lines[i];
                string label = "行設定" + (i + 1) + (l == null ? "" : "（トラック" + l.trackIndex + " / " + (l.lineIndex + 1) + "行目）") + "：";
                LyricTypographyParams.ValidateLine(l, label, errors);
                if (l != null && !seen.Add(l.trackIndex + "/" + l.lineIndex)) errors.Add(label + "同じ行の設定が重複しています。");
                if (l != null && !string.IsNullOrEmpty(l.fontRole) && !LyricFontRole.IsKnown(l.fontRole)) errors.Add(label + "フォントRole「" + l.fontRole + "」は不明です。");
            }
            var roles = new HashSet<string>();
            foreach (var r in fontRoles ?? new List<LyricFontRoleEntry>())
            {
                if (r == null) continue;
                if (!LyricFontRole.IsKnown(r.role)) errors.Add("フォントRole「" + r.role + "」は不明です。");
                else if (!roles.Add(r.role)) errors.Add("フォントRole「" + r.role + "」が重複しています。");
            }
            return errors;
        }

        public LyricTypographySettings Clone()
        {
            var c = CreateInstance<LyricTypographySettings>();
            c.name = name; c.performance = performance;
            c.stage = (LyricStageComposition)JsonCopy(stage);
            foreach (var l in lines) c.lines.Add(l == null ? null : l.Copy());
            foreach (var r in fontRoles) c.fontRoles.Add(r == null ? null : r.Copy());
            return c;
        }

        static LyricStageComposition JsonCopy(LyricStageComposition s)
        {
            return new LyricStageComposition
            {
                center = s.center, avatarHeight = s.avatarHeight, avatarRadius = s.avatarRadius, topGap = s.topGap, sideGap = s.sideGap, sideHeight = s.sideHeight,
                midDistance = s.midDistance, frontDistance = s.frontDistance, backDistance = s.backDistance, diagonalAngle = s.diagonalAngle, stackStep = s.stackStep
            };
        }
    }
}
