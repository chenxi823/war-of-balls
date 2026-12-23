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
        private const float BeltSpeed = 4.1f;

        private const float PinRadius = 5f;
        private const float DividerRadius = 2.5f;
        private const float Gravity = 200f;
        private const float MaxSpeed = 460f;

        internal const float OuterWidth = 34f, MiddleWidth = 42f, InnerWidth = 46f;
        private const float ChuteEdge = LeftWall + OuterWidth + MiddleWidth + InnerWidth;
        internal const float CushionHalfWidth = CenterX - ChuteEdge - DividerRadius;
        internal const float CushionTop = 202f;
        internal const float CushionBottom = 277f;
        private const float BankUndersideMaxY = 293f;

        private const float LauncherX = 186f;
        private const float LauncherY = 36f;
        private const float LauncherMaxAngle = 45f;
        private const float LauncherOmega = 2.15f;
        private const float LaunchSpeed = 205f;
        private const float InitialLaunchInterval = 0.15f;
        private const float SteadyLaunchInterval = 0.10f;

        private const double BaseValue = 16.0;
        // The same face value occupies less room as the match progresses.
        // Physical size and aerodynamic weight have independent time scales.
        private const float SizePeriod = 110f;
        private const float WindPeriod = 108f;
        // At this face value a marble receives half the available lift.
        private const float LiftReference = 32768f;
        private const double WindWarmup = 60.0;
        private const float RadiusScale = 1.01f;
        private const float MaxRadius = 21.75f;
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
            public float valueSteps;
            public float lift;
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

        // Clearance excludes the solid rails. The outer bank has one flat wall.
        internal readonly struct SlotDef
        {
            internal readonly float left, right, pipeDuration;
            internal readonly Vector2 mouth, tip, foot, outerFoot;
            internal readonly int multiplier;
            internal float Clearance => right - left - (multiplier == 8 ? 1 : 2) * DividerRadius;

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
                rails.Add(new Capsule { a = slot.tip, b = slot.foot, r = DividerRadius, isDividerTop = true });
            foreach (var slot in Slots)
                rails.Add(new Capsule { a = slot.outerFoot, b = slot.foot, r = DividerRadius });
            return rails.ToArray();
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
        private readonly bool[] _dead;
        private readonly List<BallMeta> _ballMeta;
        private readonly List<PipeMeta> _pipeMeta;
        private readonly List<QueuedLaunch> _queue;
        private readonly List<PendingRedeem> _pendingRedeems;
        private readonly List<PendingImpact> _pendingImpacts;

        private double _elapsed;
        private float _sizeShift;
        private double _liftMass;
        internal float WindProgress { get; private set; }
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
                new Vector2(81f, 159f),
                new Vector2(141f, 159f),
                new Vector2(231f, 159f),
                new Vector2(291f, 159f),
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
            _sizeShift = (float)(_elapsed / SizePeriod);
            // Start with a light jet so small marbles can pay out early.
            // Increase lift continuously as even high values become compact.
            double windSteps = _elapsed / WindPeriod - 8.0 * Math.Exp(-_elapsed / WindWarmup);
            _liftMass = LiftReference * Math.Pow(2.0, windSteps);
            WindProgress = Mathf.Clamp01((float)((windSteps + 8.0) / 22.0));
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
                    double value = pipe.value;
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

            // Refresh in-flight marbles as well as marbles returning through a pipe.
            for (int i = 0; i < balls.Count; ++i)
            {
                Marble m = balls[i];
                if (m.ghost) continue;
                BallMeta meta = _ballMeta[i];
                m.radius = RadiusAt(meta.valueSteps, _sizeShift);
                meta.lift = LiftFactor(m.value, _liftMass);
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

        private void SimulateSubStep(float dt)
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
                    ApplyAirCushion(m, meta.lift, dt);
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
                // Steer smoothly through the center gap.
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

        // Finite work over the chute: slow arrivals can turn around while a fast
        // marble of the same weight can carry its momentum through the airflow.
        private static float LiftFactor(double value, double liftMass) =>
            (float)(2.0 / (1.0 + value / liftMass));

        private static void ApplyAirCushion(Marble m, float lift, float dt)
        {
            float x = (m.p.x - CenterX) / CushionHalfWidth;
            if (Mathf.Abs(x) >= 1 || m.p.y <= CushionTop || m.p.y >= CushionBottom) return;
            float depth = (m.p.y - CushionTop) / (CushionBottom - CushionTop);
            float impulse = (480f + 680f * depth) * lift * (1f - .22f*x*x) * dt;
            m.v.y -= impulse;
            m.v.x += impulse * x * .28f;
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
                    m.v.y = -NextRange(150f, 205f);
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

                    // Rubber caps send marbles that hit the lip back into play.
                    if (c.isDividerTop && t == 0 && ny < -.12f)
                    {
                        float extra = Mathf.Max(0, 200f + vn * restitution);
                        m.v.x += nx * extra;
                        m.v.y += ny * extra;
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
                SlotDef slot = Slots[s];
                if (m.p.x >= slot.left && m.p.x <= slot.right && 2f*m.radius <= slot.Clearance)
                {
                    if (m.p.y >= slot.mouth.y - 6f && m.p.y <= slot.mouth.y + 12f && m.v.y > -20f)
                    {
                        double newValue = m.value * slot.multiplier;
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
            float steps = (float)Math.Log(value / BaseValue, 2.0);
            float radius = RadiusAt(steps, _sizeShift);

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
                value = value,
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
                valueSteps = steps,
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
            _queue.Add(new QueuedLaunch { team = team, value = value });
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

        // Smoothly compress the lower end so small labels remain legible. The
        // largest diameter clears the central chute and the pegs below it,
        // but not even the widest multiplier. Face value is never clipped.
        private static float RadiusAt(float steps, float shift)
        {
            float d = steps - shift;
            float size = 5f + RadiusScale * .5f * (d + Mathf.Sqrt(d*d + 1f));
            if (size <= 20f) return size;
            float excess = size - 20f;
            return 20f + excess / (1f + excess / (MaxRadius - 20f));
        }

        private float NextRange(float min, float max)
        {
            return min + (float)_rng.NextDouble() * (max - min);
        }
    }
}

