using System;
using System.Collections.Generic;
using UnityEngine;

namespace Tide
{
    public sealed partial class Battle
    {
        internal const int GridSize = 1000;
        internal const double CellHp = 4;
        internal const float ShortTrail = 1.5f, OrbTrail = 5.5f;
        internal const float StormTrail = .52f * 2.8f / StormSpeed;
        // The renderer reads these very same cells. Low to high: owner + 1 (0 neutral),
        // trail kind, intensity, and the last passage tick. Age affects light only.
        internal readonly uint[] cells = new uint[GridSize * GridSize];
        internal int tick;
        readonly int[] _area = new int[5];

        // Only the final position is retained for a brief fade, never a live collider.
        internal const int GunFadeTicks = 3;
        internal readonly List<(Vector2 point, int team, int tick)> gunEnds = new(24);

        void SeedTerritory(BaseState b)
        {
            float r = b.MuzzleRadius * GridSize;
            int cx = Mathf.RoundToInt(b.p.x * GridSize), cy = Mathf.RoundToInt(b.p.y * GridSize);
            int reach = Mathf.CeilToInt(r);
            for (int y = cy - reach; y < cy + reach; ++y)
            for (int x = cx - reach; x < cx + reach; ++x)
            {
                float dx = x + .5f - cx, dy = y + .5f - cy;
                if (dx * dx + dy * dy > r * r) continue;
                cells[y * GridSize + x] = (uint)(b.team + 1);
                _area[b.team + 1]++;
            }
        }

        void UpdateShares()
        {
            for (int i = 0; i < 4; ++i) bases[i].share = _area[i+1] / (float)cells.Length;
        }

        // A tile always has its full cost again on capture. Returning through
        // friendly territory refreshes the thread but never charges it twice.
        bool Visit(int index, Shot s, uint stamp, int strength)
        {
            uint old = cells[index], owner = old & 7, next = stamp & 7;
            if (owner != next)
            {
                if (s.energy < CellHp) { s.energy = 0; return false; }
                s.energy -= CellHp;
                _area[owner]--;
                _area[next]++;
                cells[index] = next;
                TrackOwnership(index, next);
            }
            if (strength > 0)
            {
                if (owner == next)
                {
                    int age = tick - (int)(old >> 10);
                    int oldKind = (int)((old >> 3) & 7);
                    int previous = (int)((old >> 6) & 15);
                    // Short glints are also drawn separately. They must not cut
                    // holes through a longer-lived friendly ribbon or lattice.
                    if (s.skill == Skill.Gun || s.skill == Skill.Snipe)
                    {
                        if ((oldKind == 2 && age < (StormTrail - ShortTrail) * 60) ||
                            (oldKind == 4 && age < (OrbTrail - ShortTrail) * 60))
                            return s.energy > 0;
                    }
                    if (age < 3) strength = Math.Max(previous, strength);
                }
                cells[index] = stamp | (uint)(strength << 6);
            }
            return s.energy > 0;
        }

        void Advance(Shot s, Vector2 end)
        {
            Vector2 a = s.p * GridSize, b = end * GridSize;
            s.p = end;
            if (s.assembling) return;
            int kind = s.skill == Skill.Gun ? 1 : s.skill == Skill.Storm ? 2 : s.skill == Skill.Snipe ? 3 : 4;
            uint stamp = (uint)((tick << 10) | (kind << 3) | (s.team + 1));
            if (s.skill == Skill.Orb)
            {
                SweepOrb(s, a, b, stamp);
                return;
            }

            // Rasterize the capsule in travel order along its major axis. This
            // covers the full distance even when a fast shot crosses many tiles.
            float dx = b.x - a.x, dy = b.y - a.y;
            bool vertical = Math.Abs(dy) > Math.Abs(dx);
            float u0 = vertical ? a.y : a.x, v0 = vertical ? a.x : a.y;
            float du = vertical ? dy : dx, dv = vertical ? dx : dy;
            float len2 = du*du + dv*dv;
            float inv = len2 > .000001f ? 1 / len2 : 0;
            float slope = inv == 0 ? 0 : dv / du;
            float r = s.footprint * GridSize;
            float width = r * Mathf.Sqrt(1 + slope*slope);
            float tail = s.radius * GridSize * .56f;
            int lo = Math.Max(0, (int)(u0 + Math.Min(0, du) - r));
            int hi = Math.Min(GridSize-1, (int)(u0 + Math.Max(0, du) + r));
            int first = du >= 0 ? lo : hi, step = du >= 0 ? 1 : -1;
            for (int j = 0, u = first; j <= hi-lo; ++j, u += step)
            {
                float x = u + .5f - u0;
                float mid = v0 + Math.Min(Math.Max(x, Math.Min(du,0)), Math.Max(du,0)) * slope;
                int vMin = Math.Max(0, (int)(mid - width)), vMax = Math.Min(GridSize-1, (int)(mid + width));
                for (int v = vMin; v <= vMax; ++v)
                {
                    float y = v + .5f - v0;
                    float t = Clamp01((x*du + y*dv) * inv);
                    float pu = x - t*du, pv = y - t*dv;
                    float d2 = pu*pu + pv*pv;
                    if (d2 > r*r) continue;
                    int index = vertical ? u * GridSize + v : v * GridSize + u;
                    int ink = d2 >= (tail+.5f)*(tail+.5f) ? 0 :
                        Math.Min(15, (int)(15 * (tail + .5f - Mathf.Sqrt(d2)) + .5f));
                    if (!Visit(index, s, stamp, ink))
                    {
                        // A pellet can run out halfway through a step. Its final tip
                        // belongs at the exhausted cell, not at the predicted endpoint.
                        if (s.skill == Skill.Gun)
                        {
                            s.p = Vector2.Lerp(a, b, t) / GridSize;
                            gunEnds.Add((s.p, s.team, tick));
                        }
                        return;
                    }
                }
            }
        }

        // The orb's interior was already claimed last tick. Sweep its advancing
        // rim and stamp its trailing rim as it passes, independent of frame rate.
        void SweepOrb(Shot s, Vector2 a, Vector2 b, uint stamp)
        {
            float r = s.radius * GridSize;
            float inner = s.painted ? Math.Max(0, r - (b-a).magnitude - 1.5f) : 0;
            s.painted = true;
            int top = Math.Max(0, (int)(b.y-r)), bottom = Math.Min(GridSize-1, (int)(b.y+r));
            for (int y = top; y <= bottom; ++y)
            {
                float dy = y + .5f - b.y, dy2 = dy*dy;
                if (dy2 > r*r) continue;
                float dx = Mathf.Sqrt(r*r - dy2);
                int left = Math.Max(0, Mathf.CeilToInt(b.x - dx - .5f));
                int right = Math.Min(GridSize-1, Mathf.FloorToInt(b.x + dx - .5f));
                float skip = dy2 < inner*inner ? Mathf.Sqrt(inner*inner - dy2) : 0;
                int skipLo = Mathf.CeilToInt(b.x - skip - .5f), skipHi = Mathf.FloorToInt(b.x + skip - .5f);
                for (int x = left; x <= right; ++x)
                {
                    if (skip > 0 && x >= skipLo && x <= skipHi) { x = skipHi; continue; }
                    float side = ((x + .5f - b.x) * s.dir.y - dy * s.dir.x) / r;
                    int ink = 10 + (int)(5 * side * side + .5f);
                    if (!Visit(y * GridSize + x, s, stamp, ink)) return;
                }
            }
        }
    }
}
