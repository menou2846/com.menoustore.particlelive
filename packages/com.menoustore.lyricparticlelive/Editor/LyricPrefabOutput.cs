using System;using System.IO;using System.Linq;using System.Collections.Generic;using UnityEditor;using UnityEditor.Animations;using UnityEngine;using Object=UnityEngine.Object;
namespace LyricParticleLive {
 public static class LyricPrefabOutput {
  static Transform Resolve(Transform root,string path){
   var current=root;foreach(string name in path.Split('/')){var exact=current.Find(name);if(exact){current=exact;continue;}var matches=current.Cast<Transform>().Where(t=>t.name.StartsWith(name+"_",StringComparison.Ordinal)&&t.name.Substring(name.Length+1).All(char.IsDigit)&&t.name.Length>name.Length+1).ToArray();if(matches.Length!=1)throw new InvalidOperationException("FBXの文字階層を特定できません："+path);current=matches[0];}return current;
  }
  public static AnimatorController Controller(string folder){
   var clip=AssetDatabase.LoadAssetAtPath<AnimationClip>(folder+"/Lyrics.anim");if(!clip)throw new InvalidOperationException("Lyrics.animが見つかりません。");
   string path=folder+"/Lyrics_Autoplay.controller";var controller=AssetDatabase.LoadAssetAtPath<AnimatorController>(path);if(!controller){controller=AnimatorController.CreateAnimatorControllerAtPath(path);var state=controller.layers[0].stateMachine.AddState("Lyrics");state.motion=clip;controller.layers[0].stateMachine.defaultState=state;EditorUtility.SetDirty(controller);AssetDatabase.SaveAssetIfDirty(controller);}return controller;
  }
  public static void BuildFbx(string folder,Dictionary<string,Material> sources,RuntimeAnimatorController controller){
   GameObject instance=null;try{
    string fbxPath=folder+"/Letters.fbx";var model=AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);if(!model)throw new InvalidOperationException("Letters.fbxが見つかりません。");
    foreach(var pair in sources){var child=Resolve(model.transform,pair.Key);var filter=child.GetComponent<MeshFilter>();if(!filter||!filter.sharedMesh||!filter.sharedMesh.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.TexCoord3))throw new InvalidOperationException("FBXに粒子用UV情報がありません："+pair.Key);if(!pair.Value)throw new InvalidOperationException("元の文字マテリアルがありません："+pair.Key);}
    if(!AssetDatabase.IsValidFolder(folder+"/FBXMaterials"))AssetDatabase.CreateFolder(folder,"FBXMaterials");
    var materials=new Dictionary<string,Material>();var paths=new Dictionary<string,string>();
    foreach(var pair in sources){string[] parts=pair.Key.Split('/');string line=parts[parts.Length-2].Replace("Line_","L");string path=folder+"/FBXMaterials/"+line+"_"+parts.Last()+".mat";paths[pair.Key]=path;materials[pair.Key]=AssetDatabase.LoadAssetAtPath<Material>(path);}
    AssetDatabase.StartAssetEditing();
    try {int index=0;foreach(var pair in sources){if(index++%50==0)EditorUtility.DisplayProgressBar("FBX Prefabを作成","マテリアル "+index+" / "+sources.Count,(float)index/sources.Count*.8f);var material=materials[pair.Key];if(material){EditorUtility.CopySerialized(pair.Value,material);}else{material=new Material(pair.Value);AssetDatabase.CreateAsset(material,paths[pair.Key]);materials[pair.Key]=material;}material.name="Solid_"+pair.Value.name;material.SetFloat("_Solid",1);EditorUtility.SetDirty(material);AssetDatabase.SaveAssetIfDirty(material);}}
    finally{AssetDatabase.StopAssetEditing();}
    // Instantiate only after imports finish; keep FBX mesh references without a live model-prefab connection.
    model=AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);instance=Object.Instantiate(model);instance.name="Lyrics_FBX";instance.hideFlags=HideFlags.None;
    foreach(var pair in sources){var child=Resolve(instance.transform,pair.Key);child.name=pair.Key.Split('/').Last();var renderer=child.GetComponent<MeshRenderer>();renderer.sharedMaterial=AssetDatabase.LoadAssetAtPath<Material>(paths[pair.Key]);renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;renderer.receiveShadows=false;}
    var animator=instance.GetComponent<Animator>();if(!animator)animator=instance.AddComponent<Animator>();animator.cullingMode=AnimatorCullingMode.AlwaysAnimate;animator.runtimeAnimatorController=controller;
    EditorUtility.DisplayProgressBar("FBX Prefabを作成","Prefabを保存しています",.9f);bool success;var saved=PrefabUtility.SaveAsPrefabAsset(instance,folder+"/Lyrics_FBX.prefab",out success);if(!success||!saved)throw new IOException("Lyrics_FBX.prefabを保存できませんでした。");
   }finally{if(instance)Object.DestroyImmediate(instance);EditorUtility.ClearProgressBar();}
  }
  public static void Repair(string folder){
   folder=folder.Replace('\\','/').TrimEnd('/');if(!folder.StartsWith("Assets/",StringComparison.Ordinal)||folder.Contains(".."))throw new InvalidOperationException("Assets内の出力フォルダーを選んでください。");
   var original=AssetDatabase.LoadAssetAtPath<GameObject>(folder+"/Lyrics.prefab");if(!original)throw new InvalidOperationException("Lyrics.prefabが見つかりません。");
   var sources=original.GetComponentsInChildren<MeshRenderer>(true).ToDictionary(r=>AnimationUtility.CalculateTransformPath(r.transform,original.transform),r=>r.sharedMaterial);
   var controller=Controller(folder);BuildFbx(folder,sources,controller);
   var plain=PrefabUtility.LoadPrefabContents(folder+"/Lyrics.prefab");try{var animator=plain.GetComponent<Animator>();if(!animator)animator=plain.AddComponent<Animator>();animator.runtimeAnimatorController=controller;animator.cullingMode=AnimatorCullingMode.AlwaysAnimate;bool success;PrefabUtility.SaveAsPrefabAsset(plain,folder+"/Lyrics.prefab",out success);if(!success)throw new IOException("Lyrics.prefabのアニメーション設定を保存できませんでした。");}finally{PrefabUtility.UnloadPrefabContents(plain);}
   Selection.activeObject=AssetDatabase.LoadAssetAtPath<GameObject>(folder+"/Lyrics_FBX.prefab");EditorGUIUtility.PingObject(Selection.activeObject);
  }
 }
}
