using System;
using System.IO;
using System.Reflection;
using System.Threading;
using UnityEditor;
using UnityEngine;
using UnityEngine.Networking;
namespace LyricParticleLive
{
    static class AudioPreview
    {
        static readonly Type AudioUtil=typeof(AudioImporter).Assembly.GetType("UnityEditor.AudioUtil");
        static readonly BindingFlags Flags=BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
        static float volume=EditorPrefs.GetFloat("LyricLive.PreviewVolume",1),gain;
        static bool muted=EditorPrefs.GetBool("LyricLive.PreviewMuted",false);
        static AudioClip cachedOriginal,stream;
        static float[] samples;
        static int channels,frequency,frames;
        static float pendingSeconds;
        static UnityWebRequest request;
        static AudioClip loadingOriginal;
        public static string Error{get;private set;}
        public static bool IsLoading=>request!=null;
        internal static int CallbackCount;
        static AudioPreview(){ApplyVolume();EditorApplication.update+=Poll;AssemblyReloadEvents.beforeAssemblyReload+=Release;EditorApplication.quitting+=Release;}
        public static float Volume{get=>volume;set{volume=Mathf.Clamp01(value);EditorPrefs.SetFloat("LyricLive.PreviewVolume",volume);ApplyVolume();}}
        public static bool Muted{get=>muted;set{muted=value;EditorPrefs.SetBool("LyricLive.PreviewMuted",value);ApplyVolume();}}
        static void ApplyVolume(){Volatile.Write(ref gain,muted?0:volume);}
        public static float Position(){try{return (float)AudioUtil.GetMethod("GetPreviewClipPosition",Flags).Invoke(null,null);}catch{return -1;}}
        public static void Play(AudioClip clip,float seconds)
        {
            Stop();Error=null;if(!clip)return;pendingSeconds=seconds;
            if(cachedOriginal==clip && samples!=null){StartStream();return;}
            string path=AssetDatabase.GetAssetPath(clip);
            if(string.IsNullOrEmpty(path)){Cache(clip,clip);StartStream();return;}
            string extension=Path.GetExtension(path).ToLowerInvariant();
            AudioType type=extension==".mp3"?AudioType.MPEG:extension==".ogg"?AudioType.OGGVORBIS:extension==".wav"?AudioType.WAV:extension==".aif"||extension==".aiff"?AudioType.AIFF:AudioType.UNKNOWN;
            loadingOriginal=clip;request=UnityWebRequestMultimedia.GetAudioClip(new Uri(Path.GetFullPath(path)).AbsoluteUri,type);request.SendWebRequest();
        }
        static void Cache(AudioClip decoded,AudioClip original)
        {
            int count=checked(decoded.samples*decoded.channels);var data=new float[count];
            if(!decoded.GetData(data,0))throw new InvalidOperationException("試聴用の音声データを読み込めませんでした。");
            frames=decoded.samples;channels=decoded.channels;frequency=decoded.frequency;samples=data;cachedOriginal=original;
        }
        static void Poll()
        {
            if(request==null||!request.isDone)return;var done=request;request=null;AudioClip decoded=null;
            try
            {
                if(done.result!=UnityWebRequest.Result.Success)throw new InvalidOperationException(done.error);
                decoded=DownloadHandlerAudioClip.GetContent(done);Cache(decoded,loadingOriginal);StartStream();
            }
            catch(Exception ex){Error="試聴用音声を準備できません："+ex.GetBaseException().Message;}
            finally{if(decoded)UnityEngine.Object.DestroyImmediate(decoded);done.Dispose();loadingOriginal=null;}
        }
        internal static void Fill(float[] data,float[] input,ref int position)
        {
            float level=Volatile.Read(ref gain);
            for(int i=0;i<data.Length;i++){data[i]=position<input.Length?input[position]*level:0;position++;}
            Interlocked.Increment(ref CallbackCount);
        }
        static void StartStream()
        {
            var input=samples;int position=0;int channelCount=channels;CallbackCount=0;
            stream=AudioClip.Create("Lyric preview audio",frames,channels,frequency,true,data=>Fill(data,input,ref position),sample=>position=sample*channelCount);
            stream.hideFlags=HideFlags.HideAndDontSave;
            try{AudioUtil.GetMethod("PlayPreviewClip",Flags).Invoke(null,new object[]{stream,Mathf.Clamp((int)(pendingSeconds*frequency),0,frames-1),false});}
            catch{if(stream)UnityEngine.Object.DestroyImmediate(stream);stream=null;throw;}
        }
        public static void Stop()
        {
            if(request!=null){request.Abort();request.Dispose();request=null;}loadingOriginal=null;
            if(stream){AudioUtil.GetMethod("StopAllPreviewClips",Flags)?.Invoke(null,null);UnityEngine.Object.DestroyImmediate(stream);stream=null;}
        }
        public static void Release(){Stop();samples=null;cachedOriginal=null;}
    }
}
