using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace LyricParticleLive
{
    // Font Direction V1. The AI Director names a font ROLE per typography line, never a font. The project maps every role to a real font per language
    // (ja / en) in its LyricTypographySettings, which is saved with the project. A role without a font for the line's language is an error: nothing is
    // replaced silently. A line without a role keeps the song's own font exactly as before.
    public static class LyricFontRole
    {
        public const string Default = "default", Dream = "dream", Impact = "impact", Digital = "digital";
        public static readonly string[] Ids = { Default, Dream, Impact, Digital };   // schema order (the show/1 enum)
        public const string Japanese = "ja", English = "en";                          // LyricTrack.language

        public static bool IsKnown(string id) { return Array.IndexOf(Ids, id) >= 0; }

        // The font of a role for a line in the given language. Throws for an unknown role, a track without ja / en, or a role with no font for that language.
        public static LyricFontChoice Choose(LyricTypographySettings settings, string role, string language)
        {
            if (!IsKnown(role)) throw new InvalidOperationException("フォントRole「" + role + "」は不明です（" + string.Join(" / ", Ids) + "）。");
            string lang = (language ?? "").Trim().ToLowerInvariant();
            if (lang != Japanese && lang != English) throw new InvalidOperationException("フォントRole「" + role + "」を使うトラックには言語（ja / en）を設定してください。");
            var entry = settings == null || settings.fontRoles == null ? null : settings.fontRoles.FirstOrDefault(r => r != null && r.role == role);
            var choice = entry == null ? null : lang == Japanese ? entry.japanese : entry.english;
            if (choice == null || !choice.IsSet)
                throw new InvalidOperationException("フォントRole「" + role + "」の" + (lang == Japanese ? "日本語" : "英語") + "フォントが登録されていません。Typography設定の Font Roles に登録してください。");
            return choice;
        }

        // Per-line font override of one track for LyricFontAtlas.Build. null when no line of the track has a role (the atlas is then built exactly as before).
        // Every role is resolved here, before any atlas is built, so a missing font is reported with its track and role.
        public static Func<int, LyricFontChoice> LineFonts(LyricTypographySettings settings, int trackIndex, string language)
        {
            if (settings == null || settings.lines == null) return null;
            var chosen = new Dictionary<int, LyricFontChoice>();
            foreach (var l in settings.lines)
                if (l != null && l.trackIndex == trackIndex && !string.IsNullOrEmpty(l.fontRole)) chosen[l.lineIndex] = Choose(settings, l.fontRole, language);
            if (chosen.Count == 0) return null;
            return i => { LyricFontChoice choice; return chosen.TryGetValue(i, out choice) ? choice : null; };
        }
    }

    // One font as the project refers to it: a Windows font by name, or a Font asset (Dynamic). The same two choices a LyricLine has.
    [Serializable]
    public class LyricFontChoice
    {
        public bool useWindowsFont = true;
        public string windowsFont = "Yu Gothic";
        public Font font;
        public bool IsSet { get { return useWindowsFont ? !string.IsNullOrEmpty(windowsFont) : font != null; } }
        public LyricFontChoice Copy() { return (LyricFontChoice)MemberwiseClone(); }
    }

    // The fonts of one role: one for Japanese lines and one for English lines.
    [Serializable]
    public class LyricFontRoleEntry
    {
        public string role = LyricFontRole.Default;
        public LyricFontChoice japanese = new LyricFontChoice();
        public LyricFontChoice english = new LyricFontChoice();
        public LyricFontRoleEntry Copy()
        {
            return new LyricFontRoleEntry { role = role, japanese = japanese == null ? null : japanese.Copy(), english = english == null ? null : english.Copy() };
        }
    }
}
