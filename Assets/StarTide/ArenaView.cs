using System;
using UnityEngine;

namespace Tide
{
    public sealed class ArenaView : IDisposable
    {
        internal const float MeterWidth = 24f, Size = 480f, OriginX = 372f + MeterWidth;
        internal static Vector2 ToCanvas(Vector2 point) => point * Size + new Vector2(OriginX, 0);
        internal static Vector2 FromCanvas(Vector2 point) => (point - new Vector2(OriginX, 0)) / Size;
        static readonly Color[] TeamCol =
        {
            new Color(1f, 0.12f, 0.33f, 1f), // Ruby
            new Color(0.10f, 0.98f, 0.56f, 1f), // Emerald
            new Color(0.19f, 0.56f, 1f, 1f), // Sapphire
            new Color(1f, 0.70f, 0.16f, 1f)  // Amber
        };
        static readonly Color[] TeamRim =
        {
            new Color(1.00f, 0.44f, 0.62f, 1f),
            new Color(0.42f, 1.00f, 0.72f, 1f),
            new Color(0.48f, 0.82f, 1.00f, 1f),
            new Color(1.00f, 0.88f, 0.38f, 1f)
        };
        static readonly Color[] TeamHot =
        {
            new Color(1.00f, 0.84f, 0.90f, 1f),
            new Color(0.84f, 1.00f, 0.92f, 1f),
            new Color(0.86f, 0.95f, 1.00f, 1f),
            new Color(1.00f, 0.96f, 0.80f, 1f)
        };

        readonly Texture2D _shieldTex, _filaments, _disc, _orbRim, _orbSpecks, _glowTex, _shockTex;
        readonly Texture2D _dotTex, _shardTex, _shieldIconTex, _bulletsIconTex;
        readonly Texture2D _reticle, _lens;

        readonly ParticleTrails _particles = new ParticleTrails();
        internal readonly BattleEffects Effects = new BattleEffects();
        readonly float[] _dispShieldA = { 1f, 1f, 1f, 1f };
        readonly string[] _shieldTxt = new string[4], _ammoTxt = new string[4];
        readonly double[] _lastShieldVal = { -1, -1, -1, -1 }, _lastAmmoVal = { -1, -1, -1, -1 };
        float _lastTime = -1f;
        bool _disposed;
        static readonly Color DefenseGold = new Color(1f, .78f, .28f);
        GUIStyle _shieldStyle, _ammoStyle, _defenseAmmoStyle, _orbStyle;
        readonly GUIContent _tmpContent = new GUIContent();

        public ArenaView()
        {
            _shieldTex = MakeField(384, false);
            _filaments = MakeField(384, true);
            _reticle = MakeReticle(448);
            _lens = Bake(448,240,(u,v) =>
            {
                // The front half of the tilted accretion disc crosses the
                // planet. Its back half is hidden by the body.
                float x = 2*u-1, y = 1-2*v;
                float r = Mathf.Sqrt(x*x + 1.34f*y*y);
                float d = Mathf.Abs(r-.898f);
                float alpha = .64f*Mathf.Exp(-d*78) + .17f*Mathf.Exp(-d*17);
                alpha += .33f*Mathf.Exp(-Mathf.Abs(r-.825f)*140);
                return new Color(1,1,1,alpha*Smooth(-.07f,.06f,y));
            });
            _disc = Bake(128,128,(u,v) => new Color(1,1,1,
                Smooth(.995f,.963f,new Vector2(u*2-1,v*2-1).magnitude)));
            _orbRim = Bake(320,320,(u,v) => {
                float d = new Vector2(u*2-1,v*2-1).magnitude - .72f;
                float a = .60f*Mathf.Exp(-Mathf.Abs(d)*10) + .48f*Mathf.Exp(-d*d*2400);
                if (d < 0) a += .35f*Mathf.Exp(d*5.5f);
                return new Color(1,1,1,Mathf.Clamp01(a));
            });
            _orbSpecks = Bake(320,320,(u,v) => {
                float distance = new Vector2(u*2-1,v*2-1).magnitude;
                float grain = Hash((int)(u*320)+(int)(v*320)*320);
                float spark = Smooth(.965f,1,grain) * Smooth(.36f,.70f,distance);
                return new Color(1,1,1,spark * Smooth(.83f,.73f,distance));
            });
            _glowTex = MakeGlow(128);
            _shockTex = MakeShock(192);
            _dotTex = MakeDot(32);
            _shardTex = MakeShard(48, 24);
            _shieldIconTex = MakeShieldIcon(36);
            _bulletsIconTex = MakeBulletsIcon(36);
        }

        internal void SampleParticles(Battle battle)
        {
            Effects.Flush(battle.tick);
            _particles.Sample(battle);
        }

        internal void Reset()
        {
            _lastTime = -1f;
            _particles.Reset();
            Effects.Reset();
            for (int team = 0; team < 4; team++)
                _lastShieldVal[team] = _lastAmmoVal[team] = -1;
        }

        public void Draw(Battle battle, StarFluid territory)
        {
            if (_disposed || battle == null) return;
            EnsureStyles();
            Texture image = _particles.Composite(battle, territory.Render(battle), territory.Cells);

            float t = battle.time;
            float dt = _lastTime < 0f || t < _lastTime ? 1f : Mathf.Clamp(t - _lastTime, 0f, 0.25f);
            bool reset = _lastTime < 0f || t < _lastTime;
            _lastTime = t;

            Matrix4x4 prevMatrix = GUI.matrix;
            Color prevColor = GUI.color;
            GUI.BeginGroup(new Rect(OriginX, 0f, Size, Size));
            Matrix4x4 groupMatrix = GUI.matrix;
            try
            {
                if (image != null)
                    GUI.DrawTexture(new Rect(0f, 0f, Size, Size), image, ScaleMode.StretchToFill, false);
                else
                    DrawTex(new Rect(0f, 0f, Size, Size), _glowTex, new Color(0.05f, 0.06f, 0.09f, 1f));

                foreach (var wave in battle.waves)
                {
                    if (wave.energy > 0) continue; // The victory pulse has no projectiles.
                    float d = wave.radius * Size * 2.5f;
                    DrawCentered(_shockTex, wave.p.x * Size, wave.p.y * Size, d, d,
                        WithA(TeamRim[wave.team], wave.life * .50f));
                }
                DrawFlashes(battle);
                DrawBases(battle, t, dt, reset, groupMatrix);
                DrawOrbs(battle,groupMatrix);
                DrawImpacts(battle, groupMatrix);
            }
            finally
            {
                GUI.matrix = groupMatrix;
                GUI.EndGroup();
                GUI.matrix = prevMatrix;
                GUI.color = prevColor;
            }
        }

        // BeginGroup offsets the local draw positions. The rotation pivot is in canvas space.
        static Matrix4x4 Rotated(Matrix4x4 viewport, float angle, float x, float y) =>
            TideGui.Rotated(viewport, angle, new Vector2(OriginX + x, y));

        void DrawFlashes(Battle battle)
        {
            foreach (Flash f in battle.flashes)
            {
                Vector2 p = f.p*Size;
                float r = f.radius*Size;
                float a = f.life*f.life;
                if (f.team < 0) continue;
                DrawCentered(_glowTex,p.x,p.y,r*1.6f,r*1.6f,WithA(TeamRim[f.team],.56f*a));
                if (r > 20)
                {
                    float d = r*(2.1f-f.life);
                    DrawCentered(_shockTex,p.x,p.y,d,d,WithA(TeamHot[f.team],.42f*a));
                }
            }
        }

        // Draw the contact above the orb rim so its white core stays legible.
        void DrawImpacts(Battle battle, Matrix4x4 viewport)
        {
            foreach (Flash f in battle.flashes)
            {
                if (f.team != -1) continue;
                Vector2 p = f.p * Size;
                float r = f.radius * Size, a = f.life, travel = 1 - a*a;
                float d = r * (.65f + 2.1f * travel);
                DrawCentered(_glowTex,p.x,p.y,r*3.4f,r*3.4f,new Color(.77f,.91f,1,.82f*a*a));
                DrawCentered(_dotTex,p.x,p.y,r*a,r*a,WithA(Color.white,Mathf.Min(1,2*a)));
                DrawCentered(_shockTex,p.x,p.y,d,d,WithA(Color.white,a));
                int seed = (int)(p.x*140 + p.y*93);
                for (int k = 0; k < 3; k++)
                {
                    float angle = k*120 + 140*Hash(seed+k);
                    float distance = r*travel*(1 + .7f*Hash(seed-k));
                    GUI.matrix = Rotated(viewport,angle,p.x,p.y);
                    DrawCentered(_shardTex,p.x + distance,p.y,r*(.35f+.66f*a),1.2f,WithA(Color.white,a));
                }
                GUI.matrix = viewport;
            }
        }

        void DrawBases(Battle battle, float t, float dt, bool reset, Matrix4x4 gm)
        {
            float k = reset ? 1f : 1f - Mathf.Exp(-10f * dt);

            for (int i = 0; i < 4; i++)
            {
                var b = battle.bases[i];
                if (b.rules?.alliance < 0) continue;
                float cx = b.p.x * Size, cy = b.p.y * Size;
                float targetAng = Mathf.Atan2(b.dir.y, b.dir.x) * Mathf.Rad2Deg;
                _dispShieldA[i] = reset ? (b.alive && b.shield > 0.0 ? 1f : 0f) : Mathf.Lerp(_dispShieldA[i], b.alive && b.shield > 0.0 ? 1f : 0f, k);

                if (!b.alive)
                {
                    DrawDeathFx(b, i, cx, cy, t - b.deathTime, gm);
                    if (!b.Reviving)
                        DrawCentered(_disc,cx,cy,8,8,new Color(.28f,.34f,.4f,.54f));
                    continue;
                }

                Color tint = TeamCol[i], ice = TeamRim[i];
                bool defending = b.defenseAim.HasValue && b.ammo > 0;
                float sa = _dispShieldA[i];
                if (sa > .01f)
                {
                    float d = b.rimRadius * Size * 2f / .78f;
                    DrawCentered(_disc,cx,cy,d*.78f,d*.78f,new Color(.005f,.017f,.038f,.18f*sa));
                    DrawCentered(_shieldTex,cx,cy,d,d,WithA(tint,sa));
                    GUI.matrix = Rotated(gm, targetAng,cx,cy);
                    DrawCentered(_filaments,cx,cy,d,d,WithA(ice,.88f*sa));
                    DrawCentered(_reticle,cx,cy,d,d,WithA(ice,.97f*sa));
                    GUI.matrix = gm;
                }

                // Keep the muzzle visible in the narrow space between the two counters.
                float pulse = 1-sa;
                DrawCentered(_glowTex,cx,cy,32,32,WithA(tint,.30f+pulse*(.32f+.22f*Mathf.Sin(6*t))));
                GUI.matrix = Rotated(gm,targetAng,cx,cy);
                DrawTex(new Rect(cx,cy-1.92f,16.6f,3.84f),Texture2D.whiteTexture,new Color(.03f,.06f,.13f));
                DrawTex(new Rect(cx,cy-1.35f,17,2.7f),Texture2D.whiteTexture,tint);
                DrawTex(new Rect(cx+6,cy-.44f,10,.88f),Texture2D.whiteTexture,ice);
                DrawCentered(_dotTex,cx+17,cy,4.3f,4.3f,TeamHot[i]);
                if (defending)
                {
                    DrawTex(new Rect(cx+9,cy-2.65f,7,.95f),Texture2D.whiteTexture,DefenseGold);
                    DrawTex(new Rect(cx+9,cy+1.7f,7,.95f),Texture2D.whiteTexture,DefenseGold);
                }
                GUI.matrix = gm;
                float absorbed = Mathf.Clamp01(1 - (t - b.lastLightTime) / (.16f * TideGame.BasePace));
                if (absorbed > 0)
                    DrawCentered(_glowTex,cx,cy,26,26,WithA(ice,.52f*absorbed));
                float core = 2 * BaseState.CoreRadius * Size + 1.3f * absorbed;
                DrawCentered(_disc,cx,cy,core,core,TeamHot[i]);
                DrawCentered(_disc,cx,cy,7.8f,7.8f,tint);
                DrawCentered(_disc,cx,cy,3,3,Color.white);

                bool lab = b.rules != null;
                if (_shieldTxt[i] == null || CounterChanged(b.shield, _lastShieldVal[i], lab))
                {
                    _lastShieldVal[i] = b.shield;
                    _shieldTxt[i] = lab && b.shield < 1 ? LabRules.Format(b.shield) :
                        b.shield >= 1e6 && b.shield < 1e8 ? (b.shield/1e6).ToString("0.00")+"M" : FormatCompact(b.shield);
                }
                if (_ammoTxt[i] == null || CounterChanged(b.ammo, _lastAmmoVal[i], lab))
                {
                    _lastAmmoVal[i] = b.ammo;
                    _ammoTxt[i] = lab && b.ammo < 1 ? LabRules.Format(b.ammo) :
                        b.ammo < 1e6 ? b.ammo.ToString("#,0",System.Globalization.CultureInfo.InvariantCulture) : FormatCompact(b.ammo);
                }

                // An orb can travel back across its own launcher. Keep the pair together
                // and move it clear of the ball for the duration of the overlap.
                Vector2 anchor = CounterAnchor(battle, new Vector2(cx,cy));
                DrawBadge(_shieldIconTex, _shieldTxt[i], _shieldStyle, anchor.x, anchor.y - 13.6f, 11f, ice, b.shield > 0.0 ? 1f : 0.56f);
                DrawBadge(_bulletsIconTex, _ammoTxt[i], defending ? _defenseAmmoStyle : _ammoStyle,
                    anchor.x, anchor.y + 13.6f, 10.5f, defending ? DefenseGold : ice, 0.96f);
            }
        }

        static Vector2 CounterAnchor(Battle battle, Vector2 center)
        {
            Vector2 anchor = center;
            foreach (Shot shot in battle.shots)
            {
                if (shot.skill != Skill.Orb) continue;
                Vector2 offset = shot.p*Size - anchor;
                float r = shot.radius*Size + 3;
                float x = Mathf.Max(0, Mathf.Abs(offset.x)-30);
                float y = Mathf.Max(0, Mathf.Abs(offset.y)-21);
                if (x*x+y*y >= r*r) continue;
                // Move toward the board interior on the axis furthest from the orb.
                float sx = center.x < Size/2 ? 1 : -1;
                float sy = center.y < Size/2 ? 1 : -1;
                if (offset.x*sx < offset.y*sy)
                    anchor.x = center.x + sx*92;
                else
                    anchor.y = center.y + sy*86;
            }
            return anchor;
        }

        void DrawDeathFx(BaseState b, int team, float cx, float cy, float age, Matrix4x4 gm)
        {
            if (age < 0f || age > 2.5f) return;
            if (age < 0.9f)
            {
                float u = age / 0.9f;
                float flashA = (1f - u) * (1f - u);
                DrawCentered(_glowTex, cx, cy, 40f + u * 180f, 40f + u * 180f, WithA(TeamHot[team], 0.52f * flashA));
                float r1 = (24f + u * 125f) / 0.80f * 2f;
                float r2 = (12f + u * 86f) / 0.80f * 2f;
                DrawCentered(_shockTex, cx, cy, r1, r1, WithA(TeamRim[team], 0.88f * (1f - u)));
                DrawCentered(_shockTex, cx, cy, r2, r2, new Color(1f, 1f, 1f, 0.95f * flashA));
            }
            float pFade = Mathf.Clamp01(1f - age / 2.5f);
            float travel = 1f - Mathf.Exp(-1.15f * age);
            for (int k = 0; k < 20; k++)
            {
                float h1 = Hash(team * 31 + k * 17 + 3);
                float h2 = Hash(team * 47 + k * 29 + 11);
                float ang = (k / 20f) * Mathf.PI * 2f + (h1 - 0.5f) * 0.42f;
                float dist = (18f + h2 * 105f) * travel + age * (4f + h1 * 8f);
                float px = cx + Mathf.Cos(ang) * dist, py = cy + Mathf.Sin(ang) * dist;
                float size = (k & 1) == 0 ? 7f + h1 * 8f : 4f + h2 * 5f;
                Color c = (k % 3 == 0) ? WithA(TeamHot[team], 0.85f * pFade) : WithA(TeamRim[team], 0.78f * pFade);
                if ((k & 1) == 0)
                {
                    GUI.matrix = Rotated(gm, ang * Mathf.Rad2Deg + age * (80f + h1 * 180f) * (k % 4 == 0 ? 1f : -1f), px, py);
                    DrawCentered(_shardTex, px, py, size * 1.6f, size * 0.8f, c);
                    GUI.matrix = gm;
                }
                else
                {
                    DrawCentered(_dotTex, px, py, size * 1.8f, size * 1.8f, WithA(TeamCol[team], 0.45f * pFade));
                    DrawCentered(_dotTex, px, py, size, size, c);
                }
            }
        }

        void DrawOrbs(Battle battle, Matrix4x4 viewport)
        {
            foreach (Shot s in battle.shots)
            {
                if (s.skill != Skill.Orb) continue;
                float x = s.p.x*Size, y = s.p.y*Size;
                float r = s.radius*Size;
                float d = r*2f/.72f;
                DrawCentered(_disc,x,y,r*2,r*2,new Color(.007f,.013f,.026f,.985f));
                float birth = s.age / BattleParticles.OrbBirthTime;
                float tilt = (-.42f+.1f*Mathf.Sin(s.age))*Mathf.Rad2Deg;
                if (birth < 1)
                {
                    // The real silhouette is visible immediately. Inside it a
                    // dark core opens, pressing a bright shell out to the rim.
                    float strength = Effects.Intensity * (1 - birth);
                    float core = r * Mathf.SmoothStep(.16f, 1f, birth * 3);
                    float flare = Effects.Intensity * BattleParticles.OrbFlash(birth);
                    DrawCentered(_orbRim,x,y,d,d,WithA(TeamHot[s.team],strength));
                    DrawCentered(_disc,x,y,r*2,r*2,WithA(TeamCol[s.team],strength*.83f));
                    DrawCentered(_disc,x,y,core*2,core*2,new Color(.01f,.016f,.045f,.95f));
                    DrawCentered(_shockTex,x,y,core*2.5f,core*2.5f,WithA(TeamHot[s.team],strength));
                    // Flare at the two ends of the accretion disk, clear of the value.
                    GUI.matrix = Rotated(viewport,tilt,x,y);
                    for (int side = -1; side <= 1; side += 2)
                    {
                        float tip = x + side*r;
                        DrawCentered(_glowTex,tip,y,r*1.9f,r*1.1f,WithA(TeamRim[s.team],flare));
                        DrawCentered(_glowTex,tip,y,r*2.8f,r*.22f,WithA(Color.white,flare));
                        DrawCentered(_dotTex,tip,y,r*.13f,r*.83f,WithA(Color.white,flare));
                    }
                    GUI.matrix = viewport;
                }
                DrawCentered(_orbRim,x,y,d,d,TeamCol[s.team]);
                GUI.matrix = Rotated(viewport,s.age*43,x,y);
                DrawCentered(_orbSpecks,x,y,d,d,WithA(TeamRim[s.team],.65f));
                GUI.matrix = Rotated(viewport,tilt,x,y);
                DrawCentered(_lens,x,y,r*3.5f,r*1.86f,WithA(TeamHot[s.team],.92f));
                GUI.matrix = viewport;
                DrawCentered(_shockTex,x,y,r*2.5f,r*2.5f,WithA(TeamRim[s.team],.61f));

                string label = battle.lab != null && s.energy < 1 ? LabRules.Format(s.energy) : FormatCompact(s.energy);
                _orbStyle.fontSize = Mathf.Clamp(Mathf.RoundToInt(r*.48f),8,22);
                _tmpContent.text = label;
                float width = _orbStyle.CalcSize(_tmpContent).x;
                if (width > 1.68f*r)
                    _orbStyle.fontSize = Mathf.Max(7,Mathf.FloorToInt(_orbStyle.fontSize*1.68f*r/width));
                DrawValue(new Rect(x-r,y-16,r*2,32),label,_orbStyle,1);
            }
        }

        void DrawBadge(Texture2D icon, string text, GUIStyle style, float cx, float cy, float iconSz, Color tint, float alpha)
        {
            _tmpContent.text = text;
            float textW = style.CalcSize(_tmpContent).x;
            float gap = 2f;
            float totalW = iconSz + gap + textW;
            float x0 = Mathf.Clamp(cx - totalW * 0.5f, 3f, Size - totalW - 3f);
            DrawTex(new Rect(x0, cy - iconSz * 0.5f, iconSz, iconSz), icon, WithA(tint,alpha));
            DrawValue(new Rect(x0 + iconSz + gap - 1f, cy - 9f, textW + 4f, 18f), text, style, alpha);
        }

        static void DrawValue(Rect r, string text, GUIStyle style, float alpha)
        {
            GUI.color = new Color(1f, 1f, 1f, alpha);
            GUI.Label(r, text, style);
            GUI.Label(new Rect(r.x+.32f, r.y, r.width, r.height), text, style);
        }

        void EnsureStyles()
        {
            if (_shieldStyle != null) return;
            _shieldStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleLeft, fontStyle = FontStyle.Bold, fontSize = 10, padding = new RectOffset(), margin = new RectOffset(), clipping = TextClipping.Overflow, normal = { textColor = Color.white } };
            _ammoStyle = new GUIStyle(_shieldStyle) { fontSize = 10 };
            _defenseAmmoStyle = new GUIStyle(_ammoStyle) { normal = { textColor = DefenseGold } };
            _orbStyle = new GUIStyle(_shieldStyle) { alignment = TextAnchor.MiddleCenter, fontSize = 14 };
        }

        static void DrawCentered(Texture2D tex, float cx, float cy, float w, float h, Color c) =>
            DrawTex(new Rect(cx - w * 0.5f, cy - h * 0.5f, w, h), tex, c);

        static void DrawTex(Rect r, Texture2D tex, Color c) { GUI.color = c; GUI.DrawTexture(r, tex, ScaleMode.StretchToFill, true); }
        static Color WithA(Color c, float a) => new Color(c.r, c.g, c.b, a);
        static float Hash(int n) { float s = Mathf.Sin(n * 12.9898f) * 43758.5453f; return s - Mathf.Floor(s); }
        static float Smooth(float e0, float e1, float x) { float t = Mathf.Clamp01((x - e0) / (e1 - e0)); return t * t * (3f - 2f * t); }

        static bool CounterChanged(double value, double previous, bool lab) =>
            Math.Abs(value - previous) >= 1 || (value <= 0 && previous > 0) ||
            (lab && value != previous && (value < 1 || previous < 1));

        static string FormatCompact(double v)
        {
            if (v <= 0.0) return "0";
            if (v >= 1e12) return LabRules.Format(v);
            if (v >= 1e9) return (v / 1e9).ToString("0.00") + "B";
            if (v >= 1e6) return v >= 100e6 ? (v / 1e6).ToString("0") + "M" : v >= 10e6 ? (v / 1e6).ToString("0.0") + "M" : (v / 1e6).ToString("0.00") + "M";
            if (v >= 1e3) return v >= 100e3 ? (v / 1e3).ToString("0") + "K" : v >= 10e3 ? (v / 1e3).ToString("0.0") + "K" : (v / 1e3).ToString("0.00") + "K";
            return v.ToString("0");
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _particles.Dispose();
            Kill(_shieldTex); Kill(_filaments); Kill(_disc); Kill(_orbRim); Kill(_orbSpecks);
            Kill(_glowTex); Kill(_shockTex); Kill(_dotTex); Kill(_shardTex);
            Kill(_shieldIconTex); Kill(_bulletsIconTex);
            Kill(_reticle); Kill(_lens);
        }

        static void Kill(Texture2D t)
        {
            if (!t) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(t);
            else UnityEngine.Object.DestroyImmediate(t);
        }

        static Texture2D Bake(int w, int h, Func<float, float, Color> fn)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            var px = new Color32[w * h];
            for (int y = 0; y < h; y++)
            {
                float v = (y + 0.5f) / h;
                int row = y * w;
                for (int x = 0; x < w; x++)
                    px[row + x] = fn((x + 0.5f) / w, v);
            }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return tex;
        }

        static Texture2D MakeField(int s, bool strands) => Bake(s, s, (u,v) =>
        {
            float x = 2*u-1, y = 2*v-1;
            float d = Mathf.Sqrt(x*x+y*y)-.78f;
            if (strands)
            {
                if (Mathf.Abs(d) > .09f) return Color.clear;
                float a = Mathf.Atan2(y,x);
                float alpha = .32f*Mathf.Exp(-d*d*3600);
                for (int i=0;i<8;++i)
                {
                    float offset = d+.011f + .028f*Mathf.Sin(a*(3+i)+i*2.4f);
                    alpha += .27f*Mathf.Exp(-offset*offset*28000);
                }
                return new Color(1,1,1,Mathf.Clamp01(alpha));
            }
            float edge = .80f*Mathf.Exp(-Mathf.Abs(d)*22);
            float halo = .235f*Mathf.Exp(-d*d*61);
            // Delicate honeycomb just inside the shield, fading toward the core.
            if (d < -.016f && d > -.30f)
            {
                const float w = .062f, h = w*1.73205f;
                float hx = Mathf.Repeat(x + w*.5f,w)-w*.5f;
                float hy = Mathf.Repeat(y + h*.5f,h)-h*.5f;
                float u1 = Mathf.Abs(hx), v1 = Mathf.Abs(hy);
                if (u1*u1+v1*v1 > (w*.5f-u1)*(w*.5f-u1)+(h*.5f-v1)*(h*.5f-v1))
                { u1 = w*.5f-u1; v1 = h*.5f-v1; }
                float line = Mathf.Max(u1, u1*.5f + v1*.866025f);
                halo += .157f * Smooth(.025f,.031f,line) * Smooth(-.30f,-.025f,d);
            }
            return new Color(1,1,1,Mathf.Clamp01(edge+halo));
        });

        // A broken outer bearing scale follows the barrel. The continuous
        // inner glow still marks the actual shield collision radius.
        static Texture2D MakeReticle(int s) => Bake(s,s,(u,v) =>
        {
            float x = 2*u-1, y = 2*v-1;
            float r = Mathf.Sqrt(x*x + y*y);
            if (r < .79f || r > .95f) return Color.clear;
            float a = Mathf.Abs(Mathf.Atan2(y,x));
            float arc = Mathf.Repeat(a*3/Mathf.PI+.5f,1)-.5f;
            float ink = Smooth(.007f,.001f,Mathf.Abs(r-.828f))*Smooth(.34f,.30f,Mathf.Abs(arc))*.76f;
            float tick = Mathf.Abs(Mathf.Repeat(arc*12+.5f,1)-.5f);
            ink += Smooth(.085f,.024f,tick)*Smooth(.016f,.01f,Mathf.Abs(r-.848f))*.6f;
            if (a < .16f)
                ink += Smooth(.014f,.006f,Mathf.Abs(r-.921f+.56f*a))*Smooth(.16f,.13f,a);
            return new Color(1,1,1,Mathf.Clamp01(ink));
        });

        static Texture2D MakeGlow(int s) => Bake(s, s, (u, v) =>
        {
            float dx = u * 2f - 1f, dy = v * 2f - 1f, r2 = dx * dx + dy * dy;
            return r2 >= 1f ? Color.clear : new Color(1f, 1f, 1f, Mathf.Exp(-r2 * 4.5f) * (1f - r2));
        });

        static Texture2D MakeShock(int s) => Bake(s, s, (u, v) =>
        {
            float dx = u * 2f - 1f, dy = v * 2f - 1f, r = Mathf.Sqrt(dx * dx + dy * dy);
            float ring = Mathf.Exp(-Mathf.Pow((r - 0.80f) / 0.042f, 2f)) * 0.95f;
            float inner = r < 0.80f ? Mathf.Pow(Smooth(0.55f, 0.80f, r), 3f) * 0.25f : 0f;
            return new Color(1f, 1f, 1f, Mathf.Clamp01(ring + inner));
        });

        static Texture2D MakeDot(int s) => Bake(s, s, (u, v) =>
        {
            float dx = u * 2f - 1f, dy = v * 2f - 1f, r = Mathf.Sqrt(dx * dx + dy * dy);
            return new Color(1f, 1f, 1f, Smooth(1f, 0.35f, r));
        });

        static Texture2D MakeShard(int w, int h) => Bake(w, h, (u, v) =>
        {
            float x = Mathf.Abs(u * 2f - 1f), y = Mathf.Abs(v * 2f - 1f);
            return new Color(1f, 1f, 1f, Smooth(1f, 0.72f, x + y));
        });

        static Texture2D MakeShieldIcon(int s) => Bake(s, s, (u, v) =>
        {
            float x = Mathf.Abs(u * 2f - 1f), y = 1f - v; // 0 top, 1 bottom
            float halfW = y < 0.20f ? 0.68f : y < 0.56f ? 0.70f : 0.70f * Mathf.Clamp01(1f - (y - 0.56f) / 0.38f);
            float topCut = y > 0.08f && y < 0.94f ? 1f : 0f;
            float inside = topCut * Smooth(halfW + 0.08f, halfW - 0.04f, x);
            float edge = Mathf.Abs(x - halfW);
            float hollow = (y > 0.22f && y < 0.80f && x < halfW - 0.16f && (x > 0.06f || y > 0.52f)) ? 0.22f : 1f;
            float a = inside * Mathf.Max(hollow, Smooth(0.14f, 0.04f, edge));
            return new Color(1f, 1f, 1f, Mathf.Clamp01(a));
        });

        static Texture2D MakeBulletsIcon(int s) => Bake(s, s, (u, v) =>
        {
            float y = 1f - v; // 0 top, 1 bottom
            float a = 0f;
            for (int k = -1; k <= 1; k++)
            {
                float dx = Mathf.Abs(u - (0.5f + k * 0.28f));
                float hw = y < 0.38f ? 0.095f * Mathf.Sqrt(Mathf.Clamp01((y - 0.12f) / 0.26f)) : 0.095f;
                float body = y > 0.12f && y < 0.88f ? Smooth(hw + 0.03f, hw - 0.01f, dx) : 0f;
                float groove = y > 0.74f && y < 0.79f ? 0.25f : 1f;
                a = Mathf.Max(a, body * groove);
            }
            return new Color(1f, 1f, 1f, Mathf.Clamp01(a));
        });
    }
}
