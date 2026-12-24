using System;
using System.IO;
using UnityEngine;
using UnityEditor;
using Tide;

public static class TideChecks
{
    [MenuItem("StarTide/Match Check")]
    public static void Match()
    {
        Pins();
        ProjectileCheck.Run();
        BalanceCheck.Run();
    }

    [MenuItem("StarTide/Tournament")]
    public static void Tournament()
    {
        Directory.CreateDirectory("Captures");
        File.WriteAllText("Captures/tournament.csv","seed,seconds,winner,alive,redemptionCount,deathrattles,max,skillCounts\n");
        int seed=0;
        void Run(){
            if (++seed==20) EditorApplication.update-=Run;
            var pins=new PinTable(seed);
            var battle=new Battle(seed);
            battle.BeginOpening();
            battle.Killed=pins.Kill; battle.Bonus=pins.Bonus;
            battle.SuspendForRevive=pins.SuspendForRevive;
            battle.ResumeAfterRevive=pins.ResumeAfterRevive;
            int count=0,deathrattles=0;double max=0;
            var kinds=new int[5];
            pins.Redeem=(t,s,x,p,deathrattle)=>{
                count++;if(deathrattle)deathrattles++;max=Math.Max(max,x);kinds[(int)s]++;
                battle.Redeem(t,s,x,p,deathrattle);
            };
            for(int f=0;f<60*1520 && battle.winner<0;f++){
                pins.Step(1f/120);pins.Step(1f/120);
                battle.Step(1f/60);
            }
            int alive=0;
            foreach(var b in battle.bases){
                if(b.alive)alive++;
                if(double.IsNaN(b.shield+b.hp+b.ammo+b.share))throw new Exception("bad base state in seed "+seed);
            }
            File.AppendAllText("Captures/tournament.csv",FormattableString.Invariant($"{seed},{battle.winnerAt / TideGame.BasePace:F2},{battle.winner},{alive},{count},{deathrattles},{max},{string.Join("/",kinds)}\n"));
        }
        EditorApplication.update+=Run;
    }

    [MenuItem("StarTide/Territory Check")]
    public static void Fluid()
    {
        Directory.CreateDirectory("Captures");
        var battle = new Battle(6);
        using var field = new StarFluid();
        for (int i = 0; i < 750; i++)
        {
            if (i == 60) battle.Redeem(0, Skill.Storm, 16777216, Vector2.zero, false);
            battle.Step(1f/60);
            if (i != 150 && i != 749) continue;
            var previous = RenderTexture.active;
            var surface = (RenderTexture)field.Render(battle);
            var frame = new Texture2D(surface.width, surface.height, TextureFormat.RGB24, false);
            try
            {
                RenderTexture.active = surface;
                frame.ReadPixels(new Rect(0,0,surface.width,surface.height),0,0);
                File.WriteAllBytes("Captures/Territory"+i+".png",frame.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = previous;
                UnityEngine.Object.DestroyImmediate(frame);
            }
        }
        Debug.Log("TideChecks: territory readbacks completed");
    }

    [MenuItem("StarTide/Physics Check")]
    public static void Pins()
    {
        var table=new PinTable(17);
        int[] hits=new int[5], teams=new int[4];
        double max=0;
        int tick=0,first=-1;
        table.Redeem=(team,skill,x,p,_)=>{
            if(first<0)first=tick;
            hits[(int)skill]++; teams[team]++;max=Math.Max(max,x);
        };
        for(;tick<120*1350;tick++) {
            table.Step(1f/120);
            foreach(var b in table.balls)
                if(!(b.p.x>0 && b.p.x<372 && b.p.y>=0 && b.p.y<445)) throw new Exception("Out of range "+b.p);
        }
        Debug.Log("TideChecks: payouts="+string.Join(",",hits)+" per team="+string.Join(",",teams)+" first="+first/120f+" max="+max);
        if(Array.Exists(hits,x=>x==0)||Array.Exists(teams,x=>x==0))throw new Exception("Missing payouts");
    }
}
