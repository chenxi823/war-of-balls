#if UNITY_EDITOR
using System;
using UnityEngine;

namespace Tide
{
    public sealed partial class PinTable
    {
        public static void CheckLabPin()
        {
            const float dt = 1f / 120f;
            void Check(bool ok, string failure)
            {
                if (!ok) throw new Exception("Lab pin table: " + failure);
            }

            var lab = new LabRules();
            foreach (var team in lab.teams) team.balls = 0;
            var r = lab.teams[0];
            r.balls = 1;
            r.start = 64;
            r.independent = true;
            r.interval = 0;
            r.outer = 5;
            r.crit = r.split = 1;
            r.critFactor = 3;
            r.combo = 2;
            var table = new PinTable(17, lab) { GrowthFactor = _ => 1.5 };
            void Capture()
            {
                table.Step(dt);
                var m = table.balls[0];
                m.p = Slots[0].mouth;
                m.v = Vector2.zero;
                table.Step(dt);
            }
            Capture();
            Check(table.pipes.Count == 1 && table.pipes[0].value == 1440 &&
                  table._queue.Count == 1 && table._queue[0].value == 1440 &&
                  table._queue[0].track.Mass == 128, "split / critical / independent size");
            r.split = 0;
            Capture();
            Check(table.pipes.Count == 2 && table.pipes[1].value == 64800, "combo lost across launch");
            Check(table.SuspendForRevive(0) == 66240, "missed pipe during revive");
            table.ResumeAfterRevive(0);
            Check(table.SuspendForRevive(0) == 128, "second revive lost original population");
            table.ResumeAfterRevive(0);
            table.Bonus(0);
            table.Transfer(0, 1);
            table.Kill(0);
            Check(table.SuspendForRevive(1) == 192, "loot / upgrade");

            lab.belt0 = lab.belt1 = lab.belt2 = lab.belt3 = lab.belt4 = lab.belt5 = (int)Skill.Orb;
            lab.beltSpeed = -50;
            r.balls = 0;
            r.delayMin = r.delayMax = r.stormWeight = 0;
            r.allSkills = true;
            r.repeats = 3;
            r.inherit = .5f;
            table = new PinTable(33, lab);
            table.Step(dt);
            Check(table.offset > 320 && float.IsPositiveInfinity(table.BeltShuffleAge), "reverse start");
            for (int i = 0; i < 100; i++) table.Step(dt);
            Check(table.BeltShuffleAge < .2f && Array.TrueForAll(table._belt, s => s == Skill.Orb),
                "single-skill shuffle");
            int[] payouts = new int[5];
            table.Redeem = (team, skill, amount, pos, death) => ++payouts[(int)skill];
            table.Bonus(0);
            table.Step(dt);
            var ball = table.balls[0];
            ball.p = new Vector2(50, BottomFloor - ball.radius);
            ball.v = new Vector2(0, 100);
            ball.value = 4096;
            table.Step(dt);
            Check(string.Join(",", payouts) == "0,3,3,3,3" && table.Flights.Count == 0 &&
                  table._queue[0].value == 2048, "instant multi-cast / disabled skill / inheritance");
            r.gunWeight = r.shieldWeight = r.orbWeight = r.snipeWeight = 0;
            Check((int)PickLabSkill(r, table._labRng) < 0, "all weights disabled");

            var rapid = new LabRules();
            foreach (var team in rapid.teams) { team.balls=0; team.gravity=team.wind=0; }
            var pulse = rapid.teams[0];
            pulse.balls=2; pulse.interval=60;
            foreach (float interval in new[]{.125f, .005f, .00000001f})
            {
                pulse.autoSeconds=interval;
                table = new PinTable(17, rapid);
                for (int i=0; i<60; ++i) table.Step(1f/120);
                double expected = interval==.125f ? 4096 : interval==.005f ? 16*Math.Pow(2,200) : LabRules.Maximum;
                Check(table.balls[0].value==expected && table._queue[0].value==expected,
                    "partial and sub-frame automatic growth periods");
            }

            foreach (var team in lab.teams)
            {
                team.balls = MaxPerTeam;
                team.start = team.autoFactor = LabRules.Maximum;
                team.autoSeconds = .01f;
                team.interval = team.gravity = 0;
                team.fixedSize = true;
                team.collide = false;
            }
            table = new PinTable(12, lab);
            for (int i = 0; i < MaxMoving + 1; i++)
            {
                table.Bonus(i % TeamCount);
                table.Step(dt);
            }
            Check(table.balls.Count == MaxMoving && table._queue.Count == TeamCount * MaxPerTeam - MaxMoving &&
                  table.balls.TrueForAll(m => m.value == LabRules.Maximum), "population / growth limit");
            r.collide = true;
            r.merge = 2;
            table.balls[4].p = table.balls[0].p;
            table.ResolveBallCollisions();
            Check(table._population[0] < MaxPerTeam && table.balls[0].value == LabRules.Maximum,
                "merge did not release its population slot or exceeded numeric limits");
            Debug.Log("TideChecks: laboratory marble growth, transfer, revives, belt and limits OK");
        }
    }
}
#endif
