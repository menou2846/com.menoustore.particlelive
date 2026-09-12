using System;using System.Collections.Generic;using UnityEngine;
namespace LyricParticleLive {
 public static class LyricFbxMesh {
  public static Mesh Create(LyricGlyph glyph,Texture2D atlas,float thickness,int quality,int divisions=8){
   var outline=LyricOutlineMesh.Create(glyph,atlas,thickness,quality);
   try{
    var points=outline.vertices;var indices=outline.triangles;var sourceUV=outline.uv;var vertices=new List<Vector3>();var uv=new List<Vector2>();var centers=new List<Vector2>();var seeds=new List<Vector2>();var extras=new List<Vector2>();var triangles=new List<int>();
    var normals=new List<Vector3>();var shared=new Dictionary<(Vector3,Vector2,Vector2,Vector2,Vector2,Vector3),int>();var bounds=outline.bounds;float sx=Mathf.Max(.00001f,bounds.size.x/divisions),sy=Mathf.Max(.00001f,bounds.size.y/divisions);
    for(int t=0;t<indices.Length;t+=3){var center=(points[indices[t]]+points[indices[t+1]]+points[indices[t+2]])/3;int x=Mathf.Clamp(Mathf.FloorToInt((center.x-bounds.min.x)/sx),0,divisions-1),y=Mathf.Clamp(Mathf.FloorToInt((center.y-bounds.min.y)/sy),0,divisions-1);var c=new Vector2(bounds.min.x+(x+.5f)*sx,bounds.min.y+(y+.5f)*sy);int seed=glyph.lineIndex*10007+glyph.characterIndex*137+x*31+y*787;var rng=new System.Random(seed);var direction=new Vector3((float)rng.NextDouble()*2-1,(float)rng.NextDouble()*2-1,(float)rng.NextDouble()*2-1);
     var normal=Vector3.Cross(points[indices[t+1]]-points[indices[t]],points[indices[t+2]]-points[indices[t]]).normalized; for(int k=0;k<3;k++){int i=indices[t+k];var seedUV=new Vector2(direction.x,direction.y);var extraUV=new Vector2(direction.z,0);var key=(points[i],sourceUV[i],c,seedUV,extraUV,normal);if(!shared.TryGetValue(key,out int index)){index=vertices.Count;shared.Add(key,index);vertices.Add(points[i]);uv.Add(sourceUV[i]);centers.Add(c);seeds.Add(seedUV);extras.Add(extraUV);normals.Add(normal);}triangles.Add(index);}
    }
    var mesh=new Mesh{name="LyricSolid",indexFormat=vertices.Count>65535?UnityEngine.Rendering.IndexFormat.UInt32:UnityEngine.Rendering.IndexFormat.UInt16};mesh.SetVertices(vertices);mesh.SetUVs(0,uv);mesh.SetUVs(1,centers);mesh.SetUVs(2,seeds);mesh.SetUVs(3,extras);mesh.SetTriangles(triangles,0);mesh.SetNormals(normals);mesh.RecalculateBounds();var b=mesh.bounds;b.Expand(3*glyph.style.scatterDistance/glyph.style.height+1);mesh.bounds=b;return mesh;
   }finally{UnityEngine.Object.DestroyImmediate(outline);}
  }
 }
}

