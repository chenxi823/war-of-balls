using System;
using UnityEngine;

namespace Tide
{
    public sealed partial class Battle
    {
        internal readonly LabRules lab;
        internal Action<int, int> Transfer;

        // The original guard map covers non-overlapping patrol areas. At high
        // range settings a single tile can threaten all four bases. Count tiles
        // per block to skip neutral and friendly areas when searching farther.
        const int BlockSize = 25, BlockCount = GridSize / BlockSize;
        int[] _labBlocks;

        void TrackLabTile(int index, uint owner, uint next)
        {
            _labBlocks ??= new int[BlockCount * BlockCount * 4];
            int start = ((index / GridSize / BlockSize) * BlockCount + index % GridSize / BlockSize) * 4;
            if (owner != 0) _labBlocks[start + (int)owner - 1]--;
            _labBlocks[start + (int)next - 1]++;
        }

        int ExtendedGuardTarget(BaseState home, float distanceSq)
        {
            if (_labBlocks == null) return -1;
            int best = -1;
            float cx = home.p.x * GridSize, cy = home.p.y * GridSize;
            for (int i = 0; i < _labBlocks.Length; i += 4)
            {
                int x = (i / 4 % BlockCount) * BlockSize, y = (i / 4 / BlockCount) * BlockSize;
                float dx = Mathf.Clamp(cx, x, x + BlockSize) - cx;
                float dy = Mathf.Clamp(cy, y, y + BlockSize) - cy;
                if (dx*dx + dy*dy > distanceSq) continue;
                bool enemy = false;
                for (int t = 0; t < 4; t++)
                    if (_labBlocks[i + t] > 0 && !Allied(home.team, t)) { enemy = true; break; }
                if (!enemy) continue;
                for (int row = y; row < y + BlockSize; ++row)
                for (int col = x; col < x + BlockSize; ++col)
                {
                    dx = col + .5f - cx;
                    dy = row + .5f - cy;
                    float d2 = dx*dx + dy*dy;
                    if (d2 > distanceSq) continue;
                    int index = row * GridSize + col;
                    uint owner = cells[index] & 7;
                    if (owner == 0 || FriendlyTile(owner, home.team)) continue;
                    best = index;
                    distanceSq = d2;
                }
            }
            return best;
        }

        void ConfigureLabBase(BaseState b)
        {
            var rules = b.rules = lab.teams[b.team];
            b.alive = rules.alliance >= 0;
            b.ammo = b.alive ? rules.ammo : 0;
            b.shield = b.alive ? Math.Min(rules.shield, rules.maxShield) : 0;
            if (!b.alive) b.hp = 0;
            b.rimRadius = ShieldRadius(b);
        }

        internal bool Allied(int a, int b) => a == b ||
            lab != null && a >= 0 && b >= 0 && lab.teams[a].alliance >= 0 &&
            lab.teams[a].alliance == lab.teams[b].alliance;

        internal void AddShield(BaseState home, double amount)
        {
            if (lab == null) home.shield += amount;
            else if (home.alive && home.hp > 0)
                home.shield = Math.Min(home.rules.maxShield, LabRules.Cap(home.shield + amount));
        }

        void StepLabResources(BaseState home, float dt, double decay)
        {
            var rules = home.rules;
            float seconds = dt / TideGame.BasePace;
            double income = (rules.regen + rules.territoryShield * home.share) * seconds;
            double old = home.shield;
            home.shield = Math.Min(rules.maxShield, LabRules.Cap(old + income -
                (old > 0 ? decay * rules.decay * dt : 0)));
            if (old > 0 && home.shield <= 0) BreakShield(home);
            home.ammo = LabRules.Cap(home.ammo + rules.territoryAmmo * home.share * seconds);
        }

        internal double GrowthFactor(int team)
        {
            var home = bases[team];
            var rules = home.rules;
            if (rules == null) return 1;
            double gain = 1;
            if (rules.growthMode == 1) gain += rules.growthBonus * (1d - home.share);
            if (rules.growthMode == 2) gain += rules.growthBonus * (double)home.share;
            if (rules.reward == 3) gain += (double)rules.growthBonus * home.bonus;
            return LabRules.Cap(gain);
        }

        void AwardLoot(BaseState victim)
        {
            int t = victim.lastKiller;
            if (t < 0 || Allied(t, victim.team)) return;
            var killer = bases[t];
            if (!killer.alive || killer.hp <= 0 || !killer.rules.loot) return;
            killer.ammo = LabRules.Cap(killer.ammo + victim.ammo);
            victim.ammo = 0;
            Transfer?.Invoke(victim.team, t);
        }

        bool OnlyAlliesRemain(int survivor)
        {
            foreach (var b in bases)
                if (b.alive && !Allied(b.team, survivor)) return false;
            return true;
        }

        double LabScore(BaseState b)
        {
            if (lab.winMode == 1) return _area[b.team + 1];
            if (lab.winMode == 3) return b.shield;
            double total = 0;
            foreach (double n in b.totals) total += n;
            if (lab.winMode == 2) return total;
            return b.hp * 2 + b.shield + b.share * 2e7 + b.breaks * 1e6 + b.bonus * 5e5 + total * .01;
        }

        // A score can dwarf any numeric survival bonus in the lab. First decide
        // which alliances are eligible, then sum scores and pick a representative.
        internal void FinishLab()
        {
            if (lab == null || winner >= 0) return;
            int priority = 0;
            foreach (var b in bases)
                priority = Math.Max(priority, b.alive ? 2 : b.Reviving ? 1 : 0);
            int best = 0;
            double bestAlliance = double.NegativeInfinity, bestIndividual = double.NegativeInfinity;
            foreach (var b in bases)
            {
                if (b.rules.alliance < 0 || (b.alive ? 2 : b.Reviving ? 1 : 0) != priority) continue;
                double individual = LabScore(b), sum = 0;
                foreach (var ally in bases) if (Allied(b.team, ally.team)) sum += LabScore(ally);
                if (sum < bestAlliance || sum == bestAlliance && individual <= bestIndividual) continue;
                best = b.team;
                bestIndividual = individual;
                bestAlliance = sum;
            }
            SetWinner(best);
        }
    }
}
