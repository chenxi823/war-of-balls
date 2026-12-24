#if UNITY_EDITOR
using System;
using System.Linq;
using UnityEngine;

namespace Tide
{
    // Runs against the same assembly as the internal battle and particle state.
    public static class ProjectileCheck
    {
        const float Dt = 1f / 60f;
        // Keep the coverage and trail fixtures at the same tile budget.
        const double FullMapStormHp = 8388608 * Battle.CellHp;

        static void Require(bool ok, string reason)
        {
            if (!ok) throw new InvalidOperationException(reason);
        }

        [UnityEditor.MenuItem("StarTide/Projectile Check")]
        public static void Run()
        {
            CombatCheck.Run();
            CheckRotation();
            Battle.CheckPointDefense();
            CheckGunRate();
            CheckGunTravel();
            Battle.CheckCoreLights();
            CheckStorm();
            CheckStormTrail();
            CheckSnipe();
            CheckPelletContacts();
        }

        static void CheckRotation()
        {
            var match = new Battle(12);
            var start = match.bases.Select(b => b.dir).ToArray();
            var previous = (Vector2[])start.Clone();
            for (int i = 0; i < 600; ++i)
            {
                match.Step(Dt);
                for (int t = 0; t < 4; ++t)
                {
                    var dir = match.bases[t].dir;
                    float angle = Vector2.SignedAngle(previous[t], dir);
                    float expected = t == 0 || t == 3 ? .6f : -.6f;
                    Require(Mathf.Abs(angle - expected) < .006f, "Incorrect turret speed/direction");
                    previous[t] = dir;
                }
            }
            for (int i = 0; i < 4; ++i) Require(Vector2.Distance(start[i],previous[i]) < .0002f, "Incomplete turn");
            Debug.Log($"TideChecks: four mirrored turrets complete one turn in {10f/TideGame.BasePace}s at 1x");
        }

        static void CheckGunRate()
        {
            var match = new Battle(99);
            double[] ammo = { 50000, 500000, 2470000, 1e11 };
            foreach (var b in match.bases) b.ammo = ammo[b.team];
            int[] counts = new int[4];
            for (int f = 0; f < 60 + Mathf.RoundToInt(10f * TideGame.BasePace / Dt); ++f)
            {
                match.Step(Dt);
                if (f < 60) continue; // Skip staggered starting cooldowns.
                foreach (Shot shot in match.shots)
                    if (shot.skill == Skill.Gun && shot.age < 1.1f * Dt) ++counts[shot.team];
            }
            Require(counts.All(n => n == 360), "Expected 36 shots per second regardless of ammo");
            Debug.Log("TideChecks: gun shots in 10s per team " + string.Join("/", counts));
        }

        static void CheckGunTravel()
        {
            var match = EmptyRange(0);
            Array.Fill(match.cells, 1u);
            match.bases[0].ammo = 500000;
            while (match.tick < 10 && match.shots.Count == 0) match.Step(Dt);
            var first = match.shots.Single();
            match.bases[0].ammo = 0;
            for (int n = 0; n < 180; ++n) match.Step(Dt);
            Require(match.shots.Single() == first && first.age > 3 && first.bounces > 0 &&
                Math.Abs(first.energy - (500000 * .03 / Battle.GunRate) * Math.Pow(.8,first.bounces)) < .001,
                "Gun expired or paid for friendly territory after reflection");

            // Both rounds stop at the front. The weaker round can only take one tile.
            first.p = new Vector2(.49f, .4f);
            first.dir = Vector2.right;
            first.energy = 10000;
            var weak = new Shot { team = 0, skill = Skill.Gun, energy = Battle.GunCellHp,
                dir = first.dir, radius = first.radius, p = first.p + Vector2.up * .04f,
                speed = first.speed, maxAge = float.PositiveInfinity };
            match.shots.Add(weak);
            for (int y = 380; y <= 460; ++y)
                for (int x = 500; x < 540; ++x) match.cells[y * Battle.GridSize + x] = 0;
            match.Step(Dt);
            match.Step(Dt);
            int taken = 0;
            for (int y = 420; y <= 460; ++y)
                for (int x = 500; x < 540; ++x)
                    if ((match.cells[y * Battle.GridSize + x] & 7) == 1) ++taken;
            Require(match.shots.Count == 0 && first.energy == 0 && weak.energy == 0 && taken == 1 &&
                (match.cells[400 * Battle.GridSize + 505] & 7) == 1, "Independent gun capture budgets");
            Require(match.gunEnds.Count == 2 && match.gunEnds.All(e => Mathf.Abs(e.point.x - .5f) < .002f),
                "Gun tips did not stop at the front");
            for (int i = 0; i < Battle.GunFadeTicks; ++i) match.Step(Dt);
            Require(match.gunEnds.Count == 0, "Gun tip failed to fade");
            Debug.Log("TideChecks: independent gun travel, reflection and exhaustion OK");
        }

        static Battle EmptyRange(int team)
        {
            var match = new Battle(19);
            foreach (BaseState b in match.bases)
            {
                b.ammo = 0;
                if (b.team != team) b.p = Vector2.one * 10;
            }
            return match;
        }

        static void CheckStorm()
        {
            foreach (int team in new[] {0,1,2,3})
            {
                var match = EmptyRange(team);
                var origin = match.bases[team];
                float initial = origin.share;
                float Fire(double hp)
                {
                    match.Redeem(team, Skill.Storm, hp, Vector2.zero, false);
                    var front = match.waves.Single();
                    Require(front.p == origin.p && front.radius == origin.rimRadius && front.members.Length == 720,
                        "Storm geometry");
                    Require(Math.Abs(front.members.Sum(p => p.energy) - hp) < .001, "Storm budget");
                    for (int i = 0; i < 400 && match.waves.Count > 0; ++i)
                    {
                        float last = front.radius;
                        match.Step(Dt);
                        Require(front.radius > last, "Stalled storm");
                        if (front.members == null) continue;
                        foreach (Shot pellet in front.members)
                        {
                            if (pellet.energy <= 0) continue;
                            float r = pellet.radius;
                            // One ulp of tolerance for the far-side (1 - radius) subtraction on Mono.
                            if (pellet.p.x < r-1e-7f || pellet.p.x > 1-r+1e-7f ||
                                pellet.p.y < r-1e-7f || pellet.p.y > 1-r+1e-7f)
                                throw new InvalidOperationException($"Storm crossed wall at {pellet.p.x:R}/{pellet.p.y:R}, radius {r:R}, tick {match.tick}");
                        }
                    }
                    Require(match.waves.Count == 0, "Storm did not finish");
                    return origin.share;
                }
                float once = Fire(262144), twice = Fire(262144);
                Require(once > initial && twice > once && twice < .25f, "Early storm reach");
                match = EmptyRange(team);
                origin = match.bases[team];
                float large = Fire(FullMapStormHp);
                Require(match.cells.All(c => (c & 7) == team+1) && large == 1, "Uncontested map coverage");
                Debug.Log($"TideChecks: team {team} seeds {initial:P2} early {once:P2}/{twice:P2} large {large:P2}");
            }
        }

        static void CheckStormTrail()
        {
            var match = EmptyRange(0);
            match.Redeem(0, Skill.Storm, FullMapStormHp, Vector2.zero, false);
            for (int i = 0; i < 400 && match.waves.Count > 0; ++i) match.Step(Dt);
            Require(match.waves.Count == 0, "Storm never finished");
            using var field = new StarFluid();
            var patch = new Texture2D(48, 48, TextureFormat.RGB24, false);
            RenderTexture previous = RenderTexture.active;
            try
            {
                float Red()
                {
                    RenderTexture.active = (RenderTexture)field.Render(match);
                    patch.ReadPixels(new Rect(740, 212, 48, 48),0,0);
                    RenderTexture.active = previous;
                    return (float)patch.GetPixels32().Average(c => c.r);
                }
                float fresh = Red();
                match.tick += 180;
                float after = Red();
                match.tick += 300;
                float expired = Red();
                Require(after > expired + 6 && fresh > after && expired > 18 && expired < 55, "Field trail persistence/fade");
                Debug.Log($"TideChecks: GPU storm red at finish {fresh:F2}, +3s {after:F2}, +8s {expired:F2}");
            }
            finally
            {
                RenderTexture.active = previous;
                UnityEngine.Object.DestroyImmediate(patch);
            }
        }

        static void CheckPelletContacts()
        {
            var match = EmptyRange(0);
            match.commander = 0;
            match.aimPoint = new Vector2(.90f,.13f);
            match.Redeem(0, Skill.Snipe, 12000000, Vector2.zero, false);
            var group = match.shots.Single();
            for (int i = 0; i < 80 && group.Charging; ++i) match.Step(Dt);
            Require(!group.Charging, "Sniper never released");
            // A hostile pellet crosses the whole head between samples. Only
            // one member is spent, and a later contact produces its own flash.
            for (int k = 1; k <= 6; ++k)
            {
                // Give the incoming round a clear path to the moving sniper head.
                Array.Fill(match.cells, 2u);
                var bullet = new Shot { team = 1, skill = Skill.Gun, dir = Vector2.left,
                    radius = Battle.GunRadius, p = group.p + Vector2.right * .017f,
                    speed = .72f, maxAge = 1, energy = 200000 };
                match.shots.Add(bullet);
                match.Step(Dt);
                Require(!match.shots.Contains(bullet) && group.members.Count(p => p.energy == 0) == k,
                    "Sniper must spend just the struck member");
                Require(match.flashes.Count(f => f.team == -1) == k, "Missing consecutive white impacts");
            }

            match = new Battle(10) { commander = 0, aimPoint = new Vector2(.87f,.13f) };
            foreach (var b in match.bases) b.ammo = 0;
            double initialShield = match.bases[1].shield;
            match.Redeem(0, Skill.Snipe, 6000000, Vector2.zero, false);
            for (int i = 0; i < 160; ++i) match.Step(Dt);
            Require(match.shots.Count == 0 && match.flashes.Count == 0 && initialShield - match.bases[1].shield > 5e6,
                "Shield should absorb the whole sniper volley silently");

            // Isolate a single degree pair and put an enemy orb in its path.
            match = EmptyRange(0);
            match.Redeem(0, Skill.Storm, 72000000, Vector2.zero, false);
            var wave = match.waves.Single();
            for (int i = 2; i < wave.members.Length; ++i) wave.members[i].energy = 0;
            var orb = new Shot { team = 1, skill = Skill.Orb, p = new Vector2(.335f,.13f),
                dir = Vector2.left, radius = Battle.OrbRadius(2e6), speed = .20f, maxAge = 3, energy = 2e6 };
            match.shots.Add(orb);
            for (int i = 0; i < 8 && match.waves.Count > 0; ++i) match.Step(Dt);
            Require(match.waves.Count == 0 && match.flashes.Exists(f => f.team == -1) && orb.energy < 1.81e6,
                "An orb must intercept both storm pellets");
            match = new Battle(21);
            foreach (var b in match.bases) b.ammo = 0;
            // Opposite volleys launched along one line meet between frames.
            for (int t = 0; t < 2; ++t)
            {
                match.Redeem(t, Skill.Snipe, t == 0 ? 12000000 : 24000000, Vector2.zero, false);
                var s = match.shots[t];
                s.age = 0;
                s.launchDir = s.dir = t == 0 ? Vector2.right : Vector2.left;
                s.p = Vector2.one * .5f - s.dir * (s.speed * Dt * .45f);
                foreach (var child in s.members) child.p = s.p;
            }
            match.Step(Dt);
            Require(match.flashes.Exists(f => f.team == -1) &&
                    match.shots.Count == 0, "Crossing sniper volleys should cancel");
            Debug.Log("TideChecks: individual sniper attrition, repeated sparks, shield and storm intercepts OK");
        }

        static void CheckSnipe()
        {
            var match = EmptyRange(0);
            match.commander = 0;
            match.aimPoint = new Vector2(.9f, .13f);
            BaseState origin = match.bases[0];
            match.Redeem(0, Skill.Snipe, 16777216, Vector2.zero, false);
            Shot shot = match.shots.Single();
            int ticks = Mathf.RoundToInt(Battle.ChargeTime / Dt);
            for (int i = 0; i < ticks - 1; ++i)
            {
                match.Step(Dt);
                Require(shot.Charging && shot.members.All(p => p.energy > 0) && shot.bounces == 0, "Early sniper release");
                Require(shot.p == origin.p + origin.dir * origin.MuzzleRadius, "Gather at muzzle");
            }

            // Change direction only on the last charging tick, then turn back.
            match.aimPoint = new Vector2(.13f, .9f);
            match.Step(Dt);
            Require(!shot.Charging && shot.age == 0 && shot.dir == Vector2.up &&
                shot.launchDir == shot.dir, "Sample direction on release");
            for (int i = 0; i < Battle.SwarmCount; ++i)
                Require(shot.members[i].p == shot.p, "Incomplete convergence");

            match.aimPoint = new Vector2(.9f, .13f);
            Vector2 released = shot.p;
            float near = 0, far = 0, max = 0;
            for (int k = 0; k < 22; ++k)
            {
                match.Step(Dt);
                Require(shot.dir == Vector2.up, "Steering after release");
                for (int i = 0; i < Battle.SwarmCount; ++i)
                {
                    float d = Vector2.Distance(shot.members[i].p, shot.p);
                    if (i == Battle.SwarmCount / 4) near = Mathf.Max(near, d);
                    if (i == 3 * Battle.SwarmCount / 4) far = Mathf.Max(far, d);
                    max = Mathf.Max(max, d);
                }
            }
            float flightSpeed = (shot.p - released).magnitude / (22 * Dt) * TideGame.BasePace;
            Require(Mathf.Abs(flightSpeed - 1.95f / 4) < .0001f, "Sniper speed at 1x");
            Debug.Log($"TideChecks: sniper at 1x {flightSpeed:F4} arena widths per second");
            Require(near < 1e-5f && far > .010f && max <= .01251f, "Incorrect orbit radius");
            int bounces = 0;
            for (int i = 0; i < Mathf.CeilToInt(3.2f/(shot.speed*Dt)) && match.shots.Contains(shot); ++i)
            {
                match.Step(Dt);
                bounces = Mathf.Max(bounces, shot.bounces);
            }
            Require(bounces >= 3, "Missing sniper reflections");
            Debug.Log($"TideChecks: charge, aim and reflections OK. Near {near}, far {far}, max {max}");
        }
    }
}
#endif
