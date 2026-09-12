Shader "LyricParticleLive/Character Scatter"
{
    Properties
    {
        _MainTex ("Glyph atlas", 2D) = "white" {}
        [HDR] _Color ("Color", Color) = (1,1,1,1)
        _Solid ("Solid FBX mesh", Float) = 0
        _Opacity ("Opacity", Range(0,1)) = 1
        _Scatter ("Scatter", Range(0,1)) = 0
        _Distance ("Scatter distance", Float) = .65
        _Glitch ("RGB split", Range(0,1)) = 0
        _Warp ("Warp", Float) = 0
        _Phase ("Phase", Float) = 0
        _Glow ("Glow", Float) = 1
        _Background ("Background", Float) = 0
        _BackColor ("Background color", Color) = (.03,.08,.16,.85)
        _UVBounds ("Glyph UV bounds", Vector) = (0,0,1,1)
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Cull Off ZWrite Off Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            float4 _Color;
            float _Opacity, _Scatter, _Distance,_Solid;
            float _Glitch,_Warp,_Phase,_Glow,_Background;
            float4 _BackColor,_UVBounds;
            struct appdata { float4 vertex:POSITION; float2 uv:TEXCOORD0; float2 center:TEXCOORD1; float3 seed:TEXCOORD2; float2 extra:TEXCOORD3; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct v2f { float4 pos:SV_POSITION; float2 uv:TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };
            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float s=saturate(_Scatter);
                float3 p=v.vertex.xyz;
                p.x+=sin(p.y*10+_Phase)*_Warp*.2;
                p.z+=sin(p.x*8+_Phase*.7)*_Warp*.15;
                p.xy=v.center+(p.xy-v.center)*(1-s*.92);
                if(_Solid>.5){v.seed.z=v.extra.x;p.z=v.extra.y+(p.z-v.extra.y)*(1-s*.92);}
                p+=v.seed*_Distance*s;
                p.y-=s*s*_Distance*.35;
                o.pos=UnityObjectToClipPos(float4(p,1)); o.uv=v.uv; return o;
            }
            float4 frag(v2f i):SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                if(_Solid>.5){float a=_Color.a*_Opacity*(1-saturate(_Scatter));clip(a-.003);return float4(_Color.rgb*_Glow,a);}
                float shift=_Glitch*.08*(_UVBounds.z-_UVBounds.x);
                float center=tex2D(_MainTex,i.uv).a;
                float red=tex2D(_MainTex,clamp(i.uv+float2(shift,0),_UVBounds.xy,_UVBounds.zw)).a;
                float blue=tex2D(_MainTex,clamp(i.uv-float2(shift,0),_UVBounds.xy,_UVBounds.zw)).a;
                float coverage=max(center,max(red,blue));
                float front=coverage*_Color.a;
                float back=_Background*_BackColor.a*(1-front);
                float total=front+back;
                float3 rgb=(_Color.rgb*_Glow*float3(red,center,blue)*_Color.a+_BackColor.rgb*back)/max(.00001,total);
                float a=total*_Opacity*(1-saturate(_Scatter));
                clip(a-.003);return float4(rgb,a);
            }
            ENDCG
        }
    }
    Fallback Off
}

