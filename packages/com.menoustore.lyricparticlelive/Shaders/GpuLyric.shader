Shader "LyricParticleLive/GPU Lyric (PoC)"
{
    // Phase B1 PoC: one Mesh / one Material draws every glyph of a performance.
    // Per-glyph values live in _GlyphData (RGBAFloat, width 12, one row per glyph, see LyricGpuFormat) and the vertex only carries
    // the glyph id. vert() follows LyricGpuEval (C#) function by function, which in turn mirrors LyricTimelineBuilder.Evaluate
    // (motion / entrance / exit) and CharacterScatter.shader (tile scatter). Plain vertex + fragment, no compute / geometry shader.
    // Phase D3B-1 (glow): when the data texture is LyricGpuFormat.TexelsPerGlyphVisual (18) wide, texels 12..17 carry per-glyph colour / glow / outline
    // values. The glow is drawn by this shader itself (a soft halo sampled from the glyph's own alpha, inside a quad that is padded by the halo width),
    // so it does not depend on the world's Bloom; HDR values (core / flash > 1) still feed a Bloom when there is one. A 12 wide texture = the legacy drawing.
    Properties
    {
        _MainTex ("Glyph atlas", 2D) = "white" {}
        _GlyphData ("Glyph data (RGBAFloat, point)", 2D) = "black" {}
        _SongTime ("Song time (seconds, -1 = hidden)", Float) = -1
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Cull Off ZWrite Off Blend One OneMinusSrcAlpha   // premultiplied: rgb already x alpha (same result as SrcAlpha for the body), the halo may add light (rgb > a)
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            sampler2D _GlyphData;
            float4 _GlyphData_TexelSize;   // x = 1/width, y = 1/height (filled in by Unity)
            float _SongTime;

            static const float HALO_ALPHA = .25;   // LyricVisualParams.HaloAlpha
            static const float FAR_MASS = .35;     // LyricVisualParams.FarMass
            static const float NEAR_RADIUS = .07;  // LyricVisualParams.NearRadius (em)
            #define NEAR_TAPS 20                   // LyricVisualParams.NearTaps

            struct appdata
            {
                float4 vertex : POSITION;      // mesh units around the glyph centre
                float2 uv : TEXCOORD0;         // atlas uv
                float3 tile : TEXCOORD1;       // xy = tile centre (mesh units), z = glyph id
                float3 seed : TEXCOORD2;       // tile scatter direction
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float4 color : TEXCOORD1;      // rgb = HDR colour, a = alpha incl. fade
                float4 glyphPos : TEXCOORD2;      // xy = position inside the glyph rectangle (0..1, outside = halo padding), zw = 1 / ink size (1 / em)
                float4 glow0 : TEXCOORD3;      // x = halo strength (glow envelope), y = halo width (em), z = core gain (HDR), w = white core
                float4 glow1 : TEXCOORD4;      // x = fill opacity, y = outline width (em), z = style (0 normal, 1 glow, 2 outline, 3 both), w = 1 when the glow data exists
                float4 outline : TEXCOORD5;    // rgb = outline colour
                float4 axes : TEXCOORD6;       // atlas uv per unit of the glyph rectangle: xy = along x, zw = along y
                UNITY_VERTEX_OUTPUT_STEREO
            };

            float4 Texel(float id, float slot)
            {
                return tex2Dlod(_GlyphData, float4((slot + .5) * _GlyphData_TexelSize.x, (id + .5) * _GlyphData_TexelSize.y, 0, 0));
            }

            // Texels 12..17 (D3B-1). Named differently from Texel() on purpose: the legacy slots 0..11 stay the only ones read through Texel().
            float4 VisData(float id, float slot)
            {
                return tex2Dlod(_GlyphData, float4((slot + .5) * _GlyphData_TexelSize.x, (id + .5) * _GlyphData_TexelSize.y, 0, 0));
            }

            // LyricGlowEval.Envelope: glow strength (x), core gain (y) at the pose time. Deterministic in (glyph, _SongTime).
            float2 GlowEnvelope(float time, float age, float intro, float gStart, float gEnd, float gEnter, float gScatterTime, float4 g0, float4 g3, float4 g4, float alphaBase)
            {
                float fin = saturate((time - (gStart + g3.x)) / max(g3.y, 1e-4));
                float fout = 1 - saturate((time - (gEnd + g3.z)) / max(g3.w, 1e-4));
                float fa = saturate((age - gEnter) / max(g4.y, 1e-4));
                float flash = g4.x * intro * (1 - fa) * (1 - fa);
                float live = _SongTime < gEnd + gScatterTime ? 1 : 0;
                return float2((g0.x * fin * fout + flash) * g0.z * live * alphaBase, g0.y + flash);
            }

            // LyricGpuEval.Direction
            float3 Direction(float n)
            {
                return float3(sin(n * 12.31 + 1.2), sin(n * 5.17 + 2.5), sin(n * 8.91 + .7));
            }

            // LyricGpuEval.RotateEuler == Quaternion.Euler(e) * v : Z, then X, then Y (degrees)
            float3 RotateEuler(float3 e, float3 v)
            {
                float3 r = e * 0.017453292519943295;
                float c = cos(r.z), s = sin(r.z);
                v = float3(v.x * c - v.y * s, v.x * s + v.y * c, v.z);
                c = cos(r.x); s = sin(r.x);
                v = float3(v.x, v.y * c - v.z * s, v.y * s + v.z * c);
                c = cos(r.y); s = sin(r.y);
                return float3(v.x * c + v.z * s, v.y, -v.x * s + v.z * c);
            }

            // LyricMotion.Helix
            float3 Helix(float3 move, float radius, float strength, float turns, float progress)
            {
                float3 axis = dot(move, move) > 1e-8 ? normalize(move) : float3(0, 0, 1);
                float3 refAxis = abs(axis.y) < .99 ? float3(0, 1, 0) : float3(1, 0, 0);
                float3 side = normalize(cross(axis, refAxis));
                float3 lift = cross(axis, side);
                float angle = progress * turns * 6.283185307179586;
                float orbit = radius * strength;
                return move * progress + (side * (cos(angle) - 1) + lift * sin(angle)) * orbit;
            }

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                // ---- glyph data (LyricGpuFormat texel table) ----
                float id = v.tile.z;
                float4 t0 = Texel(id, 0), t1 = Texel(id, 1), t2 = Texel(id, 2), t3 = Texel(id, 3), t4 = Texel(id, 4), t5 = Texel(id, 5);
                float4 t6 = Texel(id, 6), t7 = Texel(id, 7), t8 = Texel(id, 8), t9 = Texel(id, 9), t10 = Texel(id, 10), t11 = Texel(id, 11);
                float3 rest = t0.xyz;      float scatterDist = t0.w;
                float3 baseScale = t1.xyz; float character = t1.w;
                float gStart = t2.x, gEnd = t2.y, gEnter = t2.z, gScatterTime = t2.w;
                float3 rotation = t3.xyz;  int entrance = (int)(t3.w + .5);
                float3 move = t4.xyz;      int path = (int)(t4.w + .5);
                float3 exitDirection = t5.xyz; int exitId = (int)(t5.w + .5);
                float radius = t6.x, turns = t6.y, pathStrength = t6.z, entryDistance = t6.w;
                float drift = t7.x, jitter = t7.y, frequency = t7.z; int flags = (int)(t7.w + .5);
                float3 pathRotation = t8.xyz; float lineIndex = t8.w;
                float3 trackOffset = t9.xyz; float trackScale = t9.w;
                bool assembleOnEnter = (flags & 1) != 0, scatterWithExit = (flags & 2) != 0;

                // ---- LyricGpuEval.Evaluate (== LyricTimelineBuilder.Evaluate, supported subset) ----
                float time = min(_SongTime, gEnd + gScatterTime);
                float age = time - gStart;
                float enter = min(gEnter, gEnd - gStart);
                float intro = saturate(age / enter);
                float ease = 1 - pow(1 - intro, 3);
                float scatterExit = saturate((time - gEnd) / gScatterTime);
                float progress = saturate(age / (gEnd - gStart));
                float3 p = rest + move * progress;
                if (path == 2 || path == 3)
                {
                    float a = progress * turns * 6.283185307179586;
                    float3 route = float3(sin(a) * radius, (cos(a) - 1) * radius, path == 3 ? progress * move.z : 0);
                    p = rest + RotateEuler(pathRotation, route) + (path == 2 ? move * progress : float3(move.xy, 0) * progress);
                }
                else if (path == 4) p = rest + Helix(move, radius, pathStrength, turns, progress);
                float3 euler = rotation; float scale = 1;
                if (entrance == 0) p.y -= .3 * (1 - ease);
                else if (entrance == 1) p.x -= .5 * (1 - ease);
                else if (entrance == 2) { euler.z += (1 - ease) * 70; scale = .2 + .8 * ease; }
                else if (entrance == 4) { p.z += (1 - ease) * .8; scale = .05 + .95 * ease; }
                else if (entrance == 5) p.y += .5 * (1 - ease);
                else if (entrance == 6) p.x += .5 * (1 - ease);
                else if (entrance == 7)
                {
                    float bounce = intro == 1 ? 1 : 1 - pow(2.0, -8 * intro) * cos(intro * 3.141592653589793 * 3);
                    scale = max(.05, bounce); p.y -= .2 * (1 - bounce);
                }
                else if (entrance == 8)
                {
                    float3 random = Direction(character + lineIndex * 137);
                    p += random * entryDistance * (1 - ease); euler += random * 170 * (1 - ease);
                }
                else if (entrance == 12) euler += float3(80, 130, 40) * (1 - ease);
                p.y += sin(max(0, age) * 2 + character * .6) * drift * intro;
                float phase = max(0, age) * max(.1, frequency) * 6.283185307179586 + character * 1.7;
                p += float3(sin(phase), sin(phase * 1.31), sin(phase * .79)) * jitter * intro;
                float opacity = age < 0 ? 0 : intro;
                if (exitId != 0)
                {
                    if (!scatterWithExit) opacity *= 1 - scatterExit;
                    if (exitId == 2) scale *= 1 - scatterExit;
                    else if (exitId == 3) p.y += scatterExit * .7;
                    else if (exitId == 4) p.y -= scatterExit * scatterExit * .8;
                    else if (exitId == 5) { euler.z += scatterExit * 180; scale *= 1 - scatterExit; }
                    else if (exitId == 6) { p.z += scatterExit * 1.2; scale *= 1 - scatterExit * .9; }
                    else if (exitId == 7) p.x += scatterExit * .8;
                    else if (exitId == 8) p.x -= scatterExit * .8;
                    else if (exitId == 9) p += exitDirection * scatterExit;
                }
                float scatter = max(assembleOnEnter ? 1 - ease : 0, (exitId == 0 || scatterWithExit) ? scatterExit : 0);
                // GPU-only mid-life "scatter -> rebuild" burst: pieces fly out and come back, the glyph stays visible.
                float burst = t11.y > 0 ? sin(3.141592653589793 * saturate((time - t11.x) / t11.y)) : 0;

                // ---- glow (D3B-1): only when the data texture carries texels 12..17 ----
                float4 g0 = float4(0, 1, 1, 0), g1 = float4(0, 1, 0, 0), g2 = float4(1, 1, 1, 0), g3 = float4(0, 0, 0, 0), g4 = float4(0, .4, 1, 1), g5 = float4(0, 0, 0, 0);
                bool wide = _GlyphData_TexelSize.z > 12.5;
                if (wide)
                {
                    g0 = VisData(id, 12); g1 = VisData(id, 13); g2 = VisData(id, 14); g3 = VisData(id, 15); g4 = VisData(id, 16); g5 = VisData(id, 17);
                }
                float2 glow = float2(0, 1);   // x = halo strength, y = core gain
                if (wide) glow = GlowEnvelope(time, age, intro, gStart, gEnd, enter, gScatterTime, g0, g3, g4, t10.a);

                // ---- fade (fragment alpha of CharacterScatter: coverage * colour.a * opacity * (1 - scatter)) ----
                float alpha = opacity * (1 - saturate(scatter)) * t10.a;
                if (_SongTime < 0 || !(alpha > .0001 || glow.x > .0001))
                {
                    // not visible: move every vertex outside the clip volume so no fragment work is done
                    o.pos = float4(2, 2, 2, 1);
                    o.uv = v.uv; o.color = float4(0, 0, 0, 0);
                    o.glyphPos = float4(0, 0, 1, 1); o.glow0 = float4(0, 0, 1, 0); o.glow1 = float4(1, 0, 0, 0); o.outline = float4(0, 0, 0, 0); o.axes = float4(0, 0, 0, 0);
                    return o;
                }

                // ---- CharacterScatter.shader vert(): tile scatter in mesh units ----
                float s = saturate(max(scatter, burst));
                float3 q = v.vertex.xyz;
                q.xy = v.tile.xy + (q.xy - v.tile.xy) * (1 - s * .92);
                q += v.seed * scatterDist * s;
                q.y -= s * s * scatterDist * .35;

                // ---- Transform of the legacy glyph object: scale -> rotate -> translate, then the track transform ----
                q *= baseScale * scale;
                q = RotateEuler(euler, q) + p;
                q = trackOffset + q * trackScale;

                o.pos = UnityObjectToClipPos(float4(q, 1));
                o.uv = v.uv;
                o.color = float4(t10.rgb, alpha);
                // g4.zw = ink size (em). The raw mesh vertex (before the tile scatter) gives the position inside the glyph rectangle.
                o.glyphPos = float4(v.vertex.xy / max(g4.zw, 1e-4) + .5, 1 / max(g4.zw, 1e-4));
                o.glow0 = float4(glow.x, g0.w, glow.y, g1.x);
                o.glow1 = float4(g1.y, g1.z, g1.w, wide ? 1 : 0);
                o.outline = float4(g2.xyz, 0);
                o.axes = float4(g5.xy, g5.zw);
                return o;
            }

            // One tap of the glyph coverage at `d` (em) around this pixel. Zero outside the glyph rectangle, and the uv is clamped to it,
            // so neither the padding nor a neighbouring glyph of the atlas is ever sampled into the glow.
            float GlyphA(v2f i, float2 d, float lod)
            {
                float2 q = i.glyphPos.xy + d * i.glyphPos.zw;
                float2 qc = saturate(q);
                float inside = step(0, q.x) * step(q.x, 1) * step(0, q.y) * step(q.y, 1);
                float2 u = i.uv + i.axes.xy * (qc.x - i.glyphPos.x) + i.axes.zw * (qc.y - i.glyphPos.y);
                return inside * tex2Dlod(_MainTex, float4(u, 0, lod)).a;
            }

            // Near field of the halo (D3B-1.1): a dense, area-uniform disc of NEAR_TAPS taps (golden-angle spiral, tap k at radius rn * sqrt(u), u = (k + .5) / N),
            // weighted (1 - u)^2 so the kernel falls smoothly to 0 at rn. Equal area per tap = no rings; the small radius keeps the spacing (~0.4 rn) near the 1 px
            // of the bilinear fetch, so a thin stroke is not undersampled. LyricGlowEval.NearBlur is the CPU twin.
            float NearBlur(v2f i, float rn)
            {
                float sum = 0, wsum = 0;
                for (int k = 0; k < NEAR_TAPS; k++)
                {
                    float u = (k + .5) / NEAR_TAPS;
                    float a = k * 2.399963229728653;
                    float w = (1 - u) * (1 - u);
                    sum += w * GlyphA(i, float2(cos(a), sin(a)) * (rn * sqrt(u)), 0);
                    wsum += w;
                }
                return sum / wsum;
            }

            // Far field: no sampling at all. A compact elliptical bump centred on the glyph rectangle that reaches exactly haloWidth beyond it, (1 - t^2)^2,
            // so the wide part of the halo is analytic and smooth (and cannot show rings or dots however wide it is). LyricGlowEval.FarCloud.
            float FarCloud(v2f i, float haloWidth)
            {
                float2 e = (i.glyphPos.xy - .5) / i.glyphPos.zw;
                float2 semi = .5 / i.glyphPos.zw + haloWidth;
                float2 q = e / semi;
                return pow(1 - saturate(dot(q, q)), 2);
            }

            // LyricGlowEval.HaloShape
            float HaloShape(float blur) { float t = saturate(blur / .5); return t * t * (3 - 2 * t); }

            float4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                if (i.glow1.w < .5)
                {
                    // legacy drawing (data texture without texels 12..17)
                    float a = tex2D(_MainTex, i.uv).a * i.color.a;
                    clip(a - .003);
                    return float4(i.color.rgb * a, a);
                }

                // ---- LyricGlowEval.Compose ----
                float cover = GlyphA(i, float2(0, 0), 0);
                float haloWidth = i.glow0.y;
                bool halo = i.glow0.x > 0 && haloWidth > 0;
                bool outlined = i.glow1.z > 1.5 && i.glow1.y > 0;
                float blur = 0, cloud = 0, band = 0;
                if (halo)
                {
                    blur = NearBlur(i, min(haloWidth, NEAR_RADIUS));
                    cloud = FarCloud(i, haloWidth) * FAR_MASS;
                }
                if (outlined)
                {
                    // inner band: where a point `outlineWidth` away (any direction) is outside the glyph. Drawn inside the edge, so the glyph never grows.
                    float er = 1;
                    for (int k = 0; k < 8; k++)
                    {
                        float a = k * .7853981633974483;
                        er = min(er, GlyphA(i, float2(cos(a), sin(a)) * i.glow1.y, 0));
                        er = min(er, GlyphA(i, float2(cos(a + .39269908), sin(a + .39269908)) * i.glow1.y * .5, 0));
                    }
                    band = cover * (1 - er);
                }
                float fillCover = outlined ? cover * lerp(i.glow1.x, 1, band) : cover * i.glow1.x;
                float gain = i.glow0.z;
                float3 body = lerp(i.color.rgb * gain, gain.xxx, i.glow0.w);
                if (outlined) body = lerp(body, i.outline.rgb * gain, band);
                float fillA = fillCover * i.color.a;
                float haloA = halo ? min((1 - (1 - HaloShape(blur)) * (1 - cloud)) * i.glow0.x, 2) * (1 - fillCover) : 0;
                clip(max(fillA, haloA) - .003);
                return float4(body * fillA + i.color.rgb * haloA, saturate(fillA + haloA * HALO_ALPHA));
            }
            ENDCG
        }
    }
    Fallback Off
}
