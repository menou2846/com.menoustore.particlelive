using System;using System.Collections.Generic;using UnityEditor;using UnityEngine;
namespace LyricParticleLive {
 public static class LyricFontFavorites {
  [Serializable] class Data {public List<string> names=new List<string>();}
  static Data data;
  static Data Saved {get{if(data==null){try{data=JsonUtility.FromJson<Data>(EditorPrefs.GetString("LyricLive.FontFavorites","{}"));}catch{}if(data==null)data=new Data();if(data.names==null)data.names=new List<string>();}return data;}}
  public static bool Contains(string name){return Saved.names.Contains(name);}
  public static void Toggle(string name){if(!Saved.names.Remove(name))Saved.names.Add(name);EditorPrefs.SetString("LyricLive.FontFavorites",JsonUtility.ToJson(Saved));}
 }
}
