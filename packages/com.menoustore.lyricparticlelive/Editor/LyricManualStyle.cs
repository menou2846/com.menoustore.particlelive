using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace LyricParticleLive
{
    // One manually edited field of a line and the value it had before the first manual edit (AI baseline).
    // Float: x / Vec2: xy / Vec3: xyz / Color: rgba / Bool: x (0 or 1) / Enum: x (index).
    [Serializable]
    public class LyricManualEdit
    {
        public string field;
        public Vector4 baseline;
    }

    // AI Director 手動仕上げ (動き・見た目・粒子): per-field edits of one line's style on top of the AI direction.
    // - Only the whitelisted direction fields (LyricDirectionSchema) are editable, with the same ranges the AI must respect.
    //   delay / endOffset are the timing tab's (ShiftLineTiming) and are not handled here.
    // - Values are written where LyricTimelineBuilder already reads them (line.style / line.spacing / stagger / staggerOrder),
    //   so the preview and the exported clips use exactly the same values. Nothing new is read by the builder.
    // - A line that follows the common settings is frozen exactly like the AI apply / lyric editor do (resolved copy), so no
    //   other field changes its value. The freeze is undone when every manual edit is reset and the result looks the same.
    public static class LyricManualStyle
    {
        public static readonly DirectionField[] Fields = LyricDirectionSchema.StyleFields
            .Where(f => f.Name != "delay" && f.Name != "endOffset")
            .Concat(LyricDirectionSchema.LayoutFields).ToArray();

        public static DirectionField Field(string name)
        {
            var f = Fields.FirstOrDefault(x => x.Name == name);
            if (f == null) throw new ArgumentException("手動仕上げで編集できない項目です: " + name);
            return f;
        }

        static FieldInfo Info(DirectionField f) { return (f.Layout ? typeof(LyricLine) : typeof(CharacterStyle)).GetField(f.Name, BindingFlags.Public | BindingFlags.Instance); }
        static FieldInfo SongInfo(DirectionField f) { return typeof(LyricSong).GetField(f.Name, BindingFlags.Public | BindingFlags.Instance); }

        // The value LyricTimelineBuilder uses for this line (common settings unless the line has its own style).
        public static object Get(LyricSong song, LyricLine line, DirectionField f)
        {
            if (f.Layout) return line.customStyle ? Info(f).GetValue(line) : SongInfo(f).GetValue(song);
            return Info(f).GetValue(line.customStyle ? line.style : song.DefaultStyle());
        }
        public static T Get<T>(LyricSong song, LyricLine line, string name) { return (T)Get(song, line, Field(name)); }

        public static bool IsEdited(LyricLine line, string name) { return line.manualEdits != null && line.manualEdits.Any(m => m.field == name); }
        public static int EditedCount(LyricLine line) { return line.manualEdits == null ? 0 : line.manualEdits.Count; }

        // Baseline (AI-applied value) of an edited field; the current value when it was never edited.
        public static object Baseline(LyricSong song, LyricLine line, string name)
        {
            var f = Field(name);
            var rec = line.manualEdits == null ? null : line.manualEdits.Find(m => m.field == name);
            return rec == null ? Get(song, line, f) : Unpack(f, rec.baseline);
        }

        // ---------- edit / reset ----------

        public static void Set(LyricSong song, int index, string name, object value)
        {
            if (index < 0 || index >= song.lines.Count) throw new ArgumentOutOfRangeException(nameof(index));
            var f = Field(name);
            var line = song.lines[index];
            value = Clean(f, value);
            var current = Get(song, line, f);
            if (Same(current, value)) return;
            var undo = Snapshot.Of(line);
            bool timingWasValid = song.LineTimingValid(line, 0f, 0f);
            if (!line.customStyle) { Freeze(song, line); line.manualFrozeStyle = true; }
            if (line.manualEdits == null) line.manualEdits = new List<LyricManualEdit>();
            var rec = line.manualEdits.Find(m => m.field == name);
            if (rec == null) { rec = new LyricManualEdit { field = name, baseline = Pack(f, current) }; line.manualEdits.Add(rec); }
            Info(f).SetValue(f.Layout ? (object)line : line.style, value);
            if (Same(Unpack(f, rec.baseline), value)) line.manualEdits.Remove(rec);   // back at the AI value = not edited
            if (timingWasValid && !song.LineTimingValid(line, 0f, 0f))
            {
                undo.Restore(line);
                throw new InvalidOperationException("この値では文字の登場が0秒未満、または退場が登場以前になります。");
            }
            TryFollowCommon(song, line);
        }

        // Back to the AI-applied value of one field (not the default).
        public static void Reset(LyricSong song, int index, string name)
        {
            if (index < 0 || index >= song.lines.Count) throw new ArgumentOutOfRangeException(nameof(index));
            var f = Field(name);
            var line = song.lines[index];
            var rec = line.manualEdits == null ? null : line.manualEdits.Find(m => m.field == name);
            if (rec == null) return;
            var undo = Snapshot.Of(line);
            bool timingWasValid = song.LineTimingValid(line, 0f, 0f);
            Info(f).SetValue(f.Layout ? (object)line : line.style, Unpack(f, rec.baseline));
            line.manualEdits.Remove(rec);
            if (timingWasValid && !song.LineTimingValid(line, 0f, 0f))
            {
                undo.Restore(line);
                throw new InvalidOperationException("AI適用時の値に戻すと、現在のタイミング調整では文字の登場が0秒未満、または退場が登場以前になります。先にタイミングを戻してください。");
            }
            TryFollowCommon(song, line);
        }

        // Resets the given fields (or every manually edited field); fields that cannot be reset are reported, the rest are reset.
        public static List<string> ResetMany(LyricSong song, int index, IEnumerable<string> names = null)
        {
            var line = song.lines[index];
            var failed = new List<string>();
            if (line.manualEdits == null) return failed;
            var targets = line.manualEdits.Select(m => m.field).Where(n => names == null || names.Contains(n)).ToList();
            foreach (string n in targets)
            {
                try { Reset(song, index, n); }
                catch (InvalidOperationException) { failed.Add(n); }
            }
            return failed;
        }

        // AI re-apply: a field the AI specifies for the line becomes the new baseline (its manual record is dropped).
        // The AI then owns the line's own style, so the manual freeze is no longer ours to undo.
        public static void OnDirectionApplied(LyricLine line, IEnumerable<string> fields)
        {
            var names = new HashSet<string>(fields);
            if (names.Count == 0) return;
            if (line.manualEdits != null) line.manualEdits.RemoveAll(m => names.Contains(m.field));
            line.manualFrozeStyle = false;
        }

        // Same sequence as the old lyric editor's SaveLineStyle / the AI apply / ShiftLineTiming: freeze the resolved values.
        static void Freeze(LyricSong song, LyricLine line)
        {
            line.spacing = song.spacing; line.stagger = song.stagger; line.staggerOrder = song.staggerOrder;
            line.style = song.LineStyle(line);
            line.customStyle = true;
        }

        static void TryFollowCommon(LyricSong song, LyricLine line)
        {
            if (!line.manualFrozeStyle || EditedCount(line) > 0 || line.manualAppearShift != 0 || line.manualExitShift != 0) return;
            var common = song.DefaultStyle();
            foreach (var info in typeof(CharacterStyle).GetFields(BindingFlags.Public | BindingFlags.Instance))
                if (!Same(info.GetValue(line.style), info.GetValue(common))) return;
            if (line.spacing != song.spacing || line.stagger != song.stagger || line.staggerOrder != song.staggerOrder) return;
            line.customStyle = false;
            line.manualFrozeStyle = false;
        }

        // ---------- per-character overrides (LyricCharacter.custom) ----------
        // A custom character uses its own CharacterStyle instead of the line's (builder, GPU layout and planner all agree),
        // so an old per-character style keeps winning after the line's direction changes.

        public sealed class CharacterOverride { public int Index; public string Char; public List<string> Fields = new List<string>(); }

        // Every custom character of the line and the style fields where it differs from the line (empty = same as the line).
        public static List<CharacterOverride> CharacterOverrides(LyricSong song, LyricLine line)
        {
            var list = new List<CharacterOverride>();
            if (line.characters == null) return list;
            var lineStyle = song.LineStyle(line);
            var fields = typeof(CharacterStyle).GetFields(BindingFlags.Public | BindingFlags.Instance);
            for (int i = 0; i < line.characters.Count; i++)
            {
                var c = line.characters[i];
                if (c == null || !c.custom) continue;
                var o = new CharacterOverride { Index = i, Char = c.character ?? "" };
                if (c.style == null) o.Fields.Add("(style なし)");
                else foreach (var f in fields) if (!Same(f.GetValue(c.style), f.GetValue(lineStyle))) o.Fields.Add(f.Name);
                list.Add(o);
            }
            return list;
        }

        public static int CharacterOverrideCount(LyricLine line) { return line.characters == null ? 0 : line.characters.Count(c => c != null && c.custom); }

        // Removes the line's per-character styles so every character uses the line's style again. The line itself
        // (style, spacing, stagger, delay / endOffset, the manual timing nudge and manual edits, text, start / end) is untouched.
        // Characters are kept (only their override is dropped) so the text / character list stays in sync.
        public static int ClearCharacterStyles(LyricSong song, int index)
        {
            if (index < 0 || index >= song.lines.Count) throw new ArgumentOutOfRangeException(nameof(index));
            var line = song.lines[index];
            if (line.characters == null) return 0;
            var before = line.characters.Select(c => c == null ? null : new LyricCharacter { character = c.character, custom = c.custom, style = c.style }).ToList();
            bool timingWasValid = song.LineTimingValid(line, 0f, 0f);
            int cleared = 0;
            foreach (var c in line.characters)
            {
                if (c == null || !c.custom) continue;
                c.custom = false;
                c.style = new CharacterStyle();
                cleared++;
            }
            if (cleared > 0 && timingWasValid && !song.LineTimingValid(line, 0f, 0f))
            {
                for (int i = 0; i < before.Count; i++) if (before[i] != null) { line.characters[i].custom = before[i].custom; line.characters[i].style = before[i].style; }
                throw new InvalidOperationException("文字別設定をクリアすると、行の設定では文字の登場が0秒未満、または退場が登場以前になります。先に行のタイミングを確認してください。");
            }
            return cleared;
        }

        // ---------- values ----------

        static bool Same(object a, object b) { return Equals(a, b); }

        static object Clean(DirectionField f, object v)
        {
            Func<float, float> c = x =>
            {
                if (float.IsNaN(x) || float.IsInfinity(x)) throw new InvalidOperationException("「" + f.Name + "」の値が数値ではありません。");
                return Mathf.Clamp(x, f.Min, f.Max);
            };
            switch (f.Kind)
            {
                case DirectionFieldKind.Float: return c(Convert.ToSingle(v));
                case DirectionFieldKind.Vec2: { var a = (Vector2)v; return new Vector2(c(a.x), c(a.y)); }
                case DirectionFieldKind.Vec3: { var a = (Vector3)v; return new Vector3(c(a.x), c(a.y), c(a.z)); }
                case DirectionFieldKind.Color: { var a = (Color)v; return new Color(c(a.r), c(a.g), c(a.b), c(a.a)); }
                case DirectionFieldKind.Bool: return (bool)v;
                default:
                {
                    int i = Convert.ToInt32(v);
                    if (i < 0 || i >= f.Ids.Length) throw new InvalidOperationException("「" + f.Name + "」に未対応の値 " + i + " です。");
                    return i;
                }
            }
        }

        static Vector4 Pack(DirectionField f, object v)
        {
            switch (f.Kind)
            {
                case DirectionFieldKind.Float: return new Vector4((float)v, 0, 0, 0);
                case DirectionFieldKind.Vec2: { var a = (Vector2)v; return new Vector4(a.x, a.y, 0, 0); }
                case DirectionFieldKind.Vec3: { var a = (Vector3)v; return new Vector4(a.x, a.y, a.z, 0); }
                case DirectionFieldKind.Color: { var a = (Color)v; return new Vector4(a.r, a.g, a.b, a.a); }
                case DirectionFieldKind.Bool: return new Vector4((bool)v ? 1 : 0, 0, 0, 0);
                default: return new Vector4((int)v, 0, 0, 0);
            }
        }

        static object Unpack(DirectionField f, Vector4 v)
        {
            switch (f.Kind)
            {
                case DirectionFieldKind.Float: return v.x;
                case DirectionFieldKind.Vec2: return new Vector2(v.x, v.y);
                case DirectionFieldKind.Vec3: return new Vector3(v.x, v.y, v.z);
                case DirectionFieldKind.Color: return new Color(v.x, v.y, v.z, v.w);
                case DirectionFieldKind.Bool: return v.x != 0;
                default: return Mathf.RoundToInt(v.x);
            }
        }

        // Everything Set / Reset may touch on the line, to roll back a rejected value.
        sealed class Snapshot
        {
            bool custom, froze; CharacterStyle style; float spacing, stagger; int order; List<LyricManualEdit> edits;
            public static Snapshot Of(LyricLine l)
            {
                return new Snapshot { custom = l.customStyle, froze = l.manualFrozeStyle, style = l.style.Copy(), spacing = l.spacing, stagger = l.stagger, order = l.staggerOrder,
                    edits = l.manualEdits == null ? null : l.manualEdits.Select(m => new LyricManualEdit { field = m.field, baseline = m.baseline }).ToList() };
            }
            public void Restore(LyricLine l)
            {
                l.customStyle = custom; l.manualFrozeStyle = froze; l.style = style; l.spacing = spacing; l.stagger = stagger; l.staggerOrder = order; l.manualEdits = edits;
            }
        }
    }
}
