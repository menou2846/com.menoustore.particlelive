using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace LyricParticleLive
{
    public sealed class LyricParticleFusionResult
    {
        public LyricGpuExportResult gpu;
        public LyricFusionPlan plan;
        public LyricFusionReport calculated, measured;
        public string folder, prefabPath, clipPath, manifestPath, reportPath;
    }

    // Particle Fusion V1 (Phase B2), Unity half: creates the GPU lyric output with the existing LyricGpuExporter (unchanged), then bakes the
    // particle plan into THAT new folder: one ParticleSystem per activity window as a child of the output prefab, and one m_IsActive curve per
    // system in the output AnimationClip. No script, Timeline or TSV reader is added to the output: everything the avatar needs is serialized data.
    // The LyricPerformance / LyricSong assets and every existing output folder are only read. A failure removes the new folder again.
    public static class LyricParticleFusionExporter
    {
        static readonly string[] ParticleShaders = { "Legacy Shaders/Particles/Additive", "Mobile/Particles/Additive" };

        public static LyricParticleFusionResult Export(LyricPerformance performance, LyricParticleFusionSettings settings, LyricGpuBuildOptions gpuOptions, string baseFolder)
        {
            if (!settings) throw new InvalidOperationException("Particle Fusion設定が選択されていません。");
            var problems = settings.Validate();
            if (problems.Count > 0) throw new InvalidOperationException(string.Join("\n", problems.ToArray()));
            var exportPlan = LyricPerformanceExportPlan.Create(performance);
            if (!exportPlan.IsValid) throw new InvalidOperationException(string.Join("\n", exportPlan.errors.ToArray()));

            bool needsInk = settings.layers.Exists(l => l != null && l.enabled && l.count > 0 && l.shape == LyricParticleShape.InkMesh);
            bool needsColors = settings.layers.Exists(l => l != null && l.enabled && l.count > 0 && l.colorMode == LyricParticleColorMode.FollowLyric);   // the final glyph colours live in the layout
            if (needsInk || needsColors)
            {
                var o = gpuOptions ?? new LyricGpuBuildOptions();
                gpuOptions = new LyricGpuBuildOptions { divisions = o.divisions, grouping = o.grouping, rebuildAtFraction = o.rebuildAtFraction, rebuildSeconds = o.rebuildSeconds, typography = o.typography, visual = o.visual, keepInkAtlas = true };
            }
            LyricGpuExportResult gpu = LyricGpuExporter.Export(performance, baseFolder, gpuOptions);
            try
            {
                EditorUtility.DisplayProgressBar("Particle Fusionを焼き込み", "イベントを読み取っています", .2f);
                var errors = new List<string>();
                var events = LyricFusionTsv.Parse(File.ReadAllText(gpu.eventsPath), errors);
                if (errors.Count > 0) throw new InvalidOperationException(string.Join("\n", errors.ToArray()));
                var names = exportPlan.tracks.Select(t => t.objectName).ToList();
                Dictionary<string, Color> glyphColors = null;
                if (needsColors)
                {
                    if (gpu.layout == null) throw new InvalidOperationException("FollowLyricには文字色（GPU歌詞のレイアウト）が必要です。");
                    glyphColors = new Dictionary<string, Color>();
                    foreach (var g in gpu.layout.glyphs) glyphColors[g.planTrack + "|" + g.line + "|" + g.character] = g.color;   // the final colour: character > line > lyric colour
                }
                var plan = LyricFusionPlanner.Plan(events, settings, exportPlan.duration, names, glyphColors);
                if (!plan.IsValid) throw new InvalidOperationException(string.Join("\n", plan.errors.ToArray()));

                var result = new LyricParticleFusionResult { gpu = gpu, plan = plan, folder = gpu.folder, prefabPath = gpu.prefabPath, clipPath = gpu.clipPath };
                result.calculated = LyricFusionReport.From(plan, gpu.gpu);
                CheckBurstLimit(plan);
                int burstsSet = 0;
                if (plan.systemCount > 0)
                {
                    EditorUtility.DisplayProgressBar("Particle Fusionを焼き込み", "Particle Systemを作成しています", .5f);
                    var materials = CreateMaterials(gpu.folder, plan);
                    var inkMeshes = plan.inkSystems > 0 ? CreateInkMeshes(gpu, plan) : new Dictionary<string, Mesh>();
                    burstsSet = BakePrefab(gpu.prefabPath, plan, materials, inkMeshes);
                    BakeClip(gpu.clipPath, plan);
                }
                result.manifestPath = gpu.folder + "/ParticleFusionManifest.json";
                File.WriteAllText(result.manifestPath, JsonUtility.ToJson(LyricFusionManifest.From(plan), true));
                AssetDatabase.SaveAssets(); AssetDatabase.Refresh();

                result.measured = Measure(result);
                result.measured.burstsSet = burstsSet;
                if (result.measured.burstsReadBack != plan.burstsTotal)
                    throw new InvalidOperationException("Unityで読み戻したBurst数（" + result.measured.burstsReadBack + "）が計画（" + plan.burstsTotal + "）と一致しません。ParticleSystemのBurst上限に当たった可能性があります。出力を中止しました。");
                result.reportPath = gpu.folder + "/ParticleFusionReport.txt";
                File.WriteAllText(result.reportPath, ReportText(result, plan));
                AssetDatabase.Refresh();
                return result;
            }
            catch
            {
                AssetDatabase.DeleteAsset(gpu.folder);   // never leave a half-written export behind
                throw;
            }
            finally { EditorUtility.ClearProgressBar(); }
        }

        // Unity keeps only 8 bursts per ParticleSystem and drops the rest silently, so this is an error, never a warning or a trim.
        static void CheckBurstLimit(LyricFusionPlan plan)
        {
            string violation = LyricFusionPlanner.FindBurstLimitViolation(plan);
            if (violation != null) throw new InvalidOperationException(violation);
        }

        // One material per distinct window intensity (plan.particleMaterials): the shared legacy Additive material for hdr == 0 windows (B2/B3B output,
        // unchanged) and one HDR material per _HdrIntensity. If the HDR shader cannot be found (package damaged), HDR windows fall back to the legacy
        // material (clamped colour) and say so in the console, instead of failing the whole export.
        static Dictionary<string, Material> CreateMaterials(string folder, LyricFusionPlan plan)
        {
            var tex = CreateTexture(folder);
            var keys = new List<string>();
            foreach (var emitter in plan.emitters) foreach (var window in emitter.windows) if (!keys.Contains(window.MaterialKey)) keys.Add(window.MaterialKey);
            var hdrShader = Shader.Find(LyricParticleHdr.ShaderName);
            var materials = new Dictionary<string, Material>();
            foreach (var key in keys)
            {
                if (key == LyricParticleHdr.LegacyKey || !hdrShader) continue;
                var m = new Material(hdrShader) { name = "ParticleFusionHdr_" + key };
                m.SetFloat("_HdrIntensity", LyricParticleHdr.IntensityOfKey(key));
                AssetDatabase.CreateAsset(m, folder + "/ParticleFusionHdr_" + key + ".mat");
                materials[key] = m;
            }
            if (!hdrShader) Debug.LogWarning("HDR粒子シェーダー（" + LyricParticleHdr.ShaderName + "）が見つからないため、HDR粒子は従来のAdditiveで出力します。");
            if (keys.Exists(k => !materials.ContainsKey(k))) materials[LyricParticleHdr.LegacyKey] = CreateLegacyMaterial(folder, tex);
            return materials;
        }

        // D3B-4B: one Mesh asset per ink window. Vertices = the ink points of every glyph that has a burst in the window (relative to the window centre),
        // normals = the tile scatter directions, Triangles topology over the same vertices (Unity's Vertex emission ignores a Points-topology mesh and starts
        // every particle at vertex 0). The Mesh stays readable. A missing glyph is an error, not a silent gap.
        static Dictionary<string, Mesh> CreateInkMeshes(LyricGpuExportResult gpu, LyricFusionPlan plan)
        {
            if (gpu.layout == null || gpu.inkAtlas == null) throw new InvalidOperationException("Ink発生にはGPU文字のレイアウトとアトラスが必要です（keepInkAtlas）。");
            var glyphs = new Dictionary<string, LyricGpuGlyph>();
            foreach (var g in gpu.layout.glyphs) glyphs[LyricInkSampler.GlyphKey(g)] = g;
            string folder = gpu.folder + "/InkMeshes";
            AssetDatabase.CreateFolder(gpu.folder, "InkMeshes");
            var meshes = new Dictionary<string, Mesh>(); var errors = new List<string>();
            foreach (var emitter in plan.emitters)
            {
                if (emitter.layer.shape != LyricParticleShape.InkMesh) continue;
                foreach (var window in emitter.windows)
                {
                    var cloud = LyricInkSampler.BuildCloud(window, emitter.layer, glyphs, gpu.inkAtlas, errors);
                    if (errors.Count > 0) throw new InvalidOperationException(string.Join("\n", errors.ToArray()));
                    if (cloud.Count == 0) throw new InvalidOperationException("Particle System「" + window.systemName + "」のInk点が0個です（インクのない文字だけが対象になっています）。");
                    var mesh = new Mesh { name = window.systemName + "_Ink", indexFormat = cloud.Count > 65535 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16 };
                    mesh.vertices = cloud.positions; mesh.normals = cloud.normals;
                    mesh.SetIndices(LyricInkSampler.TriangleIndices(cloud.Count), MeshTopology.Triangles, 0);
                    mesh.UploadMeshData(false);
                    AssetDatabase.CreateAsset(mesh, folder + "/" + window.systemName + "_Ink.asset");
                    meshes[window.systemName] = mesh;
                }
            }
            return meshes;
        }

        static Texture2D CreateTexture(string folder)
        {
            var tex = new Texture2D(64, 64, TextureFormat.RGBA32, false, false) { name = "ParticleDot" };
            for (int y = 0; y < 64; y++)
                for (int x = 0; x < 64; x++)
                {
                    float dx = (x - 31.5f) / 32f, dy = (y - 31.5f) / 32f;
                    float a = Mathf.Clamp01(1 - Mathf.Sqrt(dx * dx + dy * dy));
                    a *= a;
                    tex.SetPixel(x, y, new Color(1, 1, 1, a));
                }
            tex.Apply();
            string texPath = folder + "/ParticleDot.png";
            File.WriteAllBytes(texPath, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(texPath);
            var importer = (TextureImporter)AssetImporter.GetAtPath(texPath);
            importer.mipmapEnabled = false; importer.alphaIsTransparency = true; importer.wrapMode = TextureWrapMode.Clamp;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
        }

        static Material CreateLegacyMaterial(string folder, Texture2D tex)
        {
            Shader shader = null;
            foreach (var name in ParticleShaders) { shader = Shader.Find(name); if (shader) break; }
            if (!shader) throw new InvalidOperationException("粒子用の加算シェーダーが見つかりません（" + string.Join(" / ", ParticleShaders) + "）。");
            var material = new Material(shader) { name = "ParticleFusion" };
            material.SetTexture("_MainTex", tex);
            if (material.HasProperty("_TintColor")) material.SetColor("_TintColor", new Color(.5f, .5f, .5f, .5f));   // legacy particle shaders double the tint
            AssetDatabase.CreateAsset(material, folder + "/ParticleFusion.mat");
            return material;
        }

        static int BakePrefab(string prefabPath, LyricFusionPlan plan, Dictionary<string, Material> materials, Dictionary<string, Mesh> inkMeshes)
        {
            int set = 0;
            var root = PrefabUtility.LoadPrefabContents(prefabPath);
            try
            {
                foreach (var emitter in plan.emitters)
                    foreach (var window in emitter.windows)
                        set += CreateSystem(root.transform, emitter.layer, window, materials, inkMeshes);
                bool success;
                var saved = PrefabUtility.SaveAsPrefabAsset(root, prefabPath, out success);
                if (!success || !saved) throw new IOException("Prefabを保存できませんでした：" + prefabPath);
                return set;
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        // One window = one ParticleSystem. Static: region (position + semi-axes as a unit sphere scaled by the Transform), burst list, look.
        // The system is saved INACTIVE; the output clip switches it on exactly at the window start (the system then counts from its own time 0).
        static int CreateSystem(Transform parent, LyricParticleLayer layer, LyricFusionWindow window, Dictionary<string, Material> materials, Dictionary<string, Mesh> inkMeshes)
        {
            var go = new GameObject(window.systemName);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = window.center;
            go.transform.localScale = LyricParticleHdr.WindowScale(window, layer);   // arrival windows are spheres: the inward velocity then points at the centre
            Material material = null;
            bool hdrPath = window.hdrIntensity > 0 && materials.TryGetValue(window.MaterialKey, out material);
            if (!hdrPath) material = materials[LyricParticleHdr.LegacyKey];
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.duration = Mathf.Max(.1f, window.Length + .1f);
            main.loop = false; main.playOnAwake = true; main.prewarm = false; main.startDelay = 0;
            main.startLifetime = new ParticleSystem.MinMaxCurve(layer.lifetime * (1 - layer.lifetimeVariation), layer.lifetime);
            main.startSpeed = LyricParticleHdr.StartSpeed(window, layer);   // Gather flies inward from the shell (arrival layers: exactly far enough to reach the centre)
            main.startSize = new ParticleSystem.MinMaxCurve(layer.size * (1 - layer.sizeVariation), layer.size);
            // Vertex colours are 8 bit (0..1). Legacy path: brightness only lifts colours below 1 (B2). HDR path: plain hue here, the HDR factor is the material's _HdrIntensity.
            main.startColor = new ParticleSystem.MinMaxGradient(window.followColor ? LyricParticleHdr.StartColor(layer, hdrPath, window.color) : LyricParticleHdr.StartColor(layer, hdrPath));
            main.gravityModifier = layer.gravity;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.scalingMode = ParticleSystemScalingMode.Shape;   // the Transform scale shapes the region, it must not scale the particle size
            main.maxParticles = window.peakParticles;

            var emission = ps.emission;
            emission.enabled = true; emission.rateOverTime = 0f;
            var bursts = new ParticleSystem.Burst[window.bursts.Count];
            for (int i = 0; i < bursts.Length; i++) bursts[i] = new ParticleSystem.Burst(window.bursts[i].time, (short)window.bursts[i].count);
            emission.SetBursts(bursts);
            if (emission.burstCount != bursts.Length)
                throw new InvalidOperationException("Particle System「" + window.systemName + "」に設定したBurstが " + emission.burstCount + " 個に打ち切られました（予定 " + bursts.Length + " 個）。");

            var shape = ps.shape;
            shape.enabled = true;
            if (layer.shape == LyricParticleShape.InkMesh)
            {
                // Vertex emission from the baked ink points; the direction is the vertex normal (the tile scatter direction). Gather: start inkRadius out along the
                // normal (normalOffset) and fly back against it, so the particle lands on the ink point at the end of its lifetime.
                shape.shapeType = ParticleSystemShapeType.Mesh; shape.meshShapeType = ParticleSystemMeshShapeType.Vertex;
                shape.mesh = inkMeshes[window.systemName]; shape.useMeshColors = false; shape.alignToDirection = false;
                shape.scale = Vector3.one; shape.sphericalDirectionAmount = 0f;
                shape.normalOffset = layer.style == LyricParticleStyle.Gather ? layer.inkRadius : 0f;
            }
            else if (layer.shape == LyricParticleShape.Box)
            {
                // A thin box over the glyph row (the Transform scale gives its half extents); the direction is blended to radial from the box centre.
                shape.shapeType = ParticleSystemShapeType.Box; shape.scale = new Vector3(2, 2, 2); shape.sphericalDirectionAmount = 1f;
            }
            else
            {
                shape.shapeType = ParticleSystemShapeType.Sphere; shape.radius = 1;
                shape.radiusThickness = layer.style == LyricParticleStyle.Gather ? 0f : 1f;   // Gather starts on the shell
            }

            if (layer.drift.sqrMagnitude > 0)
            {
                var drift = ps.velocityOverLifetime;
                drift.enabled = true; drift.space = ParticleSystemSimulationSpace.World;   // the layer's direction is in the output's space; World keeps it independent of the region scale
                drift.x = new ParticleSystem.MinMaxCurve(layer.drift.x); drift.y = new ParticleSystem.MinMaxCurve(layer.drift.y); drift.z = new ParticleSystem.MinMaxCurve(layer.drift.z);
            }

            // Colour / alpha / size over lifetime come from LyricParticleHdr.Resolve* (the layer's own keys, else the previous defaults including the
            // D3B-4A.1 arrival curves). The colour keys are RGB multipliers on the layer hue; the HDR factor stays in the material.
            var colors = ps.colorOverLifetime;
            colors.enabled = true;
            var colorKeys = LyricParticleHdr.ResolveColor(layer); var alphaKeys = LyricParticleHdr.ResolveAlpha(layer);
            var gradient = new Gradient();
            var gc = new GradientColorKey[colorKeys.Count]; for (int i = 0; i < gc.Length; i++) gc[i] = new GradientColorKey(colorKeys[i].color, colorKeys[i].time);
            var ga = new GradientAlphaKey[alphaKeys.Count]; for (int i = 0; i < ga.Length; i++) ga[i] = new GradientAlphaKey(alphaKeys[i].value, alphaKeys[i].time);
            gradient.SetKeys(gc, ga);
            colors.color = new ParticleSystem.MinMaxGradient(gradient);

            bool smooth;
            var sizeKeys = LyricParticleHdr.ResolveSize(layer, out smooth);
            if (sizeKeys != null)
            {
                var size = ps.sizeOverLifetime;
                size.enabled = true;
                size.size = new ParticleSystem.MinMaxCurve(1f, BuildCurve(sizeKeys, smooth));
            }

            if (layer.noiseStrength > 0)
            {
                var noise = ps.noise;
                noise.enabled = true; noise.separateAxes = false;
                noise.strength = new ParticleSystem.MinMaxCurve(layer.noiseStrength, BuildCurve(LyricParticleHdr.NoiseKeys(layer), false));   // falls to 0 at the end: a Gather still lands exactly
                noise.frequency = layer.noiseFrequency; noise.scrollSpeed = new ParticleSystem.MinMaxCurve(layer.noiseScroll);
                noise.octaveCount = layer.noiseOctaves; noise.quality = ParticleSystemNoiseQuality.Medium;
            }

            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = material;
            renderer.renderMode = layer.stretch ? ParticleSystemRenderMode.Stretch : ParticleSystemRenderMode.Billboard;
            if (layer.stretch) { renderer.lengthScale = 2f; renderer.velocityScale = .05f; }
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; renderer.receiveShadows = false;
            renderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off; renderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;

            go.SetActive(false);
            return bursts.Length;
        }

        // Keys -> AnimationCurve. smooth = flat tangents (the old Flash curve); otherwise exact piecewise linear (each key gets the slopes of its two segments).
        static AnimationCurve BuildCurve(List<LyricParticleKey> keys, bool smooth)
        {
            var frames = new Keyframe[keys.Count];
            for (int i = 0; i < frames.Length; i++)
            {
                float inSlope = 0, outSlope = 0;
                if (!smooth)
                {
                    if (i > 0 && keys[i].time > keys[i - 1].time) inSlope = (keys[i].value - keys[i - 1].value) / (keys[i].time - keys[i - 1].time);
                    if (i + 1 < frames.Length && keys[i + 1].time > keys[i].time) outSlope = (keys[i + 1].value - keys[i].value) / (keys[i + 1].time - keys[i].time);
                    if (i == 0) inSlope = outSlope; if (i == frames.Length - 1) outSlope = inSlope;
                }
                frames[i] = new Keyframe(keys[i].time, keys[i].value, inSlope, outSlope);
            }
            return new AnimationCurve(frames);
        }

        static void BakeClip(string clipPath, LyricFusionPlan plan)
        {
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(clipPath);
            if (!clip) throw new InvalidOperationException("出力クリップを読み込めません：" + clipPath);
            foreach (var emitter in plan.emitters)
                foreach (var window in emitter.windows)
                {
                    var curve = new AnimationCurve();
                    foreach (var k in LyricFusionPlanner.ActiveKeys(window)) curve.AddKey(new Keyframe(k.time, k.value));
                    for (int i = 0; i < curve.length; i++)
                    {
                        AnimationUtility.SetKeyLeftTangentMode(curve, i, AnimationUtility.TangentMode.Constant);
                        AnimationUtility.SetKeyRightTangentMode(curve, i, AnimationUtility.TangentMode.Constant);
                    }
                    AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(window.systemName, typeof(GameObject), "m_IsActive"), curve);
                }
            EditorUtility.SetDirty(clip);
        }

        // Reads the generated prefab / clip back (needs Unity). Renderer, Material and Binding numbers here are measured, not calculated.
        static LyricFusionReport Measure(LyricParticleFusionResult r)
        {
            var gpu = LyricGpuMeasure.FromFolder("Particle Fusion", r.folder, r.prefabPath, r.clipPath);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(r.prefabPath);
            var report = new LyricFusionReport { measured = true, gpuRenderers = gpu.renderers, animationBindings = gpu.animationBindings, animationKeyframes = gpu.animationKeyframes, assetFiles = gpu.assetFiles };
            if (prefab)
            {
                var systems = prefab.GetComponentsInChildren<ParticleSystem>(true);
                report.particleSystems = systems.Length;
                report.particleRenderers = prefab.GetComponentsInChildren<ParticleSystemRenderer>(true).Length;
                var renderers = prefab.GetComponentsInChildren<Renderer>(true);
                report.rendererTotal = renderers.Length;
                var materials = new HashSet<Material>();
                foreach (var renderer in renderers) foreach (var m in renderer.sharedMaterials) if (m) materials.Add(m);
                report.materials = materials.Count;
                report.burstsReadBack = 0;
                report.inkVertices = 0;
                foreach (var ps in systems)
                {
                    report.maxParticlesSetOnSystems += ps.main.maxParticles; report.burstsReadBack += ps.emission.burstCount;
                    var sm = ps.shape;
                    if (sm.enabled && sm.shapeType == ParticleSystemShapeType.Mesh && sm.mesh) { report.inkVertices += sm.mesh.vertexCount; report.inkMeshes++; report.inkSystems++; }
                }
            }
            report.emitterGroups = r.plan.emitters.Count; report.peakParticlesGlobal = r.plan.peakParticlesGlobal; report.bursts = r.plan.burstsTotal;
            report.maxBurstsPerSystem = r.plan.maxBurstsPerSystem; report.eventsMatched = r.plan.eventsMatched;
            report.eventsOmitted = r.plan.eventsOmitted; report.preset = r.plan.preset;
            report.missingEvents = report.burstsReadBack >= 0 ? r.plan.burstsTotal - report.burstsReadBack : r.plan.eventsMatched - r.plan.eventsOmitted - r.plan.burstsTotal;
            report.eventsTotal = r.plan.eventsTotal; report.eventsUsed = r.plan.eventsUsed;
            return report;
        }

        static string ReportText(LyricParticleFusionResult r, LyricFusionPlan plan)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("Particle Fusion V1 計測メモ（見た目・GPU/CPU負荷・VRChat実機は未測定）\n\n");
            sb.Append("[算出値]\n" + r.calculated.Format() + "\n[Unityで読み戻した値]\n" + r.measured.Format() + "\n");
            sb.Append("\n[イベントの内訳]\n" + plan.FormatBreakdown());
            sb.Append("最大同時粒子数は全窓のバーストと寿命から数えた見込みで、実際にGPU/CPUがどれだけ負荷を受けるかを示す値ではありません。\n");
            sb.Append("\nParticle System（活動窓）一覧\n");
            foreach (var e in plan.emitters)
                foreach (var w in e.windows)
                    sb.Append(w.systemName + "\t" + w.start.ToString("0.00") + "-" + w.end.ToString("0.00") + "s\tbursts " + w.bursts.Count + "\tmaxParticles " + w.peakParticles + "\n");
            foreach (var warning in plan.warnings) sb.Append("\n注意: " + warning);
            return sb.ToString();
        }
    }
}
