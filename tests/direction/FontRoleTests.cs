using System;
using System.Collections.Generic;
using System.Linq;
using LyricParticleLive;
using UnityEngine;

// Font Direction V1: AI Director font ROLES (default / dream / impact / digital) per typography line. Pure logic only: the role -> font registry, strict
// show/1 parsing, planning, validation, copies, and the per-track font override handed to LyricFontAtlas. The atlas itself (Unity Font, glyph images,
// glyph widths in the layout) is NOT run here and is listed as unverified.
static class FontRoleTests
{
    static LyricFontChoice Win(string name) { return new LyricFontChoice { useWindowsFont = true, windowsFont = name }; }

    static LyricTypographySettings Registry()
    {
        var t = ScriptableObject.CreateInstance<LyricTypographySettings>();
        t.fontRoles.Add(new LyricFontRoleEntry { role = "dream", japanese = Win("Yu Mincho"), english = Win("Georgia") });
        t.fontRoles.Add(new LyricFontRoleEntry { role = "impact", japanese = new LyricFontChoice { windowsFont = "" }, english = Win("Impact") });   // no Japanese font
        return t;
    }

    static string Thrown(Action a)
    {
        try { a(); return null; }
        catch (InvalidOperationException e) { return e.Message; }
    }

    static void IdsTests()
    {
        T.Ok(LyricFontRole.Ids.SequenceEqual(new[] { "default", "dream", "impact", "digital" }), "font role: the ids and their order are the four roles of the spec");
        T.Ok(LyricFontRole.IsKnown("dream") && !LyricFontRole.IsKnown("Yu Mincho") && !LyricFontRole.IsKnown(""), "font role: only the ids are known (a font name is not a role)");
        T.Ok(LyricShowFields.TypographyLine.Any(f => f.Name == "fontRole" && f.Kind == ShowFieldKind.Enum && f.Ids.SequenceEqual(LyricFontRole.Ids)), "font role: show/1 typography lines take fontRole as an enum of the role ids");
    }

    static void ChooseTests()
    {
        var t = Registry();
        T.Ok(LyricFontRole.Choose(t, "dream", "ja").windowsFont == "Yu Mincho" && LyricFontRole.Choose(t, "dream", "en").windowsFont == "Georgia", "font role: Japanese and English lines get their own font of the role");
        T.Ok(LyricFontRole.Choose(t, "dream", "EN").windowsFont == "Georgia", "font role: the language is matched case-insensitively");
        T.Ok(LyricFontRole.Choose(t, "impact", "en").windowsFont == "Impact", "font role: a role may register only one language");
        T.Ok(Thrown(() => LyricFontRole.Choose(t, "comic", "ja")).Contains("不明"), "font role: an unknown role is an error");
        T.Ok(Thrown(() => LyricFontRole.Choose(t, "dream", "")).Contains("言語"), "font role: a track without a language (ja / en) is an error for a role");
        T.Ok(Thrown(() => LyricFontRole.Choose(t, "impact", "ja")).Contains("日本語フォントが登録されていません"), "font role: a missing Japanese font is an error, not a silent fallback");
        T.Ok(Thrown(() => LyricFontRole.Choose(t, "digital", "en")).Contains("英語フォントが登録されていません"), "font role: an unregistered role is an error, not a silent fallback");
        T.Ok(Thrown(() => LyricFontRole.Choose(null, "dream", "ja")).Contains("登録されていません"), "font role: no settings asset means no registered font");
    }

    static void LineFontTests()
    {
        var t = Registry();
        t.lines.Add(new LyricLineLayout { trackIndex = 0, lineIndex = 1, fontRole = "dream" });
        t.lines.Add(new LyricLineLayout { trackIndex = 1, lineIndex = 0, fontRole = "" });   // a line without a role
        var f = LyricFontRole.LineFonts(t, 0, "ja");
        T.Ok(f != null && f(1) != null && f(1).windowsFont == "Yu Mincho" && f(0) == null && f(2) == null, "font role: the track's override gives the role font for its line only; other lines keep their own font (null)");
        T.Ok(LyricFontRole.LineFonts(t, 1, "ja") == null, "font role: a track without any role gives no override (the atlas is built exactly as before)");
        T.Ok(LyricFontRole.LineFonts(null, 0, "ja") == null, "font role: no typography asset gives no override");
        // a role that cannot be resolved is reported before any atlas is built, with the failing track's language
        t.lines.Add(new LyricLineLayout { trackIndex = 2, lineIndex = 0, fontRole = "impact" });
        T.Ok(Thrown(() => LyricFontRole.LineFonts(t, 2, "ja")).Contains("impact") && LyricFontRole.LineFonts(t, 2, "en") != null, "font role: the override of a track is resolved eagerly and per language");
        // the override object is the registry's own choice (the atlas reads it, never writes it)
        T.Ok(ReferenceEquals(f(1), t.fontRoles[0].japanese), "font role: the override is the registered choice itself");
    }

    static void ValidateAndCopyTests()
    {
        var t = Registry();
        T.Ok(t.Validate().Count == 0, "font role: a registry with known, unique roles validates");
        t.fontRoles.Add(new LyricFontRoleEntry { role = "dream" });
        T.Ok(t.Validate().Any(e => e.Contains("重複")), "font role: a role registered twice is an error");
        t.fontRoles.RemoveAt(t.fontRoles.Count - 1);
        t.fontRoles.Add(new LyricFontRoleEntry { role = "comic" });
        T.Ok(t.Validate().Any(e => e.Contains("comic") && e.Contains("不明")), "font role: an unknown role in the registry is an error");
        t.fontRoles.RemoveAt(t.fontRoles.Count - 1);
        t.lines.Add(new LyricLineLayout { trackIndex = 0, lineIndex = 0, fontRole = "Yu Mincho" });
        T.Ok(t.Validate().Any(e => e.Contains("Yu Mincho") && e.Contains("不明")), "font role: a line with a font name instead of a role is an error");

        var c = Registry().Clone();
        T.Ok(c.fontRoles.Count == 2 && c.fontRoles[0] != null && c.fontRoles[0].japanese != null && c.fontRoles[0].japanese.windowsFont == "Yu Mincho", "font role: Clone keeps the registry");
        c.fontRoles[0].japanese.windowsFont = "Changed";
        T.Ok(Registry().fontRoles[0].japanese.windowsFont == "Yu Mincho", "font role: the clone does not share the registry's choices");
    }

    static void LayoutCompatTests()
    {
        var plain = new LyricLineLayout();
        T.Ok(plain.fontRole == "" && plain.IsDefault, "font role: a line without a role is default, as before");
        T.Ok(!new LyricLineLayout { fontRole = "dream" }.IsDefault, "font role: a role makes the line a non-default layout (it is listed and written)");
        T.Ok(new LyricLineLayout { fontRole = "dream" }.Copy().fontRole == "dream", "font role: Copy keeps the role");
    }

    static void ShowSchemaTests()
    {
        string line = "\"typography\":{\"lines\":[{\"track\":0,\"line\":1,\"text\":\"Shine on us\",\"fontRole\":\"dream\"}]}";
        var ok = LyricShowSchema.Parse("{\"schema\":\"lyricparticlelive.show/1\"," + line + "}");
        T.Ok(ok.Ok && ok.Doc.TypographyLines[0].Ops.Get("fontRole").Id == "dream", "font role show/1: fontRole is accepted and read as its id");
        var bad = LyricShowSchema.Parse("{\"schema\":\"lyricparticlelive.show/1\",\"typography\":{\"lines\":[{\"track\":0,\"line\":1,\"text\":\"Shine on us\",\"fontRole\":\"Yu Mincho\"}]}}");
        T.Ok(!bad.Ok && bad.Errors.Any(e => e.Contains("fontRole")), "font role show/1: a font name in fontRole is rejected by the strict schema");
        var none = LyricShowSchema.Parse("{\"schema\":\"lyricparticlelive.show/1\",\"typography\":{\"lines\":[{\"track\":0,\"line\":1,\"text\":\"Shine on us\",\"preset\":\"left\"}]}}");
        T.Ok(none.Ok && none.Doc.TypographyLines[0].Ops.Get("fontRole") == null, "font role show/1: without fontRole nothing is written (existing shows unchanged)");

        var rig = ShowTests.MakeRig();
        if (rig.Typo == null) rig.Typo = ScriptableObject.CreateInstance<LyricTypographySettings>();
        rig.Typo.fontRoles.Add(new LyricFontRoleEntry { role = "dream", japanese = Win("Yu Mincho"), english = Win("Georgia") });
        var plan = LyricShowPlanner.Plan(rig.Targets, ok.Doc);
        var l = plan.Typography.Find(0, 1);
        T.Ok(l != null && l.fontRole == "dream" && plan.Warnings.All(w => !w.Contains("未登録")), "font role plan: the role is written to the line and a registered role gives no warning");
        var missing = LyricShowSchema.Parse("{\"schema\":\"lyricparticlelive.show/1\",\"typography\":{\"lines\":[{\"track\":0,\"line\":1,\"text\":\"Shine on us\",\"fontRole\":\"digital\"}]}}");
        var plan2 = LyricShowPlanner.Plan(rig.Targets, missing.Doc);
        T.Ok(plan2.Typography.Find(0, 1).fontRole == "digital" && plan2.Warnings.Any(w => w.Contains("digital") && w.Contains("未登録")), "font role plan: an unregistered role is written and warned, never replaced by another role");
    }

    public static void Run()
    {
        IdsTests();
        ChooseTests();
        LineFontTests();
        ValidateAndCopyTests();
        LayoutCompatTests();
        ShowSchemaTests();
    }
}
