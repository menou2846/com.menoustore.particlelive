using System;
using System.Collections.Generic;
using System.Linq;
using LyricParticleLive;
using UnityEngine;

// Phase 2C: 3D helix path and reverse stagger. Numeric checks use the same LyricMotion code that Evaluate/Build call.
static class MotionTests
{
    const string Head = "{\"schema\":\"lyricparticlelive.direction/1\"";
    static bool Near(float a, float b, float eps = 1e-4f) { return Math.Abs(a - b) <= eps; }
    static bool Near(Vector3 a, Vector3 b, float eps = 1e-4f) { return Near(a.x, b.x, eps) && Near(a.y, b.y, eps) && Near(a.z, b.z, eps); }
    static float Dot(Vector3 a, Vector3 b) { return a.x * b.x + a.y * b.y + a.z * b.z; }

    static DirectionPlan PlanOf(LyricSong song, string json)
    {
        var r = LyricDirectionSchema.Parse(json);
        if (!r.Ok) throw new Exception("test json invalid: " + string.Join(" | ", r.Errors.ToArray()));
        return LyricDirectionPlanner.Plan(song, r.Doc);
    }

    public static void Run()
    {
        // ---- helix math ----
        var move = new Vector3(0, 0, 1);
        T.Ok(Near(LyricMotion.Helix(move, .4f, 1, 2, 0), new Vector3(0, 0, 0)), "helix: zero displacement at progress 0");
        T.Ok(Near(LyricMotion.Helix(move, .4f, 1, 2, 1), move), "helix: whole turns end exactly at the move target");
        foreach (var m in new[] { new Vector3(0, 0, 1), new Vector3(1, 0, 0), new Vector3(0, 1, 0), new Vector3(.3f, -.8f, .5f), new Vector3(0, 0, 0) })
        {
            var axis = m.sqrMagnitude > 1e-8f ? m.normalized : new Vector3(0, 0, 1);
            foreach (float radius in new[] { .1f, .4f, 1.5f }) foreach (float strength in new[] { .5f, 1f, 2.5f }) foreach (float progress in new[] { .1f, .25f, .5f, .8f, 1f })
            {
                float turns = 1.5f;
                var d = LyricMotion.Helix(m, radius, strength, turns, progress);
                var orbit = new Vector3(d.x - m.x * progress, d.y - m.y * progress, d.z - m.z * progress);
                float theta = progress * turns * 2 * Mathf.PI;
                float expected = radius * strength * (float)Math.Sqrt(2 * (1 - Math.Cos(theta)));
                T.Ok(Near(Dot(orbit, axis), 0, 1e-3f), "helix: orbit is perpendicular to the axis " + m.x + "," + m.y + "," + m.z);
                T.Ok(Near(orbit.magnitude, expected, 1e-3f), "helix: orbit distance = r*strength*2*sin(theta/2)");
            }
        }
        T.Ok(Near(LyricMotion.Helix(new Vector3(0, 0, 1), 0, 1, 3, .37f), new Vector3(0, 0, .37f)), "helix: radius 0 is a straight move");
        T.Ok(Near(LyricMotion.Helix(new Vector3(0, 0, 1), .4f, 0, 3, .37f), new Vector3(0, 0, .37f)), "helix: strength 0 is a straight move");
        var s1 = LyricMotion.Helix(move, .4f, 1, 1, .3f); var s2 = LyricMotion.Helix(move, .4f, 2, 1, .3f);
        T.Ok(Near(s2.x, s1.x * 2) && Near(s2.y, s1.y * 2) && Near(s2.z, s1.z), "helix: strength scales only the orbit, not the travel");
        T.Ok(Near(LyricMotion.Helix(new Vector3(0, 0, 0), .4f, 1, 1, .25f).z, 0), "helix: no move direction orbits around Z (stays in the XY plane)");
        var tiny = LyricMotion.Helix(new Vector3(0, 1e-5f, 0), .4f, 1, 1, .25f);
        T.Ok(!float.IsNaN(tiny.x) && !float.IsNaN(tiny.y) && !float.IsNaN(tiny.z), "helix: tiny move vector gives finite output");

        // ---- stagger order ----
        for (int n = 1; n <= 12; n++)
        {
            var fwd = Enumerable.Range(0, n).Select(i => LyricMotion.StaggerSlot(i, n, 0)).ToArray();
            var rev = Enumerable.Range(0, n).Select(i => LyricMotion.StaggerSlot(i, n, 1)).ToArray();
            T.Ok(fwd.SequenceEqual(Enumerable.Range(0, n)), "forward slots are the original indices (n=" + n + ")");
            T.Ok(rev.OrderBy(x => x).SequenceEqual(Enumerable.Range(0, n)) && rev[0] == n - 1 && rev[n - 1] == 0, "reverse is a permutation of the same slots (n=" + n + ")");
        }
        // start times of a line: same set, never outside the original window, regardless of order
        float lineStart = 2f, lineEnd = 6f, enter = .35f, stagger = .3f; int count = 8;
        float gap = Mathf.Min(stagger, Mathf.Max(0, lineEnd - lineStart - enter) / Mathf.Max(1, count - 1));
        var fs = Enumerable.Range(0, count).Select(i => lineStart + LyricMotion.StaggerSlot(i, count, 0) * gap).ToArray();
        var rs = Enumerable.Range(0, count).Select(i => lineStart + LyricMotion.StaggerSlot(i, count, 1) * gap).ToArray();
        T.Ok(fs.OrderBy(x => x).SequenceEqual(rs.OrderBy(x => x)), "reverse keeps the same set of start times");
        T.Ok(rs.Min() >= lineStart && rs.Max() + enter <= lineEnd + 1e-4f, "reverse stays inside the line's display window");
        T.Ok(rs[count - 1] == lineStart && rs[0] > rs[1], "reverse: last character appears first");

        // ---- defaults / old data untouched ----
        var style = new CharacterStyle();
        T.Ok(style.pathStrength == 1f && style.path == 0, "new CharacterStyle: pathStrength=1, path unchanged");
        T.Ok(new LyricLine().staggerOrder == 0 && ScriptableObject.CreateInstance<LyricSong>().staggerOrder == 0, "staggerOrder defaults to 0 (original order)");
        T.Ok(LyricDirectionSchema.PathIds.Take(4).SequenceEqual(new[] { "line", "bezier", "circle", "spiral" }) && LyricDirectionSchema.PathIds[4] == "helix", "path IDs: existing order kept, helix appended");
        T.Ok(LyricDirectionSchema.EntranceIds.Take(14).SequenceEqual(new[] { "riseFromBelow","flowFromLeft","rotateIn","fadeIn","zoomFromDepth","dropFromAbove","flowFromRight","bounceIn","assemble3D","stretchVertical","stretchHorizontal","unwarp","rotate3D","neonOn" }), "entrance IDs unchanged");
        T.Ok(LyricDirectionSchema.ExitIds.SequenceEqual(new[] { "scatter","fadeOut","shrink","riseAway","fall","spinShrink","recedeDepth","flowRight","flowLeft","directional" }), "exit IDs unchanged");
        T.Ok(LyricMotion.PathHelix == LyricDirectionSchema.PathIds.ToList().IndexOf("helix"), "PathHelix constant matches the helix ID index");
        T.Ok(LyricMotion.StaggerOrderNames.Length == LyricDirectionSchema.StaggerOrderIds.Length, "stagger order names match IDs");

        // ---- JSON schema ----
        string ok = Head + ",\"common\":{\"staggerOrder\":\"reverse\"},\"lines\":[{\"index\":0,\"text\":\"光の向こうへ\",\"style\":{\"path\":\"helix\",\"radius\":0.3,\"turns\":2,\"pathStrength\":1.5,\"move\":[0,0,1],\"staggerOrder\":\"forward\"}}]}";
        T.Ok(LyricDirectionSchema.Parse(ok).Ok, "helix + staggerOrder JSON is valid");
        T.Ok(!LyricDirectionSchema.Parse(Head + ",\"lines\":[{\"index\":0,\"text\":\"a\",\"style\":{\"pathStrength\":6}}]}").Ok, "pathStrength above 5 rejected");
        T.Ok(!LyricDirectionSchema.Parse(Head + ",\"lines\":[{\"index\":0,\"text\":\"a\",\"style\":{\"pathStrength\":-1}}]}").Ok, "negative pathStrength rejected");
        T.Ok(!LyricDirectionSchema.Parse(Head + ",\"common\":{\"staggerOrder\":\"sideways\"}}").Ok, "unknown staggerOrder ID rejected");
        T.Ok(!LyricDirectionSchema.Parse(Head + ",\"common\":{\"staggerOrder\":1}}").Ok, "numeric staggerOrder rejected");
        T.Ok(LyricDirectionSchema.Parse(Head + ",\"lines\":[{\"index\":0,\"text\":\"a\",\"characters\":[{\"index\":0,\"char\":\"a\",\"style\":{\"staggerOrder\":\"reverse\"}}]}]}").Errors.Any(e => e.Contains("文字単位では")), "staggerOrder not allowed per character");
        T.Ok(LyricDirectionSchema.Parse(Head + ",\"common\":{\"pathStrength\":1}}").Errors.Any(e => e.Contains("共通設定では")), "pathStrength not allowed in common");
        T.Ok(LyricDirectionSchema.Parse(Head + ",\"lines\":[{\"index\":0,\"text\":\"a\",\"style\":{\"path\":\"helix\"}}]}").Doc.Lines[0].Ops[0].EnumIndex == 4, "helix maps to path index 4");

        // ---- planner: apply, inheritance, round trip ----
        var song = Program.MakeSong();
        var plan = PlanOf(song, ok);
        T.Ok(plan.Errors.Count == 0 && plan.CanApply, "helix doc plans: " + string.Join("|", plan.Errors.ToArray()));
        T.Ok(plan.Changes.Any(c => c.Field == "path" && c.After == "helix") && plan.Changes.Any(c => c.Field == "staggerOrder" && c.Scope == "共通" && c.After == "reverse"), "diff shows helix and common staggerOrder");
        string before = Program.Dump(song);
        LyricDirectionPlanner.ApplyChecked(song, plan.Doc, null);
        T.Ok(song.staggerOrder == 1 && song.lines[0].customStyle && song.lines[0].style.path == 4 && song.lines[0].style.pathStrength == 1.5f, "helix + common order applied");
        T.Ok(song.lines[0].staggerOrder == 0, "line explicitly set to forward keeps forward");
        T.Ok(song.lines[1].staggerOrder == 0 && !song.lines[1].customStyle, "non-custom line follows the common order via inheritance");

        // freezing a line must keep the current (reverse) order instead of silently resetting it
        var revSong = Program.MakeSong(); revSong.staggerOrder = 1;
        var keep = PlanOf(revSong, Head + ",\"lines\":[{\"index\":0,\"text\":\"光の向こうへ\",\"style\":{\"glitch\":0.2}}]}");
        LyricDirectionPlanner.ApplyChecked(revSong, keep.Doc, null);
        T.Ok(revSong.lines[0].customStyle && revSong.lines[0].staggerOrder == 1 && revSong.lines[0].stagger == revSong.stagger, "materialized line keeps the song's reverse order");

        // export -> import is lossless for the new fields
        var cust = Program.MakeSong(); cust.lines[2].staggerOrder = 1; cust.lines[2].style.path = 4; cust.lines[2].style.pathStrength = 2f;
        string json = LyricDirectionPlanner.Export(cust);
        T.Ok(json.Contains("\"staggerOrder\": \"reverse\"") && json.Contains("\"path\": \"helix\"") && json.Contains("\"pathStrength\": 2"), "export contains the new fields");
        var round = LyricDirectionSchema.Parse(json);
        T.Ok(round.Ok && LyricDirectionPlanner.Plan(cust, round.Doc).Changes.Count == 0, "export round trip has no changes with helix/reverse");

        // old documents (no new keys) behave exactly as before
        var old = Program.MakeSong(); string oldDump = Program.Dump(old);
        var legacy = PlanOf(old, Head + ",\"common\":{\"height\":0.3},\"lines\":[{\"index\":0,\"text\":\"光の向こうへ\",\"style\":{\"path\":\"spiral\",\"glitch\":0.4}}]}");
        T.Ok(legacy.Errors.Count == 0 && legacy.Changes.Count == 3 && Program.Dump(old) == oldDump, "legacy document plans as before");

        // timing guard follows the stagger order: valid forward, invalid reverse
        string guard = ",\"lines\":[{\"index\":0,\"text\":\"光の向こうへ\",\"style\":{\"endOffset\":-0.3STAG},\"characters\":[{\"index\":0,\"char\":\"光\",\"style\":{\"delay\":3.5}}]}]}";
        var fwdPlan = PlanOf(Program.MakeSong(), Head + guard.Replace("STAG", ""));
        var revPlan = PlanOf(Program.MakeSong(), Head + guard.Replace("STAG", ",\"staggerOrder\":\"reverse\""));
        T.Ok(fwdPlan.Errors.Count == 0, "guard: forward order is valid: " + string.Join("|", fwdPlan.Errors.ToArray()));
        T.Ok(revPlan.Errors.Count == 1 && revPlan.Errors[0].Contains("終了が開始以前"), "guard: same values are rejected in reverse order");

        // prompt describes the new features accurately
        var prompt = LyricDirectionPrompt.Build(Program.MakeSong(), new DirectionPromptRequest { Request = "らせん状に" }).Text;
        T.Ok(prompt.Contains("helix") && prompt.Contains("pathStrength") && prompt.Contains("staggerOrder") && prompt.Contains("forward") && prompt.Contains("reverse"), "prompt lists helix, pathStrength, staggerOrder and IDs");
        T.Ok(prompt.Contains("- staggerOrder : ID文字列: forward | reverse | fromCenter | fromEdges（common・行style）") && prompt.Contains("- pathStrength : 数値 0〜5（行style・文字style）"), "prompt field lines are exact");
        T.Ok(prompt.Contains("行の開始・終了時刻は変わりません"), "prompt states stagger keeps line timing");
        T.Ok(LyricDirectionSchema.Parse(PromptJson(prompt)).Ok, "prompt example still valid");
    }

    static string PromptJson(string prompt)
    {
        int h = prompt.IndexOf("## 出力形式の例", StringComparison.Ordinal);
        int a = prompt.IndexOf("json\n", h, StringComparison.Ordinal) + 5;
        int b = prompt.IndexOf("\n```\n", a, StringComparison.Ordinal);
        return prompt.Substring(a, b + 1 - a);
    }
}
