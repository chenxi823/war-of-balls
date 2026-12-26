using System;
using System.Collections;
using UnityEngine;

namespace Tide
{
    public sealed partial class TideGame
    {
        // Four super-BOSS lanes with green firing over blue and yellow.
        // The short red strip is recaptured after the shot has passed.
        internal static IEnumerator BossProbe()
        {
            var g=_instance;
            g._labSession=LabPresets.Make(8);
            g.StartSession(17,0);
            g._speed=0;
            var b=g._battle;
            b.shots.Clear();
            foreach (var home in b.bases) home.ammo=0;
            const int size=Battle.GridSize;
            for (int y=260;y<760;y++)
            for (int x=0;x<size;x++)
                b.cells[y*size+x]=x<360?2u:x<520?3u:4u;
            b.Redeem(1,Skill.Snipe,12000000,default,false);
            var bolt=b.shots[0];
            bolt.age=0;
            bolt.dir=bolt.launchDir=Vector2.right;
            bolt.p=new Vector2(.20f,.5f);
            foreach(var p in bolt.members) p.p=bolt.p;
            // One straight ray lets us inspect both storm edges without
            // filling the test lanes with other pellets from the same wave.
            var team=b.lab.teams[1];
            team.stormCount=1;
            team.stormCurve=0;
            team.stormSpeed=3;
            b.Redeem(1,Skill.Storm,12000000,default,false);
            var wave=b.waves[0];
            wave.p=new Vector2(.258f-wave.startR,.41f);
            wave.members[0].p=new Vector2(.258f,.41f);
            team.orbSpeed=5;
            b.Redeem(1,Skill.Orb,12000000,default,false);
            var orb=b.shots[1];
            orb.p=new Vector2(.25f,.665f);
            orb.dir=Vector2.right;
            using var trails=new ParticleTrails();
            for(int i=0;i<34;i++)
            {
                if (i==24)
                    foreach (float x in new[]{.337f,.494f,.610f,.726f})
                        b.shots.Add(new Shot { team=1,skill=Skill.Gun,energy=12000000,dir=Vector2.right,
                            p=new Vector2(x-.11f,.315f),radius=Battle.GunRadius,speed=.66f,maxAge=float.PositiveInfinity });
                b.Step(BattleDt);
                g._arena.SampleParticles(b);
                trails.Sample(b);
            }
            if(b.shots.Count!=6 || b.waves.Count!=1 || Math.Abs(wave.energy-12000000)>.01 ||
                b.shots.Exists(s=>Math.Abs(s.energy-12000000)>.01)) PlayCheck.Fail("Allied passage spent energy");
            for (int y=260;y<760;y++)
            {
                for(int x=360;x<800;x++)
                {
                    uint cell=b.cells[y*size+x];
                    if ((cell&7u)!=(x<520?3u:4u)) { PlayCheck.Fail("Captured an ally"); yield break; }
                }
                Array.Fill(b.cells,1u,y*size+620,60);
            }
            CheckBossGround(g._territory,b);
            b.tick+=Battle.TrailPeriod;
            CheckBossGround(g._territory,b);
            b.tick-=Battle.TrailPeriod;
            var surface=(RenderTexture)trails.Composite(b,Texture2D.blackTexture,g._territory.Cells);
            void CheckBeam(string name,float y,int height,int threshold,float a,float z,float c,float d,float e,float f)
            {
                var pix=ReadBand(surface,(int)(y*surface.height)-height/2,height);
                int Lit(float from,float to)
                {
                    int n=0;
                    for(int row=0;row<height;row++)
                    for(int x=(int)(from*surface.width);x<to*surface.width;x++)
                        if(pix[row*surface.width+x].g>threshold) n++;
                    return n;
                }
                int own=Lit(a,z),blue=Lit(c,d),yellow=Lit(e,f),enemy=Lit(.63f,.67f);
                Debug.Log($"QA boss {name} pixels own={own} blue={blue} yellow={yellow} recaptured={enemy}");
                if(own<12 || blue<12 || yellow<12 || enemy!=0) PlayCheck.Fail(name+" ribbon visibility");
            }
            CheckBeam("sniper",.5f,80,40,.26f,.35f,.37f,.51f,.53f,.61f);
            CheckBeam("gun",.315f,30,16,.28f,.31f,.44f,.47f,.55f,.58f);

            // Render identical small values on both tables. No simulation
            // advances between readbacks, so the same pixels should be lit.
            var lab=g._table;
            var control=new PinTable(17);
            for(int i=0;i<8;i++)
            {
                var point=new Vector2(50+38*i,105);
                var ball=new Marble { team=i%4, p=point, old=point, radius=Mathf.Max(3.55f,2.67f+.576f*i), value=16<<i };
                lab.balls.Add(ball);
                control.balls.Add(ball);
            }
            yield return new WaitForSecondsRealtime(.55f);
            var end=new WaitForEndOfFrame();
            yield return end;
            MatchViewport(out float fit,out var origin);
            ComputeViewport(out float scale,out float ox,out float oy);
            var pos=new Vector2(ox,oy)+(origin+new Vector2(40,96)*fit)*scale;
            int w=(int)(292*fit*scale), h=(int)(18*fit*scale);
            var patch=new Texture2D(w,h,TextureFormat.RGB24,false);
            Color32[] Labels()
            {
                patch.ReadPixels(new Rect((int)pos.x,Screen.height-(int)pos.y-h,w,h),0,0);
                return patch.GetPixels32();
            }
            var experiment=Labels();
            g._table=control;
            yield return end;
            var original=Labels();
            g._table=lab;
            Destroy(patch);
            int dark=0;
            for(int i=0;i<original.Length;i++)
            {
                var a=original[i];
                var c=experiment[i];
                if(a.r+a.g+a.b>c.r+c.g+c.b+80) dark++;
            }
            Debug.Log($"QA boss small label darkened pixels={dark}");
            if(dark>4) PlayCheck.Fail("Lab labels darkened small marbles");
            PlayCheck.controlsComplete=true;
        }

        static Color32[] ReadBand(RenderTexture surface,int top,int height)
        {
            var strip=new Texture2D(surface.width,height,TextureFormat.RGB24,false);
            var prev=RenderTexture.active;
            try
            {
                RenderTexture.active=surface;
                strip.ReadPixels(new Rect(0,surface.height-top-height,surface.width,height),0,0);
                return strip.GetPixels32();
            }
            finally { RenderTexture.active=prev; Destroy(strip); }
        }

        static void CheckBossGround(StarFluid field,Battle battle)
        {
            // Subtract the same terrain without marks, so yellow or blue land
            // alone cannot pass for a green projectile's glow.
            var blank=new Battle(17,new Balance(),battle.lab){ tick=battle.tick,time=battle.time };
            for(int i=0;i<battle.cells.Length;i++) blank.cells[i]=battle.cells[i]&7u;
            const int top=280,height=460;
            var empty=ReadBand((RenderTexture)field.Render(blank),top,height);
            var lit=ReadBand((RenderTexture)field.Render(battle),top,height);
            int Green(int y,int from,int to)
            {
                int n=0;
                for(int row=y-14;row<y+14;row++)
                for(int col=from;col<to;col++)
                {
                    int i=(height+top-1-row)*Battle.GridSize+col;
                    if(lit[i].g>empty[i].g+5) n++;
                }
                return n;
            }
            void Check(string name,int y)
            {
                int own=Green(y,280,315),blue=Green(y,440,470),yellow=Green(y,550,580),red=Green(y,630,670);
                Debug.Log($"QA boss {name} wake own={own} blue={blue} yellow={yellow} recaptured={red} tick={battle.tick}");
                if (own<10 || blue<10 || yellow<10 || red!=0) PlayCheck.Fail(name+" ground trail");
            }
            Check("gun",315);
            Check("storm",410);
            Check("sniper",500);
            Check("orb",665);
        }
    }
}
