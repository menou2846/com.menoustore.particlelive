using System;
using System.Linq;
using LyricParticleLive;

// C# / JSON / provenance tests only. Unity EditorWindow, disk writes and VRChat are NOT simulated.
static class MotionKnowledgeTests
{
    static bool Rejects(string json)
    {
        try { LyricMotionKnowledge.Deserialize(json); return false; }
        catch (LyricJsonException) { return true; }
    }

    public static void Run()
    {
        var seed = LyricMotionKnowledgeSeeds.Create();
        T.Ok(seed.references.Count == 7 && seed.observations.Count == 8 && seed.recipes.Count == 15 && seed.feedback.Count == 0 && seed.capabilities.Count == 9,
            "library: 7 references, 8 observations, 9 capabilities, 15 recipes, no fabricated feedback");
        T.Ok(LyricMotionKnowledge.Validate(seed).Count == 0, "library: starter provenance, IDs, links and statuses valid");
        T.Ok(seed.references.All(x => x.status != "user_checked") &&
            seed.observations.All(x => x.status != "user_checked") &&
            seed.recipes.All(x => x.status != "user_checked"),
            "library: no MV/frame verification is fabricated");
        T.Ok(seed.references.Any(x => x.url == "https://www.youtube.com/watch?v=AA0KoNnG0E4") &&
            seed.references.Any(x => x.url.Length == 0), "library: given verified URL is preserved and unknown source URL stays blank");
        T.Ok(seed.capabilities.All(x => LyricMotionKnowledge.CapabilityStatuses.Contains(x.status)) &&
            seed.recipes.All(x => LyricMotionKnowledge.Ids(x.capabilityIds).Any()),
            "library: capability catalog is separate and every starter recipe links to it");
        T.Ok(seed.recipes.All(x => LyricMotionKnowledge.Families.Contains(x.family)),
            "library: seven planned visual categories are represented");
        T.Ok(seed.recipes.Select(x => x.family).Distinct().Count() == 7,
            "library: all seven visual categories have starter recipes");
        T.Ok(seed.recipes.Any(x => x.capability == "supported") &&
            seed.recipes.Any(x => x.capability == "partial") &&
            seed.recipes.Any(x => x.capability == "future"),
            "library: current/partial/future capabilities are separate");

        string json = LyricMotionKnowledge.Serialize(seed);
        var restored = LyricMotionKnowledge.Deserialize(json);
        T.Ok(LyricMotionKnowledge.Serialize(restored) == json, "library: byte-stable JSON roundtrip");
        T.Ok(restored.observations.Single(x => x.id == "obs-hinako-dust").start == "01:13",
            "library: timecoded observation survives roundtrip");
        T.Ok(restored.capabilities.Single(x => x.id == "cap-inkmesh").status == "partial" &&
            restored.recipes.Single(x => x.id == "recipe-runes-dust").capabilityIds.Contains("cap-inkmesh"),
            "library: capability mapping and links roundtrip");
        T.Ok(restored.recipes.Single(x => x.id == "recipe-runes-dust").observationIds == "obs-hinako-dust",
            "library: recipe-to-observation link survives roundtrip");
        T.Ok(!LyricShowSchema.Parse(json).Ok, "library: schema is refused by strict show/1 parser");
        T.Ok(Rejects("{\"schema\":\"lyricparticlelive.show/1\"}"), "library: show/1 rejected as library input");
        T.Ok(Rejects(json.Replace("\"references\": ", "\"unknown\": true,\"references\": ")),
            "library: unknown top-level keys rejected");
        T.Ok(Rejects(json.Replace("\"creator\": ", "\"injected\": true,\"creator\": ")),
            "library: unknown reference fields rejected");
        T.Ok(Rejects(json.Replace("\"schema\": ", "\"schema\": \"duplicate\",\"schema\": ")),
            "library: duplicate keys rejected");
        T.Ok(Rejects(json.Replace("\"status\": \"external_ai\"", "\"status\": 123")),
            "library: string fields have strict types");

        var copy = LyricMotionKnowledge.Deserialize(json);
        string original = copy.references[0].work;
        var extra = new MotionReference { id = "ref-personal", work = "自作の舞台", status = "user_checked" };
        copy.references.Add(extra);
        copy.observations.Add(new MotionObservation {
            id = "obs-personal", referenceId = "ref-personal", start = "01:01", end = "01:09",
            visible = "実機で観察したことのみ記録", status = "user_checked"
        });
        copy.recipes.Add(new MotionRecipe {
            id = "recipe-personal", title = "Personal Motion", family = "Custom",
            observationIds = "obs-personal", capability = "supported", status = "user_checked"
        });
        copy.feedback.Add(new MotionFeedback {
            id = "test-personal", recipeId = "recipe-personal", project = "EPHEMERA", status = "editor_checked",
            result = "Play確認"
        });
        T.Ok(LyricMotionKnowledge.Validate(copy).Count == 0, "library: custom reference/observation/recipe/feedback accepted");
        string ownJson = LyricMotionKnowledge.Serialize(copy);
        var ownBack = LyricMotionKnowledge.Deserialize(ownJson);
        T.Ok(ownBack.feedback.Count == 1 && ownBack.feedback[0].status == "editor_checked" &&
            ownBack.recipes.Last().status == "user_checked", "library: user verification and feedback roundtrip");
        ownBack.references[0].work = "編集した作品名";
        int added = LyricMotionKnowledge.MergeMissing(ownBack, seed);
        T.Ok(added == 0 && ownBack.references[0].work == "編集した作品名" &&
            ownBack.references.Last().work == "自作の舞台", "library: merging starter never overwrites user edits");
        var fresh = new MotionKnowledgeDocument();
        T.Ok(LyricMotionKnowledge.MergeMissing(fresh, seed) == 39,
            "library: additive import includes 7 + 8 + 9 + 15 starter items");
        T.Ok(LyricMotionKnowledge.Serialize(fresh) == json && fresh.references[0].work == original,
            "library: ordered merge preserves all starter fields");

        var bad = LyricMotionKnowledge.Deserialize(json);
        bad.observations[0].referenceId = "missing";
        T.Ok(LyricMotionKnowledge.Validate(bad).Any(x => x.Contains("参照作品")),
            "library: dangling source reference rejected");
        bad = LyricMotionKnowledge.Deserialize(json);
        bad.recipes[0].observationIds = "obs-nothing";
        T.Ok(LyricMotionKnowledge.Validate(bad).Any(x => x.Contains("観察ID")),
            "library: dangling observation reference rejected");
        bad = LyricMotionKnowledge.Deserialize(json);
        bad.recipes[0].capabilityIds = "cap-does-not-exist";
        T.Ok(LyricMotionKnowledge.Validate(bad).Any(x => x.Contains("Capability ID")),
            "library: dangling capability linkage rejected");
        bad = LyricMotionKnowledge.Deserialize(json);
        bad.capabilities[0].status = "fiction";
        T.Ok(LyricMotionKnowledge.Validate(bad).Any(x => x.Contains("実装対応状態")),
            "library: capability status restricted");
        bad = LyricMotionKnowledge.Deserialize(json);
        bad.feedback.Add(new MotionFeedback { id = "test-bad", recipeId = "wrong" });
        T.Ok(LyricMotionKnowledge.Validate(bad).Any(x => x.Contains("レシピID")),
            "library: dangling feedback reference rejected");
        bad = LyricMotionKnowledge.Deserialize(json);
        bad.references[0].url = "http://unsafe";
        T.Ok(LyricMotionKnowledge.Validate(bad).Any(x => x.Contains("https://")),
            "library: only https source URLs allowed");
        bad = LyricMotionKnowledge.Deserialize(json);
        bad.observations[0].start = "1:99";
        T.Ok(LyricMotionKnowledge.Validate(bad).Any(x => x.Contains("時刻")),
            "library: timecode format checked");
        bad = LyricMotionKnowledge.Deserialize(json);
        bad.recipes[0].capability = "invented";
        T.Ok(LyricMotionKnowledge.Validate(bad).Any(x => x.Contains("実装状態")),
            "library: unsupported capability labels rejected");
        bad = LyricMotionKnowledge.Deserialize(json);
        bad.recipes[0].id = bad.recipes[1].id;
        T.Ok(LyricMotionKnowledge.Validate(bad).Any(x => x.Contains("重複")),
            "library: duplicate recipe ID rejected");

        string empty = LyricMotionKnowledge.Serialize(new MotionKnowledgeDocument());
        string older = empty.Replace("  \"capabilities\": [],\n", "");
        T.Ok(LyricMotionKnowledge.Deserialize(older).capabilities.Count == 0,
            "library: original motion-library/1 without capability table remains importable");
        string guidance = LyricMotionKnowledge.ForAiDirector(seed.recipes[0], seed);
        T.Ok(guidance.Length <= LyricMotionKnowledge.MaxGuidance &&
            guidance.Contains("未検証情報") && guidance.Contains("show/1") &&
            guidance.Contains("Glitch Signal Cascade"),
            "library: prompt guidance is bounded and provenance-aware");
        T.Ok(!guidance.Contains("\"schema\"") &&
            !guidance.StartsWith("{") && guidance.Contains("ストロボ禁止"),
            "library: recipe guidance does not masquerade as executable show/1 JSON");
        var research = LyricMotionKnowledge.ResearchPrompt(seed.references.First(x => x.id == "ref-hinako"));
        T.Ok(research.Contains("AA0KoNnG0E4") && research.Contains("映像未確認") && research.Contains("観察"),
            "library: Gemini handoff retains URL and refuses to claim unseen frames");
        T.Ok(LyricMotionKnowledge.ResearchPrompt(seed.references.First(x => x.id == "ref-kanji")).Contains("URL: 未特定"),
            "library: missing reference URL is not invented");
        T.Ok(LyricMotionKnowledge.UniqueId(new[] { "recipe-001", "recipe-003" }, "recipe") == "recipe-002",
            "library: unique ID avoids collision");
    }
}
