using System;
using UnityEngine;

namespace Tide
{
    // An optional, write-only sink for the simulation. No camera, clock or
    // random state is read here. Positions are in the 1000 x 1000 cell space.
    internal sealed class BattleEffects
    {
        internal enum Kind
        {
            Gun, Storm, Orb, Dust, Strike, Breach,
            Reload, Tempest, Barrier, Collapse, Launch, Rebound, Contact, Shatter, Nova, Convergence
        }

        internal struct Burst
        {
            internal Kind kind;
            internal Vector2 point, direction, tail;
            internal int team, previous, tick;
            internal float size;
        }

        struct Patch
        {
            public int count, stolen, cell, enemy;
            public Vector2 direction;
            public bool opening;
        }

        // One representative *paid* cell per 64x64 sector, attacker and skill.
        // A 720-pellet wave cannot consume the slots reserved for skill casts.
        const int Across = (Battle.GridSize + 63) / 64;
        const int Sectors = Across * Across;
        const int Slots = Sectors * 5 * 4;
        internal const int History = 48;
        internal float Intensity { get; set; } = 1;
        // Only live play subscribes. Repainting frames and warming up a
        // replay's visual history must never replay their sounds.
        internal Action<Burst> Sound;
        readonly Patch[] _patches = new Patch[Slots];
        readonly int[] _touched = new int[Slots];
        struct Cut
        {
            public int tick, length;
            public Vector2 start, end;
        }
        // Several volleys from one launcher can be in flight at the same time.
        readonly Cut[,] _cuts = new Cut[4, 8];
        readonly int[] _lastHit = new int[4];
        int _touchedCount, _majorCursor, _minorCursor;
        internal readonly Burst[] major = new Burst[384], minor = new Burst[1536];

        internal void Reset()
        {
            Array.Clear(major, 0, major.Length);
            Array.Clear(minor, 0, minor.Length);
            Array.Clear(_cuts, 0, _cuts.Length);
            Array.Clear(_lastHit, 0, 4);
            for (int i = 0; i < _touchedCount; ++i) _patches[_touched[i]] = default;
            _touchedCount = _majorCursor = _minorCursor = 0;
        }

        internal void Capture(int index, Shot s, uint oldOwner)
        {
            int x = index % Battle.GridSize, y = index / Battle.GridSize;
            // The four shells share a single shock front around the impact.
            // Resume individual breach arcs once the shards separate.
            const int mid = Battle.GridSize / 2;
            if (s.opening && (x-mid)*(x-mid) + (y-mid)*(y-mid) < 100*100) return;
            int key = (s.team + (int)s.skill * 4) * Sectors + (y >> 6) * Across + (x >> 6);
            ref var patch = ref _patches[key];
            if (patch.count++ == 0) _touched[_touchedCount++] = key;
            // Prefer a contested cell, even when only the last pellet stole land.
            // Sample at powers of two to bound the cost of dense capture patches.
            int n = oldOwner != 0 ? ++patch.stolen : patch.count;
            if ((n & (n-1)) != 0 || (oldOwner == 0 && patch.stolen != 0)) return;
            patch.cell = index;
            patch.enemy = (int)oldOwner - 1;
            patch.direction = s.to - s.from;
            patch.opening = s.opening;
        }

        internal void Flush(int tick)
        {
            for (int i = 0; i < _touchedCount; ++i)
            {
                int key = _touched[i];
                var patch = _patches[key];
                _patches[key] = default;
                int team = (key / Sectors) % 4;
                Skill skill = (Skill)(key / Sectors / 4);
                Vector2 p = new Vector2(patch.cell % Battle.GridSize + .5f, patch.cell / Battle.GridSize + .5f);
                Vector2 d = patch.direction.sqrMagnitude < 1e-10f ? Vector2.right : patch.direction.normalized;
                float power = Mathf.Clamp01(patch.count / 260f);
                bool hostile = patch.stolen > 0;
                if (skill == Skill.Snipe && hostile)
                {
                    // Stagger the 144 fragments to keep the shock front and
                    // their four distinct colours visible through the sparks.
                    if (!patch.opening || ((tick + team) & 1) == 0)
                        CutTerritory(tick,team,p,d,power,patch.enemy,patch.opening);
                    continue;
                }

                Kind kind = skill == Skill.Storm ? Kind.Storm : skill == Skill.Orb ? Kind.Orb :
                    skill == Skill.Snipe ? Kind.Dust : Kind.Gun;
                // Stagger adjacent sectors of a wave rather than lighting the
                // entire circumference with another continuous ring.
                if (kind == Kind.Storm && ((tick + key*3) & 3) != 0) continue;
                float strength = (.65f + .35f*power) * (hostile ? 1 : .59f);
                minor[_minorCursor] = new Burst { kind = kind, tick = tick, team = team,
                    previous = patch.enemy, point = p, direction = d, size = strength };
                _minorCursor = (_minorCursor+1) % minor.Length;
            }
            _touchedCount = 0;
        }

        void CutTerritory(int tick, int team, Vector2 p, Vector2 direction, float power, int enemy, bool opening)
        {
            // Merge hits straddling sector boundaries. Link arcs only between
            // real enemy captures. The anchor expires if the beam leaves land.
            int nearest = -1, oldest = 0;
            float radiusSq = 48*48;
            for (int i = 0; i < _cuts.GetLength(1); ++i)
            {
                ref var c = ref _cuts[team,i];
                if (c.tick < _cuts[team,oldest].tick) oldest = i;
                if (c.length == 0 || tick-c.tick > 2) continue;
                float sq = (p-c.end).sqrMagnitude;
                if (sq >= radiusSq) continue;
                if (tick == c.tick) return;
                radiusSq = sq;
                nearest = i;
            }
            bool entry = nearest < 0;
            ref var cut = ref _cuts[team,entry ? oldest : nearest];
            if (entry) cut = new Cut { start = p };
            cut.end = p;
            cut.tick = tick;
            Vector2 tail = Vector2.zero;
            if (++cut.length >= 6)
            {
                tail = cut.start - p;
                cut.start = p;
                cut.length = 1;
            }
            // The opening already had one shared blast at the crossover.
            Add(entry && !opening ? Kind.Breach : Kind.Strike, tick, team, p, direction,
                opening ? .44f : .68f + .32f*power, enemy, tail);
        }

        void Add(Kind kind, int tick, int team, Vector2 point, Vector2 direction, float size,
            int previous = -1, Vector2 tail = default)
        {
            major[_majorCursor] = new Burst { kind = kind, team = team, previous = previous,
                point = point, direction = direction, tick = tick, size = size, tail = tail };
            Sound?.Invoke(major[_majorCursor]);
            _majorCursor = (_majorCursor+1) % major.Length;
        }

        internal void Cast(int tick, BaseState b, Skill skill, float power)
        {
            if (skill == Skill.Snipe) return; // charge and release use the moving muzzle
            Kind k = skill == Skill.Gun ? Kind.Reload : skill == Skill.Storm ? Kind.Tempest :
                skill == Skill.Orb ? Kind.Collapse : Kind.Barrier;
            float radius = b.MuzzleRadius * Battle.GridSize;
            Add(k, tick, b.team, b.p * Battle.GridSize, b.dir,
                k == Kind.Barrier || k == Kind.Tempest ? radius : .64f + power*.36f);
        }

        internal void Impact(Kind kind, int tick, int team, Vector2 uv, Vector2 direction, float size = 1)
        {
            if (kind == Kind.Contact)
            {
                if (_lastHit[team] == tick) return;
                _lastHit[team] = tick;
            }
            Add(kind, tick, team, uv * Battle.GridSize, direction, size);
        }
    }
}
