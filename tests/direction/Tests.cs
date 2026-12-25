using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using LyricParticleLive;
using UnityEngine;

static class T
{
    static int pass, fail;
    public static void Ok(bool c, string name) { if (c) pass++; else { fail++; Console.WriteLine("FAIL: " + name); } }
    public static int Done() { Console.WriteLine("passed " + pass + ", failed " + fail); return fail == 0 ? 0 : 1; }
}

static class Program
{
    // Field-by-field dump of everything LyricSong would serialize (lines, styles, characters).
    internal static string Dump(object v, int depth = 0)
    {
        if (v == null) return "null";
        var t = v.GetType();
        if (t.IsPrimitive || t == typeof(string)) return Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture);
        if (v is UnityEngine.Object && !(v is ScriptableObject)) return "obj";
        if (v is System.Collections.IList) return "[" + string.Join(",", ((System.Collections.IList)v).Cast<object>().Select(e => Dump(e, depth + 1)).ToArray()) + "]";
        return "{" + string.Join(";", t.GetFields(BindingFlags.Public | BindingFlags.Instance).Select(f => f.Name + "=" + Dump(f.GetValue(v), depth + 1)).ToArray()) + "}";
    }

    internal static LyricSong MakeSong()
    {
        var s = ScriptableObject.CreateInstance<LyricSong>();
        s.useWindowsFont = true; s.bpm = 128;
        // non-default common values, so any loss of inherited values is detectable
        s.height = .31f; s.color = new Color(1, 0, 0); s.brightness = 2.5f; s.enter = .5f; s.scatterTime = 1.2f; s.scatterDistance = .9f;
        s.drift = .07f; s.exit = 3; s.entrance = 4; s.spacing = .03f; s.stagger = .06f; s.scatterWithExit = false; s.assembleOnEnter = true;
        s.lines.Add(new LyricLine { text = "光の向こうへ", start = 0, end = 4 });
        s.lines.Add(new LyricLine { text = "Hello World", start = 4, end = 8 });
        s.lines.Add(new LyricLine { text = "言葉が空に", start = 8, end = 12 });
        foreach (var l in s.lines) l.SyncCharacters();
        // line 2 already has its own style and one customised character
        s.lines[2].customStyle = true; s.lines[2].style = s.DefaultStyle(); s.lines[2].style.glitch = .3f; s.lines[2].spacing = .05f; s.lines[2].stagger = .1f;
        s.lines[2].characters[1].custom = true; s.lines[2].characters[1].style = s.lines[2].style.Copy(); s.lines[2].characters[1].style.warp = .5f;
        return s;
    }

    static DirectionDoc Parse(string json, out DirectionParseResult r) { r = LyricDirectionSchema.Parse(json); return r.Doc; }
    static bool Rejects(string json, string contains = null)
    {
        var r = LyricDirectionSchema.Parse(json);
        return !r.Ok && (contains == null || r.Errors.Any(e => e.Contains(contains)));
    }
    const string Head = "{\"schema\":\"lyricparticlelive.direction/1\"";

    static void JsonTests()
    {
        T.Ok(LyricDirectionSchema.Parse(Head + "}").Ok, "minimal doc valid");
        T.Ok(Rejects("", "JSON"), "empty text");
        T.Ok(Rejects("{", "JSON"), "truncated");
        T.Ok(Rejects(Head + ",}", "JSON"), "trailing comma");
        T.Ok(Rejects(Head + ",\"schema\":\"x\"}", "重複"), "duplicate key");
        T.Ok(Rejects(Head + "} x", "余分"), "trailing garbage");
        T.Ok(Rejects("[1]", "ルート"), "root not object");
        T.Ok(Rejects("{\"x\":NaN}", "JSON"), "NaN literal");
        T.Ok(Rejects("{\"x\":1e999}", "範囲外"), "number overflow");
        T.Ok(Rejects("{\"x\":01}", "JSON") || Rejects("{\"x\":01}"), "leading zero");
        T.Ok(Rejects("{\"x\":\"a\nb\"}", "制御文字"), "raw control char in string");
        T.Ok(Rejects(new string('[', 40) + new string(']', 40), "深す"), "nesting depth");
        T.Ok(Rejects("{}", "schema"), "missing schema");
        T.Ok(Rejects("{\"schema\":\"lyricparticlelive.direction/2\"}", "未対応のバージョン"), "future version");
        T.Ok(Rejects("{\"schema\":\"other/1\"}", "スキーマID"), "other schema");
        T.Ok(Rejects("{\"schema\":1}", "文字列"), "schema type");
        T.Ok(Rejects(Head + ",\"exec\":\"rm -rf /\"}", "未知"), "unknown top-level key");
        T.Ok(Rejects(Head + ",\"common\":{\"hacker\":1}}", "未知"), "unknown field");
        T.Ok(Rejects(Head + ",\"common\":{\"glitch\":0.5}}", "共通設定では"), "line-only field in common");
        T.Ok(Rejects(Head + ",\"common\":{\"height\":\"big\"}}", "数値"), "string for float");
        T.Ok(Rejects(Head + ",\"common\":{\"height\":0}}", "範囲外"), "height below min");
        T.Ok(Rejects(Head + ",\"common\":{\"brightness\":-1}}", "範囲外"), "brightness negative");
        T.Ok(Rejects(Head + ",\"common\":{\"entrance\":3}}", "文字列のID"), "enum as int rejected");
        T.Ok(Rejects(Head + ",\"common\":{\"entrance\":\"nope\"}}", "未知のID"), "unknown enum id");
        T.Ok(Rejects(Head + ",\"common\":{\"assembleOnEnter\":1}}", "true/false"), "bool as number");
        T.Ok(Rejects(Head + ",\"common\":{\"exitDirection\":[1,2]}}", "3個"), "vec3 wrong length");
        T.Ok(Rejects(Head + ",\"common\":{\"exitDirection\":[1,2,\"x\"]}}", "数値"), "vec3 element type");
        T.Ok(Rejects(Head + ",\"common\":{\"color\":\"red\"}}", "色は"), "bad color string");
        T.Ok(Rejects(Head + ",\"common\":{\"color\":[2,0,0,1]}}", "範囲外"), "color out of range");
        T.Ok(Rejects(Head + ",\"lines\":[{\"index\":-1,\"text\":\"a\"}]}", "範囲外"), "negative line index");
        T.Ok(Rejects(Head + ",\"lines\":[{\"index\":1.5,\"text\":\"a\"}]}", "整数"), "fractional line index");
        T.Ok(Rejects(Head + ",\"lines\":[{\"index\":0}]}", "text"), "missing text");
        T.Ok(Rejects(Head + ",\"lines\":[{\"index\":0,\"text\":\"a\"},{\"index\":0,\"text\":\"a\"}]}", "重複"), "duplicate line index");
        T.Ok(Rejects(Head + ",\"lines\":[{\"index\":0,\"text\":\"a\",\"characters\":[{\"index\":0,\"char\":\"a\",\"style\":{\"spacing\":1}}]}]}", "文字単位では"), "layout field per char");
        T.Ok(Rejects(Head + ",\"lines\":[{\"index\":0,\"text\":\"a\",\"characters\":[{\"index\":0,\"style\":{}}]}]}", "char"), "char missing char");
        T.Ok(Rejects(Head + ",\"lines\":[{\"index\":0,\"text\":\"a\",\"evil\":1}]}", "未知"), "unknown line key");
        var many = Head + ",\"common\":{" + string.Join(",", Enumerable.Range(0, 100).Select(i => "\"bad" + i + "\":1").ToArray()) + "}}";
        var many2 = LyricDirectionSchema.Parse(many);
        T.Ok(!many2.Ok && many2.Errors.Count <= 42 && many2.Errors.Last().Contains("省略"), "error list is capped");
        // valid shapes
        var good = LyricDirectionSchema.Parse(Head + ",\"notes\":\"n\",\"common\":{\"entrance\":\"assemble3D\",\"color\":\"#66D9FF\",\"exitDirection\":[0,1,0]}," +
            "\"lines\":[{\"index\":0,\"text\":\"a\",\"style\":{\"glitch\":0.6,\"path\":\"spiral\",\"color\":[1,0,0]},\"characters\":[{\"index\":0,\"char\":\"a\",\"style\":{\"jitter\":0.01}}]}]}");
        T.Ok(good.Ok && good.Doc.Common.Count == 3 && good.Doc.Lines[0].Chars.Count == 1, "valid doc parses");
        var col = good.Doc.Common.First(o => o.Field.Name == "color").Numbers;
        T.Ok(Math.Abs(col[0] - 0x66 / 255f) < 1e-6 && col[3] == 1f, "hex color parsed");
        T.Ok(LyricDirectionSchema.Parse(Head + ",\"lines\":[{\"index\":0,\"text\":\"\\u5149\\\"\"}]}").Doc.Lines[0].Text == "光\"", "unicode escapes");
        // enum ID tables must line up with the editor's name arrays (append-only contract)
        T.Ok(LyricDirectionSchema.EntranceIds.Length == CharacterStyle.EntranceNames.Length, "entrance id count == EntranceNames");
        T.Ok(LyricDirectionSchema.ExitIds.Length == CharacterStyle.ExitNames.Length, "exit id count == ExitNames");
        T.Ok(LyricDirectionSchema.EntranceIds.Distinct().Count() == LyricDirectionSchema.EntranceIds.Length, "entrance ids unique");
        // whitelist == real fields, and every CharacterStyle field is covered
        var info = typeof(CharacterStyle).GetFields(BindingFlags.Public | BindingFlags.Instance).Select(f => f.Name).OrderBy(x => x).ToArray();
        var wl = LyricDirectionSchema.StyleFields.Select(f => f.Name).OrderBy(x => x).ToArray();
        T.Ok(info.SequenceEqual(wl), "whitelist covers exactly the CharacterStyle fields");
        foreach (var f in LyricDirectionSchema.AllFields.Where(f => f.InCommon))
            T.Ok(typeof(LyricSong).GetField(f.Name) != null && typeof(LyricSong).GetField(f.Name).FieldType == typeof(CharacterStyle).GetField(f.Name, BindingFlags.Public | BindingFlags.Instance)?.FieldType || f.Layout, "common field exists on LyricSong: " + f.Name);
    }

    static DirectionPlan PlanOf(LyricSong song, string json)
    {
        var r = LyricDirectionSchema.Parse(json);
        if (!r.Ok) throw new Exception("test json invalid: " + string.Join(" | ", r.Errors.ToArray()));
        return LyricDirectionPlanner.Plan(song, r.Doc);
    }

    static void PlannerTests()
    {
        // export -> parse -> plan: no differences, nothing to apply
        var song = MakeSong();
        string json = LyricDirectionPlanner.Export(song);
        var rt = LyricDirectionSchema.Parse(json);
        T.Ok(rt.Ok, "export parses back: " + string.Join("|", rt.Errors.ToArray()));
        string before = Dump(song);
        var plan = LyricDirectionPlanner.Plan(song, rt.Doc);
        T.Ok(plan.Errors.Count == 0 && plan.Changes.Count == 0 && !plan.CanApply && plan.UnchangedCount > 0, "round trip has no changes");
        T.Ok(Dump(song) == before, "Plan leaves song untouched (round trip)");
        T.Ok(json.Contains("\"index\": 2") && json.Contains("\"glitch\": 0.3") && json.Contains("\"warp\": 0.5"), "export contains custom line/char data");
        T.Ok(LyricDirectionPlanner.Export(song) == json, "export is deterministic");

        // partial apply on a plain (non-custom) line: unspecified fields stay as resolved before
        var s2 = MakeSong();
        var resolvedBefore = s2.lines.Select(l => l.characters.Select((c, i) => Dump(c.custom ? c.style : s2.LineStyle(l))).ToArray()).ToArray();
        var p = PlanOf(s2, Head + ",\"lines\":[{\"index\":0,\"text\":\"光の向こうへ\",\"style\":{\"glitch\":0.6,\"entrance\":\"assemble3D\"}}]}");
        T.Ok(p.Errors.Count == 0 && p.Changes.Count == 2 && p.CanApply, "line patch plans 2 changes: " + string.Join("|", p.Errors.ToArray()));
        T.Ok(p.Changes.Any(c => c.Field == "entrance" && c.Before == "zoomFromDepth" && c.After == "assemble3D"), "diff shows before/after ids");
        T.Ok(p.Warnings.Any(w => w.Contains("追従しなく")), "inheritance freeze is reported");
        string snap = Dump(s2);
        int undoCalls = 0;
        var applied = LyricDirectionPlanner.ApplyChecked(s2, PlanDoc(p), () => undoCalls++);
        T.Ok(undoCalls == 1 && applied.CanApply && Dump(s2) != snap, "ApplyChecked mutates once after undo hook");
        T.Ok(s2.lines[0].customStyle && s2.lines[0].style.glitch == .6f && s2.lines[0].style.entrance == 8, "specified fields applied");
        T.Ok(s2.lines[0].spacing == s2.spacing && s2.lines[0].stagger == s2.stagger, "line spacing/stagger frozen at current values");
        var dflt = s2.DefaultStyle();
        var st = s2.lines[0].style;
        T.Ok(st.height == dflt.height && st.color.Equals(dflt.color) && st.brightness == dflt.brightness && st.enter == dflt.enter && st.exit == dflt.exit && st.scatterDistance == dflt.scatterDistance, "unspecified fields keep resolved common values");
        T.Ok(Dump(s2.lines[1]) == Dump(MakeSong().lines[1]) && Dump(s2.lines[2]) == Dump(MakeSong().lines[2]), "other lines untouched");
        for (int li = 1; li < 3; li++) for (int ci = 0; ci < s2.lines[li].characters.Count; ci++)
            T.Ok(Dump(s2.lines[li].characters[ci].custom ? s2.lines[li].characters[ci].style : s2.LineStyle(s2.lines[li])) == resolvedBefore[li][ci], "resolved style unchanged line " + li + " char " + ci);

        // re-applying the same doc is a no-op
        var again = PlanOf(s2, Head + ",\"lines\":[{\"index\":0,\"text\":\"光の向こうへ\",\"style\":{\"glitch\":0.6,\"entrance\":\"assemble3D\"}}]}");
        T.Ok(again.Changes.Count == 0 && !again.CanApply, "re-apply is a no-op");

        // no-op patch must not freeze inheritance
        var s3 = MakeSong(); string s3before = Dump(s3);
        var noop = PlanOf(s3, Head + ",\"lines\":[{\"index\":0,\"text\":\"光の向こうへ\",\"style\":{\"glitch\":0}}]}");
        T.Ok(noop.Changes.Count == 0, "equal value is not a change");
        LyricDirectionPlanner.ApplyChecked(s3, noop.Doc, null);
        T.Ok(Dump(s3) == s3before && !s3.lines[0].customStyle, "no-op apply does not mutate or freeze inheritance");

        // common patch: affects non-custom lines only, custom line keeps its own
        var s4 = MakeSong();
        var cp = PlanOf(s4, Head + ",\"common\":{\"height\":0.3,\"stagger\":0.08,\"color\":\"#00FF00\"}}");
        T.Ok(cp.Errors.Count == 0 && cp.Changes.Count == 3, "common patch 3 changes: " + string.Join("|", cp.Errors.ToArray()));
        T.Ok(cp.Warnings.Any(w => w.Contains("1 行")), "warns custom lines are not affected");
        LyricDirectionPlanner.ApplyChecked(s4, cp.Doc, null);
        T.Ok(s4.height == .3f && s4.stagger == .08f && s4.color.g == 1f, "common applied");
        T.Ok(s4.LineStyle(s4.lines[0]).height == .3f && s4.LineStyle(s4.lines[2]).height == .31f, "custom line keeps own height");

        // per-character patch
        var s5 = MakeSong();
        var chp = PlanOf(s5, Head + ",\"lines\":[{\"index\":1,\"text\":\"Hello World\",\"characters\":[{\"index\":0,\"char\":\"H\",\"style\":{\"jitter\":0.02}}]}]}");
        T.Ok(chp.Errors.Count == 0 && chp.Changes.Count == 1, "char patch plans 1 change");
        LyricDirectionPlanner.ApplyChecked(s5, chp.Doc, null);
        T.Ok(s5.lines[1].characters[0].custom && s5.lines[1].characters[0].style.jitter == .02f && !s5.lines[1].customStyle && !s5.lines[1].characters[1].custom, "only that character becomes custom");

        // rejections never mutate and never call the undo hook
        string[] bad = {
            Head + ",\"lines\":[{\"index\":9,\"text\":\"x\"}]}",
            Head + ",\"lines\":[{\"index\":0,\"text\":\"違う歌詞\",\"style\":{\"glitch\":1}}]}",
            Head + ",\"lines\":[{\"index\":1,\"text\":\"Hello World\",\"characters\":[{\"index\":99,\"char\":\"H\",\"style\":{\"glitch\":1}}]}]}",
            Head + ",\"lines\":[{\"index\":1,\"text\":\"Hello World\",\"characters\":[{\"index\":0,\"char\":\"X\",\"style\":{\"glitch\":1}}]}]}",
        };
        foreach (string b in bad)
        {
            var s6 = MakeSong(); string d6 = Dump(s6); int calls = 0;
            var bp = PlanOf(s6, b);
            var res = LyricDirectionPlanner.ApplyChecked(s6, bp.Doc, () => calls++);
            T.Ok(bp.Errors.Count > 0 && !res.CanApply && calls == 0 && Dump(s6) == d6, "rejected without mutation: " + b.Substring(Head.Length, Math.Min(50, b.Length - Head.Length)));
        }
        T.Ok(PlanOf(MakeSong(), bad[1]).Errors[0].Contains("歌詞が一致しません"), "lyric mismatch message");

        // one bad line blocks the whole file (no partial apply of the good one)
        var s7 = MakeSong(); string d7 = Dump(s7);
        var mix = PlanOf(s7, Head + ",\"lines\":[{\"index\":0,\"text\":\"光の向こうへ\",\"style\":{\"glitch\":0.6}},{\"index\":1,\"text\":\"WRONG\",\"style\":{\"glitch\":0.6}}]}");
        LyricDirectionPlanner.ApplyChecked(s7, mix.Doc, null);
        T.Ok(mix.Errors.Count == 1 && Dump(s7) == d7, "valid + invalid line: nothing applied");

        // timing guard: endOffset pushes end before start
        var s8 = MakeSong(); string d8 = Dump(s8);
        var tp = PlanOf(s8, Head + ",\"lines\":[{\"index\":0,\"text\":\"光の向こうへ\",\"style\":{\"endOffset\":-30}}]}");
        T.Ok(tp.Errors.Count == 1 && tp.Errors[0].Contains("終了が開始以前"), "timing guard rejects impossible timing");
        T.Ok(Dump(s8) == d8, "timing rejection leaves song untouched");

        // info.lineCount mismatch is only a warning
        var ip = PlanOf(MakeSong(), Head + ",\"info\":{\"lineCount\":99},\"common\":{\"drift\":0.1}}");
        T.Ok(ip.Errors.Count == 0 && ip.Warnings.Any(w => w.Contains("lineCount")), "lineCount mismatch warns");

        // song with out-of-sync characters
        var s9 = MakeSong(); s9.lines[1].text = "Hello Worlds";
        var sp = PlanOf(s9, Head + ",\"lines\":[{\"index\":1,\"text\":\"Hello Worlds\",\"characters\":[{\"index\":0,\"char\":\"H\",\"style\":{\"jitter\":0.02}}]}]}");
        T.Ok(sp.Errors.Any(e => e.Contains("同期")), "out-of-sync characters are rejected");
        T.Ok(LyricDirectionPlanner.Plan(null, rt.Doc).Errors.Count == 1, "null song rejected");
    }

    static DirectionDoc PlanDoc(DirectionPlan p) { return p.Doc; }

    static int Main(string[] args)
    {
        // CI can validate only the newly added library while stacked PRs are still under review.
        // The default run remains the complete 2k+ assertion regression suite.
        if (args.Length > 0 && args[0] == "--motion-library-only")
        {
            MotionKnowledgeTests.Run();
            return T.Done();
        }
        JsonTests();
        PlannerTests();
        PromptTests.Run();
        MotionTests.Run();
        PerformanceTests.Run();
        ExportTests.Run();
        GpuLyricTests.Run();
        FusionTests.Run();
        BudgetTests.Run();
        MoodTests.Run();
        PersistenceTests.Run();
        C1bTests.Run();
        ReviewTests.Run();
        CompareTests.Run();
        SpatialFxTests.Run();
        SpatialFxMoodTests.Run();
        TypographyTests.Run();
        VisualTests.Run();
        HdrParticleTests.Run();
        InkEmissionTests.Run();
        ShowTests.Run();
        ComposeTests.Run();
        GuardTests.Run();
        MotionEngineTests.Run();
        ShowExportTests.Run();
        CreativeGuideTests.Run();
        MotionKnowledgeTests.Run();
        ColorFollowTests.Run();
        OptimizeTests.Run();
        LineTimingTests.Run();
        PasteLyricsTests.Run();
        ManualStyleTests.Run();
        WishesTests.Run();
        // writer round trip: parse(write(x)) preserves structure and special characters
        var o = new JsonObject(); o.Add("s", "a\"b\\c\n\u0001光"); o.Add("n", 0.22f); o.Add("l", new List<object> { 1, 2.5f, true, null });
        var back = (JsonObject)LyricJsonReader.Parse(LyricJsonWriter.Write(o));
        T.Ok((string)back["s"] == "a\"b\\c\n\u0001光" && (double)back["n"] == 0.22, "writer/reader round trip");
        return T.Done();
    }
}
