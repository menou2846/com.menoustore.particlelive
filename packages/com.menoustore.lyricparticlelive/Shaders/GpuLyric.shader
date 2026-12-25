Shader "LyricParticleLive/GPU Lyric (PoC)"
{
    // Phase B1 PoC: one Mesh / one Material draws every glyph of a performance.
    // Per-glyph values live in _GlyphData (RGBAFloat, width 12, one row per glyph, see LyricGpuFormat) and the vertex only carries
    // the glyph id. vert() follows LyricGpuEval (C#) function by function, which in turn mirrors LyricTimelineBuilder.Evaluate
    // (motion / entrance / exit) and CharacterScatter.shader (tile scatter). Plain vertex + fragment, no compute / geometry shader.
    // 3.0 Motion Engine 2.0: free 3D fly-in (entrance 14), entrance / exit easing and a mid-hold emphasis pulse come from 4 extra texels at the end of
    // the row, present only in groups that use them (see LyricGpuFormat.MotionTexels). A texture without them is evaluated exactly as before.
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
            static const float FAR_MASS = .35;     // LyricVisualParams.FarMass (legacy far cloud strength)
            static const float HDR_KNEE = 6;       // LyricVisualParams.HdrKnee
            static const float HDR_CAP = 10;        // LyricVisualParams.HdrCap
            static const float WHITE_HDR = .6;     // LyricVisualParams.WhiteHdr
            static const float FLASH_CORE = .9;    // LyricVisualParams.FlashCore
            static const float SPARKLE_GAIN = 2.6; // LyricVisualParams.SparkleGain
            static const float SPARK_TINT = .55;   // LyricVisualParams.SparkleTint
            static const float SPARK_FAR = .25;    // LyricVisualParams.SparkleFarWeight
            static const float EMIT_WHITE = .35;   // LyricVisualParams.EmitWhite
            static const float EMIT_FADE = .55;    // LyricVisualParams.EmitFadeStart
            static const float STATE_SIZE = .035;  // LyricVisualParams.StateDustMinSize (em)
            static const float BURST_CHARGE = .3;  // LyricVisualParams.BurstCharge (s)
            static const float PROX_RADIUS = .05;  // LyricVisualParams.ProximityRadius (em)
            static const float NEAR_RADIUS = .07;  // LyricVisualParams.NearRadius (em)
            static const float SPARK_CELL = .14;   // LyricVisualParams.SparkleCell (em)
            static const float SPARK_DENSITY = .45; // LyricVisualParams.SparkleDensity
            static const float MIST_FREQ = 3.2;    // LyricVisualParams.MistFreq
            static const float DISS_FREQ = 9;      // LyricVisualParams.DissolveFreq
            static const float RIM_W = .12;        // LyricVisualParams.RimWidth (em): D3B-3.2 narrow HDR rim hugging the strokes
            static const float RIM_STATE = 3.0;    // LyricVisualParams.RimState: x the emitted state energy (arrive / burst / exit / flash)
            static const float RIM_STATIC = 1.2;   // LyricVisualParams.RimStatic: x (core gain - 1) while the glyph glows (per-character differences)
            static const float RIM_AURA = 1.0;     // LyricVisualParams.RimAura: brightness of the soft aura (display level)
            static const float RIM_WHITE = .25;     // LyricVisualParams.RimWhite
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
                float4 glow1 : TEXCOORD4;      // x = fill opacity, y = outline width (em), z = style (0 normal, 1 glow, 2 outline, 3 both), w = 0 without glow data, else 1 + the quad padding (em)
                float4 outline : TEXCOORD5;    // rgb = outline colour, w = per-glyph noise seed
                float4 axes : TEXCOORD6;       // atlas uv per unit of the glyph rectangle: xy = along x, zw = along y
                float4 dust0 : TEXCOORD7;      // D3B-2: x = sparkle amplitude (amount x glow window), y = sparkle size (em), z = twinkle speed, w = dissolve progress (0 alive .. 1 gone)
                float4 dust1 : TEXCOORD8;      // x = dissolve amount, y = dissolve edge width, z = dust rise (em), w = mist
                float4 dust2 : TEXCOORD9;      // D3B-3: x = arrival (1 - intro), y = burst (0..1), z = state dust amount, w = emitted state energy (HDR, additive)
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

            // LyricGlowEval.Envelope: glow strength (x), core gain (y), glow window (z, drives the sparkles), emitted state energy (w) at the pose time. Deterministic in (glyph, _SongTime).
            float4 GlowEnvelope(float time, float age, float intro, float gStart, float gEnd, float gEnter, float gScatterTime, float4 g0, float4 g3, float4 g4, float alphaBase, float4 b0, float4 t11, float scatterExit)
            {
                float fin = saturate((time - (gStart + g3.x)) / max(g3.y, 1e-4));
                float fout = 1 - saturate((time - (gEnd + g3.z)) / max(g3.w, 1e-4));
                float fa = saturate((age - gEnter) / max(g4.y, 1e-4));
                float flash = g4.x * intro * (1 - fa) * (1 - fa);
                float live = _SongTime < gEnd + gScatterTime ? 1 : 0;
                // LyricGlowEval.StateEnergy / Envelope.emit: HDR energy that follows the glyph's state (arrive / burst / exit), emitted additively (w)
                float burstE = 0;
                float arrive = pow(max(1 - intro, 0), .6) * smoothstep(0, .15, intro);
                if (t11.y > 0)
                {
                    float c = saturate((time - (t11.x - BURST_CHARGE)) / BURST_CHARGE), d = 1 - saturate((time - t11.x) / t11.y);
                    burstE = time < t11.x ? c * c : pow(d, 1.5);
                }
                float exitD = 1 - scatterExit;
                float energy = b0.x * arrive + b0.y * burstE + b0.z * pow(max(exitD, 0), 1.2) * saturate(scatterExit * 6);
                energy *= 1 - smoothstep(0, 1, saturate((scatterExit - EMIT_FADE) / (1 - EMIT_FADE)));   // emitted, not a gain on the body: the exit alpha does not dim it
                return float4((g0.x * fin * fout + flash) * g0.z * live * alphaBase, g0.y + flash * FLASH_CORE, fin * fout * live * alphaBase, energy * live * alphaBase);
            }

            // LyricMotion.EnterEase / ExitEase (Motion Engine 2.0). id 0 is the expression the shader always used.
            float EnterEase(int id, float t)
            {
                if (id == 1) return t * t;
                if (id == 3) return t * t * (3 - 2 * t);
                if (id == 4) return t;
                if (id == 5) { float u = t - 1; return 1 + 2.70158 * u * u * u + 1.70158 * u * u; }
                if (id == 6) return 1 - abs(cos(t * 7.853981633974483)) * (1 - t) * (1 - t) * (1 - t);
                return 1 - pow(1 - t, 3);
            }
            float ExitEase(int id, float t)
            {
                if (id == 1) return t * t;
                if (id == 2) return 1 - (1 - t) * (1 - t);
                if (id == 3) return t * t * (3 - 2 * t);
                return t;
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
                // ---- glow (D3B-1) / sparkle, dissolve, mist (D3B-2): only when the data texture carries texels 12..17 / 18..19 ----
                float4 g0 = float4(0, 1, 1, 0), g1 = float4(0, 1, 0, 0), g2 = float4(1, 1, 1, 0), g3 = float4(0, 0, 0, 0), g4 = float4(0, .4, 1, 1), g5 = float4(0, 0, 0, 0);
                float4 d0 = float4(0, .02, 1, .25), d1 = float4(0, .18, .3, 0);
                // Motion Engine 2.0: 4 more texels at the end of the row make the texture 16 / 22 / 24 / 25 wide (LyricGpuFormat.MotionTexels); baseW = the width without them
                float dataW = _GlyphData_TexelSize.z;
                bool motion2 = dataW > 21.5 || abs(dataW - 16) < .5;
                float baseW = motion2 ? dataW - 4 : dataW;
                float4 m0 = float4(0, 0, 0, 0), m1 = float4(0, 0, 1, 0), m2 = float4(0, 0, 0, 1);
                if (motion2) { m0 = VisData(id, baseW); m1 = VisData(id, baseW + 1); m2 = VisData(id, baseW + 2); }
                float easePack = m0.w + .5;
                int exitEaseId = (int)(easePack * .125), enterEaseId = (int)(easePack - floor(easePack * .125) * 8);
                bool wide = baseW > 12.5;
                bool dusty = baseW > 18.5;
                bool boosty = baseW > 20.5;
                float4 b0 = float4(0, 0, 0, 0);
                if (wide)
                {
                    g0 = VisData(id, 12); g1 = VisData(id, 13); g2 = VisData(id, 14); g3 = VisData(id, 15); g4 = VisData(id, 16); g5 = VisData(id, 17);
                }
                if (dusty)
                {
                    d0 = VisData(id, 18); d1 = VisData(id, 19);
                }
                if (boosty) b0 = VisData(id, 20);
                bool dissolving = dusty && d1.x > 0;   // the fragment melts the glyph in place; no exit fade / tile scatter

                // ---- LyricGpuEval.Evaluate (== LyricTimelineBuilder.Evaluate, supported subset) ----
                float time = min(_SongTime, gEnd + gScatterTime);
                float age = time - gStart;
                float enter = min(gEnter, gEnd - gStart);
                float intro = saturate(age / enter);
                float ease = EnterEase(enterEaseId, intro);
                float scatterExit = saturate((time - gEnd) / gScatterTime);
                float ex = ExitEase(exitEaseId, scatterExit);   // the exit MOTION may be eased; fade and tile scatter stay linear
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
                else if (entrance == 14) { p += m0.xyz * (1 - ease); euler += m2.xyz * (1 - ease); scale = max(.01, m2.w + (1 - m2.w) * ease); }
                if (m1.y > 0) scale *= 1 + (m1.z - 1) * sin(3.141592653589793 * saturate((time - m1.x) / m1.y));
                p.y += sin(max(0, age) * 2 + character * .6) * drift * intro;
                float phase = max(0, age) * max(.1, frequency) * 6.283185307179586 + character * 1.7;
                p += float3(sin(phase), sin(phase * 1.31), sin(phase * .79)) * jitter * intro;
                float opacity = age < 0 ? 0 : intro;
                float dissolveT = dissolving ? saturate((time - gEnd) / gScatterTime) : 0;
                if (exitId != 0)
                {
                    if (!scatterWithExit && !dissolving) opacity *= 1 - scatterExit;
                    if (exitId == 2) scale *= 1 - ex;
                    else if (exitId == 3) p.y += ex * .7;
                    else if (exitId == 4) p.y -= ex * ex * .8;
                    else if (exitId == 5) { euler.z += ex * 180; scale *= 1 - ex; }
                    else if (exitId == 6) { p.z += ex * 1.2; scale *= 1 - ex * .9; }
                    else if (exitId == 7) p.x += ex * .8;
                    else if (exitId == 8) p.x -= ex * .8;
                    else if (exitId == 9) p += exitDirection * ex;
                }
                if (dissolving && _SongTime >= gEnd + gScatterTime) opacity = 0;
                float scatter = max(assembleOnEnter ? 1 - ease : 0, ((exitId == 0 || scatterWithExit) && !dissolving) ? scatterExit : 0);
                // GPU-only mid-life "scatter -> rebuild" burst: pieces fly out and come back, the glyph stays visible.
                float burst = t11.y > 0 ? sin(3.141592653589793 * saturate((time - t11.x) / t11.y)) : 0;

                float4 glow = float4(0, 1, 0, 0);   // x = halo strength, y = core gain, z = glow window, w = emitted state energy
                if (wide) glow = GlowEnvelope(time, age, intro, gStart, gEnd, enter, gScatterTime, g0, g3, g4, t10.a, b0, t11, scatterExit);

                // ---- fade (fragment alpha of CharacterScatter: coverage * colour.a * opacity * (1 - scatter)) ----
                float alpha = opacity * (1 - saturate(scatter)) * t10.a;
                float follow = dissolving ? pow(1 - dissolveT, 1.5) : 1;   // LyricGlowEval.DissolveFollow: halo and sparkles shrink with the melting body
                glow.x *= follow;
                float sparkleAmp = dusty ? d0.x * glow.z * follow : 0;
                if (_SongTime < 0 || !(alpha > .0001 || glow.x > .0001 || sparkleAmp > .0001 || glow.w > .0001))
                {
                    // not visible: move every vertex outside the clip volume so no fragment work is done
                    o.pos = float4(2, 2, 2, 1);
                    o.uv = v.uv; o.color = float4(0, 0, 0, 0);
                    o.glyphPos = float4(0, 0, 1, 1); o.glow0 = float4(0, 0, 1, 0); o.glow1 = float4(1, 0, 0, 0); o.outline = float4(0, 0, 0, 0); o.axes = float4(0, 0, 0, 0); o.dust0 = float4(0, 0, 0, 0); o.dust1 = float4(0, 0, 0, 0); o.dust2 = float4(0, 0, 0, 0);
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
                o.glow1 = float4(g1.y, g1.z, g1.w, wide ? 1 + g2.w : 0);   // w = 1 + quad padding (em)
                o.outline = float4(g2.xyz, frac(id * .618034) * 100);
                o.axes = float4(g5.xy, g5.zw);
                o.dust0 = float4(sparkleAmp, d0.y, d0.z, scatterExit);   // w = exit progress (also the dissolve progress)
                o.dust1 = float4(d1.x, d1.y, d1.z, d1.w);
                o.dust2 = float4(1 - intro, burst, b0.w, glow.w);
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

            // ---- D3B-2: sparkle / dissolve / mist. All procedural, per pixel, time = _SongTime; LyricGlowEval has the CPU twins. ----

            // LyricGlowEval.Hash22 (sine-free hash, same arithmetic)
            float2 Hash22(float2 p)
            {
                float3 p3 = frac(float3(p.x, p.y, p.x) * float3(.1031, .1030, .0973));
                p3 += dot(p3, p3.yzx + 33.33);
                return frac((p3.xx + p3.yz) * p3.zy);
            }

            // LyricGlowEval.ValueNoise
            float ValueNoise(float2 p)
            {
                float2 ip = floor(p), fp = frac(p);
                fp = fp * fp * (3 - 2 * fp);
                float a = Hash22(ip).x, b = Hash22(ip + float2(1, 0)).x, c = Hash22(ip + float2(0, 1)).x, d = Hash22(ip + float2(1, 1)).x;
                return lerp(lerp(a, b, fp.x), lerp(c, d, fp.x), fp.y);
            }

            // LyricGlowEval.Sparkle: one cell lookup, a star (soft dot + thin cross) with its own twinkle phase.
            float Sparkle(float2 pe, float time, float seed, float amount, float size, float speed, float rise)
            {
                float2 g = float2(pe.x / SPARK_CELL + seed, (pe.y - rise) / SPARK_CELL + seed * .731);
                float2 cellId = floor(g);
                float2 h01 = Hash22(cellId), h23 = Hash22(cellId + float2(17.3, 5.1));
                if (!(h23.x < amount * SPARK_DENSITY)) return 0;
                float2 dp = (g - cellId - (.2 + .6 * h01)) * SPARK_CELL;
                float tw = saturate(.5 + .5 * sin(time * speed * 6.283185307179586 + h23.y * 6.283185307179586));
                tw = tw * tw * tw;
                float d = length(dp), m = min(abs(dp.x), abs(dp.y));
                float dt = saturate(1 - d / size); dt *= dt;
                float arm = saturate(1 - m / (size * .15)) * saturate(1 - d / (size * 3));
                return saturate(dt + .7 * arm) * tw;
            }

            // LyricGlowEval.SparkleRegion: the compact bump of FarCloud with the sparkle reach, opened so the whole glyph rectangle is covered
            float SparkleRegion(v2f i, float reach)
            {
                float c = FarCloud(i, reach), t = saturate(c / .35);
                return t * t * (3 - 2 * t);
            }

            // LyricGlowEval.HdrGain (D3B-2.1): identical up to the knee, then a soft shoulder towards the cap
            float HdrGain(float g)
            {
                float room = HDR_CAP - HDR_KNEE;
                return g <= HDR_KNEE ? g : HDR_KNEE + room * (1 - exp(-(g - HDR_KNEE) / room));
            }

            // LyricGlowEval.SparkleWeight: stars gather near the strokes (4 taps of coverage around the pixel)
            float SparkleWeight(v2f i, float region, float cover)
            {
                float prox = saturate(max(cover, .5 * (GlyphA(i, float2(PROX_RADIUS, 0), 0) + GlyphA(i, float2(-PROX_RADIUS, 0), 0) + GlyphA(i, float2(0, PROX_RADIUS), 0) + GlyphA(i, float2(0, -PROX_RADIUS), 0))));
                return region * (SPARK_FAR + (1 - SPARK_FAR) * prox);
            }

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
                // 3.0 (LyricGlowEval.PackStyle): the style word also carries the edge sharpness and the body brightness limit. Plain style ids decode to 0 / 0 = the previous drawing.
                float styleRaw = i.glow1.z + .0005, styleId = floor(styleRaw);
                float packQ = floor((styleRaw - styleId) * 256);
                float sharpQ = floor(packQ / 16);
                float sharpK = sharpQ / 15, bodyCap = (packQ - sharpQ * 16) * .25;
                float coverW = max(fwidth(cover), 1e-4);
                if (sharpK > 0)
                {
                    // Magnified glyph: the bilinear atlas gives a wide soft edge. Re-threshold it to about one screen pixel; thin strokes that never reach 0.5 keep
                    // their own (slightly tightened) coverage instead of disappearing. Minified text has a large coverW and stays as it is.
                    float hard = saturate((cover - .5) / coverW + .5);
                    cover = lerp(cover, max(hard, cover * smoothstep(0, .5, cover)), sharpK);
                }
                // glow data word (LyricGlowEval.PackPadFar): floor = far cloud code (0 = legacy strength), fraction / .99 = quad padding in em
                float pk = i.glow1.w - 1 + .005;
                float farCode = floor(pk);
                float pad = max(0, (pk - .005 - farCode) / .99);
                float farMass = farCode < 1 ? FAR_MASS : (farCode - 1) / 100;
                float2 pe = (i.glyphPos.xy - .5) / i.glyphPos.zw;       // em from the glyph centre
                float seed = i.outline.w;
                float coverRaw = cover;   // coverage before a dissolve threshold: the D3B-3.2 rim must not fill the holes of a melting glyph
                float dT = i.dust0.w, rim = 0;
                if (i.dust1.x > 0 && dT > 0)
                {
                    // dissolve: the glyph melts through a noise threshold; the rim of the melting edge glows (LyricGlowEval.DissolveAlive / DissolveRim)
                    float noise = saturate((ValueNoise(pe * DISS_FREQ + seed) - .2) / .6);
                    float alive = saturate((noise - (dT * (1 + i.dust1.y) - i.dust1.y)) / i.dust1.y);
                    rim = alive * (1 - alive) * 4;
                    cover *= alive;
                }
                float haloWidth = i.glow0.y;
                bool halo = i.glow0.x > 0 && haloWidth > 0;
                bool outlined = styleId > 1.5 && i.glow1.y > 0;
                float blur = 0, cloud = 0, band = 0;
                if (halo)
                {
                    blur = NearBlur(i, min(haloWidth, NEAR_RADIUS));
                    cloud = FarCloud(i, haloWidth) * farMass;
                    // mist: slow value noise makes the wide halo patchy instead of a round plate (LyricGlowEval.MistFactor)
                    if (i.dust1.w > 0) cloud *= 1 + (saturate(ValueNoise(float2(pe.x * MIST_FREQ + _SongTime * .07 + seed, pe.y * MIST_FREQ - _SongTime * .05 + seed * .37)) * 2) - 1) * i.dust1.w;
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
                float gain = HdrGain(i.glow0.z);
                float whiteLevel = 1 + (gain - 1) * WHITE_HDR;   // the white core takes only part of the extra energy: a coloured glyph keeps its hue under Bloom
                float3 body = lerp(i.color.rgb * gain, whiteLevel.xxx, i.glow0.w);
                if (outlined) body = lerp(body, i.outline.rgb * gain, band);
                if (bodyCap > 0) body *= min(1, bodyCap / max(max(body.r, max(body.g, body.b)), 1e-4));   // readable core: the stroke stays below the Bloom's reach, the halo carries the light
                float fillA = fillCover * i.color.a;
                float haloA = halo ? min((1 - (1 - HaloShape(blur)) * (1 - cloud)) * i.glow0.x, 2) * (1 - fillCover) : 0;
                // emitted state energy (D3B-3.1): additive light from the glyph's own coverage, independent of the entrance / exit alpha, tinted towards white
                float3 emitRgb = lerp(i.color.rgb, float3(1, 1, 1), EMIT_WHITE) * (HdrGain(i.dust2.w) * fillCover);
                float3 light = body * fillA + i.color.rgb * haloA + emitRgb;
                float lightA = fillA + haloA * HALO_ALPHA + fillCover * saturate(i.dust2.w) * HALO_ALPHA;
                // D3B-3.2 narrow HDR rim: a band of RIM_W (em) that hugs the strokes (the existing near-field blur, area-uniform taps, no far cloud). It carries the emitted state energy
                // (gathering / burst / scatter / flash) and the static core gain above 1, so Bloom gets AREA to work with (a bare thin stroke saturates to white and blooms very little).
                float rimIn = i.dust2.w * RIM_STATE + (halo ? max(0, gain - 1) * RIM_STATIC * saturate(i.glow0.x) : 0);
                if (i.dust1.x > 0) rimIn *= pow(saturate(1 - dT * 2.2), 2);   // a melting glyph: the rim is gone early (no ghost outline of the melted body)
                float rimLight = 0;
                if (rimIn > .01)
                {
                    float rb = NearBlur(i, RIM_W);
                    // a soft aura (<= RIM_AURA, a coloured gradient that is visible without Bloom) plus a hot edge (the HDR excess, sharper) that feeds the Bloom
                    float sh = smoothstep(0, .65, rb);
                    float e = HdrGain(rimIn);
                    float aura = min(e, RIM_AURA) * sh;
                    float hot = max(0, e - RIM_AURA) * pow(sh, 3);
                    rimLight = sh * (1 - coverRaw);
                    light += lerp(i.color.rgb, float3(1, 1, 1), RIM_WHITE) * ((aura + hot) * (1 - coverRaw));
                    lightA += rimLight * saturate(rimIn) * HALO_ALPHA;
                }
                // dissolve rim: the melting edge glows in the glyph colour
                float rimA = rim * i.dust1.x * cover * i.color.a;
                light += i.color.rgb * gain * rimA; lightA += rimA * HALO_ALPHA;
                // sparkles (over and around the glyph) and the dust of the dissolve (rising, strongest mid-melt), tinted towards white
                float sp = 0;
                if (i.dust0.x > 0)
                    sp += Sparkle(pe, _SongTime, seed, i.dust0.x, i.dust0.y, i.dust0.z, 0) * SparkleWeight(i, SparkleRegion(i, pad), cover) * SPARKLE_GAIN;
                if (i.dust1.x > 0 && dT > 0)
                    sp += Sparkle(pe, _SongTime, seed + 3.7, .8, i.dust0.y, 1.7, i.dust1.z * dT) * SparkleWeight(i, SparkleRegion(i, pad), cover) * 4 * dT * (1 - dT) * i.dust1.x * i.color.a * SPARKLE_GAIN;
                if (i.dust2.z > 0)
                {
                    // state dust (D3B-3): stars flow in while the glyph gathers, fly out on the burst and while it scatters (not for a dissolving glyph: it has its own dust)
                    float w0 = SparkleRegion(i, pad) * SPARKLE_GAIN;   // region only: the stars may start far from the strokes
                    float sz = max(i.dust0.y, STATE_SIZE);
                    float ar = i.dust2.x, bu = i.dust2.y, ex = dT;
                    if (ar > 0 && ar < 1) sp += Sparkle(pe * (1 - ar * .55), _SongTime, seed + 7.1, i.dust2.z, sz, 1.7, 0) * w0 * 4 * ar * (1 - ar);
                    if (bu > 0) sp += Sparkle(pe * (1 - bu * .5), _SongTime, seed + 11.3, i.dust2.z, sz, 1.7, 0) * w0 * bu;
                    if (ex > 0 && ex < 1 && i.dust1.x <= 0) sp += Sparkle(pe * (1 - ex * .5), _SongTime, seed + 13.9, i.dust2.z, sz, 1.7, 0) * w0 * 4 * ex * (1 - ex);
                }
                if (sp > 0)
                {
                    sp *= 1 - fillCover * .5;   // keep the glyph readable: half as strong right on top of the body
                    light += lerp(i.color.rgb, float3(1, 1, 1), SPARK_TINT) * sp; lightA += sp * HALO_ALPHA;
                }
                clip(max(max(max(fillA, haloA), max(rimA, sp)), max(fillCover * saturate(i.dust2.w), rimLight * saturate(rimIn))) - .003);
                return float4(light, saturate(lightA));
            }
            ENDCG
        }
    }
    Fallback Off
}
