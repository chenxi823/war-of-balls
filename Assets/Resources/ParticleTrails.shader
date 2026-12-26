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
            int _TrailAllies;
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
                    uint shooter = (uint)i.team & 3u;
                    if (owner != 0 && owner != shooter + 1u)
                    {
                        uint pairBit = 1u << (4u * shooter + owner - 1u);
                        if (((uint)_TrailAllies & pairBit) == 0u) discard;
                    }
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

        // Screen blending keeps the light of crossing bolts coloured. A
        // thousand sparks, flares and shock fronts share this single pass.
        Pass
        {
            Cull Off ZWrite Off ZTest Always
            Blend One OneMinusSrcColor
            ColorMask RGB
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex SpriteVert
            #pragma fragment SpriteFrag

            struct Sprite { float4 pose; float4 shape; float4 color; };
            StructuredBuffer<Sprite> _Sprites;
            int _GridSize;

            struct Varyings
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                nointerpolation float4 shape : TEXCOORD1;
                nointerpolation float4 ink : TEXCOORD2;
            };

            Varyings SpriteVert(uint vertex : SV_VertexID, uint instance : SV_InstanceID)
            {
                Sprite s = _Sprites[instance];
                float2 uv = float2(vertex==1 || vertex==2 || vertex==4, vertex==2 || vertex==4 || vertex==5)*2-1;
                float2 q = uv*s.shape.xy;
                float2 axis = s.pose.zw;
                float2 p = s.pose.xy + q.x*axis + q.y*float2(-axis.y,axis.x);
                Varyings o;
                o.pos = float4(p*(2.0/_GridSize)-1,0,1);
                o.uv = uv;
                o.shape = s.shape;
                o.ink = s.color;
                return o;
            }

            float4 SpriteFrag(Varyings i) : SV_Target
            {
                float2 uv = i.uv;
                float2 q = abs(uv);
                float rr = dot(q,q);
                float3 tint = i.ink.rgb;
                uint form = (uint)i.shape.z;
                float phase = i.shape.w;
                float hot = 0, light = 0;
                [branch] if (form == 0) // tapered hot metal
                {
                    float y = q.y * (1.25-.45*uv.x);
                    float fade = saturate(1-q.x*q.x);
                    hot = exp(-y*y*32) * fade * (1.14+.36*uv.x);
                    light = exp(-y*y*4)*fade*.88;
                }
                else if (form == 1) // diffraction cross and a soft corona
                {
                    float2 rays = exp(-q*float2(54,78)) * pow(saturate(1-q.yx),2.4);
                    hot = exp(-rr*287) + .67*rays.y + .46*rays.x;
                    light = .27*exp(-rr*4.5) + .64*exp(-rr*28) + .74*(rays.x+rays.y);
                }
                else if (form == 2) // boundary arc with a thin white core
                {
                    float y = q.y*i.shape.y;
                    hot = 1.4*exp(-2.1*y*y);
                    light = .83*exp(-.34*y*y) + .47*exp(-q.y*q.y*4.3);
                }
                else if (form == 4) // two facets of a flying crystal
                {
                    float d = q.x+q.y;
                    hot = (1-smoothstep(.53,.91,d))*(uv.y>0 ? .9 : .19);
                    light = (1-smoothstep(.72,1,d))*.78;
                }
                else if (form == 8) // molten ejecta, white tip and an amber tail
                {
                    float head = uv.x-.55;
                    float along = (1-smoothstep(.65,1,uv.x))*(.52+.48*uv.x);
                    float heat = exp(-head*head*12-uv.y*uv.y*38);
                    float body = exp(-q.y*q.y*13)*along;
                    float haze = exp(-q.y*q.y*3.8)*along;
                    float3 fire = float3(1,.78,.25)*heat + float3(1,.36,.045)*body
                                + float3(.69,.135,.01)*haze;
                    return float4(saturate(fire*i.ink.a*1.62),0);
                }
                else
                {
                    float r = sqrt(rr);
                    float a = atan2(uv.y,uv.x);
                    if (form == 3) // travelling shock
                    {
                        float d = abs(r-.8333)*i.shape.y;
                        float v = .7 + .3*cos(a*4+phase);
                        light = v * (.64*exp(-d*.32) + .29*exp(-d*.115));
                        hot = .67*v*exp(-d*d*1.18);
                    }
                    else if (form == 5) // moving event horizon on a large orb
                    {
                        float d = abs(r-.621);
                        float strand = sin(5*a+phase*1.7+24*r)*.5+.5;
                        light = (.35+strand)*(.45*exp(-d*11) + .22*exp(-d*4))*(1-smoothstep(.8,1,r));
                        float filament = abs(r-.674-.028*sin(a*6+phase*4)-.024*strand);
                        hot = .53*exp(-filament*178)*strand;
                    }
                    else if (form == 6) // storm launch, spiral arms in counter-rotation
                    {
                        float d = abs(r-.81);
                        float k = cos(a*12 - r*32 - phase*14);
                        float h = cos(a*9 + r*26 + phase*24);
                        light = (.12 + .58*pow(saturate(k),6) + .40*pow(saturate(h),7))*exp(-d*5);
                        hot = exp(-d*87)*.79;
                    }
                    else // hexagonal shield wave sweeps from centre to rim
                    {
                        float2 cell = float2(.082,.142);
                        float2 grid = abs(frac(uv/cell+.5)-.5)*cell;
                        float2 other = cell*.5-grid;
                        grid = dot(grid,grid) < dot(other,other) ? grid : other;
                        float edge = max(grid.x,dot(grid,float2(.5,.866)));
                        float wave = exp(-abs(r-phase*.93)*7);
                        float wall = 1-smoothstep(.82,.85,r);
                        light = (.20+smoothstep(.032,.041,edge)*(.34+wave))*wall;
                        hot = .62*exp(-abs(r-.842)*112) + .22*wave*wall;
                    }
                }
                float3 rgb = tint*light + lerp(tint,1,.86)*hot;
                return float4(saturate(rgb*i.ink.a),0);
            }
            ENDHLSL
        }
    }
}
