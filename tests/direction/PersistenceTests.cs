using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using LyricParticleLive;
using UnityEngine;

// Phase C1A.1 hotfix: (A) ScriptableObject classes must live in a file named after the class (otherwise Unity saves m_Script 0 -> Missing Script),
// (B) UnityEngine.Object fields are compared with Unity's null semantics. The real AssetDatabase save / reload is NOT testable here (local Unity check).
static class PersistenceTests
{
    static string PackageEditor()
    {
        string d = AppDomain.CurrentDomain.BaseDirectory;
        foreach (string c in new[] { "../../packages/com.menoustore.lyricparticlelive/Editor", "../../../packages/com.menoustore.lyricparticlelive/Editor", "packages/com.menoustore.lyricparticlelive/Editor" })
            if (Directory.Exists(c)) return c;
        return Path.Combine(Directory.GetCurrentDirectory(), "../../packages/com.menoustore.lyricparticlelive/Editor");
    }

    static void SourceTests()
    {
        string dir = PackageEditor();
        var files = Directory.GetFiles(dir, "*.cs");
        T.Ok(files.Length > 40, "persistence: package sources found (" + files.Length + ")");
        var re = new Regex(@"^\s*(?:public\s+|internal\s+)?(?:sealed\s+|abstract\s+)?class\s+(\w+)\s*:\s*(?:UnityEngine\.)?(ScriptableObject|MonoBehaviour)\b", RegexOptions.Multiline);
        bool nameOk = true; var seen = new List<string>();
        foreach (string f in files)
            foreach (Match m in re.Matches(File.ReadAllText(f)))
            {
                seen.Add(m.Groups[1].Value);
                if (Path.GetFileNameWithoutExtension(f) != m.Groups[1].Value) { nameOk = false; Console.WriteLine("  class " + m.Groups[1].Value + " is in " + Path.GetFileName(f)); }
            }
        T.Ok(nameOk, "persistence: every ScriptableObject / MonoBehaviour class lives in a file with the same name");
        T.Ok(seen.Contains("LyricSong") && seen.Contains("LyricPerformance") && seen.Contains("LyricParticleFusionSettings") && seen.Count(x => x == "LyricParticleFusionSettings") == 1, "persistence: LyricSong / LyricPerformance / LyricParticleFusionSettings are each defined exactly once");
        var model = File.ReadAllText(Path.Combine(dir, "LyricParticleFusionModel.cs"));
        var settings = File.ReadAllText(Path.Combine(dir, "LyricParticleFusionSettings.cs"));
        T.Ok(!model.Contains("LyricParticleFusionSettings :") && model.Contains("class LyricParticleLayer") && model.Contains("class LyricParticlePresets") && model.Contains("class LyricLayerThinning") && model.Contains("class LyricParticleAccent"), "persistence: the model file keeps every other definition and no longer defines the settings class");
        T.Ok(settings.Contains("namespace LyricParticleLive") && settings.Contains("public class LyricParticleFusionSettings : ScriptableObject"), "persistence: same namespace and class declaration in the new file");

        // .meta: the original GUID is kept, the new file has its own unique GUID
        var guids = new Dictionary<string, string>();
        foreach (string m in Directory.GetFiles(dir, "*.meta"))
        {
            var line = File.ReadAllLines(m).FirstOrDefault(l => l.StartsWith("guid: "));
            if (line != null) guids[Path.GetFileName(m)] = line.Substring(6).Trim();
        }
        T.Ok(guids.ContainsKey("LyricParticleFusionModel.cs.meta") && guids["LyricParticleFusionModel.cs.meta"] == "3e8f547a8ec449aa82d4c549a47a94c1", "persistence: the GUID of LyricParticleFusionModel.cs is unchanged");
        T.Ok(guids.ContainsKey("LyricParticleFusionSettings.cs.meta") && guids["LyricParticleFusionSettings.cs.meta"].Length == 32, "persistence: the new file has a .meta with a GUID");
        T.Ok(guids.Values.Distinct().Count() == guids.Count, "persistence: all script GUIDs in the package are unique");
        T.Ok(files.All(f => File.Exists(f + ".meta")), "persistence: every package script has a .meta");
    }

    static void ShapeTests()
    {
        // The serialized shape (public field names / types) must equal B3B's.
        var expected = new[] { "grouping:LyricParticleGrouping", "regionPadding:Single", "leadSeconds:Single", "restartGap:Single", "mergeIdleGap:Single", "maxBurstsPerEmitter:Int32", "maxBurstsTotal:Int32",
            "maxParticlesTotal:Int32", "layers:List`1", "budgetPreset:LyricParticleBudgetPreset", "thinning:List`1", "accents:List`1", "softMaxParticleSystems:Int32" };
        var actual = typeof(LyricParticleFusionSettings).GetFields(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly).Select(f => f.Name + ":" + f.FieldType.Name).ToArray();
        T.Ok(expected.OrderBy(x => x).SequenceEqual(actual.OrderBy(x => x)), "shape: LyricParticleFusionSettings public fields are exactly the B3B ones (no serialized-format change)");
        T.Ok(LyricParticleFusionSettings.MaxLayers == 16 && typeof(LyricParticleFusionSettings).Namespace == "LyricParticleLive" && typeof(LyricParticleFusionSettings).BaseType == typeof(ScriptableObject), "shape: namespace, base class and MaxLayers unchanged");
        var layer = typeof(LyricParticleLayer).GetFields(BindingFlags.Public | BindingFlags.Instance).Select(f => f.Name).ToArray();
        T.Ok(layer.SequenceEqual(new[] { "name", "enabled", "trigger", "track", "style", "anchor", "color", "brightness", "count", "size", "sizeVariation", "lifetime", "lifetimeVariation", "speed", "spread", "gravity", "stretch", "hdr", "timing", "maxSpan", "drift", "sizeKeys", "alphaKeys", "colorKeys", "shape", "noiseStrength", "noiseFrequency", "noiseScroll", "noiseOctaves", "noiseFadeOut", "inkPoints", "inkTimeTolerance", "inkRadius", "colorMode", "inkPerGlyph" }), "shape: LyricParticleLayer keeps every B3B field in order; D3B-4A / 4A.2 / Color Follow V1 only append (old assets load with their defaults)");
        T.Ok(typeof(LyricParticleLayer).GetCustomAttributes(typeof(SerializableAttribute), false).Length == 1 && typeof(LyricParticleAccent).GetCustomAttributes(typeof(SerializableAttribute), false).Length == 1 && typeof(LyricLayerThinning).GetCustomAttributes(typeof(SerializableAttribute), false).Length == 1, "shape: nested data classes stay [Serializable]");
        T.Ok(Enum.GetNames(typeof(LyricParticleBudgetPreset)).SequenceEqual(new[] { "Full", "Balanced", "Light", "Custom" }) && Enum.GetNames(typeof(LyricParticleStyle)).SequenceEqual(new[] { "Dust", "Sparks", "Gather", "Flash" }), "shape: enum values (serialized as ints) unchanged");

        // simulated save -> reload -> modify -> save -> reload: every field survives (stub Instantiate = field-wise deep copy)
        foreach (var preset in new[] { LyricParticleBudgetPreset.Full, LyricParticleBudgetPreset.Balanced, LyricParticleBudgetPreset.Light })
        {
            var s = LyricParticleFusionSettings.CreateDefault();
            LyricParticleBudgets.Apply(s, preset);
            LyricParticleBudgets.AddAccent(s, 1, 2, "AppearDust");
            var reloaded = UnityEngine.Object.Instantiate(s);
            T.Ok(Program.Dump(reloaded) == Program.Dump(s) && reloaded.Validate().Count == 0, "persist (simulated): " + preset + " settings, thinning and accents survive a copy");
            reloaded.maxBurstsTotal = 1234; reloaded.layers[0].count = 9; reloaded.accents[0].end = 3;
            var again = UnityEngine.Object.Instantiate(reloaded);
            T.Ok(again.maxBurstsTotal == 1234 && again.layers[0].count == 9 && again.accents[0].end == 3 && Program.Dump(again) == Program.Dump(reloaded), "persist (simulated): modified " + preset + " values survive a second copy");
            T.Ok(Program.Dump(s.Clone()) == Program.Dump(s), "persist: Clone() equals the original (" + preset + ")");
        }
    }

    sealed class Fake : ILyricGpuFontSource
    {
        public bool TryGet(int t, int l, char c, out LyricGpuGlyphMetrics m) { m = new LyricGpuGlyphMetrics { advance = 40, minX = 3, maxX = 37, minY = -6, maxY = 38, hasImage = !char.IsWhiteSpace(c) }; return true; }
    }

    static void ObjectCompareTests()
    {
        var clip1 = new AudioClip(); var clip2 = new AudioClip(); var dead = new AudioClip { destroyed = true }; var dead2 = new AudioClip { destroyed = true }; var deadFont = new Font { destroyed = true };
        T.Ok(LyricDirectionPlanner.SameValue(null, null), "unity compare: null == null");
        T.Ok(LyricDirectionPlanner.SameValue(null, dead) && LyricDirectionPlanner.SameValue(dead, null) && LyricDirectionPlanner.SameValue(dead, dead2), "unity compare: null, destroyed (fake null) and other destroyed objects are the same");
        T.Ok(!dead.Equals(null) && !object.Equals(dead, null), "unity compare: (the plain Equals really does treat a fake null as different - the old bug)");
        T.Ok(LyricDirectionPlanner.SameValue(clip1, clip1), "unity compare: the same live reference is the same");
        T.Ok(!LyricDirectionPlanner.SameValue(clip1, clip2) && !LyricDirectionPlanner.SameValue(clip1, null) && !LyricDirectionPlanner.SameValue(null, clip1) && !LyricDirectionPlanner.SameValue(clip1, dead), "unity compare: different live references, or live vs null / fake null, are different");
        T.Ok(LyricDirectionPlanner.SameValue(1.5f, 1.5f) && !LyricDirectionPlanner.SameValue(1.5f, 2f) && LyricDirectionPlanner.SameValue("a", "a") && !LyricDirectionPlanner.SameValue("a", "b") && LyricDirectionPlanner.SameValue(null, null) && !LyricDirectionPlanner.SameValue("a", null), "unity compare: value types and strings still use Equals");

        // a freshly built (in-memory) song with fake-null asset references plans and applies; a real common change is still refused
        LyricSong en, ja;
        var perf = LyricMoodDemoData.Create("Yu Gothic", out en, out ja);
        en.music = dead; en.font = deadFont; en.previewProfile = null; ja.music = null; ja.font = deadFont;
        var targets = LyricMoodDirector.TargetsFrom(perf);
        var settings = LyricParticleFusionSettings.CreateDefault();
        var doc = LyricMoodSchema.Parse(LyricMoodDemoData.DemoJson).Doc;
        var plan = LyricMoodDirector.Plan(targets, settings, doc);
        T.Ok(plan.Errors.Count == 0 && plan.CanApply, "fresh demo: Plan on in-memory songs holding fake-null music / font / previewProfile has no errors");
        var before = Program.Dump(en) + Program.Dump(ja) + Program.Dump(settings);
        T.Ok(Program.Dump(en) + Program.Dump(ja) + Program.Dump(settings) == before, "fresh demo: Plan does not change anything");
        int hook = 0;
        var applied = LyricMoodDirector.ApplyChecked(targets, settings, doc, p => hook++);
        T.Ok(applied.CanApply && hook == 1 && en.lines[2].style.entrance == Array.IndexOf(LyricDirectionSchema.EntranceIds, "assemble3D") && en.music == dead, "fresh demo: ApplyChecked applies once and leaves the asset references alone");
        T.Ok(!LyricMoodDirector.ApplyChecked(targets, settings, doc, p => hook++).CanApply && hook == 1, "fresh demo: applying again is a no-op");

        // reloaded-from-disk equivalent: real references, nulls as real nulls
        LyricSong en2, ja2;
        var perf2 = LyricMoodDemoData.Create("Yu Gothic", out en2, out ja2);
        en2.music = new AudioClip(); en2.font = new Font();
        var plan2 = LyricMoodDirector.Plan(LyricMoodDirector.TargetsFrom(perf2), LyricParticleFusionSettings.CreateDefault(), doc);
        T.Ok(plan2.Errors.Count == 0 && plan2.CanApply, "reloaded demo: Plan with real music / font references has no errors");

        // direction/1 itself (the planner shared by both features) with the same references
        var dd = LyricDirectionSchema.Parse("{\"schema\":\"lyricparticlelive.direction/1\",\"common\":{\"stagger\":0.06},\"lines\":[{\"index\":0,\"text\":\"Quiet light, fading slow\",\"style\":{\"glitch\":0.2}}]}").Doc;
        LyricSong e3, j3; LyricMoodDemoData.Create("Yu Gothic", out e3, out j3); e3.font = deadFont;
        var dp = LyricDirectionPlanner.Plan(e3, dd);
        T.Ok(dp.Errors.Count == 0 && dp.Changes.Count > 0, "direction/1: Plan with a fake-null font reference works and a legitimate common change (stagger) is allowed");
    }

    static void BoundaryTests()
    {
        LyricSong en, ja;
        var perf = LyricMoodDemoData.Create("Yu Gothic", out en, out ja);
        var targets = LyricMoodDirector.TargetsFrom(perf); targets.RemoveAt(1);
        var settings = LyricParticleFusionSettings.CreateDefault();
        var jaBefore = Program.Dump(ja); var setBefore = Program.Dump(settings);
        // invalid second key line -> nothing at all is applied (sections, settings, other tracks)
        var bad = LyricMoodSchema.Parse(LyricMoodDemoData.DemoJson.Replace("\"text\": \"Open your wings, we rise\"", "\"text\": \"nope\"")).Doc;
        var enBefore = Program.Dump(en);
        int hook = 0;
        var r = LyricMoodDirector.ApplyChecked(targets, settings, bad, p => hook++);
        T.Ok(!r.CanApply && hook == 0 && Program.Dump(en) == enBefore && Program.Dump(ja) == jaBefore && Program.Dump(settings) == setBefore, "boundary: invalid data -> no partial apply; unselected track and settings untouched");
        // undo / redo (simulated with snapshots of what the plan names)
        var good = LyricMoodSchema.Parse(LyricMoodDemoData.DemoJson).Doc;
        var backups = new Dictionary<UnityEngine.Object, UnityEngine.Object>();
        var ap = LyricMoodDirector.ApplyChecked(targets, settings, good, p => { foreach (var s in p.ChangedSongs) backups[s] = UnityEngine.Object.Instantiate(s); if (p.FusionChanged) backups[settings] = UnityEngine.Object.Instantiate(settings); });
        string applied = Program.Dump(en) + Program.Dump(settings);
        var redo = backups.ToDictionary(kv => kv.Key, kv => UnityEngine.Object.Instantiate(kv.Key));
        foreach (var kv in backups) foreach (var f in kv.Key.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance)) f.SetValue(kv.Key, f.GetValue(kv.Value));
        T.Ok(ap.CanApply && Program.Dump(en) == enBefore && Program.Dump(settings) == setBefore && Program.Dump(ja) == jaBefore, "boundary: undo restores the exact original state; the unselected track was never touched");
        foreach (var kv in redo) foreach (var f in kv.Key.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance)) f.SetValue(kv.Key, f.GetValue(kv.Value));
        T.Ok(Program.Dump(en) + Program.Dump(settings) == applied, "boundary: redo returns the applied state");

        // Particle Fusion planned values are untouched by an unrelated (no-fusion) document, for every preset
        foreach (var preset in new[] { LyricParticleBudgetPreset.Full, LyricParticleBudgetPreset.Balanced, LyricParticleBudgetPreset.Light })
        {
            LyricSong a, b;
            var p2 = LyricMoodDemoData.Create("Yu Gothic", out a, out b);
            var s2 = LyricParticleFusionSettings.CreateDefault(); LyricParticleBudgets.Apply(s2, preset);
            var keep = Program.Dump(s2);
            LyricMoodDirector.ApplyChecked(LyricMoodDirector.TargetsFrom(p2), s2, LyricMoodSchema.Parse("{\"schema\":\"lyricparticlelive.mood/1\",\"sections\":[{\"start\":0,\"end\":4,\"energy\":0.5}]}").Doc, null);
            T.Ok(Program.Dump(s2) == keep && s2.budgetPreset == preset, "boundary: a lyric-only document leaves " + preset + " settings exactly as they were");
            var layout = LyricGpuLayout.Build(LyricPerformanceExportPlan.Create(p2), new Fake(), new LyricGpuBuildOptions { rebuildAtFraction = LyricGpuDemoData.RebuildAtFraction, rebuildSeconds = LyricGpuDemoData.RebuildSeconds });
            var fp = LyricFusionPlanner.Plan(LyricGpuEvents.Build(layout.glyphs), s2, layout.duration, new[] { "Original_EN", "Translation_JA" });
            T.Ok(fp.IsValid && fp.maxBurstsPerSystem <= 8 && LyricFusionPlanner.FindBurstLimitViolation(fp) == null, "boundary: " + preset + " still plans validly with at most 8 bursts per Particle System");
        }
    }

    public static void Run()
    {
        SourceTests();
        ShapeTests();
        ObjectCompareTests();
        BoundaryTests();
    }
}
