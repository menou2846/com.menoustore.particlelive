using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace LyricParticleLive
{
    public sealed class LyricPreviewWindow : EditorWindow
    {
        [SerializeField] LyricLiveWindow source;
        [SerializeField] int mode;
        [SerializeField] Vector2 orbit=new Vector2(25,-12);
        [SerializeField] float zoom=1;
        [SerializeField] Vector2 pan;
        LyricRig cachedRig;
        float cachedThickness=-1;
        int cachedLine=-1,cachedQuality=-1;bool cachedAnimated;
        readonly Dictionary<LyricGlyph,Mesh> outlines=new Dictionary<LyricGlyph,Mesh>();
        PreviewRenderUtility renderer;
        readonly LyricPreviewBloom glow=new LyricPreviewBloom();
        [SerializeField] int postMode=2;
        readonly LyricProfilePreview profilePreview=new LyricProfilePreview();
        [NonSerialized] UnityEditor.PackageManager.Requests.AddRequest postInstall;
        double lastProfilePaint;
        [SerializeField] float bloomStrength=.8f,bloomThreshold=.65f,bloomRadius=2;
        Material solid;
        string error,profileIssue;
        readonly LyricWaveformPanel wavePanel=new LyricWaveformPanel();
        LyricRig lastRig;
        float lastTime=-1,lastThickness=-1;
        int lastLine=-1,lastQuality=-1;
        [SerializeField] bool perspective;
        [MenuItem("Meno Tools/Lyric Particle Live/プレビュー",false,103)]
        public static void Open()
        {
            var editor=Resources.FindObjectsOfTypeAll<LyricLiveWindow>().FirstOrDefault();
            if(!editor) { LyricLiveWindow.Open();editor=Resources.FindObjectsOfTypeAll<LyricLiveWindow>().FirstOrDefault(); }
            OpenFor(editor);
        }
        public static void OpenFor(LyricLiveWindow editor)
        {
            var window=GetWindow<LyricPreviewWindow>("Lyric プレビュー");window.minSize=new Vector2(400,400);window.source=editor;window.Show();
            if(editor.Song && editor.Rig==null)editor.RefreshPreview();
        }
        void OnEnable() { postInstall=null; EditorApplication.update+=UpdateView; }
        void OnDisable() { profilePreview.Dispose();glow.Dispose(); EditorApplication.update-=UpdateView;ClearMeshes();if(renderer!=null)renderer.Cleanup();renderer=null;if(solid)DestroyImmediate(solid); }
        void UpdateView()
        {
            if(postInstall!=null)
            {
                try {if(postInstall.IsCompleted){var finished=postInstall;postInstall=null;if(finished.Status!=UnityEditor.PackageManager.StatusCode.Success)error=finished.Error?.message??"導入結果を取得できません。Package Managerで確認してください。";Repaint();}}
                catch(Exception ex){postInstall=null;error="導入状態を取得できません："+ex.GetBaseException().Message;Repaint();}
            }
            if(!source || !source.Song)return;
            if(postMode==2 && source.Song.previewProfile && EditorApplication.timeSinceStartup-lastProfilePaint>.1){lastProfilePaint=EditorApplication.timeSinceStartup;Repaint();}
            if(source.IsPlaying || lastRig!=source.Rig || lastTime!=source.PreviewTime || lastThickness!=source.Song.fbxThickness || lastLine!=source.PreviewLine || lastQuality!=source.Song.fbxQuality)
            {
                lastRig=source.Rig;lastTime=source.PreviewTime;lastThickness=source.Song.fbxThickness;lastLine=source.PreviewLine;lastQuality=source.Song.fbxQuality;Repaint();
            }
        }
        void ClearMeshes() { foreach(var m in outlines.Values)if(m)DestroyImmediate(m);outlines.Clear(); }
        void EnsureOutlines()
        {
            bool animated=mode==0&&source.Song.previewThick;int line=animated?-1:source.PreviewLine;
            if(cachedRig==source.Rig&&cachedThickness==source.Song.fbxThickness&&cachedLine==line&&cachedQuality==source.Song.fbxQuality&&cachedAnimated==animated)return;
            ClearMeshes();cachedRig=source.Rig;cachedThickness=source.Song.fbxThickness;cachedLine=line;cachedQuality=source.Song.fbxQuality;cachedAnimated=animated;
            foreach(var glyph in cachedRig.glyphs.Where(g=>line<0||g.lineIndex==line))
                outlines[glyph]=animated?LyricFbxMesh.Create(glyph,cachedRig.atlas,cachedThickness,cachedQuality,source.Song.divisions):LyricOutlineMesh.Create(glyph,cachedRig.atlas,cachedThickness,cachedQuality);
        }
        void DrawProfileSettings()
        {
            if(!LyricProfilePreview.Available)
            {
                EditorGUILayout.HelpBox("Unity公式Post Processingが必要です。導入済みならコンパイル完了後に開き直してください。",MessageType.Info);
                using(new EditorGUI.DisabledScope(postInstall!=null))if(GUILayout.Button(postInstall==null?"Post Processingを導入":"導入中…"))postInstall=UnityEditor.PackageManager.Client.Add("com.unity.postprocessing@3.2.2");
                return;
            }
            var current=source.Song.previewProfile;
            var chosen=EditorGUILayout.ObjectField("Profile",current,LyricProfilePreview.ProfileType,false);
            if(chosen!=current){Undo.RecordObject(source.Song,"Preview profile");source.Song.previewProfile=chosen;EditorUtility.SetDirty(source.Song);Repaint();}
            if(!chosen)EditorGUILayout.HelpBox("画像のPPS Profileなど、Project内のPost-process Profileをここへドラッグしてください。",MessageType.Info);
            else GUILayout.Label(string.IsNullOrEmpty(profileIssue)?"プロファイル指定済み。簡易ブルームは重ねません。":"プロファイルの読み込みを確認してください。",EditorStyles.miniLabel);
        }
        void OnGUI()
        {
            if(!source || !source.Song)
            {
                EditorGUILayout.HelpBox("設定タブで歌詞プロジェクトを開いてください。",MessageType.Info);
                if(GUILayout.Button("設定タブを開く")) { LyricLiveWindow.Open();source=Resources.FindObjectsOfTypeAll<LyricLiveWindow>().FirstOrDefault(); }
                return;
            }
            mode=GUILayout.Toolbar(mode,new[]{"アニメーション","FBX・厚み（静止）"});
            if(mode==0){bool thick=EditorGUILayout.Toggle("厚み付きFBX文字で再生",source.Song.previewThick);if(thick!=source.Song.previewThick){Undo.RecordObject(source.Song,"Thick preview");source.Song.previewThick=thick;EditorUtility.SetDirty(source.Song);}}
            if(mode==0&&source.Song.previewThick)GUILayout.Label("立体版：矩形背景と画像のRGB色ズレは対象外です。",EditorStyles.miniLabel);
            postMode=EditorGUILayout.Popup("ポストプロセス",postMode,new[]{"なし","簡易ブルーム","既存プロファイル"});
            if(postMode==2)DrawProfileSettings();
            if(postMode==1){bloomStrength=EditorGUILayout.Slider("光の強さ",bloomStrength,0,3);bloomThreshold=EditorGUILayout.Slider("光る明るさの境界",bloomThreshold,0,.99f);bloomRadius=EditorGUILayout.Slider("光の広がり",bloomRadius,.5f,6);GUILayout.Label("表示画像に光を加える近似。ワールドのBloomとは異なります。",EditorStyles.miniLabel);}
            EditorGUILayout.BeginHorizontal();
            if(GUILayout.Button("正面")) { orbit=Vector2.zero;pan=Vector2.zero; }
            if(GUILayout.Button("斜め")) { orbit=new Vector2(35,-15);pan=Vector2.zero; }
            if(GUILayout.Button("側面")) { orbit=new Vector2(90,0);pan=Vector2.zero; }
            if(GUILayout.Button("全体表示")) { zoom=1;pan=Vector2.zero; }
            if(GUILayout.Button("更新"))source.RefreshPreview();
            EditorGUILayout.EndHorizontal();
            perspective=GUILayout.Toggle(perspective,"遠近感を付ける（透視投影）",EditorStyles.miniButton);
            if(mode==1)
            {
                float value=EditorGUILayout.FloatField("FBXの厚み（mm）",source.Song.fbxThickness*1000)/1000;
                if(value!=source.Song.fbxThickness)source.SetThickness(value);
                GUILayout.Label("設定タブで選択中の行を表示。出力と同じ輪郭メッシュ。",EditorStyles.miniLabel);
            }
            else { source.DrawTransport(true);wavePanel.Draw(source); }
            source.HandleShortcuts();
            GUILayout.Label("ドラッグ：回転  /  ホイール：拡大縮小  /  中ボタンドラッグ：平行移動",EditorStyles.miniLabel);
            if(!string.IsNullOrEmpty(error))EditorGUILayout.HelpBox(error,MessageType.Error);
            if(!string.IsNullOrEmpty(profileIssue))EditorGUILayout.HelpBox(profileIssue,MessageType.Warning);
            Rect rect=GUILayoutUtility.GetRect(100,100,GUILayout.ExpandWidth(true),GUILayout.ExpandHeight(true));
            var evt=Event.current;
            if(rect.Contains(evt.mousePosition))
            {
                if(evt.type==EventType.ScrollWheel) { zoom=Mathf.Clamp(zoom*Mathf.Exp(evt.delta.y*.08f),.03f,20);evt.Use();Repaint(); }
                else if(evt.type==EventType.MouseDrag && evt.button==0) { orbit+=evt.delta*.5f;evt.Use();Repaint(); }
                else if(evt.type==EventType.MouseDrag && evt.button==2) { pan+=new Vector2(-evt.delta.x,evt.delta.y)*.003f*zoom;evt.Use();Repaint(); }
            }
            if(source.Rig==null) { GUI.Label(rect,"設定を入力して「更新」を押してください。",EditorStyles.centeredGreyMiniLabel);return; }
            if(Event.current.type!=EventType.Repaint)return;
            bool previewOpened=false;
            try
            {
                if(renderer==null)
                {
                    renderer=new PreviewRenderUtility();renderer.camera.allowHDR=true;solid=new Material(Shader.Find("Standard"));solid.SetFloat("_Glossiness",.2f);
                    renderer.lights[0].intensity=1.2f;renderer.lights[0].transform.rotation=Quaternion.Euler(35,25,0);
                    renderer.lights[1].intensity=.8f;renderer.lights[1].transform.rotation=Quaternion.Euler(330,210,0);
                    renderer.ambientColor=new Color(.25f,.25f,.25f);
                }
                if(mode==1||source.Song.previewThick)EnsureOutlines();
                profilePreview.TryConfigure(renderer,postMode==2?source.Song.previewProfile:null,out profileIssue);
                renderer.BeginPreview(rect,GUIStyle.none);previewOpened=true;
                var bounds=source.Rig.bounds;
                if(mode==1 && outlines.Count>0)
                {
                    bool first=true;
                    foreach(var pair in outlines)
                    {
                        var g=pair.Key;var size=Vector3.Scale(pair.Value.bounds.size,new Vector3(g.style.height*g.style.proportions.x,g.style.height*g.style.proportions.y,g.style.height));
                        var b=new Bounds(g.restPosition,Vector3.one*size.magnitude);
                        if(first){bounds=b;first=false;}else bounds.Encapsulate(b);
                    }
                }
                var cam=renderer.camera;cam.clearFlags=CameraClearFlags.SolidColor;cam.backgroundColor=new Color(.025f,.035f,.06f);
                cam.orthographic=!perspective;cam.fieldOfView=35;
                cam.orthographicSize=Mathf.Max(.05f,bounds.extents.magnitude/Mathf.Min(1,rect.width/rect.height))*zoom;
                var rotation=Quaternion.Euler(orbit.y,orbit.x,0);cam.transform.rotation=rotation;
                float distance=perspective?cam.orthographicSize/Mathf.Tan(cam.fieldOfView*Mathf.Deg2Rad/2)+bounds.extents.magnitude:20;
                cam.transform.position=bounds.center+rotation*new Vector3(pan.x,pan.y,-distance);cam.nearClipPlane=.01f;cam.farClipPlane=Mathf.Max(100,distance*5);
                if(mode==1)
                {
                    foreach(var pair in outlines)
                    {
                        var g=pair.Key;var block=new MaterialPropertyBlock();block.SetColor("_Color",g.style.color);
                        renderer.DrawMesh(pair.Value,Matrix4x4.TRS(g.restPosition,Quaternion.Euler(g.style.rotation),new Vector3(g.style.height*g.style.proportions.x,g.style.height*g.style.proportions.y,g.style.height)),solid,0,block);
                    }
                }
                else foreach(var g in source.Rig.glyphs)
                {
                    var pose=LyricTimelineBuilder.Evaluate(g,source.PreviewTime);LyricTimelineBuilder.ApplyMaterial(g,pose);
                    g.material.SetFloat("_Solid",source.Song.previewThick?1:0);
                    renderer.DrawMesh(source.Song.previewThick?outlines[g]:g.mesh,Matrix4x4.TRS(pose.position,Quaternion.Euler(pose.euler),pose.scale),g.material,0);
                }
                renderer.Render(true);var frame=renderer.EndPreview();previewOpened=false;GUI.DrawTexture(rect,postMode==1?glow.Apply(frame,bloomStrength,bloomThreshold,bloomRadius):frame,ScaleMode.StretchToFill,false);error=null;
            }
            catch(Exception ex) { error=ex.GetBaseException().Message; }
            finally { if(previewOpened)renderer.EndPreview(); }
        }
    }
}








