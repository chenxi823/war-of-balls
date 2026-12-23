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
                table.SpawnMarble(0, value, false, true);
                return table;
            }

            float Diameter(double time) => Range(time, million).balls[0].radius * 2;
            float early = Diameter(0), middle = Diameter(300), late = Diameter(600);
            if (early <= Slots[2].Clearance || middle > Slots[1].Clearance ||
                middle <= Slots[0].Clearance || late > Slots[0].Clearance ||
                2 * MaxRadius >= 2 * CushionHalfWidth || 2 * MaxRadius <= Slots[2].Clearance)
                throw new Exception("Marble size does not match physical slot clearances");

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
                if (table.balls.Count != 1 || table.balls[0].value != expected)
                    throw new Exception("Return pipe lost value at slot " + index);
            }

            for (int side = 0; side < 2; ++side)
            {
                ThroughSlot(side == 0 ? 0 : 5, 600, million);
                ThroughSlot(side == 0 ? 1 : 4, 300, million);
                ThroughSlot(side == 0 ? 2 : 3, 1380, billion);
            }

            bool Falls(double time, float speed)
            {
                var table = Range(time, million);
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
            if (!Falls(0, 150) || Falls(600, 150) || !Falls(600, 420))
                throw new Exception("Airflow failed time or momentum check");
            Debug.Log($"TideChecks: 1M diameters {early:F2}/{middle:F2}/{late:F2}. Airflow, all six slots and uncapped 1B return OK");
        }
    }
}
#endif
