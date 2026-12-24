using UnityEngine;

namespace Tide
{
    public sealed partial class TideGame
    {
        private static readonly string[] LightMarks = {
            "0", (Battle.LightsPerLevel / 4).ToString(), (Battle.LightsPerLevel / 2).ToString(),
            (Battle.LightsPerLevel * 3 / 4).ToString(), Battle.LightsPerLevel.ToString()
        };
        private readonly int[] _etaSecond = new int[4];
        private readonly string[] _eta = new string[4];

        private string LevelEstimate(BaseState b)
        {
            if (!b.alive) return "出局";
            if (!_battle.MapFull) return "待占满";
            if (b.share <= 0) return "--:--";
            // Show an estimate based on the current territory share. Sample
            // once per second so contested borders don't flicker every tick.
            int second = Mathf.FloorToInt(_battle.time / BasePace);
            if (_etaSecond[b.team] != second || _eta[b.team] == null)
            {
                int left = Mathf.CeilToInt((Battle.LightsPerLevel - b.lights) / (Battle.LightsPerSecond * b.share));
                _eta[b.team] = left >= 6000 ? ">99m" : $"{left / 60}:{left % 60:00}";
                _etaSecond[b.team] = second;
            }
            return _eta[b.team];
        }

        private void DrawLightMeters()
        {
            const float width = ArenaView.MeterWidth, length = 181f;
            Color dark = new Color(.014f,.038f,.072f);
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
                Color tint = b.alive ? SideColors[team] : new Color(.35f,.44f,.54f);
                float pulse = Mathf.Clamp01(1 - (_battle.time - b.lastLevelTime) / (.95f * BasePace));
                float fill = length * b.lights / Battle.LightsPerLevel;
                float tip = start + dir * fill;
                Box(new Rect(x, top ? 0 : RefH / 2, width, RefH / 2), dark);
                Box(new Rect(x+2, y-1, width-4, length+2), Fade(tint,.27f + .55f*pulse));
                Box(new Rect(x+2.7f, y-.3f, width-5.4f, length+.6f), dark);
                if (fill > 0)
                {
                    Box(new Rect(x+3.5f, Mathf.Min(start,tip), width-7, fill), Fade(tint,.85f));
                    Box(new Rect(x+4, Mathf.Min(start,tip), 1.2f, fill), Fade(Color.white,.2f));
                    Box(new Rect(x+3, tip-1, width-6, 2), Fade(tint,.46f));
                    Box(new Rect(x+3, tip-.4f, width-6, .8f), Pearl);
                    Spark(cx,tip,12,Fade(tint,.72f));
                }
                for (int i=0; i<=20; ++i)
                {
                    float h = start + dir * length * (i / 20f);
                    if (i % 5 != 0)
                    {
                        Box(new Rect(x+3.5f,h,2.5f,.5f),Fade(Pearl,.3f));
                        Box(new Rect(x+width-6,h,2.5f,.5f),Fade(Pearl,.3f));
                        continue;
                    }
                    h = Mathf.Clamp(h,y+5.5f,y+length-5.5f);
                    var r = new Rect(x,h-5,width,10);
                    Word(new Rect(x,r.y+.5f,width,10),LightMarks[i/5],6.7f,dark,true);
                    Word(r,LightMarks[i/5],6.7f,Color.Lerp(Mist,Color.white,.35f),true);
                }

                // Keep the level and count next to the corresponding core.
                float gemY = edge + dir * 13;
                float radius = 11.5f + 2f*pulse;
                Box(new Rect(cx-radius,gemY-radius,2*radius,2*radius),Fade(Color.white,b.alive ? 1 : .32f),_gems[team]);
                if (pulse > 0) Spark(cx,gemY,24,Fade(tint,pulse));
                string level = (1+b.bonus).ToString();
                Word(new Rect(x,gemY-6,width,13),level,8.8f,Color.black,true);
                Word(new Rect(x,gemY-6.6f,width,13),level,8.8f,Pearl,true);
                Word(new Rect(x,edge+dir*28-6,width,12),b.lights.ToString(),8f,Color.Lerp(tint,Pearl,.6f),true);
                string estimate = pulse > 0 ? "+1" : LevelEstimate(b);
                Word(new Rect(x,edge+dir*229-6,width,12),estimate,pulse > 0 ? 10f : 7f,tint,true);
            }
            GUI.color = Color.white;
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
                Word(new Rect(x+1,y-8,16,16),"+1",11,Fade(SideColors[b.team],a),true);
            }
            GUI.color = Color.white;
        }
    }
}
