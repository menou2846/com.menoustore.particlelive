using System;using System.IO;using System.Linq;using UnityEditor;using UnityEngine;using Object=UnityEngine.Object;
namespace LyricParticleLive {
 public static class LyricAnimationUpdate {
  static void Save(AnimationClip source,string path){try{var target=AssetDatabase.LoadAssetAtPath<AnimationClip>(path);if(!target)throw new InvalidOperationException("更新先がありません："+path);EditorUtility.CopySerialized(source,target);EditorUtility.SetDirty(target);AssetDatabase.SaveAssetIfDirty(target);}finally{Object.DestroyImmediate(source);}}
  public static void Run(LyricSong song,string folder){
   folder=folder.Replace('\\','/').TrimEnd('/');if(!folder.StartsWith("Assets/",StringComparison.Ordinal)||folder.Contains(".."))throw new InvalidOperationException("Assets内の出力フォルダーを選択してください。");
   var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(folder+"/Lyrics.prefab");if(!prefab||!AssetDatabase.LoadAssetAtPath<AnimationClip>(folder+"/Lyrics.anim"))throw new InvalidOperationException("Lyrics.prefabとLyrics.animのある出力フォルダーを選択してください。");
   try{EditorUtility.DisplayProgressBar("アニメーションのみ更新","文字の対応を確認しています",0);
    using(var rig=LyricTimelineBuilder.Build(song)){
     var renderers=prefab.GetComponentsInChildren<MeshRenderer>(true);if(renderers.Length!=rig.glyphs.Count)throw new InvalidOperationException("文字数が変わっています。通常の新規生成を使ってください。");
     if(!File.Exists(folder+"/GlyphAtlas.png")||!File.ReadAllBytes(folder+"/GlyphAtlas.png").SequenceEqual(rig.atlas.EncodeToPNG()))throw new InvalidOperationException("文字またはフォントが変わっています。通常の新規生成を使ってください。");
     foreach(var g in rig.glyphs){string path=AnimationUtility.CalculateTransformPath(g.gameObject.transform,rig.root.transform);var child=prefab.transform.Find(path);var filter=child?child.GetComponent<MeshFilter>():null;if(!filter||!filter.sharedMesh||!filter.sharedMesh.vertices.SequenceEqual(g.mesh.vertices)||!filter.sharedMesh.uv.SequenceEqual(g.mesh.uv))throw new InvalidOperationException("文字の形状または分割数が変わっています。通常の新規生成を使ってください："+path);}
     var indices=rig.glyphs.Select(g=>g.lineIndex).Distinct().ToArray();foreach(int i in indices)if(!AssetDatabase.LoadAssetAtPath<AnimationClip>(folder+"/Lines/Line_"+i.ToString("D3")+".anim"))throw new InvalidOperationException("行アニメーションが見つかりません。新規生成してください。");
     EditorUtility.DisplayProgressBar("アニメーションのみ更新","全体のアニメーションを書き出しています",.1f);Save(LyricTimelineBuilder.MakeClip(rig,song.Duration,song.bakeFPS),folder+"/Lyrics.anim");
     var cue=new System.Text.StringBuilder("clip\ttimeline_start_seconds\tbind_to\n");int done=0;
     foreach(int i in indices){EditorUtility.DisplayProgressBar("アニメーションのみ更新","行 "+(i+1)+" を更新しています",.3f+.65f*done++/indices.Length);var glyphs=rig.glyphs.Where(g=>g.lineIndex==i).ToArray();float origin=Mathf.Min(song.lines[i].start,glyphs.Min(g=>g.start));float duration=glyphs.Max(g=>g.end+g.style.scatterTime)-origin+.05f;string name="Line_"+i.ToString("D3");Save(LyricTimelineBuilder.MakeClip(rig,duration,song.bakeFPS,i,origin),folder+"/Lines/"+name+".anim");cue.Append(name+".anim\t"+origin.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+"\tVisual/"+name+"\n");}
     File.WriteAllText(folder+"/LineTiming.tsv",cue.ToString());AssetDatabase.ImportAsset(folder+"/LineTiming.tsv");
    }
   }finally{EditorUtility.ClearProgressBar();}
  }
 }
}
