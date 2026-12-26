using System;
using UnityEngine;

namespace Tide
{
    public sealed partial class PinTable
    {
        // Returning, queued and temporarily suspended marbles still occupy
        // their own slot. Only the moving set participates in pair collisions.
        private const int MaxPerTeam = 128, MaxMoving = 64;
        private readonly LabRules _lab;
        private System.Random _labRng;
        private bool _customBelt;
        private float _beltDistance;
        private Conditions[] _conditions;
        private int[] _population;
        private float[] _launchCooldown;
        internal Func<int, double> GrowthFactor;
        internal bool InLab => _lab != null;
        internal bool WindVisible { get; private set; } = true;

        // This record travels with one marble through the pipe and the queue.
        // Independent physics remembers only ordinary x2 / x4 / x8 entries.
        private struct GrowthTrack
        {
            public double mass;
            public int chain;
            public double Mass => mass > 0 ? mass : BaseValue;
        }

        private struct Conditions
        {
            public double liftMass, pulseSeconds;
            public float shift;
        }

        private int PrepareLab(int seed)
        {
            _labRng = new System.Random(seed ^ 0x672dc9);
            _conditions = new Conditions[TeamCount];
            _population = new int[TeamCount];
            _launchCooldown = new float[TeamCount];
            int rounds = 0;
            for (int t = 0; t < TeamCount; ++t)
            {
                LabTeam team = _lab.teams[t];
                if (team.alliance < 0)
                {
                    _launchState[t] = LaunchState.Eliminated;
                    continue;
                }
                rounds = Math.Max(rounds, team.balls);
            }
            int[] order = { _lab.belt0, _lab.belt1, _lab.belt2, _lab.belt3, _lab.belt4, _lab.belt5 };
            for (int i = 0; i < _belt.Length; ++i)
            {
                Skill skill = (Skill)Mathf.Clamp(order[i], 0, BeltSkills.Length - 1);
                _customBelt |= skill != _belt[i];
                _belt[i] = skill;
            }
            return Math.Min(rounds, MaxPerTeam);
        }

        // The nozzle keeps its original cadence when all four intervals
        // agree. A slower participant can delay only its own queued marbles.
        private int ReadyLaunch(float dt)
        {
            for (int t = 0; t < TeamCount; ++t)
                if (_launchCooldown[t] > 0f) _launchCooldown[t] -= dt;
            if (balls.Count >= MaxMoving || _launchTimer > 0f) return -1;
            for (int i = 0; i < _queue.Count; ++i)
                if (_launchCooldown[_queue[i].team] <= 0f) return i;
            return -1;
        }

        private void StartLaunchCooldown(int team)
        {
            float interval = _lab.teams[team].interval;
            _launchCooldown[team] = interval;
            for (int t = 0; t < TeamCount; ++t)
                if (!IsDead(t) && _population[t] > 0)
                    interval = Mathf.Min(interval, _lab.teams[t].interval);
            _launchTimer = interval;
        }

        private void StepLab(float dt)
        {
            // Distance travelled triggers shuffles. A negative speed starting
            // at offset zero must not immediately count as one complete lap.
            float travel = _lab.beltSpeed * BeltSpeed * dt;
            _beltDistance += Mathf.Abs(travel);
            if (_beltDistance >= BeltPeriod)
            {
                _beltDistance %= BeltPeriod;
                if (_lab.shuffle)
                {
                    if (_customBelt) ShuffleCustomBelt();
                    else ShuffleBelt();
                }
            }
            // Direction can change mid-lap in chaos mode. Move from the last
            // visible position rather than reflecting it across the centre.
            offset = (offset + travel) % BeltPeriod;
            if (offset < 0) offset += BeltPeriod;
            if (offset >= BeltPeriod) offset = 0;

            WindVisible = false;
            float progress = 0f;
            for (int t = 0; t < TeamCount; ++t)
            {
                if (IsDead(t)) continue;
                LabTeam team = _lab.teams[t];
                ref Conditions c = ref _conditions[t];
                double age = Math.Min(_elapsed + team.phase * 60 * TideGame.BasePace, GrowthDuration);
                c.shift = GrowthDoublings * Mathf.SmoothStep(0f, 1f, (float)age / GrowthDuration);
                double warmup = WarmupDoublings * Math.Exp(-age / WindWarmup);
                c.liftMass = Math.Pow(2.0, LiftExponent + c.shift - warmup);
                if (team.wind != 0)
                {
                    WindVisible = true;
                    progress = Mathf.Max(progress, (float)((WarmupDoublings - warmup + c.shift) /
                        (WarmupDoublings + GrowthDoublings)));
                }
                if (team.autoSeconds > 0)
                {
                    // Carry fractional periods across frames. Even a very
                    // short interval takes just one pass over the marbles.
                    c.pulseSeconds += (double)dt / TideGame.BasePace;
                    if (c.pulseSeconds < team.autoSeconds) continue;
                    double count = Math.Floor(c.pulseSeconds / team.autoSeconds);
                    c.pulseSeconds %= team.autoSeconds;
                    if (team.autoFactor != 1) ApplyPulse(t, team.autoFactor, count);
                }
            }
            WindProgress = progress;
        }

        private void ApplyPulse(int team, double factor, double count)
        {
            double scale = count == 1 ? factor : Math.Pow(factor, count);
            double Grow(double value)
            {
                if (value <= 0 || factor == 0) return 0;
                // The power alone may overflow/underflow even when its
                // product with a very small/large ball is representable.
                if (double.IsInfinity(scale) || scale == 0)
                    return LabRules.Cap(Math.Exp(Math.Log(value) + count * Math.Log(factor)));
                return LabRules.Cap(value * scale);
            }
            foreach (var m in balls)
                if (m.team == team) m.value = Grow(m.value);
            foreach (var pipe in pipes)
                if (pipe.team == team) pipe.value = Grow(pipe.value);
            for (int i = 0; i < _queue.Count; i++)
            {
                var q = _queue[i];
                if (q.team != team) continue;
                q.value = Grow(q.value);
                _queue[i] = q;
            }
        }

        private double FreshValue(int team) => _lab == null ? BaseValue : LabRules.Cap(_lab.teams[team].start);
        private float Bounce(int team) => _lab == null ? 1f : _lab.teams[team].bounce;

        private void AddFresh(int team)
        {
            if (_lab != null) ++_population[team];
            EnqueueLaunch(team, FreshValue(team));
        }

        private float LabRadius(int team, double value, GrowthTrack track)
        {
            var r = _lab.teams[team];
            double mass = r.independent ? track.Mass : Math.Max(1, value);
            float radius = r.fixedSize ? MinRadius :
                RadiusAt((float)Math.Log(mass / BaseValue, 2.0) - _conditions[team].shift);
            // Keep the inner chute passable regardless of the numeric reward.
            return Mathf.Clamp(radius * r.size, 2f, MaxRadius);
        }

        private void RefreshLabMarble(Marble m, ref BallMeta meta)
        {
            var r = _lab.teams[m.team];
            m.radius = LabRadius(m.team, m.value, meta.track);
            double mass = r.independent ? meta.track.Mass : m.value;
            meta.lift = r.wind * LiftFactor(mass, _conditions[m.team].liftMass);
        }

        private bool CanAdd(int team)
        {
            if (_population[team] >= MaxPerTeam) return false;
            int total = 0;
            foreach (int n in _population) total += n;
            return total < TeamCount * MaxPerTeam;
        }

        private static double SlotFactor(LabTeam team, int slot) =>
            slot == 2 ? team.inner : slot == 4 ? team.middle : team.outer;

        internal double ShownFactor(int team, int slot) =>
            _lab.teams[team].alliance < 0 ? -1 : SlotFactor(_lab.teams[team], slot);

        private double CaptureLab(Marble m, int slot, ref GrowthTrack track)
        {
            var r = _lab.teams[m.team];
            double value = LabRules.Cap(m.value * SlotFactor(r, slot));
            if (GrowthFactor != null) value = LabRules.Cap(value * GrowthFactor(m.team));
            if (r.crit > 0 && _labRng.NextDouble() < r.crit) value = LabRules.Cap(value * r.critFactor);
            if (track.chain > 0 && r.combo != 1)
                value = LabRules.Cap(value * LabRules.Cap(Math.Pow(r.combo, track.chain)));
            ++track.chain;
            track.mass = LabRules.Cap(track.Mass * slot);
            if (r.split > 0 && _labRng.NextDouble() < r.split && CanAdd(m.team))
            {
                ++_population[m.team];
                EnqueueLaunch(m.team, value, track);
            }
            return value;
        }

        private void MergeLab(int i, int j)
        {
            var a = balls[i];
            var b = balls[j];
            a.value = LabRules.Cap(_lab.teams[a.team].merge == 1 ? a.value + b.value : a.value * b.value);
            a.v = (a.v + b.v) * .5f;
            var meta = _ballMeta[i];
            var absorbed = _ballMeta[j].track;
            meta.track.mass = Math.Max(meta.track.Mass, absorbed.Mass);
            meta.track.chain = Math.Max(meta.track.chain, absorbed.chain);
            RefreshLabMarble(a, ref meta);
            _ballMeta[i] = meta;
            --_population[a.team];
            balls.RemoveAt(j);
            _ballMeta.RemoveAt(j);
            _pendingImpacts.Add(new PendingImpact { team = a.team, point = a.p, kind = 2 });
        }

        // Transfer only unredeemed marbles. A skill in flight already has
        // a replacement, and still belongs to the original turret.
        internal void Transfer(int from, int to)
        {
            if (_lab == null || from == to || IsDead(from) || IsDead(to)) return;
            _population[to] += _population[from];
            _population[from] = 0;
            foreach (var m in balls) if (m.team == from) m.team = to;
            foreach (var p in pipes) if (p.team == from) p.team = to;
            for (int i = 0; i < _queue.Count; ++i)
            {
                var q = _queue[i];
                if (q.team != from) continue;
                q.team = to;
                _queue[i] = q;
            }
        }

        private void ShuffleCustomBelt()
        {
            // Keep the custom composition. No search for derangements here,
            // since a belt with four or more identical tiles has none.
            for (int i = _belt.Length - 1; i > 0; --i)
            {
                int j = _beltRng.Next(i + 1);
                (_belt[i], _belt[j]) = (_belt[j], _belt[i]);
            }
            _lastBeltShuffle = _elapsed;
        }

        internal bool Highlights(Skill skill)
        {
            if (!_customBelt) return skill == DoubledSkill;
            int n = 0;
            foreach (var s in _belt) if (s == skill) ++n;
            return n > 1;
        }

        private static float Weight(LabTeam r, Skill s) => s switch
        {
            Skill.Storm => r.stormWeight, Skill.Gun => r.gunWeight,
            Skill.Shield => r.shieldWeight, Skill.Orb => r.orbWeight,
            _ => r.snipeWeight
        };

        internal static Skill PickLabSkill(LabTeam r, System.Random rng, Skill landed = (Skill)(-1))
        {
            double total = 0;
            float first = 0;
            bool weighted = false;
            foreach (var s in BeltSkills)
            {
                float w = Weight(r, s);
                if (w <= 0) continue;
                if (first == 0) first = w;
                if (w != first) weighted = true;
                total += w;
            }
            if (total <= 0) return (Skill)(-1);
            if (!weighted && (int)landed >= 0 && Weight(r, landed) > 0) return landed;
            double pick = rng.NextDouble() * total;
            foreach (var skill in BeltSkills)
            {
                pick -= Weight(r, skill);
                if (pick < 0) return skill;
            }
            return (Skill)(-1);
        }

        private double FlightDelay(int team)
        {
            if (_lab == null) return 2.0 + 2.0 * _delayRng.NextDouble();
            LabTeam r = _lab.teams[team];
            return r.delayMin + (r.delayMax - r.delayMin) * _delayRng.NextDouble();
        }

        private void RedeemLab(SkillFlight ev)
        {
            LabTeam r = _lab.teams[ev.team];
            for (int i = 0; i < r.repeats && !IsDead(ev.team); ++i)
            {
                if (!r.allSkills)
                    Redeem?.Invoke(ev.team, ev.skill, ev.amount, ev.point, false);
                else
                    foreach (var skill in BeltSkills)
                    {
                        if (IsDead(ev.team)) return;
                        if (Weight(r, skill) > 0)
                            Redeem?.Invoke(ev.team, skill, ev.amount, ev.point, false);
                    }
            }
        }
    }
}
