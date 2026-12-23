#if UNITY_EDITOR
using System;
using UnityEngine;

namespace Tide
{
    public static class CombatCheck
    {
        const float Dt = 1f / 60f;
        const int N = Battle.GridSize;
        static readonly Vector2 Center = new Vector2(.5005f, .5005f);

        [UnityEditor.MenuItem("StarTide/Combat Check")]
        public static void Run()
        {
            CheckTerritory();
            CheckOrbs();
            CheckInterception();
            CheckShield();
            CheckWalls();
            CheckCore();
            CheckSlots();
            PinTable.CheckGrowth();
            Debug.Log("TideChecks: territory, recapture, orb exchanges, interception and shields OK");
        }

        static void Require(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message);
        }

        static void Equal(double actual, double expected, string label)
        {
            Require(Math.Abs(actual - expected) < .0001, $"{label}: expected {expected}, got {actual}");
        }

        static Shot Fire(Battle match, int team, Skill kind, double hp, Vector2 start, Vector2 direction)
        {
            var shot = new Shot {
                team = team, skill = kind, energy = hp, p = start, dir = direction, maxAge = 2f,
                speed = kind == Skill.Orb ? .24f : .72f,
                radius = kind == Skill.Orb ? Battle.OrbRadius(hp) : Battle.GunRadius
            };
            match.shots.Add(shot);
            return shot;
        }

        static void CheckTerritory()
        {
            var match = new Battle(10);
            Require(match.cells.Length == 1000000 && Battle.CellHp > 0, "Invalid board size or cell cost");
            int Count(int team)
            {
                int total = 0;
                for (int y = 495; y <= 505; ++y)
                    for (int x = 495; x <= 520; ++x)
                        if ((match.cells[y * N + x] & 7) == team + 1) ++total;
                return total;
            }

            // Shoot the same twelve-cell path three times before auto-fire begins.
            double budget = 200 * Battle.CellHp;
            double Spend(int team, double hp)
            {
                match.shots.Clear();
                Shot gun = Fire(match, team, Skill.Gun, hp, Center, Vector2.right);
                match.Step(Dt);
                return hp - gun.energy;
            }
            double cost = Spend(2, budget);
            int taken = Count(2);
            Equal(cost, taken * Battle.CellHp, "Neutral capture");
            for (int x = 501; x < 512; ++x)
                Require((match.cells[500 * N + x] & 7) == 3, "Gap in swept path");
            Equal(Spend(2, budget), 0, "Friendly crossing");
            Equal(Spend(3, budget), cost, "Enemy recapture");
            Require(Count(3) == taken && Count(2) == 0, "Old owner survived recapture");
            Require((match.cells[500 * N + 506] >> 10) == match.tick, "Stale passage timestamp");
            Spend(2, 6 * Battle.CellHp);
            Require(Count(2) == 6 && (match.cells[500 * N + 511] & 7) == 4 && match.shots.Count == 0,
                "Depleted gun must stop at its capture budget");

            match = new Battle(11);
            Shot a = Fire(match, 0, Skill.Gun, budget, Center, Vector2.right);
            Shot b = Fire(match, 1, Skill.Gun, budget, Center + .012f * Vector2.right, Vector2.left);
            match.Step(Dt);
            Require(match.shots.Count == 2 && a.p.x > b.p.x && match.flashes.Count == 0,
                "Ordinary bullets must pass through one another");
        }

        static void CheckOrbs()
        {
            float small = Battle.OrbRadius(2e5) - Battle.OrbRadius(1e5);
            float large = Battle.OrbRadius(2e9) - Battle.OrbRadius(1e9);
            Require(small > 0 && Math.Abs(small - large) < 1e-6f, "Doubling must add a fixed radius");
            Equal(Battle.OrbRadius(1e60), Battle.OrbRadius(1e90), "Orb radius cap");
            Equal(Battle.OrbExchange(1300000, 1100000), 880000, "Ordinary orb exchange");
            Equal(Battle.OrbExchange(100000, 1300000), 80000, "Unequal orb exchange");
            Equal(Battle.OrbExchange(200000, 100000), 80000, "Two-to-one orb exchange");

            void Collide(int other, double hp, double loss)
            {
                var match = new Battle(12);
                // Each orb approaches on its own half of the board. Contact at x=.5
                // precedes entry into the first cell centre across the dividing line.
                for (int y = 250; y < 750; y++)
                    for (int x = 100; x < 900; x++)
                        match.cells[y * N + x] = x < 500 ? 1u : (uint)(other + 1);
                Vector2 mid = new Vector2(.5f, .5f);
                Shot a = Fire(match, 0, Skill.Orb, 1300000, mid, Vector2.right);
                Shot b = Fire(match, other, Skill.Orb, hp, mid, Vector2.left);
                a.p.x -= a.radius + .0039f;
                b.p.x += b.radius + .0039f;
                match.Step(Dt);
                Require(a.dir.x < 0 && b.dir.x > 0, "Both orbs must rebound");
                Equal(a.energy, 1300000 - loss, "Left orb HP");
                Equal(b.energy, hp - loss, "Right orb HP");
            }
            Collide(0, 1100000, 0);
            Collide(1, 1100000, 880000);
            Collide(1, 100000, 80000);
            var sweep = new Battle(13);
            var left = Fire(sweep, 0, Skill.Orb, 35e6, Center, Vector2.right);
            var right = Fire(sweep, 1, Skill.Orb, 584000, Center, Vector2.left);
            right.p.x += left.radius + right.radius + .003f;
            sweep.Step(Dt);
            Require(sweep.shots.Count == 1 && sweep.shots[0] == left && left.dir.x > 0,
                "A vastly larger orb should continue through its opponent");
        }

        static void CheckWalls()
        {
            var match = new Battle(16);
            Array.Fill(match.cells, 1u);
            Shot left = Fire(match, 0, Skill.Gun, 10000, new Vector2(.005f,.5f), Vector2.left);
            Shot bottom = Fire(match, 0, Skill.Gun, 10000, new Vector2(.4f,.995f), Vector2.up);
            Shot corner = Fire(match, 0, Skill.Gun, 10000, Vector2.one*.995f, Vector2.one.normalized);
            match.Step(Dt);
            Require(left.dir.x > 0 && bottom.dir.y < 0 && corner.dir.x < 0 && corner.dir.y < 0, "Gun wall normals");
            Require(left.bounces == 1 && corner.bounces == 1 && match.shots.Count == 3, "Single corner rebound");
            Equal(corner.energy, 8000, "Single corner cost");
            match.Step(Dt);
            Require(left.p.x > .01f && bottom.p.y < .99f && left.legAge > 0, "Reflected gun did not return");

            match = new Battle(17);
            match.Redeem(0, Skill.Storm, 33554432, Vector2.zero, false);
            Shot arc = match.waves[0].members[360];
            for (int frame = 0; frame < 18; ++frame)
            {
                match.Step(Dt);
                Require(arc.p.x >= arc.radius && arc.p.y >= arc.radius && arc.energy > 0, "Storm escaped arena");
            }
            Require(arc.bounces == 1 && arc.p.x > .025f && arc.p.x > arc.from.x, "Storm did not reflect inward");
        }

        static void CheckCore()
        {
            var match = new Battle(18);
            BaseState target = match.bases[1];
            target.shield = 0;
            Vector2 p = target.p - Vector2.right * (Battle.OrbRadius(1e6) + .021f);
            Shot orb = Fire(match, 0, Skill.Orb, 1e6, p, Vector2.right);
            Array.Fill(match.cells, 1u);
            match.Step(Dt);
            Require(target.alive && orb.dir.x > 0, "Invisible collision outside exposed core");
            match.Step(Dt); match.Step(Dt);
            Require(!target.alive && target.hp == 0 && target.deathTime < .1f, "Exposed core was invulnerable");

            match = new Battle(19);
            target = match.bases[1];
            target.shield = 0;
            Fire(match, 0, Skill.Gun, 10000, target.p - Vector2.right * .020f, Vector2.right);
            match.Step(Dt);
            Require(!target.alive, "A direct pellet hit must destroy the exposed core");
        }

        static void CheckSlots()
        {
            var slots = PinTable.Slots;
            float Width(int i) => slots[i].right - slots[i].left;
            Require(Width(2) > Width(1) && Width(1) > Width(0) && slots[0].Clearance > 0f, "Multiplier spacing");
            for (int i = 0; i < 3; ++i)
            {
                var a = slots[i]; var b = slots[5-i];
                Require(a.multiplier == b.multiplier && a.left + b.right == 372 &&
                        a.mouth.x + b.mouth.x == 372 && Width(i) == Width(5-i), "Asymmetric slot");
            }
        }

        static void CheckInterception()
        {
            var match = new Battle(13);
            Shot orb = Fire(match, 0, Skill.Orb, 1000000, Center, Vector2.right);
            Vector2 incoming = Center + Vector2.right * (orb.radius + .01f);
            Shot foe = Fire(match, 1, Skill.Gun, 10000, incoming, Vector2.left);
            Shot ally = Fire(match, 0, Skill.Gun, 10000, incoming, Vector2.left);
            match.Step(Dt);
            Require(!match.shots.Contains(foe) && match.shots.Contains(ally) && match.shots.Contains(orb),
                "Orb should intercept only the enemy projectile");
            Require(match.flashes.Exists(f => f.team == -1), "Missing white collision flash");
        }

        static void CheckShield()
        {
            var match = new Battle(14);
            var control = new Battle(14);
            BaseState victim = match.bases[1];
            // Isolate the transfer from territory costs and passive shield decay.
            for (int i = 0; i < match.cells.Length; ++i) match.cells[i] = control.cells[i] = 1u;
            Shot orb = Fire(match, 0, Skill.Orb, 1000000, victim.p, Vector2.right);
            orb.p.x -= victim.MuzzleRadius + orb.radius + .002f;
            control.Step(Dt);
            match.Step(Dt);
            Require(orb.dir.x < 0 && match.shots.Contains(orb), "Shield must reflect the orb");
            Equal(orb.energy, 200000, "Orb HP after shield impact");
            Equal(control.bases[1].shield - victim.shield, 800000, "Shield HP transfer");

            match = new Battle(14);
            control = new Battle(14);
            victim = match.bases[1];
            victim.shield = control.bases[1].shield = 19.97e6;
            Array.Fill(match.cells, 1u);
            orb = Fire(match, 0, Skill.Orb, 35e6, victim.p, Vector2.right);
            orb.p.x -= victim.MuzzleRadius + orb.radius + .001f;
            control.Step(Dt);
            match.Step(Dt);
            Equal(victim.shield, control.bases[1].shield * .20, "Video: stronger orb vs weaker shield");
            Equal(orb.energy, 35e6 - control.bases[1].shield * .80, "Strong orb HP");

            match = new Battle(14);
            control = new Battle(14);
            Array.Fill(match.cells, 1u);
            var home = match.bases[0];
            orb = Fire(match, 0, Skill.Orb, 1e6, home.p, Vector2.left);
            orb.p.x += home.MuzzleRadius + orb.radius + .002f;
            control.Step(Dt);
            match.Step(Dt);
            Require(orb.dir.x > 0 && orb.bounces == 1, "Friendly shield did not reflect orb");
            Equal(orb.energy, 1e6, "Friendly rebound charged orb");
            Equal(home.shield, control.bases[0].shield, "Friendly fire damaged shield");

            match = new Battle(15);
            victim = match.bases[1];
            Shot gun = Fire(match, 0, Skill.Gun, 10000, victim.p, Vector2.right);
            gun.p.x -= victim.MuzzleRadius + gun.radius + .006f;
            match.Step(Dt);
            Require(!match.shots.Contains(gun) && match.flashes.Count == 0,
                "Shield must absorb small projectiles without an impact effect");
        }
    }
}
#endif
