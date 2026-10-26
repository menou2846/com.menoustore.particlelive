using System;
using System.Collections.Generic;
using System.Linq;
using LyricParticleLive;
using UnityEngine;

// Phase C1B: AI Director quality (contrast of music and lyric emotion, varied repeated choruses, reasons, determinism).
// Unity-independent parts only; Unity compile, GUI and rendering are NOT covered.
static class C1bTests
{
    const string Head = "{\"schema\":\"lyricparticlelive.mood/1\"";
    static bool Near(float a, float b, float tol = 1e-4f) { return Math.Abs(a - b) <= tol * Math.Max(1, Math.Max(Math.Abs(a), Math.Abs(b))); }

    sealed class Demo { public LyricPerformance performance; public LyricSong en, ja; public LyricParticleFusionSettings settings; public List<MoodTarget> targets; }

    static Demo Make()
    {
        var d = new Demo();
        d.performance = LyricMoodDemoData.CreateC1b("Yu Gothic", out d.en, out d.ja);
        d.settings = LyricParticleFusionSettings.CreateDefault();
        d.targets = LyricMoodDirector.TargetsFrom(d.performance);
        return d;
    }
    static MoodDoc Doc(string json) { var r = LyricMoodSchema.Parse(json); if (!r.Ok) throw new Exception(string.Join("|", r.Errors.ToArray())); return r.Doc; }
    static MoodPlan Plan(Demo d, string json) { return LyricMoodDirector.Plan(d.targets, d.settings, Doc(json)); }
    static string State(Demo d) { return Program.Dump(d.en) + "|" + Program.Dump(d.ja) + "|" + Program.Dump(d.settings); }
    static bool Rejects(string json, string contains) { var r = LyricMoodSchema.Parse(json); return !r.Ok && r.Errors.Any(e => e.Contains(contains)); }
    static string Sec(string body) { return Head + ",\"sections\":[{\"start\":0,\"end\":4,\"energy\":0.5," + body + "}]}"; }
    static int Entrance(string id) { return Array.IndexOf(LyricDirectionSchema.EntranceIds, id); }
    static string Reasons(MoodSectionRow r) { return string.Join("\n", r.Reasons.ToArray()); }

    static void SchemaTests()
    {
        T.Ok(LyricMoodSchema.Parse(LyricMoodDemoData.DemoJsonC1b).Ok, "c1b schema: the C1B demo is valid");
        T.Ok(LyricMoodSchema.Parse(LyricMoodDemoData.DemoJson).Ok, "c1b schema: the C1A demo (no new fields) is still valid");
        var d = Doc(Sec("\"musicMood\":\"bright\",\"lyricEmotion\":\"sad\",\"lyricIntensity\":0.4,\"group\":\"chorus-A\"")).Sections[0];
        T.Ok(d.MusicMood == "bright" && d.LyricEmotion == "sad" && d.HasLyricIntensity && Near(d.LyricIntensity, .4f) && d.Group == "chorus-A", "c1b schema: new section fields parsed");
        T.Ok(Rejects(Sec("\"musicMood\":\"loud\""), "未知のID") && Rejects(Sec("\"lyricEmotion\":\"bored\""), "未知のID") && Rejects(Sec("\"lyricEmotion\":3"), "文字列のID"), "c1b schema: unknown / numeric mood ids are refused");
        T.Ok(Rejects(Sec("\"lyricIntensity\":1.5"), "範囲外") && Rejects(Sec("\"lyricIntensity\":\"high\""), "数値"), "c1b schema: lyricIntensity must be a number in 0..1");
        T.Ok(Rejects(Sec("\"group\":\"" + new string('x', 41) + "\""), "文字以内") && Rejects(Sec("\"group\":1"), "文字列"), "c1b schema: group is a short string");
        T.Ok(Rejects(Sec("\"bpm\":120"), "未知"), "c1b schema: other unknown section keys are still refused");
    }

    static void ContrastTests()
    {
        var d = Make(); var before = State(d);
        var plan = Plan(d, LyricMoodDemoData.DemoJsonC1b);
        T.Ok(plan.Errors.Count == 0 && plan.CanApply && plan.Sections.Count == 5, "c1b demo: plans without errors (5 sections)");
        T.Ok(State(d) == before, "c1b demo: planning changes nothing");
        T.Ok(plan.Sections.Select(r => r.Motion).SequenceEqual(new[] { "hush", "hush", "bloom", "bloom", "afterglow" }), "c1b demo: quiet intro hush / sad verse hush / both choruses bloom / outro afterglow (motion from the lyric emotion)");

        // contrast: bright music x sad lyric
        var verse = plan.Sections[1];
        T.Ok(verse.Contrast != null && verse.Contrast.Contains("bright") && verse.Contrast.Contains("sad"), "contrast: bright music x sad lyric is detected");
        T.Ok(Near(verse.ProfileEnergy, .45f), "contrast: the text motion follows the lyric's strength (0.45), not the music energy (0.6)");
        T.Ok(verse.Accent && verse.Emphasize.SequenceEqual(new[] { LyricMoodResolver.DustStyle, LyricMoodResolver.FlashStyle }) && verse.AccentLayers.Count == 2, "contrast: the accent is limited to the soft Dust / Flash layers");
        T.Ok(!verse.Emphasize.Contains(1), "contrast: no Sparks in a sad verse");
        T.Ok(Reasons(verse).Contains("対比") && Reasons(verse).Contains("[AIの解釈→規則]") && Reasons(verse).Contains("動き: hush"), "contrast: the reasons name the contrast, the rule source and the motion");

        // calm music but a strong lyric: motion carries the emotion, particles are not added
        var d2 = Make();
        var p2 = Plan(d2, Head + ",\"sections\":[{\"start\":0,\"end\":8,\"energy\":0.35,\"kind\":\"verse\",\"lyricEmotion\":\"anxious\",\"lyricIntensity\":0.9}],\"fusion\":{\"budget\":\"light\"}}");
        T.Ok(p2.Sections[0].Contrast != null && p2.Sections[0].Motion == "tension" && Near(p2.Sections[0].ProfileEnergy, .9f) && !p2.Sections[0].Accent && p2.Sections[0].SuppressAccent, "contrast: a calm tune with a strong anxious lyric -> tension at the lyric's strength, no particle accent");
        T.Ok(!p2.FusionChanges.Any(c => c.Scope.Contains("アクセント")), "contrast: and no accent range is created");
        var p2b = Plan(Make(), Head + ",\"sections\":[{\"start\":0,\"end\":8,\"energy\":0.35,\"lyricEmotion\":\"anxious\",\"lyricIntensity\":0.9,\"particles\":{\"accent\":true}}],\"fusion\":{\"budget\":\"light\"}}");
        T.Ok(p2b.Sections[0].Accent, "contrast: an explicit accent:true from the AI is still honoured");

        // matching moods are not a contrast
        var p3 = Plan(Make(), Head + ",\"sections\":[{\"start\":8,\"end\":12,\"energy\":0.8,\"kind\":\"chorus\",\"musicMood\":\"bright\",\"lyricEmotion\":\"joyful\",\"lyricIntensity\":0.8}]}");
        T.Ok(p3.Sections[0].Contrast == null && p3.Sections[0].Motion == "bloom", "contrast: bright music with a joyful lyric is no contrast (bloom)");
        var p4 = Plan(Make(), Head + ",\"sections\":[{\"start\":8,\"end\":12,\"energy\":0.8,\"musicMood\":\"dark\",\"lyricEmotion\":\"hopeful\",\"lyricIntensity\":0.5}]}");
        T.Ok(p4.Sections[0].Contrast != null && p4.Sections[0].Motion == "float", "contrast: dark music x hopeful lyric is detected; a mid-strength hopeful lyric floats");
        var p5 = Plan(Make(), Head + ",\"sections\":[{\"start\":0,\"end\":4,\"energy\":0.5,\"musicMood\":\"neutral\",\"lyricEmotion\":\"neutral\"}]}");
        T.Ok(p5.Sections[0].Contrast == null && p5.Sections[0].Motion == "float" && p5.Sections[0].Reasons.Any(r => r.Contains("既定規則")), "contrast: neutral moods fall back to the C1A default rule");
        // an explicit motion beats the emotion rule
        var p6 = Plan(Make(), Head + ",\"sections\":[{\"start\":0,\"end\":4,\"energy\":0.5,\"motion\":\"tension\",\"lyricEmotion\":\"sad\"}]}");
        T.Ok(p6.Sections[0].Motion == "tension" && p6.Sections[0].MotionFromAi && p6.Sections[0].Reasons[0].Contains("[AI指定]"), "contrast: the AI's own motion is used as written");
        // emotion -> motion table
        T.Ok(LyricMoodResolver.MotionForEmotion("sad", .3f, null) == "hush" && LyricMoodResolver.MotionForEmotion("sad", .8f, null) == "float" && LyricMoodResolver.MotionForEmotion("sad", .3f, "outro") == "afterglow" && LyricMoodResolver.MotionForEmotion("angry", .5f, null) == "tension" && LyricMoodResolver.MotionForEmotion("neutral", .5f, null) == null, "contrast: emotion -> motion table");

        // legacy documents are unchanged: every C1A demo plan matches a plan with the new code path disabled by construction (no new fields)
        var legacy = Plan(Make(), Head + ",\"sections\":[{\"start\":0,\"end\":4,\"energy\":0.15,\"calm\":true},{\"start\":8,\"end\":12,\"energy\":0.9,\"kind\":\"chorus\"}]}");
        T.Ok(legacy.Sections[0].Motion == "hush" && legacy.Sections[1].Motion == "bloom" && legacy.Sections.All(r => r.Variation == 0 && r.Contrast == null) && Near(legacy.Sections[1].ProfileEnergy, .9f), "compat: documents without C1B fields resolve exactly like C1A");
    }

    static void RepeatTests()
    {
        var d = Make();
        var plan = Plan(d, LyricMoodDemoData.DemoJsonC1b);
        var c1 = plan.Sections[2]; var c2 = plan.Sections[3];
        T.Ok(c1.Variation == 0 && c2.Variation == 1, "repeat: the 2nd chorus gets variation level 1; the 1st is the reference");
        T.Ok(c2.ProfileEnergy > c1.ProfileEnergy && Near(c2.ProfileEnergy, c1.ProfileEnergy + LyricMoodResolver.VariationEnergy), "repeat: stronger on the 2nd chorus");
        T.Ok(c1.HasDepth && c2.HasDepth && c2.Depth > c1.Depth && Near(c2.Depth, c1.Depth + LyricMoodResolver.VariationDepth), "repeat: deeper toward the viewer on the 2nd chorus");
        T.Ok(c2.Color != null && c2.Color[1] > c1.Color[1] && c2.Color[2] > c1.Color[2] && Near(c2.Color[3], c1.Color[3]), "repeat: the 2nd chorus colour is lighter, alpha kept");
        T.Ok(c1.Emphasize.SequenceEqual(new[] { 1, 3 }) && c2.Emphasize.SequenceEqual(new[] { 1, 3, LyricMoodResolver.GatherStyle }), "repeat: the 2nd chorus adds Gather to the particle accent");
        T.Ok(Reasons(c2).Contains("[変化規則]") && Reasons(c2).Contains("歌詞 2/2 行が1回目と一致") && Reasons(c2).Contains("2回目"), "repeat: reasons cite the lyric evidence (lines matching) and say the variation is rule-based");
        T.Ok(Reasons(c1).Contains("1回目") && !Reasons(c1).Contains("[変化規則]"), "repeat: the reference chorus carries no variation");

        // what really gets written differs between the two choruses, on both tracks
        LyricMoodDirector.ApplyChecked(d.targets, d.settings, Doc(LyricMoodDemoData.DemoJsonC1b), null);
        foreach (var song in new[] { d.en, d.ja })
        {
            var a = song.lines[2].style; var b = song.lines[3].style;
            T.Ok(a.entrance == Entrance("assemble3D") && b.entrance == Entrance("assemble3D") && a.path == b.path, "repeat apply (" + song.name + "): both choruses keep the same bloom motion type");
            T.Ok(b.turns > a.turns && b.radius > a.radius && b.scatterDistance > a.scatterDistance && b.entryDistance > a.entryDistance, "repeat apply (" + song.name + "): the 2nd helix turns more, opens wider, scatters farther");
            T.Ok(b.brightness > a.brightness && b.offset.z > a.offset.z && b.color.g > a.color.g, "repeat apply (" + song.name + "): brighter, nearer, lighter colour");
        }
        T.Ok(d.settings.accents.Any(x => x.start == 8 && x.end == 12 && x.layer == "ScatterSparks") && d.settings.accents.Any(x => x.start == 12 && x.end == 16 && x.layer == "ScatterSparks"), "repeat apply: both choruses have their own accent range");
        T.Ok(d.settings.accents.Any(x => x.start == 12 && x.end == 16 && x.layer == "RebuildGather") && !d.settings.accents.Any(x => x.start == 8 && x.end == 12 && x.layer == "RebuildGather"), "repeat apply: only the 2nd chorus brings the Gather layer back");
        T.Ok(!d.settings.accents.Any(x => x.start < 4) && !d.settings.accents.Any(x => x.start >= 16), "repeat apply: no accent in the quiet intro or outro");
        T.Ok(d.en.lines[4].style.entrance == Entrance("fadeIn") && d.en.lines[4].style.brightness < d.en.lines[2].style.brightness, "repeat apply: the quiet outro stays soft (afterglow)");

        // the AI already differentiated -> no automatic variation
        var d2 = Make();
        var p2 = Plan(d2, LyricMoodDemoData.DemoJsonC1b.Replace("\"id\": \"chorus2\", \"start\": 12, \"end\": 16, \"kind\": \"chorus\", \"label\": \"サビ2回目\", \"energy\": 0.85", "\"id\": \"chorus2\", \"start\": 12, \"end\": 16, \"kind\": \"chorus\", \"label\": \"サビ2回目\", \"energy\": 0.95"));
        T.Ok(p2.Sections[3].Variation == 0 && Reasons(p2.Sections[3]).Contains("差を付けて指定済み"), "repeat: a section the AI already made different gets no automatic variation (and says why)");
        var p3 = Plan(Make(), LyricMoodDemoData.DemoJsonC1b.Replace("\"id\": \"chorus2\", \"start\": 12, \"end\": 16, \"kind\": \"chorus\", \"label\": \"サビ2回目\", \"energy\": 0.85", "\"id\": \"chorus2\", \"start\": 12, \"end\": 16, \"kind\": \"chorus\", \"label\": \"サビ2回目\", \"energy\": 0.85, \"motion\": \"float\""));
        T.Ok(p3.Sections[3].Variation == 0, "repeat: a different motion also counts as differentiated");

        // lyrics differ -> uncertain: capped at level 1 and the uncertainty is displayed
        var d4 = Make(); d4.en.lines[3].text = "Another song entirely"; d4.ja.lines[3].text = "全く別の歌詞";
        d4.en.lines[3].SyncCharacters(); d4.ja.lines[3].SyncCharacters();
        var p4 = Plan(d4, LyricMoodDemoData.DemoJsonC1b);
        T.Ok(p4.Sections[3].Variation == 1 && Reasons(p4.Sections[3]).Contains("不確実") && Reasons(p4.Sections[3]).Contains("断定できません"), "repeat: when the lyrics differ the repetition is uncertain: capped variation + an explanation");

        // three choruses -> levels 0, 1, 2 (capped at MaxVariation)
        var d5 = Make();
        string three = Head + ",\"sections\":[{\"start\":0,\"end\":4,\"energy\":0.8,\"kind\":\"chorus\"},{\"start\":4,\"end\":8,\"energy\":0.8,\"kind\":\"chorus\"},{\"start\":8,\"end\":12,\"energy\":0.8,\"kind\":\"chorus\"},{\"start\":12,\"end\":16,\"energy\":0.8,\"kind\":\"chorus\"},{\"start\":16,\"end\":20,\"energy\":0.8,\"kind\":\"chorus\"}]}";
        var p5 = Plan(d5, three);
        T.Ok(p5.Sections.All(r => r.Variation >= 0 && r.Variation <= LyricMoodMotion.MaxVariation) && p5.Sections.Select(r => r.Variation).SequenceEqual(new[] { 0, 1, 1, 1, 1 }) , "repeat: variation level is bounded (lyrics differ here, so it stays at 1)");
        // explicit group
        var p6 = Plan(Make(), Head + ",\"sections\":[{\"start\":8,\"end\":12,\"energy\":0.6,\"group\":\"hook\"},{\"start\":12,\"end\":16,\"energy\":0.6,\"group\":\"hook\"}]}");
        T.Ok(p6.Sections[0].Variation == 0 && p6.Sections[1].Variation == 1, "repeat: an explicit group id groups sections that are not tagged chorus");
        // a single chorus / calm repeats get nothing
        var p7 = Plan(Make(), Head + ",\"sections\":[{\"start\":8,\"end\":12,\"energy\":0.9,\"kind\":\"chorus\"}]}");
        T.Ok(p7.Sections[0].Variation == 0, "repeat: a single chorus is not varied");
        var p8 = Plan(Make(), Head + ",\"sections\":[{\"start\":8,\"end\":12,\"energy\":0.2,\"kind\":\"chorus\"},{\"start\":12,\"end\":16,\"energy\":0.2,\"kind\":\"chorus\"}]}");
        T.Ok(p8.Sections[1].Variation == 0 && Reasons(p8.Sections[1]).Contains("静かな区間"), "repeat: a calm repeat gets no automatic variation");
    }

    static void ReasonAndSafetyTests()
    {
        var d = Make();
        var plan = Plan(d, LyricMoodDemoData.DemoJsonC1b);
        T.Ok(plan.Sections.All(r => r.Reasons.Count >= 2 && r.Reasons.Any(x => x.StartsWith("動き:")) && r.Reasons.Any(x => x.StartsWith("粒子:"))), "reasons: every section explains its motion and its particle decision");
        T.Ok(plan.Sections.All(r => r.Reasons.All(x => x.Contains("[") && x.Contains("]") || x.StartsWith("変化:") || x.StartsWith("粒子:") || x.StartsWith("不確実:"))), "reasons: reasons carry their source (AI指定 / AIの解釈→規則 / 事実 / 変化規則) or are neutral statements");
        T.Ok(plan.Sections[0].Reasons.Any(x => x.StartsWith("奥行き:") && x.Contains("[AI指定]")) && plan.Sections[0].Reasons.Any(x => x.StartsWith("色:") && x.Contains("[AI指定]")), "reasons: depth and colour set by the AI are marked as such");
        T.Ok(plan.Sections[2].Reasons.Any(x => x.StartsWith("粒子: アクセント範囲 8")), "reasons: the accent reason names its range");
        T.Ok(plan.Limits.Count == 2 && plan.Limits[0].Contains("区間ごとには変えられません"), "limits: the preview states that per-section particle values are not supported");

        // determinism: the same input twice gives the same plan, reasons and diff
        Func<MoodPlan, string> Sig = p => {  return string.Join("\n", p.Sections.SelectMany(r => r.Reasons).Concat(p.FusionChanges.Select(c => c.Scope + c.Field + c.Before + c.After)).Concat(p.Targets.SelectMany(t => t.Plan.Changes.Select(c => c.Scope + c.Field + c.Before + c.After))).ToArray()); };
        var a = Sig(Plan(Make(), LyricMoodDemoData.DemoJsonC1b)); var b = Sig(Plan(Make(), LyricMoodDemoData.DemoJsonC1b));
        T.Ok(a == b && a.Length > 500, "determinism: the same input gives identical reasons, lyric diff and particle diff");

        // spatial first: no applicable id is screen-level, and suggestions never change anything
        T.Ok(plan.Unapplied.Count == 1 && plan.Unapplied[0].Status.Contains("適用されません"), "spatial: suggestions stay unapplied");
        var onlyScreen = Plan(Make(), Head + ",\"sections\":[{\"start\":0,\"end\":4,\"energy\":0.5,\"motion\":\"none\"}],\"suggestions\":[{\"effect\":\"blackout\"},{\"effect\":\"viewTakeover\"},{\"effect\":\"mask\"}]}");
        T.Ok(onlyScreen.TotalChanges == 0 && onlyScreen.Warnings.Any(w => w.Contains("特殊演出")), "spatial: screen-level suggestions change nothing and are warned about");

        // safety: unselected track, invalid input, no-op, undo
        var u = Make(); u.targets.RemoveAt(1);
        var jaBefore = Program.Dump(u.ja);
        LyricMoodDirector.ApplyChecked(u.targets, u.settings, Doc(LyricMoodDemoData.DemoJsonC1b), null);
        T.Ok(Program.Dump(u.ja) == jaBefore && u.en.lines[2].customStyle, "safety: an unselected track is not changed");
        var bad = Make(); var badState = State(bad); int hook = 0;
        var br = LyricMoodDirector.ApplyChecked(bad.targets, bad.settings, Doc(LyricMoodDemoData.DemoJsonC1b.Replace("\"start\": 16, \"end\": 20", "\"start\": 16, \"end\": 60")), p => hook++);
        T.Ok(!br.CanApply && hook == 0 && State(bad) == badState && br.Errors.Any(e => e.Contains("曲の長さ")), "safety: a section beyond the song is refused with nothing applied");
        T.Ok(Rejects(LyricMoodDemoData.DemoJsonC1b.Replace("\"lyricEmotion\": \"sad\"", "\"lyricEmotion\": \"cheerful\""), "未知のID"), "safety: an unknown emotion id in a full document is refused");
        var n = Make(); hook = 0;
        var first = LyricMoodDirector.ApplyChecked(n.targets, n.settings, Doc(LyricMoodDemoData.DemoJsonC1b), p => hook++);
        var again = LyricMoodDirector.ApplyChecked(n.targets, n.settings, Doc(LyricMoodDemoData.DemoJsonC1b), p => hook++);
        T.Ok(first.CanApply && hook == 1 && !again.CanApply && again.TotalChanges == 0 && again.Warnings.Any(w => w.Contains("変更なし")), "safety: applying twice is a no-op (variation is deterministic and idempotent)");
        var uu = Make(); var uuState = State(uu);
        var backups = new Dictionary<UnityEngine.Object, UnityEngine.Object>();
        LyricMoodDirector.ApplyChecked(uu.targets, uu.settings, Doc(LyricMoodDemoData.DemoJsonC1b), p => { foreach (var s in p.ChangedSongs) backups[s] = UnityEngine.Object.Instantiate(s); if (p.FusionChanged) backups[uu.settings] = UnityEngine.Object.Instantiate(uu.settings); });
        foreach (var kv in backups) foreach (var f in kv.Key.GetType().GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)) f.SetValue(kv.Key, f.GetValue(kv.Value));
        T.Ok(backups.Count == 3 && State(uu) == uuState, "safety: restoring what the plan names returns the original state (Undo)");

        // regressions of C1A.1: fake-null asset references, and the settings class file
        LyricSong fe, fj; var perf = LyricMoodDemoData.CreateC1b("Yu Gothic", out fe, out fj);
        var dead = new AudioClip { destroyed = true }; fe.music = dead; fe.font = new Font { destroyed = true };
        T.Ok(LyricMoodDirector.Plan(LyricMoodDirector.TargetsFrom(perf), LyricParticleFusionSettings.CreateDefault(), Doc(LyricMoodDemoData.DemoJsonC1b)).Errors.Count == 0, "regression C1A.1: fake-null music / font does not break the plan");
        T.Ok(System.IO.File.Exists("../../packages/com.menoustore.lyricparticlelive/Editor/LyricParticleFusionSettings.cs") && !System.IO.File.ReadAllText("../../packages/com.menoustore.lyricparticlelive/Editor/LyricParticleFusionModel.cs").Contains("class LyricParticleFusionSettings"), "regression C1A.1: the settings class stays in its own file (Missing Script fix)");
        T.Ok(System.IO.File.Exists("../../packages/com.menoustore.lyricparticlelive/Editor/LyricMoodResolver.cs.meta"), "c1b: the new script has a .meta");
    }

    static void PromptTests()
    {
        var d = Make();
        var r = LyricMoodPrompt.Build(d.targets, d.settings, new MoodPromptRequest { Impression = "明るい曲調だが歌詞は切ない" });
        T.Ok(r.Ok && LyricMoodSchema.MusicMoodIds.Concat(LyricMoodSchema.LyricEmotionIds).All(id => r.Text.Contains(id)), "prompt: lists every music mood and lyric emotion id");
        T.Ok(r.Text.Contains("lyricIntensity") && r.Text.Contains("対比") && r.Text.Contains("繰り返し") && r.Text.Contains("空間"), "prompt: asks for contrast, differing repeats and spatial emphasis");
        T.Ok(r.Text.Contains("曲調") && r.Text.Contains("推測"), "prompt: music mood / lyric emotion are described as guesses");
        int close = r.Text.LastIndexOf("```", StringComparison.Ordinal); int open = r.Text.LastIndexOf("```json", close - 1, StringComparison.Ordinal);
        T.Ok(LyricMoodSchema.Parse(r.Text.Substring(open + 7, close - open - 7)).Ok, "prompt: the example in the prompt is still a valid document");
    }

    // MOOD_DEBUG=1 prints the demo comparison table (used for the report).
    static void Dump()
    {
        var d = Make();
        var plan = Plan(d, LyricMoodDemoData.DemoJsonC1b);
        LyricMoodDirector.ApplyChecked(d.targets, d.settings, Doc(LyricMoodDemoData.DemoJsonC1b), null);
        for (int i = 0; i < plan.Sections.Count; i++)
        {
            var r = plan.Sections[i]; var st = d.en.lines[i].style;
            Console.WriteLine("S" + (i + 1) + " " + r.Section.Label + " motion=" + r.Motion + " e=" + r.ProfileEnergy.ToString("0.##") + " var=" + r.Variation + " depth=" + (r.HasDepth ? r.Depth.ToString("0.##") : "-")
                + " accent=" + (r.Accent ? string.Join("+", r.AccentLayers.ToArray()) : "no") + " | entrance=" + LyricDirectionSchema.EntranceIds[st.entrance] + " path=" + LyricDirectionSchema.PathIds[st.path] + " turns=" + st.turns + " radius=" + st.radius.ToString("0.###")
                + " scatter=" + st.scatterDistance.ToString("0.##") + " bright=" + st.brightness.ToString("0.##") + " offZ=" + st.offset.z.ToString("0.###") + " glitch=" + st.glitch);
        }
    }

    public static void Run()
    {
        if (Environment.GetEnvironmentVariable("MOOD_DEBUG") != null) Dump();
        SchemaTests();
        ContrastTests();
        RepeatTests();
        ReasonAndSafetyTests();
        PromptTests();
    }
}
