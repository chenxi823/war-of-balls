using System;
using System.Collections.Generic;
using UnityEngine;

namespace Tide
{
    public sealed class BaseState
    {
        public int team;
        public Vector2 p, dir;
        internal Vector2? defenseAim;
        internal int defenseCell = -1;
        internal const double StartingHp = 20e6;
        internal const float ReviveSeconds = 2f;
        public double shield = Balance.StartingShield, ammo = 500000, hp = StartingHp;
        public bool alive = true;
        public float deathTime;
        internal bool reviveUsed;
        internal LabTeam rules;
        internal int revivals, lastKiller = -1;
        internal double reviveDelay, reviveShield;
        public bool Reviving => reviveDelay > 0;
        public float ReviveRemaining => (float)(reviveDelay / TideGame.BasePace);
        public double[] totals = new double[5];
        public int breaks, bonus;
        internal int awardedMarbles, lastMarbleAward;
        public int lights;
        internal float lastLevelTime = -100f, lastLightTime = -100f;
        public float share;

        // Both the visual rim and radial emitters use the same position.
        internal float rimRadius = 51f / 480f;
        internal const float CoreRadius = 5f / 480f;
        internal float MuzzleRadius => shield > 0 ? rimRadius : .055f;
        internal float HitRadius => shield > 0 ? rimRadius : CoreRadius;
        // Measure both ranges from the core, including after a shield breaks.
        internal const float DefenseRadiusFactor = 2f;
        internal float DefenseRadius => DefenseRadiusFactor * MuzzleRadius * DefenseScale;
        internal float OrbDefenseRadius => 2.5f * MuzzleRadius * DefenseScale;
        float DefenseScale => rules == null ? 1 : rules.defense ? rules.defenseRange : 0;
        internal float DefenseGridRadiusSq
        {
            get
            {
                float r = DefenseRadius * Battle.GridSize;
                return r * r;
            }
        }
    }

    public sealed class Shot
    {
        public int team;
        public Skill skill;
        public Vector2 p, dir;
        public float radius;
        public double energy;
        internal float speed, age, maxAge, legAge;
        internal int bounces, mirror;
        internal Shot[] members;
        internal Vector2 from, to;
        internal bool stopped, painted, assembling;
        internal float footprint;
        internal int query;
        internal Vector2 launchDir;
        internal bool opening, scattered;
        internal float chargeDuration = Battle.ChargeTime;
        internal float ChargeDuration => opening ? Battle.ChargeTime * .5f : chargeDuration;
        internal Vector2[] rays;
        internal Vector2 pullOffset;
        internal float splitReady;
        internal bool Charging => skill == Skill.Snipe && age < 0f;
    }

    public sealed class Wave
    {
        public int team;
        public Vector2 p;
        public float radius, life;
        internal float startR, endR, dur;
        internal double energy, elapsed;
        internal Shot[] members;
        internal Vector2[] rays;
        internal float curve;
    }

    public sealed class Flash
    {
        public int team;
        public Vector2 p;
        public float life, radius;
        internal float dur;
    }

    [Serializable]
    public sealed class Balance
    {
        internal const double StartingShield = 125e6;
        public double shield = StartingShield, ammo = 500000;
        public float overtime = 1190, limit = 1480;
        public static Balance Load()
        {
            var settings = Resources.Load<TextAsset>("Balance");
            var cfg = settings ? JsonUtility.FromJson<Balance>(settings.text) : new Balance();
            cfg.overtime = Mathf.Clamp(cfg.overtime, 1, 1430);
            cfg.limit = Mathf.Clamp(cfg.limit, cfg.overtime + 10, 1500);
            return cfg;
        }
    }

    public sealed partial class Battle
    {
        const int MaxFlashes = 64;
        internal const float ChargeTime = 1.2f;
        // 36 rounds per real second at 1x. Ammunition affects power, not cadence.
        internal const float GunRate = 72f, GunRadius = .00175f;
        internal const float SnipeSpeed = .975f;
        // The arena spans [0,1] on each axis. Flight starts at release.
        internal static readonly float SnipeDiagonalTime = Mathf.Sqrt(2f) / SnipeSpeed;
        internal static readonly float SnipeLife = 3f * SnipeDiagonalTime;
        readonly Balance tuning;
        internal static readonly Vector2[] Corners = { new Vector2(0.13f, 0.13f), new Vector2(0.87f, 0.13f), new Vector2(0.13f, 0.87f), new Vector2(0.87f, 0.87f) };
        // Screen-space y points down. Array order is TL, TR, BL, BR.
        static readonly float[] StartDegrees = { -60, 30, 210, 120 };
        static readonly float[] DegreesPerSecond = { 36, -36, -36, 36 };

        public readonly BaseState[] bases = new BaseState[4];
        public readonly List<Shot> shots = new List<Shot>(160);
        public readonly List<Wave> waves = new List<Wave>(16);
        public readonly List<Flash> flashes = new List<Flash>(24);
        public float time;
        public int winner = -1;
        // Spectators leave this unset, preserving the seeded simulation.
        internal int commander = -1;
        internal Vector2? aimPoint;
        public float winnerAt { get; private set; }
        public Action<int> Killed;
        public Func<int, bool> Bonus;
        public Func<int, double> SuspendForRevive;
        public Action<int> ResumeAfterRevive;
        internal BattleEffects effects;

        readonly System.Random _rng, _gunSpread;
        readonly Stack<Shot> _shotPool = new Stack<Shot>(160);
        readonly Stack<Wave> _wavePool = new Stack<Wave>(16);
        readonly Stack<Flash> _flashPool = new Stack<Flash>(24);
        readonly float[] _gunCd = new float[4];

        public Battle(int seed) : this(seed, Balance.Load()) { }

        internal Battle(int seed, Balance balance) : this(seed, balance, null) { }
        internal Battle(int seed, LabRules lab) : this(seed, Balance.Load(), lab) { }

        internal Battle(int seed, Balance balance, LabRules lab)
        {
            this.lab = lab;
            if (lab != null) _labGunPhase = new double[4];
            _area[0] = cells.Length;
            _openingSeed = seed ^ 0x2bf05aa1;
            _rng = new System.Random(seed);
            _gunSpread = new System.Random(seed ^ 0x37d73);
            _lightRandom = new System.Random(seed ^ 0x521a9);
            tuning = balance;
            for (int t = 0; t < 4; t++)
            {
                float a = StartDegrees[t] * Mathf.Deg2Rad;
                bases[t] = new BaseState { team = t, p = Corners[t], dir = new Vector2(Mathf.Cos(a), Mathf.Sin(a)), shield=tuning.shield, ammo=tuning.ammo };
                if (lab != null) ConfigureLabBase(bases[t]);
                // Preserve the seeded sequence used by orb targeting.
                _rng.NextDouble();
                _rng.NextDouble();
                _gunCd[t] = 0.05f * t + 0.08f;
                if (bases[t].alive) SeedTerritory(bases[t]);
            }
            UpdateShares();
            _rng.NextDouble(); // Former bonus timer, before the first orb roll.
        }

        public void Redeem(int team, Skill skill, double amount, Vector2 hit, bool deathrattle)
        {
            // Clearing an active team at the lab's time limit or on demand
            // must never trigger a deathrattle after the scores are final.
            if (lab != null && winner >= 0) return;
            if (team < 0 || team > 3 || amount <= 0.0 || double.IsNaN(amount) || double.IsInfinity(amount)) return;
            var b = bases[team];
            if ((uint)skill >= b.totals.Length) return;
            if (deathrattle)
            {
                if (b.alive || b.Reviving || skill != Skill.Orb || b.deathTime != time || b.rules?.deathOrb == false) return;
            }
            else if (!b.alive || winner != -1) return;

            var rules = lab?.teams[team];
            if (rules != null)
            {
                amount = LabPayout(rules, skill, amount);
                if (amount <= 0) return;
            }
            float mag = LogMag(amount);
            effects?.Cast(tick, b, skill, mag);
            b.totals[(int)skill] += amount;

            if (skill == Skill.Shield)
            {
                AddShield(b, amount);
                AddFlash(team, b.p, 0.08f + 0.06f * mag, 0.30f);
                return;
            }
            if (skill == Skill.Gun)
            {
                b.ammo = rules == null ? b.ammo + amount : LabRules.Cap(b.ammo + amount);
                AddFlash(team, b.p + b.dir * 0.06f, 0.045f + 0.03f * mag, 0.20f);
                return;
            }
            if (rules != null && CombineIfFull(team, skill, amount, rules)) return;
            if (skill == Skill.Orb)
            {
                float r = OrbRadiusFor(team, amount);
                Vector2 start = b.p, d;
                if (deathrattle)
                {
                    // The shield is gone. Even an outward roll starts at the
                    // core, then rebounds off the wall through normal physics.
                    d = Rot(Vector2.right, Randf() * (2f * Mathf.PI));
                }
                else
                {
                    int tgt = PickEnemy(team);
                    Vector2 aim = team == commander && aimPoint.HasValue
                        ? Norm(aimPoint.Value - b.p, b.dir)
                        : tgt >= 0 ? Norm(bases[tgt].p - b.p, b.dir) : b.dir;
                    d = Rot(aim, (Randf() - 0.5f) * 0.24f);
                    // A muzzle near a wall needs room to clear its own shield.
                    float offset = b.MuzzleRadius + r + .002f;
                    start = b.p + d * offset;
                    if (start.x < r || start.x > 1-r) d.x = -d.x;
                    if (start.y < r || start.y > 1-r) d.y = -d.y;
                    start = b.p + d * offset;
                    AddFlash(team, b.p, 0.05f + 0.04f * mag, 0.25f);
                }
                float speed = .24f - .07f * mag;
                float life = 18f;
                if (rules != null)
                {
                    speed *= rules.orbSpeed;
                    life = rules.orbLife > 0 ? rules.orbLife * TideGame.BasePace : float.PositiveInfinity;
                }
                SpawnShot(team, Skill.Orb, start, d, r, speed, life, amount);
            }
            else if (skill == Skill.Snipe)
            {
                // Negative age denotes assembly. There is no moving hitbox or ink
                // until the muzzle direction has been sampled at the end of it.
                SpawnShot(team, Skill.Snipe, b.p + b.dir * b.MuzzleRadius, b.dir,
                    .006f + .004f * mag, SnipeSpeed * (rules?.snipeSpeed ?? 1f),
                    SnipeLife * (rules?.snipeLife ?? 1f), amount, rules);
            }
            else
            {
                // Reduce lifetime and range together to preserve the radial speed.
                float start = b.MuzzleRadius;
                float travel = 1.4f * (1.26f - start);
                float duration = travel / StormSpeed;
                if (rules != null)
                {
                    duration *= rules.stormLife;
                    travel *= rules.stormLife * rules.stormSpeed;
                }
                SpawnWave(team, b.p, start, start + travel, duration, amount);
                AddFlash(team, b.p, 0.07f + 0.05f * mag, 0.32f);
            }
        }

        public void Step(float dt)
        {
            // A non-finite or enormous delta can round back to itself
            // after subtracting a frame, trapping an unlimited game here.
            if (!(dt > 0) || dt - 1f / 60f >= dt) return;
            while (dt > 0f && winner < 0)
            {
                float h = Mathf.Min(dt, 1f / 60f);
                dt -= h;
                StepFixed(h);
            }
        }

        double _labElapsed;
        void StepFixed(float dt)
        {
            // Preserve the seeded clock of standard matches. Accumulating
            // 1/60 in a float would lose minutes in a multi-hour laboratory.
            if (lab == null) time += dt;
            else
            {
                _labElapsed += dt;
                time = (float)_labElapsed;
            }
            tick++;
            if (lab != null && (tick & (TrailPeriod / 2 - 1)) == 0) ClearExpiredTrails();
            float u = Mathf.Clamp01(time / tuning.overtime);
            float sd = Mathf.InverseLerp(tuning.overtime,tuning.limit,time);
            if (lab != null)
            {
                float clock = time / TideGame.BasePace;
                u = lab.overtime > 0 ? Mathf.Clamp01(clock / lab.overtime) : 0;
                sd = lab.overtime > 0 && lab.limit > lab.overtime
                    ? Mathf.InverseLerp(lab.overtime, lab.limit, clock) : 0;
            }
            double fracDecay = .00002 + .0004 * u * u + .009 * sd + .045 * sd * sd;
            double flatDecay = 4800 * u * u + 250000 * sd + 1000000 * sd * sd;

            for (int t = 0; t < 4; t++)
            {
                var b = bases[t];
                if (!b.alive) continue;
                double weak = Mathf.Clamp(1f + 0.65f * (0.25f - b.share), 0.80f, 1.35f);
                if (lab != null) StepLabResources(b, dt, (b.shield * fracDecay + flatDecay) * weak);
                else if (b.shield > 0.0) { b.shield -= (b.shield * fracDecay + flatDecay) * weak * dt; if (b.shield <= 0.0) BreakShield(b); }
                // Preserve the starting footprint when changing the initial HP.
                b.rimRadius = Mathf.Lerp(b.rimRadius, ShieldRadius(b), 1f - Mathf.Exp(-10f * dt));
                if (!_openingAim) AimTurret(b, dt);
            }
            // All four barrels read the same pre-fire state.
            for (int t = 0; t < 4; ++t)
            {
                var b = bases[t];
                if (b.alive && b.ammo > 0)
                {
                    if (lab != null)
                    {
                        StepLabGun(t, b, dt);
                        continue;
                    }
                    // At 1x there are only 30 battle steps per second. Carry the
                    // fractional cooldown and emit every round due this step.
                    _gunCd[t] -= dt;
                    while (_gunCd[t] <= 0f)
                    {
                        _gunCd[t] += 1f / GunRate;
                        FireGun(t, b);
                    }
                }
            }
            StepProjectiles(dt);
            UpdateShares();
            StepFlashes(dt);
            ResolveOutcome(dt);
            if (winner == -1 && (CollectingLights || lightPoints.Count != 0)) StepLights(dt);
            // The volley can reclaim the last cell or destroy a pellet. Show the
            // target that still exists on this frame without turning twice.
            foreach (var b in bases) RefreshDefense(b);
        }

        void FireGun(int team, BaseState b)
        {
            if (lab != null)
            {
                FireLabGun(team, b, lab.teams[team]);
                return;
            }
            bool defending = b.defenseAim.HasValue;
            // Lock cost and damage together at launch. Switching targets or
            // leaving point defense never changes a round already in flight.
            double energy = b.ammo * .03 / GunRate * (defending ? 3 : 1);
            b.ammo -= energy;
            float spread = ((float)_gunSpread.NextDouble() - .5f) * .115f;
            Vector2 dir = defending ? b.dir : Rot(b.dir, spread);
            // A recaptured shield can enclose hostile cells behind its muzzle.
            const float muzzle = 17f / 480f;
            bool inside = defending && (b.defenseAim.Value - b.p).sqrMagnitude < muzzle * muzzle;
            float speed = .59f + (float)_gunSpread.NextDouble() * .14f;
            SpawnShot(team, Skill.Gun, inside ? b.p : b.p + dir * muzzle,
                dir, GunRadius, speed, float.PositiveInfinity, energy);
        }

        void StepFlashes(float dt)
        {
            for (int i = flashes.Count - 1; i >= 0; i--)
                if ((flashes[i].life -= dt / flashes[i].dur) <= 0f) SwapPop(flashes, _flashPool, i);
        }

        void ApplyHit(BaseState b, double damage, int attacker = -1)
        {
            if (!b.alive || damage <= 0 || b.team == winner) return;
            if (b.shield <= 0)
            {
                // A direct hit on the exposed core is lethal at any game time.
                if (b.hp > 0 && lab != null) b.lastKiller = attacker;
                b.hp = 0;
                return;
            }
            b.shield -= damage;
            if (b.shield <= 0) BreakShield(b);
        }

        void BreakShield(BaseState b)
        {
            effects?.Impact(BattleEffects.Kind.Shatter, tick, b.team, b.p, b.dir, b.rimRadius * GridSize);
            b.shield = 0;
            b.breaks++;
        }

        float ShieldRadius(BaseState b)
        {
            double ratio = b.shield / Math.Max(1, b.rules?.shield ?? tuning.shield);
            float radius = (30f + 21f * Mathf.Sqrt((float)Math.Min(ratio, float.MaxValue))) / 480f;
            if (b.rules != null) radius = Mathf.Max(BaseState.CoreRadius, radius * b.rules.rim);
            return Mathf.Min(radius, MaxRimRadius);
        }

        void Revive(BaseState b)
        {
            b.reviveDelay = 0;
            b.alive = true;
            b.deathTime = 0;
            b.hp = BaseState.StartingHp;
            b.shield = b.reviveShield;
            b.reviveShield = 0;
            b.lastKiller = -1;
            b.rimRadius = ShieldRadius(b);
            ResumeAfterRevive?.Invoke(b.team);
            AddFlash(b.team, b.p, .18f, .5f);
            effects?.Cast(tick, b, Skill.Shield, 1f);
        }

        void ResolveOutcome(float dt)
        {
            int alive = 0, pending = 0, lastAlive = -1;
            bool beforeLimit = lab == null ? time < tuning.limit : lab.limit <= 0 || time < lab.limit * TideGame.BasePace;
            for (int t = 0; t < 4; t++)
            {
                var b = bases[t];
                // Finish the current volley before bringing a base back. It
                // keeps all its ammo and the full new shield on the return tick.
                if (b.Reviving)
                {
                    b.reviveDelay -= dt;
                    if (b.Reviving) { pending++; continue; }
                    Revive(b);
                }
                if (!b.alive) continue;
                if (b.hp <= 0.0)
                {
                    b.alive = false; b.deathTime = time;
                    b.hp = b.shield = 0;
                    effects?.Impact(BattleEffects.Kind.Nova, tick, t, b.p, b.dir);
                    AddFlash(t, b.p, 0.18f, 0.55f);
                    if (beforeLimit && (lab == null ? !b.reviveUsed :
                        b.rules.revives < 0 || b.revivals < b.rules.revives))
                    {
                        b.reviveUsed = true;
                        b.revivals++;
                        b.reviveDelay = BaseState.ReviveSeconds * TideGame.BasePace;
                        double stored = SuspendForRevive?.Invoke(t) ?? 0d;
                        b.reviveShield = lab == null ? stored * .5 :
                            Math.Min(b.rules.maxShield, LabRules.Cap(stored * b.rules.reviveFactor));
                        pending++;
                    }
                    else
                    {
                        if (lab != null) AwardLoot(b);
                        Killed?.Invoke(t);
                    }
                }
                else { alive++; lastAlive = t; }
            }
            if (lab != null)
            {
                if (!beforeLimit || pending == 0 && (alive <= 1 || OnlyAlliesRemain(lastAlive))) FinishLab();
                return;
            }
            if (pending > 0 && time < tuning.limit) return;
            if (alive == 1) SetWinner(lastAlive);
            else if (alive == 0 || time >= tuning.limit)
            {
                int best = 0; double bestSc = double.NegativeInfinity;
                for (int t = 0; t < 4; t++)
                {
                    var b = bases[t];
                    if (pending > 0 && !(alive > 0 ? b.alive : b.Reviving)) continue;
                    double sumTot = b.totals[0] + b.totals[1] + b.totals[2] + b.totals[3] + b.totals[4];
                    double sc = (b.alive ? 1e12 : 0.0) + b.hp * 2.0 + b.shield + b.share * 2e7 + b.breaks * 1e6 + b.bonus * 5e5 + sumTot * 0.01;
                    if (sc > bestSc) { bestSc = sc; best = t; }
                }
                SetWinner(best);
            }
        }

        void SetWinner(int w)
        {
            winner = w; winnerAt = time;
            lightPoints.Clear();
            // The time-limit tiebreak must leave the same single-survivor state as a knockout.
            foreach (var b in bases)
            {
                if (lab != null && Allied(b.team, w) && b.alive) continue;
                // A hard time limit can end a countdown early.
                if (b.Reviving)
                {
                    b.reviveDelay = b.reviveShield = 0;
                    if (b.team != w) { b.deathTime = time; Killed?.Invoke(b.team); }
                }
                if (b.team == w) { b.alive = true; b.deathTime = 0; continue; }
                if (!b.alive) continue;
                b.alive = false; b.deathTime = time; b.hp = b.shield = 0;
                effects?.Impact(BattleEffects.Kind.Nova, tick, b.team, b.p, b.dir);
                Killed?.Invoke(b.team);
            }
            if (bases[w].hp < 1.0) bases[w].hp = 1.0;
            SpawnWave(w, bases[w].p, 0.04f, 1.45f, 2.8f, 0.0);
            AddFlash(w, bases[w].p, 0.22f, 0.65f);
        }

        Shot SpawnShot(int team, Skill skill, Vector2 p, Vector2 dir, float radius, float speed, float maxAge, double energy, LabTeam sniper = null)
        {
            var s = _shotPool.Count > 0 ? _shotPool.Pop() : new Shot();
            s.team = team; s.skill = skill; s.p = p; s.dir = dir; s.radius = radius; s.speed = speed;
            s.painted = s.opening = s.scattered = false;
            s.legAge = s.splitReady = 0;
            s.chargeDuration = sniper != null ? sniper.charge * TideGame.BasePace : ChargeTime;
            s.age = skill == Skill.Snipe ? -s.chargeDuration : 0f;
            s.launchDir = dir;
            s.maxAge = maxAge; s.energy = energy; s.bounces = 0;
            if (skill == Skill.Snipe)
            {
                // The free opening volley always uses the standard geometry.
                int count = sniper == null ? SwarmCount : Mathf.Clamp(sniper.snipeCount, 1, MaxLabSnipers);
                s.rays = PelletDirections(count);
                s.members = MakePellets(team, skill, SnipeRadius, energy, count, s.rays);
                if (!s.Charging)
                {
                    foreach (Shot pellet in s.members) pellet.p = s.p;
                    effects?.Impact(BattleEffects.Kind.Launch, tick, team, p, dir);
                    AddFlash(team, p, .036f, .14f);
                }
            }
            else if (lab != null)
            {
                if (skill == Skill.Gun) _labGuns[team]++;
                if (skill == Skill.Orb) _labOrbs[team]++;
            }
            shots.Add(s);
            return s;
        }

        void SpawnWave(int team, Vector2 p, float sr, float er, float dur, double energy)
        {
            var w = _wavePool.Count > 0 ? _wavePool.Pop() : new Wave();
            w.team = team; w.p = p; w.startR = sr; w.endR = er; w.radius = sr; w.dur = dur; w.life = 1f; w.energy = energy;
            w.elapsed = 0;
            if (energy > 0)
            {
                var rules = lab?.teams[team];
                int count = rules == null ? 2 * StormRays.Length : Mathf.Clamp(rules.stormCount, 1, MaxLabStorm);
                w.rays = PelletDirections((count + 1) / 2);
                w.curve = ArcBend * (rules?.stormCurve ?? 1f);
                w.members = MakePellets(team, Skill.Storm, StormRadius, energy, count, w.rays);
            }
            waves.Add(w);
        }

        void AddFlash(int team, Vector2 p, float radius, float dur)
        {
            if (flashes.Count >= MaxFlashes) { int ev = 0; for (int i = 1; i < flashes.Count; i++) if (flashes[i].life < flashes[ev].life) ev = i; SwapPop(flashes, _flashPool, ev); }
            var f = _flashPool.Count > 0 ? _flashPool.Pop() : new Flash();
            f.team = team; f.p = p; f.radius = radius; f.dur = dur; f.life = 1f;
            flashes.Add(f);
        }

        int PickEnemy(int team) { int c = 0, pick = -1; for (int t = 0; t < 4; t++) if (!Allied(t, team) && bases[t].alive && _rng.Next(++c) == 0) pick = t; return pick; }
        static void SwapPop<T>(List<T> list, Stack<T> pool, int i) { int last = list.Count - 1; pool.Push(list[i]); list[i] = list[last]; list.RemoveAt(last); }

        static bool BounceWalls(Shot s)
        {
            float r = s.radius;
            // A clamped centre can round one float below the computed far wall.
            float far = 1f - r - 1e-7f;
            bool x = (s.p.x <= r && s.dir.x < 0) || (s.p.x >= far && s.dir.x > 0);
            bool y = (s.p.y <= r && s.dir.y < 0) || (s.p.y >= far && s.dir.y > 0);
            if (x) s.dir.x = -s.dir.x;
            if (y) s.dir.y = -s.dir.y;
            s.p = ClampUv(s.p, r);
            if (x || y) s.legAge = 0;
            return x || y;
        }

        float Randf() => (float)_rng.NextDouble();
        static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
        static Vector2 ClampUv(Vector2 p, float m) => new Vector2(Mathf.Clamp(p.x, m, 1f - m), Mathf.Clamp(p.y, m, 1f - m));
        static Vector2 Norm(Vector2 v, Vector2 fb) => v.sqrMagnitude > 1e-8f ? v.normalized : fb;
        static Vector2 Rot(Vector2 v, float a) { float c = Mathf.Cos(a), s = Mathf.Sin(a); return new Vector2(v.x * c - v.y * s, v.x * s + v.y * c); }
        static float LogMag(double amount) => Clamp01((float)((Math.Log10(Math.Max(amount, 100.0)) - 2.0) * 0.2));
    }
}
