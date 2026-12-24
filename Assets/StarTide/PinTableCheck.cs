#if UNITY_EDITOR
using System;
using UnityEngine;

namespace Tide
{
    public sealed partial class PinTable
    {
        // Run the actual launch, chute, capsule, pipe and queue code in isolation.
        internal static void CheckGrowth()
        {
            const float dt = 1f / 120f;
            const double million = 1048576;
            const double billion = 1073741824;

            PinTable Range(double time, double value)
            {
                var table = new PinTable(19) { _elapsed = time };
                table._queue.Clear();
                table.Step(dt);
                table.SpawnMarble(0, value);
                return table;
            }

            // 8 and 15 minutes on the displayed 1x clock.
            const float middleTime = 8 * 60 * TideGame.BasePace;
            const float lateTime = 15 * 60 * TideGame.BasePace;
            float Diameter(double time, double value) => Range(time, value).balls[0].radius * 2;
            float early = Diameter(0, million), middle = Diameter(middleTime, million);
            float late = Diameter(lateTime, million);
            if (early <= Slots[0].Clearance || middle >= Slots[0].Clearance || late >= middle ||
                Diameter(middleTime, 16 * million) >= Slots[1].Clearance ||
                Diameter(middleTime, billion) <= Slots[1].Clearance ||
                Diameter(lateTime, billion / 2) >= Slots[1].Clearance ||
                Diameter(0, BaseValue) > 7.5f || 2 * MaxRadius >= Slots[2].Clearance)
                throw new Exception("Growth curve does not match the multiplier openings");

            var plateau = Range(GrowthDuration, billion);
            var extended = Range(2 * GrowthDuration, billion);
            if (plateau._liftMass != extended._liftMass ||
                plateau.balls[0].radius != extended.balls[0].radius)
                throw new Exception("Size or airflow still escalating in extra time");

            var flight = Range(0, million);
            var moving = flight.balls[0];
            moving.p = new Vector2(55, 60); // Clear of pegs, walls and the air jet.
            moving.v = Vector2.zero;
            flight._elapsed = middleTime;
            flight.Step(dt);
            if (Mathf.Abs(moving.radius * 2 - middle) > .001f ||
                Mathf.Abs(moving.v.y / dt - 312.5f) > .001f)
                throw new Exception("In-flight resizing or growth marble gravity failed");

            var heavy = Range(0, billion);
            var giant = heavy.balls[0];
            giant.p = new Vector2(55,60);
            giant.v = Vector2.zero;
            heavy.Step(dt);
            if (!giant.IsHeavy || Mathf.Abs(giant.v.y / dt - 390.625f) > .001f)
                throw new Exception("Oversized marble missed its second gravity boost");
            giant.radius = Slots[1].Clearance * .5f;
            if (giant.IsHeavy) throw new Exception("An exact fit must use normal gravity");
            giant.radius += .001f;
            if (!giant.IsHeavy) throw new Exception("A marble wider than the clear opening needs the heavy effect");
            CheckBounce();
            CheckSkillDelay();

            void ThroughSlot(int index, double time, double value)
            {
                var table = Range(time, value);
                var slot = Slots[index];
                var ball = table.balls[0];
                float rail = index == 0 ? -DividerRadius/2 : index == 5 ? DividerRadius/2 : 0;
                ball.p = new Vector2(slot.mouth.x + rail, slot.tip.y - 12);
                ball.v = new Vector2(0, 135);
                for (int i = 0; i < 90 && table.pipes.Count == 0; i++) table.Step(dt);
                double expected = value * slot.multiplier;
                if (table.pipes.Count != 1 || table.pipes[0].slot != index || table.pipes[0].value != expected)
                    throw new Exception("Incorrect multiplier at slot " + index);
                for (int i = 0; i < 120 && table.balls.Count == 0; i++) table.Step(dt);
                if (table.balls.Count != 1 || table.balls[0].value != expected ||
                    Mathf.Abs(table.balls[0].radius - Range(table._elapsed - dt, expected).balls[0].radius) > .001f)
                    throw new Exception("Return pipe lost value at slot " + index);
            }

            for (int side = 0; side < 2; ++side)
            {
                ThroughSlot(side == 0 ? 0 : 5, GrowthDuration, billion / 2);
                ThroughSlot(side == 0 ? 1 : 4, lateTime, billion / 2);
                ThroughSlot(side == 0 ? 2 : 3, GrowthDuration, 64 * billion);
            }

            bool Falls(double time, double value, float speed)
            {
                var table = Range(time, value);
                var ball = table.balls[0];
                ball.p = new Vector2(CenterX, 222);
                ball.v = new Vector2(0, speed);
                for (int i = 0; i < 120; ++i)
                {
                    table.Step(dt);
                    if (ball.v.y < 0) return false;
                    if (ball.p.y > CushionBottom) return true;
                }
                throw new Exception("Stationary ball in the jet");
            }
            if (!Falls(0, million, 150) || Falls(middleTime, million, 150) ||
                !Falls(middleTime, billion, 150) || Falls(GrowthDuration, billion, 150) ||
                !Falls(GrowthDuration, billion, 420))
                throw new Exception("Airflow failed time or momentum check");
            CheckCrowdedTable(lateTime, 64 * billion);
            Debug.Log($"TideChecks: 1M diameters {early:F2}/{middle:F2}/{late:F2}. Airflow, plateau, all six slots and uncapped returns OK");
        }

        private static void CheckBounce()
        {
            void Expect(float speed, float expected)
            {
                if (Mathf.Abs(speed - expected) > .001f)
                    throw new Exception($"Growth rebound {speed} != {expected}");
            }
            var table = new PinTable(17);
            var meta = new BallMeta();
            var m = new Marble { radius = 4, p = new Vector2(24, 60), v = Vector2.left * 200 };
            table.ResolveWalls(m, ref meta);
            Expect(m.v.x,75);
            foreach (float speed in new[] { 20f, 200f })
            {
                m.p = table.pins[0] - new Vector2(0,8.9f);
                m.v = new Vector2(0,speed);
                table.ResolvePins(m, ref meta);
                Expect(-m.v.y,speed == 20f ? 27.5f : 78f);
            }
            m.p = Slots[0].tip - new Vector2(0,6f);
            m.v = new Vector2(0,150f);
            table.ResolveCapsules(m, ref meta);
            Expect(-m.v.y,100f);
            m.p = Slots[0].tip + new Vector2(6f,25f);
            m.v = Vector2.left * 200f;
            table.ResolveCapsules(m, ref meta);
            Expect(m.v.x,72f);
            m.p = new Vector2(74,80);
            m.v = Vector2.right * 100;
            var other = new Marble { radius = 4, p = new Vector2(81,80), v = Vector2.left * 100 };
            table.balls.Add(m);
            table.balls.Add(other);
            table.ResolveBallCollisions();
            Expect(other.v.x-m.v.x,85f);
        }

        private static void CheckSkillDelay()
        {
            const float dt = 1f/120;
            int[] Run(bool eliminate)
            {
                var table = new PinTable(73) { _initialPending = 0 };
                table._queue.Clear();
                int[] cast = new int[belt.Length];
                int step = 0, lands = 0, deaths = 0;
                table.Landed = flight => ++lands;
                table.Redeem = (team,skill,amount,point,death) =>
                {
                    if (death)
                    {
                        if (!eliminate || team != 0 || step != 0 || skill != Skill.Orb ||
                            amount != 1024 + 1028 + 2*BaseValue || ++deaths != 1)
                            throw new Exception("Unpaid skills lost or counted twice on elimination");
                        return;
                    }
                    int slot = (int)amount - 1024;
                    if (slot < 0 || slot >= belt.Length || team != slot%4 || skill != belt[slot] ||
                        cast[slot] != 0 || step < 120 || step > 240 || (eliminate && team == 0))
                        throw new Exception("Wrong delay, duplicate payment or changed belt result");
                    cast[slot] = step;
                };
                // Land in every slot in a single step. The belt moves past
                // the second landing point before even the shortest delay.
                for (int slot = 0; slot < belt.Length; ++slot)
                {
                    table.SpawnMarble(slot%4,1024+slot);
                    Marble m = table.balls[slot];
                    m.p = new Vector2(BeltOrigin + slot*BeltSpacing + (slot == 1 ? 2f : 26f), BottomFloor-m.radius);
                    m.v = new Vector2(0,100);
                }
                table.Step(dt);
                if (lands != belt.Length || table.Flights.Count != lands || table._queue.Count != lands)
                    throw new Exception("Belt effects or replacement marbles delayed until casting");
                if (eliminate) table.Kill(0);
                table.Step(0);
                if (table.Progress(table.Flights[0]) != 0) throw new Exception("Transfer advanced during pause");
                for (step = 1; step <= 241; ++step) table.Step(dt);
                if (table.Flights.Count != 0 || deaths != (eliminate ? 1 : 0))
                    throw new Exception("Skill still pending after four seconds");
                for (int slot = 0; slot < belt.Length; ++slot)
                    if (cast[slot] == 0 && !(eliminate && slot%4 == 0))
                        throw new Exception("Missed a skill");
                return cast;
            }
            int[] a = Run(false), b = Run(false);
            Run(true);
            if (Array.TrueForAll(a, x => x == a[0]))
                throw new Exception("Skills must have independent 2–4 second delays");
            for (int slot = 0; slot < a.Length; ++slot)
                if (a[slot] != b[slot]) throw new Exception("Replay changed skill timing");
            Debug.Log($"TideChecks: six simultaneous skills after {string.Join("/",a)} table steps at 60 steps/s. Replays, cancellation, gravity and rebounds OK");
        }

        private static void CheckCrowdedTable(float time, double value)
        {
            float opening = Slots[3].left - Slots[2].right - 2 * DividerRadius;
            if (opening < 4 * (2 * MaxRadius))
                throw new Exception("Chute too narrow for four large marbles");

            // Simulate two dozen heavy returns in a row. Each must reach the
            // belt and be replaced, even if it enters a multiplier first.
            const int count = 24;
            var table = new PinTable(17) { _elapsed = time, _initialPending = 0 };
            table._queue.Clear();
            for (int i = 0; i < count; ++i) table.EnqueueLaunch(i % TeamCount, value);
            int paid = 0;
            table.Redeem = (team, skill, amount, point, death) =>
            {
                if (amount >= value && !death) ++paid;
            };
            int steps = 0;
            while (paid < count && steps < 90 * 120 * TideGame.BasePace)
            {
                table.Step(1f / 120f);
                ++steps;
            }
            if (paid != count || table.balls.Count + table.pipes.Count + table._queue.Count != count)
                throw new Exception("Crowded table blocked or lost a marble");
            Debug.Log($"TideChecks: {paid} large marbles landed and cast in {steps / (120 * TideGame.BasePace):F1}s");
        }
    }
}
#endif
