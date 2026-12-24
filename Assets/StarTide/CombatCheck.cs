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
            CheckGunFront();
            CheckGunSweep();
            CheckTerritory();
            CheckOrbs();
            CheckInterception();
            CheckShield();
            CheckWalls();
            CheckCore();
            CheckRevival();
            CheckDeathrattle();
            CheckSlots();
            PinTable.CheckGrowth();
            Debug.Log("TideChecks: territory, recapture, orb exchanges, deathrattles, interception and shields OK");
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

        static void CheckGunFront()
        {
            // Use a flat front to count the actual grid cells inside each hit.
            void CheckRound(double ammo, int expectedArea)
            {
                var game = new Battle(19) { commander = 0, aimPoint = new Vector2(.9f, .13f) };
                foreach (var b in game.bases) b.ammo = 0;
                game.bases[0].ammo = ammo;
                for (int y = 0; y < N; ++y)
                {
                    Array.Fill(game.cells, 1u, y*N, 500);
                    Array.Fill(game.cells, 2u, y*N + 500, 500);
                }
                while (game.tick < 10 && game.shots.Count == 0) game.Step(Dt);
                Require(game.shots.Count == 1, "Expected one test round");
                Equal(game.shots[0].energy, ammo * .03 / Battle.GunRate, "Gun energy");
                int radius = (int)Battle.GunCaptureRadius(game.shots[0].energy);
                game.bases[0].ammo = 0;
                for (int i = 0; i < 90 && game.shots.Count > 0; ++i) game.Step(Dt);
                int depth = 0, width = 0, area = 0;
                for (int y = 0; y < N; ++y)
                {
                    if ((game.cells[y*N + 500] & 7) == 1) ++width;
                    for (int x = 500; x < N; ++x)
                    {
                        if ((game.cells[y*N+x] & 7) != 1) continue;
                        depth = Math.Max(depth, x - 499);
                        ++area;
                    }
                }
                Require(game.shots.Count == 0 && area == expectedArea && width >= depth &&
                    depth <= radius + 1 && width <= radius * 2 + 1,
                    $"Gun front at {ammo} ammo: {area} cells, {width} wide by {depth} deep");
            }
            CheckRound(1200, 0);
            CheckRound(2400, 1);
            CheckRound(9600, 4);
            CheckRound(50000, 20);
            CheckRound(500000, 208);
            CheckRound(2470000, 419);
            CheckRound(100e6, 561);
            CheckRound(300e6, 762);
            CheckRound(500e6, 902);
            CheckRound(1e9, 1151);
            CheckRound(3e9, 1699);
            CheckRound(5e9, 2008);
            CheckRound(10e9, 2464);
            CheckRound(1e11, 3655);
            Require(Battle.GunCaptureRadius(1.25e6 * .8) < Battle.GunCaptureRadius(1.25e6),
                "Bounce did not reduce gun capture range");

            // Even a single foreign tile must consume the round. A later shot
            // can cross the reclaimed tile and advance the next boundary.
            var match = new Battle(19);
            foreach (var b in match.bases) b.ammo = 0;
            Array.Fill(match.cells, 1u);
            int first = 500*N + 500, next = first + Battle.MaxGunCaptureRadius + 1;
            match.cells[first] = 2;
            match.cells[next] = 0;
            Vector2 start = Center - .006f * Vector2.right;
            void Shoot()
            {
                Fire(match, 0, Skill.Gun, 1e12, start, Vector2.right);
                for (int i = 0; i < 8 && match.shots.Count > 0; ++i) match.Step(Dt);
                Require(match.shots.Count == 0, "Gun survived the first foreign tile");
            }
            Shoot();
            Require((match.cells[first] & 7) == 1 && match.cells[next] == 0, "Shot pierced thin front");
            Shoot();
            Require((match.cells[next] & 7) == 1, "Follow-up shot failed to advance");

            // The front moved behind an already airborne bullet.
            Array.Fill(match.cells, 2u);
            Shoot();
            Require(!Array.Exists(match.cells, c => (c & 7) == 1), "Stranded gun planted an island");
        }

        static void CheckGunSweep()
        {
            // Two seconds at 1x, from the first round. The aimed stretch must
            // form one continuous front once all rounds have landed.
            var match = new Battle(19) { commander = 2 };
            foreach (var b in match.bases) b.ammo = 0;
            for (int y = 0; y < N; ++y)
            {
                Array.Fill(match.cells, 3u, y*N, 500);
                Array.Fill(match.cells, 4u, y*N + 500, 500);
            }
            var home = match.bases[2];
            home.ammo = 500000;
            match.aimPoint = new Vector2(.5f, .69f);
            while (match.tick < 20 && match.shots.Count == 0) match.Step(Dt);
            int frames = Mathf.RoundToInt(2 * TideGame.BasePace / Dt);
            for (int i = 1; i < frames; ++i)
            {
                match.aimPoint = new Vector2(.5f, .69f + .24f * i / (frames - 1));
                match.Step(Dt);
            }
            Equal(home.ammo, 500000 * Math.Pow(1 - .03 / Battle.GunRate, 72), "Gun sweep ammo");
            home.ammo = 0;
            for (int i = 0; i < 120 && match.shots.Count > 0; ++i) match.Step(Dt);
            Require(match.shots.Count == 0, "A shot pierced the front");
            for (int y = 690; y <= 930; ++y)
                Require((match.cells[y*N + 500] & 7) == 3, $"Hole in swept front at row {y}");
        }

        static void CheckTerritory()
        {
            var match = new Battle(10);
            Require(match.cells.Length == 1000000 && Battle.CellHp == 8 && Battle.GunCellHp == 1,
                "Invalid board size or cell cost");
            int Count(int team)
            {
                int total = 0;
                for (int y = 495; y <= 505; ++y)
                    for (int x = 495; x <= 520; ++x)
                        if ((match.cells[y * N + x] & 7) == team + 1) ++total;
                return total;
            }

            // A storm pellet still sweeps the entire path, paying per tile.
            double budget = 200 * Battle.CellHp;
            double Spend(int team, double hp)
            {
                match.shots.Clear();
                Shot pellet = Fire(match, team, Skill.Storm, hp, Center, Vector2.right);
                match.Step(Dt);
                return hp - pellet.energy;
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
                "Depleted pellet must stop at its capture budget");

            match = new Battle(11);
            // Overlap the hitboxes along a border while each path stays on its own tiles.
            Array.Fill(match.cells, 1u, 0, 500*N);
            Array.Fill(match.cells, 2u, 500*N, 500*N);
            Shot a = Fire(match, 0, Skill.Gun, budget, new Vector2(.5f,.4983f), Vector2.right);
            Shot b = Fire(match, 1, Skill.Gun, budget, new Vector2(.512f,.5017f), Vector2.left);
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

            match = new Battle(16);
            Array.Fill(match.cells, 1u);
            Shot weak = Fire(match, 0, Skill.Gun, 1.5, new Vector2(.005f,.5f), Vector2.left);
            match.Step(Dt);
            Equal(weak.energy, 1.2, "A bounced gun with one tile left must survive");
            match.cells[500*N + 8] = 2;
            match.Step(Dt);
            Require((match.cells[500*N + 8] & 7) == 1 && match.shots.Count == 0, "Weak reflected capture");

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
            Array.Fill(match.cells, 1u); // Clear approach to the exposed core.
            Fire(match, 0, Skill.Gun, 10000, target.p - Vector2.right * .020f, Vector2.right);
            match.Step(Dt);
            Require(!target.alive && target.Reviving, "A direct pellet hit must put the first life into revival");
        }

        static void CheckRevival()
        {
            var table = new PinTable(27);
            var match = new Battle(27, new Balance { ammo = 0 }) {
                SuspendForRevive = table.SuspendForRevive,
                ResumeAfterRevive = table.ResumeAfterRevive,
                Killed = table.Kill
            };
            table.Redeem = match.Redeem;
            void Tick()
            {
                table.Step(Dt / 2);
                table.Step(Dt / 2);
                match.Step(Dt);
            }

            // One large marble is in play, two 16s are still queued.
            table.Step(Dt / 2);
            var original = table.balls[0];
            original.value = 1L << 30;
            double expectedShield = (original.value + 2 * 16) / 2;
            var home = match.bases[0];
            const double ammo = 7654321;
            home.ammo = ammo;
            home.shield = home.hp = 0;
            Tick();
            Require(!home.alive && home.Reviving && home.reviveUsed && match.shots.Count == 0 &&
                !table.balls.Contains(original), "First death should suspend growth without a deathrattle");
            match.Step(0);
            for (int i = 1; i < 60; ++i)
            {
                Tick();
                Require(!home.alive && home.Reviving && home.ammo == ammo &&
                    !table.balls.Exists(m => m.team == 0), "Early revival, ammunition use or relaunch");
            }
            Tick();
            Require(home.alive && !home.Reviving && home.reviveUsed && home.hp == 20e6 &&
                home.ammo == ammo, "Life or ammunition not restored at two seconds");
            Equal(home.shield, expectedShield, "Revival shield must be half the pre-reset value, uncapped");

            for (int i = 0; i < 60 && !table.balls.Exists(m => m.team == 0); ++i) Tick();
            var fresh = table.balls.Find(m => m.team == 0);
            Require(fresh != null && fresh != original && fresh.value == 16 && fresh.p.y < 60,
                "Replacement did not leave the launcher at its base value");
            home.shield = home.hp = 0;
            Tick();
            Require(!home.alive && !home.Reviving && !table.balls.Contains(fresh),
                "Second death must permanently clear the team");
            Equal(home.totals[(int)Skill.Orb], 3 * 16, "Only the reset marbles should fund the deathrattle");
            Debug.Log("TideChecks: one revival after 60 ticks, half-value shield, retained ammo and reset launches OK");
        }

        static void CheckDeathrattle()
        {
            // Put one marble in the ×8 pipe, one on the table and leave one
            // in the starting queue. The sum must survive both former clamps.
            var table = new PinTable(1);
            var match = new Battle(1) { commander = 0, aimPoint = Center };
            table.Redeem = match.Redeem;
            match.Killed = table.Kill;
            table.Step(Dt / 2);
            table.balls[0].p = PinTable.Slots[0].mouth;
            table.balls[0].v = Vector2.zero;
            table.Step(Dt / 2);
            for (int i = 0; i < 84 && !table.balls.Exists(m => m.team == 0); ++i) table.Step(Dt / 2);
            var live = table.balls.Find(m => m.team == 0);
            var other = table.balls.Find(m => m.team == 1);
            Require(live != null && other != null && table.pipes.Exists(p => p.team == 0 && p.value == 128),
                "Deathrattle fixture did not reach the return pipe");
            live.value = 1L << 36;
            double total = live.value + 128 + 16;
            var home = match.bases[0];
            home.reviveUsed = true;
            home.hp = home.shield = 0;
            match.Step(Dt);
            Require(!table.balls.Exists(m => m.team == 0) && !table.pipes.Exists(p => p.team == 0) &&
                    table.balls.Contains(other), "Elimination must clear only the fallen team's marbles immediately");
            Require(match.shots.Count == 1 && match.shots[0].skill == Skill.Orb &&
                    match.shots[0].team == 0 && match.shots[0].p == home.p, "Deathrattle must spawn at the core");
            var orb = match.shots[0];
            Equal(orb.energy, total, "Uncapped deathrattle");
            Equal(orb.radius, Battle.OrbRadius(total), "Deathrattle radius");
            table.Kill(0);
            table.Bonus(0);
            for (int i = 0; i < 240; ++i)
            {
                table.Step(Dt / 2);
                Require(!table.balls.Exists(m => m.team == 0), "Eliminated marble relaunched");
            }
            Equal(home.totals[(int)Skill.Orb], total, "Duplicate deathrattle");

            // Simultaneous deaths before the first launch still settle each
            // queue independently. Sample all quadrants, including wall shots.
            int quadrants = 0;
            for (int seed = 1; seed <= 3; seed++)
            {
                table = new PinTable(seed);
                match = new Battle(seed) { commander = 0, aimPoint = Center };
                match.Killed = table.Kill;
                table.Redeem = match.Redeem;
                for (int i = 0; i < 3; i++)
                {
                    match.bases[i].reviveUsed = true;
                    match.bases[i].hp = match.bases[i].shield = 0;
                }
                match.Step(Dt);
                Require(match.shots.Count == 3 && match.winner == 3, "Missing simultaneous deathrattle");
                foreach (var s in match.shots)
                {
                    Equal(s.energy, 48, "Small deathrattle");
                    Equal(s.dir.sqrMagnitude, 1, "Deathrattle direction");
                    quadrants |= 1 << ((s.dir.x < 0 ? 1 : 0) + (s.dir.y < 0 ? 2 : 0));
                }
            }
            Require(quadrants == 15, "Deathrattles must allow all four launch quadrants");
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
            Array.Fill(match.cells, 2u);
            for (int y = 495; y <= 505; ++y) Array.Fill(match.cells, 1u, y*N + 475, 40);
            Shot foe = Fire(match, 1, Skill.Gun, 10000, incoming, Vector2.left);
            Shot ally = Fire(match, 0, Skill.Gun, 10000, Center, Vector2.left);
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
            // Start at the equilibrium rim for this partial shield.
            victim.rimRadius = control.bases[1].rimRadius = (30f + 21f *
                Mathf.Sqrt((float)(victim.shield / match.bases[0].shield))) / 480f;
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
            control = new Battle(15);
            Array.Fill(match.cells, 1u);
            victim = match.bases[1];
            Shot gun = Fire(match, 0, Skill.Gun, 10000, victim.p, Vector2.right);
            gun.p.x -= victim.MuzzleRadius + gun.radius + .006f;
            control.Step(Dt);
            match.Step(Dt);
            Equal(control.bases[1].shield - victim.shield, 10000, "Gun damage on an open approach");
            Require(!match.shots.Contains(gun) && match.flashes.Count == 0,
                "Shield must absorb small projectiles without an impact effect");
        }
    }
}
#endif
