using System;
using UnityEngine;
using UnityEngine.Rendering;
using Kind = Tide.BattleEffects.Kind;
using Burst = Tide.BattleEffects.Burst;

namespace Tide
{
    // Analytic particles: rebuilding a frame from the same simulation tick is
    // repeatable, including pauses, replays and display changes. One GPU draw.
    internal sealed class BattleParticles : IDisposable
    {
        enum Form { Ember, Star, Bolt, Ring, Crystal, Corona, Vortex, Shield, Cinder }

        struct Sprite
        {
            public Vector4 pose;    // centre and local X axis, in cells
            public Vector4 shape;   // half extents, form, phase
            public Vector4 color;
        }

        static readonly Color[] Dye =
        {
            new Color(1,.09f,.31f), new Color(.06f,1,.55f),
            new Color(.11f,.51f,1), new Color(1,.63f,.07f)
        };
        static readonly Color Plasma = new Color(.32f,.70f,1);
        static readonly Color Fire = new Color(1,.52f,.085f);
        // Match the oblique accretion disk in EclipseSky.
        const float DiskTilt = -.25f;
        const float Tau = 2*Mathf.PI;
        internal const float OrbBirthTime = .70f * TideGame.BasePace;
        readonly Sprite[] _sprites = new Sprite[8192];
        ComputeBuffer _buffer;
        int _count;
        float _intensity;

        static Vector2 Axis(float angle) => new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
        static Vector2 Normal(Vector2 v) => new Vector2(-v.y,v.x);
        static float Square(float x) => x*x;

        // Each event owns its random sequence. Never advance Unity's RNG or
        // either of the seeded combat streams for a visual effect.
        struct Sequence
        {
            uint _value;
            public Sequence(int seed) { _value = unchecked((uint)seed*747796405u + 2891336453u); }
            public float Next()
            {
                _value ^= _value << 13;
                _value ^= _value >> 17;
                _value ^= _value << 5;
                return (_value & 0xffffffu) * (1f/16777216f);
            }
        }

        void Put(Form form, Vector2 p, Vector2 axis, float x, float y, Color c, float amp, float phase = 0)
        {
            if (amp <= .009f || _count >= _sprites.Length) return;
            _sprites[_count++] = new Sprite
            {
                pose = new Vector4(p.x,p.y,axis.x,axis.y),
                shape = new Vector4(x,y,(int)form,phase),
                color = new Vector4(c.r,c.g,c.b,amp*_intensity)
            };
        }

        void Star(Vector2 p, Vector2 axis, float size, Color c, float power) =>
            Put(Form.Star,p,axis,size,size*.72f,c,power);

        void Ring(Vector2 p, float radius, Color c, float power, float rotation, float aspect = 1) =>
            Put(Form.Ring,p,Axis(rotation),radius*1.2f,radius*1.2f*aspect,c,power,rotation);

        void Wire(Vector2 a, Vector2 b, float width, Color c, float power)
        {
            Vector2 v = b-a;
            float len = v.magnitude;
            if (len < .1f) return;
            Put(Form.Bolt,(a+b)*.5f,v/len,len*.5f+.6f,width,c,power);
        }

        // The endpoints never jump. Midpoints and forks re-strike while the
        // energy decays, using a coarser clock than the ballistic fragments.
        void Arc(Vector2 a, Vector2 b, float width, Color color, float power, int seed, bool fork)
        {
            if (power < .035f) return;
            var rng = new Sequence(seed);
            Vector2 ab = b-a, side = Normal(ab);
            Vector2 last = a;
            const int steps = 9;
            float bend = (rng.Next()-.5f)*.38f;
            for (int i = 1; i <= steps; i++)
            {
                float t = i/(float)steps;
                float envelope = 4*t*(1-t);
                Vector2 p = a + ab*(t + (rng.Next()-.5f)*.105f*envelope) +
                    side*((bend+(rng.Next()-.5f)*.24f)*envelope);
                Wire(last,p,width*(1-.39f*t),color,power*(1-.46f*t));
                if (fork && _intensity >= .5f && (i == 3 || i == 6))
                {
                    Vector2 dir = ab*.16f + side*((i==3 ? .27f : -.22f)*(.78f+rng.Next()));
                    Vector2 joint = p + dir*.43f - ab*.055f;
                    Wire(p,joint,width*.68f,color,power*.56f);
                    Wire(joint,p+dir,width*.52f,color,power*.38f);
                }
                last = p;
            }
        }

        // Ballistic sprays with exponential drag approximated by quadratic
        // ease-out. Long, hot needles cool into slowly drifting fragments.
        void Spray(Burst b, float age, float life, int count, float reach, float power, int seed,
            bool electric = false, bool inward = false)
        {
            if (age >= life) return;
            count = Mathf.CeilToInt(count*_intensity);
            Color team = Dye[b.team];
            var rng = new Sequence(seed);
            for (int i = 0; i < count; ++i)
            {
                float t = age / (life*(.42f+.58f*rng.Next()));
                float phase = rng.Next(), speed = .28f+.72f*rng.Next();
                float size = .61f+.9f*rng.Next();
                if (t >= 1) continue;
                Vector2 direction = Axis(phase * Tau);
                if (electric)
                {
                    // Fan out to both sides. Some chips retain forward speed,
                    // most ricochet back along the path of the piercing round.
                    float a = (.21f+phase*.69f)*Mathf.PI;
                    direction = Normal(b.direction)*((i%2==0 ? 1 : -1)*Mathf.Sin(a)) +
                        b.direction*(Mathf.Cos(a)-.35f);
                }
                float fade = 1-t, distance = reach*speed;
                float progress = inward ? 1-t*t : 1-fade*fade;
                Vector2 p = b.point + direction*(distance*(.034f+progress));
                float width = size*(1.96f + fade*1.64f);
                float length = Mathf.Clamp(distance*(inward ? t : fade)*.16f,1.9f,16);
                Color c = i%4 == 0 && b.previous >= 0 ? Dye[b.previous] :
                    (electric && i%3 != 0) ? Fire : team;
                c = Color.Lerp(c,Color.white,.36f*fade*fade);
                if (electric)
                {
                    p.y += 21*t*t;
                    if (i%3 != 0)
                    {
                        Put(Form.Cinder,p,direction.normalized,length*1.33f,width*1.56f,Fire,power*fade);
                        continue;
                    }
                }
                if (i%5 == 2)
                    Put(Form.Crystal,p,Axis(phase*Tau+5*t),width*1.26f,width*.73f,c,power*fade);
                else
                    Put(Form.Ember,p,direction.normalized,length,width,c,power*fade);
            }
        }

        void Strike(Burst b, float age, int seed, int frames)
        {
            bool entry = b.kind == Kind.Breach;
            Color team = Dye[b.team];
            Vector2 p = b.point, d = b.direction, side = Normal(d);
            float k = b.size;
            float heat = Mathf.Clamp01(1-age/(entry ? .27f : .144f));
            Spray(b,age,entry ? .51f : .39f,entry ? 48 : 13,entry ? 121 : 88,k*1.58f,seed,true);
            if (b.tail.sqrMagnitude > 196 && age < .27f)
            {
                float trail = 1-age/.27f;
                Vector2 end = p+b.tail;
                Arc(p,end,8.7f,Color.Lerp(Plasma,team,.58f),trail,seed+frames/3,true);
                Arc(p,end,5.2f,Plasma,trail*.89f,seed-47-frames/2,false);
            }
            if (heat <= 0) return;

            if (entry)
            {
                Ring(p,12 + (1-heat*heat)*59,team,.92f*heat,.41f + age*4);
                Ring(p,9 + (1-heat)*40,Plasma,.8f*heat,-age*5,.74f);
                Star(p,side,96*heat,Fire,1.12f*heat);
            }
            Star(p,d,entry ? 89 : 56,team,heat*k*1.4f);
            // Blue-white plasma on a wider team-coloured corona, with
            // spreading branches at the first breach and shorter ones behind.
            var rng = new Sequence(seed);
            int branches = entry ? 5 : (b.tick%3 == 0 ? 2 : 1);
            for (int j = 0; j < branches; j++)
            {
                float sign = ((j + b.tick) & 1) == 0 ? 1 : -1;
                float span = (entry ? 109 : 75) * (.57f+.58f*rng.Next());
                Vector2 end = p + (side*sign + d*(.42f - 1.62f*rng.Next()))*span;
                Color arc = Color.Lerp(Plasma,team,j%2 == 0 ? .20f : .72f);
                Arc(p,end,entry ? 9 : 6.7f,arc,heat*k*1.54f,seed + 97*j + frames/2,true);
                Star(end,d,10,arc,.85f*heat);
            }
        }

        // A quarter of the horizon belongs to each incoming beam. The muzzle,
        // orbit and shrinking focus all follow the actual simulation frame.
        void Focus(Shot s, Vector2 p, float time, bool sharedFocus)
        {
            Vector2 centre = Vector2.one * (.5f * Battle.GridSize);
            Vector2 radial = p - centre;
            float distance = radial.magnitude;
            if (distance < 1) return;
            Vector2 unit = radial / distance;
            Color team = Dye[s.team];
            float charge = Mathf.Clamp01(1 + s.age / s.ChargeDuration);
            float radius = Mathf.Min(102 + 16 * (1-charge), distance * .64f);
            float power = (.32f + .68f * charge) * Mathf.Clamp01(radius / 55);
            if (sharedFocus)
            {
                Ring(centre,radius,Plasma,.66f*power,time*3);
                Ring(centre,radius*1.85f,Fire,.64f*power,DiskTilt,.16f);
                Put(Form.Corona,centre,Vector2.right,radius*1.55f,radius*1.55f,Plasma,.63f*power,time*4);
            }

            // Keep the guide fainter than the arriving round. Small knots of
            // light accelerate down the four rails before the launch.
            Vector2 lockPoint = centre + unit * radius;
            float guide = Mathf.Clamp01((distance-radius) / 95);
            Wire(p,lockPoint,4,team,.33f*power*guide);
            Star(lockPoint,unit,36,team,power);
            if (s.Charging)
                for (int j = 0; j < 4; ++j)
                {
                    float u = Mathf.Repeat(charge + .5f*charge*charge + .25f*j,1);
                    Put(Form.Ember,Vector2.Lerp(p,lockPoint,u),-unit,14,5,team,3.6f*u*(1-u)*power);
                }

            Spiral(centre,radius,Mathf.Atan2(unit.y,unit.x) + time*2.45f,.48f,team,power);
        }

        void Spiral(Vector2 centre, float radius, float angle, float spread, Color team, float power)
        {
            int count = Mathf.CeilToInt(28 * _intensity);
            for (int j = 0; j < count; ++j)
            {
                float u = j / (float)count;
                Vector2 ray = Axis(angle - u*1.46f);
                Vector2 pos = centre + ray * (radius * (1 + spread*u*u));
                Put(Form.Ember,pos,Normal(ray),Mathf.Max(8,radius*.045f),5,team,power*(1-u));
                if (j == 0) Star(pos,Normal(ray),25 + radius*.04f,team,power);
            }
        }

        // A single collision drives the flash, the disk seen nearly edge-on
        // and the expanding, four-colour shock front.
        void Convergence(Burst b, float age, int seed, int frames, int teams)
        {
            Vector2 p = b.point;
            float flash = Mathf.Clamp01(1-age/.29f);
            float fade = Mathf.Clamp01(1-age/.76f);
            float radius = 12 + 415*(1-fade*fade);
            Ring(p,radius,Plasma,1.18f*fade,age*4);
            Ring(p,radius*1.24f,Fire,flash,DiskTilt,.21f);
            Put(Form.Star,p,Axis(DiskTilt),441,63,Fire,1.44f*flash);
            Star(p,Axis(DiskTilt+1.57f),184,Plasma,1.3f*flash);
            if (age < .45f)
            {
                float r = radius*.83f;
                Put(Form.Vortex,p,Axis(-age*2),r,r,Plasma,.77f*(1-age/.45f),age*2);
            }
            for (int team = 0; team < Dye.Length; ++team)
            {
                if ((teams & (1 << team)) == 0) continue;
                b.team = team;
                Vector2 home = Battle.Corners[team] * Battle.GridSize - p;
                float angle = Mathf.Atan2(home.y,home.x) + (b.tick/60f + age)*2.45f;
                Color c = Dye[team];
                Spray(b,age,.72f,44,392,1.06f,seed+73*team);
                if (flash > 0)
                    Arc(p,p+Axis(angle+age*3)*radius,8,c,flash,seed+team*7+frames/2,true);
                Spiral(p,radius,angle,-.12f,c,fade);
            }
        }

        void Comets(Shot s, Color team)
        {
            float emerge = Mathf.Clamp01(s.age / .17f);
            for (int i = 0; i < s.members.Length; ++i)
            {
                var shard = s.members[i];
                if (shard.energy <= 0) continue;
                Vector2 motion = (shard.to - shard.from) * Battle.GridSize;
                float step = motion.magnitude;
                if (step < .001f) continue;
                Vector2 dir = motion / step, head = shard.p * Battle.GridSize;
                float length = Mathf.Min(step * 2.8f,19) * emerge;
                Put(Form.Ember,head-dir*length,dir,length,5,team,emerge*.90f);
                if (i%3 == 0) Star(head,dir,17,team,emerge*(.65f+.24f*Mathf.Sin(i+s.age*19)));
            }
        }

        void BurstAt(Burst b, int tick, int openingTeams)
        {
            int frames = tick-b.tick;
            if (b.size <= 0 || frames < 0 || frames >= BattleEffects.History) return;
            int seed = (int)b.point.x * 271 + (int)b.point.y * 107 + b.tick * 71 + 19*b.team;
            float age = frames/60f, k = b.size;
            Color team = Dye[b.team];
            Vector2 p = b.point, d = b.direction;
            float t = Mathf.Clamp01(age/.4f);
            float fade = 1-t, ease = 1-fade*fade;
            switch (b.kind)
            {
                case Kind.Convergence:
                    Convergence(b,age,seed,frames,openingTeams);
                    break;
                case Kind.Strike:
                case Kind.Breach:
                    Strike(b,age,seed,frames);
                    break;
                case Kind.Dust:
                    Spray(b,age,.17f,3,22,.81f,seed);
                    break;
                case Kind.Storm:
                    Spray(b,age,.26f,3,32,k,seed);
                    Star(p,d,16,team,.48f*k*Square(fade));
                    break;
                case Kind.Gun:
                case Kind.Orb:
                {
                    bool orb = b.kind == Kind.Orb;
                    float flash = Mathf.Max(0,1-age/(orb ? .22f : .12f));
                    Star(p,Normal(d),orb ? 28 : 21,team,k*flash*.87f);
                    Spray(b,age,orb ? .37f : .25f,orb ? 7 : 5,orb ? 65 : 34,1.19f*k,seed);
                    if (b.previous >= 0 && (orb || b.tick%4 == 0))
                        Ring(p,(orb ? 32 : 19)*ease,team,k*.57f*fade,age*5);
                    break;
                }
                case Kind.Launch:
                case Kind.Rebound:
                case Kind.Contact:
                {
                    bool launch = b.kind == Kind.Launch;
                    float r = (launch ? 85 : 41)*k;
                    float flash = Mathf.Max(0,1-age/.18f);
                    Star(p,Normal(d),r*1.22f,team,flash*1.27f);
                    Ring(p,r*(.2f+.8f*ease),team,k*fade,Mathf.Atan2(d.y,d.x)+1.571f,.38f+ease*.46f);
                    Spray(b,age,.32f,launch ? 38 : 12,r,k,seed,launch);
                    if (launch && flash > 0)
                        for (int j = -1; j <= 1; j+=2)
                            Arc(p,p-d*57+Normal(d)*(j*59),6,team,flash,seed+j+frames/2,true);
                    break;
                }
                case Kind.Reload:
                {
                    // Tracers fan in and the three barrel rails light in turn.
                    Spray(b,age,.33f,42,118,.94f,seed,false,true);
                    for (int j=-1; j<=1; ++j)
                    {
                        Vector2 a = p + Normal(d)*(j*8) + d*(26+ease*68);
                        Put(Form.Ember,a,d,19,6,team,1.27f*fade);
                    }
                    Star(p+36*d,d,64,team,fade);
                    break;
                }
                case Kind.Barrier:
                {
                    float s = Mathf.Clamp01(age/.57f);
                    float shield = k * (1 + .24f*Square(1-s));
                    Put(Form.Shield,p,Vector2.right,shield*1.18f,shield*1.18f,team,1-s,s);
                    Ring(p,k*(.1f+.9f*ease),Color.Lerp(team,Color.white,.65f),fade,age*3);
                    Spray(b,age,.45f,58,k*1.36f,.85f,seed,false,true);
                    break;
                }
                case Kind.Tempest:
                {
                    float u = Mathf.Clamp01(age/.74f);
                    float r = k+age*Battle.StormSpeed*Battle.GridSize;
                    Put(Form.Vortex,p,Axis(age*2.1f),r*1.22f,r*1.22f,team,1-u,u);
                    Spray(b,age,.51f,70,k*1.48f,.91f,seed);
                    break;
                }
                case Kind.Collapse:
                    Ring(p,126*fade,team,fade,age*6,.86f);
                    Spray(b,age,.48f,56,157,1.2f,seed,false,true);
                    break;
                case Kind.Shatter:
                case Kind.Nova:
                {
                    bool nova = b.kind == Kind.Nova;
                    float u = Mathf.Clamp01(age/.77f);
                    float r = nova ? 218 : k;
                    Star(p,d,r*1.6f,team,1.3f*fade);
                    Ring(p,r*(.79f + .43f*ease),team,1-u,-age*4);
                    Spray(b,age,.72f,85,r*1.38f,1.32f,seed);
                    for (int j = 0; j < 42; j++)
                    {
                        Vector2 ray = Axis(j*2.39996f);
                        float dist = r*((nova ? .05f : .94f) + u*(.27f+.072f*(j%9)));
                        Put(Form.Crystal,p+ray*dist,Axis(7*u+j),7,4,team,1-u);
                    }
                    break;
                }
            }
        }

        // Three comet heads spiral into the moving rim. At the moment they
        // meet it, the tilted disk lights up and ejects a ring of sparks.
        // All phases use projectile age, including after a seek or a rebound.
        internal static float OrbFlash(float phase) =>
            Mathf.SmoothStep(0, 1, 1 - Mathf.Abs(phase - 1f/3) * 5);

        void OrbBirth(Vector2 p, float r, Color team, float phase, float tilt)
        {
            float reach = Mathf.Clamp(r * 1.25f, 42, 96);
            float focus = Mathf.Min(1, phase * 3);
            float release = Mathf.Clamp01((phase * 3 - 1) * .5f);
            float flash = OrbFlash(phase);
            Color hot = Color.Lerp(team, Color.white, .63f);
            if (release < .2f)
            {
                float pull = 1 - focus * focus;
                float radius = r + reach * .8f * pull;
                float power = 1 - release * 5;
                for (int i = 0; i < 3; ++i)
                {
                    float a = tilt + i*Tau/3 + focus*(1.4f + focus);
                    Spiral(p, radius, a, reach*.54f/radius, team, .83f*power);
                    Vector2 ray = Axis(a);
                    Star(p + ray * radius, Normal(ray), 26 + r*.22f, hot, 1.3f*power);
                }
            }
            if (flash > 0)
                Put(Form.Star, p, Axis(tilt), r*2 + reach*1.8f, r*1.3f, team, 2.3f * flash);
            if (release <= 0) return;

            float fade = Square(1 - release), expansion = 1 - fade;
            Ring(p, r + reach*expansion, team, 1.4f*fade, tilt + release);
            Ring(p, r + reach*1.58f*expansion, hot, .97f*fade, tilt, .33f + .2f*release);
            int count = Mathf.CeilToInt(32 * _intensity);
            for (int i = 0; i < count; ++i)
            {
                float speed = .64f + .68f * Mathf.Repeat(i*.75488f, 1);
                Vector2 ray = Axis(i*2.39996f + tilt + .36f*release);
                Vector2 pos = p + ray*(r + reach * expansion * speed);
                var axis = ray * .96f + Normal(ray) * .28f;
                Put(Form.Ember, pos, axis, (5 + 15*fade)*speed, 3.5f, team, 1.4f*fade);
                if (i%4 == 0) Put(Form.Crystal, pos, axis, 6*speed, 3, hot, fade);
            }
        }

        void EmitLive(Battle battle)
        {
            float time = battle.time;
            foreach (var s in battle.shots)
            {
                Vector2 p = s.p*Battle.GridSize, d = s.dir;
                Color team = Dye[s.team];
                if (s.skill == Skill.Snipe)
                {
                    if (s.opening)
                    {
                        if (s.scattered) { Comets(s,team); continue; }
                        Focus(s,p,time,s.team==battle.OpeningLeader);
                    }
                    if (s.Charging)
                    {
                        float t = Mathf.Clamp01(1 + s.age/s.ChargeDuration);
                        float r = 13 + 46*(1-t);
                        Ring(p,r,team,.42f+.58f*t,time*4);
                        Ring(p,r*1.25f,team,t*.67f,-time*2);
                        for (int j=0; j<3; ++j)
                        {
                            var ray = Axis(j*Tau/3 + time*4);
                            Star(p+ray*r,ray,17,team,t);
                            Arc(p+ray*r,p,4,team,t*.92f,31*j + battle.tick/3,false);
                        }
                        Star(p,Normal(d),23+55*t,team,.45f+Square(t));
                    }
                    else
                    {
                        // The real head leads. Don't project a false trail
                        // past a wall or over a captured strip.
                        Star(p,d,45,team,.97f);
                        Star(p,Normal(d),26,Color.Lerp(team,Color.white,.60f),.96f);
                        Put(Form.Ember,p-d*9,d,15,11,team,1.25f);
                    }
                }
                else if (s.skill == Skill.Orb)
                {
                    float r = s.radius*Battle.GridSize;
                    float tilt = -.42f + .1f*Mathf.Sin(s.age);
                    if (s.age < OrbBirthTime) OrbBirth(p, r, team, s.age/OrbBirthTime, tilt);
                    Put(Form.Corona,p,Axis(.62f*time),r*1.61f,r*1.61f,team,.91f,time);
                    // A tilted ring and infalling fragments outside the hitbox.
                    Ring(p,r*1.57f,team,.74f,tilt,.46f);
                    for (int j = 0; j < 32; j++)
                    {
                        float u = Mathf.Repeat(s.age*.82f+j*.381966f,1);
                        Vector2 ray = Axis(j*2.4f+u*1.75f);
                        var point = p + ray*(r*(1.01f+.56f*Square(1-u)));
                        Put(Form.Ember,point,Normal(ray),3+u*5,2.6f,team,3.8f*u*(1-u));
                    }
                }
            }
            foreach (var front in battle.waves)
            {
                if (front.members == null) continue;
                // Each highlight follows a live advancing or reflected pellet.
                for (int i = 0; i < front.members.Length; i+=11)
                {
                    Shot s = front.members[i];
                    if (s.energy <= 0) continue;
                    float f = .48f+.36f*Mathf.Sin(time*7+i*.93f);
                    Vector2 d = (s.to-s.from).normalized;
                    if (d.sqrMagnitude < .5f) continue;
                    Vector2 tip = s.p*Battle.GridSize;
                    Put(Form.Ember,tip-d*6,d,9,4,Dye[s.team],f);
                    Star(tip,d,18,Dye[s.team],f);
                }
            }
            foreach (var b in battle.bases)
            {
                if (!b.alive) continue;
                Vector2 p = b.p*Battle.GridSize;
                Color team = Dye[b.team];
                if (b.ammo > 0)
                    Star(p + b.dir*35.4f,b.dir,16,team,.65f+.24f*Mathf.Sin(time*56));
                if (b.shield <= 0) continue;
                float r = b.rimRadius*Battle.GridSize;
                for (int i = 0; i < 3; ++i)
                {
                    Vector2 v = Axis(time*.54f + i*Tau/3 + b.team*.9f);
                    Star(p+v*r,Normal(v),17,team,.72f);
                }
            }
        }

        internal int Prepare(Battle battle)
        {
            _count = 0;
            var effects = battle.effects;
            _intensity = effects?.Intensity ?? 1f;
            EmitLive(battle);
            if (effects != null)
            {
                foreach (var burst in effects.major) BurstAt(burst,battle.tick,battle.OpeningTeams);
                foreach (var burst in effects.minor) BurstAt(burst,battle.tick,battle.OpeningTeams);
            }
            return _count;
        }

        internal void Draw(CommandBuffer commands, Material material, MaterialPropertyBlock properties)
        {
            if (_count == 0) return;
            _buffer ??= new ComputeBuffer(_sprites.Length, 48, ComputeBufferType.Structured);
            _buffer.SetData(_sprites,0,0,_count);
            properties.SetBuffer("_Sprites",_buffer);
            commands.DrawProcedural(Matrix4x4.identity,material,1,MeshTopology.Triangles,6,_count,properties);
        }

        public void Dispose() => _buffer?.Release();
    }
}
