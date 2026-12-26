using UnityEngine;

namespace Tide
{
    public sealed partial class TideGame
    {
        private static readonly string[] LightMarks = {
            "0", (Battle.LightsPerLevel / 4).ToString(), (Battle.LightsPerLevel / 2).ToString(),
            (Battle.LightsPerLevel * 3 / 4).ToString(), Battle.LightsPerLevel.ToString()
        };

        private static string MeterNumber(int n)
        {
            if (n >= 1000000000) return n / 1000000000 + "B";
            if (n >= 1000000) return n / 1000000 + "M";
            return n >= 10000 ? n / 1000 + "K" : n.ToString();
        }

        private void DrawLightMeters()
        {
            const float width = ArenaView.MeterWidth, length = 181f;
            Color dark = new Color(.017f,.033f,.074f);
            foreach (var b in _battle.bases)
            {
                int team = b.team;
                float x = (team & 1) == 0 ? ArenaView.OriginX - width : ArenaView.OriginX + ArenaView.Size;
                float cx = x + width / 2;
                bool top = team < 2;
                float dir = top ? 1 : -1;
                float edge = top ? 0 : RefH;
                float start = edge + dir * 37;
                float y = top ? start : start - length;
                bool eliminated = !b.alive && !b.Reviving;
                Color tint = eliminated ? new Color(.35f,.44f,.54f) : SideColors[team];
                float pulse = Mathf.Clamp01(1 - (_battle.time - b.lastLevelTime) / (.95f * BasePace));
                int needed = b.rules?.lightsNeeded ?? Battle.LightsPerLevel;
                float fill = length * Mathf.Min(b.lights, needed) / needed;
                float tip = start + dir * fill;
                Box(new Rect(x, top ? 0 : RefH / 2, width, RefH / 2), dark);
                Box(new Rect(x,top ? 0 : RefH/2,width,.55f),Fade(Mist,.33f));
                Box(new Rect(x+2, y-1, width-4, length+2), Fade(tint,.36f + .55f*pulse));
                Box(new Rect(x+2.7f, y-.3f, width-5.4f, length+.6f), Color.Lerp(dark,tint,.043f));
                Box(new Rect(x+3.4f,y,1.3f,length),Fade(tint,.22f));
                Box(new Rect(x+width-4.7f,y,1.3f,length),Fade(tint,.22f));
                if (fill > 0)
                {
                    float low = Mathf.Min(start,tip);
                    Box(new Rect(x+3.5f, low, width-7, fill), Fade(tint,.42f));
                    Box(new Rect(x+3.5f,low,1.8f,fill), Fade(tint,.89f));
                    Box(new Rect(x+width-5.3f,low,1.8f,fill), Fade(tint,.89f));
                    Box(new Rect(x+4,low,.69f,fill), Fade(Color.white,.52f));
                    for (int j=0; j<4; ++j)
                    {
                        float v = Mathf.Repeat(.29f*j + _battle.time * (.27f + .04f*j),1);
                        float cell = start + dir * fill * v;
                        Spark(cx+(j%2 == 0 ? 5 : -5),cell,Mathf.Min(4,fill*.35f),Fade(tint,2.5f*v*(1-v)));
                    }
                    Box(new Rect(x+3, tip-1, width-6, 2), Fade(tint,.46f));
                    Box(new Rect(x+3, tip-.4f, width-6, .8f), Pearl);
                    Spark(cx,tip,12,Fade(tint,.72f));
                }
                for (int i=1; i<20; ++i)
                {
                    if (i % 5 == 0) continue;
                    float h = start + dir * length * (i / 20f);
                    Box(new Rect(x+3.5f,h,2.5f,.5f),Fade(Pearl,.3f));
                    Box(new Rect(x+width-6,h,2.5f,.5f),Fade(Pearl,.3f));
                }
                // Tiny lab thresholds need fewer labels. Position each one
                // at the charge it represents, even for uneven quarters.
                int sections = Mathf.Min(4, needed);
                for (int i=0; i<=sections; ++i)
                {
                    int count = (int)((long)needed * i / sections);
                    float h = start + dir * length * (count / (float)needed);
                    h = Mathf.Clamp(h,y+5.5f,y+length-5.5f);
                    var r = new Rect(x,h-5,width,10);
                    string mark = needed == Battle.LightsPerLevel ? LightMarks[i] : MeterNumber(count);
                    Word(new Rect(x,r.y+.6f,width,10),mark,6.7f,dark,true);
                    Word(r,mark,6.7f,Color.Lerp(Mist,Color.white,.35f),true);
                }

                // Keep the level and count next to the corresponding core.
                float gemY = edge + dir * 13;
                float radius = 11.5f + 2f*pulse;
                Box(new Rect(cx-radius,gemY-radius,2*radius,2*radius),Fade(Color.white,eliminated ? .32f : 1),_gems[team]);
                if (pulse > 0) Spark(cx,gemY,24,Fade(tint,pulse));
                string level = MeterNumber(1+b.bonus);
                Word(new Rect(x,gemY-6,width,13),level,8.8f,Color.black,true);
                Word(new Rect(x,gemY-6.6f,width,13),level,8.8f,Pearl,true);
                Word(new Rect(x,edge+dir*28-6,width,12),MeterNumber(b.lights),8f,Color.Lerp(tint,Pearl,.6f),true);
                // Count only absorbed lights. Round down so 5999/6000 never reads 100%.
                string progress = b.rules?.alliance < 0 ? "关闭" : b.Reviving ? "复活" :
                    eliminated ? "出局" : pulse > 0 ? "+1" : $"{(long)b.lights * 100 / needed}%";
                Word(new Rect(x,edge+dir*229-6,width,12),progress,pulse > 0 ? 10f : 8.6f,Color.Lerp(tint,Pearl,.27f),true);
                if (b.Reviving) DrawReviveTimer(b, tint);
            }
            GUI.color = Color.white;
        }

        // Draw last so passing orbs and the knockout flash can't hide the countdown.
        private void DrawReviveTimer(BaseState b, Color tint)
        {
            Vector2 p = ArenaView.ToCanvas(b.p);
            float remaining = b.ReviveRemaining;
            float progress = Mathf.Clamp01(1 - remaining / BaseState.ReviveSeconds);
            Box(new Rect(p.x-36,p.y-36,72,72),new Color(.08f,.12f,.22f,.95f),_gems[b.team]);
            const int marks = 20;
            for (int i = 0; i < marks; ++i)
            {
                float a = 360f * i / marks - 90f;
                float rad = a * Mathf.Deg2Rad;
                Stroke(p.x + 21 * Mathf.Cos(rad),p.y + 21 * Mathf.Sin(rad),3,a,1.6f,
                    Fade(tint,i < progress * marks ? 1f : .23f));
            }
            float angle = (progress * 2 - .5f) * Mathf.PI;
            Spark(p.x + 22.5f * Mathf.Cos(angle), p.y + 22.5f * Mathf.Sin(angle), 9, Pearl);
            Word(new Rect(p.x-20,p.y-14,40,12),"复活",9,tint,true);
            string seconds = Mathf.Max(.1f,remaining).ToString("0.0",System.Globalization.CultureInfo.InvariantCulture);
            Word(new Rect(p.x-20,p.y-3,40,17),seconds + "s",12,Color.Lerp(tint,Pearl,.68f),true);
        }

        // The new marble enters the regular queue. Mark its colour at the
        // launcher, with room for simultaneous upgrades on the same tick.
        private void DrawLevelAwards()
        {
            foreach (var b in _battle.bases)
            {
                float age = (_battle.time - b.lastLevelTime) / BasePace;
                if (!b.alive || age >= 1.6f) continue;
                float side = (b.team & 1) == 0 ? -1 : 1;
                float x = PinTable.CenterX + side * (b.team < 2 ? 42 : 86);
                float y = 21 - 8 * Mathf.SmoothStep(0,1,age / 1.6f);
                float a = Mathf.Clamp01((1.6f-age)*2.2f);
                Box(new Rect(x-18,y-10,20,20), Fade(Color.white,a), _gems[b.team]);
                string award = b.rules?.reward switch {
                    0 => b.lastMarbleAward > 0 ? "+" + b.lastMarbleAward :
                         b.rules.levelBalls == 0 ? "升级" : "已满",
                    1 => "护盾", 2 => "弹药", 3 => "倍率", 4 => "技能", _ => "+1"
                };
                Word(new Rect(x+1,y-8,award == "+1" ? 16 : 28,16),award,
                    award.Length > 3 ? 9 : 11,Fade(SideColors[b.team],a),true);
            }
            GUI.color = Color.white;
        }
    }
}
