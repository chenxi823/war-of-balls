#if UNITY_EDITOR
using System;
using UnityEngine;

namespace Tide
{
    public sealed partial class Battle
    {
        public static void CheckLabCombat()
        {
            static void Require(bool valid, string label)
            {
                if (!valid) throw new InvalidOperationException("Lab combat " + label);
            }
            var rules = new LabRules();
            foreach (var t in rules.teams) t.gunRate = 0;
            var r = rules.teams[0];
            r.snipeCount = 1;
            r.charge = 0;
            r.stormCount = 7;
            r.stormCurve = -3;
            r.stormPower = 3;
            r.snipePower = 2;
            r.skillTileCost = 0;
            var battle = new Battle(43, new Balance(), rules);
            battle.BeginOpening();
            Require(battle.shots.Count == 4 && battle.shots[0].members.Length == SwarmCount &&
                    battle.shots[0].Charging, "settings leaked into the opening volley");
            battle.Redeem(0, Skill.Snipe, 1000, default, false);
            var sniper = battle.shots[4];
            Require(!sniper.Charging && sniper.members.Length == 1 && sniper.energy == 2000,
                "instant sniper and skill power");
            battle.Redeem(0, Skill.Storm, 700, default, false);
            var storm = battle.waves[0];
            Require(storm.members.Length == 7 && storm.members[6].energy == 300, "odd storm size");
            battle.Step(1f / 60f);
            Require(storm.members[6].from != storm.members[6].to, "odd storm tail did not move");
            r.pierce = 5;
            var gun = new Shot { team = 1, skill = Skill.Gun, energy = 100 };
            double before = sniper.members[0].energy;
            battle.Intercept(gun, sniper.members[0]);
            Require(gun.energy == 0 && sniper.members[0].energy == before - 20, "sniper penetration");
            sniper.age = sniper.maxAge * .5f;
            before = sniper.members[0].energy;
            battle.MoveSwarm(sniper, 1f / 60f);
            Require(sniper.members[0].energy < before, "sniper decay");
            r.snipeDecay = false;
            before = sniper.members[0].energy;
            battle.MoveSwarm(sniper, 1f / 60f);
            Require(sniper.members[0].energy == before, "sniper decay disabled");

            battle = new Battle(43, new Balance(), rules);
            r.gunCost = .25;
            r.barrels = 3;
            r.spread = 0;
            r.infiniteAmmo = true;
            var home = battle.bases[0];
            double ammo = home.ammo;
            battle.FireGun(0, home);
            Require(home.ammo == ammo && battle.shots.Count == 3 && battle.shots[0].energy == ammo * .25,
                "unlimited multishot");
            r.retention = 1.5f;
            battle.RetainOnBounce(battle.shots[0]);
            Require(battle.shots[0].energy == ammo * .375, "bounce bonus");
            r.infiniteAmmo = false;
            r.barrels = 1;
            home.defenseAim = home.p + Vector2.right;
            battle.FireGun(0, home);
            Require(home.ammo == ammo * .25 && battle.shots[3].energy == ammo * .75, "defense consumption");
            rules.teams[1].alliance = r.alliance;
            var ally = battle.bases[1];
            double shield = ally.shield;
            battle.HitBase(battle.shots[0], ally);
            Require(ally.shield == shield, "allied shield damaged");

            battle = new Battle(43, new Balance(), rules);
            r.infiniteAmmo = true;
            r.barrels = 7;
            r.gunRate = 1000;
            r.gunSpeed = .1f;
            for (int i = 0; i < 12; ++i) battle.Step(1f / 60f);
            Require(battle.shots.Count == MaxLabGuns && battle.bases[0].ammo == ammo, "gun limit");
            r.gunRate = 0;
            foreach (var shot in battle.shots) shot.energy = 0;
            battle.Step(1f / 60f);
            Require(battle.shots.Count == 0 && battle._labGuns[0] == 0, "gun retirement and zero rate");

            var changing = new LabRules();
            foreach (var team in changing.teams)
            {
                team.defense=false;
                team.gunRate=0;
                team.gunCost=.0001;
                team.gunTileCost=0;
            }
            foreach (float initial in new[] {0f,1e-8f,.01f,36f,1000f})
            {
                var gunner=changing.teams[0];
                gunner.gunRate=initial;
                var match=new Battle(51,new Balance(),changing);
                for (int i=0; i<30; ++i) match.Step(1f/60);
                double previous=match.bases[0].ammo;
                gunner.gunRate=36;
                for (int i=0; i<30; ++i) match.Step(1f/60);
                double expected=previous*Math.Pow(1-gunner.gunCost,36);
                Require(Math.Abs(match.bases[0].ammo-expected)<expected*1e-9, "stale gun cooldown after rate change");
            }

            battle = new Battle(43, new Balance(), rules);
            r.orbSplit = 1;
            r.orbMerge = true;
            var orb = battle.SpawnShot(0, Skill.Orb, new Vector2(.023f, .5f), Vector2.left,
                .022f, .2f, 60, 1000);
            battle.StepProjectiles(1f / 60f);
            Require(battle.shots.Count == 2 && orb.energy == 500 && battle.shots[1].energy == 500 &&
                    orb.maxAge == battle.shots[1].maxAge, "wall split budget");
            var sibling = battle.shots[1];
            sibling.age = orb.age = 1;
            battle.HitOrbs(orb, sibling);
            Require(sibling.energy == 0 && orb.energy == 1000, "same-team fusion");
            r.overrun = 10;
            r.absorb = .5f;
            var enemy = new Shot { team = 2, skill = Skill.Orb, energy = 100 };
            battle.HitOrbs(orb, enemy);
            Require(orb.energy == 1050 && enemy.energy == 0, "orb absorption");
            r.attraction = 5;
            gun = battle.SpawnShot(2, Skill.Gun, orb.p + new Vector2(.1f, 0), Vector2.up,
                GunRadius, .6f, 10f, 10000);
            battle._moving.Clear();
            battle.Move(gun, gun.p + Vector2.up * .01f, GunRadius);
            battle.PullProjectiles(1f / 60f);
            Require(gun.dir.x < 0 && gun.to.x < gun.p.x, "gravity steering");
            r.drain=.5f;
            before=orb.energy;
            battle.Intercept(gun,orb);
            Require(gun.energy==0 && orb.energy==before+5000, "convert intercepted energy to orb HP");

            battle = new Battle(43, new Balance(), rules);
            r.snipeCount = MaxLabSnipers;
            r.stormCount = MaxLabStorm;
            r.orbLife = 0;
            r.orbSize = 5;
            r.orbPower = LabRules.Maximum;
            for (int i = 0; i <= MaxLabOrbs; ++i)
            {
                battle.Redeem(0, Skill.Snipe, 1000, default, false);
                battle.Redeem(0, Skill.Storm, 1000, default, false);
                battle.Redeem(0, Skill.Orb, LabRules.Maximum, default, false);
            }
            Require(battle.shots.Count == MaxLabOrbs + 1 && battle.waves.Count == 1 &&
                    battle.shots[0].members.Length == MaxLabSnipers && battle.waves[0].members.Length == MaxLabStorm &&
                    Math.Abs(battle.shots[0].energy - (MaxLabOrbs + 1) * 2000) < .001 &&
                    Math.Abs(battle.waves[0].energy - (MaxLabOrbs + 1) * 3000) < .001,
                    "overflow cast combination");
            Require(battle.shots[1].energy == LabRules.Maximum && battle.shots[1].radius <= .125f &&
                    float.IsPositiveInfinity(battle.shots[1].maxAge), "orb limits");
            Debug.Log("TideChecks: lab gun volleys, custom storms and snipers, orb rules and projectile limits OK");
        }
    }
}
#endif
