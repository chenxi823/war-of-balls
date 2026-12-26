using System;
using System.Collections.Generic;
using UnityEngine;

namespace Tide
{
    public sealed partial class Battle
    {
        internal const int SwarmCount = 120;
        internal const float StormSpeed = .20f;
        const double PelletRetention = .8;
        // The video shows absorption at ~60:1, but ordinary rebound at 13:1.
        // This is the chosen crossover for our game.
        const double OverrunRatio = 50;
        const float ArcBend = .94f, StormRadius = .00222f;
        internal const float SnipeRadius = .00116f;
        // Each team can have its own group size. Reuse exact-length groups
        // without retaining every size ever selected by a changing ruleset.
        readonly List<Shot[]> _pelletPool = new List<Shot[]>(16);
        readonly List<Shot> _moving = new List<Shot>(1024);

        // A fixed radius increment per doubling, with room for 1B -> 2B.
        internal static float OrbRadius(double hp) =>
            Mathf.Clamp(.046f + .0045f * (float)Math.Log(Math.Max(hp, 1) / 1e5, 2), .022f, .115f);

        // Orb against orb and orb against shield use the same transfer.
        internal static double OrbExchange(double a, double b) => .80 * Math.Min(a, b);

        static readonly Vector2[] Rays = MakeRays(SwarmCount);
        static readonly Vector2[] StormRays = MakeRays(360);
        static Vector2[] PelletDirections(int count) =>
            count == SwarmCount ? Rays : count == StormRays.Length ? StormRays : MakeRays(count);

        static Vector2[] MakeRays(int count)
        {
            var dirs = new Vector2[count];
            for (int i = 0; i < dirs.Length; ++i)
            {
                float a = 2 * Mathf.PI * i / dirs.Length;
                dirs[i] = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
            }
            return dirs;
        }

        // The angle of each launch ray identifies one particle for its whole life.
        // Its original distance to the gathering point fixes its orbit after launch.
        internal static Vector2 SnipePoint(Shot s, BaseState b, int i)
        {
            Vector2 ray = (s.rays ?? Rays)[i];
            if (s.Charging)
            {
                float progress = Mathf.Clamp01(1f + s.age / s.ChargeDuration);
                float burst = 1f - Mathf.Pow(1f - Mathf.Clamp01(progress / .25f), 2);
                float gather = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.20f, 1f, progress));
                float radius = b.MuzzleRadius * (1f + .41f * burst);
                Vector2 start = b.p + ray * radius;
                // Bend opposite sides of the ring into the moving muzzle. The ends
                // of the curve meet exactly, even if the player turns mid-charge.
                Vector2 tangent = new Vector2(-ray.y, ray.x);
                float side = Vector2.Dot(tangent, s.dir);
                Vector2 bend = tangent * (side * radius * 2.45f * gather * (1f - gather));
                return Vector2.Lerp(start, s.p, gather) + bend;
            }

            float distance = .5f * (ray - s.launchDir).magnitude;
            float amplitude = .0125f * distance * distance * Mathf.SmoothStep(0, 1, s.age / .075f);
            float phase = i * 2.399963f + s.age * (13f + distance * 6f);
            Vector2 normal = new Vector2(-s.dir.y, s.dir.x);
            if ((s.bounces & 1) != 0) normal = -normal;
            // Vary the projected depth of the orbits, so the leading edge is made
            // of visibly separate points rather than a single straight cap.
            float depth = .39f + .27f * Mathf.Sin(i * 7.83f);
            return s.p + amplitude * (normal * Mathf.Cos(phase) + s.dir * (depth * Mathf.Sin(phase)));
        }

        Shot[] MakePellets(int team, Skill skill, float radius, double hp, int count, Vector2[] rays)
        {
            bool storm = skill == Skill.Storm;
            Shot[] group = null;
            for (int i = _pelletPool.Count - 1; i >= 0; --i)
            {
                if (_pelletPool[i].Length != count) continue;
                group = _pelletPool[i];
                _pelletPool.RemoveAt(i);
                break;
            }
            group ??= new Shot[count];
            for (int i = 0; i < group.Length; ++i)
            {
                Shot particle = group[i] ?? (group[i] = new Shot());
                particle.opening = particle.scattered = particle.assembling = false;
                particle.pullOffset = Vector2.zero;
                particle.bounces = particle.mirror = 0;
                particle.team = team;
                particle.skill = skill;
                particle.radius = radius;
                particle.energy = hp / group.Length;
                particle.p = bases[team].p + rays[storm ? i/2 : i] * bases[team].MuzzleRadius;
            }
            return group;
        }

        void Move(Shot s, Vector2 end, float footprint)
        {
            s.from = s.p;
            s.to = end;
            s.stopped = false;
            s.footprint = footprint;
            _moving.Add(s);
        }

        // Full power for one diagonal, then a straight line to zero at three.
        internal static double SnipePower(float age) =>
            Mathf.Clamp01(1f - (age - SnipeDiagonalTime) / (2f * SnipeDiagonalTime));

        void MoveSwarm(Shot s, float dt)
        {
            var b = bases[s.team];
            bool gathering = s.Charging;
            double retention = 1;
            float previousAge = s.age;
            s.age += dt;
            if (gathering)
            {
                s.dir = b.dir;
                s.p = b.p + b.dir * b.MuzzleRadius;
                if (s.age >= -1e-5f)
                {
                    s.age = 0;
                    s.launchDir = s.dir;
                    effects?.Impact(BattleEffects.Kind.Launch, tick, s.team, s.p, s.dir);
                    AddFlash(s.team, s.p, .036f, .14f);
                }
            }
            else
            {
                // Expired pellets must not paint or intercept on the final step.
                if (s.age >= s.maxAge)
                {
                    foreach (Shot particle in s.members) particle.energy = 0;
                    return;
                }
                // Apply only this step's relative change. Never refund energy
                // already spent on tiles or intercepted rounds.
                if (lab == null)
                {
                    if (s.age > SnipeDiagonalTime)
                        retention = SnipePower(s.age) / SnipePower(previousAge);
                }
                else if (lab.teams[s.team].snipeDecay)
                {
                    // Stretch the original full-power third and decay together.
                    float scale = SnipeLife / s.maxAge;
                    double prior = SnipePower(previousAge * scale);
                    retention = prior > 0 ? SnipePower(s.age * scale) / prior : 0;
                }
                s.p += s.dir * (s.speed * dt);
                if (BounceWalls(s))
                {
                    ++s.bounces;
                    effects?.Impact(BattleEffects.Kind.Rebound, tick, s.team, s.p, s.dir);
                }
            }
            for (int i = 0; i < s.members.Length; ++i)
            {
                Shot particle = s.members[i];
                if (particle.energy <= 0) continue;
                particle.energy *= retention;
                Vector2 next = SnipePoint(s, b, i);
                particle.assembling = gathering;
                Move(particle, ClampUv(next, particle.radius), particle.radius);
            }
        }

        void MoveFront(Wave w, float dt)
        {
            w.elapsed += dt;
            w.life = Mathf.Max(0, 1 - (float)(w.elapsed / w.dur));
            w.radius = Mathf.Lerp(w.startR, w.endR, 1 - w.life);
            if (w.members == null) return; // non-damaging victory pulse
            float angle = (w.radius - w.startR) * w.curve;
            float pitch = w.radius * Mathf.Abs(w.curve);
            // Beyond the regular arena, bound the tangential speed of a
            // long-lived spiral so it still sweeps a short path each tick.
            if (pitch > 4f)
            {
                angle = Mathf.Sign(w.curve) * (4f + 4f * Mathf.Log(pitch / 4f) - w.startR * Mathf.Abs(w.curve));
                pitch = 4f;
            }
            float x = w.radius * Mathf.Cos(angle), y = w.radius * Mathf.Sin(angle);
            // Widen the capture footprint between rays. Very sparse lab
            // storms keep narrow, separated paths instead of filling the map.
            float width = Mathf.Max(StormRadius, w.radius * Mathf.PI / w.rays.Length / Mathf.Sqrt(1 + pitch*pitch) + .00015f);
            if (lab != null) width = Mathf.Min(width, .009f);
            for (int i = 0; i < w.rays.Length; ++i)
            {
                Shot left = w.members[i*2], right = i*2 + 1 < w.members.Length ? w.members[i*2 + 1] : null;
                if (left.energy <= 0 && (right == null || right.energy <= 0)) continue;
                Vector2 ray = w.rays[i];
                Vector2 center = w.p + ray * x, side = new Vector2(-ray.y*y, ray.x*y);
                if (left.energy > 0) MoveArc(left, center + side, width);
                if (right != null && right.energy > 0) MoveArc(right, center - side, width);
            }
        }

        // Fold the entire analytic curve into mirrored copies of the arena.
        // A storm can reverse at either wall and retain its original curvature.
        static float Fold(float x, float r, int axis, ref int mirror)
        {
            // Late in a storm the unfolded path can span three walls per axis.
            while (x < r || x > 1-r)
            {
                mirror ^= axis;
                x = x < r ? 2*r - x : 2*(1-r) - x;
            }
            return x;
        }

        void MoveArc(Shot s, Vector2 point, float footprint)
        {
            int mirror = 0;
            Vector2 end = new Vector2(Fold(point.x,s.radius,1,ref mirror), Fold(point.y,s.radius,2,ref mirror));
            if (s.mirror != mirror)
            {
                int flipped = s.mirror ^ mirror;
                if ((flipped & 1) != 0) end.x = end.x < .5f ? s.radius : 1 - s.radius;
                if ((flipped & 2) != 0) end.y = end.y < .5f ? s.radius : 1 - s.radius;
                // Stamp the contact on the wall itself, including the last partially covered tile.
                footprint += 1f/GridSize;
                ++s.bounces;
                s.mirror = mirror;
                RetainOnBounce(s);
            }
            Move(s, end, footprint);
        }

        static double SumPellets(Shot[] group)
        {
            double sum = 0;
            foreach (var p in group) sum += p.energy;
            return sum;
        }

        void StepProjectiles(float dt)
        {
            int expired = 0;
            while (expired < gunEnds.Count && tick - gunEnds[expired].tick >= GunFadeTicks) ++expired;
            if (expired > 0) gunEnds.RemoveRange(0, expired);
            _moving.Clear();
            foreach (Shot s in shots)
            {
                if (s.opening) MoveOpening(s, dt);
                else if (s.skill == Skill.Snipe) MoveSwarm(s, dt);
                else
                {
                    s.age += dt;
                    s.legAge += dt;
                    Move(s, ClampUv(s.p + s.dir * (s.speed * dt), s.radius), s.radius);
                }
            }
            foreach (Wave w in waves) MoveFront(w, dt);
            if (lab != null) PullProjectiles(dt);
            ResolveContacts();

            foreach (var s in _moving)
            {
                if (s.energy <= 0) continue;
                if (!s.stopped) Advance(s, s.to);
                if (s.skill == Skill.Orb || s.skill == Skill.Gun)
                {
                    if (BounceWalls(s))
                    {
                        ++s.bounces;
                        if (s.skill == Skill.Orb)
                        {
                            effects?.Impact(BattleEffects.Kind.Rebound, tick, s.team, s.p, s.dir, 1.6f);
                            if (lab != null) TrySplitOrb(s);
                        }
                        if (s.skill == Skill.Gun)
                        {
                            RetainOnBounce(s);
                            if (s.energy < (lab?.teams[s.team].gunTileCost ?? GunCellHp)) s.energy = 0;
                        }
                    }
                    if (s.skill == Skill.Orb) s.radius = OrbRadiusFor(s.team, s.energy);
                }
            }
            for (int i = shots.Count-1; i >= 0; --i)
            {
                var shot = shots[i];
                if (shot.members != null && (!shot.opening || shot.scattered)) shot.energy = SumPellets(shot.members);
                if (shot.energy > 0 && shot.age < shot.maxAge)
                    continue;
                if (shot.members != null) { RecyclePellets(shot.members); shot.members = null; }
                if (lab != null)
                {
                    if (shot.skill == Skill.Gun) _labGuns[shot.team]--;
                    if (shot.skill == Skill.Orb) _labOrbs[shot.team]--;
                }
                SwapPop(shots, _shotPool, i);
            }
            for (int i = waves.Count-1; i >= 0; --i)
            {
                var w = waves[i];
                if (w.members != null) w.energy = SumPellets(w.members);
                if (w.life > 0 && (w.members == null || w.energy > 0)) continue;
                if (w.members != null) { RecyclePellets(w.members); w.members = null; }
                SwapPop(waves, _wavePool, i);
            }
        }

        struct Contact : IComparable<Contact>
        {
            internal Shot a, b;
            internal BaseState target;
            internal float t;
            internal int order;
            public int CompareTo(Contact other)
            {
                int c = t.CompareTo(other.t);
                return c != 0 ? c : order.CompareTo(other.order);
            }
        }

        readonly List<Contact> _contacts = new List<Contact>(256);
        // Only orbs and individual sniper particles can intercept another shot.
        // Index their swept bounds to avoid quadratic comparisons between waves.
        const int Buckets = 32;
        readonly List<Shot>[] _buckets = new List<Shot>[Buckets * Buckets];
        readonly List<int> _used = new List<int>(128);
        int _query;

        static int Bucket(float x) => Math.Max(0, Math.Min(Buckets - 1, (int)(x * Buckets)));

        void FindInterceptors(Shot s, bool add)
        {
            int first = _contacts.Count;
            int x0 = Bucket(Math.Min(s.from.x, s.to.x) - s.radius);
            int x1 = Bucket(Math.Max(s.from.x, s.to.x) + s.radius);
            int y0 = Bucket(Math.Min(s.from.y, s.to.y) - s.radius);
            int y1 = Bucket(Math.Max(s.from.y, s.to.y) + s.radius);
            ++_query;
            for (int y = y0; y <= y1; ++y)
            for (int x = x0; x <= x1; ++x)
            {
                int i = y * Buckets + x;
                var list = _buckets[i];
                if (list != null)
                {
                    foreach (Shot other in list)
                    {
                        if (other.query == _query) continue;
                        other.query = _query;
                        if (Allied(s.team, other.team) && (s.skill != Skill.Orb || other.skill != Skill.Orb)) continue;
                        FindContact(s, other, null);
                    }
                }
                if (!add) continue;
                if (list == null) list = _buckets[i] = new List<Shot>();
                if (list.Count == 0) _used.Add(i);
                list.Add(s);
            }
            // At extreme fire rates thousands of perfectly parallel rounds
            // can overlap a whole sniper swarm. Keep the earliest encounters
            // per expendable round, without dropping any base or orb duels.
            const int maxCandidates = 32;
            if (lab != null && !add && _contacts.Count - first > maxCandidates)
            {
                _contacts.Sort(first, _contacts.Count - first, null);
                _contacts.RemoveRange(first + maxCandidates, _contacts.Count - first - maxCandidates);
                for (int i = first; i < _contacts.Count; ++i)
                {
                    var hit = _contacts[i];
                    hit.order = i;
                    _contacts[i] = hit;
                }
            }
        }

        void FindContact(Shot a, Shot b, BaseState target)
        {
            // First root for two moving disks in relative coordinates. Using
            // the endpoints alone misses a head-on crossing at sniper speeds.
            Vector2 d = a.from - (b == null ? target.p : b.from);
            float r = a.radius + (b == null ? target.HitRadius : b.radius);
            Vector2 v = a.to - a.from;
            if (b != null) v -= b.to - b.from;
            float c = d.sqrMagnitude - r*r;
            float t = 0;
            if (c > 0)
            {
                float dot = Vector2.Dot(d, v);
                if (dot >= 0 || c > -2*dot) return;
                float disc = dot*dot - v.sqrMagnitude*c;
                if (disc < 0) return;
                t = c / (Mathf.Sqrt(disc) - dot);
                if (t > 1) return;
            }
            _contacts.Add(new Contact { a = a, b = b, target = target, t = t, order = _contacts.Count });
        }

        void ResolveContacts()
        {
            _contacts.Clear();
            foreach (int i in _used) _buckets[i].Clear();
            _used.Clear();
            foreach (Shot s in _moving)
            {
                if (s.skill == Skill.Orb || s.skill == Skill.Snipe) FindInterceptors(s, true);
                if (s.assembling) continue;
                foreach (BaseState b in bases)
                    if (b.alive && b.hp > 0 &&
                        (!Allied(b.team, s.team) || (s.skill == Skill.Orb && b.shield > 0)))
                        FindContact(s, null, b);
            }
            if (_used.Count > 0)
                foreach (Shot s in _moving)
                    if (s.skill == Skill.Gun || s.skill == Skill.Storm) FindInterceptors(s, false);

            if (_contacts.Count > 1) _contacts.Sort();
            foreach (Contact hit in _contacts)
            {
                Shot a = hit.a, b = hit.b;
                if (a.energy <= 0 || a.stopped || (b != null && (b.energy <= 0 || b.stopped))) continue;
                Advance(a, Vector2.Lerp(a.from, a.to, hit.t));
                if (a.energy <= 0) continue;
                if (b == null)
                {
                    // Earlier members of the same volley may already have
                    // broken this shield. The survivors can travel to the core.
                    float r = hit.target.HitRadius + a.radius + .00001f;
                    if (hit.target.hp > 0 && (a.p - hit.target.p).sqrMagnitude <= r*r)
                        HitBase(a, hit.target);
                    continue;
                }
                Advance(b, Vector2.Lerp(b.from, b.to, hit.t));
                if (b.energy <= 0) continue;
                if (a.skill == Skill.Orb && b.skill == Skill.Orb) HitOrbs(a, b);
                else Intercept(a, b);
            }
        }

        void HitBase(Shot s, BaseState target)
        {
            bool friendly = Allied(s.team, target.team);
            if (!friendly)
            {
                Vector2 normal = Norm(s.p - target.p, -target.dir);
                effects?.Impact(BattleEffects.Kind.Contact, tick, target.team,
                    target.p + normal * target.HitRadius, normal, s.skill == Skill.Gun ? .45f : 1f);
            }
            if (target.shield <= 0)
            {
                if (!friendly) ApplyHit(target, s.energy, s.team);
                if (s.skill != Skill.Orb) s.energy = 0;
                return;
            }
            if (s.skill != Skill.Orb)
            {
                if (!friendly) ApplyHit(target, s.energy, s.team);
                s.energy = 0;
                return;
            }
            Vector2 n = Norm(s.p - target.p, -s.dir);
            s.p = target.p + n * (target.HitRadius + s.radius + .0001f);
            s.stopped = true;
            if (Vector2.Dot(s.dir, n) >= 0) return;
            s.dir = Vector2.Reflect(s.dir, n);
            ++s.bounces;
            if (friendly) return;
            double loss = CollisionLoss(s.team, s.energy, target.shield);
            s.energy -= loss;
            ApplyHit(target, loss, s.team);
            if (lab != null && target.shield <= 0) TrySplitOrb(s);
        }

        void HitOrbs(Shot a, Shot b)
        {
            Vector2 n = Norm(a.p - b.p, -a.dir);
            bool friendly = Allied(a.team, b.team);
            Shot big = a.energy >= b.energy ? a : b;
            Shot small = big == a ? b : a;
            if (lab != null && a.team == b.team && lab.teams[a.team].orbMerge &&
                a.age >= a.splitReady && b.age >= b.splitReady)
            {
                GrowOrb(big, small.energy);
                small.energy = 0;
                Spark(a.p - n * a.radius);
                return;
            }
            double threshold = lab == null ? OverrunRatio : lab.teams[big.team].overrun;
            if (!friendly && big.energy >= threshold * small.energy)
            {
                float absorb = lab?.teams[big.team].absorb ?? 0;
                if (absorb > 0) GrowOrb(big, small.energy * absorb);
                else big.energy -= small.energy;
                small.energy = 0;
                Spark(a.p - n * a.radius);
                return;
            }
            float correction = .5f * (a.radius + b.radius + .0002f - (a.p-b.p).magnitude);
            a.p += n * correction;
            b.p -= n * correction;
            a.stopped = b.stopped = true;
            Vector2 va = a.dir * a.speed, vb = b.dir * b.speed;
            float closing = Vector2.Dot(va - vb, n);
            if (closing >= 0) return; // Already separating after contact.
            va -= n * closing;
            vb += n * closing;
            a.dir = Norm(va, n); b.dir = Norm(vb, -n);
            a.speed = va.magnitude; b.speed = vb.magnitude;
            ++a.bounces; ++b.bounces;
            if (friendly) return;
            double lossA = CollisionLoss(a.team, a.energy, b.energy);
            double lossB = CollisionLoss(b.team, a.energy, b.energy);
            a.energy -= lossA; b.energy -= lossB;
            Spark(a.p - n * a.radius);
        }

        void Intercept(Shot a, Shot b)
        {
            // Orb > sniper > ordinary/storm. An interceptor always removes
            // the incoming pellet and pays its remaining HP, down to zero.
            if (a.skill == Skill.Orb) { Shot tmp = a; a = b; b = tmp; }
            Spark(a.p);
            if (a.skill == Skill.Snipe && b.skill == Skill.Snipe)
            {
                // Both pellets are interceptors. Each removes its counterpart.
                a.energy = b.energy = 0;
                return;
            }
            if (lab != null && b.skill == Skill.Orb && lab.teams[b.team].drain > 0)
                GrowOrb(b, a.energy * lab.teams[b.team].drain);
            else if (lab != null && b.skill == Skill.Snipe)
            {
                float pierce = lab.teams[b.team].pierce;
                b.energy = pierce > 0 ? Math.Max(0, b.energy - a.energy / pierce) : 0;
            }
            else b.energy = Math.Max(0, b.energy - a.energy);
            a.energy = 0;
        }

        void Spark(Vector2 point)
        {
            // Merge coincident contacts in the same frame without suppressing
            // the next impact along a moving volley.
            for (int i = flashes.Count - 1; i >= 0; --i)
            {
                Flash f = flashes[i];
                if (f.team == -1 && f.life == 1 && (point - f.p).sqrMagnitude < .000045f) return;
            }
            AddFlash(-1, point, .016f, .16f);
        }
    }
}
