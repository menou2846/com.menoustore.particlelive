Shader "LyricParticleLive/Spatial FX (D1)"
{
    // Phase D1: ONE mesh / ONE material / ONE renderer draws every Spatial FX event (ripple, magic circle) of an output.
    // Per-event values live in the vertex data (see LyricSpatialFxMeshData): uv0 = disc coordinate, uv1 = (start, duration, type, count),
    // uv2 = (intensity, opacity, motion, expansion), colour = event colour. The only animated value is _SongTime (-1 = hidden).
    // The time envelope and the ripple rings follow LyricSpatialFxEval (C#) formula by formula; the magic circle pattern exists only here.
    // Additive blend: order independent, and visible without Bloom (thick lines + faint disc fill). Plain vertex + fragment, no textures.
    Properties
    {
        _SongTime ("Song time (seconds, -1 = hidden)", Float) = -1
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Cull Off ZWrite Off Blend SrcAlpha One
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            float _SongTime;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
                float4 timing : TEXCOORD1;    // start, duration, type, count
                float4 look : TEXCOORD2;      // intensity, opacity, motion, expansion
                float4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float4 timing : TEXCOORD1;
                float4 look : TEXCOORD2;
                float4 color : TEXCOORD3;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            // LyricSpatialFxEval.Active: start <= time < start + duration. Inactive quads are moved outside the clip volume (no fill cost).
            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                bool active = _SongTime >= 0 && _SongTime >= v.timing.x && _SongTime < v.timing.x + v.timing.y;
                o.pos = active ? UnityObjectToClipPos(v.vertex) : float4(2, 2, 2, 1);
                o.uv = v.uv; o.timing = v.timing; o.look = v.look; o.color = v.color;
                return o;
            }

            float Smooth(float a, float b, float x) { float t = saturate((x - a) / (b - a)); return t * t * (3 - 2 * t); }
            float2 Rot(float2 p, float a) { float c = cos(a), s = sin(a); return float2(p.x * c - p.y * s, p.x * s + p.y * c); }

            // Anti-aliased line of half-width w at distance d. The width never drops below ~1.5 pixels (fw = screen-space change of d),
            // so thin rings stay readable at a distance and without Bloom.
            float Line(float d, float w, float fw) { w = max(w, fw * 1.5); return 1 - smoothstep(w * .5, w + fw, d); }

            // LyricSpatialFxEval.Ring / RippleValue
            float Ripple(float count, float motion, float expansion, float p, float r, float fw)
            {
                float gap = .05 + .1 * saturate(motion), life = 1 - gap * (count - 1), sum = 0;
                for (int i = 0; i < 4; i++)
                {
                    if (i >= count) break;
                    float q = (p - i * gap) / life;
                    if (q < 0 || q > 1) continue;
                    float ease = 1 - (1 - q) * (1 - q);
                    float radius = expansion * ease;
                    float alpha = pow(1 - q, 1.5) * Smooth(0, .1, q);
                    float width = .03 + .03 * q;
                    float d = abs(r - radius);
                    float core = 1 - Smooth(0, max(width, fw * 1.5), d);
                    float halo = .35 * exp(-(d * d) / (width * width * 9));
                    sum += alpha * (core + halo);
                }
                return saturate(sum) * (1 - Smooth(.9, 1, r));
            }

            // Regular n-gon outline of circumradius R (vertices at angles k*b, edge normals at k*b + b/2), turned by rot.
            // Distance to the edge line, faded out beyond the edge segment.
            float Polygon(float2 p, float n, float R, float rot, float fw)
            {
                p = Rot(p, -rot);
                float b = 6.2831853 / n, r = length(p);
                float s = fmod(atan2(p.y, p.x) + 6.2831853, b) - b * .5;   // angle from the nearest edge normal
                float d = abs(r * cos(s) - R * cos(b * .5));
                float halfLen = R * sin(b * .5);
                return Line(d, .012, fw) * (1 - smoothstep(halfLen - fw, halfLen + fw * 2, abs(r * sin(s))));
            }

            // Small disc on each polygon vertex.
            float Dots(float2 p, float n, float R, float rot, float size, float fw)
            {
                p = Rot(p, -rot);
                float b = 6.2831853 / n, r = length(p);
                float s = fmod(atan2(p.y, p.x) + 6.2831853 + b * .5, b) - b * .5;   // angle from the nearest vertex
                return 1 - smoothstep(size * .6, size + fw, length(float2(r * cos(s) - R, r * sin(s))));
            }

            // Magic circle pattern in disc space (radius 1). theta = base rotation; layers turn at different speeds and directions.
            float Circle(float2 uv, float count, float theta, float reveal, float fw)
            {
                float r = length(uv);
                float v = 0;
                v += Line(abs(r - .96), .022, fw);                       // outer ring
                v += Line(abs(r - .88), .010, fw);                       // thin ring
                // tick marks between r .78 and .86, turning with theta
                float2 tp = Rot(uv, -theta);
                float ta = atan2(tp.y, tp.x), ticks = count * 4, tb = 6.2831853 / ticks;
                float tphase = abs(frac((ta + 6.2831853) / tb) - .5) * 2;        // 0 at the middle of a cell, 1 at its border
                float tickOn = 1 - smoothstep(.12, .12 + fw * 12, tphase);       // narrow marks around the tick centres
                v += tickOn * step(.78, r) * step(r, .86) * .8;
                v += Line(abs(r - .74), .008, fw);                       // inner guide ring
                v += Polygon(uv, count, .70, -theta, fw);               // polygon turning against the ticks
                v += Polygon(uv, count, .70, -theta + 3.14159265 / count, fw) * .85;   // counter polygon = star
                v += Dots(uv, count, .70, -theta, .035, fw);            // symbols on the vertices
                v += Line(abs(r - .46), .012, fw);
                // dashed ring turning faster the other way
                float2 dp = Rot(uv, theta * 1.5);
                float da = atan2(dp.y, dp.x), dashes = 16;
                float dashOn = step(frac(da / 6.2831853 * dashes), .55);
                v += Line(abs(r - .36), .016, fw) * dashOn;
                v += Polygon(uv, 3, .30, theta * 2, fw);                // small triangle
                v += 1 - smoothstep(.04, .06 + fw, r);                  // centre dot
                // faint disc fill: keeps the circle readable without Bloom
                v += .10 * (1 - Smooth(.5, 1, r)) + .06 * Smooth(.9, 1, r) * (1 - Smooth(.96, 1, r));
                // reveal sweep (appear): the drawing is uncovered clockwise starting at the top
                float sweep = frac(atan2(uv.x, uv.y) / 6.2831853);
                float mask = reveal >= 1 ? 1 : 1 - smoothstep(reveal - .02, reveal + .02, sweep);
                return saturate(v) * mask * (1 - smoothstep(.97, 1, r));
            }

            float4 frag(v2f i) : SV_Target
            {
                float start = i.timing.x, dur = i.timing.y, type = i.timing.z, count = i.timing.w;
                float intensity = i.look.x, opacity = i.look.y, motion = i.look.z, expansion = i.look.w;
                float age = clamp(_SongTime - start, 0, dur), p = saturate(age / dur);
                float value = 0, gate = opacity;
                if (type < .5)
                {
                    float r = length(i.uv), fw = fwidth(r);
                    value = Ripple(count, motion, expansion, p, r, fw);
                }
                else
                {
                    // LyricSpatialFxEval.CircleTimes / Circle
                    float appear = min(.3 * dur, .6), vanish = min(.3 * dur, .8), sum = appear + vanish;
                    if (sum > dur) { appear *= dur / sum; vanish *= dur / sum; }
                    float a = appear > 0 ? Smooth(0, appear, age) : 1;
                    float vv = vanish > 0 ? 1 - Smooth(dur - vanish, dur, age) : 1;
                    float scale = 1 - expansion * .35 * (1 - a) + expansion * .35 * (1 - vv);
                    float2 uv = i.uv / max(scale, .05);
                    float fw = fwidth(length(uv));
                    value = Circle(uv, count, motion * age * 6.2831853, a, fw);
                    gate *= a * vv;
                }
                float alpha = saturate(value * gate);
                return float4(i.color.rgb * intensity, alpha);
            }
            ENDCG
        }
    }
}
