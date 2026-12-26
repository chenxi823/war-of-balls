#if UNITY_EDITOR
using System;
using System.Collections.Generic;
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
            CheckOpening();
            CheckFinalTick();
            CheckRotation();
            Battle.CheckPointDefense();
            CheckGunRate();
            CheckGunTravel();
            Battle.CheckCoreLights();
            CheckStorm();
            CheckStormTrail();
            CheckOrbBirth();
            CheckSnipe();
            CheckSnipeRange();
            CheckSnipeEffects();
            CheckPelletContacts();
        }

        static void CheckOpening()
        {
            Battle Volley(int seed)
            {
                var b = new Battle(seed, new Balance { ammo = 0 }) { commander = 1, aimPoint = Vector2.up };
                b.BeginOpening();
                b.BeginOpening();
                Require(b.shots.Count == 4 && b.shots.All(s => s.opening && s.Charging), "Opening did not start once");
                return b;
            }
            var live = Volley(17);
            var replay = Volley(17);
            var other = Volley(19);
            var fx = live.effects = new BattleEffects();
            int launches = 0, impacts = 0;
            fx.Sound = e =>
            {
                if (e.kind == BattleEffects.Kind.Launch)
                {
                    ++launches;
                    Require(e.tick == 36 && Vector2.Dot(e.direction, (Vector2.one*500 - e.point).normalized) > .9999f,
                        "Opening launch time or direction");
                }
                if (e.kind == BattleEffects.Kind.Convergence)
                {
                    ++impacts;
                    Require(e.tick == 62 && e.point == Vector2.one*500, "Off-centre collision");
                }
            };
            float initial = live.bases.Sum(b => b.share);
            for (int i = 1; i <= 140; ++i)
            {
                live.Step(Dt);
                fx.Flush(i);
                replay.Step(Dt);
                other.Step(Dt);
                if (i == 36) Require(live.bases.Sum(b => b.share) == initial, "Charge took land early");
                if (i == 62) Require(live.shots.Count == 4 && live.shots.All(s => s.scattered &&
                    s.members.Count(m => m.energy > 0) == Battle.ShardCount), "Missing opening shards");
            }
            float claimed = live.bases.Sum(b => b.share) - initial;
            Require(launches == 4 && impacts == 1 && live.shots.Count == 0, "Opening lifecycle");
            Require(claimed > .1f && live.bases.All(b => b.totals.Sum() == 0 && b.shield > 124e6) &&
                live.bases.Max(b => b.share) - live.bases.Min(b => b.share) < .003f, "Opening budget or symmetry");
            Require(live.cells.SequenceEqual(replay.cells) && !live.cells.SequenceEqual(other.cells),
                "Opening must depend on the seed, not the renderer");
            live.Redeem(0, Skill.Snipe, 10000, Vector2.zero, false);
            var sniper = live.shots.Single();
            Require(!sniper.opening && !sniper.scattered && sniper.age == -Battle.ChargeTime &&
                sniper.members.All(p => !p.opening && p.energy > 0 && p.radius == Battle.SnipeRadius),
                "Opening state leaked into regular sniper pool");
            Debug.Log($"TideChecks: four launches, one collision, seeded opening claimed {claimed:P2} of map");
        }

        static void CheckFinalTick()
        {
            foreach (int dead in new[] { 0, 3, 4 })
            {
                var b = new Battle(17, new Balance { limit = dead == 0 ? Dt : 100 });
                for (int i = 0; i < dead; ++i)
                {
                    b.bases[i].reviveUsed = true;
                    b.bases[i].hp = 0;
                }
                b.Step(.1f);
                b.Step(1f);
                Require(b.tick == 1 && b.winner >= 0 && b.winnerAt == Dt && b.time == b.winnerAt &&
                    b.bases.Count(x => x.alive) == 1 && b.bases[b.winner].alive, "Match continued after victory");
            }

            // Even a completely empty arena must wait for pending revivals.
            foreach (int down in new[] { 3, 4 })
            {
                var b = new Battle(18, new Balance { ammo = 0 });
                for (int i = 0; i < down; ++i) b.bases[i].hp = b.bases[i].shield = 0;
                for (int i = 0; i < 60; ++i) b.Step(Dt);
                Require(b.winner < 0 && b.bases.Count(x => x.Reviving) == down &&
                    b.bases.Count(x => x.alive) == 4 - down, "Premature win during simultaneous revival");
                b.Step(Dt);
                Require(b.winner < 0 && b.bases.All(x => x.alive && !x.Reviving) &&
                    b.bases.Count(x => x.reviveUsed) == down, "Revival was not independent per team");
                for (int i = 0; i < 3; ++i) b.bases[i].hp = 0;
                b.Step(Dt);
                Require(b.winner == 3 && b.tick == 62, "A second knockout delayed the final result");
            }

            var timed = new Battle(19, new Balance { ammo = 0, limit = 2 * Dt });
            timed.bases[0].hp = timed.bases[0].shield = 0;
            timed.Step(Dt);
            Require(timed.bases[0].Reviving, "Expected pending revival before the time limit");
            timed.Step(1f);
            Require(timed.tick == 2 && timed.winner >= 0 && timed.bases.Count(x => x.alive) == 1 &&
                timed.bases.All(x => !x.Reviving), "A pending revival survived the time limit");
            Debug.Log("TideChecks: simultaneous revivals, final knockout and time limit OK");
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
            // A 100B gun can now eliminate the other turrets before the
            // sampling window ends. Keep all four firing for the full test.
            var match = new Battle(99, new Balance { shield = 1e12 });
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

        static void CheckOrbBirth()
        {
            var battle = EmptyRange(0);
            battle.Redeem(0, Skill.Orb, 4194304, Vector2.zero, false);
            var orb = battle.shots.Single();
            var position = orb.p;
            float radius = orb.radius;
            battle.effects = new BattleEffects();
            using var particles = new BattleParticles();
            int gathering = particles.Prepare(battle);
            battle.Step(0);
            Require(particles.Prepare(battle) == gathering, "Paused orb birth advanced");
            battle.effects.Intensity = .34f;
            Require(particles.Prepare(battle) < gathering, "Orb birth ignored particle quality");
            battle.effects.Intensity = 1;
            orb.age = BattleParticles.OrbBirthTime * .55f;
            int release = particles.Prepare(battle);
            orb.age = BattleParticles.OrbBirthTime;
            int cruising = particles.Prepare(battle);
            Require(gathering > cruising && release > cruising && orb.p == position &&
                orb.radius == radius && orb.energy == 4194304, "Orb birth lifetime or physics changed");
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
                    float muzzle = origin.MuzzleRadius;
                    float oldDuration = 2f * (1.26f - muzzle) / Battle.StormSpeed;
                    float duration = oldDuration * .70f;
                    int lifetime = Mathf.CeilToInt(duration / Dt);
                    match.Redeem(team, Skill.Storm, hp, Vector2.zero, false);
                    var front = match.waves.Single();
                    Require(front.p == origin.p && front.radius == muzzle && front.members.Length == 720,
                        "Storm geometry");
                    Require(Math.Abs(front.dur - duration) < .00001f, "Storm lifetime should be 30% shorter");
                    Require(Math.Abs(front.members.Sum(p => p.energy) - hp) < .001, "Storm budget");
                    int firstTick = match.tick;
                    for (int i = 0; i < lifetime && match.waves.Count > 0; ++i)
                    {
                        float last = front.radius;
                        match.Step(Dt);
                        float expected = muzzle + Mathf.Min((i + 1) * Dt, duration) * Battle.StormSpeed;
                        Require(front.radius > last && Mathf.Abs(front.radius - expected) < .00001f,
                            "Storm stalled or changed speed");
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
                    if (hp == FullMapStormHp)
                    {
                        Require(match.tick - firstTick == lifetime, "Unopposed storm expired early");
                        Debug.Log($"TideChecks: storm from {muzzle:F5} lasted {lifetime} ticks at original speed");
                    }
                    return origin.share;
                }
                float once = Fire(262144), twice = Fire(262144);
                Require(once > initial && twice > once && twice < .25f, "Early storm reach");
                match = EmptyRange(team);
                origin = match.bases[team];
                float large = Fire(FullMapStormHp);
                Require(match.cells.All(c => (c & 7) == team+1) && large == 1, "Uncontested map coverage");
                if (team == 0)
                {
                    origin.shield = 0;
                    Fire(FullMapStormHp); // Different muzzle radius, same pooled wave.
                }
                Debug.Log($"TideChecks: team {team} seeds {initial:P2} early {once:P2}/{twice:P2} large {large:P2}");
            }
        }

        static void CheckStormTrail()
        {
            var match = EmptyRange(0);
            match.Redeem(0, Skill.Storm, FullMapStormHp, Vector2.zero, false);
            // Freeze at a fixed radius to compare the same trail ages.
            var wave = match.waves.Single();
            int sampleTick = Mathf.CeilToInt((1.26f - wave.startR) / Battle.StormSpeed / Dt);
            for (int i = 0; i < sampleTick; ++i) match.Step(Dt);
            Require(match.waves.Count == 1 && Mathf.Abs(wave.radius - 1.26f) < Battle.StormSpeed * Dt,
                "Storm should still be active at its former endpoint");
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
                // Replay this storm with the same low 22 timestamp bits, one
                // period later. The animated sky changes, so compare each
                // signal with the fading trail instead of requiring equal RGB.
                match.tick += Battle.TrailPeriod;
                float wrapped = Red();
                match.tick += 180;
                float after = Red();
                match.tick += 300;
                float expired = Red();
                Debug.Log($"TideChecks: GPU storm red at radius 1.26 {fresh:F2}, rollover {wrapped:F2}, +3s {after:F2}, +8s {expired:F2}");
                Require(after > expired + 6 && fresh > after && expired > 18 && expired < 55, "Field trail persistence/fade");
                Require(wrapped > after && wrapped > expired + 6, "GPU lost fresh storm after trail timestamp rollover");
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
            var damage = new List<BattleEffects.Burst>();
            match.effects = new BattleEffects();
            match.effects.Sound = e =>
            {
                if (e.kind == BattleEffects.Kind.Shatter || e.kind == BattleEffects.Kind.Nova) damage.Add(e);
            };
            double initialShield = match.bases[1].shield;
            match.Redeem(0, Skill.Snipe, 6000000, Vector2.zero, false);
            for (int i = 0; i < 160; ++i) match.Step(Dt);
            Require(damage.Count == 0 && match.shots.Count == 0 && match.flashes.Count == 0 &&
                initialShield - match.bases[1].shield > 5e6,
                "Shield should absorb the whole sniper volley silently");

            // The next volley breaks the weakened shield and reaches the exposed core.
            match.bases[1].reviveUsed = true;
            match.bases[1].shield = 10000;
            match.Redeem(0, Skill.Snipe, 6000000, Vector2.zero, false);
            for (int i = 0; i < 160; ++i) match.Step(Dt);
            Require(!match.bases[1].alive && damage.Count == 2 && damage.All(e => e.team == 1) &&
                damage[0].kind == BattleEffects.Kind.Shatter && damage[1].kind == BattleEffects.Kind.Nova &&
                damage[0].tick < damage[1].tick, "Expected one shield break sound followed by one elimination sound");
            Debug.Log($"TideChecks: one shield break at tick {damage[0].tick}, one elimination at tick {damage[1].tick}");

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

        static void CheckSnipeEffects()
        {
            // One real volley traverses three distinct surfaces. Remove the
            // other launchers so that each capture is attributable to it.
            Battle Lane(double hp, BattleEffects effects)
            {
                Battle match = EmptyRange(0);
                match.effects = effects;
                for (int y = 450; y < 550; ++y)
                {
                    Array.Fill(match.cells, 1u, y*Battle.GridSize+250, 180);
                    Array.Fill(match.cells, 2u, y*Battle.GridSize+550, 360);
                }
                match.Redeem(0, Skill.Snipe, hp, Vector2.zero, false);
                Shot volley = match.shots.Single();
                volley.age = 0;
                volley.p = new Vector2(.30f,.50f);
                volley.dir = volley.launchDir = Vector2.right;
                foreach (var pellet in volley.members) pellet.p = volley.p;
                return match;
            }

            var lightning = new Queue<BattleEffects.Burst>();
            void Hear(BattleEffects.Burst e)
            {
                if (e.kind == BattleEffects.Kind.Breach || e.kind == BattleEffects.Kind.Strike) lightning.Enqueue(e);
            }
            var fx = new BattleEffects { Sound = Hear };
            var live = Lane(12000000, fx);
            var reference = Lane(12000000, null);
            int first = -1, hits = 0;
            using var trails = new ParticleTrails();
            for (int i = 0; i < 31; i++)
            {
                live.Step(Dt);
                reference.Step(Dt);
                fx.Flush(live.tick);
                trails.Sample(live);
                if (i == 5) Require(fx.minor.All(b => b.size == 0), "Friendly land emitted a capture");
                if (i == 12) Require(fx.minor.Any(b => b.kind == BattleEffects.Kind.Dust && b.previous < 0),
                    "Neutral capture lost its dust");
                foreach (var b in fx.major)
                {
                    if (b.size <= 0 || b.tick != live.tick) continue;
                    Require(b.point.x >= 550 && b.point.x < 910 && b.team == 0 && b.previous == 1,
                        "Sniper bolts must originate on a paid enemy cell");
                    int tile = (int)b.point.y*Battle.GridSize + (int)b.point.x;
                    Require((live.cells[tile]&7u) == 1u, "Burst escaped captured cells");
                    Require(b.kind == (first < 0 ? BattleEffects.Kind.Breach : BattleEffects.Kind.Strike),
                        "First breach and continuous strikes should be distinct");
                    Require(lightning.Count > 0 && lightning.Dequeue().Equals(b),
                        "Sniper lightning sound must match the capture's kind, tick and position");
                    if (first < 0)
                    {
                        first = live.tick;
                        CheckSparkPixels(live, trails, b.point);
                    }
                    hits++;
                }
                Require(lightning.Count == 0, "Duplicate lightning sound or electric hit on friendly/neutral land");
            }
            Require(first > 12 && hits >= 12 && fx.major.Any(b => b.tail.sqrMagnitude > 400),
                "Missing sustained lightning");
            Require(live.cells.SequenceEqual(reference.cells) &&
                live.shots.Single().energy == reference.shots.Single().energy, "Particles changed combat");
            fx.Reset();
            fx.Sound = Hear;
            Require(fx.major.All(b => b.size == 0) && fx.minor.All(b => b.size == 0), "Stale bursts on replay");
            live = Lane(Battle.SwarmCount * (Battle.CellHp - 1), fx);
            foreach (var m in live.shots.Single().members) m.p = new Vector2(.55f,.5f);
            live.shots.Single().p = new Vector2(.55f,.5f);
            live.Step(Dt);
            fx.Flush(live.tick);
            Require(live.shots.Count == 0 && lightning.Count == 0 && fx.major.All(b => b.size == 0),
                "Unaffordable land emitted lightning");
            Debug.Log($"TideChecks: sniper sound matched one breach and {hits-1} strikes, friendly/neutral/insufficient HP, replay reset and identical combat OK");
        }

        static void CheckSparkPixels(Battle battle, ParticleTrails trails, Vector2 center)
        {
            using var field = new StarFluid();
            var previous = RenderTexture.active;
            var effects = battle.effects;
            var sample = new Texture2D(280,280,TextureFormat.RGB24,false);
            try
            {
                Color32[] Read(BattleEffects sink)
                {
                    battle.effects = sink;
                    var surface = (RenderTexture)trails.Composite(battle,field.Render(battle),field.Cells);
                    RenderTexture.active = surface;
                    Vector2 p = center * (surface.width/(float)Battle.GridSize);
                    sample.ReadPixels(new Rect((int)p.x-140, surface.height-(int)p.y-140,280,280),0,0);
                    RenderTexture.active = previous;
                    return sample.GetPixels32();
                }
                Color32[] before = Read(null), after = Read(effects);
                int bright = 0;
                for (int n = 0; n < before.Length; ++n)
                {
                    int dx = n%280-140, dy = n/280-140;
                    if (dx*dx+dy*dy < 35*35) continue;
                    if (after[n].b - before[n].b > 48 && after[n].g - before[n].g > 40) ++bright;
                }
                Require(bright > 120, $"Missing GPU lightning outside the sniper head ({bright} pixels)");
                Require(after.SequenceEqual(Read(effects)), "Repainting a frozen tick changed its particle pattern");
                effects.Intensity = .34f;
                var soft = Read(effects);
                effects.Intensity = 1;
                Require(soft.Sum(c => (int)c.b) < after.Sum(c => (int)c.b) && after.SequenceEqual(Read(effects)),
                    "Changing particle intensity must update a paused field and restore the same pattern");
                Debug.Log($"TideChecks: GPU sniper arcs light {bright} pixels outside the head, frozen repaint and intensity OK");
            }
            finally
            {
                battle.effects = effects;
                RenderTexture.active = previous;
                UnityEngine.Object.DestroyImmediate(sample);
            }
        }

        static void CheckSnipe()
        {
            var match = EmptyRange(0);
            // No capture cost: only flight time can reduce damage, even on a rebound.
            Array.Fill(match.cells, 1u);
            int launches = 0;
            match.effects = new BattleEffects();
            match.effects.Sound = e =>
            {
                if (e.kind == BattleEffects.Kind.Launch) ++launches;
            };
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
            Require(launches == 0, "Sniper launch sound during charge");
            match.aimPoint = new Vector2(.13f, .9f);
            match.Step(Dt);
            Require(launches == 1, "Expected one sound on sniper release");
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
            float diagonal = Mathf.Sqrt(2f) / Battle.SnipeSpeed;
            foreach (float distance in new[] { 0f, 1f, 1.5f, 2f, 2.5f, 3f })
            {
                double expected = Math.Min(1, (3 - distance) / 2);
                Require(Math.Abs(Battle.SnipePower(distance * diagonal) - expected) < 1e-6,
                    $"Wrong sniper damage at {distance} diagonals");
            }
            int flightTicks = Mathf.CeilToInt(3 * diagonal / Dt);
            for (int i = 22; i < flightTicks - 1; ++i)
            {
                match.Step(Dt);
                double power = Math.Min(1, (3 - (i + 1) * Dt / diagonal) / 2);
                Require(match.shots.Contains(shot) && Math.Abs(shot.energy / 16777216 - power) < 1e-5,
                    $"Sniper power on flight tick {i+1} after {shot.bounces} reflections");
            }
            Require(shot.bounces >= 3, "Expected multiple sniper reflections");
            Array.Fill(match.cells, 2u);
            match.Step(Dt);
            Require(match.shots.Count == 0 && shot.energy == 0 && match.tick == ticks + flightTicks &&
                match.cells.All(c => c == 2u), "Expired sniper should vanish before painting or hitting");
            Require(launches == 1, "Reflection replayed the sniper launch sound");
            Debug.Log($"TideChecks: charge={ticks} ticks, flight={flightTicks} ticks, bounces={shot.bounces}, linear sniper damage 100/75/50/25/0% OK");
        }

        static void CheckSnipeRange()
        {
            // Both bare turrets are at the farthest pair of corners. A
            // correctly aimed shot must still reach the exposed enemy core.
            var duel = new Battle(33, new Balance { ammo = 0, shield = 0 }) { commander = 0 };
            duel.aimPoint = duel.bases[3].p;
            Array.Fill(duel.cells, 4u);
            duel.Redeem(0, Skill.Snipe, 6000000, Vector2.zero, false);
            for (int i = 0; i < 135 && duel.bases[3].alive; ++i) duel.Step(Dt);
            Require(!duel.bases[3].alive, "Sniper expired before a direct diagonal hit");

            // The first 60 flight ticks cover 975 cells without wall contacts.
            // Every captured tile costs 8, including those past the former threshold.
            const double budget = 120000000;
            foreach (uint owner in new uint[] { 2, 0, 1 })
            {
                var match = EmptyRange(0);
                Array.Fill(match.cells, owner);
                match.Redeem(0, Skill.Snipe, budget, Vector2.zero, false);
                var sniper = match.shots.Single();
                sniper.age = 0;
                sniper.p = Vector2.one * .04f;
                sniper.dir = sniper.launchDir = Vector2.one.normalized;
                foreach (var p in sniper.members) p.p = sniper.p;
                for (int i = 0; i < 60; ++i) match.Step(Dt);
                int taken = owner == 1 ? 0 : match.cells.Count(c => (c & 7) == 1);
                Require((owner == 1 || taken > 0) && budget - sniper.energy == 8 * taken,
                    $"Wrong sniper capture cost on owner {owner}");
                // Continue on friendly ground. Decay must preserve previous losses.
                double remaining = sniper.energy;
                Array.Fill(match.cells, 1u);
                int expiry = Mathf.CeilToInt(Battle.SnipeLife / Dt);
                for (int i = 60; i < expiry; ++i)
                {
                    match.Step(Dt);
                    if (i + 1 < expiry)
                        Require(Math.Abs(sniper.energy / remaining - Battle.SnipePower(sniper.age)) < 1e-6,
                            "Time decay refunded or double-counted capture losses");
                }
                Require(match.shots.Count == 0, "Missed sniper outlived its flight window");
                match.Redeem(0, Skill.Snipe, 1000000, Vector2.zero, false);
                var next = match.shots.Single();
                Require(next.Charging && next.bounces == 0 && next.maxAge == Battle.SnipeLife &&
                    Math.Abs(next.members.Sum(p => p.energy) - 1000000) < .01, "Pooled sniper inherited decay");
                Debug.Log($"TideChecks: sniper owner={owner}, captured={taken}, spent={budget-remaining}, timeout OK");
            }
        }
    }
}
#endif
