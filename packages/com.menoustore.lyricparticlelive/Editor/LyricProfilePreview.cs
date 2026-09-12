using System;
using System.Reflection;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;
namespace LyricParticleLive
{
    // Keep the tool usable when the optional Post Processing package is not installed.
    public sealed class LyricProfilePreview:IDisposable
    {
        static Type FindType(string name){return AppDomain.CurrentDomain.GetAssemblies().Select(a=>a.GetType("UnityEngine.Rendering.PostProcessing."+name,false)).FirstOrDefault(t=>t!=null);}
        public static Type ProfileType=>FindType("PostProcessProfile");
        static Type LayerType=>FindType("PostProcessLayer");
        static Type VolumeType=>FindType("PostProcessVolume");
        public static bool Available=>ProfileType!=null && LayerType!=null && VolumeType!=null;
        Component layer,volume;GameObject volumeObject;Camera camera;Object lastProfile;
        public static Object FindResources()
        {
            var type=FindType("PostProcessResources");if(type==null)return null;
            var resource=AssetDatabase.LoadAssetAtPath("Packages/com.unity.postprocessing/PostProcessing/PostProcessResources.asset",type);
            if(resource)return resource;
            foreach(string id in AssetDatabase.FindAssets("t:PostProcessResources"))
            {resource=AssetDatabase.LoadAssetAtPath(AssetDatabase.GUIDToAssetPath(id),type);if(resource)return resource;}
            foreach(string path in AssetDatabase.GetAllAssetPaths().Where(p=>p.EndsWith("PostProcessResources.asset",StringComparison.OrdinalIgnoreCase)))
            {resource=AssetDatabase.LoadAssetAtPath(path,type);if(resource)return resource;}
            return null;
        }
        public bool TryConfigure(PreviewRenderUtility preview,Object profile,out string issue)
        {
            try {Configure(preview,profile);issue=null;return true;}
            catch(Exception ex){Dispose();issue="ポストプロセスを適用できないため通常表示しています："+ex.GetBaseException().Message;return false;}
        }
        public void Configure(PreviewRenderUtility preview,Object profile)
        {
            if(!profile){Dispose();return;}
            if(!Available || !ProfileType.IsInstanceOfType(profile))throw new InvalidOperationException("Post-process Profileを指定してください。URP/HDRPのVolume Profileには対応していません。");
            if(UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline)throw new InvalidOperationException("このプロファイルのプレビューはBuilt-in Render Pipeline用です。");
            if(camera!=preview.camera)Dispose();
            if(!layer)
            {
                camera=preview.camera;camera.allowHDR=true;camera.allowMSAA=false;
                var resources=FindResources();
                if(!resources)throw new InvalidOperationException("Post Processingのリソースが見つかりません。Package Managerで導入状態を確認してください。");
                layer=camera.gameObject.AddComponent(LayerType);layer.hideFlags=HideFlags.HideAndDontSave;
                LayerType.GetMethod("Init").Invoke(layer,new object[]{resources});
                LayerType.GetField("volumeLayer").SetValue(layer,(LayerMask)(1<<31));
                LayerType.GetField("volumeTrigger").SetValue(layer,camera.transform);
                var fog=LayerType.GetField("fog").GetValue(layer);fog.GetType().GetField("enabled").SetValue(fog,false);
                volumeObject=new GameObject("Lyric preview profile"){hideFlags=HideFlags.HideAndDontSave,layer=31};volumeObject.SetActive(false);preview.AddSingleGO(volumeObject);
                volume=volumeObject.AddComponent(VolumeType);volume.hideFlags=HideFlags.HideAndDontSave;
                VolumeType.GetField("isGlobal").SetValue(volume,true);VolumeType.GetField("weight").SetValue(volume,1f);VolumeType.GetField("priority").SetValue(volume,float.MaxValue);
                volumeObject.SetActive(true);
            }
            VolumeType.GetField("sharedProfile").SetValue(volume,profile);
            if(lastProfile!=profile){LayerType.GetMethod("ResetHistory").Invoke(layer,null);lastProfile=profile;}
        }
        public void Dispose()
        {
            if(volumeObject)Object.DestroyImmediate(volumeObject);if(layer)Object.DestroyImmediate(layer);
            layer=null;volume=null;volumeObject=null;camera=null;lastProfile=null;
        }
    }
}

