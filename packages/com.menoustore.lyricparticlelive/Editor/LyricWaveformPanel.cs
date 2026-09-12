using System;
using UnityEditor;
using UnityEngine;

namespace LyricParticleLive
{
    public sealed class LyricWaveformPanel
    {
        AudioClip clip;
        LyricWaveform wave;
        string error;
        double retry;
        bool close;
        float dragStart,dragEnd,gain=1;
        public void Draw(LyricLiveWindow source)
        {
            EditorGUILayout.BeginHorizontal();
            close=GUILayout.Toggle(close,"前後2秒を拡大",EditorStyles.miniButton);
            if(GUILayout.Button("波形更新",EditorStyles.miniButton)){wave=null;retry=0;}
            EditorGUILayout.EndHorizontal();
            if(clip!=source.Song.music){clip=source.Song.music;wave=null;retry=0;error=null;}
            if(!clip){EditorGUILayout.HelpBox("①で音源を指定すると波形を表示します。",MessageType.Info);return;}
            if(wave==null && EditorApplication.timeSinceStartup>=retry)
            {
                retry=EditorApplication.timeSinceStartup+2;
                try
                {
                    wave=new LyricWaveform(clip,Mathf.Clamp(Mathf.CeilToInt(clip.length*200),2048,262144));
                    float peak=0;foreach(float p in wave.peaks)peak=Mathf.Max(peak,p);
                    gain=peak>0?Mathf.Min(100,1/peak):1;error=null;
                }
                catch(Exception ex){error=ex.Message;}
            }
            if(wave==null){EditorGUILayout.HelpBox(error??"波形を読み込み中…",MessageType.Info);source.Repaint();return;}
            Rect r=GUILayoutUtility.GetRect(100,80,GUILayout.ExpandWidth(true));
            int control=GUIUtility.GetControlID("LyricWaveScrub".GetHashCode(),FocusType.Passive,r);
            float start=close?Mathf.Max(0,Mathf.Min(clip.length-4,source.PreviewTime-2)):0;
            float end=close?Mathf.Min(clip.length,start+4):clip.length;
            if(GUIUtility.hotControl==control){start=dragStart;end=dragEnd;}
            EditorGUI.DrawRect(r,new Color(.035f,.05f,.08f));
            int width=Mathf.Max(1,(int)r.width);
            for(int px=0;px<width;px++)
            {
                float a=Mathf.Lerp(start,end,(float)px/width),b=Mathf.Lerp(start,end,(float)(px+1)/width);
                int first=Mathf.Clamp((int)(a/clip.length*wave.peaks.Length),0,wave.peaks.Length-1);
                int last=Mathf.Clamp(Mathf.CeilToInt(b/clip.length*wave.peaks.Length),first+1,wave.peaks.Length);
                float amplitude=0;for(int k=first;k<last;k++)amplitude=Mathf.Max(amplitude,wave.peaks[k]);
                float h=Mathf.Max(1,Mathf.Min(1,amplitude*gain)*(r.height-8));
                EditorGUI.DrawRect(new Rect(r.x+px,r.center.y-h/2,1,h),new Color(.25f,.72f,.85f));
            }
            foreach(var line in source.Song.lines)
                if(line.start>=start && line.start<=end)EditorGUI.DrawRect(new Rect(r.x+Mathf.InverseLerp(start,end,line.start)*r.width,r.y,1,12),Color.white);
            if(source.PreviewTime>=start && source.PreviewTime<=end)
                EditorGUI.DrawRect(new Rect(r.x+Mathf.InverseLerp(start,end,source.PreviewTime)*r.width,r.y,2,r.height),new Color(1,.65f,.3f));
            var e=Event.current;
            if(r.Contains(e.mousePosition) && e.type==EventType.MouseDown && e.button==0)
            {GUIUtility.hotControl=control;dragStart=start;dragEnd=end;source.Seek(Mathf.Lerp(start,end,Mathf.Clamp01((e.mousePosition.x-r.x)/r.width)));GUI.FocusControl(null);e.Use();}
            else if(GUIUtility.hotControl==control && e.type==EventType.MouseDrag)
            {source.Seek(Mathf.Lerp(dragStart,dragEnd,Mathf.Clamp01((e.mousePosition.x-r.x)/r.width)));e.Use();}
            else if(GUIUtility.hotControl==control && e.type==EventType.MouseUp){GUIUtility.hotControl=0;e.Use();}
            GUILayout.Label(start.ToString("F2")+" ～ "+end.ToString("F2")+" 秒 ／ クリック・ドラッグで停止位置を指定",EditorStyles.miniLabel);
            GUILayout.Label("Space：再生／停止　← →：選択した移動幅　Shift：5倍　T：時刻記録",EditorStyles.miniLabel);
        }
    }
}
