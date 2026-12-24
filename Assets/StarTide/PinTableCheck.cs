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
                Mathf.Abs(moving.v.y / dt - 250f) > .001f)
                throw new Exception("In-flight resizing or growth marble gravity failed");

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
            Debug.Log($"TideChecks: {paid} large marbles reached the skill belt in {steps / (120 * TideGame.BasePace):F1}s");
        }
    }
}
#endif
