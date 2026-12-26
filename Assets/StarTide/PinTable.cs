using System;
using System.Collections.Generic;
using UnityEngine;

namespace Tide
{
    public enum Skill
    {
        Storm,
        Gun,
        Shield,
        Orb,
        Snipe
    }

    public sealed class Marble
    {
        public int team;
        public double value;
        public Vector2 p, v, old;
        public float radius;
        // The ×4 opening excludes both solid divider rails.
        internal bool IsHeavy => !PinTable.Slots[1].Fits(radius);
    }

    public sealed class PipeLight
    {
        public int team, slot;
        public float progress;
        public double value;
    }

    public sealed partial class PinTable
    {
        private const int TeamCount = 4;
        private const int InitialBallsPerTeam = 3;
        private const int SlotCount = 6;

        private const float LeftWall = 21f;
        private const float RightWall = 351f;
        private const float TopWall = 25f;
        private const float BottomFloor = 423f;
        internal const float CenterX = 186f;

        private const float BeltOrigin = 20.5f;
        private const float BeltSpacing = 55f;
        private const float BeltPeriod = 330f;
        private const float BeltSpeed = 8.2f;

        private const float PinRadius = 5f;
        private const float DividerRadius = 2.5f;
        private const float GrowthGravity = 250f * 1.25f;
        private const float HeavyGravity = GrowthGravity * 1.25f;
        private const float JetLiftScale = .9f;
        private const float HeavyLiftScale = .85f;
        private const float BounceScale = .5f;
        private const float ObstacleBounceScale = .8f;
        private const float UpwardBounceScale = .65f;
        private const float MaxSpeed = 460f;

        // Keep the clearances in proportion to large marbles. The space saved
        // on both banks opens the central chute to four full-size marbles.
        internal const float OuterWidth = 25.5f, MiddleWidth = 31.5f, InnerWidth = 34.5f;
        private const float ChuteEdge = LeftWall + OuterWidth + MiddleWidth + InnerWidth;
        internal const float CushionHalfWidth = CenterX - ChuteEdge - DividerRadius;
        internal const float CushionTop = 202f;
        internal const float CushionBottom = 277f;

        private const float LauncherX = 186f;
        private const float LauncherY = 36f;
        private const float LauncherMaxAngle = 65f;
        private const float LauncherOmega = 2.15f;
        private const float LaunchSpeed = 205f, LaunchVariation = 8f;
        private const float InitialLaunchInterval = 0.15f;
        private const float SteadyLaunchInterval = 0.10f;

        private const double BaseValue = 16.0;
        // At 1x, 735 simulation seconds = 24:30. Only the table conditions
        // level off. Every successful trip still awards the full multiplier.
        private const float GrowthDuration = 735f;
        private const float GrowthDoublings = 10.5f;
        private const double LiftExponent = 21.5, WarmupDoublings = 15, WindWarmup = 60;
        private const float RadiusScale = .72f, MarbleScale = .8f, MinRadius = 3.55f;
        // Even exceptionally large marbles can just squeeze into a straight ×2.
        private const float MaxRadius = InnerWidth * .5f - DividerRadius - .05f;

        private const float FlashDuration = 0.2f;
        private const float MaxStepDt = 0.05f;

        private struct BallMeta
        {
            public GrowthTrack track;
            public float stuckTime;
            public float anchorTimer;
            public Vector2 anchorPos;
            public float valueSteps;
            public float lift;
            public float impactCooldown;
        }

        private struct PipeMeta
        {
            public float duration;
            public GrowthTrack track;
        }

        private struct QueuedLaunch
        {
            public int team;
            public double value;
            public GrowthTrack track;
        }

        private enum LaunchState { Active, Reviving, Revived, Eliminated }

        internal struct SkillFlight
        {
            public int team;
            public Skill skill;
            public double amount;
            public Vector2 point;
            public double start, due;
        }

        private struct PendingImpact
        {
            public int team;
            public Vector2 point;
            public int kind;
        }

        private struct Capsule
        {
            public Vector2 a;
            public Vector2 b;
            public float r;
            public bool isDividerTop;
            public float wallSide; // Only the two ×8 dividers face a flat wall.
        }

        // Clearance excludes the solid rails. The outer bank has one flat wall.
        internal readonly struct SlotDef
        {
            internal readonly float left, right, pipeDuration;
            internal readonly Vector2 mouth, tip, foot, outerFoot;
            internal readonly int multiplier;
            internal float Clearance => right - left - (multiplier == 8 ? 1 : 2) * DividerRadius;
            internal bool Fits(float radius) => 2f * radius <= Clearance;

            internal SlotDef(float x, float width, float topY, float bottomY,
                float outerY, float mouthY, int factor, float duration, bool mirror)
            {
                float outer = mirror ? RightWall - (x - LeftWall) : x;
                float inner = outer + (mirror ? -width : width);
                left = Mathf.Min(outer, inner);
                right = Mathf.Max(outer, inner);
                tip = new Vector2(inner, topY);
                foot = new Vector2(inner, bottomY);
                outerFoot = new Vector2(outer, outerY);
                mouth = new Vector2((left + right) * .5f, mouthY);
                multiplier = factor;
                pipeDuration = duration;
            }
        }

        // Rendering, physics and return paths all use the same geometry.
        internal static readonly SlotDef[] Slots = BuildSlots();
        private static readonly Capsule[] _capsules = BuildCapsules();

        private static SlotDef[] BuildSlots()
        {
            const float outer = OuterWidth, middle = MiddleWidth;
            const float x4 = LeftWall + outer, x2 = x4 + middle;
            var slots = new SlotDef[SlotCount];
            for (int side = 0; side < 2; side++)
            {
                bool mirror = side == 1;
                slots[mirror ? 5 : 0] = new SlotDef(LeftWall, outer, 225, 287, 281, 255, 8, .78f, mirror);
                slots[mirror ? 4 : 1] = new SlotDef(x4, middle, 234, 293, 287, 264, 4, .67f, mirror);
                slots[mirror ? 3 : 2] = new SlotDef(x2, InnerWidth, 243, 293, 293, 271, 2, .56f, mirror);
            }
            return slots;
        }

        private static Capsule[] BuildCapsules()
        {
            var rails = new List<Capsule>(2 * SlotCount);
            foreach (var slot in Slots)
                rails.Add(new Capsule {
                    a = slot.tip, b = slot.foot, r = DividerRadius, isDividerTop = true,
                    wallSide = slot.multiplier == 8 ? Mathf.Sign(slot.tip.x - CenterX) : 0f
                });
            foreach (var slot in Slots)
                rails.Add(new Capsule { a = slot.outerFoot, b = slot.foot, r = DividerRadius });
            return rails.ToArray();
        }

        public readonly List<Marble> balls;
        public readonly List<PipeLight> pipes;
        public readonly Vector2[] pins;
        public float[] flash;
        private static readonly Skill[] BeltSkills = (Skill[])Enum.GetValues(typeof(Skill));
        private readonly Skill[] _nextBelt = new Skill[BeltSkills.Length + 1];
        private readonly Skill[] _belt =
        {
            Skill.Storm,
            Skill.Gun,
            Skill.Storm,
            Skill.Orb,
            Skill.Snipe,
            Skill.Shield
        };
        internal IReadOnlyList<Skill> Belt => _belt;
        internal Skill DoubledSkill { get; private set; } = Skill.Storm;
        private double _lastBeltShuffle = double.NegativeInfinity;
        internal float BeltShuffleAge => (float)((_elapsed - _lastBeltShuffle) / TideGame.BasePace);

        public float offset;
        public float angle;
        // A deathrattle bypasses the skill belt and has no floor impact point.
        public Action<int, Skill, double, Vector2, bool> Redeem;
        public Action<int, Vector2, int> Impact;
        internal Action<SkillFlight> Landed;
        internal IReadOnlyList<SkillFlight> Flights => _flights;
        internal float Progress(SkillFlight flight) =>
            flight.due <= flight.start ? 1f : (float)((_elapsed - flight.start) / (flight.due - flight.start));

        private readonly System.Random _rng;
        private readonly System.Random _delayRng;
        private readonly System.Random _beltRng;
        private readonly LaunchState[] _launchState = new LaunchState[TeamCount];
        private readonly int[] _relaunchCount = new int[TeamCount];
        private readonly List<BallMeta> _ballMeta;
        private readonly List<PipeMeta> _pipeMeta;
        private readonly List<QueuedLaunch> _queue;
        private readonly List<SkillFlight> _flights = new(16);
        private readonly List<SkillFlight> _landings = new(4);
        private readonly List<PendingImpact> _pendingImpacts;

        private double _elapsed;
        private float _sizeShift;
        private double _liftMass;
        internal float WindProgress { get; private set; }
        private float _launcherPhase;
        private float _launchTimer;
        private int _initialPending;

        public PinTable(int seed) : this(seed, null) { }

        internal PinTable(int seed, LabRules lab)
        {
            _lab = lab;
            _rng = new System.Random(seed);
            _delayRng = new System.Random(seed ^ 0x1f37cb);
            _beltRng = new System.Random(seed ^ 0x5b17a3);

            pins = new[]
            {
                // Fan out from the launcher without pinching off a side lane.
                new Vector2(126f, 88f),
                new Vector2(246f, 88f),
                new Vector2(90f, 123f),
                new Vector2(186f, 123f),
                new Vector2(282f, 123f),
                new Vector2(66f, 159f),
                new Vector2(136f, 159f),
                new Vector2(236f, 159f),
                new Vector2(306f, 159f),
                new Vector2(186f, 194f),
                new Vector2(186f, 342f),
                new Vector2(139f, 374f),
                new Vector2(234f, 374f),
                new Vector2(91f, 405f),
                new Vector2(282f, 405f)
            };

            flash = new float[pins.Length];

            balls = new List<Marble>(64);
            pipes = new List<PipeLight>(64);
            _ballMeta = new List<BallMeta>(64);
            _pipeMeta = new List<PipeMeta>(64);
            _queue = new List<QueuedLaunch>(64);
            _pendingImpacts = new List<PendingImpact>(64);

            offset = 0f;
            _launcherPhase = (float)(_rng.NextDouble() * Math.PI * 2.0);
            angle = LauncherMaxAngle * Mathf.Sin(_launcherPhase);
            _launchTimer = 0f;

            // Interleave the factions, including unequal experimental rosters.
            int rounds = lab == null ? InitialBallsPerTeam : PrepareLab(seed);
            for (int i = 0; i < rounds; i++)
            {
                for (int team = 0; team < TeamCount; team++)
                {
                    if (lab == null || (!IsDead(team) && i < lab.teams[team].balls)) AddFresh(team);
                }
            }

            _initialPending = _queue.Count;
        }

        public void Step(float dt)
        {
            if (dt <= 0f || float.IsNaN(dt) || float.IsInfinity(dt))
            {
                return;
            }

            if (dt > MaxStepDt)
            {
                dt = MaxStepDt;
            }

            _elapsed += dt;
            // Smoothly move the size and lift curves through the same number
            // of doublings. A weak opening jet lets the first skills fire early.
            double elapsed = Math.Min(_elapsed, GrowthDuration);
            float phase = Mathf.SmoothStep(0f, 1f, (float)elapsed / GrowthDuration);
            _sizeShift = GrowthDoublings * phase;
            double warmup = WarmupDoublings * Math.Exp(-elapsed / WindWarmup);
            _liftMass = Math.Pow(2.0, LiftExponent + _sizeShift - warmup);
            WindProgress = (float)((WarmupDoublings - warmup + _sizeShift) / (WarmupDoublings + GrowthDoublings));
            _landings.Clear();
            _pendingImpacts.Clear();

            // Belt scroll wrapped to [0, 330).
            if (_lab == null)
            {
                offset += BeltSpeed * dt;
                while (offset >= BeltPeriod)
                {
                    offset -= BeltPeriod;
                    ShuffleBelt();
                }
                while (offset < 0f) offset += BeltPeriod;
                if (offset >= BeltPeriod) offset = 0f;
            }
            else StepLab(dt);

            // Oscillating launcher angle (degrees clockwise from straight down).
            _launcherPhase += LauncherOmega * dt;
            if (_launcherPhase > 628.3185f)
            {
                _launcherPhase -= 628.3185f;
            }
            angle = LauncherMaxAngle * Mathf.Sin(_launcherPhase);

            // Pin flash decay.
            for (int i = 0; i < flash.Length; i++)
            {
                float f = flash[i];
                if (f > 0f)
                {
                    f -= dt;
                    if (f < 0f) f = 0f;
                    else if (f > FlashDuration) f = FlashDuration;
                    flash[i] = f;
                }
            }

            // Advance return pipes.
            for (int i = pipes.Count - 1; i >= 0; i--)
            {
                PipeLight pipe = pipes[i];
                if (IsDead(pipe.team))
                {
                    pipes.RemoveAt(i);
                    _pipeMeta.RemoveAt(i);
                    continue;
                }

                float duration = _pipeMeta[i].duration;
                pipe.progress += dt / duration;
                if (pipe.progress >= 1f)
                {
                    pipe.progress = 1f;
                    int team = pipe.team;
                    double value = pipe.value;
                    GrowthTrack track = _pipeMeta[i].track;
                    pipes.RemoveAt(i);
                    _pipeMeta.RemoveAt(i);
                    EnqueueLaunch(team, value, track);
                }
            }

            // Process queued launches.
            if (_launchTimer > 0f)
            {
                _launchTimer -= dt;
            }
            int ready = _lab == null ? (_queue.Count > 0 && _launchTimer <= 0f ? 0 : -1) : ReadyLaunch(dt);
            if (ready >= 0)
            {
                QueuedLaunch next = _queue[ready];
                _queue.RemoveAt(ready);
                if (!IsDead(next.team))
                {
                    SpawnMarble(next.team, next.value, next.track);
                    if (_lab != null)
                    {
                        if (ready < _initialPending) _initialPending--;
                        StartLaunchCooldown(next.team);
                    }
                    else if (_initialPending > 0)
                    {
                        _initialPending--;
                        _launchTimer = InitialLaunchInterval;
                    }
                    else
                    {
                        // Leave room at the nozzle for consecutive large returns.
                        float diameter = balls[balls.Count - 1].radius * 2f;
                        _launchTimer = Mathf.Max(SteadyLaunchInterval, diameter / (LaunchSpeed - LaunchVariation));
                    }
                }
            }

            // Refresh in-flight marbles as well as marbles returning through a pipe.
            for (int i = 0; i < balls.Count; ++i)
            {
                Marble m = balls[i];
                BallMeta meta = _ballMeta[i];
                if (_lab == null)
                {
                    m.radius = GrowthRadius(meta.valueSteps);
                    meta.lift = LiftFactor(m.value, _liftMass);
                }
                else RefreshLabMarble(m, ref meta);
                _ballMeta[i] = meta;
            }
            int subSteps = dt > (1f / 180f) ? Mathf.CeilToInt(dt * 240f) : 1;
            if (subSteps > 8) subSteps = 8;
            float subDt = dt / subSteps;

            for (int step = 0; step < subSteps; step++)
            {
                SimulateSubStep(subDt);
            }

            // Smooth prior trail point once per Step.
            float trailLerp = 1f - Mathf.Exp(-14f * dt);
            for (int i = 0; i < balls.Count; i++)
            {
                Marble m = balls[i];
                m.old.x += (m.p.x - m.old.x) * trailLerp;
                m.old.y += (m.p.y - m.old.y) * trailLerp;
            }

            // Dispatch callbacks after simulation lists are consistent so re-entrant Kill/Bonus are safe.
            Action<int, Vector2, int> impactHandler = Impact;
            if (impactHandler != null)
            {
                for (int i = 0; i < _pendingImpacts.Count; i++)
                {
                    PendingImpact ev = _pendingImpacts[i];
                    if (!IsDead(ev.team)) impactHandler(ev.team, ev.point, ev.kind);
                }
            }

            foreach (var landing in _landings)
            {
                if (!IsDead(landing.team)) Landed?.Invoke(landing);
            }

            // A later marble can arrive first. Remove before invoking callbacks
            // so an elimination during a cast cannot also collect that value.
            while (_flights.Count > 0)
            {
                int last = _flights.Count - 1;
                SkillFlight ev = _flights[last];
                if (ev.due > _elapsed) break;
                _flights.RemoveAt(last);
                if (_lab == null) Redeem?.Invoke(ev.team, ev.skill, ev.amount, ev.point, false);
                else RedeemLab(ev);
            }
        }

        // The battle owns the two-second clock. Hold only the number of
        // replacement marbles here, never their old values.
        public double SuspendForRevive(int team)
        {
            if (IsDead(team) || (_lab == null && _launchState[team] != LaunchState.Active)) return 0;
            _launchState[team] = LaunchState.Reviving;
            return ClearTeam(team, includeFlights: false, out _relaunchCount[team]);
        }

        public void ResumeAfterRevive(int team)
        {
            if (team < 0 || team >= TeamCount || _launchState[team] != LaunchState.Reviving) return;
            _launchState[team] = LaunchState.Revived;
            for (int i = 0; i < _relaunchCount[team]; ++i) EnqueueLaunch(team, FreshValue(team));
            _relaunchCount[team] = 0;
        }

        public void Kill(int team)
        {
            if (team < 0 || team >= TeamCount || _launchState[team] == LaunchState.Eliminated) return;
            _launchState[team] = LaunchState.Eliminated;
            _relaunchCount[team] = 0;
            if (_lab != null) _population[team] = 0;
            double total = ClearTeam(team, includeFlights: true, out _);
            if (total > 0) Redeem?.Invoke(team, Skill.Orb, total, Vector2.zero, true);
        }

        private double ClearTeam(int team, bool includeFlights, out int count)
        {
            double total = 0;
            count = 0;
            // A skill in flight has already left the growth area, and its
            // replacement is already on the table. Only deathrattles collect it.
            for (int i = _flights.Count - 1; i >= 0; i--)
            {
                if (_flights[i].team != team) continue;
                if (includeFlights) total += _flights[i].amount;
                _flights.RemoveAt(i);
            }

            for (int i = balls.Count - 1; i >= 0; i--)
            {
                if (balls[i].team == team)
                {
                    ++count;
                    total += balls[i].value;
                    balls.RemoveAt(i);
                    _ballMeta.RemoveAt(i);
                }
            }

            for (int i = pipes.Count - 1; i >= 0; i--)
            {
                if (pipes[i].team == team)
                {
                    ++count;
                    total += pipes[i].value;
                    pipes.RemoveAt(i);
                    _pipeMeta.RemoveAt(i);
                }
            }

            for (int i = _queue.Count - 1; i >= 0; i--)
            {
                if (_queue[i].team == team)
                {
                    ++count;
                    total += _queue[i].value;
                    if (i < _initialPending) --_initialPending;
                    _queue.RemoveAt(i);
                }
            }

            return _lab == null ? total : LabRules.Cap(total);
        }

        public bool Bonus(int team)
        {
            if (IsDead(team) || (_lab != null && !CanAdd(team))) return false;
            AddFresh(team);
            return true;
        }

        private void SimulateSubStep(float dt)
        {
            for (int i = balls.Count - 1; i >= 0; i--)
            {
                Marble m = balls[i];
                BallMeta meta = _ballMeta[i];
                if (meta.impactCooldown > 0f)
                {
                    meta.impactCooldown -= dt;
                }
                float gravity = _lab == null ? (m.IsHeavy ? HeavyGravity : GrowthGravity)
                    : _lab.teams[m.team].gravity * (m.IsHeavy ? 1.25f : 1f);
                m.v.y += gravity * dt;
                ApplyAirCushion(m, meta.lift, dt);

                // Clamp speed to prevent tunneling or runaway energy.
                float speedSq = m.v.sqrMagnitude;
                if (float.IsNaN(speedSq) || float.IsInfinity(speedSq))
                {
                    m.v = new Vector2(NextRange(-40f, 40f), 80f);
                }
                else if (speedSq > MaxSpeed * MaxSpeed)
                {
                    float inv = MaxSpeed / Mathf.Sqrt(speedSq);
                    m.v.x *= inv;
                    m.v.y *= inv;
                }

                // Integrate position.
                m.p.x += m.v.x * dt;
                m.p.y += m.v.y * dt;

                if (float.IsNaN(m.p.x) || float.IsNaN(m.p.y))
                {
                    m.p = new Vector2(CenterX, LauncherY + m.radius + 8f);
                    m.v = new Vector2(NextRange(-30f, 30f), 120f);
                }

                UpdateAntiStuck(m, ref meta, dt);
                ResolveWalls(m, ref meta);
                ResolvePins(m, ref meta);
                ResolveCapsules(m, ref meta);

                if (TryCaptureMultiplier(m, meta.track))
                {
                    balls.RemoveAt(i);
                    _ballMeta.RemoveAt(i);
                    continue;
                }

                // Check floor y=423 trigger.
                if (m.p.y + m.radius >= BottomFloor)
                {
                    Vector2 hitPoint = new Vector2(Mathf.Clamp(m.p.x, LeftWall, RightWall), BottomFloor);
                    Skill landed = SkillAt(hitPoint.x);

                    // Queue a fresh marble when one reaches the skill belt.
                    int team = m.team;
                    double amount = m.value;
                    balls.RemoveAt(i);
                    _ballMeta.RemoveAt(i);
                    double fresh = FreshValue(team);
                    if (_lab != null)
                    {
                        fresh = Math.Max(fresh, LabRules.Cap(amount * _lab.teams[team].inherit));
                        landed = PickLabSkill(_lab.teams[team], _labRng, landed);
                    }
                    EnqueueLaunch(team, fresh);
                    if ((int)landed < 0 || amount <= 0) continue;
                    // Lock the belt result now. The transfer follows the same
                    // match clock as the board, including pause, speed and seek.
                    var flight = new SkillFlight
                    {
                        team = team,
                        skill = landed,
                        amount = amount,
                        point = hitPoint,
                        start = _elapsed,
                        due = _elapsed + FlightDelay(team) * TideGame.BasePace
                    };
                    int insert = _flights.Count;
                    while (insert > 0 && _flights[insert - 1].due <= flight.due) --insert;
                    _flights.Insert(insert, flight);
                    if (Landed != null) _landings.Add(flight);
                    continue;
                }

                _ballMeta[i] = meta;
            }

            // Moving ball-ball elastic collisions.
            ResolveBallCollisions();
            ResolveBlockedSlots();
        }

        // Finite work over the chute: slow arrivals can turn around while a fast
        // marble of the same weight can carry its momentum through the airflow.
        private static float LiftFactor(double value, double liftMass) =>
            (float)(2.0 / (1.0 + value / liftMass));

        private void ApplyAirCushion(Marble m, float lift, float dt)
        {
            float x = (m.p.x - CenterX) / CushionHalfWidth;
            if (Mathf.Abs(x) >= 1 || m.p.y <= CushionTop || m.p.y >= CushionBottom) return;
            float depth = (m.p.y - CushionTop) / (CushionBottom - CushionTop);
            float impulse = (480f + 680f * depth) * lift * (1f - .22f*x*x) * dt;
            // Split the jet outward even at the centre. Keep an incoming
            // direction, using the seeded tie-break only for a vertical entry.
            float side = x != 0f ? x : m.v.x;
            if (side == 0f) side = _rng.Next(2) == 0 ? -1f : 1f;
            m.v.y -= impulse * JetLiftScale * (m.IsHeavy ? HeavyLiftScale : 1f);
            m.v.x += impulse * Mathf.Sign(side) * (.18f + .30f * Mathf.Abs(x));
        }

        private void UpdateAntiStuck(Marble m, ref BallMeta meta, float dt)
        {
            meta.anchorTimer += dt;
            if (meta.anchorTimer >= 0.45f)
            {
                float movedSq = (m.p - meta.anchorPos).sqrMagnitude;
                if (movedSq < 12f)
                {
                    meta.stuckTime += meta.anchorTimer;
                }
                else
                {
                    meta.stuckTime = 0f;
                }
                meta.anchorPos = m.p;
                meta.anchorTimer = 0f;
            }
            else if (m.v.sqrMagnitude < 324f)
            {
                meta.stuckTime += dt;
            }

            if (meta.stuckTime >= 0.55f)
            {
                meta.stuckTime = 0f;
                float kickSide = _rng.Next(2) == 0 ? -1f : 1f;
                if (m.p.x < LeftWall + m.radius + 14f) kickSide = 1f;
                else if (m.p.x > RightWall - m.radius - 14f) kickSide = -1f;

                m.v.x = kickSide * NextRange(90f, 145f);
                m.v.y = -NextRange(150f, 205f);
            }
        }

        private void ResolveWalls(Marble m, ref BallMeta meta)
        {
            float restitution = 0.75f * BounceScale * Bounce(m.team);
            float minX = LeftWall + m.radius;
            float maxX = RightWall - m.radius;
            float minY = TopWall + m.radius;

            if (m.p.x < minX)
            {
                m.p.x = minX;
                if (m.v.x < 0f)
                {
                    float impactSpeed = -m.v.x;
                    m.v.x = impactSpeed * restitution;
                    if (impactSpeed > 20f)
                    {
                        QueueImpact(m.team, new Vector2(LeftWall, m.p.y), 1, ref meta);
                    }
                }
            }
            else if (m.p.x > maxX)
            {
                m.p.x = maxX;
                if (m.v.x > 0f)
                {
                    float impactSpeed = m.v.x;
                    m.v.x = -impactSpeed * restitution;
                    if (impactSpeed > 20f)
                    {
                        QueueImpact(m.team, new Vector2(RightWall, m.p.y), 1, ref meta);
                    }
                }
            }

            if (m.p.y < minY)
            {
                m.p.y = minY;
                if (m.v.y < 0f)
                {
                    float impactSpeed = -m.v.y;
                    m.v.y = impactSpeed * restitution;
                    if (impactSpeed > 20f)
                    {
                        QueueImpact(m.team, new Vector2(m.p.x, TopWall), 1, ref meta);
                    }
                }
            }
        }

        // Tilt the rebound (including the tip nudge) without adding speed.
        // Leave motion along the surface alone.
        private static Vector2 ObstacleRebound(Vector2 bounce)
        {
            if (bounce.y < 0f)
            {
                float speedSq = bounce.sqrMagnitude;
                bounce.y *= UpwardBounceScale;
                bounce.x = Mathf.Sign(bounce.x) * Mathf.Sqrt(speedSq - bounce.y * bounce.y);
            }
            return bounce * ObstacleBounceScale;
        }

        private void ResolvePins(Marble m, ref BallMeta meta)
        {
            const float restitution = 0.78f * BounceScale;

            for (int i = 0; i < pins.Length; i++)
            {
                Vector2 pin = pins[i];
                float dx = m.p.x - pin.x;
                float dy = m.p.y - pin.y;
                float minDist = m.radius + PinRadius;
                float distSq = dx * dx + dy * dy;

                if (distSq >= minDist * minDist)
                {
                    continue;
                }

                float dist = Mathf.Sqrt(distSq);
                float nx, ny;
                if (dist > 0.0001f)
                {
                    float inv = 1f / dist;
                    nx = dx * inv;
                    ny = dy * inv;
                }
                else
                {
                    nx = _rng.Next(2) == 0 ? -0.7071f : 0.7071f;
                    ny = -0.7071f;
                }

                float overlap = minDist - dist;
                m.p.x += nx * (overlap + 0.05f);
                m.p.y += ny * (overlap + 0.05f);

                float vn = m.v.x * nx + m.v.y * ny;
                if (vn < 0f)
                {
                    var normal = new Vector2(nx, ny);
                    var tangent = m.v - normal * vn;
                    var bounce = normal * (-vn * restitution);

                    // Prevent dead-center balancing on top of a pin.
                    if (ny < -0.78f && Mathf.Abs(nx) < 0.14f)
                    {
                        float nudgeSide = _rng.Next(2) == 0 ? -1f : 1f;
                        bounce.x += nudgeSide * NextRange(38f, 65f);
                    }

                    // Scale the minimum rebound too, including low-speed hits.
                    const float minRebound = 55f * BounceScale;
                    float outVn = Vector2.Dot(bounce, normal);
                    if (outVn < minRebound) bounce += normal * (minRebound - outVn);
                    // The lower pegs guide marbles onto the skill belt.
                    m.v = tangent + (pin.y < CushionBottom ? ObstacleRebound(bounce) : bounce) * Bounce(m.team);

                    if (-vn > 18f)
                    {
                        flash[i] = FlashDuration;
                        if (_lab != null)
                            m.value = LabRules.Cap(m.value * _lab.teams[m.team].pinFactor);
                        QueueImpact(m.team, new Vector2(pin.x + nx * PinRadius, pin.y + ny * PinRadius), 0, ref meta);
                    }
                }
            }
        }

        private static void ReturnOverLip(Marble m, float inward)
        {
            m.v.y = Mathf.Min(m.v.y, -150f);
            m.v.x = inward * 90f;
        }

        private static void GuideOuterLip(Marble m, Vector2 normal, float wallSide)
        {
            if (!Slots[0].Fits(m.radius))
            {
                ReturnOverLip(m, -wallSide);
                return;
            }

            // A rubber kick towards the wall feeds the next hit on the same
            // cap. Slide along the curve instead. Keep fast glancing exits,
            // but give a near-stationary marble a small downhill push.
            var downhill = new Vector2(-wallSide * normal.y, Mathf.Abs(normal.x));
            float speed = Vector2.Dot(m.v, downhill);
            const float minSlide = 35f;
            m.v = downhill * (Mathf.Abs(speed) < minSlide ? minSlide : speed);
        }

        private void ResolveCapsules(Marble m, ref BallMeta meta)
        {
            const float restitution = 0.72f * BounceScale;

            for (int i = 0; i < _capsules.Length; i++)
            {
                Capsule c = _capsules[i];
                float abx = c.b.x - c.a.x;
                float aby = c.b.y - c.a.y;
                float abLenSq = abx * abx + aby * aby;
                float t = abLenSq > 0.0001f
                    ? Mathf.Clamp01(((m.p.x - c.a.x) * abx + (m.p.y - c.a.y) * aby) / abLenSq)
                    : 0f;

                float cx = c.a.x + abx * t;
                float cy = c.a.y + aby * t;
                float dx = m.p.x - cx;
                float dy = m.p.y - cy;
                float minDist = m.radius + c.r;
                float distSq = dx * dx + dy * dy;

                if (distSq >= minDist * minDist)
                {
                    continue;
                }

                float dist = Mathf.Sqrt(distSq);
                float nx, ny;
                if (dist > 0.0001f)
                {
                    float inv = 1f / dist;
                    nx = dx * inv;
                    ny = dy * inv;
                }
                else
                {
                    nx = m.p.x < CenterX ? -0.894427f : 0.894427f;
                    ny = -0.447214f;
                }

                float overlap = minDist - dist;
                m.p.x += nx * (overlap + 0.05f);
                m.p.y += ny * (overlap + 0.05f);

                float vn = m.v.x * nx + m.v.y * ny;
                if (vn < 0f)
                {
                    var normal = new Vector2(nx, ny);
                    if (-vn > 20f)
                        QueueImpact(m.team, new Vector2(cx + nx * c.r, cy + ny * c.r), 1, ref meta);

                    if (t == 0f && nx * c.wallSide > 0f)
                    {
                        GuideOuterLip(m, normal, c.wallSide);
                        continue;
                    }

                    var tangent = m.v - normal * vn;
                    var bounce = normal * (-vn * restitution);

                    // Rubber caps send marbles that hit the lip back into play.
                    if (c.isDividerTop && t == 0 && ny < -.12f)
                    {
                        float extra = Mathf.Max(0, 200f * BounceScale + vn * restitution);
                        bounce += normal * extra;
                    }

                    // Prevent balls balancing atop multiplier dividers.
                    if (c.isDividerTop && t < 0.08f && ny < -0.65f)
                    {
                        float nudgeSide;
                        if (Mathf.Abs(nx) > 0.05f)
                        {
                            nudgeSide = nx > 0f ? 1f : -1f;
                        }
                        else
                        {
                            nudgeSide = _rng.Next(2) == 0 ? -1f : 1f;
                        }
                        bounce.x += nudgeSide * NextRange(45f, 75f);
                    }

                    m.v = tangent + ObstacleRebound(bounce) * Bounce(m.team);
                }
            }
        }

        // Resolving the rails separately can squeeze a fast marble between them.
        // Check after ball separation so a second marble can't push it through.
        private void ResolveBlockedSlots()
        {
            for (int i = 0; i < balls.Count; ++i)
            {
                Marble m = balls[i];
                float reach = m.radius + DividerRadius;
                if (Slots[0].Fits(m.radius) || m.p.y + reach < Slots[0].tip.y) continue;
                foreach (var slot in Slots)
                {
                    if (m.p.x < slot.left || m.p.x > slot.right ||
                        m.p.y > slot.foot.y || slot.Fits(m.radius)) continue;

                    // Deepest legal centre: tangent to both the outside wall
                    // (or rail) and the rounded tip of the inside rail.
                    float dx = slot.Clearance + DividerRadius - m.radius;
                    float limit = slot.tip.y - Mathf.Sqrt(reach * reach - dx * dx);
                    if (m.p.y < limit) continue;

                    float inward = slot.tip.x < CenterX ? 1f : -1f;
                    m.p = new Vector2(slot.tip.x - inward * dx, limit);
                    ReturnOverLip(m, inward);
                    BallMeta meta = _ballMeta[i];
                    QueueImpact(m.team, slot.tip, 1, ref meta);
                    _ballMeta[i] = meta;
                    break;
                }
            }
        }

        private bool TryCaptureMultiplier(Marble m, GrowthTrack track)
        {
            if (m.p.y < 246f || m.p.y > 286f)
            {
                return false;
            }

            for (int s = 0; s < SlotCount; s++)
            {
                SlotDef slot = Slots[s];
                if (m.p.x >= slot.left && m.p.x <= slot.right && slot.Fits(m.radius))
                {
                    if (m.p.y >= slot.mouth.y - 6f && m.p.y <= slot.mouth.y + 12f && m.v.y > -20f)
                    {
                        double newValue = _lab == null ? m.value * slot.multiplier
                            : CaptureLab(m, slot.multiplier, ref track);
                        float duration = Mathf.Clamp(slot.pipeDuration + NextRange(-0.02f, 0.02f), 0.55f, 0.80f);
                        pipes.Add(new PipeLight
                        {
                            team = m.team,
                            slot = s,
                            progress = 0f,
                            value = newValue
                        });
                        _pipeMeta.Add(new PipeMeta { duration = duration, track = track });
                        _pendingImpacts.Add(new PendingImpact
                        {
                            team = m.team,
                            point = slot.mouth,
                            kind = 2
                        });
                        return true;
                    }
                    return false;
                }
            }

            return false;
        }

        private void ResolveBallCollisions()
        {
            int count = balls.Count;

            for (int i = 0; i < count; i++)
            {
                Marble a = balls[i];
                if (_lab != null && !_lab.teams[a.team].collide) continue;
                for (int j = i + 1; j < count; j++)
                {
                    Marble b = balls[j];
                    float dx = b.p.x - a.p.x;
                    float dy = b.p.y - a.p.y;
                    float minDist = a.radius + b.radius;
                    float distSq = dx * dx + dy * dy;

                    if (distSq >= minDist * minDist)
                    {
                        continue;
                    }
                    if (_lab != null)
                    {
                        if (!_lab.teams[b.team].collide) continue;
                        if (a.team == b.team && _lab.teams[a.team].merge != 0)
                        {
                            MergeLab(i, j);
                            --count;
                            --j;
                            continue;
                        }
                    }

                    float dist = Mathf.Sqrt(distSq);
                    float nx, ny;
                    if (dist > 0.0001f)
                    {
                        float inv = 1f / dist;
                        nx = dx * inv;
                        ny = dy * inv;
                    }
                    else
                    {
                        nx = 1f;
                        ny = 0f;
                    }

                    float invMa = 1f / (a.radius * a.radius);
                    float invMb = 1f / (b.radius * b.radius);
                    float invSum = invMa + invMb;

                    float overlap = minDist - dist;
                    float sepA = overlap * (invMa / invSum);
                    float sepB = overlap * (invMb / invSum);
                    a.p.x -= nx * sepA;
                    a.p.y -= ny * sepA;
                    b.p.x += nx * sepB;
                    b.p.y += ny * sepB;

                    a.p.x = Mathf.Clamp(a.p.x, LeftWall + a.radius, RightWall - a.radius);
                    if (a.p.y < TopWall + a.radius) a.p.y = TopWall + a.radius;
                    b.p.x = Mathf.Clamp(b.p.x, LeftWall + b.radius, RightWall - b.radius);
                    if (b.p.y < TopWall + b.radius) b.p.y = TopWall + b.radius;

                    float rvx = b.v.x - a.v.x;
                    float rvy = b.v.y - a.v.y;
                    float velAlongNormal = rvx * nx + rvy * ny;
                    if (velAlongNormal < 0f)
                    {
                        float restitution = 0.85f * BounceScale * (.5f * (Bounce(a.team) + Bounce(b.team)));
                        float jImpulse = -(1f + restitution) * velAlongNormal / invSum;
                        float ix = jImpulse * nx;
                        float iy = jImpulse * ny;
                        a.v.x -= ix * invMa;
                        a.v.y -= iy * invMa;
                        b.v.x += ix * invMb;
                        b.v.y += iy * invMb;
                    }
                }
            }
        }

        private void SpawnMarble(int team, double value, GrowthTrack track = default)
        {
            float steps = (float)Math.Log(Math.Max(value, 1d) / BaseValue, 2.0);
            float radius = _lab == null ? GrowthRadius(steps) : LabRadius(team, value, track);
            float rad = angle * Mathf.Deg2Rad;
            var dir = new Vector2(Mathf.Sin(rad), Mathf.Cos(rad));
            float spawnDist = Mathf.Max(14f, radius + 4f);
            Vector2 pos = new Vector2(LauncherX, LauncherY) + dir * spawnDist;
            pos.x = Mathf.Clamp(pos.x, LeftWall + radius + 1f, RightWall - radius - 1f);
            pos.y = Mathf.Max(pos.y, TopWall + radius + 1f);
            float speed = LaunchSpeed + NextRange(-LaunchVariation, LaunchVariation);

            balls.Add(new Marble
            {
                team = team,
                value = value,
                p = pos,
                v = dir * speed,
                old = pos,
                radius = radius
            });

            _ballMeta.Add(new BallMeta
            {
                track = track,
                stuckTime = 0f,
                anchorTimer = 0f,
                anchorPos = pos,
                valueSteps = steps,
                impactCooldown = 0.04f
            });

            _pendingImpacts.Add(new PendingImpact
            {
                team = team,
                point = pos,
                kind = 3
            });
        }

        private void EnqueueLaunch(int team, double value, GrowthTrack track = default)
        {
            if (IsDead(team))
            {
                return;
            }
            _queue.Add(new QueuedLaunch { team = team, value = value, track = track });
        }

        private void QueueImpact(int team, Vector2 point, int kind, ref BallMeta meta)
        {
            if (meta.impactCooldown > 0f)
            {
                return;
            }
            meta.impactCooldown = 0.03f;
            _pendingImpacts.Add(new PendingImpact { team = team, point = point, kind = kind });
        }

        private bool IsDead(int team)
        {
            return team < 0 || team >= TeamCount ||
                _launchState[team] == LaunchState.Reviving || _launchState[team] == LaunchState.Eliminated;
        }

        private void ShuffleBelt()
        {
            // Pick once before trying orders so all five skills remain equally likely.
            DoubledSkill = BeltSkills[_beltRng.Next(BeltSkills.Length)];
            BeltSkills.CopyTo(_nextBelt, 0);
            _nextBelt[BeltSkills.Length] = DoubledSkill;
            do
            {
                for (int i = _nextBelt.Length - 1; i > 0; --i)
                {
                    int j = _beltRng.Next(i + 1);
                    (_nextBelt[i], _nextBelt[j]) = (_nextBelt[j], _nextBelt[i]);
                }
            } while (!IsNewBeltOrder());
            _nextBelt.CopyTo(_belt, 0);
            _lastBeltShuffle = _elapsed;
        }

        private bool IsNewBeltOrder()
        {
            for (int i = 0; i < _belt.Length; ++i)
                if (_nextBelt[i] == _belt[i]) return false;

            // A shifted copy still has the same cyclic order.
            for (int shift = 1; shift < _belt.Length; ++shift)
            {
                int i = 0;
                while (i < _belt.Length && _nextBelt[i] == _belt[(i + shift) % _belt.Length]) ++i;
                if (i == _belt.Length) return false;
            }
            return true;
        }

        private Skill SkillAt(float x)
        {
            float u = x - BeltOrigin - offset;
            u %= BeltPeriod;
            if (u < 0f)
            {
                u += BeltPeriod;
            }
            int idx = (int)(u / BeltSpacing);
            if (idx < 0) idx = 0;
            else if (idx >= _belt.Length) idx = _belt.Length - 1;
            return _belt[idx];
        }

        // One radius for the launcher, live collisions and rendering. Round
        // off the last unit of growth so the widest slot remains passable.
        private float GrowthRadius(float steps) => RadiusAt(steps - _sizeShift);

        private static float RadiusAt(float d)
        {
            // Retain a readable minimum for new marbles, even at maximum wind.
            float size = Mathf.Max(MinRadius, MarbleScale * (10f / 3f + RadiusScale * .5f * (d + Mathf.Sqrt(d*d + 1f))));
            const float shoulder = MaxRadius - 1f;
            if (size <= shoulder) return size;
            float excess = size - shoulder;
            return shoulder + excess / (1f + excess);
        }

        private float NextRange(float min, float max)
        {
            return min + (float)_rng.NextDouble() * (max - min);
        }
    }
}

