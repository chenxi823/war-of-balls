using System;
using System.Collections.Generic;
using UnityEngine;

namespace Tide
{
    public sealed partial class Battle
    {
        internal const float MaxRimRadius = 61f / 480f;
        const float DefenseTurnFactor = 20f;

        // The four largest guard circles never overlap. Sort one corner's cells
        // by distance to the rendered cell centre, then mirror the lookup.
        static class GuardMap
        {
            internal static readonly int[] Code = new int[GridSize * GridSize];
            internal static readonly int[] Tiles;
            internal static readonly float[] DistanceSq;

            static GuardMap()
            {
                int origin = Mathf.RoundToInt(Corners[0].x * GridSize);
                int reach = Mathf.CeilToInt(BaseState.DefenseRadiusFactor * MaxRimRadius * GridSize);
                var keys = new List<long>();
                for (int y = 0; y <= origin + reach; ++y)
                for (int x = 0; x <= origin + reach; ++x)
                {
                    // Integer half-cells keep the sort exact at the circle edge.
                    int dx = 2 * (x - origin) + 1;
                    int dy = 2 * (y - origin) + 1;
                    int d2 = dx*dx + dy*dy;
                    if (d2 <= 4 * reach * reach)
                        keys.Add(((long)d2 << 32) | (uint)(y * GridSize + x));
                }
                keys.Sort();
                Tiles = new int[4 * keys.Count];
                DistanceSq = new float[keys.Count];
                for (int rank = 0; rank < keys.Count; ++rank)
                {
                    int index = (int)keys[rank], x = index % GridSize, y = index / GridSize;
                    DistanceSq[rank] = (keys[rank] >> 32) * .25f;
                    for (int t = 0; t < 4; ++t)
                    {
                        int tile = ((t & 2) == 0 ? y : GridSize-1-y) * GridSize +
                                   ((t & 1) == 0 ? x : GridSize-1-x);
                        int code = rank * 4 + t;
                        Tiles[code] = tile;
                        Code[tile] = code + 1;
                    }
                }
            }
        }

        // One bit per cell. Ownership changes update only the affected guard.
        // The first set bit is the nearest intrusion, even when the rim shrinks.
        sealed class GuardCells
        {
            readonly uint[] words = new uint[(GuardMap.DistanceSq.Length + 31) / 32];
            int first = int.MaxValue;

            internal void Set(int rank, bool hostile)
            {
                int word = rank >> 5;
                uint bit = 1u << (rank & 31);
                if (hostile)
                {
                    words[word] |= bit;
                    if (word < first) first = word;
                }
                else words[word] &= ~bit;
            }

            internal int Nearest()
            {
                while (first < words.Length && words[first] == 0) ++first;
                if (first >= words.Length) return -1;
                uint bits = words[first];
                int rank = first * 32;
                while ((bits & 1u) == 0) { ++rank; bits >>= 1; }
                return rank;
            }
        }

        readonly GuardCells[] _intrusions = { new(), new(), new(), new() };

        void TrackOwnership(int index, uint owner)
        {
            int code = GuardMap.Code[index] - 1;
            if (code < 0) return;
            int team = code & 3;
            _intrusions[team].Set(code >> 2, owner != 0 && !FriendlyTile(owner, team));
        }

        // A large orb can enter the circle while its centre is still outside.
        // Use its surface for distance, but aim straight at its centre.
        void ConsiderPellet(Shot shot, BaseState home, ref float nearest, ref Vector2? aim)
        {
            if (shot.energy <= 0 || Allied(shot.team, home.team)) return;
            float bound = nearest + shot.radius;
            float d2 = (shot.p - home.p).sqrMagnitude;
            if (d2 > bound * bound) return;
            float distance = Mathf.Max(0, Mathf.Sqrt(d2) - shot.radius);
            if (aim.HasValue && distance >= nearest) return;
            nearest = distance;
            aim = shot.p;
        }

        internal Vector2? NearestThreat(BaseState home) => NearestThreat(home, out _);

        Vector2? NearestThreat(BaseState home, out int cell)
        {
            cell = -1;
            if (home.rules != null && (!home.rules.defense || home.rules.defenseRange <= 0)) return null;
            Vector2? aim = null;

            // Resolve orbs first so even a tile under the core cannot pull
            // the barrel away. Compare surface distances only within this group.
            float nearest = home.OrbDefenseRadius;
            foreach (Shot s in shots)
                if (s.skill == Skill.Orb) ConsiderPellet(s, home, ref nearest, ref aim);
            if (aim.HasValue) return aim;

            nearest = home.DefenseRadius;
            foreach (Shot s in shots)
            {
                if (s.skill == Skill.Orb || Allied(s.team, home.team) || s.energy <= 0) continue;
                if (s.members == null) ConsiderPellet(s, home, ref nearest, ref aim);
                else foreach (Shot p in s.members) ConsiderPellet(p, home, ref nearest, ref aim);
            }
            foreach (Wave wave in waves)
            {
                if (Allied(wave.team, home.team) || wave.members == null) continue;
                foreach (Shot p in wave.members) ConsiderPellet(p, home, ref nearest, ref aim);
            }
            int rank = _intrusions[home.team].Nearest();
            float limit = nearest * GridSize;
            if (rank >= 0 && GuardMap.DistanceSq[rank] <= limit * limit)
            {
                cell = GuardMap.Tiles[4 * rank + home.team];
            }
            else if (lab != null && nearest > BaseState.DefenseRadiusFactor * MaxRimRadius)
                cell = ExtendedGuardTarget(home, limit * limit);
            if (cell >= 0) return new Vector2(cell % GridSize + .5f, cell / GridSize + .5f) / GridSize;
            return aim;
        }

        void RefreshDefense(BaseState home)
        {
            home.defenseCell = -1;
            home.defenseAim = home.alive && winner == -1 ? NearestThreat(home, out home.defenseCell) : null;
        }

        void AimTurret(BaseState home, float dt)
        {
            RefreshDefense(home);
            float step = DegreesPerSecond[home.team] * dt * Mathf.Deg2Rad;
            if (home.rules != null) step *= home.rules.rotation;
            if (home.defenseAim.HasValue)
            {
                Vector2 to = home.defenseAim.Value - home.p;
                float turn = Mathf.Atan2(home.dir.x * to.y - home.dir.y * to.x, Vector2.Dot(home.dir, to));
                float limit = Mathf.Abs(step) * DefenseTurnFactor;
                if (Mathf.Abs(turn) <= limit)
                {
                    home.dir = Norm(to, home.dir);
                    return;
                }
                step = Mathf.Sign(turn) * limit;
            }
            else if (home.team == commander && aimPoint.HasValue)
            {
                home.dir = Norm(aimPoint.Value - home.p, home.dir);
                return;
            }
            // Advance from the actual barrel, including on the first free patrol tick.
            home.dir = Rot(home.dir, step).normalized;
        }
    }
}
