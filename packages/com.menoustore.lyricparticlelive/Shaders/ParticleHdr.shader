Shader "LyricParticleLive/Particle HDR (D3B-4A)"
{
    // Phase D3B-4A: soft HDR light particle for Particle Fusion. Built-in RP, no other shader package.
    // The Particle System vertex colour is 8 bit (0..1) and cannot carry brightness, so the HDR factor is a MATERIAL value (_HdrIntensity) that is
    // multiplied AFTER the vertex colour and never clamped: the frame buffer receives rgb * _HdrIntensity (> 1), which is what the world's Bloom reacts to.
    // Shape: procedural round sprite (no texture, so no black quad): a wide soft halo plus a hot core, exactly 0 at the quad edge.
    // Blend One One with premultiplied colour: a transparent pixel adds exactly black, whatever the vertex alpha is. Alpha (colour over lifetime) fades the light.
    // CPU reference of the profile and the output: LyricParticleHdr.Profile / LyricParticleHdr.Output (kept in step by the direction tests).
    Properties
    {
        _HdrIntensity ("HDR intensity (light multiplier, not clamped)", Range(0, 32)) = 3
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" "PreviewType"="Plane" }
        Cull Off ZWrite Off ZTest LEqual Blend One One
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_particles
            #pragma multi_compile_fog
            #include "UnityCG.cginc"

            float _HdrIntensity;

            struct appdata
            {
                float4 vertex : POSITION;
                float4 color : COLOR;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct v2f
            {
                float4 pos : SV_POSITION;
                float4 color : COLOR;
                float2 uv : TEXCOORD0;
                UNITY_FOG_COORDS(1)
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.color = v.color;
                o.uv = v.uv;
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            // LyricParticleHdr.Profile: r = 0 centre, 1 edge. 0.55 * m^2 (soft halo) + 1.6 * m^6 (hot core), m = 1 - r.
            float profile(float r)
            {
                float m = saturate(1 - r);
                float m2 = m * m, m3 = m2 * m;
                return 0.55 * m2 + 1.6 * m3 * m3;
            }

            half4 frag(v2f i) : SV_Target
            {
                float r = length(i.uv * 2 - 1);
                half4 col;
                // HDR: no saturate / clamp on the colour. Only the shape (0..1) is limited.
                col.rgb = i.color.rgb * (_HdrIntensity * profile(r) * i.color.a);
                col.a = 1;
                UNITY_APPLY_FOG_COLOR(i.fogCoord, col, half4(0, 0, 0, 0));   // additive: fog fades the light to black
                return col;
            }
            ENDCG
        }
    }
    Fallback Off
}
