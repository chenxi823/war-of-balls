using System;
using System.Collections.Generic;
using UnityEngine;

namespace Tide
{
    public sealed class BaseState
    {
        public int team;
        public Vector2 p, dir;
        public double shield = 25e6, ammo = 500000, hp = 20e6;
        public bool alive = true;
        public float hit, deathTime;
        public double[] totals = new double[5];
        public int breaks, bonus;
        public float share;
    }

    public sealed class Shot
    {
        public int team;
        public Skill skill;
        public Vector2 p, dir;
        public float radius;
        public double energy;
        internal float speed, age, maxAge, paintCd, inkCd;
        internal int bounces, hitMask;
    }

    public sealed class Wave
    {
        public int team;
        public Vector2 p;
        public float radius, life;
        internal float startR, endR, dur;
        internal double energy;
        internal int hitMask;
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
        public double shield = 25000000, ammo = 500000;
        public float armistice = 1050, overtime = 1190, limit = 1480;
        public float firepower = 1, bonusPeriod = 205;
        public static Balance Load()
        {
            var settings = Resources.Load<TextAsset>("Balance");
            var cfg = settings ? JsonUtility.FromJson<Balance>(settings.text) : new Balance();
            cfg.armistice = Mathf.Clamp(cfg.armistice, 0, 1320);
            cfg.overtime = Mathf.Clamp(cfg.overtime, cfg.armistice + 10, 1430);
            cfg.limit = Mathf.Clamp(cfg.limit, cfg.overtime + 10, 1500);
            return cfg;
        }
    }

    public sealed class Battle
    {
        const int G = 80, N = G * G, MaxShots = 28, MaxGunShots = 24, MaxWaves = 12, MaxFlashes = 24, MaxInk = 16;
        const float BaseR = 0.055f, ShieldR = 0.095f, GridDt = 0.25f, GhostGrace = 10f;
        readonly Balance tuning;
        const double MaxHp = 20e6;
        static readonly Vector2[] Corners = { new Vector2(0.13f, 0.13f), new Vector2(0.87f, 0.13f), new Vector2(0.13f, 0.87f), new Vector2(0.87f, 0.87f) };
        static readonly float[] BaseAng = { Mathf.PI * 0.25f, Mathf.PI * 0.75f, -Mathf.PI * 0.25f, -Mathf.PI * 0.75f };

        public readonly BaseState[] bases = new BaseState[4];
        public readonly List<Shot> shots = new List<Shot>(32);
        public readonly List<Wave> waves = new List<Wave>(16);
        public readonly List<Flash> flashes = new List<Flash>(24);
        public float time;
        public int winner = -1;
        // Spectators leave this unset, preserving the seeded simulation.
        internal int commander = -1;
        internal Vector2? aimPoint;
        public float winnerAt { get; private set; }
        public Action<int> Killed, Bonus;
        public Action<int, Vector2, Vector2, float, float> Ink;

        readonly System.Random _rng;
        readonly Stack<Shot> _shotPool = new Stack<Shot>(32);
        readonly Stack<Wave> _wavePool = new Stack<Wave>(16);
        readonly Stack<Flash> _flashPool = new Stack<Flash>(24);
        readonly float[] _sweepSpeed = new float[4], _sweepPhase = new float[4], _gunCd = new float[4];
        readonly double[] _gunBank = new double[4];
        float[] _g0 = new float[N], _g1 = new float[N], _g2 = new float[N], _g3 = new float[N];
        float[] _n0 = new float[N], _n1 = new float[N], _n2 = new float[N], _n3 = new float[N];
        float _gridAcc, _nextBonus, _postWin = GhostGrace;
        int _inkCount;

        public Battle(int seed)
        {
            _rng = new System.Random(seed);
            tuning = Balance.Load();
            for (int t = 0; t < 4; t++)
            {
                float a = BaseAng[t];
                bases[t] = new BaseState { team = t, p = Corners[t], dir = new Vector2(Mathf.Cos(a), Mathf.Sin(a)), share = 0.25f, shield=tuning.shield, ammo=tuning.ammo };
                _sweepSpeed[t] = 0.55f + Randf() * 0.17f;
                _sweepPhase[t] = Randf() * Mathf.PI * 2f;
                _gunCd[t] = 0.05f * t + 0.08f;
                PaintGrid(t, Corners[t], 0.17f, 0.85f);
            }
            _nextBonus = tuning.bonusPeriod + Randf() * 60f;
        }

        public void Redeem(int team, Skill skill, double amount, Vector2 hit, bool ghost)
        {
            if (team < 0 || team > 3 || amount <= 0.0 || double.IsNaN(amount) || double.IsInfinity(amount)) return;
            if (winner != -1 && (!ghost || _postWin <= 0f)) return;
            var b = bases[team];
            if (!b.alive && !ghost) return;
            var fx = b.p;
            float mag = LogMag(amount);

            if (skill == Skill.Shield)
            {
                if (!b.alive) return;
                b.totals[(int)skill] += amount; b.shield += amount;
                AddFlash(team, b.p, 0.08f + 0.06f * mag, 0.30f);
                return;
            }
            b.totals[(int)skill] += amount;
            if (skill == Skill.Gun)
            {
                if (b.alive) { b.ammo += amount; AddFlash(team, b.p + b.dir * 0.06f, 0.045f + 0.03f * mag, 0.20f); }
                else if (PickEnemy(team) is int gt && gt >= 0)
                {
                    Vector2 d = Norm(bases[gt].p - b.p, b.dir), sp = b.p + d * 0.06f;
                    SpawnShot(team, Skill.Gun, sp, d, 0.01f + 0.004f * mag, 0.72f, 1.5f, Math.Max(4000.0, amount * 0.25));
                    EmitInk(team, sp, d * 0.55f, 0.028f, 0.45f + 0.4f * mag);
                    AddFlash(team, fx, 0.05f, 0.20f);
                }
                return;
            }
            int tgt = PickEnemy(team);
            Vector2 aim = team == commander && aimPoint.HasValue && !ghost
                ? Norm(aimPoint.Value - b.p, b.dir)
                : tgt >= 0 ? Norm(bases[tgt].p - b.p, b.dir) : b.dir;
            if (skill == Skill.Orb)
            {
                Vector2 d = Rot(aim, (Randf() - 0.5f) * 0.24f);
                float r = Mathf.Clamp(0.025f + 0.090f * mag, 0.025f, 0.115f);
                SpawnShot(team, Skill.Orb, ClampUv(b.p + d * (ShieldR + r + 0.01f), r + 0.005f), d, r, 0.24f - 0.07f * mag, 18f, amount);
                AddFlash(team, fx, 0.05f + 0.04f * mag, 0.25f);
            }
            else if (skill == Skill.Snipe)
            {
                Vector2 sp = ClampUv(b.p + aim * (ShieldR + 0.012f), 0.01f);
                SpawnShot(team, Skill.Snipe, sp, aim, 0.006f + 0.004f * mag, 1.95f, 2.2f, amount);
                EmitInk(team, sp, aim * 0.85f, 0.022f, 0.65f + 0.35f * mag);
                AddFlash(team, fx, 0.06f + 0.03f * mag, 0.22f);
            }
            else // Storm: 4-7 overlapping slightly offset expanding waves
            {
                int count = Math.Min(7, 4 + (int)(mag * 3.99f));
                Vector2 center = b.p;
                double perWave = amount * 1.6 / count;
                for (int i = 0; i < count; i++)
                {
                    float a=i*2.4f+time;
                    Vector2 off = new Vector2(Mathf.Cos(a),Mathf.Sin(a))*.115f;
                    SpawnWave(team, ClampUv(center + off, 0.008f), 0.014f, 0.30f + 0.96f * mag + Randf() * 0.09f, 3.9f + i*.48f + mag*2, perWave);
                }
                AddFlash(team, fx, 0.07f + 0.05f * mag, 0.32f);
            }
        }

        public void Step(float dt)
        {
            if (dt <= 0f) return;
            _inkCount = 0;
            while (dt > 0f) { float h = dt > 0.05f ? 0.05f : dt; dt -= h; StepFixed(h); }
        }

        void StepFixed(float dt)
        {
            time += dt;
            if (winner != -1) _postWin = Mathf.Max(0f, _postWin - dt);
            float u = Mathf.Clamp01(time / Mathf.Max(1,tuning.armistice));
            float v = Mathf.InverseLerp(tuning.armistice,tuning.overtime,time);
            float sd = Mathf.InverseLerp(tuning.overtime,tuning.limit,time);
            double dmgScale = tuning.firepower * (0.022 + 0.085 * u * u + 0.21 * v + 1.6 * sd + 3 * sd * sd);
            double fracDecay = 0.00002 + 0.0004 * u * u + 0.009 * sd + 0.045 * sd * sd;
            double flatDecay = 4800.0 * u * u + 250000.0 * sd + 1000000.0 * sd * sd;
            double hpFloor = MaxHp * (1 - Mathf.SmoothStep(0,1,Mathf.InverseLerp(tuning.armistice-135,tuning.armistice,time)));

            for (int t = 0; t < 4; t++)
            {
                var b = bases[t];
                b.hit = Mathf.Max(0f, b.hit - dt * 2.8f);
                if (!b.alive) continue;
                float ang = BaseAng[t] + 0.80f * Mathf.Sin(time * _sweepSpeed[t] + _sweepPhase[t]);
                b.dir = t == commander && aimPoint.HasValue
                    ? Norm(aimPoint.Value - b.p, b.dir)
                    : new Vector2(Mathf.Cos(ang), Mathf.Sin(ang));
                if (winner == -1 || _postWin > 0f)
                {
                    double spend = b.ammo * 0.03 * dt;
                    b.ammo = Math.Max(0.0, b.ammo - spend);
                    _gunBank[t] = Math.Min(500000.0, _gunBank[t] + spend);
                    if ((_gunCd[t] -= dt) <= 0f) { _gunCd[t] = 0.22f; FireGun(t, b); }
                }
                if (winner == -1)
                {
                    double weak = Mathf.Clamp(1f + 0.65f * (0.25f - b.share), 0.80f, 1.35f);
                    if (b.shield > 0.0) { b.shield -= (b.shield * fracDecay + flatDecay) * weak * dt; if (b.shield <= 0.0) BreakShield(t, b); }
                    else if (v>0) b.hp -= MaxHp * (0.0008 * v + 0.012 * sd + 0.042 * sd * sd) * weak * dt;
                }
            }
            StepShots(dt, dmgScale, hpFloor);
            StepWaves(dt, dmgScale, hpFloor);
            StepFlashes(dt);
            if (winner == -1)
            {
                ResolveOutcome();
                if (winner == -1 && time >= _nextBonus) { TriggerBonus(); _nextBonus = time + Mathf.Max(1, tuning.bonusPeriod - 25f) + Randf() * 120f; }
            }
            if ((_gridAcc += dt) >= GridDt) { _gridAcc -= GridDt; StepGrid(); }
        }

        void FireGun(int t, BaseState b)
        {
            double e = Math.Max(1200.0, _gunBank[t]);
            float m = LogMag(e * 4.0);
            Vector2 d = Rot(b.dir, (Randf() - 0.5f) * 0.06f), sp = b.p + d * (BaseR + 0.015f);
            EmitInk(t, sp, d * 0.45f, 0.020f + 0.008f * m, 0.28f + 0.35f * m);
            if (shots.Count < MaxGunShots) { _gunBank[t] = 0.0; SpawnShot(t, Skill.Gun, sp, d, 0.008f + 0.006f * m, 0.68f, 1.6f, e); }
        }

        void StepShots(float dt, double dmgScale, double hpFloor)
        {
            for (int i = shots.Count - 1; i >= 0; i--)
            {
                var s = shots[i];
                s.age += dt;
                Vector2 prev = s.p;
                s.p += s.dir * (s.speed * dt);
                bool dead = s.age >= s.maxAge;
                if (!dead && s.skill == Skill.Gun)
                {
                    if (s.p.x < 0f || s.p.x > 1f || s.p.y < 0f || s.p.y > 1f) dead = true;
                    else
                    {
                        if ((s.paintCd -= dt) <= 0f) { s.paintCd = 0.14f; PaintGrid(s.team, s.p, 0.024f, 0.14f); }
                        if ((s.inkCd -= dt) <= 0f) { s.inkCd = 0.05f; EmitInk(s.team, s.p, s.dir * .31f, .023f, .055f); }
                        for (int t = 0; t < 4; t++)
                        {
                            var b = bases[t];
                            if (t == s.team || !b.alive) continue;
                            if (SegHit(prev, s.p, b.p, (b.shield > 0.0 ? ShieldR : BaseR) + s.radius))
                            { ApplyHit(t, s.team, s.energy * 12.0 * dmgScale, s.p, hpFloor, false); dead = true; break; }
                        }
                    }
                }
                else if (!dead && s.skill == Skill.Snipe)
                {
                    if ((s.paintCd -= dt) <= 0f) { s.paintCd = 0.045f; PaintGrid(s.team, s.p, 0.026f, 0.34f); }
                    if ((s.inkCd -= dt) <= 0f) { s.inkCd = 0.08f; EmitInk(s.team, s.p, s.dir * 0.70f, 0.018f, 0.55f); }
                    for (int t = 0; t < 4; t++)
                    {
                        var b = bases[t];
                        if (t == s.team || !b.alive || (s.hitMask & (1 << t)) != 0) continue;
                        if (SegHit(prev, s.p, b.p, (b.shield > 0.0 ? ShieldR : BaseR) + s.radius))
                        { s.hitMask |= 1 << t; ApplyHit(t, s.team, s.energy * 4.2 * dmgScale, s.p, hpFloor, true); }
                    }
                    if (BounceWalls(s))
                    {
                        s.bounces++; s.hitMask = 0; s.energy *= 0.80;
                        EmitInk(s.team, s.p, s.dir * 0.75f, 0.020f, 0.50f);
                        if (s.bounces > 3) dead = true;
                    }
                }
                else if (!dead) // Orb
                {
                    s.energy -= s.energy * (0.045 + 0.14 * SampleEnemyDye(s.team, s.p)) * dt;
                    if ((s.paintCd -= dt) <= 0f) { s.paintCd = 0.15f; PaintGrid(s.team, s.p, s.radius * 1.15f, 0.42f); }
                    if (BounceWalls(s)) { s.bounces++; s.energy *= 0.95; }
                    for (int t = 0; t < 4; t++)
                    {
                        var b = bases[t];
                        if (t == s.team || !b.alive) continue;
                        float hr = (b.shield > 0.0 ? ShieldR : BaseR) + s.radius;
                        Vector2 d = s.p - b.p; float d2 = d.x * d.x + d.y * d.y;
                        if (d2 >= hr * hr) continue;
                        float len = Mathf.Sqrt(d2);
                        Vector2 n = len > 1e-5f ? d / len : -s.dir;
                        s.p = ClampUv(b.p + n * (hr + 0.002f), s.radius + 0.002f);
                        if (Vector2.Dot(s.dir, n) < 0f) s.dir = Vector2.Reflect(s.dir, n).normalized;
                        ApplyHit(t, s.team, s.energy * 1.47 * dmgScale, b.p + n * (hr - s.radius), hpFloor, true);
                        s.energy *= 0.68; s.bounces++;
                        s.radius = Mathf.Clamp(0.025f + 0.090f * LogMag(s.energy), 0.025f, 0.115f);
                    }
                    if (s.energy <= 2500.0 || s.bounces > 10) dead = true;
                }
                if (dead) SwapPop(shots, _shotPool, i);
            }
        }

        void StepWaves(float dt, double dmgScale, double hpFloor)
        {
            for (int i = waves.Count - 1; i >= 0; i--)
            {
                var w = waves[i];
                if ((w.life -= dt / w.dur) <= 0f) { SwapPop(waves, _wavePool, i); continue; }
                w.radius = Mathf.Lerp(w.startR, w.endR, 1f - w.life);
                if (w.energy <= 0.0) continue;
                if ((w.hitMask & 16) == 0 && w.life <= 0.25f) { w.hitMask |= 16; PaintGrid(w.team, w.p, w.radius, 0.45f); }
                for (int t = 0; t < 4; t++)
                {
                    var b = bases[t];
                    if (t == w.team || !b.alive || (w.hitMask & (1 << t)) != 0) continue;
                    float hr = (b.shield > 0.0 ? ShieldR : BaseR) + w.radius;
                    Vector2 d = b.p - w.p;
                    if (d.x * d.x + d.y * d.y <= hr * hr) { w.hitMask |= 1 << t; ApplyHit(t, w.team, w.energy * dmgScale, b.p, hpFloor, true); }
                }
            }
        }

        void StepFlashes(float dt)
        {
            for (int i = flashes.Count - 1; i >= 0; i--)
                if ((flashes[i].life -= dt / flashes[i].dur) <= 0f) SwapPop(flashes, _flashPool, i);
        }

        void ApplyHit(int victim, int attacker, double dmg, Vector2 pos, double hpFloor, bool big)
        {
            var b = bases[victim];
            if (!b.alive || dmg <= 0.0) return;
            if (winner != victim)
            {
                if (b.shield > 0.0)
                {
                    if (dmg >= b.shield) { BreakShield(victim, b); }
                    else b.shield -= dmg;
                }
                else b.hp -= Math.Min(dmg * 0.22, MaxHp * (0.05 + 0.25*Mathf.InverseLerp(tuning.armistice,tuning.limit,time)));
                if (b.hp < hpFloor) b.hp = hpFloor;
            }
            b.hit = Mathf.Min(1f, b.hit + (big ? 0.65f : 0.25f));
            if (big) { AddFlash(attacker, pos, 0.065f, 0.24f); EmitInk(attacker, pos, Norm(pos - bases[attacker].p, Vector2.right) * 0.25f, 0.042f, 0.72f); }
            else AddFlash(attacker, pos, 0.032f, 0.14f);
        }

        void BreakShield(int t, BaseState b)
        {
            b.shield = 0.0; b.breaks++; b.hit = 1f;
            AddFlash(t, b.p, 0.14f, 0.42f); EmitInk(t, b.p, Vector2.zero, 0.08f, 1f);
        }

        void ResolveOutcome()
        {
            int alive = 0, lastAlive = -1;
            for (int t = 0; t < 4; t++)
            {
                var b = bases[t];
                if (!b.alive) continue;
                if (b.hp <= 0.0)
                {
                    b.alive = false; b.deathTime = time;
                    AddFlash(t, b.p, 0.18f, 0.55f); EmitInk(t, b.p, Vector2.zero, 0.10f, 1f);
                    Killed?.Invoke(t);
                }
                else { alive++; lastAlive = t; }
            }
            if (alive == 1) SetWinner(lastAlive);
            else if (alive == 0 || time >= tuning.limit)
            {
                int best = 0; double bestSc = double.NegativeInfinity;
                for (int t = 0; t < 4; t++)
                {
                    var b = bases[t];
                    double sumTot = b.totals[0] + b.totals[1] + b.totals[2] + b.totals[3] + b.totals[4];
                    double sc = (b.alive ? 1e12 : 0.0) + b.hp * 2.0 + b.shield + b.share * 2e7 + b.breaks * 1e6 + b.bonus * 5e5 + sumTot * 0.01;
                    if (sc > bestSc) { bestSc = sc; best = t; }
                }
                SetWinner(best);
            }
            for (int t = 0; t < 4; t++) if (bases[t].hp < 0.0) bases[t].hp = 0.0;
        }

        void SetWinner(int w)
        {
            winner = w; winnerAt = time; _postWin = GhostGrace;
            // The time-limit tiebreak must leave the same single-survivor state as a knockout.
            foreach (var b in bases)
            {
                if (b.team == w) { b.alive = true; b.deathTime = 0; continue; }
                if (!b.alive) continue;
                b.alive = false; b.deathTime = time; b.hp = b.shield = 0;
                Killed?.Invoke(b.team);
            }
            if (bases[w].hp < 1.0) bases[w].hp = 1.0;
            SpawnWave(w, bases[w].p, 0.04f, 1.45f, 2.8f, 0.0);
            AddFlash(w, bases[w].p, 0.22f, 0.65f); EmitInk(w, bases[w].p, Vector2.zero, 0.11f, 1f);
        }

        void TriggerBonus()
        {
            float sum = 0f;
            for (int t = 0; t < 4; t++) if (bases[t].alive) sum += 0.04f + bases[t].share;
            if (sum <= 0f) return;
            float r = Randf() * sum, acc = 0f; int chosen = -1;
            for (int t = 0; t < 4; t++)
            {
                if (!bases[t].alive) continue;
                chosen = t;
                if (r <= (acc += 0.04f + bases[t].share)) break;
            }
            bases[chosen].bonus++; bases[chosen].ammo += 35000.0;
            AddFlash(chosen, bases[chosen].p, 0.10f, 0.35f);
            Bonus?.Invoke(chosen);
        }

        void StepGrid()
        {
            for (int t = 0; t < 4; t++) if (bases[t].alive) PaintGrid(t, bases[t].p, 0.075f, 0.22f);
            float[] g0 = _g0, g1 = _g1, g2 = _g2, g3 = _g3, n0 = _n0, n1 = _n1, n2 = _n2, n3 = _n3;
            float s0 = 0f, s1 = 0f, s2 = 0f, s3 = 0f;
            for (int y = 1; y < G - 1; y++)
            {
                int row = y * G, rm = row - G, rp = row + G;
                for (int x = 1; x < G - 1; x++)
                {
                    int i = row + x;
                    float a0 = g0[i], a1 = g1[i], a2 = g2[i], a3 = g3[i], sum = a0 + a1 + a2 + a3;
                    float e0 = sum - a0, e1 = sum - a1, e2 = sum - a2, e3 = sum - a3;
                    float o0 = Clamp01(a0 + 0.22f * ((g0[i - 1] + g0[i + 1] + g0[rm + x] + g0[rp + x]) * 0.25f - a0) - a0 * (0.004f + 0.26f * e0) + (a0 > e0 * 1.15f ? 0.035f * a0 * (1f - a0) : 0f));
                    float o1 = Clamp01(a1 + 0.22f * ((g1[i - 1] + g1[i + 1] + g1[rm + x] + g1[rp + x]) * 0.25f - a1) - a1 * (0.004f + 0.26f * e1) + (a1 > e1 * 1.15f ? 0.035f * a1 * (1f - a1) : 0f));
                    float o2 = Clamp01(a2 + 0.22f * ((g2[i - 1] + g2[i + 1] + g2[rm + x] + g2[rp + x]) * 0.25f - a2) - a2 * (0.004f + 0.26f * e2) + (a2 > e2 * 1.15f ? 0.035f * a2 * (1f - a2) : 0f));
                    float o3 = Clamp01(a3 + 0.22f * ((g3[i - 1] + g3[i + 1] + g3[rm + x] + g3[rp + x]) * 0.25f - a3) - a3 * (0.004f + 0.26f * e3) + (a3 > e3 * 1.15f ? 0.035f * a3 * (1f - a3) : 0f));
                    n0[i] = o0; n1[i] = o1; n2[i] = o2; n3[i] = o3;
                    s0 += o0; s1 += o1; s2 += o2; s3 += o3;
                }
                n0[row] = n0[row + 1]; n0[row + G - 1] = n0[row + G - 2]; n1[row] = n1[row + 1]; n1[row + G - 1] = n1[row + G - 2];
                n2[row] = n2[row + 1]; n2[row + G - 1] = n2[row + G - 2]; n3[row] = n3[row + 1]; n3[row + G - 1] = n3[row + G - 2];
            }
            int bot = (G - 1) * G, b2 = bot - G;
            for (int x = 0; x < G; x++)
            {
                n0[x] = n0[G + x]; n0[bot + x] = n0[b2 + x]; n1[x] = n1[G + x]; n1[bot + x] = n1[b2 + x];
                n2[x] = n2[G + x]; n2[bot + x] = n2[b2 + x]; n3[x] = n3[G + x]; n3[bot + x] = n3[b2 + x];
            }
            _g0 = n0; _n0 = g0; _g1 = n1; _n1 = g1; _g2 = n2; _n2 = g2; _g3 = n3; _n3 = g3;
            float tot = s0 + s1 + s2 + s3;
            if (tot > 1e-4f) { float inv = 1f / tot; bases[0].share = s0 * inv; bases[1].share = s1 * inv; bases[2].share = s2 * inv; bases[3].share = s3 * inv; }
        }

        void PaintGrid(int team, Vector2 p, float r, float strength)
        {
            float cx = p.x * G, cy = p.y * G, cr = r * G, cr2 = cr * cr, inv = 1f / Math.Max(cr2, 1f);
            int x0 = Math.Max(0, (int)(cx - cr)), x1 = Math.Min(G - 1, (int)(cx + cr)), y0 = Math.Max(0, (int)(cy - cr)), y1 = Math.Min(G - 1, (int)(cy + cr));
            float[] own = team == 0 ? _g0 : team == 1 ? _g1 : team == 2 ? _g2 : _g3;
            for (int y = y0; y <= y1; y++)
            {
                float dy = y + 0.5f - cy, dy2 = dy * dy; int row = y * G;
                for (int x = x0; x <= x1; x++)
                {
                    float dx = x + 0.5f - cx, d2 = dx * dx + dy2;
                    if (d2 >= cr2) continue;
                    int idx = row + x; float w = (1f - d2 * inv) * strength, sub = w * 0.6f;
                    own[idx] = Clamp01(own[idx] + w);
                    if (team != 0) _g0[idx] = Math.Max(0f, _g0[idx] - sub);
                    if (team != 1) _g1[idx] = Math.Max(0f, _g1[idx] - sub);
                    if (team != 2) _g2[idx] = Math.Max(0f, _g2[idx] - sub);
                    if (team != 3) _g3[idx] = Math.Max(0f, _g3[idx] - sub);
                }
            }
        }

        float SampleEnemyDye(int team, Vector2 p)
        {
            int i = Math.Max(0, Math.Min(G - 1, (int)(p.y * G))) * G + Math.Max(0, Math.Min(G - 1, (int)(p.x * G)));
            float own = team == 0 ? _g0[i] : team == 1 ? _g1[i] : team == 2 ? _g2[i] : _g3[i];
            return Math.Min(1.5f, _g0[i] + _g1[i] + _g2[i] + _g3[i] - own);
        }

        void SpawnShot(int team, Skill skill, Vector2 p, Vector2 dir, float radius, float speed, float maxAge, double energy)
        {
            if (shots.Count >= MaxShots)
            {
                int ev = 0; double low = double.MaxValue;
                for (int i = 0; i < shots.Count; i++) { double k = shots[i].skill == Skill.Gun ? shots[i].energy * 0.001 : shots[i].energy; if (k < low) { low = k; ev = i; } }
                SwapPop(shots, _shotPool, ev);
            }
            var s = _shotPool.Count > 0 ? _shotPool.Pop() : new Shot();
            s.team = team; s.skill = skill; s.p = p; s.dir = dir; s.radius = radius; s.speed = speed;
            s.age = 0f; s.maxAge = maxAge; s.energy = energy; s.bounces = 0; s.hitMask = 0; s.paintCd = 0.05f; s.inkCd = 0.05f;
            shots.Add(s);
        }

        void SpawnWave(int team, Vector2 p, float sr, float er, float dur, double energy)
        {
            if (waves.Count >= MaxWaves) { int ev = 0; for (int i = 1; i < waves.Count; i++) if (waves[i].life < waves[ev].life) ev = i; SwapPop(waves, _wavePool, ev); }
            var w = _wavePool.Count > 0 ? _wavePool.Pop() : new Wave();
            w.team = team; w.p = p; w.startR = sr; w.endR = er; w.radius = sr; w.dur = dur; w.life = 1f; w.energy = energy; w.hitMask = 0;
            waves.Add(w);
        }

        void AddFlash(int team, Vector2 p, float radius, float dur)
        {
            if (flashes.Count >= MaxFlashes) { int ev = 0; for (int i = 1; i < flashes.Count; i++) if (flashes[i].life < flashes[ev].life) ev = i; SwapPop(flashes, _flashPool, ev); }
            var f = _flashPool.Count > 0 ? _flashPool.Pop() : new Flash();
            f.team = team; f.p = p; f.radius = radius; f.dur = dur; f.life = 1f;
            flashes.Add(f);
        }

        void EmitInk(int team, Vector2 pos, Vector2 vel, float radius, float power) { if (Ink != null && _inkCount < MaxInk) { _inkCount++; Ink(team, pos, vel, radius, power); } }
        int PickEnemy(int team) { int c = 0, pick = -1; for (int t = 0; t < 4; t++) if (t != team && bases[t].alive && _rng.Next(++c) == 0) pick = t; return pick; }
        static void SwapPop<T>(List<T> list, Stack<T> pool, int i) { int last = list.Count - 1; pool.Push(list[i]); list[i] = list[last]; list.RemoveAt(last); }

        static bool BounceWalls(Shot s)
        {
            float r = s.radius; bool hit = false;
            if (s.p.x < r) { s.p.x = r; if (s.dir.x < 0f) s.dir.x = -s.dir.x; hit = true; }
            else if (s.p.x > 1f - r) { s.p.x = 1f - r; if (s.dir.x > 0f) s.dir.x = -s.dir.x; hit = true; }
            if (s.p.y < r) { s.p.y = r; if (s.dir.y < 0f) s.dir.y = -s.dir.y; hit = true; }
            else if (s.p.y > 1f - r) { s.p.y = 1f - r; if (s.dir.y > 0f) s.dir.y = -s.dir.y; hit = true; }
            return hit;
        }

        static bool SegHit(Vector2 a, Vector2 b, Vector2 c, float r)
        {
            Vector2 ab = b - a; float l2 = ab.x * ab.x + ab.y * ab.y;
            float t = l2 > 1e-10f ? Clamp01(((c.x - a.x) * ab.x + (c.y - a.y) * ab.y) / l2) : 0f;
            float dx = a.x + ab.x * t - c.x, dy = a.y + ab.y * t - c.y;
            return dx * dx + dy * dy <= r * r;
        }

        float Randf() => (float)_rng.NextDouble();
        static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
        static Vector2 ClampUv(Vector2 p, float m) => new Vector2(Mathf.Clamp(p.x, m, 1f - m), Mathf.Clamp(p.y, m, 1f - m));
        static Vector2 Norm(Vector2 v, Vector2 fb) => v.sqrMagnitude > 1e-8f ? v.normalized : fb;
        static Vector2 Rot(Vector2 v, float a) { float c = Mathf.Cos(a), s = Mathf.Sin(a); return new Vector2(v.x * c - v.y * s, v.x * s + v.y * c); }
        static float LogMag(double amount) => Clamp01((float)((Math.Log10(Math.Max(amount, 100.0)) - 2.0) * 0.2));
    }
}
