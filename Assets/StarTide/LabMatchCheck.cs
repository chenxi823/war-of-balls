#if UNITY_EDITOR
using System;
using UnityEngine;

namespace Tide
{
    public sealed partial class Battle
    {
        public static void CheckLabMatch()
        {
            const float dt = 1f / 60;
            void Check(bool ok, string label)
            {
                if (!ok) throw new InvalidOperationException("Lab match: " + label);
            }
            var rules = new LabRules { lightStart = 0, lightRate = 3000, limit = 0, overtime = 0 };
            foreach (var r in rules.teams) { r.territory = 0; r.ammo = 0; r.decay = 0; }
            rules.teams[1].alliance = 0;
            rules.teams[3].alliance = -1;
            var red = rules.teams[0];
            red.defenseRange = 2;
            red.gunTileCost = 4;
            red.tileHeal = 10;
            red.maxShield = red.shield + 12;
            red.loot = true;
            var blue = rules.teams[2];
            blue.revives = 2;
            blue.reviveFactor = .25f;
            blue.maxShield = 40;

            var battle = new Battle(78, new Balance(), rules);
            var home = battle.bases[0];
            var foe = battle.bases[2];
            battle.Step(dt);
            Check(!battle.bases[3].alive && battle.lightPoints.Count == 0, "empty map and inactive team");
            var gun = new Shot { energy = 50, team = 0, skill = Skill.Gun };
            const int cell = 130 * GridSize + 450;
            battle.Visit(cell, gun, 1, 0);
            Check(gun.energy == 46 && home.shield == red.shield + 10, "tile cost and healing");
            battle.Step(dt);
            Check(battle.lightPoints.Count == 100 && battle.lightPoints.TrueForAll(p => p.team == 0),
                "all lights spawned at the sole occupied cell");
            gun.team = 1;
            battle.Visit(cell, gun, 2, 0);
            Check(battle.cells[cell] == 1 && gun.energy == 46 && !battle.NearestThreat(home).HasValue,
                "friendly crossing and guard");
            gun.team = 2;
            battle.Visit(cell, gun, 3, 0);
            battle.RefreshDefense(home);
            Check(home.defenseCell == cell, "extended guard range");
            red.defense = false;
            Check(!battle.NearestThreat(home).HasValue, "disabled guard");
            red.defense = true;
            gun.team = 0;
            battle.Visit(cell, gun, 1, 0);
            Check(!battle.NearestThreat(home).HasValue && home.shield == red.maxShield,
                "shield clamp and recapture");

            int added = 0;
            battle.Bonus = t => { added++; return true; };
            red.levelBalls = 3;
            red.lightsNeeded = 1;
            rules.lightRate = 0;
            battle.lightPoints.Clear();
            for (int kind = 0; kind <= 4; ++kind)
            {
                red.reward = kind;
                red.levelAmount = 10;
                red.snipeWeight = red.orbWeight = red.stormWeight = red.shieldWeight = 0;
                battle.lightPoints.Add(new LightPoint { team = 0 });
                battle.Step(dt);
                if (kind == 3) Check(battle.GrowthFactor(0) == 5, "level growth bonus");
            }
            Check(added == 3 && home.bonus == 5 && home.awardedMarbles == 3 && home.lastMarbleAward == 0 &&
                  home.lights == 0 && home.ammo == 20 && home.totals[(int)Skill.Gun] == 10,
                "all five rewards, weighted random skill");

            int transferred = 0, revived = 0;
            battle.SuspendForRevive = _ => 200;
            battle.ResumeAfterRevive = t => revived++;
            battle.Transfer = (from, to) => { if (from == 2 && to == 0) transferred++; };
            foe.ammo = 100;
            foe.totals[0] = 1e100;
            for (int i = 0; i < 2; ++i)
            {
                foe.shield = 0;
                battle.ApplyHit(foe, 1, 0);
                battle.ResolveOutcome(dt);
                Check(foe.Reviving && battle.winner == -1 && transferred == 0, "pending revival");
                for (int n = 0; n < 62; ++n) battle.ResolveOutcome(dt);
                Check(foe.alive && foe.shield == 40 && revived == i + 1, "repeated capped revival");
            }
            foe.shield = 0;
            battle.ApplyHit(foe, 1, 0);
            battle.ResolveOutcome(dt);
            Check(transferred == 1 && home.ammo == 120 && foe.ammo == 0, "loot on final knockout");
            Check(battle.winner == 0 && battle.bases[1].alive && !foe.alive, "allied victory over a high scorer");

            var timed = new LabRules { limit = .1f, winMode = 2 };
            foreach (var r in timed.teams) r.territory = 16;
            timed.teams[0].alliance = 1;
            timed.teams[0].growthMode = 2;
            battle = new Battle(79, new Balance(), timed);
            Check(battle.MapFull && battle.GrowthFactor(0) == 1.25, "overlapping starting areas");
            battle.bases[0].totals[0] = 20;
            battle.bases[1].totals[0] = 25;
            battle.bases[2].totals[0] = 40;
            for (int i = 0; i < 4; i++) battle.Step(dt);
            Check(battle.winner == 1 && battle.bases[0].alive, "alliance scores and timed finish");
            battle = new Battle(80, new Balance(), new LabRules { limit = 0, winMode = 3 });
            battle.bases[3].shield = 1e100;
            battle.FinishLab();
            Check(battle.winner == 3, "manual finish without timer");
            // Any colour can fire across any other member's territory. A
            // passage may update light but must never count as a capture.
            var allies = new LabRules();
            foreach (var team in allies.teams) { team.alliance = 0; team.tileHeal = 100; }
            battle = new Battle(81, new Balance(), allies) { tick = 20, effects = new BattleEffects() };
            var skills = new[] { Skill.Gun, Skill.Storm, Skill.Snipe, Skill.Orb };
            uint Offset(int tile) => (battle.TrailOffsets[tile >> 4] >> (2 * (tile & 15))) & 3u;
            Check(battle.TrailOffsets == null, "allocated allied colours before the first crossing");
            for (int k = 0; k < skills.Length; k++)
            for (int team = 0; team < 4; ++team)
            for (uint owner = 1; owner <= 4; ++owner)
            {
                if (owner == team + 1) continue;
                var shot = new Shot { skill = skills[k], team = team, energy = 400 };
                uint stamp = (uint)((battle.tick << 10) | ((k+1) << 3) | (team + 1));
                battle.cells[cell] = owner;
                double shield = battle.bases[team].shield;
                battle.Visit(cell, shot, stamp, 13);
                uint result = battle.cells[cell], kind = result >> 3 & 7u;
                Check((result & 7u) == owner && kind == k+1 && ((owner - 1 + Offset(cell)) & 3u) == team &&
                    (result >> 6 & 15u) == 13 && result >> 10 == battle.tick, "allied "+skills[k]+" afterglow");
                Check(shot.energy == 400 && battle.bases[team].shield == shield, "allied passage cost or reward");
                if (shot.skill == Skill.Gun || shot.skill == Skill.Snipe)
                {
                    foreach (uint longer in new[] { 2u, 4u })
                    {
                        uint ribbon = (19u << 10) | (15u << 6) | (longer << 3) | owner;
                        battle.cells[cell] = ribbon;
                        battle.SetTrailOffset(cell, 0);
                        battle.Visit(cell, shot, stamp, 13);
                        Check(battle.cells[cell] == ribbon && Offset(cell)==0, "short shot erased long allied trail");
                    }
                }
            }
            // The last and first slots of consecutive words must not alias.
            int edge = cell | 15;
            var tracer = new Shot { skill=Skill.Storm, team=1, energy=500 };
            battle.cells[edge]=3;
            battle.cells[edge+1]=4;
            battle.Visit(edge,tracer,18u,15);
            battle.Visit(edge+1,tracer,18u,15);
            Check(Offset(edge)==3 && Offset(edge+1)==2, "adjacent allied colours");
            tracer.team=2;
            battle.Visit(edge,tracer,19u,15);
            Check(Offset(edge)==0 && Offset(edge+1)==2, "home shot did not replace allied colour");
            battle.effects.Flush(battle.tick);
            Check(Array.TrueForAll(battle.effects.major, e => e.size == 0), "allied land emitted a breach");
            allies.teams[0].alliance=1;
            tracer.team=0;
            battle.Visit(edge+1,tracer,17u,0);
            Check(battle.cells[edge+1]==1u && Offset(edge+1)==0 && tracer.energy==492, "zero-ink recapture");
            battle.tick = TrailPeriod - 1;
            battle.cells[cell] = (uint)((battle.tick << 10) | (12 << 6) | (4 << 3) | 1);
            battle.cells[cell + 1] = (2u << 10) | (15u << 6) | (2u << 3) | 2u;
            battle.Step(dt);
            battle.Step(dt);
            var shortShot = new Shot {team = 0, skill = Skill.Gun, energy = 100};
            uint now = (uint)((battle.tick << 10) | 9);
            battle.Visit(cell, shortShot, now, 15);
            Check(battle.TrailAge(battle.cells[cell]) == 2 && (battle.cells[cell] >> 3 & 7u) == 4 &&
                  battle.cells[cell + 1] == 2u, "expired mark returned or orb lost across timestamp rollover");
            battle.cells[cell + 2] = 1;
            battle.Visit(cell + 2, shortShot, now, 15);
            Check(battle.TrailAge(battle.cells[cell + 2]) == 0, "fresh trail after timestamp rollover");
            Debug.Log("TideChecks: lab teams, territory, guard, early lights, rewards, revivals and scoring OK");
        }
    }
}
#endif
