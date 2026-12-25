using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
namespace LyricParticleLive {
 public sealed class LyricReplaceWindow:EditorWindow {
  LyricSong source;string[] targets;string bulk="",status;Vector2 scroll;bool transferCharacters;
  public static void Open(LyricSong song){var w=GetWindow<LyricReplaceWindow>("歌詞の差し替え");w.source=song;w.targets=song.lines.Select(l=>l.text).ToArray();w.minSize=new Vector2(480,400);w.Show();}
  public static LyricSong CreateVariant(LyricSong source,string[] texts,bool transfer){
   if(texts.Length!=source.lines.Count||texts.Any(string.IsNullOrWhiteSpace))throw new InvalidOperationException("元の各行に対応する歌詞を入力してください。空欄は使えません。");
   var copy=Instantiate(source);copy.name=source.name+"_別歌詞";
   for(int i=0;i<copy.lines.Count;i++){
    var line=copy.lines[i];line.SyncCharacters();var old=line.characters.ToArray();line.text=texts[i].Replace("\r","").Replace("\n"," ");line.characters=new System.Collections.Generic.List<LyricCharacter>();
    for(int k=0;k<line.text.Length;k++) {var c=new LyricCharacter{character=line.text[k].ToString()};if(transfer&&old.Length>0){var previous=old[Mathf.RoundToInt((float)k/Mathf.Max(1,line.text.Length-1)*(old.Length-1))];c.custom=previous.custom;c.style=previous.style.Copy();}line.characters.Add(c);}
   }
   return copy;
  }
  void OnGUI(){
   if(LyricLicense.DrawGate())return;
   if(!source||targets==null){EditorGUILayout.HelpBox("AI Director「素材 → 歌詞・タイミング」の「歌詞を差し替えた別版を作る…」から開いてください。",MessageType.Info);return;}
   EditorGUILayout.HelpBox("元のプロジェクトを残し、開始・終了時刻、行の演出・フォントを引き継ぐ別版を作ります。英語1行に日本語が複数行ある場合は、対応する欄で1行にまとめてください。",MessageType.Info);
   bulk=EditorGUILayout.TextArea(bulk,GUILayout.Height(65));
   if(GUILayout.Button("貼り付けた歌詞を行番号で割り当て")){var rows=bulk.Replace("\r","").Split('\n').Where(l=>!string.IsNullOrWhiteSpace(l)).ToArray();if(rows.Length!=targets.Length)status="入力は"+rows.Length+"行、元は"+targets.Length+"行です。行数を合わせるか、下の対応欄を直接編集してください。";else{targets=rows;status=null;}}
   transferCharacters=EditorGUILayout.Toggle("文字個別も相対位置で引き継ぐ",transferCharacters);
   GUILayout.Label(transferCharacters?"文字数が違うため近い位置からコピーします。生成後に要確認。":"文字個別は解除し、行設定・共通設定を使います。",EditorStyles.miniLabel);
   if(!string.IsNullOrEmpty(status))EditorGUILayout.HelpBox(status,MessageType.Info);
   scroll=EditorGUILayout.BeginScrollView(scroll);
   for(int i=0;i<targets.Length;i++){GUILayout.Label((i+1)+"："+source.lines[i].text,EditorStyles.boldLabel);targets[i]=EditorGUILayout.TextField(targets[i]);}
   EditorGUILayout.EndScrollView();
   if(GUILayout.Button("別プロジェクトとして保存して開く",GUILayout.Height(30))){
    LyricSong copy=null;
    try{copy=CreateVariant(source,targets,transferCharacters);string path=EditorUtility.SaveFilePanelInProject("差し替え版を保存",source.name+"_日本語","asset","");if(path.Length==0){DestroyImmediate(copy);return;}AssetDatabase.CreateAsset(copy,path);AssetDatabase.SaveAssets();Selection.activeObject=copy;EditorGUIUtility.PingObject(copy);status="保存しました："+path;}
    catch(Exception e){if(copy&&!AssetDatabase.Contains(copy))DestroyImmediate(copy);status=e.Message;}
   }
  }
 }
}
