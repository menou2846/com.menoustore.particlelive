using System;
using System.Collections.Generic;
using UnityEngine;

namespace LyricParticleLive
{
    // Reconstruct a geometric outline from the antialiased font atlas. No alpha shader is needed in the FBX.
    public static class LyricOutlineMesh
    {
        struct Point { public Vector2 p,uv; public float alpha; }
        struct Edge { public int a,b,count; }
        public static Mesh Create(LyricGlyph glyph,Texture2D atlas,float thickness,int resolution=128)
        {
            var original=glyph.mesh.vertices;var sourceUV=glyph.mesh.uv;
            int div=Mathf.RoundToInt(Mathf.Sqrt(original.Length/4));
            Vector2 bl=sourceUV[0],br=sourceUV[(div-1)*4+1],tr=sourceUV[(div*div-1)*4+2],tl=sourceUV[(div*(div-1))*4+3];
            float minX=float.MaxValue,minY=float.MaxValue,maxX=float.MinValue,maxY=float.MinValue;
            foreach(var v in original){minX=Mathf.Min(minX,v.x);maxX=Mathf.Max(maxX,v.x);minY=Mathf.Min(minY,v.y);maxY=Mathf.Max(maxY,v.y);}
            int cols=Mathf.Max(2,Mathf.CeilToInt((maxX-minX)*resolution)),rows=Mathf.Max(2,Mathf.CeilToInt((maxY-minY)*resolution));
            var grid=new Point[cols+1,rows+1];
            for(int y=0;y<=rows;y++)for(int x=0;x<=cols;x++)
            {
                float fx=(float)x/cols,fy=(float)y/rows;
                var uv=Vector2.Lerp(Vector2.Lerp(bl,br,fx),Vector2.Lerp(tl,tr,fx),fy);
                grid[x,y]=new Point {p=new Vector2(Mathf.Lerp(minX,maxX,fx),Mathf.Lerp(minY,maxY,fy)),uv=uv,alpha=atlas.GetPixelBilinear(uv.x,uv.y).a};
            }
            var vertices=new List<Vector3>();var uvs=new List<Vector2>();var triangles=new List<int>();var lookup=new Dictionary<Vector2Int,int>();
            for(int y=0;y<rows;y++)for(int x=0;x<cols;x++)
            {
                Clip(new[]{grid[x,y],grid[x+1,y],grid[x+1,y+1]},vertices,uvs,triangles,lookup);
                Clip(new[]{grid[x,y],grid[x+1,y+1],grid[x,y+1]},vertices,uvs,triangles,lookup);
            }
            if(vertices.Count==0)throw new InvalidOperationException("FBXの文字輪郭が空です: "+glyph.gameObject.name);
            var boundaries=new Dictionary<ulong,Edge>();
            for(int i=0;i<triangles.Count;i+=3)
                for(int e=0;e<3;e++)
                {
                    int a=triangles[i+e],b=triangles[i+(e+1)%3];ulong key=((ulong)Math.Min(a,b)<<32)|(uint)Math.Max(a,b);
                    Edge edge;if(boundaries.TryGetValue(key,out edge)){edge.count++;boundaries[key]=edge;}
                    else boundaries[key]=new Edge {a=a,b=b,count=1};
                }
            int count=vertices.Count,triCount=triangles.Count;float depth=thickness/glyph.style.height;
            for(int i=0;i<count;i++)
            {
                var p=vertices[i];p.z=depth/2;vertices[i]=p;p.z=-depth/2;vertices.Add(p);uvs.Add(uvs[i]);
            }
            for(int i=0;i<triCount;i+=3)triangles.AddRange(new[]{triangles[i]+count,triangles[i+2]+count,triangles[i+1]+count});
            if(depth>0)
                foreach(var edge in boundaries.Values)
                    if(edge.count==1)
                    {
                        // Split side vertices from faces for crisp front/back edges.
                        int first=vertices.Count;
                        vertices.AddRange(new[]{vertices[edge.a],vertices[edge.a+count],vertices[edge.b+count],vertices[edge.b]});
                        uvs.AddRange(new[]{Vector2.zero,Vector2.up,Vector2.one,Vector2.right});
                        triangles.AddRange(new[]{first,first+1,first+2,first,first+2,first+3});
                    }
            var mesh=new Mesh {name="LetterOutline",indexFormat=vertices.Count>65535?UnityEngine.Rendering.IndexFormat.UInt32:UnityEngine.Rendering.IndexFormat.UInt16};
            mesh.SetVertices(vertices);mesh.SetUVs(0,uvs);mesh.SetTriangles(triangles,0);mesh.RecalculateNormals();mesh.RecalculateBounds();return mesh;
        }
        static void Clip(Point[] input,List<Vector3> vertices,List<Vector2> uv,List<int> triangles,Dictionary<Vector2Int,int> lookup)
        {
            var polygon=new List<Point>();
            for(int i=0;i<3;i++)
            {
                Point a=input[i],b=input[(i+1)%3];bool inside=a.alpha>=.5f,next=b.alpha>=.5f;
                if(inside)polygon.Add(a);
                if(inside!=next)
                {
                    float t=(.5f-a.alpha)/(b.alpha-a.alpha);
                    polygon.Add(new Point {p=Vector2.Lerp(a.p,b.p,t),uv=Vector2.Lerp(a.uv,b.uv,t),alpha=.5f});
                }
            }
            if(polygon.Count<3)return;
            var ids=new List<int>();
            foreach(var p in polygon)
            {
                var key=new Vector2Int(Mathf.RoundToInt(p.p.x*1000000),Mathf.RoundToInt(p.p.y*1000000));int id;
                if(!lookup.TryGetValue(key,out id)){id=vertices.Count;lookup[key]=id;vertices.Add(new Vector3(key.x/1000000f,key.y/1000000f,0));uv.Add(p.uv);}
                ids.Add(id);
            }
            for(int i=1;i<ids.Count-1;i++)
            {
                if(ids[0]==ids[i]||ids[0]==ids[i+1]||ids[i]==ids[i+1])continue;
                var a=vertices[ids[0]];var b=vertices[ids[i]];var c=vertices[ids[i+1]];
                if(Vector3.Cross(b-a,c-a).sqrMagnitude<1e-16f)continue;
                triangles.AddRange(new[]{ids[0],ids[i],ids[i+1]});
            }
        }
    }
}
