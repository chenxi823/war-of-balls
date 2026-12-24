Shader "Hidden/StarTide/ParticleTrails"
{
    SubShader
    {
        HLSLINCLUDE
        struct Stroke { float4 ends; float4 style; };
        StructuredBuffer<Stroke> _Strokes;
        ENDHLSL

        Pass
        {
            Cull Off ZWrite Off ZTest Always
            Blend One OneMinusSrcAlpha
            ColorMask RGB
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag

            StructuredBuffer<uint> _Cells;
            int _GridSize;
            float _PixelSize;

            struct Interpolators
            {
                float4 pos : SV_POSITION;
                float2 local : TEXCOORD0;
                nointerpolation float4 shape : TEXCOORD1;
                nointerpolation float4 color : TEXCOORD2;
                float2 uv : TEXCOORD3;
                nointerpolation float team : TEXCOORD4;
            };

            float3 Pigment(float index)
            {
                uint team = (uint)index & 3u;
                float3 tint = team == 0 ? float3(1,.115,.30) :
                              team == 1 ? float3(.12,1,.57) :
                              team == 2 ? float3(.13,.57,1) : float3(1,.69,.14);
                return lerp(tint, 1, frac(index)*.62);
            }

            Interpolators Vert(uint v : SV_VertexID, uint instance : SV_InstanceID)
            {
                Stroke s = _Strokes[instance];
                uint k = v%6;
                float2 corner = float2(k==1 || k==2 || k==4, k==2 || k==4 || k==5);
                float2 ab = s.ends.zw-s.ends.xy;
                float extent = length(ab);
                float2 dir = extent > 1e-8 ? ab/extent : float2(1,0);
                float radius = abs(s.style.y);
                float margin = (s.style.y < 0 ? 6.5 : 1) * radius + _PixelSize;
                float2 local = lerp(float2(-margin,-margin),float2(extent+margin,margin),corner);
                float2 p = s.ends.xy + local.x*dir + local.y*float2(-dir.y,dir.x);
                Interpolators o;
                o.pos = float4(p*2-1,0,1);
                o.uv = p;
                o.team = s.style.x;
                o.local = local;
                o.shape = float4(extent,s.style.yzw);
                o.color = float4(Pigment(s.style.x),s.style.x >= 4 ? 1 : 0);
                return o;
            }

            float4 Frag(Interpolators i) : SV_Target
            {
                float2 q = i.local;
                float radius = abs(i.shape.y);
                if (i.shape.y < 0)
                {
                    // Collectible territory lights use the field's white-hot
                    // star centre and soft team-coloured corona.
                    if (i.team >= 16)
                    {
                        float d2 = dot(q,q) * _GridSize * _GridSize;
                        float core = 1.28*exp(-d2*.54) + .14*exp(-d2*.105);
                        float glow = .36*exp(-d2*.021);
                        float3 rgb = core*(.94+i.color.rgb*.52) + glow*(i.color.rgb+.17);
                        return float4(rgb*i.shape.w, 0);
                    }
                    float d = length(q);
                    float core = 1-smoothstep(radius-_PixelSize*.60, radius+_PixelSize*.60, d);
                    float h = d*d / (radius*radius);
                    float halo = .40*exp(-.32*h) + .14*exp(-.077*h);
                    float3 color = lerp(i.color.rgb,1,.95*sqrt(core));
                    if (i.team >= 12) halo *= 1.16;
                    float alpha = saturate(core+halo)*i.shape.w;
                    return float4(color*alpha,alpha*(1-.58*i.color.a));
                }

                // A recaptured cell cannot show a bright ghost of an old path.
                if (i.team < 8 || (i.team >= 12 && i.team < 16))
                {
                    int2 cell = clamp((int2)(i.uv * _GridSize), 0, _GridSize - 1);
                    uint owner = _Cells[cell.y * _GridSize + cell.x] & 7u;
                    if (owner != 0 && owner != ((uint)i.team & 3u) + 1u) discard;
                }
                float lengthAlong = clamp(q.x,0,i.shape.x);
                float t = lengthAlong/max(1e-8,i.shape.x);
                float fade = lerp(i.shape.z,i.shape.w,t);
                float d = length(q-float2(lengthAlong,0));
                if (i.team >= 12) radius *= .35 + .65*t;
                float mask = 1-smoothstep(radius-_PixelSize*.62, radius+_PixelSize*.62,d);
                // Sniper filaments and gun trails use additive light. The axis
                // brightens naturally as the near-straight trajectories overlap.
                float alpha = mask*fade;
                float transmission = lerp(1,.21,i.color.a);
                return float4(i.color.rgb*alpha,alpha*transmission);
            }
            ENDHLSL
        }
    }
}
