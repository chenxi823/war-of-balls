using System;
using System.IO;
using UnityEngine;
using UnityEditor;
using Tide;

public static class TideChecks
{
    [MenuItem("StarTide/Tournament")]
    public static void Tournament()
    {
        Directory.CreateDirectory("Captures");
        File.WriteAllText("Captures/tournament.csv","seed,seconds,winner,alive,redemptionCount,ghosts,max,skillCounts\n");
        int seed=0;
        void Run(){
            if (++seed==20) EditorApplication.update-=Run;
            var pins=new PinTable(seed);
            var battle=new Battle(seed);
            battle.Killed=pins.Kill; battle.Bonus=pins.Bonus;
            int count=0,ghosts=0;double max=0;
            var kinds=new int[5];
            pins.Redeem=(t,s,x,p,g)=>{
                count++;if(g)ghosts++;max=Math.Max(max,x);kinds[(int)s]++;
                battle.Redeem(t,s,x,p,g);
            };
            float finish=0;
            for(int f=0;f<60*1520;f++){
                pins.Step(1f/120);pins.Step(1f/120);
                battle.Step(1f/60);
                if(battle.winner>=0 && finish==0) finish=battle.time;
                if(finish>0 && battle.time>=finish+12)break;
            }
            int alive=0;
            foreach(var b in battle.bases){
                if(b.alive)alive++;
                if(double.IsNaN(b.shield+b.hp+b.ammo+b.share))throw new Exception("bad base state in seed "+seed);
            }
            File.AppendAllText("Captures/tournament.csv",FormattableString.Invariant($"{seed},{finish:F2},{battle.winner},{alive},{count},{ghosts},{max},{string.Join("/",kinds)}\n"));
        }
        EditorApplication.update+=Run;
    }

    [MenuItem("StarTide/Fluid Check")]
    public static void Fluid()
    {
        Directory.CreateDirectory("Captures");
        var sw = System.Diagnostics.Stopwatch.StartNew();
        using(var ink=new StarFluid(1024)) {
            for(int f=0;f<=750;f++) {
                float t=f/30f;
                for(int i=0;i<4;i++){
                    var s=new Vector2(i%2==0?1:-1,i<2?1:-1);
                    var p=Vector2.one*.5f-s*.37f;
                    float a=t*1.35f+i;
                    var d=new Vector2(Mathf.Cos(a),Mathf.Sin(a));
                    ink.Add(i,p+d*.04f,d*.29f,.078f,.5f);
                    if(t<5) ink.Add(i,p+s*t*.074f,s*.22f,.022f,.95f);
                }
                ink.Step(1f/30,t);
                if(f==150||f==750){
                    var previous=RenderTexture.active;
                    RenderTexture.active=ink.Image;
                    var shot=new Texture2D(1024,1024,TextureFormat.RGB24,false);
                    shot.ReadPixels(new Rect(0,0,1024,1024),0,0);
                    shot.Apply();
                    RenderTexture.active=previous;
                    File.WriteAllBytes("Captures/Ink"+f+".png",shot.EncodeToPNG());
                    UnityEngine.Object.DestroyImmediate(shot);
                }
            }
        }
        Debug.Log("TideChecks: GPU 750 frames & readbacks "+sw.ElapsedMilliseconds+"ms");
    }

    [MenuItem("StarTide/Physics Check")]
    public static void Pins()
    {
        var table=new PinTable(17);
        int[] hits=new int[5], teams=new int[4];
        double max=0;
        int tick=0,first=-1;
        table.Redeem=(team,skill,x,p,g)=>{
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
