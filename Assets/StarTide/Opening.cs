using UnityEngine;

namespace Tide
{
    public sealed partial class Battle
    {
        static readonly Vector2 Nexus = new Vector2(.5f, .5f);
        const int Plumes = 6, ShardsPerPlume = 6;
        internal const int ShardCount = Plumes * ShardsPerPlume;
        readonly int _openingSeed;
        bool _openingAim;
        float _curl;
        internal int OpeningLeader { get; private set; } = -1;
        internal int OpeningTeams { get; private set; }

        // A free volley for a full match. Neither the skill ledger nor the
        // random streams used for gun spread, marbles and combat are advanced.
        public void BeginOpening()
        {
            if (tick != 0 || _openingAim) return;
            _openingAim = true;
            foreach (var b in bases)
            {
                if (!b.alive) continue;
                // One active launcher hosts the shared effects even when
                // the red corner is disabled in the lab.
                if (OpeningLeader < 0) OpeningLeader = b.team;
                OpeningTeams |= 1 << b.team;
                b.dir = (Nexus - b.p).normalized;
                var bolt = SpawnShot(b.team, Skill.Snipe, b.p + b.dir * b.MuzzleRadius,
                    b.dir, .011f, SnipeSpeed, float.PositiveInfinity, 1000000);
                bolt.opening = true;
                bolt.age = -bolt.ChargeDuration;
            }
        }

        // The incoming filaments form a single capture capsule. They must
        // reach the common focus without annihilating each other in pairs.
        // Only this volley bypasses combat contacts, including shield hits.
        void MoveOpening(Shot bolt, float dt)
        {
            bool gathering = bolt.Charging;
            bolt.age += dt;
            if (bolt.scattered)
            {
                foreach (var shard in bolt.members)
                {
                    if (shard.energy <= 0) continue;
                    float t = Mathf.Clamp01(bolt.age / shard.maxAge);
                    float r = shard.speed * shard.maxAge * t * (1 - .42f * t);
                    Vector2 point = Nexus + Rot(shard.dir, _curl * r) * r;
                    PaintOpening(shard, point, Mathf.Min(shard.radius, .0007f + r * .016f));
                    if (t >= 1) shard.energy = 0;
                }
                return;
            }

            var b = bases[bolt.team];
            if (gathering)
            {
                bolt.p = b.p + bolt.dir * b.MuzzleRadius;
                if (bolt.age >= -.00001f)
                {
                    _openingAim = false;
                    bolt.age = 0;
                    effects?.Impact(BattleEffects.Kind.Launch, tick, bolt.team, bolt.p, bolt.dir, 1.25f);
                    AddFlash(bolt.team, bolt.p, .046f, .14f);
                }
            }
            else
            {
                Vector2 next = Vector2.MoveTowards(bolt.p, Nexus, bolt.speed * dt);
                PaintOpening(bolt, next, bolt.radius);
                if (next == Nexus)
                {
                    Scatter(bolt);
                    return;
                }
            }
            for (int i = 0; i < bolt.members.Length; i++)
                bolt.members[i].p = SnipePoint(bolt, b, i);
        }

        void PaintOpening(Shot shot, Vector2 end, float width)
        {
            shot.from = shot.p;
            shot.to = end;
            shot.footprint = width;
            Advance(shot, end);
        }

        void Scatter(Shot bolt)
        {
            if (bolt.team == OpeningLeader)
                effects?.Impact(BattleEffects.Kind.Convergence, tick, bolt.team, Nexus, Vector2.right);
            bolt.scattered = true;
            bolt.age = 0;
            // Rotate the same seeded pattern by a quarter turn per team.
            // Interleaved fans get equal budgets, reach and spread.
            var rng = new System.Random(_openingSeed);
            float Roll() => (float)rng.NextDouble();
            _curl = (Roll() < .5f ? -1 : 1) * (1.1f + Roll() * .85f);
            float phase = Roll() * 2 * Mathf.PI;
            float step = Mathf.PI * .5f / Plumes;
            double budget = bolt.energy / ShardCount;
            for (int i = 0; i < bolt.members.Length; i++)
            {
                var p = bolt.members[i];
                if (i >= ShardCount) { p.energy = 0; continue; }
                // Six groups per quadrant. Permute the colour order of each
                // group around the full circle without giving a side more rays.
                int group = i / ShardsPerPlume;
                int slot = (group * 5) % Plumes;
                float a = phase + step * (slot + (i % ShardsPerPlume + .2f + .6f * Roll()) / ShardsPerPlume);
                p.dir = Rot(bolt.dir, a + (group % 4) * Mathf.PI * .5f);
                p.p = p.from = p.to = Nexus;
                p.opening = p.scattered = true;
                p.energy = budget;
                p.radius = .0036f + .003f * Roll();
                float reach = .176f + .205f * Roll();
                p.maxAge = .62f + .52f * Roll();
                p.speed = reach / (.58f * p.maxAge);
            }
        }
    }
}
