#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

namespace Tide
{
    public static class BalanceCheck
    {
        [UnityEditor.MenuItem("StarTide/Balance Check")]
        public static void Run()
        {
            const int count = 36;
            const float clockRate = 60f * TideGame.BasePace;
            Directory.CreateDirectory("Captures");
            var settings = Balance.Load();
            string[] rows = new string[count];
            var watch = System.Diagnostics.Stopwatch.StartNew();
            Parallel.For(0, count, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i =>
            {
                int seed = i+1;
                var table = new PinTable(seed);
                var match = new Battle(seed, settings);
                match.BeginOpening();
                int[] exits = new int[3];
                int firstBreak = 0, index = 0;
                int deathrattles = 0;
                float firstB = 0;
                double peakEarly = 0, peakMid = 0, peakLate = 0, biggestOrb = 0;
                match.Killed = t => { table.Kill(t); if (index < exits.Length) exits[index++] = match.tick; };
                match.Bonus = table.Bonus;
                match.SuspendForRevive = table.SuspendForRevive;
                match.ResumeAfterRevive = table.ResumeAfterRevive;
                using var log = seed == 6 ? new StreamWriter("Captures/balance-seed6.csv") : null;
                log?.WriteLine("seconds,team,skill,amount,deathrattle");
                table.Redeem = (team, skill, value, pos, deathrattle) =>
                {
                    log?.WriteLine(FormattableString.Invariant($"{match.tick / clockRate:F2},{team},{skill},{value},{deathrattle}"));
                    if (deathrattle)
                    {
                        ++deathrattles;
                        biggestOrb = Math.Max(biggestOrb, value);
                    }
                    match.Redeem(team, skill, value, pos, deathrattle);
                };
                for (int n = 0; n < 60 * 1510 && match.winner < 0; ++n)
                {
                    table.Step(1f/120);
                    table.Step(1f/120);
                    // A new high is reached at the multiplier, often long before
                    // it pays out. Never count an elimination sum as one marble.
                    float seconds = n / clockRate;
                    foreach (var pipe in table.pipes)
                    {
                        if (pipe.value >= 1e9 && firstB == 0) firstB = seconds;
                        if (seconds < 480) peakEarly = Math.Max(peakEarly, pipe.value);
                        if (seconds >= 840 && seconds < 960) peakMid = Math.Max(peakMid, pipe.value);
                        if (seconds >= 960) peakLate = Math.Max(peakLate, pipe.value);
                    }
                    match.Step(1f/60);
                    if (firstBreak == 0)
                        foreach (var b in match.bases) if (b.breaks > 0) { firstBreak = match.tick; break; }
                }
                // An interrupted revival at the time limit holds no unpaid
                // marbles and therefore cannot fire a final orb.
                if (match.winner < 0 || match.bases.Count(b => b.alive) != 1 || index != 3 ||
                    deathrattles > 3 || (deathrattles < 3 && match.time < settings.limit))
                    throw new Exception("Invalid winner in match " + seed);
                foreach (var b in match.bases)
                    if (double.IsNaN(b.shield+b.hp+b.ammo+b.share) || b.shield < 0 || b.share < 0 || b.share > 1)
                        throw new Exception("Invalid final state in match " + seed);
                rows[i] = FormattableString.Invariant($"{seed},{firstBreak / clockRate:F1},{exits[0] / clockRate:F1},{exits[1] / clockRate:F1},{match.tick / clockRate:F1},{match.winner},{match.time >= settings.limit},{firstB:F1},{peakEarly},{peakMid},{peakLate},{deathrattles},{biggestOrb}");
            });
            File.WriteAllLines("Captures/balance.csv", new[] {"seed,firstBreak,firstOut,secondOut,finish,winner,timeLimit,firstB,peak0to8min,peak14to16min,peakAfter16min,deathrattles,maxDeathrattle"}.Concat(rows));
            Debug.Log($"TideChecks: balanced matches ({watch.Elapsed.TotalSeconds:F1}s)\n" + string.Join("\n", rows));
        }
    }
}
#endif
