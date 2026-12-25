using System;using System.IO;using UnityEditor;using UnityEngine;
namespace LyricParticleLive {
 [Serializable] public class LyricFbxImportData {public float boundsPadding;}
 public sealed class LyricFbxImporter:AssetPostprocessor {
  [InitializeOnLoadMethod] static void Initialize(){EditorApplication.delayCall+=RepairGenerated;}
  [MenuItem("Meno Tools/Lyric Particle Live/ユーティリティ/生成済みFBXのRead Writeを修復",false,700)]
  static void RepairGeneratedMenu(){if(LyricLicense.Require())RepairGenerated();}
  public static void RepairGenerated(){if(!AssetDatabase.IsValidFolder("Assets/LyricLiveGenerated"))return;foreach(string guid in AssetDatabase.FindAssets("t:Model",new[]{"Assets/LyricLiveGenerated"})){string path=AssetDatabase.GUIDToAssetPath(guid);if(!File.Exists(path+".lyric.json"))continue;var importer=AssetImporter.GetAtPath(path) as ModelImporter;if(importer!=null&&!importer.isReadable){importer.isReadable=true;importer.SaveAndReimport();}}}
  void OnPreprocessModel(){if(!File.Exists(assetPath+".lyric.json"))return;var importer=(ModelImporter)assetImporter;importer.generateSecondaryUV=false;importer.weldVertices=false;importer.meshCompression=ModelImporterMeshCompression.Off;importer.isReadable=true;importer.importAnimation=false;}
  void OnPostprocessModel(GameObject root){string path=assetPath+".lyric.json";if(!File.Exists(path))return;var data=JsonUtility.FromJson<LyricFbxImportData>(File.ReadAllText(path));foreach(var filter in root.GetComponentsInChildren<MeshFilter>(true)){var mesh=filter.sharedMesh;if(!mesh)continue;var b=mesh.bounds;b.Expand(Mathf.Clamp(data.boundsPadding,0,10000));mesh.bounds=b;}}
 }
}

