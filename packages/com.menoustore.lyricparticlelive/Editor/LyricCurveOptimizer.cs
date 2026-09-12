using System.Collections.Generic;using UnityEditor;using UnityEngine;
namespace LyricParticleLive {
 public static class LyricCurveOptimizer {
  // Remove only points that remain on the same linear segment within float noise.
  public static AnimationCurve Linear(AnimationCurve source){var input=source.keys;if(input.Length<2)return source;var kept=new List<Keyframe>();foreach(var point in input){kept.Add(point);while(kept.Count>=3){int n=kept.Count;var a=kept[n-3];var b=kept[n-2];var c=kept[n-1];double expected=a.value+((double)c.value-a.value)*(b.time-a.time)/(c.time-a.time);if(System.Math.Abs(expected-b.value)>0.0000001)break;kept.RemoveAt(n-2);}}var result=new AnimationCurve(kept.ToArray());for(int i=0;i<result.length;i++){AnimationUtility.SetKeyLeftTangentMode(result,i,AnimationUtility.TangentMode.Linear);AnimationUtility.SetKeyRightTangentMode(result,i,AnimationUtility.TangentMode.Linear);}return result;}
  public static AnimationCurve Visibility(float start,float end,float duration){var keys=new SortedDictionary<float,float>();keys[0]=start<=0&&end>0?1:0;if(start>0&&start<duration)keys[start]=1;if(end>0&&end<=duration)keys[end]=0;var list=new List<Keyframe>();foreach(var k in keys)list.Add(new Keyframe(k.Key,k.Value));var curve=new AnimationCurve(list.ToArray());for(int i=0;i<curve.length;i++){AnimationUtility.SetKeyLeftTangentMode(curve,i,AnimationUtility.TangentMode.Constant);AnimationUtility.SetKeyRightTangentMode(curve,i,AnimationUtility.TangentMode.Constant);}return curve;}
 }
}
