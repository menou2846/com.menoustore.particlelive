Shader "LyricParticleLive/Glyph Scatter PC"
{
    Properties
    {
        _MainTex ("Glyph atlas", 2D) = "white" {}
        [HDR] _Color ("Color", Color) = (0.4,0.85,1,1)
        _SongTime ("Song time", Float) = -1
        _Enter ("Entrance seconds", Float) = .35
        _ScatterTime ("Scatter seconds", Float) = .8
        _Distance ("Scatter distance", Float) = .65
        _Drift ("Drift", Float) = .04
        _Mode ("Entrance", Float) = 0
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
            float _SongTime, _Enter, _ScatterTime, _Distance, _Drift, _Mode;
            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
                float4 timing : TEXCOORD1;
                float4 tile : TEXCOORD2;
                float4 seed : TEXCOORD3;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float alpha : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };
            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float age = _SongTime - v.timing.x;
                float intro = saturate(age / max(.01, _Enter));
                float ease = 1 - pow(1 - intro, 3);
                float scatter = saturate((_SongTime - v.timing.y) / max(.01, _ScatterTime));
                float3 p = v.vertex.xyz;
                // Each glyph tile shrinks around its own centre, revealing fine fragments.
                p.xy = v.tile.xy + (p.xy - v.tile.xy) * (1 - scatter * .92);
                if (_Mode < .5) p.y -= (1 - ease) * .3;
                else if (_Mode < 1.5) p.x -= (1 - ease) * .5;
                else
                {
                    float a = (1 - ease) * 1.2;
                    float2 d = p.xy - v.timing.zw;
                    p.xy = v.timing.zw + float2(d.x*cos(a)-d.y*sin(a), d.x*sin(a)+d.y*cos(a)) * (.2 + .8*ease);
                }
                p.y += sin(max(0, age)*2 + v.seed.w*6.28) * _Drift * intro;
                p += v.seed.xyz * _Distance * scatter;
                p.y -= scatter * scatter * _Distance * .35;
                o.pos = UnityObjectToClipPos(float4(p,1));
                o.uv = v.uv;
                o.alpha = step(0, age) * intro * (1 - scatter);
                return o;
            }
            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float a = tex2D(_MainTex, i.uv).a * i.alpha * _Color.a;
                clip(a - .003);
                return float4(_Color.rgb, a);
            }
            ENDCG
        }
    }
    Fallback Off
}
