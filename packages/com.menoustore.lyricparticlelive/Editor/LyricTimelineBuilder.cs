using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace LyricParticleLive
{
    public sealed class LyricGlyph
    {
        public GameObject gameObject;
        public Mesh mesh;
        public Material material;
        public CharacterStyle style;
        public Vector3 restPosition;
        public float start, end;
        public int lineIndex, characterIndex;
    }

    public struct GlyphPose
    {
        public Vector3 position, euler, scale;
        public float opacity, scatter;
        public float glitch,warp,phase,glow;
    }

    public sealed class LyricRig : IDisposable
    {
        public GameObject root;
        public Texture2D atlas;
        public readonly List<LyricGlyph> glyphs = new List<LyricGlyph>();
        public Bounds bounds = new Bounds(Vector3.zero,Vector3.one);
        public void Dispose()
        {
            if(root)Object.DestroyImmediate(root);
            foreach(var glyph in glyphs)
            {
                if(glyph.mesh && !AssetDatabase.Contains(glyph.mesh))Object.DestroyImmediate(glyph.mesh);
                if(glyph.material && !AssetDatabase.Contains(glyph.material))Object.DestroyImmediate(glyph.material);
            }
            if(atlas && !AssetDatabase.Contains(atlas))Object.DestroyImmediate(atlas);
        }
        public void Apply(float time)
        {
            foreach(var glyph in glyphs)
            {
                var pose=LyricTimelineBuilder.Evaluate(glyph,time);
                glyph.gameObject.transform.localPosition=pose.position;
                glyph.gameObject.transform.localEulerAngles=pose.euler;
                glyph.gameObject.transform.localScale=pose.scale;
                LyricTimelineBuilder.ApplyMaterial(glyph,pose);
            }
        }
    }

    public static class LyricTimelineBuilder
    {
        public static string[] InstalledFonts() { return Font.GetOSInstalledFontNames().Distinct().OrderBy(x=>x,StringComparer.CurrentCultureIgnoreCase).ToArray(); }

        public static LyricRig Build(LyricSong song)
        {
            song.Validate();
            var rig=new LyricRig();
            try
            {
                var shader=Shader.Find("LyricParticleLive/Character Scatter");
                if(!shader)throw new InvalidOperationException("CharacterScatter.shaderが見つかりません。");
                var fonts=LyricFontAtlas.Build(song);
                rig.atlas=fonts.texture;
                rig.root=new GameObject("Lyrics") { hideFlags=HideFlags.HideAndDontSave };
                var visual=new GameObject("Visual");visual.transform.SetParent(rig.root.transform,false);
                visual.transform.localPosition=song.position;visual.transform.localEulerAngles=song.rotation;
                for(int li=0;li<song.lines.Count;li++)
                {
                    var line=song.lines[li];line.SyncCharacters();var info=fonts.lines[li].characters;var region=fonts.lines[li].region;
                    float spacing=line.customStyle?line.spacing:song.spacing,stagger=line.customStyle?line.stagger:song.stagger;
                    var lineGO=new GameObject("Line_"+li.ToString("D3"));lineGO.transform.SetParent(visual.transform,false);
                    float width=0;
                    for(int ci=0;ci<line.text.Length;ci++)
                    {
                        var s=Style(song,line,ci);ValidateStyle(s);
                        width+=info[line.text[ci]].advance/64f*s.height*s.proportions.x;
                        if(ci+1<line.text.Length)width+=spacing;
                    }
                    float x=-width/2;
                    int staggerOrder=line.customStyle?line.staggerOrder:song.staggerOrder;
                    float gap=Mathf.Min(stagger,Mathf.Max(0,line.end-line.start-song.LineStyle(line).enter)/Mathf.Max(1,line.text.Length-1));
                    for(int ci=0;ci<line.text.Length;ci++)
                    {
                        char c=line.text[ci];var g=info[c];var s=Style(song,line,ci);
                        float centerX=(g.minX+g.maxX)/128f, centerY=(g.minY+g.maxY)/128f;
                        var rest=new Vector3(x+centerX*s.height*s.proportions.x,centerY*s.height*s.proportions.y,0)+s.offset;
                        if(song.layout!=0)
                        {
                            float fraction=(float)ci/Mathf.Max(1,line.text.Length-1);
                            float angle=song.layout==2?Mathf.Lerp(-70,70,fraction)*Mathf.Deg2Rad:(float)ci/Mathf.Max(1,line.text.Length)*Mathf.PI*2;
                            Vector3 arranged=song.layout==2?new Vector3(Mathf.Sin(angle),Mathf.Cos(angle)-1,0):new Vector3(Mathf.Sin(angle),Mathf.Cos(angle),0);
                            arranged*=song.layoutRadius;if(song.layout==3)arranged.z=(fraction-.5f)*song.layoutRadius*2;
                            rest=Quaternion.Euler(song.layoutRotation)*arranged+s.offset;
                        }
                        x+=g.advance/64f*s.height*s.proportions.x+spacing;
                        if(char.IsWhiteSpace(c) || g.glyphWidth==0 || g.glyphHeight==0)continue;
                        float start=line.start+LyricMotion.StaggerSlot(ci,line.text.Length,staggerOrder)*gap+s.delay, end=line.end+s.endOffset;
                        if(start<0 || end<=start)throw new InvalidOperationException((li+1)+"行目「"+c+"」の終了は開始より後、開始は0以上にしてください。");
                        var glyph=new LyricGlyph { style=s,restPosition=rest,start=start,end=end,lineIndex=li,characterIndex=ci };
                        rig.glyphs.Add(glyph);
                        glyph.gameObject=new GameObject("Char_"+ci.ToString("D3")+"_"+((int)c).ToString("X4"));
                        glyph.gameObject.transform.SetParent(lineGO.transform,false);
                        glyph.mesh=MakeMesh(g,song.divisions,li*10007+ci,s.scatterDistance/s.height);
                        glyph.mesh.uv=glyph.mesh.uv.Select(u=>new Vector2(region.x+u.x*region.width,region.y+u.y*region.height)).ToArray();
                        glyph.gameObject.AddComponent<MeshFilter>().sharedMesh=glyph.mesh;
                        glyph.material=new Material(shader) { name=glyph.gameObject.name };
                        glyph.material.mainTexture=rig.atlas;
                        glyph.material.SetColor("_Color",new Color(s.color.r*s.brightness,s.color.g*s.brightness,s.color.b*s.brightness,s.color.a));
                        glyph.material.SetFloat("_Distance",s.scatterDistance/s.height);
                        glyph.material.SetFloat("_Background",s.background?1:0);glyph.material.SetColor("_BackColor",s.backgroundColor);
                        var glyphUV=glyph.mesh.uv;
                        glyph.material.SetVector("_UVBounds",new Vector4(glyphUV.Min(u=>u.x),glyphUV.Min(u=>u.y),glyphUV.Max(u=>u.x),glyphUV.Max(u=>u.y)));
                        var renderer=glyph.gameObject.AddComponent<MeshRenderer>();renderer.sharedMaterial=glyph.material;
                        renderer.shadowCastingMode=ShadowCastingMode.Off;renderer.receiveShadows=false;
                        rig.bounds.Encapsulate(rest+s.move+Vector3.one*(s.scatterDistance+s.height));
                        rig.bounds.Encapsulate(rest+s.move-Vector3.one*(s.scatterDistance+s.height));
                        rig.bounds.Encapsulate(rest+Vector3.one*s.height);rig.bounds.Encapsulate(rest-Vector3.one*s.height);
                        float reach=Mathf.Max(s.path>=2?s.radius*2*Mathf.Max(1,s.pathStrength):0,s.path==1?Mathf.Max(s.curveA.magnitude,s.curveB.magnitude):0,s.entrance==8?s.entryDistance:0)+s.jitter;
                        if(reach>0){rig.bounds.Encapsulate(rest+Vector3.one*reach);rig.bounds.Encapsulate(rest-Vector3.one*reach);}
                    }
                }
                if(rig.glyphs.Count==0)throw new InvalidOperationException("表示できる文字がありません。");
                rig.Apply(-1);return rig;
            }
            catch { rig.Dispose();throw; }

        }

        static CharacterStyle Style(LyricSong song,LyricLine line,int i)
        { return line.characters[i].custom ? line.characters[i].style.Copy() : song.LineStyle(line); }
        static bool Finite(float f) { return !float.IsNaN(f)&&!float.IsInfinity(f); }
        static void ValidateStyle(CharacterStyle s)
        {
            float[] values={s.height,s.proportions.x,s.proportions.y,s.offset.x,s.offset.y,s.offset.z,s.rotation.x,s.rotation.y,s.rotation.z,
                s.exitDirection.x,s.exitDirection.y,s.exitDirection.z,s.move.x,s.move.y,s.move.z,s.delay,s.endOffset,s.enter,s.scatterTime,s.scatterDistance,s.drift,s.brightness,
                s.curveA.x,s.curveA.y,s.curveA.z,s.curveB.x,s.curveB.y,s.curveB.z,s.pathRotation.x,s.pathRotation.y,s.pathRotation.z,s.radius,s.turns,s.entryDistance,s.jitter,s.frequency,s.glitch,s.warp};
            if(values.Any(v=>!Finite(v)) || s.height<.001f || s.proportions.x<=0 || s.proportions.y<=0 || s.enter<=0 || s.scatterTime<=0 || s.scatterDistance<0)
                throw new InvalidOperationException("文字サイズは1mm以上、縦横倍率・時間は正の数、散る距離は0以上にしてください。");
        }
        static Texture2D CopyAtlas(Texture source)
        {
            var rt=RenderTexture.GetTemporary(source.width,source.height,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear);
            var previous=RenderTexture.active;
            try
            {
                Graphics.Blit(source,rt);RenderTexture.active=rt;
                var tex=new Texture2D(source.width,source.height,TextureFormat.RGBA32,false,true) { name="GlyphAtlas",wrapMode=TextureWrapMode.Clamp };
                tex.ReadPixels(new Rect(0,0,source.width,source.height),0,0);tex.Apply();return tex;
            }
            finally { RenderTexture.active=previous;RenderTexture.ReleaseTemporary(rt); }
        }
        static Mesh MakeMesh(CharacterInfo g,int div,int seed,float distance)
        {
            var vertices=new List<Vector3>();var uv=new List<Vector2>();var centers=new List<Vector2>();var seeds=new List<Vector3>();var indices=new List<int>();
            float w=(g.maxX-g.minX)/64f,h=(g.maxY-g.minY)/64f;var rng=new System.Random(seed);
            for(int y=0;y<div;y++)for(int x=0;x<div;x++)
            {
                float ax=(float)x/div,bx=(float)(x+1)/div,ay=(float)y/div,by=(float)(y+1)/div;
                var center=new Vector2(((ax+bx)/2-.5f)*w,((ay+by)/2-.5f)*h);
                var direction=new Vector3((float)rng.NextDouble()*2-1,(float)rng.NextDouble()*2-1,(float)rng.NextDouble()*2-1);
                float[] xs={ax,bx,bx,ax},ys={ay,ay,by,by};int first=vertices.Count;
                for(int k=0;k<4;k++)
                {
                    vertices.Add(new Vector3((xs[k]-.5f)*w,(ys[k]-.5f)*h,0));
                    uv.Add(Vector2.Lerp(Vector2.Lerp(g.uvBottomLeft,g.uvBottomRight,xs[k]),Vector2.Lerp(g.uvTopLeft,g.uvTopRight,xs[k]),ys[k]));
                    centers.Add(center);seeds.Add(direction);
                }
                indices.AddRange(new[]{first,first+1,first+2,first,first+2,first+3});
            }
            var mesh=new Mesh {name="Glyph"};mesh.SetVertices(vertices);mesh.SetUVs(0,uv);mesh.SetUVs(1,centers);mesh.SetUVs(2,seeds);mesh.SetTriangles(indices,0);
            mesh.RecalculateNormals();mesh.RecalculateBounds();var b=mesh.bounds;b.Expand(distance*3+.1f);mesh.bounds=b;return mesh;
        }

        public static GlyphPose Evaluate(LyricGlyph g,float time)
        {
            var s=g.style;time=Mathf.Min(time,g.end+s.scatterTime);float age=time-g.start;
            float enter=Mathf.Min(s.enter,g.end-g.start);
            float intro=Mathf.Clamp01(age/enter),ease=1-Mathf.Pow(1-intro,3);
            float scatter=Mathf.Clamp01((time-g.end)/s.scatterTime);
            float progress=Mathf.Clamp01(age/(g.end-g.start));
            var p=g.restPosition+s.move*progress;
            if(s.path==1)
            {
                float u=1-progress;
                p=g.restPosition+3*u*u*progress*s.curveA+3*u*progress*progress*(s.move+s.curveB)+progress*progress*progress*s.move;
            }
            else if(s.path==2||s.path==3)
            {
                float a=progress*s.turns*Mathf.PI*2;
                var route=new Vector3(Mathf.Sin(a)*s.radius,(Mathf.Cos(a)-1)*s.radius,s.path==3?progress*s.move.z:0);
                p=g.restPosition+Quaternion.Euler(s.pathRotation)*route+(s.path==2?s.move*progress:new Vector3(s.move.x,s.move.y,0)*progress);
            }
            else if(s.path==LyricMotion.PathHelix)p=g.restPosition+LyricMotion.Helix(s.move,s.radius,s.pathStrength,s.turns,progress);
            var euler=s.rotation;float scale=1;
            if(s.entrance==0)p.y-=.3f*(1-ease);
            else if(s.entrance==1)p.x-=.5f*(1-ease);
            else if(s.entrance==2) { euler.z+=(1-ease)*70;scale=.2f+.8f*ease; }
            else if(s.entrance==4) { p.z+=(1-ease)*.8f;scale=.05f+.95f*ease; }
            else if(s.entrance==5)p.y+=.5f*(1-ease);
            else if(s.entrance==6)p.x+=.5f*(1-ease);
            else if(s.entrance==7) { float bounce=intro==1?1:1-Mathf.Pow(2,-8*intro)*Mathf.Cos(intro*Mathf.PI*3);scale=Mathf.Max(.05f,bounce);p.y-=.2f*(1-bounce); }
            else if(s.entrance==8)
            {
                var random=Direction(g.characterIndex+g.lineIndex*137);
                p+=random*s.entryDistance*(1-ease);euler+=random*170*(1-ease);
            }
            else if(s.entrance==12)euler+=new Vector3(80,130,40)*(1-ease);
            p.y+=Mathf.Sin(Mathf.Max(0,age)*2+g.characterIndex*.6f)*s.drift*intro;
            float phase=Mathf.Max(0,age)*Mathf.Max(.1f,s.frequency)*Mathf.PI*2+g.characterIndex*1.7f;
            p+=new Vector3(Mathf.Sin(phase),Mathf.Sin(phase*1.31f),Mathf.Sin(phase*.79f))*s.jitter*intro;
            p.x+=Direction(Mathf.FloorToInt(Mathf.Max(0,age)*12)+g.characterIndex).x*s.glitch*.08f*intro;
            float opacity=age<0?0:intro;
            if(s.entrance==13 && intro<1)opacity*=Mathf.FloorToInt(Mathf.Max(0,age)*24)%3==0?.12f:1;
            if(s.exit!=0)
            {
                if(!s.scatterWithExit)opacity*=1-scatter;
                if(s.exit==2)scale*=1-scatter;
                else if(s.exit==3)p.y+=scatter*.7f;
                else if(s.exit==4)p.y-=scatter*scatter*.8f;
                else if(s.exit==5) { euler.z+=scatter*180;scale*=1-scatter; }
                else if(s.exit==6) { p.z+=scatter*1.2f;scale*=1-scatter*.9f; }
                else if(s.exit==7)p.x+=scatter*.8f;
                else if(s.exit==8)p.x-=scatter*.8f;
                else if(s.exit==9)p+=s.exitDirection*scatter;
            }
            var proportions=s.proportions;
            if(s.entrance==9) { proportions.y*=.02f+.98f*ease;proportions.x*=1.5f-.5f*ease; }
            if(s.entrance==10) { proportions.x*=.02f+.98f*ease;proportions.y*=1.5f-.5f*ease; }
            return new GlyphPose { position=p,euler=euler,scale=new Vector3(s.height*proportions.x,s.height*proportions.y,s.height)*scale,
                opacity=opacity,scatter=Mathf.Max(s.assembleOnEnter?1-ease:0,(s.exit==0||s.scatterWithExit)?scatter:0),glitch=s.glitch*(.5f+.5f*Mathf.Sin(phase)),warp=s.warp+(s.entrance==11?(1-ease)*.7f:0),phase=phase,glow=s.entrance==13?2.5f:1 };
        }
        static Vector3 Direction(int n) { return new Vector3(Mathf.Sin(n*12.31f+1.2f),Mathf.Sin(n*5.17f+2.5f),Mathf.Sin(n*8.91f+.7f)); }
        public static void ApplyMaterial(LyricGlyph g,GlyphPose p)
        {
            g.material.SetFloat("_Opacity",p.opacity);g.material.SetFloat("_Scatter",p.scatter);g.material.SetFloat("_Glitch",p.glitch);
            g.material.SetFloat("_Warp",p.warp);g.material.SetFloat("_Phase",p.phase);g.material.SetFloat("_Glow",p.glow);
        }

        public static AnimationClip MakeClip(LyricRig rig,float duration,int fps,int lineIndex=-1,float origin=0)
        {
            var clip=new AnimationClip { name=lineIndex<0?"Lyrics":"Line_"+lineIndex.ToString("D3"),frameRate=fps };
            var bindings=new List<EditorCurveBinding>();var outputCurves=new List<AnimationCurve>();
            BuildCurves(rig,duration,fps,lineIndex,origin,LyricClipOptions.Legacy,null,bindings,outputCurves);
            AnimationUtility.SetEditorCurves(clip,bindings.ToArray(),outputCurves.ToArray());
            return clip;
        }

        // Builds the curves MakeClip writes. With LyricClipOptions.Legacy the result is identical to the former MakeClip body.
        // Lean options leave out channels whose value the Prefab/Material already holds (verified against the live objects).
        public static void BuildCurves(LyricRig rig,float duration,int fps,int lineIndex,float origin,LyricClipOptions options,LyricClipStats stats,List<EditorCurveBinding> bindings,List<AnimationCurve> outputCurves)
        {
            options=options??LyricClipOptions.Legacy;
            Action<EditorCurveBinding,AnimationCurve> SetCurve=(binding,curve)=>{bindings.Add(binding);outputCurves.Add(curve);};
            if(lineIndex<0){var visual=rig.root.transform.Find("Visual");for(int axis=0;axis<3;axis++){string suffix="xyz"[axis].ToString();SetCurve(EditorCurveBinding.FloatCurve("Visual",typeof(Transform),"m_LocalPosition."+suffix),AnimationCurve.Constant(0,duration,visual.localPosition[axis]));SetCurve(EditorCurveBinding.FloatCurve("Visual",typeof(Transform),"localEulerAnglesRaw."+suffix),AnimationCurve.Constant(0,duration,visual.localEulerAngles[axis]));}}
            foreach(var glyph in rig.glyphs.Where(g=>lineIndex<0 || g.lineIndex==lineIndex))
            {
                string path=lineIndex<0?AnimationUtility.CalculateTransformPath(glyph.gameObject.transform,rig.root.transform):glyph.gameObject.name;
                var times=new SortedSet<float> {0,duration};
                float from=Mathf.Max(0,glyph.start-origin),to=Mathf.Min(duration,glyph.end+glyph.style.scatterTime-origin);
                foreach(float t in new[]{from,Mathf.Min(glyph.end,glyph.start+glyph.style.enter)-origin,glyph.end-origin,to})
                    if(t>=0&&t<=duration)times.Add(t);
                for(int f=Mathf.CeilToInt(from*fps);f<=Mathf.FloorToInt(to*fps);f++)times.Add((float)f/fps);
                var curves=Enumerable.Range(0,LyricClipChannels.Count).Select(_=>new AnimationCurve()).ToArray();
                var samples=new float[LyricClipChannels.Count][];for(int n=0;n<samples.Length;n++)samples[n]=new float[times.Count];
                int sampleIndex=0;
                foreach(float t in times)
                {
                    var pose=Evaluate(glyph,t+origin);
                    float[] v={pose.position.x,pose.position.y,pose.position.z,pose.euler.x,pose.euler.y,pose.euler.z,pose.scale.x,pose.scale.y,pose.scale.z,pose.opacity,pose.scatter,pose.glitch,pose.warp,pose.phase,pose.glow};
                    for(int n=0;n<v.Length;n++){curves[n].AddKey(t,v[n]);samples[n][sampleIndex]=v[n];}
                    sampleIndex++;
                }
                var style=glyph.style;
                string[] constantNames={"_Distance","_Color.r","_Color.g","_Color.b","_Color.a","_Background","_BackColor.r","_BackColor.g","_BackColor.b","_BackColor.a"};
                float[] constantValues={style.scatterDistance/style.height,style.color.r*style.brightness,style.color.g*style.brightness,style.color.b*style.brightness,style.color.a,style.background?1:0,style.backgroundColor.r,style.backgroundColor.g,style.backgroundColor.b,style.backgroundColor.a};
                // Channels the clip would only repeat are left out when the live Prefab objects already hold the very same value.
                LyricChannelPlan plan;bool dropFixed=false;
                if(options.dropFixedMaterial||options.dropConstantShader||options.dropConstantTransform)
                {
                    var rest=Evaluate(glyph,-1f);
                    float[] initial={rest.position.x,rest.position.y,rest.position.z,rest.euler.x,rest.euler.y,rest.euler.z,rest.scale.x,rest.scale.y,rest.scale.z,rest.opacity,rest.scatter,rest.glitch,rest.warp,rest.phase,rest.glow};
                    plan=LyricClipChannels.Plan(samples,initial,options,TransformHolds(glyph,rest),ShaderHolds(glyph,rest));
                    dropFixed=options.dropFixedMaterial&&FixedMaterialHolds(glyph,constantNames,constantValues);
                }
                else plan=LyricClipChannels.Plan(samples,new float[LyricClipChannels.Count],LyricClipOptions.Legacy,false,false);
                for(int n=0;n<curves.Length;n++)
                {
                    if(!plan.keep[n])continue;
                    curves[n]=LyricCurveOptimizer.Linear(curves[n]);
                    SetCurve(EditorCurveBinding.FloatCurve(path,n<LyricClipChannels.TransformCount?typeof(Transform):typeof(MeshRenderer),LyricClipChannels.Properties[n]),curves[n]);
                }
                SetCurve(EditorCurveBinding.FloatCurve(path,typeof(MeshRenderer),"m_Enabled"),LyricCurveOptimizer.Visibility(glyph.start-origin,glyph.end+style.scatterTime-origin,duration));
                if(!dropFixed)for(int n=0;n<constantNames.Length;n++)SetCurve(EditorCurveBinding.FloatCurve(path,typeof(MeshRenderer),"material."+constantNames[n]),AnimationCurve.Constant(0,duration,constantValues[n]));
                if(stats!=null)
                {
                    stats.glyphs++;
                    stats.droppedConstantTransform+=plan.droppedTransform;stats.droppedConstantShader+=plan.droppedShader;stats.droppedUnneededPhase+=plan.droppedPhase;
                    int constantDropped=plan.droppedTransform+plan.droppedShader;
                    stats.droppedKeysEstimate+=constantDropped*2+(plan.droppedPhase>0?times.Count:0);
                    if(dropFixed){stats.droppedFixedMaterial+=constantNames.Length;stats.droppedKeysEstimate+=constantNames.Length*2;}
                }
            }
            if(stats!=null)
            {
                stats.bindings+=bindings.Count;
                foreach(var written in outputCurves)stats.keys+=written.length;
            }
        }

        static bool Near(float a,float b){return Mathf.Abs(a-b)<=1e-5f*Mathf.Max(1,Mathf.Abs(b));}
        // The live Transform really has the initial pose (rotation compared as a rotation, not as Euler numbers).
        static bool TransformHolds(LyricGlyph g,GlyphPose rest)
        {
            var t=g.gameObject.transform;
            return Near(t.localPosition.x,rest.position.x)&&Near(t.localPosition.y,rest.position.y)&&Near(t.localPosition.z,rest.position.z)
                &&Near(t.localScale.x,rest.scale.x)&&Near(t.localScale.y,rest.scale.y)&&Near(t.localScale.z,rest.scale.z)
                &&Quaternion.Angle(t.localRotation,Quaternion.Euler(rest.euler))<.01f;
        }
        static bool ShaderHolds(LyricGlyph g,GlyphPose rest)
        {
            var m=g.material;if(!m)return false;
            return Near(m.GetFloat("_Opacity"),rest.opacity)&&Near(m.GetFloat("_Scatter"),rest.scatter)&&Near(m.GetFloat("_Glitch"),rest.glitch)
                &&Near(m.GetFloat("_Warp"),rest.warp)&&Near(m.GetFloat("_Phase"),rest.phase)&&Near(m.GetFloat("_Glow"),rest.glow);
        }
        static bool FixedMaterialHolds(LyricGlyph g,string[] names,float[] values)
        {
            var m=g.material;if(!m)return false;
            for(int i=0;i<names.Length;i++)
            {
                string name=names[i];float actual;
                if(name.Contains(".")){var c=m.GetColor(name.Substring(0,name.IndexOf('.')));switch(name[name.Length-1]){case 'r':actual=c.r;break;case 'g':actual=c.g;break;case 'b':actual=c.b;break;default:actual=c.a;break;}}
                else actual=m.GetFloat(name);
                if(!Near(actual,values[i]))return false;
            }
            return true;
        }

        public static string Export(LyricSong song,bool fbx)
        {
            if(fbx && !FbxAvailable)throw new InvalidOperationException("先に「FBX Exporterを導入」を押してください。");
            using(var rig=Build(song))
            {
                if(!AssetDatabase.IsValidFolder("Assets/LyricLiveGenerated"))AssetDatabase.CreateFolder("Assets","LyricLiveGenerated");
                string folder=AssetDatabase.GenerateUniqueAssetPath("Assets/LyricLiveGenerated/TimelineSong");
                AssetDatabase.CreateFolder("Assets/LyricLiveGenerated",Path.GetFileName(folder));
                AssetDatabase.CreateFolder(folder,"Characters");AssetDatabase.CreateFolder(folder,"Lines");
                string atlasPath=folder+"/GlyphAtlas.png";File.WriteAllBytes(atlasPath,rig.atlas.EncodeToPNG());AssetDatabase.ImportAsset(atlasPath);
                var importer=(TextureImporter)AssetImporter.GetAtPath(atlasPath);
                importer.sRGBTexture=false;importer.mipmapEnabled=false;importer.alphaSource=TextureImporterAlphaSource.FromInput;
                importer.textureCompression=TextureImporterCompression.Uncompressed;importer.maxTextureSize=Mathf.Max(rig.atlas.width,rig.atlas.height);
                importer.wrapMode=TextureWrapMode.Clamp;importer.SaveAndReimport();
                var atlas=AssetDatabase.LoadAssetAtPath<Texture2D>(atlasPath);
                foreach(var glyph in rig.glyphs)
                {
                    string stem=folder+"/Characters/L"+glyph.lineIndex.ToString("D3")+"_"+glyph.gameObject.name;
                    glyph.material.mainTexture=atlas;
                    AssetDatabase.CreateAsset(glyph.mesh,stem+".asset");AssetDatabase.CreateAsset(glyph.material,stem+".mat");
                }
                var clip=MakeClip(rig,song.Duration,song.bakeFPS);AssetDatabase.CreateAsset(clip,folder+"/Lyrics.anim");
                var cue=new System.Text.StringBuilder("clip\ttimeline_start_seconds\tbind_to\n");
                for(int i=0;i<song.lines.Count;i++)
                {
                    var glyphs=rig.glyphs.Where(g=>g.lineIndex==i).ToArray();if(glyphs.Length==0)continue;
                    float origin=Mathf.Min(song.lines[i].start,glyphs.Min(g=>g.start));
                    float duration=glyphs.Max(g=>g.end+g.style.scatterTime)-origin+.05f;
                    var lineClip=MakeClip(rig,duration,song.bakeFPS,i,origin);
                    AssetDatabase.CreateAsset(lineClip,folder+"/Lines/"+lineClip.name+".anim");
                    cue.Append(lineClip.name+".anim\t"+origin.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+"\tVisual/"+lineClip.name+"\n");
                }
                File.WriteAllText(folder+"/LineTiming.tsv",cue.ToString());
                rig.root.hideFlags=HideFlags.None;
                var autoplay=rig.root.AddComponent<Animator>();autoplay.cullingMode=AnimatorCullingMode.AlwaysAnimate;autoplay.runtimeAnimatorController=LyricPrefabOutput.Controller(folder);
                PrefabUtility.SaveAsPrefabAsset(rig.root,folder+"/Lyrics.prefab");
                if(fbx)ExportFbx(rig,folder,song.fbxThickness,song.fbxQuality,song.divisions);
                File.WriteAllText(folder+"/SETUP.txt",
                    "自動再生Prefab出力 v0.7.1\n\nLyrics.prefabとLyrics_FBX.prefabにはLyrics_Autoplay.controllerを設定済みです。シーンへ配置してUnityを再生すると、歌詞演出が自動再生されます。音源は別途配置してください。行別Timelineで制御する場合は、ルートAnimatorのControllerをNoneにして競合を避けてください。\n\nLyrics.prefabをシーンへ配置し、ルートのLyricsをTimelineのAnimation Trackに割り当て、Lyrics.animを開始0秒・Clip In 0・速度1で配置します。アバタールートではなく生成Prefab自身を割り当てます。\n音源はAudio Trackで別に配置してください。FXは生成しません。\n\n行ごとに編集する場合は、Lyrics全体のトラックは使わず、Visual/Line_***ごとにAnimation Trackを作って対応するLines/Line_***.animを置きます。開始位置はLineTiming.tsvです。\n\nFBX文字を動かす場合はLyrics_FBX.prefabを配置し、同じLyrics.animまたはLines内の行クリップで動かします。FBXMaterialsの専用マテリアルと同梱シェーダーが必要です。Letters.fbx単体にはUnityのマテリアルや.animは含まれません。Letters.fbx.lyric.jsonは再インポート設定なので一緒に保持してください。\n");
                AssetDatabase.SaveAssets();AssetDatabase.Refresh();
                Selection.activeObject=AssetDatabase.LoadAssetAtPath<GameObject>(folder+(fbx?"/Lyrics_FBX.prefab":"/Lyrics.prefab"));EditorGUIUtility.PingObject(Selection.activeObject);
                return folder;
            }
        }

        static void CreateFbxPrefab(LyricRig rig,string folder)
        {
            var materials=rig.glyphs.ToDictionary(g=>AnimationUtility.CalculateTransformPath(g.gameObject.transform,rig.root.transform),g=>g.material);
            LyricPrefabOutput.BuildFbx(folder,materials,LyricPrefabOutput.Controller(folder));
        }
        static Type FbxType { get { return AppDomain.CurrentDomain.GetAssemblies().Select(a=>a.GetType("UnityEditor.Formats.Fbx.Exporter.ModelExporter")).FirstOrDefault(t=>t!=null); } }
        public static bool FbxAvailable { get { return FbxType!=null; } }
        static void ExportFbx(LyricRig rig,string folder,float thickness,int quality,int divisions)
        {
            var originals=rig.glyphs.Select(g=>g.material).ToArray();var temporary=new List<Material>();
            var meshes=new List<Mesh>();
            try
            {
                foreach(var glyph in rig.glyphs)
                {
                    glyph.gameObject.transform.localPosition=glyph.restPosition;
                    glyph.gameObject.transform.localEulerAngles=glyph.style.rotation;
                    glyph.gameObject.transform.localScale=new Vector3(glyph.style.height*glyph.style.proportions.x,glyph.style.height*glyph.style.proportions.y,glyph.style.height);
                    var mesh=LyricFbxMesh.Create(glyph,rig.atlas,Mathf.Max(0,thickness),quality,divisions);meshes.Add(mesh);
                    glyph.gameObject.GetComponent<MeshFilter>().sharedMesh=mesh;
                    var m=new Material(Shader.Find("Standard")) { name="L"+glyph.lineIndex.ToString("D3")+"_"+glyph.gameObject.name,color=glyph.style.color };
                    temporary.Add(m);glyph.gameObject.GetComponent<MeshRenderer>().sharedMaterial=m;
                }
                var optionsType=FbxType.Assembly.GetType("UnityEditor.Formats.Fbx.Exporter.ExportModelOptions");
                if(optionsType==null)throw new InvalidOperationException("FBX Exporter 5.1.1以降を導入してください。");
                var options=Activator.CreateInstance(optionsType);
                foreach(var setting in new[]{new[]{"ExportFormat","Binary"},new[]{"ModelAnimIncludeOption","Model"},new[]{"ObjectPosition","LocalCentered"}})
                {
                    var property=optionsType.GetProperty(setting[0]);property.SetValue(options,Enum.Parse(property.PropertyType,setting[1]));
                }
                var method=FbxType.GetMethod("ExportObject",BindingFlags.Public|BindingFlags.Static,null,new[]{typeof(string),typeof(Object),optionsType},null);
                File.WriteAllText(folder+"/Letters.fbx.lyric.json",JsonUtility.ToJson(new LyricFbxImportData{boundsPadding=rig.glyphs.Max(g=>3*g.style.scatterDistance/g.style.height+1)}));
                string result=(string)method.Invoke(null,new object[]{Path.GetFullPath(folder+"/Letters.fbx"),rig.root,options});
                if(string.IsNullOrEmpty(result)||!File.Exists(result))throw new IOException("FBX書き出しに失敗しました。");
                AssetDatabase.ImportAsset(folder+"/Letters.fbx",ImportAssetOptions.ForceSynchronousImport);
                CreateFbxPrefab(rig,folder);
            }
            finally
            {
                for(int i=0;i<rig.glyphs.Count;i++)
                {
                    rig.glyphs[i].gameObject.GetComponent<MeshRenderer>().sharedMaterial=originals[i];
                    rig.glyphs[i].gameObject.GetComponent<MeshFilter>().sharedMesh=rig.glyphs[i].mesh;
                }
                foreach(var m in temporary)Object.DestroyImmediate(m);
                foreach(var mesh in meshes)Object.DestroyImmediate(mesh);
                rig.Apply(-1);
            }
        }
    }
}










