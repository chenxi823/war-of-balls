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
        public bool ghost;
    }

    public sealed class PipeLight
    {
        public int team, slot;
        public float progress;
        public double value;
    }

    public sealed class PinTable
    {
        private const int TeamCount = 4;
        private const int InitialBallsPerTeam = 3;
        private const int SlotCount = 6;
        private const int MaxThresholdDoublings = 10;

        private const float LeftWall = 21f;
        private const float RightWall = 351f;
        private const float TopWall = 25f;
        private const float BottomFloor = 423f;
        private const float CenterX = 186f;

        private const float BeltOrigin = 20.5f;
        private const float BeltSpacing = 55f;
        private const float BeltPeriod = 330f;
        private const float BeltSpeed = 4.1f;

        private const float PinRadius = 5f;
        private const float DividerRadius = 2.5f;
        private const float Gravity = 200f;
        private const float MaxSpeed = 460f;

        private const float CushionLeft = 158f;
        private const float CushionRight = 214f;
        private const float CushionTop = 202f;
        private const float CushionBottom = 272f;
        private const float BankUndersideMaxY = 293f;

        private const float LauncherX = 186f;
        private const float LauncherY = 36f;
        private const float LauncherMaxAngle = 45f;
        private const float LauncherOmega = 2.15f;
        private const float LaunchSpeed = 205f;
        private const float InitialLaunchInterval = 0.15f;
        private const float SteadyLaunchInterval = 0.10f;

        private const double BaseValue = 16.0;
        private const double MaxValue = 536870912.0;
        private const double BaseThreshold = 8192.0;
        private const double ThresholdRampSeconds = 125.0;
        private const double MaxThreshold = 8388608.0;
        private const double GhostMinValue = 1000000.0;
        private const double GhostMaxValue = 26000000.0;

        private const float FlashDuration = 0.2f;
        private const float MaxStepDt = 0.05f;

        private struct BallMeta
        {
            public float age;
            public float stuckTime;
            public float anchorTimer;
            public Vector2 anchorPos;
            public int cushionSide;
            public bool inCushion;
            public bool cushionKicked;
            public bool ghostBounced;
            public float impactCooldown;
            public float postBounceAge;
        }

        private struct PipeMeta
        {
            public float duration;
        }

        private struct QueuedLaunch
        {
            public int team;
            public double value;
        }

        private struct PendingRedeem
        {
            public int team;
            public Skill skill;
            public double amount;
            public Vector2 point;
            public bool ghost;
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
        }

        private struct SlotDef
        {
            public float left;
            public float right;
            public Vector2 mouth;
            public double multiplier;
            public float pipeDuration;
        }

        public readonly List<Marble> balls;
        public readonly List<PipeLight> pipes;
        public readonly Vector2[] pins;
        public float[] flash;
        public static readonly Skill[] belt =
        {
            Skill.Storm,
            Skill.Gun,
            Skill.Shield,
            Skill.Orb,
            Skill.Snipe,
            Skill.Shield
        };

        public float offset;
        public float angle;
        public Action<int, Skill, double, Vector2, bool> Redeem;
        public Action<int, Vector2, int> Impact;

        private readonly System.Random _rng;
        private readonly SlotDef[] _slots;
        private readonly Capsule[] _capsules;
        private readonly bool[] _dead;
        private readonly List<BallMeta> _ballMeta;
        private readonly List<PipeMeta> _pipeMeta;
        private readonly List<QueuedLaunch> _queue;
        private readonly List<PendingRedeem> _pendingRedeems;
        private readonly List<PendingImpact> _pendingImpacts;

        private double _elapsed;
        private float _launcherPhase;
        private float _launchTimer;
        private int _initialPending;

        public PinTable(int seed)
        {
            _rng = new System.Random(seed);

            pins = new[]
            {
                new Vector2(142f, 88f),
                new Vector2(230f, 88f),
                new Vector2(98f, 123f),
                new Vector2(186f, 123f),
                new Vector2(274f, 123f),
                new Vector2(59f, 159f),
                new Vector2(141f, 159f),
                new Vector2(232f, 159f),
                new Vector2(313f, 159f),
                new Vector2(100f, 194f),
                new Vector2(186f, 194f),
                new Vector2(272f, 194f),
                new Vector2(186f, 342f),
                new Vector2(139f, 374f),
                new Vector2(234f, 374f),
                new Vector2(91f, 405f),
                new Vector2(282f, 405f)
            };

            flash = new float[pins.Length];

            _slots = new[]
            {
                new SlotDef { left = 21f,  right = 65f,  mouth = new Vector2(42f, 255f),  multiplier = 8.0, pipeDuration = 0.78f },
                new SlotDef { left = 65f,  right = 110f, mouth = new Vector2(88f, 264f),  multiplier = 4.0, pipeDuration = 0.67f },
                new SlotDef { left = 110f, right = 156f, mouth = new Vector2(134f, 271f), multiplier = 2.0, pipeDuration = 0.56f },
                new SlotDef { left = 216f, right = 262f, mouth = new Vector2(238f, 271f), multiplier = 2.0, pipeDuration = 0.56f },
                new SlotDef { left = 262f, right = 307f, mouth = new Vector2(284f, 264f), multiplier = 4.0, pipeDuration = 0.67f },
                new SlotDef { left = 307f, right = 351f, mouth = new Vector2(330f, 255f), multiplier = 8.0, pipeDuration = 0.78f }
            };

            _capsules = new[]
            {
                // Left dividers (rounded top tips at y=225/234/243)
                new Capsule { a = new Vector2(65f, 225f),  b = new Vector2(65f, 287f),  r = DividerRadius, isDividerTop = true },
                new Capsule { a = new Vector2(110f, 234f), b = new Vector2(110f, 293f), r = DividerRadius, isDividerTop = true },
                new Capsule { a = new Vector2(156f, 243f), b = new Vector2(156f, 293f), r = DividerRadius, isDividerTop = true },

                // Right dividers (mirrored)
                new Capsule { a = new Vector2(216f, 243f), b = new Vector2(216f, 293f), r = DividerRadius, isDividerTop = true },
                new Capsule { a = new Vector2(262f, 234f), b = new Vector2(262f, 293f), r = DividerRadius, isDividerTop = true },
                new Capsule { a = new Vector2(307f, 225f), b = new Vector2(307f, 287f), r = DividerRadius, isDividerTop = true },

                // Subtle funnel guide cheeks beneath divider tips (keeps max diameter 30 clear)
                new Capsule { a = new Vector2(65f, 225f),  b = new Vector2(63f, 237f),  r = 1.6f, isDividerTop = false },
                new Capsule { a = new Vector2(65f, 225f),  b = new Vector2(67f, 237f),  r = 1.6f, isDividerTop = false },
                new Capsule { a = new Vector2(110f, 234f), b = new Vector2(108f, 246f), r = 1.6f, isDividerTop = false },
                new Capsule { a = new Vector2(110f, 234f), b = new Vector2(112f, 246f), r = 1.6f, isDividerTop = false },
                new Capsule { a = new Vector2(156f, 243f), b = new Vector2(154f, 255f), r = 1.6f, isDividerTop = false },
                new Capsule { a = new Vector2(216f, 243f), b = new Vector2(218f, 255f), r = 1.6f, isDividerTop = false },
                new Capsule { a = new Vector2(262f, 234f), b = new Vector2(260f, 246f), r = 1.6f, isDividerTop = false },
                new Capsule { a = new Vector2(262f, 234f), b = new Vector2(264f, 246f), r = 1.6f, isDividerTop = false },
                new Capsule { a = new Vector2(307f, 225f), b = new Vector2(305f, 237f), r = 1.6f, isDividerTop = false },
                new Capsule { a = new Vector2(307f, 225f), b = new Vector2(309f, 237f), r = 1.6f, isDividerTop = false },

                // Underside shields sealing multiplier banks from lower-zone rebounds
                new Capsule { a = new Vector2(21f, 281f),  b = new Vector2(65f, 287f),  r = DividerRadius, isDividerTop = false },
                new Capsule { a = new Vector2(65f, 287f),  b = new Vector2(110f, 293f), r = DividerRadius, isDividerTop = false },
                new Capsule { a = new Vector2(110f, 293f), b = new Vector2(156f, 293f), r = DividerRadius, isDividerTop = false },
                new Capsule { a = new Vector2(216f, 293f), b = new Vector2(262f, 293f), r = DividerRadius, isDividerTop = false },
                new Capsule { a = new Vector2(262f, 293f), b = new Vector2(307f, 287f), r = DividerRadius, isDividerTop = false },
                new Capsule { a = new Vector2(307f, 287f), b = new Vector2(351f, 281f), r = DividerRadius, isDividerTop = false }
            };

            balls = new List<Marble>(64);
            pipes = new List<PipeLight>(64);
            _dead = new bool[TeamCount];
            _ballMeta = new List<BallMeta>(64);
            _pipeMeta = new List<PipeMeta>(64);
            _queue = new List<QueuedLaunch>(64);
            _pendingRedeems = new List<PendingRedeem>(16);
            _pendingImpacts = new List<PendingImpact>(64);

            offset = 0f;
            _launcherPhase = (float)(_rng.NextDouble() * Math.PI * 2.0);
            angle = LauncherMaxAngle * Mathf.Sin(_launcherPhase);
            _launchTimer = 0f;

            // Start 3 balls per faction interleaved round-robin every 0.15s.
            for (int i = 0; i < InitialBallsPerTeam; i++)
            {
                for (int team = 0; team < TeamCount; team++)
                {
                    _queue.Add(new QueuedLaunch { team = team, value = BaseValue });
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
            _pendingRedeems.Clear();
            _pendingImpacts.Clear();

            // Belt scroll wrapped to [0, 330).
            offset += BeltSpeed * dt;
            while (offset >= BeltPeriod)
            {
                offset -= BeltPeriod;
            }
            while (offset < 0f)
            {
                offset += BeltPeriod;
            }
            if (offset >= BeltPeriod)
            {
                offset = 0f;
            }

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
                    double value = ClampValue(pipe.value);
                    pipes.RemoveAt(i);
                    _pipeMeta.RemoveAt(i);
                    EnqueueLaunch(team, value);
                }
            }

            // Process queued launches.
            if (_launchTimer > 0f)
            {
                _launchTimer -= dt;
            }
            if (_queue.Count > 0 && _launchTimer <= 0f)
            {
                QueuedLaunch next = _queue[0];
                _queue.RemoveAt(0);
                if (!IsDead(next.team))
                {
                    SpawnMarble(next.team, next.value, false, true);
                    if (_initialPending > 0)
                    {
                        _initialPending--;
                        _launchTimer = InitialLaunchInterval;
                    }
                    else
                    {
                        _launchTimer = SteadyLaunchInterval;
                    }
                }
            }

            double threshold = CurrentThreshold();
            int subSteps = dt > (1f / 180f) ? Mathf.CeilToInt(dt * 240f) : 1;
            if (subSteps > 8) subSteps = 8;
            float subDt = dt / subSteps;

            for (int step = 0; step < subSteps; step++)
            {
                SimulateSubStep(subDt, threshold);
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
                    impactHandler(ev.team, ev.point, ev.kind);
                }
            }

            Action<int, Skill, double, Vector2, bool> redeemHandler = Redeem;
            if (redeemHandler != null)
            {
                for (int i = 0; i < _pendingRedeems.Count; i++)
                {
                    PendingRedeem ev = _pendingRedeems[i];
                    redeemHandler(ev.team, ev.skill, ev.amount, ev.point, ev.ghost);
                }
            }
        }

        public void Kill(int team)
        {
            if (team < 0 || team >= TeamCount || _dead[team])
            {
                return;
            }

            _dead[team] = true;
            double total = 0.0;

            for (int i = balls.Count - 1; i >= 0; i--)
            {
                if (balls[i].team == team)
                {
                    if (!balls[i].ghost)
                    {
                        total += balls[i].value;
                    }
                    balls.RemoveAt(i);
                    _ballMeta.RemoveAt(i);
                }
            }

            for (int i = pipes.Count - 1; i >= 0; i--)
            {
                if (pipes[i].team == team)
                {
                    total += pipes[i].value;
                    pipes.RemoveAt(i);
                    _pipeMeta.RemoveAt(i);
                }
            }

            for (int i = _queue.Count - 1; i >= 0; i--)
            {
                if (_queue[i].team == team)
                {
                    total += _queue[i].value;
                    _queue.RemoveAt(i);
                }
            }

            if (total < GhostMinValue) total = GhostMinValue;
            else if (total > GhostMaxValue) total = GhostMaxValue;

            SpawnMarble(team, total, true, false);
        }

        public void Bonus(int team)
        {
            if (team < 0 || team >= TeamCount || _dead[team])
            {
                return;
            }

            EnqueueLaunch(team, BaseValue);
        }

        private void SimulateSubStep(float dt, double threshold)
        {
            for (int i = balls.Count - 1; i >= 0; i--)
            {
                Marble m = balls[i];
                BallMeta meta = _ballMeta[i];
                meta.age += dt;
                if (meta.impactCooldown > 0f)
                {
                    meta.impactCooldown -= dt;
                }
                if (meta.ghostBounced)
                {
                    meta.postBounceAge += dt;
                }

                // Gravity.
                m.v.y += Gravity * dt;

                if (m.ghost)
                {
                    ApplyGhostGuidance(m, ref meta, dt);
                }
                else
                {
                    ApplyBalanceSteering(m, ref meta, dt, threshold);
                    ApplyAirCushion(m, ref meta, dt, threshold);
                }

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

                // Anti-stuck detection.
                if (m.ghost && (meta.age >= 8.0f || meta.postBounceAge >= 2.8f))
                {
                    meta.stuckTime = 0f;
                }
                else
                {
                    UpdateAntiStuck(m, ref meta, dt);
                }

                // Outer playfield walls.
                ResolveWalls(m, ref meta);

                // Pins (ghost bypasses pins only in late failsafe).
                if (!m.ghost || (meta.age < 6.0f && meta.postBounceAge < 2.2f))
                {
                    ResolvePins(m, ref meta);
                }

                // Multiplier divider/funnel/underside capsules (ghost skips banks to avoid getting delayed).
                if (!m.ghost)
                {
                    ResolveCapsules(m, ref meta);
                }

                // Check multiplier slot capture for non-ghost balls.
                if (!m.ghost && TryCaptureMultiplier(m))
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

                    if (m.ghost)
                    {
                        if (!meta.ghostBounced && landed == Skill.Shield)
                        {
                            meta.ghostBounced = true;
                            meta.postBounceAge = 0f;
                            m.p.y = BottomFloor - m.radius - 0.5f;
                            m.v.y = -190f;
                            float dirSign = m.p.x < CenterX ? 1f : -1f;
                            m.v.x = dirSign * NextRange(45f, 95f);
                            QueueImpact(m.team, hitPoint, 1, ref meta);
                            _ballMeta[i] = meta;
                            continue;
                        }

                        Skill award = meta.ghostBounced ? Skill.Orb : landed;
                        _pendingRedeems.Add(new PendingRedeem
                        {
                            team = m.team,
                            skill = award,
                            amount = m.value,
                            point = hitPoint,
                            ghost = true
                        });
                        balls.RemoveAt(i);
                        _ballMeta.RemoveAt(i);
                        continue;
                    }

                    // Normal ball floor redemption + immediate queued replacement with value 16.
                    int team = m.team;
                    double amount = m.value;
                    balls.RemoveAt(i);
                    _ballMeta.RemoveAt(i);
                    if (!IsDead(team))
                    {
                        EnqueueLaunch(team, BaseValue);
                    }
                    _pendingRedeems.Add(new PendingRedeem
                    {
                        team = team,
                        skill = landed,
                        amount = amount,
                        point = hitPoint,
                        ghost = false
                    });
                    continue;
                }

                _ballMeta[i] = meta;
            }

            // Moving ball-ball elastic collisions.
            ResolveBallCollisions();
        }

        private void ApplyGhostGuidance(Marble m, ref BallMeta meta, float dt)
        {
            if (meta.age >= 6.0f || meta.postBounceAge >= 2.2f)
            {
                // Guaranteed quick payout well within 10s.
                float targetX = Mathf.Clamp(m.p.x, LeftWall + m.radius + 2f, RightWall - m.radius - 2f);
                m.v.x += (targetX - m.p.x) * 8f * dt;
                m.v.x *= Mathf.Clamp01(1f - 3f * dt);
                if (m.v.y < 260f) m.v.y = 260f;
                return;
            }

            if (!meta.ghostBounced && m.p.y < BankUndersideMaxY)
            {
                // Steer smoothly through the center gap x=156..216.
                float desiredVx = Mathf.Clamp((CenterX - m.p.x) * 4.5f, -210f, 210f);
                float steer = 6.5f * dt;
                if (steer > 1f) steer = 1f;
                m.v.x += (desiredVx - m.v.x) * steer;
                if (m.v.y < 115f)
                {
                    m.v.y += 420f * dt;
                }
            }
            else if (meta.ghostBounced && m.p.y < 304f)
            {
                // Keep post-Shield bounce comfortably inside the lower triangle.
                if (m.v.y < 0f) m.v.y = 25f;
            }
        }

        private void ApplyBalanceSteering(Marble m, ref BallMeta meta, float dt, double threshold)
        {
            bool isMax = m.value >= MaxValue;
            if (!isMax && m.value < threshold * 16.0)
            {
                return;
            }

            if (m.p.y >= BankUndersideMaxY)
            {
                return;
            }

            float ageFactor = Mathf.Clamp01((meta.age - 1.5f) / 8.5f);
            float gain = isMax ? Mathf.Lerp(2.2f, 6.2f, ageFactor) : Mathf.Lerp(0.9f, 2.8f, ageFactor);
            float maxAccel = isMax ? Mathf.Lerp(150f, 360f, ageFactor) : Mathf.Lerp(65f, 165f, ageFactor);

            float dx = CenterX - m.p.x;
            float desiredVx = Mathf.Clamp(dx * 2.8f, -180f, 180f);
            float accelX = Mathf.Clamp((desiredVx - m.v.x) * gain, -maxAccel, maxAccel);
            m.v.x += accelX * dt;

            if (isMax && meta.age > 5.0f && m.p.x > 160f && m.p.x < 212f && m.p.y > 194f && m.v.y < 140f)
            {
                m.v.y += 280f * dt;
            }
        }

        private void ApplyAirCushion(Marble m, ref BallMeta meta, float dt, double threshold)
        {
            bool inside = m.p.x >= CushionLeft && m.p.x <= CushionRight &&
                          m.p.y >= CushionTop && m.p.y <= CushionBottom;

            if (!inside)
            {
                meta.inCushion = false;
                meta.cushionKicked = false;
                return;
            }

            if (!meta.inCushion)
            {
                meta.inCushion = true;
                meta.cushionKicked = false;
                if (Mathf.Abs(m.p.x - CenterX) > 2f)
                {
                    meta.cushionSide = m.p.x < CenterX ? -1 : 1;
                }
                else
                {
                    meta.cushionSide = _rng.Next(2) == 0 ? -1 : 1;
                }
            }

            float depth = Mathf.Clamp01((m.p.y - CushionTop) / (CushionBottom - CushionTop));
            float side = meta.cushionSide != 0 ? meta.cushionSide : 1f;

            if (m.value < threshold)
            {
                // Strong upward + sideways rejection toward multiplier slots for ineligible balls.
                m.v.y -= (720f + 1150f * depth) * dt;
                m.v.x += side * (220f + 260f * depth) * dt;

                if (m.p.y > CushionBottom - 10f && m.v.y > -180f)
                {
                    m.v.y = -Mathf.Max(Mathf.Abs(m.v.y), 210f);
                    m.p.y = CushionBottom - 10f;
                    m.v.x += side * 80f;
                }
                return;
            }

            // Eligible ball: occasionally kick away unless strongly steered (>=16x threshold or max).
            if (m.value >= MaxValue)
            {
                // Max ball is guaranteed to pass center eventually once inside the cushion.
                float pull = (CenterX - m.p.x) * 6.0f;
                m.v.x += Mathf.Clamp(pull, -240f, 240f) * dt;
                if (m.v.y < 120f) m.v.y += 220f * dt;
                return;
            }

            if (!meta.cushionKicked && m.p.y >= CushionTop + 8f && m.p.y <= CushionBottom - 14f)
            {
                meta.cushionKicked = true;
                double kickChance = m.value >= threshold * 16.0 ? 0.05 : 0.35;
                if (m.value >= threshold * 64.0) kickChance = 0.0;

                if (_rng.NextDouble() < kickChance)
                {
                    m.v.y = -NextRange(175f, 240f);
                    m.v.x = side * NextRange(125f, 195f);
                }
            }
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

                if (m.ghost)
                {
                    m.v.x = Mathf.Clamp((CenterX - m.p.x) * 3.5f, -150f, 150f);
                    m.v.y = 180f;
                }
                else
                {
                    m.v.x = kickSide * NextRange(90f, 145f);
                    m.v.y = -NextRange(95f, 145f);
                }
            }
        }

        private void ResolveWalls(Marble m, ref BallMeta meta)
        {
            const float restitution = 0.75f;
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

        private void ResolvePins(Marble m, ref BallMeta meta)
        {
            const float restitution = 0.78f;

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
                    float impulse = -(1f + restitution) * vn;
                    m.v.x += nx * impulse;
                    m.v.y += ny * impulse;

                    // Prevent dead-center balancing on top of a pin.
                    if (ny < -0.78f && Mathf.Abs(nx) < 0.14f)
                    {
                        float nudgeSide = m.ghost
                            ? (pin.x <= CenterX ? 1f : -1f)
                            : (_rng.Next(2) == 0 ? -1f : 1f);
                        m.v.x += nudgeSide * NextRange(38f, 65f);
                    }

                    // Ensure lively separation off pegs.
                    float outVn = m.v.x * nx + m.v.y * ny;
                    if (outVn < 55f)
                    {
                        m.v.x += nx * (55f - outVn);
                        m.v.y += ny * (55f - outVn);
                    }

                    if (-vn > 18f)
                    {
                        flash[i] = FlashDuration;
                        QueueImpact(m.team, new Vector2(pin.x + nx * PinRadius, pin.y + ny * PinRadius), 0, ref meta);
                    }
                }
            }
        }

        private void ResolveCapsules(Marble m, ref BallMeta meta)
        {
            const float restitution = 0.72f;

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
                    float impulse = -(1f + restitution) * vn;
                    m.v.x += nx * impulse;
                    m.v.y += ny * impulse;

                    // Prevent balls balancing atop multiplier dividers.
                    if (c.isDividerTop && t < 0.08f && ny < -0.65f)
                    {
                        float nudgeSide;
                        if (m.value >= MaxValue)
                        {
                            nudgeSide = cx < CenterX ? 1f : -1f;
                        }
                        else if (Mathf.Abs(nx) > 0.05f)
                        {
                            nudgeSide = nx > 0f ? 1f : -1f;
                        }
                        else
                        {
                            nudgeSide = _rng.Next(2) == 0 ? -1f : 1f;
                        }
                        m.v.x += nudgeSide * NextRange(45f, 75f);
                    }

                    if (-vn > 20f)
                    {
                        QueueImpact(m.team, new Vector2(cx + nx * c.r, cy + ny * c.r), 1, ref meta);
                    }
                }
            }
        }

        private bool TryCaptureMultiplier(Marble m)
        {
            if (m.p.y < 246f || m.p.y > 286f)
            {
                return false;
            }

            for (int s = 0; s < SlotCount; s++)
            {
                SlotDef slot = _slots[s];
                if (m.p.x >= slot.left && m.p.x <= slot.right)
                {
                    if (m.p.y >= slot.mouth.y - 6f && m.p.y <= slot.mouth.y + 12f && m.v.y > -20f)
                    {
                        double newValue = ClampValue(m.value * slot.multiplier);
                        float duration = Mathf.Clamp(slot.pipeDuration + NextRange(-0.02f, 0.02f), 0.55f, 0.80f);
                        pipes.Add(new PipeLight
                        {
                            team = m.team,
                            slot = s,
                            progress = 0f,
                            value = newValue
                        });
                        _pipeMeta.Add(new PipeMeta { duration = duration });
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
            const float restitution = 0.85f;
            int count = balls.Count;

            for (int i = 0; i < count; i++)
            {
                Marble a = balls[i];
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

                    // Ghosts don't get physically trapped by normal marble stacks.
                    if (a.ghost || b.ghost)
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

        private void SpawnMarble(int team, double value, bool ghost, bool deferImpact)
        {
            double clamped = ghost ? value : ClampValue(value);
            float radius = RadiusForValue(clamped);

            Vector2 dir;
            Vector2 pos;
            Vector2 vel;

            if (ghost)
            {
                dir = new Vector2(NextRange(-0.10f, 0.10f), 1f).normalized;
                pos = new Vector2(LauncherX, LauncherY) + dir * (radius + 4f);
                vel = dir * (LaunchSpeed + 10f);
            }
            else
            {
                float rad = angle * Mathf.Deg2Rad;
                dir = new Vector2(Mathf.Sin(rad), Mathf.Cos(rad));
                float spawnDist = Mathf.Max(14f, radius + 4f);
                pos = new Vector2(LauncherX, LauncherY) + dir * spawnDist;
                pos.x = Mathf.Clamp(pos.x, LeftWall + radius + 1f, RightWall - radius - 1f);
                pos.y = Mathf.Max(pos.y, TopWall + radius + 1f);
                float speed = LaunchSpeed + NextRange(-8f, 8f);
                vel = dir * speed;
            }

            balls.Add(new Marble
            {
                team = team,
                value = clamped,
                p = pos,
                v = vel,
                old = pos,
                radius = radius,
                ghost = ghost
            });

            _ballMeta.Add(new BallMeta
            {
                age = 0f,
                stuckTime = 0f,
                anchorTimer = 0f,
                anchorPos = pos,
                cushionSide = _rng.Next(2) == 0 ? -1 : 1,
                inCushion = false,
                cushionKicked = false,
                ghostBounced = false,
                impactCooldown = 0.04f,
                postBounceAge = 0f
            });

            if (deferImpact)
            {
                _pendingImpacts.Add(new PendingImpact
                {
                    team = team,
                    point = pos,
                    kind = 3
                });
            }
            else
            {
                Impact?.Invoke(team, pos, 3);
            }
        }

        private void EnqueueLaunch(int team, double value)
        {
            if (IsDead(team))
            {
                return;
            }
            _queue.Add(new QueuedLaunch { team = team, value = ClampValue(value) });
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
            return team < 0 || team >= TeamCount || _dead[team];
        }

        private double CurrentThreshold()
        {
            int doublings = (int)(_elapsed / ThresholdRampSeconds);
            if (doublings < 0) doublings = 0;
            else if (doublings > MaxThresholdDoublings) doublings = MaxThresholdDoublings;
            double value = BaseThreshold * (1 << doublings);
            return value > MaxThreshold ? MaxThreshold : value;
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
            else if (idx >= belt.Length) idx = belt.Length - 1;
            return belt[idx];
        }

        private static double ClampValue(double value)
        {
            if (value < BaseValue) return BaseValue;
            if (value > MaxValue) return MaxValue;
            return value;
        }

        private static float RadiusForValue(double value)
        {
            double clamped = ClampValue(value);
            double t = (Math.Log(clamped, 2.0) - 4.0) / 25.0;
            return 5f + (float)(t * 10.0);
        }

        private float NextRange(float min, float max)
        {
            return min + (float)_rng.NextDouble() * (max - min);
        }
    }
}
