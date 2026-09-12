using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace LyricParticleLive
{
    public sealed class LyricVisual : IDisposable
    {
        public Mesh mesh;
        public Material material;
        public Texture2D atlas;
        public void Dispose()
        {
            if (mesh && !AssetDatabase.Contains(mesh)) Object.DestroyImmediate(mesh);
            if (material && !AssetDatabase.Contains(material)) Object.DestroyImmediate(material);
            if (atlas && !AssetDatabase.Contains(atlas)) Object.DestroyImmediate(atlas);
        }
    }

    public static class LyricBuilder
    {
        public const string Parameter = "LyricLive_Play";

        public static LyricVisual BuildVisual(LyricSong song)
        {
            song.Validate();
            var shader = Shader.Find("LyricParticleLive/Glyph Scatter PC");
            if (!shader) throw new InvalidOperationException("LyricTiles.shader が見つかりません。");
            string all = new string(song.lines.SelectMany(x => x.text).Distinct().ToArray());
            foreach (char c in all)
                if (!char.IsWhiteSpace(c) && (char.IsSurrogate(c) || !song.font.HasCharacter(c)))
                    throw new InvalidOperationException("フォントで表示できない文字があります: " + c + "（絵文字・異体字セレクタは初版では非対応）");
            const int pixels = 64;
            song.font.RequestCharactersInTexture(all, pixels, FontStyle.Normal);
            var glyphs = new Dictionary<char, CharacterInfo>();
            foreach (char c in all)
            {
                CharacterInfo info;
                if (!song.font.GetCharacterInfo(c, out info, pixels, FontStyle.Normal))
                    throw new InvalidOperationException("文字の生成に失敗しました: " + c + "。フォントを確認するか、歌詞を短くして再試行してください。");
                glyphs[c] = info;
            }
            var output = new LyricVisual();
            try
            {
                var source = song.font.material.mainTexture;
                var rt = RenderTexture.GetTemporary(source.width, source.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
                var previous = RenderTexture.active;
                try
                {
                    Graphics.Blit(source, rt);
                    RenderTexture.active = rt;
                    output.atlas = new Texture2D(source.width, source.height, TextureFormat.RGBA32, false, true) { name = "GlyphAtlas", wrapMode = TextureWrapMode.Clamp };
                    output.atlas.ReadPixels(new Rect(0, 0, source.width, source.height), 0, 0);
                    output.atlas.Apply();
                }
                finally { RenderTexture.active = previous; RenderTexture.ReleaseTemporary(rt); }

                var vertices = new List<Vector3>();
                var uv = new List<Vector2>();
                var timing = new List<Vector4>();
                var tiles = new List<Vector4>();
                var seeds = new List<Vector4>();
                var indices = new List<int>();
                var random = new System.Random(73021);
                int div = song.divisions;
                float scale = song.height / pixels;
                foreach (var line in song.lines)
                {
                    float width = line.text.Sum(c => glyphs[c].advance * scale) + (line.text.Length - 1) * song.spacing;
                    float x = -width / 2;
                    // Fit the per-character delay inside this line so every glyph can appear.
                    float gap = Mathf.Min(song.stagger, Mathf.Max(0, line.end - line.start - song.enter) / Mathf.Max(1, line.text.Length - 1));
                    for (int n = 0; n < line.text.Length; n++)
                    {
                        var g = glyphs[line.text[n]];
                        float left = x + g.minX * scale, right = x + g.maxX * scale;
                        float bottom = g.minY * scale, top = g.maxY * scale;
                        x += g.advance * scale + song.spacing;
                        if (char.IsWhiteSpace(line.text[n]) || g.glyphWidth == 0 || g.glyphHeight == 0) continue;
                        var t = new Vector4(line.start + n * gap, line.end, (left + right) / 2, (bottom + top) / 2);
                        for (int yi = 0; yi < div; yi++)
                        for (int xi = 0; xi < div; xi++)
                        {
                            float ax = (float)xi / div, bx = (float)(xi + 1) / div;
                            float ay = (float)yi / div, by = (float)(yi + 1) / div;
                            var tile = new Vector4(Mathf.Lerp(left, right, (ax + bx) / 2), Mathf.Lerp(bottom, top, (ay + by) / 2), 0, 0);
                            var seed = new Vector4((float)random.NextDouble()*2-1, (float)random.NextDouble()*2-1,
                                (float)random.NextDouble()*2-1, (float)n / Mathf.Max(1,line.text.Length));
                            int first = vertices.Count;
                            float[] xs = {ax,bx,bx,ax}, ys = {ay,ay,by,by};
                            for (int k = 0; k < 4; k++)
                            {
                                vertices.Add(new Vector3(Mathf.Lerp(left,right,xs[k]), Mathf.Lerp(bottom,top,ys[k]),0));
                                uv.Add(Vector2.Lerp(Vector2.Lerp(g.uvBottomLeft,g.uvBottomRight,xs[k]), Vector2.Lerp(g.uvTopLeft,g.uvTopRight,xs[k]),ys[k]));
                                timing.Add(t); tiles.Add(tile); seeds.Add(seed);
                            }
                            indices.AddRange(new[] { first, first+1, first+2, first, first+2, first+3 });
                        }
                    }
                }
                output.mesh = new Mesh { name = "LyricFragments", indexFormat = vertices.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
                output.mesh.SetVertices(vertices); output.mesh.SetUVs(0,uv); output.mesh.SetUVs(1,timing);
                output.mesh.SetUVs(2,tiles); output.mesh.SetUVs(3,seeds); output.mesh.SetTriangles(indices,0);
                output.mesh.RecalculateBounds();
                var bounds = output.mesh.bounds;
                bounds.Expand(2 * (song.scatterDistance * 1.5f + song.drift + song.height + .6f));
                output.mesh.bounds = bounds;
                output.material = new Material(shader) { name = "LyricMaterial" };
                output.material.mainTexture = output.atlas;
                output.material.SetColor("_Color", new Color(song.color.r * song.brightness, song.color.g * song.brightness, song.color.b * song.brightness, song.color.a));
                output.material.SetFloat("_SongTime", -1);
                output.material.SetFloat("_Enter", song.enter); output.material.SetFloat("_ScatterTime",song.scatterTime);
                output.material.SetFloat("_Distance",song.scatterDistance); output.material.SetFloat("_Drift",song.drift);
                output.material.SetFloat("_Mode",song.entrance);
                return output;
            }
            catch { output.Dispose(); throw; }
        }

        public static string Export(LyricSong song, AnimatorController existingFX)
        {
            // Validate/build before creating an output folder. Never overwrite earlier exports.
            using (var visual = BuildVisual(song))
            {
                if (existingFX)
                {
                    var conflict = existingFX.parameters.FirstOrDefault(p => p.name == Parameter);
                    if (conflict != null && conflict.type != AnimatorControllerParameterType.Bool)
                        throw new InvalidOperationException(Parameter + " が既存FXに別の型で存在します。");
                    if (existingFX.layers.Any(l => l.name == "Lyric Particle Live"))
                        throw new InvalidOperationException("このFXには既に歌詞レイヤーがあります。元のFXを選んで再生成してください。");
                }
                if (!AssetDatabase.IsValidFolder("Assets/LyricLiveGenerated")) AssetDatabase.CreateFolder("Assets", "LyricLiveGenerated");
                string folder = AssetDatabase.GenerateUniqueAssetPath("Assets/LyricLiveGenerated/Song");
                AssetDatabase.CreateFolder("Assets/LyricLiveGenerated", Path.GetFileName(folder));
                string rootName = "LyricLive_" + Guid.NewGuid().ToString("N").Substring(0, 8);
                string atlasPath = folder + "/GlyphAtlas.png";
                File.WriteAllBytes(atlasPath, visual.atlas.EncodeToPNG());
                AssetDatabase.ImportAsset(atlasPath);
                var importer = (TextureImporter)AssetImporter.GetAtPath(atlasPath);
                importer.sRGBTexture = false; importer.mipmapEnabled = false; importer.alphaSource = TextureImporterAlphaSource.FromInput;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.maxTextureSize = Mathf.Max(visual.atlas.width,visual.atlas.height);
                importer.wrapMode = TextureWrapMode.Clamp; importer.SaveAndReimport();
                visual.material.mainTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(atlasPath);
                AssetDatabase.CreateAsset(visual.mesh, folder + "/Lyrics.asset");
                AssetDatabase.CreateAsset(visual.material, folder + "/Lyrics.mat");
                var root = new GameObject(rootName);
                try
                {
                    var display = new GameObject("Visual"); display.transform.SetParent(root.transform,false);
                    display.transform.localPosition = song.position;
                    display.transform.localEulerAngles = song.rotation;
                    display.AddComponent<MeshFilter>().sharedMesh = visual.mesh;
                    var renderer = display.AddComponent<MeshRenderer>(); renderer.sharedMaterial = visual.material;
                    renderer.shadowCastingMode = ShadowCastingMode.Off; renderer.receiveShadows = false;
                    if (song.includeMusic && song.music)
                    {
                        var audioObject = new GameObject("Music"); audioObject.transform.SetParent(root.transform,false);
                        var audio = audioObject.AddComponent<AudioSource>(); audio.clip = song.music; audio.playOnAwake = true;
                        audio.loop = false; audio.spatialBlend = 1; audio.minDistance = 2; audio.maxDistance = 25; audio.volume = .7f;
                        audioObject.SetActive(false);
                    }
                    PrefabUtility.SaveAsPrefabAsset(root, folder + "/" + rootName + ".prefab");
                }
                finally { Object.DestroyImmediate(root); }
                var idle = new AnimationClip { name = "Lyric Idle" };
                var play = new AnimationClip { name = "Lyric Play", frameRate = 60 };
                var clockBinding = EditorCurveBinding.FloatCurve(rootName + "/Visual", typeof(MeshRenderer), "material._SongTime");
                AnimationUtility.SetEditorCurve(idle, clockBinding, AnimationCurve.Constant(0,1,-1));
                AnimationUtility.SetEditorCurve(play, clockBinding, AnimationCurve.Linear(0,0,song.Duration,song.Duration));
                if (song.includeMusic && song.music)
                {
                    var audioBinding = EditorCurveBinding.FloatCurve(rootName + "/Music", typeof(GameObject), "m_IsActive");
                    AnimationUtility.SetEditorCurve(idle,audioBinding,AnimationCurve.Constant(0,1,0));
                    AnimationUtility.SetEditorCurve(play,audioBinding,AnimationCurve.Constant(0,song.Duration,1));
                }
                AssetDatabase.CreateAsset(idle,folder + "/Idle.anim"); AssetDatabase.CreateAsset(play,folder + "/Play.anim");
                AnimatorController controller;
                string controllerPath = folder + "/AvatarFX.controller";
                if (existingFX)
                {
                    if (!AssetDatabase.CopyAsset(AssetDatabase.GetAssetPath(existingFX),controllerPath)) throw new IOException("既存FXのコピーに失敗しました。");
                    controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(controllerPath);
                }
                else controller = AnimatorController.CreateAnimatorControllerAtPath(controllerPath);
                if (!controller.parameters.Any(p => p.name == Parameter)) controller.AddParameter(Parameter,AnimatorControllerParameterType.Bool);
                controller.AddLayer("Lyric Particle Live");
                var layers = controller.layers;
                var layer = layers[layers.Length-1]; layer.defaultWeight = 1;
                // Match Write Defaults to the existing controller when it is consistently enabled.
                bool writeDefaults = existingFX && existingFX.layers.SelectMany(l => States(l.stateMachine)).Any() &&
                    existingFX.layers.SelectMany(l => States(l.stateMachine)).All(s => s.writeDefaultValues);
                var off = layer.stateMachine.AddState("Idle"); off.motion = idle; off.writeDefaultValues = writeDefaults;
                var on = layer.stateMachine.AddState("Playing"); on.motion = play; on.writeDefaultValues = writeDefaults;
                var finished = layer.stateMachine.AddState("Finished"); finished.motion = idle; finished.writeDefaultValues = writeDefaults;
                layer.stateMachine.defaultState = off;
                var start = off.AddTransition(on); start.hasExitTime = false; start.duration = 0;
                start.AddCondition(AnimatorConditionMode.If,0,Parameter);
                var stop = on.AddTransition(off); stop.hasExitTime = false; stop.duration = 0;
                stop.AddCondition(AnimatorConditionMode.IfNot,0,Parameter);
                var end = on.AddTransition(finished); end.hasExitTime = true; end.exitTime = 1; end.duration = 0;
                var reset = finished.AddTransition(off); reset.hasExitTime = false; reset.duration = 0;
                reset.AddCondition(AnimatorConditionMode.IfNot,0,Parameter);
                controller.layers = layers;
                EditorUtility.SetDirty(controller); AssetDatabase.SaveAssets();
                File.WriteAllText(folder + "/SETUP.txt",
                    "Lyric Particle Live — PC VRChat\n\n" +
                    "1. " + rootName + ".prefab をアバターのルート直下へ配置（名前を変えない）。\n" +
                    "2. Avatar Descriptor > Playable Layers > FX に AvatarFX.controller を設定。\n" +
                    "   既存FXがある場合は必ずツールの『既存FX』に指定して生成してください。元のFXは変更しません。\n" +
                    "3. Expression Parameters に Bool / " + Parameter + " / Default false / Saved OFF / Network Synced ON を追加。\n" +
                    "4. Expression Menu に Toggle を追加して同じパラメーターを指定。\n" +
                    "5. ONで最初から再生、OFFで停止。最後まで再生した後は一度OFFにしてからON。\n\n" +
                    "Visual の位置・回転を調整できます。初期配置はアバター前方0.8m、高さ1.6m。\n" +
                    "音源を含める設定の場合、子MusicのAudioSourceから再生します。\n" +
                    "PC専用。Quest/Android非対応。途中参加者との再生位置同期は初版では非対応です。\n" +
                    "再生成は別フォルダー。旧Prefabを外し、新しいPrefabとFXを一組で使用してください。\n" +
                    "Mesh vertices: " + visual.mesh.vertexCount + "\n");
                AssetDatabase.Refresh();
                Selection.activeObject = AssetDatabase.LoadAssetAtPath<GameObject>(folder + "/" + rootName + ".prefab");
                EditorGUIUtility.PingObject(Selection.activeObject);
                return folder;
            }
        }

        static IEnumerable<AnimatorState> States(AnimatorStateMachine machine)
        {
            foreach (var s in machine.states) yield return s.state;
            foreach (var sub in machine.stateMachines)
                foreach (var s in States(sub.stateMachine)) yield return s;
        }
    }
}
