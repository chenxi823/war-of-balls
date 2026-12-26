#if UNITY_EDITOR
using System;
using UnityEngine;

namespace Tide
{
    public static class LabCheck
    {
        [UnityEditor.MenuItem("StarTide/Laboratory Check")]
        public static void Run()
        {
            PinTable.CheckLabPin();
            Battle.CheckLabCombat();
            Battle.CheckLabMatch();
            CheckSession();
            var rng = new System.Random(31);
            for (int i=0;i<25;i++)
            {
                var r=i<LabPresets.Names.Length ? LabPresets.Make(i) : LabPresets.Randomize(rng);
                if (i==24)
                {
                    r.teams[0].start=1e100;
                    r.teams[1].alliance=-1;
                    r.teams[2].alliance=0;
                    r.teams[3].alliance=1;
                    r.teams[2].gunCost=1d/8192;
                }
                string code=LabOption.Encode(r);
                if (!LabOption.Decode(code,out var restored) || code!=LabOption.Encode(restored))
                    throw new Exception("Lab preset round trip "+i);
                foreach (var option in LabOption.All)
                    for (int t=0;t<4;t++)
                        if (option.Read(restored,t)!=option.Read(r,t))
                            throw new Exception("Lab value changed "+i+" "+option.Key);
            }
            foreach (string code in new[]{"","STL1|wind=NaN","STL1|balls=0.5","STL1|x=17","STL1|ammo=Infinity",
                "STL1|belt1=99","STL1|orbLife=1e-60","STL1|limit=1e-500","STL1|gunRate=1|gunRate=0"})
                if (LabOption.Decode(code,out _)) throw new Exception("Lab accepted malformed preset "+code);
            var start=LabOption.Named["start"];
            string maximum="1"+new string('0',100);
            if (!start.TryParse(maximum,out double full) || full!=LabRules.Maximum ||
                start.TryParse(maximum+"0",out _) || start.TryParse(new string('0',LabOption.MaxInputLength)+"1",out _))
                throw new Exception("Lab long decimal entry");
            if (!start.TryParse("12.5T",out double n) || n!=12.5e12 ||
                !start.TryParse("1e20",out n) || n!=1e20 || start.TryParse("1e200",out _) ||
                !LabOption.Named["gunCost"].TryParse("1/2400",out n) || n!=1d/2400)
                throw new Exception("Lab number entry");
            var percent=LabOption.Named["inherit"];
            if (LabOption.Named["limit"].TryParse("1e-60",out _) ||
                LabOption.Named["gunRate"].TryParse("24%",out _) ||
                percent.TryParse("12%%",out _) || percent.TryParse("1\0",out _) ||
                !percent.TryParse("1/2%",out n) || n!=.005)
                throw new Exception("Lab input units or precision");
            CheckOptions();
            Debug.Log("TideChecks: Laboratory growth, combat, alliances, upgrades and preset checks passed");
        }

        static void CheckOptions()
        {
            var rules = new LabRules();
            var cost=LabOption.Named["gunCost"];
            foreach (double v in new[]{.002567466560875748,.0026446474466215106,1e-80,1d/2400})
                if (!cost.TryParse(cost.Editable(v),out double restored) || restored!=v)
                    throw new Exception("Ammunition cost changed on edit");
            foreach (var option in LabOption.All)
            {
                double last = double.NegativeInfinity;
                for (int i=0; i<=256; i++)
                {
                    option.Set(rules, 1, option.At(i/256d));
                    double v = option.Read(rules, 1);
                    if (v<last || string.IsNullOrEmpty(option.Display(v)))
                        throw new Exception("Lab slider " + option.Key);
                    last=v;
                    if (option.Discrete) continue;
                    string editable = option.Editable(v);
                    if (!option.TryParse(editable,out double entered))
                        throw new Exception("Lab unreadable input " + option.Key + " " + editable);
                    option.Set(rules, 1, entered);
                    if (option.Read(rules, 1)!=v)
                        throw new Exception("Lab edit drift " + option.Key + " " + editable);
                }
                for (int t=0; t<4; t++) option.Set(rules,t,t%2==0 ? option.spec.min : option.spec.max);
            }
            string code=LabOption.Encode(rules);
            if (!LabOption.Decode(code,out var copy) || code!=LabOption.Encode(copy))
                throw new Exception("Lab mixed minimum/maximum preset");
            Debug.Log($"TideChecks: {LabOption.All.Count} settings, 257 slider positions each and extreme preset OK");
        }

        static void CheckSession()
        {
            const float dt = 1f/60;
            Battle Start(LabRules rules, out PinTable table)
            {
                table = new PinTable(33, rules);
                var b = new Battle(33, new Balance(), rules) { Bonus=table.Bonus, Killed=table.Kill };
                table.Redeem = b.Redeem;
                return b;
            }
            var settings = new LabRules();
            foreach (var mode in new LabRules[] {null,new LabRules {limit=.033f}})
            {
                var check = new Battle(17,new Balance {limit=.016f},mode);
                check.Redeem(0,(Skill)(-1),100,default,false);
                check.Redeem(0,(Skill)5,100,default,false);
                check.Redeem(0,Skill.Orb,double.PositiveInfinity,default,false);
                check.Step(float.NaN);
                check.Step(float.MaxValue);
                check.Step(float.PositiveInfinity);
                if (check.tick!=0 || check.shots.Count!=0 || Array.Exists(check.bases[0].totals,v => v!=0))
                    throw new Exception("Invalid battle input changed state");
            }
            settings.teams[0].interval = 60;
            Start(settings, out var pins);
            for (int i=0; i<45; ++i) pins.Step(dt/2);
            for (int t=0; t<4; ++t)
                if (!pins.balls.Exists(m => m.team==t)) throw new Exception("Lab launch blocked by a slower team");

            var duel = new LabRules();
            duel.teams[0].alliance = duel.teams[3].alliance = -1;
            var battle = Start(duel, out pins);
            battle.effects = new BattleEffects();
            int bursts=0;
            battle.effects.Sound = e => { if (e.kind==BattleEffects.Kind.Convergence) ++bursts; };
            battle.BeginOpening();
            for (int i=0; i<80; ++i) { battle.Step(dt); battle.effects.Flush(battle.tick); }
            if (bursts!=1 || battle.OpeningLeader!=1 || battle.OpeningTeams!=6 || pins.Bonus(0))
                throw new Exception("Lab disabled team or opening convergence");

            foreach (bool enabled in new[]{false,true})
            {
                var rules = new LabRules();
                rules.teams[0].revives = 0;
                rules.teams[0].deathOrb = enabled;
                battle = Start(rules, out pins);
                var home = battle.bases[0];
                home.shield = home.hp = 0;
                battle.Step(dt);
                if (home.totals[(int)Skill.Orb]!=(enabled ? 48 : 0)) throw new Exception("Lab deathrattle toggle");
            }
            foreach (bool manual in new[]{false,true})
            {
                var rules = new LabRules {winMode=2, limit=.1f};
                rules.teams[2].start = 1e80;
                battle = Start(rules, out pins);
                battle.bases[0].totals[0] = 125;
                if (manual) battle.FinishLab();
                else for (int i=0; i<10; ++i) battle.Step(dt);
                if (battle.winner!=0 || Array.Exists(battle.bases[2].totals,v => v!=0))
                    throw new Exception("Lab score changed after settlement");
            }
            var rewards = new LabRules {lightRate=0};
            var red = rewards.teams[0];
            red.balls=127; red.levelBalls=3; red.lightsNeeded=1;
            battle = Start(rewards, out pins);
            for (int i=0; i<2; ++i)
            {
                battle.lightPoints.Add(new LightPoint {team=0});
                battle.Step(dt);
                var home = battle.bases[0];
                if (home.bonus!=i+1 || home.awardedMarbles!=1 || home.lastMarbleAward!=1-i)
                    throw new Exception("Lab marble cap reward count");
            }
            // Isolate clock drift without running projectiles for 49 minutes.
            var clock = new LabRules {limit=2960};
            foreach (var t in clock.teams) { t.ammo=0; t.decay=0; t.territory=0; t.defense=false; }
            battle = Start(clock, out pins);
            for (int i=0; i<88801 && battle.winner<0; ++i) battle.Step(dt);
            if (battle.tick!=88800 || battle.winner<0) throw new Exception("Lab long match timer drift");
            Debug.Log("TideChecks: lab launch, disabled teams, deathrattle, final scores, cap and long timer OK");
        }

        public static void Regression()
        {
            Run();
            ProjectileCheck.Run();
            Debug.Log("TideChecks: normal projectile checks passed");
        }
    }
}
#endif
