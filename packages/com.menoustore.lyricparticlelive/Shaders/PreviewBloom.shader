Shader "Hidden/LyricParticleLive/PreviewBloom" {
 Properties { _MainTex ("Image",2D)="white"{} }
 SubShader { Cull Off ZWrite Off ZTest Always
 CGINCLUDE
 #include "UnityCG.cginc"
 sampler2D _MainTex, _GlowTex; float4 _MainTex_TexelSize; float _Threshold,_Strength; float4 _Direction;
 float4 extract(v2f_img i):SV_Target { float3 c=tex2D(_MainTex,i.uv).rgb;float peak=max(c.r,max(c.g,c.b));return float4(c*saturate((peak-_Threshold)/max(.001,1-_Threshold)),1); }
 float4 blur(v2f_img i):SV_Target {float2 d=_MainTex_TexelSize.xy*_Direction.xy;return tex2D(_MainTex,i.uv)*.4+(tex2D(_MainTex,i.uv+d)+tex2D(_MainTex,i.uv-d))*.24+(tex2D(_MainTex,i.uv+d*2)+tex2D(_MainTex,i.uv-d*2))*.06;}
 float4 combine(v2f_img i):SV_Target {return float4(tex2D(_MainTex,i.uv).rgb+tex2D(_GlowTex,i.uv).rgb*_Strength,1);}
 ENDCG
 Pass { CGPROGRAM
 #pragma vertex vert_img
 #pragma fragment extract
 ENDCG }
 Pass { CGPROGRAM
 #pragma vertex vert_img
 #pragma fragment blur
 ENDCG }
 Pass { CGPROGRAM
 #pragma vertex vert_img
 #pragma fragment combine
 ENDCG }
 }
}
