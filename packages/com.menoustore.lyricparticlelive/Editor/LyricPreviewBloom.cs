using System;
using UnityEngine;
namespace LyricParticleLive {
 public sealed class LyricPreviewBloom:IDisposable {
  Material material;RenderTexture output;
  public Texture Apply(Texture image,float strength,float threshold,float radius) {
   if(!material){var shader=Shader.Find("Hidden/LyricParticleLive/PreviewBloom");if(!shader)throw new InvalidOperationException("PreviewBloom.shaderをインポートしてください。");material=new Material(shader){hideFlags=HideFlags.HideAndDontSave};}
   if(!output||output.width!=image.width||output.height!=image.height){if(output){output.Release();UnityEngine.Object.DestroyImmediate(output);}output=new RenderTexture(image.width,image.height,0){hideFlags=HideFlags.HideAndDontSave};}
   var a=RenderTexture.GetTemporary(Mathf.Max(1,image.width/2),Mathf.Max(1,image.height/2),0);var b=RenderTexture.GetTemporary(a.width,a.height,0);var previous=RenderTexture.active;
   try{a.filterMode=b.filterMode=FilterMode.Bilinear;material.SetFloat("_Threshold",threshold);material.SetFloat("_Strength",strength);Graphics.Blit(image,a,material,0);for(int n=0;n<3;n++){material.SetVector("_Direction",new Vector4(radius,0,0,0));Graphics.Blit(a,b,material,1);material.SetVector("_Direction",new Vector4(0,radius,0,0));Graphics.Blit(b,a,material,1);}material.SetTexture("_GlowTex",a);Graphics.Blit(image,output,material,2);return output;}
   finally{RenderTexture.active=previous;RenderTexture.ReleaseTemporary(a);RenderTexture.ReleaseTemporary(b);}
  }
  public void Dispose(){if(material)UnityEngine.Object.DestroyImmediate(material);if(output){output.Release();UnityEngine.Object.DestroyImmediate(output);}material=null;output=null;}
 }
}
