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
            giant.p = new Vector2(CenterX + CushionHalfWidth * .5f, (CushionTop + CushionBottom) * .5f);
            giant.v = Vector2.zero;
            heavy.ApplyAirCushion(giant, 1f, dt);
            Vector2 normalWind = giant.v;
            giant.radius += .001f;
            if (!giant.IsHeavy) throw new Exception("A marble wider than the clear opening needs the heavy effect");
            giant.v = Vector2.zero;
            heavy.ApplyAirCushion(giant, 1f, dt);
            if (normalWind.y >= 0 || Mathf.Abs(giant.v.y / normalWind.y - .85f) > .0001f ||
                giant.v.x != normalWind.x)
                throw new Exception("Heavy marbles need 15% less upward lift with unchanged lateral drift");

            // At half width and half depth the old jet swept sideways at .14
            // of its lift. The exact centre must also move a stationary ball.
            float impulse = 820f * (1f - .22f * .25f) * dt;
            if (Mathf.Abs(normalWind.y + .9f * impulse) > .001f || normalWind.x <= .14f * impulse)
                throw new Exception("Expected less lift and more outward airflow");
            giant.p.x = CenterX - CushionHalfWidth * .5f;
            giant.v = Vector2.zero;
            heavy.ApplyAirCushion(giant, 1f, dt);
            if (Mathf.Abs(giant.v.x + normalWind.x) > .001f)
                throw new Exception("Left and right airflow must be symmetric");
            var jet = Range(GrowthDuration, BaseValue);
            var centred = jet.balls[0];
            centred.p = new Vector2(CenterX, 235);
            centred.v = Vector2.zero;
            for (int i = 0; i < 60; ++i) jet.Step(dt);
            if (Mathf.Abs(centred.p.x - CenterX) < 2 * centred.radius)
                throw new Exception("Marble bouncing vertically in the centre of the jet");

            foreach (float side in new[] { -1f, 1f })
            {
                var launcher = new PinTable(19) { _launcherPhase = side * Mathf.PI / 2 - LauncherOmega * dt };
                launcher._queue.Clear();
                launcher.Step(dt);
                launcher.SpawnMarble(0, BaseValue);
                Vector2 v = launcher.balls[0].v;
                if (Mathf.Abs(launcher.angle - side * 65f) > .001f ||
                    Mathf.Abs(Mathf.Atan2(v.x, v.y) * Mathf.Rad2Deg - launcher.angle) > .001f)
                    throw new Exception("Launcher arc and firing direction must reach both 65 degree limits");
            }
            CheckBounce();
            CheckBeltShuffle();
            CheckSkillDelay();
            CheckReviveMarbles();

            Vector2 Approach(int index, float height)
            {
                var slot = Slots[index];
                float rail = index == 0 ? -DividerRadius/2 : index == 5 ? DividerRadius/2 : 0;
                return new Vector2(slot.mouth.x + rail, slot.tip.y - height);
            }

            void ThroughSlot(int index, double time, double value)
            {
                var table = Range(time, value);
                var slot = Slots[index];
                var ball = table.balls[0];
                ball.p = Approach(index, 12);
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

            // A fast marble just over the limit used to slide between the rails
            // and sit on the floor, too wide to trigger the multiplier.
            void RejectOversize(int index, double time, double value)
            {
                var table = Range(time, value);
                var slot = Slots[index];
                var ball = table.balls[0];
                if (2 * ball.radius <= slot.Clearance) throw new Exception("Expected an oversized marble");
                ball.p = Approach(index, 16);
                ball.v = new Vector2(0, 310);
                for (int i = 0; i < 60; ++i)
                {
                    table.Step(dt);
                    if (ball.p.y > slot.tip.y || table.pipes.Count != 0 || ball.value != value)
                        throw new Exception("Oversized marble entered slot " + index);
                    if (ball.v.y < 0 && ball.p.y < slot.tip.y - ball.radius) return;
                }
                throw new Exception("Oversized marble stuck at slot " + index);
            }

            // The wall and the outside of the ×8 cap used to keep trading
            // hits indefinitely, even for a marble just narrow enough to fit.
            void CheckOuterCorner(int index, double value, bool fits)
            {
                var table = Range(120, value);
                var ball = table.balls[0];
                var slot = Slots[index];
                float inward = index == 0 ? 1f : -1f;
                if (slot.Fits(ball.radius) != fits) throw new Exception("Wrong corner test diameter");
                ball.p = new Vector2(slot.outerFoot.x + inward * (ball.radius + 6), slot.tip.y - 21);
                ball.v = new Vector2(-180 * inward, 150);
                for (int i = 0; i < 60; ++i)
                {
                    table.Step(dt);
                    if (table.pipes.Count != 0)
                    {
                        if (!fits || table.pipes[0].slot != index || table.pipes[0].value != value * 8)
                            throw new Exception("Invalid corner payout");
                        return;
                    }
                    if (!fits && (ball.p.x - slot.tip.x) * inward > 0 && ball.p.y < slot.tip.y - ball.radius)
                        return;
                }
                throw new Exception("Marble trapped between wall and ×8 divider at slot " + index);
            }

            for (int side = 0; side < 2; ++side)
            {
                CheckOuterCorner(side == 0 ? 0 : 5, million, true);
                CheckOuterCorner(side == 0 ? 0 : 5, 64 * million, false);
                RejectOversize(side == 0 ? 1 : 4, 315, 128 * million);
                RejectOversize(side == 0 ? 0 : 5, 60, million);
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
            var tilted = ObstacleRebound(new Vector2(60, -80));
            Expect(tilted.magnitude, 80f);
            if (tilted.x <= 60 || tilted.y >= 0) throw new Exception("Expected an outward rebound");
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
                Expect(-m.v.y,(speed == 20f ? 27.5f : 78f) * .8f * .65f);
                if (Mathf.Abs(m.v.x) < -m.v.y) throw new Exception("Pin bounced straight up");
            }
            m.p = table.pins[0] + new Vector2(8.9f,0);
            m.v = Vector2.left * 200;
            table.ResolvePins(m, ref meta);
            Expect(m.v.x,62.4f);
            m.p = table.pins[10] - new Vector2(0,8.9f);
            m.v = new Vector2(0,200);
            table.ResolvePins(m, ref meta);
            Expect(-m.v.y,78);
            m.p = Slots[0].tip - new Vector2(0,6f);
            m.v = new Vector2(0,150f);
            table.ResolveCapsules(m, ref meta);
            Expect(-m.v.y,52f);
            if (Mathf.Abs(m.v.x) < -m.v.y) throw new Exception("Divider bounced straight up");
            m.p = Slots[0].tip + new Vector2(6f,25f);
            m.v = Vector2.left * 200f;
            table.ResolveCapsules(m, ref meta);
            Expect(m.v.x,57.6f);
            m.p = new Vector2(74,80);
            m.v = Vector2.right * 100;
            var other = new Marble { radius = 4, p = new Vector2(81,80), v = Vector2.left * 100 };
            table.balls.Add(m);
            table.balls.Add(other);
            table.ResolveBallCollisions();
            Expect(other.v.x-m.v.x,85f);
        }

        private static void CheckBeltShuffle()
        {
            const float dt = 1f/120;
            var table = new PinTable(17);
            var replay = new PinTable(17);
            table._queue.Clear();
            replay._queue.Clear();
            var previous = (Skill[])table._belt.Clone();
            var copies = new int[5];
            var counts = new int[5];
            if (table.DoubledSkill != Skill.Storm || !float.IsPositiveInfinity(table.BeltShuffleAge))
                throw new Exception("Opening belt must have two storms and no shuffle effect");

            for (int lap = 0; lap < 64; ++lap)
            {
                // Step a full lap, then exercise the boundary directly on subsequent laps.
                if (lap > 0) table.offset = replay.offset = BeltPeriod - BeltSpeed*dt*.5f;
                int ticks = 0;
                do
                {
                    if (++ticks > 4900) throw new Exception("Belt did not complete a lap");
                    table.Step(dt);
                    replay.Step(dt);
                } while (table.BeltShuffleAge != 0);
                if (lap == 0 && Mathf.Abs(ticks*dt/TideGame.BasePace - 80.5f) > .03f)
                    throw new Exception("Unexpected skill belt speed");

                ++copies[(int)table.DoubledSkill];
                Array.Clear(counts,0,counts.Length);
                for (int i = 0; i < previous.Length; ++i)
                {
                    Skill tile = table.Belt[i];
                    if (tile == previous[i] || tile != replay.Belt[i] ||
                        tile != table.SkillAt(BeltOrigin + (i+.5f)*BeltSpacing + table.offset))
                        throw new Exception("Unchanged tile, replay mismatch or wrong landing on shuffle");
                    ++counts[(int)tile];
                }
                string oldOrder = string.Join(",", previous);
                if ((oldOrder + "," + oldOrder).Contains(string.Join(",", table.Belt)))
                    throw new Exception("Belt only rotated instead of shuffling");
                for (int i = 0; i < counts.Length; ++i)
                    if (counts[i] != (i == (int)table.DoubledSkill ? 2 : 1))
                        throw new Exception("Expected one doubled skill and four single skills");
                table._belt.CopyTo(previous, 0);
                table.Step(0);
                if (table.BeltShuffleAge != 0) throw new Exception("Shuffle advanced while paused");
                // Unrelated marble and skill timing rolls must not affect the next shuffle.
                table._rng.Next();
                table._delayRng.Next();
            }
            if (Array.Exists(copies, n => n == 0)) throw new Exception("Missing doubled skill");
            Debug.Log($"TideChecks: 64 belt shuffles, copies {string.Join("/",copies)}, replay and landings OK");
        }

        private static void CheckSkillDelay()
        {
            var expected = new[] { Skill.Storm, Skill.Gun, Skill.Storm, Skill.Orb, Skill.Snipe, Skill.Shield };
            const float dt = 1f/120;
            int[] Run(bool eliminate)
            {
                // Wrap on the second step, while all six original skills are in flight.
                var table = new PinTable(73) { _initialPending = 0, offset = BeltPeriod - 1.5f*BeltSpeed*dt };
                var belt = table._belt;
                if (belt.Length != expected.Length) throw new Exception("Expected six skill tiles");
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
                    if (slot < 0 || slot >= belt.Length || team != slot%4 || skill != expected[slot] ||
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
                // Only time the six original landings. A replacement can now
                // reach the belt while these skills are still in flight.
                table._launchTimer = 5f;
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

        private static void CheckReviveMarbles()
        {
            const float dt = 1f / 120;
            var opening = new PinTable(19);
            if (opening.SuspendForRevive(0) != 3 * BaseValue || opening.SuspendForRevive(1) != 3 * BaseValue ||
                opening._initialPending != 6 || opening._queue.Count != 6)
                throw new Exception("Simultaneous revives lost the opening queue");
            opening.Kill(1); // A time-limit decision can cancel a pending revive.
            opening.ResumeAfterRevive(1);
            opening.ResumeAfterRevive(0);
            if (opening._initialPending != 6 || opening._queue.Count != 9 ||
                opening._queue.Exists(q => q.team == 1) || opening._queue[6].team != 0)
                throw new Exception("Revive changed another team's launch order or revived a permanent loss");

            var table = new PinTable(73) { _initialPending = 0 };
            table._queue.Clear();
            int payouts = 0;
            table.Redeem = (team, skill, value, point, death) =>
            {
                if (!death || team != 0 || skill != Skill.Orb || value != 4 * BaseValue || ++payouts != 1)
                    throw new Exception("Revive leaked old marble values or repeated a skill");
            };
            void Place(int team, double value, Vector2 position)
            {
                table.SpawnMarble(team, value);
                var ball = table.balls[table.balls.Count - 1];
                ball.p = position;
                ball.v = Vector2.zero;
            }
            const double large = 1L << 36;
            Place(0, large, new Vector2(55, 60));
            Place(0, 128, Slots[0].mouth);
            Place(0, 4096, new Vector2(48, BottomFloor));
            Place(1, 64, Slots[5].mouth);
            table.Step(dt);
            table.EnqueueLaunch(0, 256);
            if (table.Flights.Count != 1 || table.pipes.Count != 2 || table._queue.Count != 2)
                throw new Exception("Missing pipe, flight or queue in revive fixture");
            // The 4096 has landed. Count its replacement 16, not the skill in flight.
            if (table.SuspendForRevive(0) != large + 128 * 8 + BaseValue + 256 ||
                table.balls.Count != 0 || table._queue.Count != 0 || table.Flights.Count != 0 ||
                table.pipes.Count != 1 || table.pipes[0].team != 1 || payouts != 0)
                throw new Exception("Wrong growth total or collateral loss during revive");
            table.Bonus(0);
            for (int i = 0; i < 120; ++i) table.Step(dt);
            if (table.balls.Count != 1 || table.balls[0].team != 1 || table.balls[0].value != 64 * 8)
                throw new Exception("Suspension blocked a live team or allowed a premature launch");
            table.ResumeAfterRevive(0);
            table.ResumeAfterRevive(0);
            if (table._queue.Count != 4 || table._queue.Exists(q => q.team != 0 || q.value != BaseValue))
                throw new Exception("Revive did not queue exactly one fresh 16 per marble");
            table.Step(dt);
            if (!table.balls.Exists(m => m.team == 0 && m.value == BaseValue && m.p.y < 65) ||
                table.SuspendForRevive(0) != 0)
                throw new Exception("Missing launcher restart or repeated revive");
            table.Kill(0);
            table.ResumeAfterRevive(0);
            if (payouts != 1 || table._queue.Count != 0 || table.balls.Exists(m => m.team == 0))
                throw new Exception("Second kill did not permanently remove the revived team");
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
