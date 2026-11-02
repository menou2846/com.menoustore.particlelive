using System;
using System.Collections.Generic;
using System.Linq;
using LyricParticleLive;
using UnityEngine;

// AI Director 「演出の希望」 V1: light loudness analysis and its use in the show prompt (recipes / flow / analysis).
static class WishesTests
{
    // Synthetic stereo song (only the right channel carries sound in the first part, to check multi-channel input):
    // 0-30 s quiet, 30-60 s rising, 60-90 s loud, 90-110 s suddenly quiet.
    static float[] Song(int rate, out int channels)
    {
        channels = 2;
        int frames = rate * 110;
        var data = new float[frames * channels];
        for (int i = 0; i < frames; i++)
        {
            float t = (float)i / rate;
            float amp = t < 30 ? .05f : t < 60 ? .05f + (t - 30) / 30f * .55f : t < 90 ? .6f : .08f;
            float v = amp * Mathf.Sin(i * .3f);
            data[i * 2] = t < 30 ? 0f : v;
            data[i * 2 + 1] = v;
        }
        return data;
    }

    public static void Run()
    {
        int ch; var samples = Song(2000, out ch);
        var a = LyricMusicAnalysis.FromSamples(samples, ch, 2000);
        T.Ok(Mathf.Abs(a.Duration - 110f) < .6f && a.Energy.Length == 220, "music: 0.5 s windows over the whole clip");
        T.Ok(a.Energy.All(e => e >= 0 && e <= 1) && a.Energy.Take(40).All(e => e > 0), "music: normalised 0..1, a sound on one channel is counted");
        T.Ok(a.Segments.Count >= 3 && a.Segments.Count <= LyricMusicAnalysis.MaxSegments, "music: a few sections, not one per window");
        T.Ok(a.Segments.First().Level == 0, "music: the quiet intro is the lowest level");
        var loud = a.Segments.FirstOrDefault(s => s.Start <= 75 && s.End >= 75);
        T.Ok(loud != null && loud.Level == 2, "music: the loud part is the highest level");
        T.Ok(a.Segments.Any(s => s.Start < 60 && s.End > 35 && (s.Trend > 0 || s.Level == 1)), "music: the build-up is reported as rising / middle");
        T.Ok(a.Changes.Any(c => c.Direction < 0 && Mathf.Abs(c.Time - 90) <= 2f), "music: the sudden drop at 90 s is a change candidate");
        var last = a.Segments.Last();
        T.Ok(last.Level == 0 && last.Jump < 0 && LyricMusicAnalysis.Describe(last).StartsWith("急に落ち着く"), "music: the outro reads as a sudden calm");
        T.Ok(!float.IsNaN(a.RmsDb) && a.PeakDb < 0 && a.PeakDb > -10, "music: whole-clip RMS / peak in dBFS");
        T.Ok(a.Segments.All(s => !LyricMusicAnalysis.Describe(s).Contains("サビ")), "music: never claims a chorus");

        // chunked feeding gives the same result as one call (the editor reads the clip in chunks)
        var acc = new LyricMusicAnalysis.Accumulator(ch, 2000);
        int chunk = 777;
        for (int f = 0; f < samples.Length / ch; f += chunk)
        {
            int n = Math.Min(chunk, samples.Length / ch - f);
            var part = new float[n * ch]; Array.Copy(samples, f * ch, part, 0, n * ch);
            acc.Add(part, n);
        }
        var b = acc.Finish("chunks");
        T.Ok(b.Energy.Length == a.Energy.Length && b.Energy.Zip(a.Energy, (x, y) => Math.Abs(x - y)).Max() < 1e-4f, "music: chunked reading matches");

        // silence and the envelope fallback
        var silent = LyricMusicAnalysis.FromSamples(new float[2000 * 10], 1, 2000);
        T.Ok(silent.Segments.Count == 0 && LyricMusicAnalysis.PromptSummary(silent).Contains("無音"), "music: silence is handled without sections");
        var env = new float[110 * 200];
        for (int i = 0; i < env.Length; i++) { float t = i / 200f; env[i] = t < 30 ? .05f : t < 90 ? .6f : .08f; }
        var en = LyricMusicAnalysis.FromEnvelope(env, 110f, "cache");
        T.Ok(en.Approximate && en.Segments.Count >= 2 && LyricMusicAnalysis.PromptSummary(en).Contains("近似"), "music: peak-envelope fallback is marked as an approximation");

        // prompt: the summary uses the performance timeline (music offset)
        a.Offset = 2f;
        string summary = LyricMusicAnalysis.PromptSummary(a);
        T.Ok(summary.Contains("0.0〜") == false && summary.Contains("2.0〜") && summary.Contains("サビや感情を示すものではありません"), "music: summary shifted by the music offset and labelled as acoustic only");

        // show prompt integration
        var rig = ShowTests.MakeRig();
        var plain = LyricShowPrompt.Build(rig.Targets, new MoodPromptRequest { Impression = "幻想的" });
        T.Ok(plain.Ok && plain.Text.Contains("## 曲全体の演出構成") && plain.Text.Contains("音量の大小だけで感情やサビを断定しないでください")
            && !plain.Text.Contains("## 楽曲の簡易解析") && !plain.Text.Contains("## 参考にしたい演出レシピ"), "prompt: works without recipes / analysis, with the whole-song guidance");
        var lib = LyricMotionKnowledgeSeeds.Create();
        var recipes = lib.recipes.Take(2).Select(r => LyricMotionKnowledge.ForAiDirector(r, lib)).ToList();
        var full = LyricShowPrompt.Build(rig.Targets, new MoodPromptRequest { Impression = "幻想的", Flow = "最初は静かにサビで激しく", Avoid = "点滅", Recipes = recipes, MusicSummary = summary });
        string p = full.Text ?? "";
        T.Ok(full.Ok && p.Contains("曲全体のイメージ: 幻想的") && p.Contains("曲の展開・メリハリ: 最初は静かにサビで激しく") && p.Contains("避けたい表現: 点滅"), "prompt: image / flow / avoid included");
        T.Ok(p.Contains("## 参考にしたい演出レシピ") && p.Contains(lib.recipes[0].title) && p.Contains("全行に適用せず"), "prompt: recipes as natural-language references");
        T.Ok(p.Contains("## 楽曲の簡易解析") && p.Contains(summary.Trim()) && p.Contains("簡易的な音量の時間変化"), "prompt: analysis included and named as such");
        T.Ok(p.IndexOf("## 曲全体の演出構成") < p.IndexOf("## 書ける項目") && p.Contains(LyricShowSchema.SchemaId), "prompt: strict output spec kept after the guidance");
        var many = LyricShowPrompt.Build(rig.Targets, new MoodPromptRequest { Recipes = Enumerable.Repeat("x", LyricShowPrompt.MaxRecipes + 2).ToList() });
        T.Ok(many.Ok && many.Warnings.Any(w => w.Contains("参考レシピ")), "prompt: recipe count capped with a warning");
        var tooLong = LyricShowPrompt.Build(rig.Targets, new MoodPromptRequest { Flow = new string('a', LyricShowPrompt.MaxField + 1) });
        T.Ok(!tooLong.Ok, "prompt: flow obeys the field limit");
    }
}
