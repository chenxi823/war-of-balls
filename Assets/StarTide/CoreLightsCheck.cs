#if UNITY_EDITOR
using System;
using System.Linq;
using UnityEngine;

namespace Tide
{
    public sealed partial class Battle
    {
        internal static void CheckCoreLights()
        {
            const float dt = 1f/60;
            const int ticksPerSecond = (int)(60 * TideGame.BasePace);
            var match = new Battle(17, new Balance { ammo = 0 });
            var table = new PinTable(17);
            match.Bonus = table.Bonus;
            void Require(bool ok, string reason)
            {
                if (!ok) throw new InvalidOperationException("Core lights: " + reason);
            }
            Require(match._area[0] == match.cells.Count(c => (c & 7) == 0), "initial coverage");
            var paint = new Shot { team = 0, skill = Skill.Storm, energy = 1e9 };
            for (int i = 1; i < match.cells.Length; ++i) match.Visit(i, paint, 1u, 0);
            Require(match._area[0] == 1, "one neutral corner");
            for (int i = 0; i < 600 * ticksPerSecond; ++i) match.Step(dt);
            Require(!match.MapFull && match.lightPoints.Count == 0 &&
                match.bases.All(b => b.ammo == 0 && b.lights == 0 && b.bonus == 0), "early or random reward");
            match.Visit(0, paint, 1u, 0);
            Require(match.MapFull, "last cell did not unlock lights");
            var red = match.bases[0];
            for (int i = 1; i <= 120 * ticksPerSecond; ++i)
            {
                match.Step(dt);
                if (i == ticksPerSecond/2)
                    Require(red.lights == 0 && match.lightPoints.Count == 25 &&
                        match.lightPoints.All(p => p.team == 0 && p.delay >= .5f && p.delay <= 1.5f &&
                            p.Position(red.p) == p.origin), "spawn location or delay");
                if (i % ticksPerSecond == 0)
                    Require(red.lights + match.lightPoints.Count == 50*i/ticksPerSecond, "spawn rate");
            }
            Require(red.bonus == 0 && red.lights < 6000, "credited before arrival");

            // All previously emitted points still belong to red, while all
            // new ones belong to green. The 6000th arrival adds one 16.
            paint.team = 1;
            for (int i = 0; i < match.cells.Length; ++i) match.Visit(i, paint, 2u, 0);
            for (int i = 0; i < 4*ticksPerSecond; ++i) match.Step(dt);
            Require(red.bonus == 1 && red.lights == 0 && red.ammo == 0 &&
                match.bases[1].lights + match.lightPoints.Count == 200, "recapture or level cost");
            double sum = 0;
            table.Redeem = (team, skill, amount, hit, death) => { if (death && team == 0) sum += amount; };
            table.Kill(0);
            Require(sum == 4 * 16, "extra marble was missing or duplicated");

            var green = match.bases[1];
            for (int i = 1; i < 4; ++i) match.bases[i].reviveUsed = true;
            green.lights = 5999;
            green.hp = 0;
            for (int i = 0; i < 4*ticksPerSecond; ++i) match.Step(dt);
            Require(!green.alive && green.lights == 5999 && green.bonus == 0, "eliminated team credited");
            match.bases[2].hp = match.bases[3].hp = 0;
            match.Step(dt);
            Require(match.winner == 0 && match.lightPoints.Count == 0, "end-of-match cleanup");
            Debug.Log("TideChecks: last tile, 6000 lights in 120s, delayed arrival, recapture, +1 marble, elimination OK");
        }
    }
}
#endif
