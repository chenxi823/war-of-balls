using System;
using System.Collections.Generic;
using UnityEngine;

namespace Tide
{
    public sealed partial class Battle
    {
        // Limits are per team. A burst of extra casts can add energy to a
        // living projectile without allocating another set of colliders.
        internal const int MaxLabGuns = 1024, MaxLabOrbs = 32;
        internal const int MaxLabSnipers = 240, MaxLabStorm = 1440, MaxLabGroups = 4;
        readonly int[] _labGuns = new int[4], _labOrbs = new int[4];
        readonly double[] _labGunPhase;
        readonly List<Shot> _attractors = new List<Shot>(8);

        static double LabPayout(LabTeam rules, Skill skill, double amount)
        {
            double factor = skill switch
            {
                Skill.Gun => rules.gunPower,
                Skill.Shield => rules.shieldPower,
                Skill.Storm => rules.stormPower,
                Skill.Snipe => rules.snipePower,
                Skill.Orb => rules.orbPower,
                _ => 0
            };
            return LabRules.Cap(amount * factor);
        }

        void StepLabGun(int team, BaseState home, float dt)
        {
            // Preserve the initial stagger. After warmup, track the fraction
            // of one volley earned so rate changes take effect immediately.
            // Chaos can switch from an extremely low rate to 1000/s.
            var rules = home.rules;
            double rate = Math.Min(1000, (double)rules.gunRate) / TideGame.BasePace;
            if (_gunCd[team] > 0)
            {
                _gunCd[team] -= dt;
                if (_gunCd[team] > 0) return;
                dt = -_gunCd[team];
                if (rate > 0) _labGunPhase[team] = 1;
            }
            if (rate <= 0) return;
            double due = _labGunPhase[team] + dt * rate;
            int volleys = (int)due;
            _labGunPhase[team] = due - volleys;
            for (int i=0; i<volleys && _labGuns[team]<MaxLabGuns; ++i)
                FireLabGun(team, home, rules);
        }

        void FireLabGun(int team, BaseState home, LabTeam rules)
        {
            bool defense = home.defenseAim.HasValue;
            float power = defense ? rules.defensePower : 1f;
            if (rules.gunCost <= 0 || power <= 0 || _labGuns[team] >= MaxLabGuns) return;
            const float muzzle = 17f / 480f;
            bool inside = defense && (home.defenseAim.Value - home.p).sqrMagnitude < muzzle * muzzle;
            int count = Mathf.Min(rules.barrels, MaxLabGuns - _labGuns[team]);
            for (int i = 0; i < count; ++i)
            {
                double cost = rules.gunCost == 1d / 2400 ? home.ammo * .03 / GunRate : home.ammo * rules.gunCost;
                double energy = Math.Min(cost * power, home.ammo);
                if (energy <= 0) break;
                if (!rules.infiniteAmmo) home.ammo -= energy;
                float jitter = (float)_gunSpread.NextDouble() - .5f;
                float fan = count == 1 ? 0 : (i / (float)(count - 1) - .5f) * .52f;
                float angle = (fan + (defense ? 0 : jitter * .115f)) * rules.spread;
                Vector2 dir = angle == 0 ? home.dir : Rot(home.dir, angle);
                float speed = (.59f + (float)_gunSpread.NextDouble() * .14f) * rules.gunSpeed;
                SpawnShot(team, Skill.Gun, inside ? home.p : home.p + dir * muzzle,
                    dir, GunRadius, speed, float.PositiveInfinity, energy);
            }
        }

        void RecyclePellets(Shot[] members)
        {
            if (_pelletPool.Count >= 4 * (2 * MaxLabGroups + 1)) _pelletPool.RemoveAt(0);
            _pelletPool.Add(members);
        }

        // Respect both the number of groups and the actual number of heads.
        // Their sizes can differ if a rule changed while one was in flight.
        bool CombineIfFull(int team, Skill skill, double amount, LabTeam rules)
        {
            int groups = 0, active = 0;
            if (skill == Skill.Storm)
            {
                Wave newest = null;
                foreach (var w in waves)
                {
                    if (w.team != team || w.members == null) continue;
                    groups++;
                    active += w.members.Length;
                    if (newest == null || w.elapsed < newest.elapsed) newest = w;
                }
                if (newest == null || groups < MaxLabGroups && active + rules.stormCount <= MaxLabStorm) return false;
                newest.energy = Reinforce(newest.members, amount);
                return true;
            }

            if (skill == Skill.Orb && _labOrbs[team] < MaxLabOrbs) return false;
            Shot recent = null;
            foreach (var shot in shots)
            {
                if (shot.team != team || shot.skill != skill || shot.opening) continue;
                if (recent == null || shot.age < recent.age) recent = shot;
                groups++;
                active += shot.members?.Length ?? 0;
            }
            if (recent == null) return false;
            if (skill == Skill.Orb) GrowOrb(recent, amount);
            else
            {
                if (groups < MaxLabGroups && active + rules.snipeCount <= MaxLabSnipers) return false;
                recent.energy = Reinforce(recent.members, amount);
            }
            return true;
        }

        static double Reinforce(Shot[] members, double amount)
        {
            int alive = 0;
            double sum = 0;
            foreach (var p in members)
            {
                if (p.energy <= 0) continue;
                ++alive;
                sum += p.energy;
            }
            if (alive == 0 || sum >= LabRules.Maximum) return sum;
            double gain = Math.Min(amount, LabRules.Maximum - sum) / alive;
            foreach (var p in members) if (p.energy > 0) p.energy += gain;
            return sum + gain * alive;
        }

        void RetainOnBounce(Shot s)
        {
            if (lab == null) s.energy *= PelletRetention;
            else
            {
                float factor = lab.teams[s.team].retention;
                s.energy = LabRules.Cap(s.energy * (factor == .8f ? PelletRetention : factor));
            }
        }

        float OrbRadiusFor(int team, double hp)
        {
            float radius = OrbRadius(hp);
            // Leave enough room for an outward deathrattle at a corner.
            return lab == null ? radius : Mathf.Clamp(radius * lab.teams[team].orbSize, .002f, .125f);
        }

        double CollisionLoss(int team, double a, double b) =>
            lab == null || lab.teams[team].orbLoss == .8f ? OrbExchange(a, b) :
            lab.teams[team].orbLoss * Math.Min(a, b);

        void GrowOrb(Shot orb, double gain)
        {
            orb.energy = LabRules.Cap(orb.energy + gain);
            float radius = OrbRadiusFor(orb.team, orb.energy);
            if (radius > orb.radius) orb.painted = false;
            orb.radius = radius;
        }

        void TrySplitOrb(Shot orb)
        {
            float chance = lab.teams[orb.team].orbSplit;
            if (chance <= 0 || orb.age < orb.splitReady || orb.age >= orb.maxAge ||
                _labOrbs[orb.team] >= MaxLabOrbs || orb.energy * .5 <= 0 || Randf() >= chance) return;

            // Split the remaining budget and lifetime. The newborn enters the
            // next tick, outside the current tick's swept-contact collection.
            orb.energy *= .5;
            float radius = orb.radius = OrbRadiusFor(orb.team, orb.energy);
            Vector2 center = orb.p, dir = orb.dir;
            Vector2 side = new Vector2(-dir.y, dir.x) * (radius + .0005f);
            orb.p = ClampUv(center + side, radius);
            orb.dir = Rot(dir, .58f);
            orb.painted = false;
            var sibling = SpawnShot(orb.team, Skill.Orb, ClampUv(center - side, radius),
                Rot(dir, -.58f), radius, orb.speed, orb.maxAge, orb.energy);
            sibling.age = orb.age;
            sibling.splitReady = orb.splitReady = orb.age + .25f;
        }

        // Guns turn toward an orb. Sniper and storm paths are analytic, so
        // keep only their small displacement from the unperturbed trajectory.
        void PullProjectiles(float dt)
        {
            _attractors.Clear();
            foreach (var shot in shots)
                if (shot.skill == Skill.Orb && lab.teams[shot.team].attraction > 0) _attractors.Add(shot);
            foreach (var s in _moving)
            {
                if (s.skill == Skill.Orb || s.assembling || s.energy <= 0) continue;
                if (_attractors.Count == 0 && s.pullOffset.sqrMagnitude == 0) continue;
                Vector2 toward = Vector2.zero;
                float strength = 0;
                foreach (var orb in _attractors)
                {
                    Vector2 delta = orb.p - s.p;
                    float reach = orb.radius + .16f;
                    float distanceSq = delta.sqrMagnitude;
                    if (distanceSq >= reach * reach || Allied(s.team, orb.team)) continue;
                    float pull = lab.teams[orb.team].attraction * (1f - distanceSq / (reach * reach));
                    if (pull <= strength) continue;
                    strength = pull;
                    toward = delta;
                }
                if (s.skill == Skill.Gun)
                {
                    if (strength <= 0) continue;
                    s.dir = Norm(Vector2.Lerp(s.dir, toward.normalized, strength * 8f * dt), s.dir);
                    s.to = ClampUv(s.p + s.dir * (s.speed * dt), s.radius);
                }
                else
                {
                    Vector2 offset = strength > 0 ?
                        Vector2.ClampMagnitude(s.pullOffset + toward.normalized * (strength * dt * .12f), .16f) :
                        Vector2.MoveTowards(s.pullOffset, Vector2.zero, .2f * dt);
                    Vector2 end = ClampUv(s.to + offset, s.radius);
                    s.pullOffset = end - s.to;
                    s.to = end;
                }
            }
        }
    }
}
