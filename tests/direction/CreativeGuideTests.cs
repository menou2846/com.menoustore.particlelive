using System;
using System.IO;
using System.Linq;
using LyricParticleLive;
using UnityEngine;

// Creative Direction Guide V1: the guide is managed in the repository, reaches the generated prompt, and does not disturb the existing prompt content.
static class CreativeGuideTests
{
    const string GuidePath = "../../packages/com.menoustore.lyricparticlelive/Documentation~/CreativeDirectionGuide_V1_JA.md";

    public static void Run()
    {
        // the Markdown (the place to edit) and the C# text (what the prompt uses) are the same
        string md = File.ReadAllText(GuidePath);
        int a = md.IndexOf("<!-- PROMPT-BEGIN -->"), b = md.IndexOf("<!-- PROMPT-END -->");
        T.Ok(a >= 0 && b > a, "guide: the Markdown has the prompt markers");
        string excerpt = md.Substring(a + "<!-- PROMPT-BEGIN -->".Length, b - a - "<!-- PROMPT-BEGIN -->".Length).Trim().Replace("\r", "");
        T.Ok(excerpt == LyricCreativeGuide.PromptText.Trim(), "guide: Documentation~/CreativeDirectionGuide_V1_JA.md and LyricCreativeGuide.PromptText are identical");

        var rig = ShowTests.MakeRig();
        var res = LyricShowPrompt.Build(rig.Targets, new MoodPromptRequest { Wishes = "サビで派手に" });
        string p = res.Text ?? "";
        T.Ok(res.Ok && p.Contains("## " + LyricCreativeGuide.Title) && p.Contains(LyricCreativeGuide.PromptText), "guide: the prompt contains the guide");
        T.Ok(p.IndexOf(LyricCreativeGuide.Title) > p.IndexOf("## 現在の設定") && p.IndexOf(LyricCreativeGuide.Title) < p.IndexOf("## 書ける項目"), "guide: it sits between the current settings and the allowed fields");

        // the points of the guide that matter most
        foreach (string key in new[] { "意味の対応するペア", "上下2行", "10〜20度", "観客から見た", "固定的な左右交互配置は避け", "上側・中央", "縦書き", "1文字ずつ拡大", "存在すると仮定しない", "Hold", "stagger", "白飛び", "Magic Circle は標準デモでは原則使わず", "固定パターンではありません", "根拠のない BPM", "発明しない" })
            T.Ok(p.Contains(key), "guide: the prompt mentions '" + key + "'");
        T.Ok(p.Contains("同じサビの繰り返しでも構図や感情に変化"), "guide: repeated choruses should vary");

        // the guide stays a recommendation and invents no show/1 field
        T.Ok(!LyricCreativeGuide.PromptText.Contains("\"font\"") && !LyricShowFields.TypographyLine.Any(f => f.Name == "font") && !LyricShowFields.VisualLine.Any(f => f.Name == "font" || f.Name == "hold"), "guide: no font / hold field exists or is introduced");

        // nothing that was in the prompt before is gone
        var without = p.Replace(LyricCreativeGuide.PromptText, "").Replace("## " + LyricCreativeGuide.Title + "\n", "");
        T.Ok(without.Contains("Shine on us") && without.Contains("こんにちは世界") && without.Contains("\"track\": 1") && without.Contains(LyricShowSchema.SchemaId) && without.Contains("## 書ける項目") && without.Contains("## 出力ルール") && without.Contains("音源を聴いていません"), "guide: lyrics, tracks, schema, rules and the no-audio statement are all still there");
        var tables = new[] { LyricShowFields.TypographyLine, LyricShowFields.Stage, LyricShowFields.VisualLine, LyricShowFields.VisualChar, LyricShowFields.Layer, LyricShowFields.Spatial };
        T.Ok(tables.All(t => t.All(f => p.Contains(f.Name + " :"))), "guide: every schema field is still listed");
        var ex = ShowTests.Doc(LyricJsonWriter.Write(LyricShowPrompt.Example(rig.Targets, rig.Perf, new System.Collections.Generic.List<int> { 0 })));
        T.Ok(ex != null, "guide: the prompt's example is still a valid show/1 document");
        T.Ok(p.Length < 60000, "guide: the prompt stays reasonably short (" + p.Length + ")");

        // the guide text does not change how a valid show/1 is read
        var good = ShowTests.Valid(rig);
        T.Ok(LyricShowSchema.Parse(good).Ok && LyricShowPlanner.Plan(rig.Targets, ShowTests.Doc(good)).Errors.Count == 0, "guide: a valid show/1 is parsed and planned as before");
    }
}
