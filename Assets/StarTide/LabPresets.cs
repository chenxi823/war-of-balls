using System;

namespace Tide
{
    internal static class LabPresets
    {
        internal static readonly string[] Names = { "数值爆炸","亿万富翁","弹幕地狱","吞噬宇宙","玻璃大炮","永恒战争","弹珠洪流","黑洞危机","超级 BOSS","混沌模式" };
        internal static readonly string[] Details = {
            "碰钉翻倍 · 外槽 ×4096 · 物理独立", "每颗新球从 10 亿起步",
            "十倍射速 · 无限弹药 · 双倍风暴", "全大球 · 吞噬成长 · 同色合体",
            "薄盾重炮 · 一次生命", "无限复活 · 持续回盾 · 不限时",
            "每方 30 颗 · 快速升级", "引力大球吸收附近的敌弹",
            "红方百倍强化 · 其余三方结盟", "每 30 秒随机改变一条规则"
        };

        internal static LabRules Make(int index)
        {
            var r=new LabRules();
            if (index==3 || index==7)
            {
                r.belt0=r.belt1=r.belt2=r.belt3=r.belt4=r.belt5=(int)Skill.Orb;
                r.shuffle=false;
            }
            if (index==5) r.overtime=r.limit=0;
            if (index==6) { r.lightStart=0; r.lightRate=300; }
            if (index==9) r.chaos=30;
            foreach (LabTeam t in r.teams)
            {
                switch(index)
                {
                    case 0: t.independent=true; t.inner=16; t.middle=256; t.outer=4096; t.pinFactor=2; break;
                    case 1: t.start=1e9; break;
                    case 2: t.gunRate=360; t.infiniteAmmo=true; t.stormCount=1440; t.stormPower=2; break;
                    case 3: t.overrun=1.1f; t.absorb=1; t.orbMerge=true; t.orbLife=0; t.start=65536; break;
                    case 4: t.shield=5000; t.ammo=1e8; t.revives=0; break;
                    case 5: t.revives=-1; t.regen=1e6; t.decay=0; break;
                    case 6: t.balls=30; t.lightsNeeded=300; t.interval=.025f; break;
                    case 7: t.attraction=4; t.drain=1; t.orbSize=2; t.orbLife=120; t.start=1e6; t.orbPower=100; break;
                    case 8:
                        if (t.alliance==0) { t.shield*=100; t.ammo*=100; t.start*=100; }
                        else t.alliance=1;
                        break;
                }
            }
            return r;
        }

        // Sample playable ranges, leaving manual input free to go much further.
        internal static LabRules Randomize(Random rng)
        {
            var r=new LabRules();
            foreach (LabOption o in LabOption.All)
            {
                if (o.Key=="alliance") continue;
                double u=rng.NextDouble();
                double v=o.Key switch {
                    "limit"=>rng.Next(180,1801), "overtime"=>rng.Next(120,601), "chaos"=>rng.Next(2)*30,
                    "revives"=>rng.Next(4), "interval"=>.03+u*.3, "balls"=>rng.Next(1,16),
                    "beltSpeed"=>u*6-3,"rotation"=>u*10-5, "lightStart"=>rng.Next(61),
                    "delayMin"=>u*2,"delayMax"=>2+u*5,"gunRate"=>rng.Next(1,151),
                    "gunCost"=>.0001+u*.003, "repeats"=>rng.Next(1,4),"barrels"=>rng.Next(1,4),
                    "maxShield"=>Math.Pow(10,rng.Next(9,17)), "regen"=>Math.Pow(10,rng.Next(3,7)),
                    "pinFactor" or "combo" or "autoFactor"=>1+u*2, "gunTileCost" or "skillTileCost"=>1+u*16,
                    "stormPower" or "orbPower" or "snipePower" or "shieldPower" or "gunPower"=>.5+u*10,
                    "rim" or "size" or "territory" or "wind" or "bounce"=>.5+u*1.5,
                    "tileHeal"=>rng.Next(1000), "territoryAmmo" or "territoryShield"=>rng.Next(100000),
                    "inner" or "middle" or "outer" or "critFactor"=>Math.Pow(2,rng.Next(1,11)),
                    "allSkills"=>rng.Next(6)==0?1:0, "overrun"=>1+u*20, "orbSplit" or "split"=>u*.2,
                    _=>o.Discrete?rng.Next((int)o.spec.min,(int)o.spec.max+1):o.At(u)
                };
                o.Set(r,-1,v);
            }
            if (rng.Next(2)==0) { r.teams[2].alliance=1; r.teams[3].alliance=0; }
            return r;
        }

        // Only mutate settings consulted on every step or on the next cast.
        static readonly string[] Live = { "inner","outer","pinFactor","crit","gravity","wind","bounce",
            "gunRate","gunSpeed","rotation","defensePower","retention","overrun","attraction",
            "snipePower","stormPower","orbPower","shieldPower","orbSplit","spread","charge","beltSpeed" };
        internal static string Change(LabRules rules,Random rng)
        {
            var o=LabOption.Named[Live[rng.Next(Live.Length)]];
            double v=o.spec.max==LabRules.Maximum ? Math.Pow(2,rng.Next(1,11)):o.At(rng.NextDouble());
            if(o.Read(rules,0)==v) v=o.spec.min;
            o.Set(rules,-1,v);
            return "混沌变化    "+o.spec.label+"    "+o.Display(o.Read(rules,0));
        }
    }
}
