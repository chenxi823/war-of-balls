using System;
using UnityEngine;

namespace Tide
{
    public sealed class ArenaView : IDisposable
    {
        const float Size = 480f, OriginX = 372f;
        static readonly Color[] TeamCol =
        {
            new Color(0.95f, 0.16f, 0.34f, 1f), // Ruby
            new Color(0.10f, 0.86f, 0.50f, 1f), // Emerald
            new Color(0.18f, 0.54f, 0.98f, 1f), // Sapphire
            new Color(0.98f, 0.68f, 0.12f, 1f)  // Amber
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

        readonly Texture2D _shieldTex, _shieldGlintTex, _hexTex, _turretBaseTex, _turretHeadTex;
        readonly Texture2D _orbCoreTex, _orbStreamATex, _orbStreamBTex, _glowTex, _shockTex;
        readonly Texture2D _starTex, _dotTex, _shardTex, _tracerTex, _snipeTex;
        readonly Texture2D _waveRingTex, _waveSegTex, _shieldIconTex, _bulletsIconTex;
        readonly float[] _dispShieldR = { 51f, 51f, 51f, 51f };
        readonly float[] _dispAng = new float[4];
        readonly float[] _dispShieldA = { 1f, 1f, 1f, 1f };
        readonly string[] _shieldTxt = new string[4], _ammoTxt = new string[4];
        readonly double[] _lastShieldVal = { -1, -1, -1, -1 }, _lastAmmoVal = { -1, -1, -1, -1 };
        float _lastTime = -1f;
        bool _disposed;
        GUIStyle _shieldStyle, _ammoStyle, _orbStyle;
        readonly GUIContent _tmpContent = new GUIContent();

        public ArenaView()
        {
            _shieldTex = MakeShield(256, false);
            _shieldGlintTex = MakeShield(256, true);
            _hexTex = MakeHexSphere(256);
            _turretBaseTex = MakeTurretBase(96);
            _turretHeadTex = MakeTurretHead(120);
            _orbCoreTex = MakeOrbCore(192);
            _orbStreamATex = MakeOrbStream(256, false);
            _orbStreamBTex = MakeOrbStream(256, true);
            _glowTex = MakeGlow(128);
            _shockTex = MakeShock(192);
            _starTex = MakeStar(96);
            _dotTex = MakeDot(32);
            _shardTex = MakeShard(48, 24);
            _tracerTex = MakeStreak(96, 36, false);
            _snipeTex = MakeStreak(256, 32, true);
            _waveRingTex = MakeWaveRing(256);
            _waveSegTex = MakeWaveSeg(96, 48);
            _shieldIconTex = MakeShieldIcon(36);
            _bulletsIconTex = MakeBulletsIcon(36);
        }

        internal void Reset()
        {
            _lastTime = -1f;
            for (int team = 0; team < 4; team++)
                _lastShieldVal[team] = _lastAmmoVal[team] = -1;
        }

        public void Draw(Battle battle, Texture image)
        {
            if (_disposed || battle == null) return;
            EnsureStyles();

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

                DrawWaves(battle, t, groupMatrix);
                DrawShots(battle, t, groupMatrix);
                DrawFlashes(battle);
                DrawBases(battle, t, dt, reset, groupMatrix);
                DrawOrbs(battle, t, groupMatrix);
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

        void DrawWaves(Battle battle, float t, Matrix4x4 gm)
        {
            var waves = battle.waves;
            for (int i = 0; i < waves.Count; i++)
            {
                var w = waves[i];
                if (w.life <= 0f || w.team < 0 || w.team > 3) continue;
                float rPx = w.radius * Size;
                if (rPx < 2f) continue;

                float fade = Mathf.Clamp01(w.life * 2.1f) * Mathf.Clamp01((1f - w.life) * 7f + 0.28f);
                float cx = w.p.x * Size, cy = w.p.y * Size;
                Color rim = TeamRim[w.team];
                Color hot = TeamHot[w.team];

                if (rPx < 105f)
                {
                    float d = rPx * 2f / 0.86f;
                    DrawCentered(_waveRingTex, cx, cy, d, d, WithA(rim, 0.82f * fade));
                    DrawCentered(_waveRingTex, cx, cy, d * 0.995f, d * 0.995f, WithA(hot, 0.35f * fade));
                    continue;
                }

                float skirtH = Mathf.Clamp(rPx * 0.16f, 18f, 34f);
                float segLen = Mathf.Clamp(rPx * 0.16f, 18f, 30f);
                int steps = Mathf.Clamp(Mathf.CeilToInt(2f * Mathf.PI * rPx / segLen), 28, 128);
                float arcStep = 2f * Mathf.PI / steps;
                float quadW = rPx * arcStep * 1.28f;
                float pad = skirtH + 8f;
                float centerOff = skirtH * 0.26f;
                float phase = i * 1.73f + t * 2.2f;

                Color bodyC = WithA(rim, 0.72f * fade);
                Color dotC = WithA(hot, 0.92f * fade);
                Color rimDotC = WithA(TeamCol[w.team], 0.55f * fade);

                for (int s = 0; s < steps; s++)
                {
                    float a = s * arcStep;
                    float cs = Mathf.Cos(a), sn = Mathf.Sin(a);
                    float px = cx + cs * rPx, py = cy + sn * rPx;
                    if (px < -pad || px > Size + pad || py < -pad || py > Size + pad) continue;

                    float qx = cx + cs * (rPx - centerOff), qy = cy + sn * (rPx - centerOff);
                    GUI.matrix = Rotated(gm, a * Mathf.Rad2Deg + 90f, qx, qy);
                    DrawCentered(_waveSegTex, qx, qy, quadW, skirtH, bodyC);
                    GUI.matrix = gm;

                    float twinkle = 0.55f + 0.45f * Mathf.Sin(phase + s * 2.91f);
                    if (twinkle > 0.52f)
                    {
                        float ds = 3.5f + 4.5f * twinkle;
                        DrawCentered(_dotTex, px, py, ds * 1.9f, ds * 1.9f, WithA(rimDotC, rimDotC.a * twinkle));
                        DrawCentered(_dotTex, px, py, ds, ds, WithA(dotC, dotC.a * twinkle));
                    }
                }
            }
        }

        void DrawShots(Battle battle, float t, Matrix4x4 gm)
        {
            var shots = battle.shots;
            for (int i = 0; i < shots.Count; i++)
            {
                var s = shots[i];
                if (s.team < 0 || s.team > 3 || s.skill == Skill.Orb) continue;
                float px = s.p.x * Size, py = s.p.y * Size;
                Vector2 dir = s.dir.sqrMagnitude > 1e-6f ? s.dir.normalized : Vector2.right;
                float ang = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg;

                if (s.skill == Skill.Gun)
                {
                    float len = 22f + Mathf.Clamp01(s.radius * 75f) * 14f;
                    float w = 8f + s.radius * 260f;
                    float cx = px - dir.x * (len * 0.30f), cy = py - dir.y * (len * 0.30f);
                    GUI.matrix = Rotated(gm, ang, cx, cy);
                    DrawCentered(_tracerTex, cx, cy, len, w, WithA(TeamRim[s.team], 0.90f));
                    DrawCentered(_tracerTex, cx, cy, len * 0.72f, w * 0.48f, WithA(TeamHot[s.team], 0.95f));
                    GUI.matrix = gm;
                    DrawCentered(_dotTex, px, py, 6.5f, 6.5f, new Color(1f, 1f, 1f, 0.92f));
                }
                else if (s.skill == Skill.Snipe)
                {
                    float len = 104f, w = 16f;
                    float cx = px - dir.x * (len * 0.38f), cy = py - dir.y * (len * 0.38f);
                    GUI.matrix = Rotated(gm, ang, cx, cy);
                    DrawCentered(_snipeTex, cx, cy, len, w * 1.45f, WithA(TeamCol[s.team], 0.55f));
                    DrawCentered(_snipeTex, cx, cy, len, w * 0.75f, WithA(TeamRim[s.team], 0.96f));
                    DrawCentered(_snipeTex, cx, cy, len * 0.88f, w * 0.32f, new Color(1f, 1f, 1f, 0.98f));
                    GUI.matrix = gm;
                    float glint = 14f + 4f * Mathf.Sin(t * 28f + i);
                    DrawCentered(_starTex, px, py, glint, glint, WithA(TeamHot[s.team], 0.95f));
                }
            }
        }

        void DrawFlashes(Battle battle)
        {
            var flashes = battle.flashes;
            for (int i = 0; i < flashes.Count; i++)
            {
                var f = flashes[i];
                if (f.life <= 0f || f.team < 0 || f.team > 3) continue;
                float cx = f.p.x * Size, cy = f.p.y * Size;
                float r = f.radius * Size;
                float a = f.life * f.life;
                DrawCentered(_glowTex, cx, cy, r * 2.2f, r * 2.2f, WithA(TeamRim[f.team], 0.52f * a));
                float sr = r * (1.75f - 0.85f * f.life) / 0.80f * 2f;
                DrawCentered(_shockTex, cx, cy, sr, sr, WithA(TeamHot[f.team], 0.72f * f.life));
                DrawCentered(_starTex, cx, cy, r * 1.3f, r * 1.3f, new Color(1f, 1f, 1f, 0.78f * a));
            }
        }

        void DrawBases(Battle battle, float t, float dt, bool reset, Matrix4x4 gm)
        {
            float k = reset ? 1f : 1f - Mathf.Exp(-10f * dt);
            float ak = reset ? 1f : 1f - Mathf.Exp(-18f * dt);

            for (int i = 0; i < 4; i++)
            {
                var b = battle.bases[i];
                float cx = b.p.x * Size, cy = b.p.y * Size;
                float targetAng = Mathf.Atan2(b.dir.y, b.dir.x) * Mathf.Rad2Deg;
                _dispAng[i] = reset ? targetAng : Mathf.LerpAngle(_dispAng[i], targetAng, ak);

                float targetR = b.shield > 0.0
                    ? Mathf.Clamp(30f + 21f * Mathf.Sqrt(Mathf.Max(0f, (float)(b.shield / 25e6))), 30f, 65f)
                    : 30f;
                _dispShieldR[i] = reset ? targetR : Mathf.Lerp(_dispShieldR[i], targetR, k);
                _dispShieldA[i] = reset ? (b.alive && b.shield > 0.0 ? 1f : 0f) : Mathf.Lerp(_dispShieldA[i], b.alive && b.shield > 0.0 ? 1f : 0f, k);

                if (!b.alive)
                {
                    DrawDeathFx(b, i, cx, cy, t - b.deathTime, gm);
                    DrawCentered(_turretBaseTex, cx, cy, 32f, 32f, new Color(0.45f, 0.44f, 0.48f, 0.55f));
                    continue;
                }

                // Shield glass sphere + rim + white glints + hit hex grid
                if (_dispShieldA[i] > 0.01f)
                {
                    float sr = _dispShieldR[i];
                    float sa = _dispShieldA[i];
                    float pulse = 0.94f + 0.06f * Mathf.Sin(t * 2.4f + i * 1.57f);
                    float d = sr * 2f / 0.78f;

                    DrawCentered(_glowTex, cx, cy, sr * 2.65f, sr * 2.65f, WithA(TeamCol[i], 0.24f * sa * pulse));
                    DrawCentered(_shieldTex, cx, cy, d, d, WithA(TeamRim[i], 0.92f * sa));
                    GUI.matrix = Rotated(gm, Mathf.Sin(t * 0.55f + i) * 7f, cx, cy);
                    DrawCentered(_shieldGlintTex, cx, cy, d, d, new Color(1f, 1f, 1f, 0.88f * sa));
                    GUI.matrix = gm;

                    if (b.hit > 0.01f)
                    {
                        DrawCentered(_hexTex, cx, cy, d, d, WithA(Color.white, Mathf.Clamp01(b.hit * 0.95f) * sa));
                        float swD = d * (1.02f + (1f - b.hit) * 0.50f);
                        DrawCentered(_shockTex, cx, cy, swD, swD, new Color(1f, 1f, 1f, b.hit * 0.80f));
                    }
                }
                else if (b.hit > 0.01f)
                {
                    float d = 62f * (1f + (1f - b.hit) * 0.55f);
                    DrawCentered(_glowTex, cx, cy, 70f, 70f, WithA(TeamHot[i], b.hit * 0.65f));
                    DrawCentered(_shockTex, cx, cy, d, d, new Color(1f, 1f, 1f, b.hit * 0.85f));
                }

                // Exposed core warning glow when shield broken
                if (b.shield <= 0.0)
                {
                    float warn = 0.55f + 0.45f * Mathf.Sin(t * 10f + i);
                    DrawCentered(_glowTex, cx, cy, 46f, 46f, WithA(TeamCol[i], 0.55f * warn));
                }

                // Mechanical turret (32px logical base, 40px dual-barrel head)
                DrawCentered(_turretBaseTex, cx, cy, 32f, 32f, Color.white);
                DrawCentered(_glowTex, cx, cy, 18f, 18f, WithA(TeamRim[i], b.shield > 0.0 ? 0.55f : 0.90f));
                GUI.matrix = Rotated(gm, _dispAng[i], cx, cy);
                DrawCentered(_turretHeadTex, cx, cy, 40f, 40f, Color.white);
                float muzzlePower = b.ammo > 1000.0 ? 0.85f + 0.15f * Mathf.Sin(t * 24f + i) : 0.45f;
                DrawCentered(_glowTex, cx + 18f, cy - 2.3f, 10f, 10f, WithA(TeamRim[i], muzzlePower));
                DrawCentered(_glowTex, cx + 18f, cy + 2.3f, 10f, 10f, WithA(TeamRim[i], muzzlePower));
                DrawCentered(_dotTex, cx + 18.2f, cy - 2.3f, 3.6f, 3.6f, WithA(TeamHot[i], muzzlePower));
                DrawCentered(_dotTex, cx + 18.2f, cy + 2.3f, 3.6f, 3.6f, WithA(TeamHot[i], muzzlePower));
                GUI.matrix = gm;

                // Compact shield (above -32) & ammo (below +32) counters with geometric icons
                if (Math.Abs(b.shield - _lastShieldVal[i]) >= 1.0 || (b.shield <= 0.0 && _lastShieldVal[i] > 0.0) || _shieldTxt[i] == null)
                {
                    _lastShieldVal[i] = b.shield;
                    _shieldTxt[i] = FormatCompact(b.shield, false);
                }
                if (Math.Abs(b.ammo - _lastAmmoVal[i]) >= 1.0 || (b.ammo <= 0.0 && _lastAmmoVal[i] > 0.0) || _ammoTxt[i] == null)
                {
                    _lastAmmoVal[i] = b.ammo;
                    _ammoTxt[i] = FormatCompact(b.ammo, true);
                }

                DrawBadge(_shieldIconTex, _shieldTxt[i], _shieldStyle, cx, cy - 32f, 11f, b.shield > 0.0 ? 1f : 0.48f);
                DrawBadge(_bulletsIconTex, _ammoTxt[i], _ammoStyle, cx, cy + 32f, 9.5f, 0.96f);
            }
        }

        void DrawDeathFx(BaseState b, int team, float cx, float cy, float age, Matrix4x4 gm)
        {
            if (age < 0f || age > 6.5f) return;
            if (age < 0.9f)
            {
                float u = age / 0.9f;
                float flashA = (1f - u) * (1f - u);
                DrawCentered(_glowTex, cx, cy, 40f + u * 180f, 40f + u * 180f, WithA(TeamHot[team], 0.90f * flashA));
                float r1 = (24f + u * 125f) / 0.80f * 2f;
                float r2 = (12f + u * 86f) / 0.80f * 2f;
                DrawCentered(_shockTex, cx, cy, r1, r1, WithA(TeamRim[team], 0.88f * (1f - u)));
                DrawCentered(_shockTex, cx, cy, r2, r2, new Color(1f, 1f, 1f, 0.95f * flashA));
            }
            float pFade = Mathf.Clamp01(1f - age / 6.5f);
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

        void DrawOrbs(Battle battle, float t, Matrix4x4 gm)
        {
            var shots = battle.shots;
            for (int i = 0; i < shots.Count; i++)
            {
                var s = shots[i];
                if (s.skill != Skill.Orb || s.team < 0 || s.team > 3) continue;
                float cx = s.p.x * Size, cy = s.p.y * Size;
                float rPx = Mathf.Clamp(s.radius * Size, 12f, 56f);
                float coreD = rPx * 2f / 0.78f;
                float spinA = t * 145f + i * 73f;
                float spinB = -t * 102f + i * 41f;
                float wobX = Mathf.Cos(t * 2.1f + i) * rPx * 0.045f;
                float wobY = Mathf.Sin(t * 2.5f + i) * rPx * 0.045f;

                DrawCentered(_glowTex, cx, cy, rPx * 3.1f, rPx * 3.1f, WithA(TeamCol[s.team], 0.36f));

                GUI.matrix = Rotated(gm, spinA, cx, cy);
                DrawCentered(_orbStreamATex, cx, cy, rPx * 3.10f, rPx * 3.10f, WithA(TeamRim[s.team], 0.94f));
                GUI.matrix = gm;

                GUI.matrix = Rotated(gm, spinB, cx + wobX, cy + wobY);
                DrawCentered(_orbStreamBTex, cx + wobX, cy + wobY, rPx * 2.95f, rPx * 2.80f, WithA(TeamHot[s.team], 0.90f));
                GUI.matrix = gm;

                GUI.matrix = Rotated(gm, spinA * 0.55f + 135f, cx - wobY, cy + wobX);
                DrawCentered(_orbStreamBTex, cx - wobY, cy + wobX, rPx * 2.72f, rPx * 2.66f, WithA(Color.white, 0.55f));
                GUI.matrix = gm;

                DrawCentered(_orbCoreTex, cx, cy, coreD, coreD, Color.white);
                float rimD = rPx * 2f / 0.80f;
                DrawCentered(_shockTex, cx, cy, rimD, rimD, WithA(TeamRim[s.team], 0.72f));

                _orbStyle.fontSize = Mathf.Clamp(Mathf.RoundToInt(rPx * 0.52f), 9, 24);
                string txt = FormatCompact(s.energy, true);
                Rect tr = new Rect(cx - rPx * 1.15f, cy - 16f, rPx * 2.3f, 32f);
                DrawOutlinedLabel(tr, txt, _orbStyle, 1f);
            }
        }

        void DrawBadge(Texture2D icon, string text, GUIStyle style, float cx, float cy, float iconSz, float alpha)
        {
            _tmpContent.text = text;
            float textW = style.CalcSize(_tmpContent).x;
            float gap = 2f;
            float totalW = iconSz + gap + textW;
            float x0 = Mathf.Clamp(cx - totalW * 0.5f, 3f, Size - totalW - 3f);
            DrawTex(new Rect(x0, cy - iconSz * 0.5f + 1f, iconSz, iconSz), icon, new Color(0f, 0f, 0f, 0.78f * alpha));
            DrawTex(new Rect(x0, cy - iconSz * 0.5f, iconSz, iconSz), icon, new Color(1f, 1f, 1f, alpha));
            DrawOutlinedLabel(new Rect(x0 + iconSz + gap - 1f, cy - 9f, textW + 4f, 18f), text, style, alpha);
        }

        static void DrawOutlinedLabel(Rect r, string text, GUIStyle style, float alpha)
        {
            Color sh = new Color(0f, 0f, 0f, 0.88f * alpha);
            GUI.color = sh;
            GUI.Label(new Rect(r.x - 1f, r.y, r.width, r.height), text, style);
            GUI.Label(new Rect(r.x + 1f, r.y, r.width, r.height), text, style);
            GUI.Label(new Rect(r.x, r.y - 1f, r.width, r.height), text, style);
            GUI.Label(new Rect(r.x, r.y + 1f, r.width, r.height), text, style);
            GUI.color = new Color(1f, 1f, 1f, alpha);
            GUI.Label(r, text, style);
        }

        void EnsureStyles()
        {
            if (_shieldStyle != null) return;
            _shieldStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleLeft, fontStyle = FontStyle.Bold, fontSize = 11, padding = new RectOffset(), margin = new RectOffset(), clipping = TextClipping.Overflow, normal = { textColor = Color.white } };
            _ammoStyle = new GUIStyle(_shieldStyle) { fontSize = 9 };
            _orbStyle = new GUIStyle(_shieldStyle) { alignment = TextAnchor.MiddleCenter, fontSize = 14 };
        }

        static void DrawCentered(Texture2D tex, float cx, float cy, float w, float h, Color c) =>
            DrawTex(new Rect(cx - w * 0.5f, cy - h * 0.5f, w, h), tex, c);

        static void DrawTex(Rect r, Texture2D tex, Color c) { GUI.color = c; GUI.DrawTexture(r, tex, ScaleMode.StretchToFill, true); }
        static Color WithA(Color c, float a) => new Color(c.r, c.g, c.b, a);
        static float Hash(int n) { float s = Mathf.Sin(n * 12.9898f) * 43758.5453f; return s - Mathf.Floor(s); }
        static float Smooth(float e0, float e1, float x) { float t = Mathf.Clamp01((x - e0) / (e1 - e0)); return t * t * (3f - 2f * t); }

        static string FormatCompact(double v, bool orb)
        {
            if (v <= 0.0) return "0";
            if (v >= 1e9) return (v / 1e9).ToString("0.00") + "B";
            if (v >= 1e6) return v >= 100e6 && orb ? (v / 1e6).ToString("0") + "M" : v >= 10e6 ? (v / 1e6).ToString("0.0") + "M" : (v / 1e6).ToString("0.00") + "M";
            if (v >= 1e3) return v >= 100e3 && orb ? (v / 1e3).ToString("0") + "K" : v >= 10e3 ? (v / 1e3).ToString("0.0") + "K" : (v / 1e3).ToString("0.00") + "K";
            return v.ToString("0");
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Kill(_shieldTex); Kill(_shieldGlintTex); Kill(_hexTex); Kill(_turretBaseTex); Kill(_turretHeadTex);
            Kill(_orbCoreTex); Kill(_orbStreamATex); Kill(_orbStreamBTex); Kill(_glowTex); Kill(_shockTex);
            Kill(_starTex); Kill(_dotTex); Kill(_shardTex); Kill(_tracerTex); Kill(_snipeTex);
            Kill(_waveRingTex); Kill(_waveSegTex); Kill(_shieldIconTex); Kill(_bulletsIconTex);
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

        // y in fn is bottom-to-top (0..1); invert for screen-top cues where noted
        static Texture2D MakeShield(int s, bool glintOnly) => Bake(s, s, (u, v) =>
        {
            float dx = u * 2f - 1f, dy = 1f - v * 2f; // dy down
            float r = Mathf.Sqrt(dx * dx + dy * dy);
            float ang = Mathf.Atan2(dy, dx);
            float rimR = 0.78f;
            if (glintOnly)
            {
                float crisp = Mathf.Exp(-Mathf.Pow((r - rimR) / 0.015f, 2f)) * 0.90f;
                float a1 = Mathf.DeltaAngle(ang * Mathf.Rad2Deg, -132f) / 48f;
                float a2 = Mathf.DeltaAngle(ang * Mathf.Rad2Deg, 46f) / 34f;
                float arc1 = Mathf.Exp(-a1 * a1 * 2.1f) * Mathf.Exp(-Mathf.Pow((r - rimR * 0.93f) / 0.042f, 2f)) * 0.85f;
                float arc2 = Mathf.Exp(-a2 * a2 * 2.5f) * Mathf.Exp(-Mathf.Pow((r - rimR * 0.95f) / 0.030f, 2f)) * 0.55f;
                float spec = Mathf.Exp(-((dx + 0.36f) * (dx + 0.36f) + (dy + 0.42f) * (dy + 0.42f)) * 38f) * 0.75f;
                return new Color(1f, 1f, 1f, Mathf.Clamp01(crisp + arc1 + arc2 + spec));
            }
            float inner = r < rimR ? (0.04f + 0.22f * Mathf.Pow(r / rimR, 2.8f)) : 0f;
            float rim = Mathf.Exp(-Mathf.Pow((r - rimR) / 0.048f, 2f)) * 0.92f;
            float halo = Mathf.Exp(-Mathf.Pow((r - rimR) / 0.115f, 2f)) * 0.36f * Smooth(1.0f, 0.82f, r);
            float glass = r < rimR ? Mathf.Clamp01((-dx - dy) * 0.12f) * Smooth(rimR, 0.2f, r) : 0f;
            float a = Mathf.Clamp01(inner + rim + halo + glass);
            return new Color(1f, 1f, 1f, a);
        });

        static Texture2D MakeHexSphere(int s) => Bake(s, s, (u, v) =>
        {
            const float Sqrt3 = 1.7320508f;
            float dx = u * 2f - 1f, dy = v * 2f - 1f;
            float r = Mathf.Sqrt(dx * dx + dy * dy);
            float mask = Smooth(0.80f, 0.73f, r);
            if (mask <= 0.001f) return Color.clear;
            float qx = dx * 5.8f, qy = dy * 5.8f;
            float ax = Mathf.Repeat(qx + 0.5f, 1f) - 0.5f, ay = Mathf.Repeat(qy + Sqrt3 * 0.5f, Sqrt3) - Sqrt3 * 0.5f;
            float bx = Mathf.Repeat(qx, 1f) - 0.5f, by = Mathf.Repeat(qy, Sqrt3) - Sqrt3 * 0.5f;
            float gx, gy;
            if (ax * ax + ay * ay < bx * bx + by * by) { gx = Mathf.Abs(ax); gy = Mathf.Abs(ay); }
            else { gx = Mathf.Abs(bx); gy = Mathf.Abs(by); }
            float hexD = Mathf.Max(gx, gx * 0.5f + gy * 0.8660254f);
            float edge = Smooth(0.415f, 0.485f, hexD);
            float fresnel = 0.38f + 0.62f * Mathf.Pow(Mathf.Clamp01(r / 0.78f), 1.5f);
            return new Color(1f, 1f, 1f, Mathf.Clamp01((edge * 0.94f * fresnel + 0.09f * fresnel) * mask));
        });

        static Texture2D MakeTurretBase(int s) => Bake(s, s, (u, v) =>
        {
            float dx = u * 2f - 1f, dy = 1f - v * 2f;
            float r = Mathf.Sqrt(dx * dx + dy * dy);
            if (r > 1f) return Color.clear;
            float shadow = Smooth(1.0f, 0.84f, r) * 0.55f;
            if (r > 0.90f) return new Color(0f, 0f, 0f, shadow);
            float lit = Mathf.Clamp01(0.55f - dx * 0.38f - dy * 0.42f);
            float body = r > 0.74f ? Mathf.Lerp(0.18f, 0.46f, lit)
                : r > 0.56f ? Mathf.Lerp(0.08f, 0.22f, lit)
                : r > 0.38f ? Mathf.Lerp(0.24f, 0.56f, lit)
                : Mathf.Lerp(0.06f, 0.14f, lit);
            float bevel = Mathf.Exp(-Mathf.Pow((r - 0.88f) / 0.03f, 2f)) * 0.22f + Mathf.Exp(-Mathf.Pow((r - 0.54f) / 0.025f, 2f)) * 0.18f;
            for (int k = 0; k < 6; k++)
            {
                float a = k * Mathf.PI / 3f;
                float bx = dx - Mathf.Cos(a) * 0.65f, by = dy - Mathf.Sin(a) * 0.65f;
                float bd = Mathf.Sqrt(bx * bx + by * by);
                if (bd < 0.085f) body = bd < 0.038f ? 0.10f : 0.72f - (bx + by) * 1.4f;
            }
            float c = Mathf.Clamp01(body + bevel * lit);
            return new Color(c * 0.92f, c * 0.97f, c * 1.04f, Smooth(0.91f, 0.87f, r));
        });

        static Texture2D MakeTurretHead(int s) => Bake(s, s, (u, v) =>
        {
            float dx = u * 2f - 1f, dy = 1f - v * 2f; // +X forward muzzle
            float r = Mathf.Sqrt(dx * dx + dy * dy);
            float col = 0f, alpha = 0f;
            // Dual parallel brushed alloy barrels
            for (int side = -1; side <= 1; side += 2)
            {
                float by = dy - side * 0.115f;
                float halfW = (dx > 0.72f && dx < 0.89f) ? 0.072f : (dx > 0.42f && dx < 0.50f) ? 0.078f : 0.056f;
                if (dx >= 0.08f && dx <= 0.90f && Mathf.Abs(by) <= halfW)
                {
                    float cyl = Mathf.Sqrt(Mathf.Clamp01(1f - (by / halfW) * (by / halfW)));
                    float spec = Mathf.Clamp01(0.28f + 0.65f * cyl - by * 1.9f);
                    float darkBand = (dx > 0.50f && dx < 0.55f) || (dx > 0.70f && dx < 0.73f) ? 0.45f : 1f;
                    col = spec * darkBand;
                    if (dx > 0.86f && Mathf.Abs(by) < 0.032f) col = 0.06f;
                    alpha = Smooth(0.90f, 0.86f, dx) * Smooth(halfW, halfW - 0.015f, Mathf.Abs(by));
                }
            }
            // Central armored gunmetal turret housing
            if (r < 0.36f)
            {
                float ha = Smooth(0.36f, 0.32f, r);
                if (r > 0.14f || r < 0.06f)
                {
                    float lit = Mathf.Clamp01(0.50f - dx * 0.55f - dy * 0.55f);
                    float hc = r > 0.23f ? Mathf.Lerp(0.18f, 0.58f, lit) : r > 0.14f ? Mathf.Lerp(0.45f, 0.82f, lit) : 0.14f;
                    if (r < 0.26f && r > 0.21f) hc *= 0.45f;
                    col = Mathf.Lerp(col, hc, ha);
                    alpha = Mathf.Max(alpha, ha);
                }
                else
                {
                    // Transparent aperture ring so team core glows inside housing
                    col = 0.12f;
                    alpha = Mathf.Max(alpha, 0.18f);
                }
            }
            // Rear counterweight cap
            if (dx > -0.44f && dx < -0.18f && Mathf.Abs(dy) < 0.22f)
            {
                float lit = Mathf.Clamp01(0.48f - dy * 1.1f);
                col = Mathf.Lerp(col, 0.22f + 0.30f * lit, 0.85f);
                alpha = Mathf.Max(alpha, Smooth(-0.44f, -0.40f, dx) * Smooth(0.22f, 0.18f, Mathf.Abs(dy)));
            }
            return new Color(col * 0.94f, col * 0.98f, Mathf.Clamp01(col * 1.05f), alpha);
        });

        static Texture2D MakeOrbCore(int s) => Bake(s, s, (u, v) =>
        {
            float dx = u * 2f - 1f, dy = v * 2f - 1f;
            float r = Mathf.Sqrt(dx * dx + dy * dy);
            float a = Smooth(0.84f, 0.76f, r);
            float edge = Smooth(0.70f, 0.80f, r) * 0.12f;
            return new Color(edge, edge, edge, a);
        });

        static Texture2D MakeOrbStream(int s, bool alt) => Bake(s, s, (u, v) =>
        {
            float dx = u * 2f - 1f, dy = (v * 2f - 1f) * (alt ? 1.08f : 1f);
            float r = Mathf.Sqrt(dx * dx + dy * dy);
            if (r < 0.56f || r > 1f) return Color.clear;
            float ang = Mathf.Atan2(dy, dx);
            float mask = Smooth(0.56f, 0.64f, r) * Smooth(1.0f, 0.90f, r);
            float acc = 0f;
            int arms = alt ? 2 : 3;
            for (int k = 0; k < arms; k++)
            {
                float ph = k * (Mathf.PI * 2f / arms);
                float a = ang - ph;
                float sw = 0.74f + 0.11f * Mathf.Sin(a + (alt ? 0.5f : 0f)) + (alt ? 0.04f * Mathf.Cos(2f * a) : 0.05f * Mathf.Sin(3f * a));
                float thick = alt ? 0.022f : 0.036f;
                float line = Mathf.Exp(-Mathf.Pow((r - sw) / thick, 2f));
                float wisp = Mathf.Exp(-Mathf.Pow((r - (sw + 0.04f)) / 0.07f, 2f)) * 0.38f;
                float fadeArc = 0.35f + 0.65f * Mathf.Pow(0.5f + 0.5f * Mathf.Sin(a * (alt ? 1f : 1.5f)), 1.3f);
                acc += (line + wisp) * fadeArc;
            }
            float innerRim = Mathf.Exp(-Mathf.Pow((r - 0.65f) / 0.026f, 2f)) * (alt ? 0.65f : 0.45f);
            float aOut = Mathf.Clamp01((acc * 0.85f + innerRim) * mask);
            return new Color(1f, 1f, 1f, aOut);
        });

        static Texture2D MakeWaveRing(int s) => Bake(s, s, (u, v) =>
        {
            float dx = u * 2f - 1f, dy = v * 2f - 1f;
            float r = Mathf.Sqrt(dx * dx + dy * dy);
            float ang = Mathf.Atan2(dy, dx);
            float rimR = 0.86f;
            float edge = Mathf.Exp(-Mathf.Pow((r - rimR) / 0.022f, 2f)) * 0.96f;
            float glow = Mathf.Exp(-Mathf.Pow((r - rimR) / 0.065f, 2f)) * 0.42f;
            float skirt = r < rimR ? Mathf.Pow(Smooth(0.54f, rimR, r), 2.4f) * 0.30f : 0f;
            float dots = Mathf.Pow(0.5f + 0.5f * Mathf.Cos(ang * 44f), 14f) * Mathf.Exp(-Mathf.Pow((r - rimR) / 0.036f, 2f)) * 0.85f;
            return new Color(1f, 1f, 1f, Mathf.Clamp01(edge + glow + skirt + dots));
        });

        // Horizontal arc segment: top edge (v=1) faces outward normal
        static Texture2D MakeWaveSeg(int w, int h) => Bake(w, h, (u, v) =>
        {
            float yTop = 1f - v; // 0 = outer edge side, 1 = inner skirt
            float hWin = Smooth(0f, 0.16f, u) * Smooth(1f, 0.84f, u);
            float rim = Mathf.Exp(-Mathf.Pow((yTop - 0.24f) / 0.055f, 2f)) * 0.95f;
            float bloom = Mathf.Exp(-Mathf.Pow((yTop - 0.24f) / 0.16f, 2f)) * 0.40f;
            float skirt = yTop > 0.24f ? Mathf.Pow(1f - (yTop - 0.24f) / 0.76f, 2.3f) * 0.34f : 0f;
            float beads = 0f;
            for (int k = 0; k < 5; k++)
            {
                float bu = (u - (0.14f + k * 0.18f)) / 0.038f;
                float bv = (yTop - 0.24f) / 0.095f;
                beads += Mathf.Exp(-(bu * bu + bv * bv));
            }
            return new Color(1f, 1f, 1f, Mathf.Clamp01((rim + bloom + skirt + beads * 0.75f) * hWin));
        });

        static Texture2D MakeStreak(int w, int h, bool snipe) => Bake(w, h, (u, v) =>
        {
            float y = v * 2f - 1f;
            float head = snipe ? 0.90f : 0.80f;
            float along = u < head ? Smooth(0.02f, head, u) : Smooth(1f, head, u);
            float spineW = snipe ? (0.09f + 0.10f * along) : (0.14f + 0.28f * along);
            float haloW = snipe ? (0.34f + 0.18f * along) : (0.42f + 0.32f * along);
            float spine = Mathf.Exp(-Mathf.Pow(y / spineW, 2f)) * (snipe ? 0.98f : 0.92f) * Mathf.Pow(along, snipe ? 0.7f : 1.15f);
            float halo = Mathf.Exp(-Mathf.Pow(y / haloW, 2f)) * 0.48f * Mathf.Pow(along, 1.35f);
            float tip = Mathf.Exp(-((u - head) * (u - head) * (snipe ? 90f : 32f) + y * y * (snipe ? 6f : 4f))) * 0.85f;
            return new Color(1f, 1f, 1f, Mathf.Clamp01(spine + halo + tip));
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

        static Texture2D MakeStar(int s) => Bake(s, s, (u, v) =>
        {
            float dx = Mathf.Abs(u * 2f - 1f), dy = Mathf.Abs(v * 2f - 1f), r = Mathf.Sqrt(dx * dx + dy * dy);
            float core = Mathf.Exp(-r * r * 28f);
            float ray = (Mathf.Exp(-dy * 18f) * Smooth(0.95f, 0f, dx) + Mathf.Exp(-dx * 18f) * Smooth(0.95f, 0f, dy)) * 0.65f;
            return new Color(1f, 1f, 1f, Mathf.Clamp01(core + ray));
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
