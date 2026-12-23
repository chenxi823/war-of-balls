using System;
using System.Collections.Generic;
using UnityEngine;

namespace Tide
{
    public sealed class PinView : IDisposable
    {
        private const float BoardW = 372f;
        private const float BoardH = 480f;
        private const int Scale = 3;
        private const int BoardTexW = 372 * Scale;   // 1116
        private const int BoardTexH = 480 * Scale;   // 1440

        private const float LeftWall = 21f;
        private const float RightWall = 351f;
        private const float TopWall = 25f;
        private const float BeltClipLeft = 21f;
        private const float BeltClipRight = 351f;
        private const float BeltCenterY = 441f;
        private const float BeltPeriod = 330f;
        private const float BeltSpacing = 55f;
        private const float BeltOrigin = 20.5f;
        private const float BeltButtonW = 51f;
        private const float BeltButtonH = 27f;

        private const float PinFlashDuration = 0.2f;
        private const float ArcDuration = 0.32f;

        private static readonly Vector2 LauncherPivot = new Vector2(186f, 22f);
        private static readonly Rect LauncherRect = new Rect(172f, 12f, 28f, 36f);
        private static readonly Rect BoardRect = new Rect(0f, 0f, BoardW, BoardH);

        private static readonly Vector2[] Turrets =
        {
            new Vector2(435f, 62f),
            new Vector2(789f, 62f),
            new Vector2(435f, 418f),
            new Vector2(789f, 418f)
        };

        // Ruby, Emerald, Sapphire, Gold
        private static readonly Color[] TeamMain =
        {
            new Color(1.00f, 0.18f, 0.36f, 1f),
            new Color(0.11f, 0.90f, 0.54f, 1f),
            new Color(0.18f, 0.55f, 1.00f, 1f),
            new Color(1.00f, 0.68f, 0.15f, 1f)
        };

        private static readonly Color[] TeamBright =
        {
            new Color(1.00f, 0.58f, 0.68f, 1f),
            new Color(0.56f, 1.00f, 0.80f, 1f),
            new Color(0.58f, 0.84f, 1.00f, 1f),
            new Color(1.00f, 0.89f, 0.52f, 1f)
        };

        private static readonly Color[] TeamDeep =
        {
            new Color(0.24f, 0.03f, 0.07f, 1f),
            new Color(0.02f, 0.19f, 0.11f, 1f),
            new Color(0.03f, 0.09f, 0.24f, 1f),
            new Color(0.23f, 0.13f, 0.02f, 1f)
        };

        private static readonly Vector2[] PlaqueCenters =
        {
            new Vector2(43f, 257f),
            new Vector2(87.5f, 265f),
            new Vector2(133f, 273f),
            new Vector2(239f, 273f),
            new Vector2(284.5f, 265f),
            new Vector2(329f, 257f)
        };

        private static readonly int[] PlaqueDigits = { 8, 4, 2, 2, 4, 8 };

        private static readonly float[] DividerX = { 65f, 110f, 156f, 216f, 262f, 307f };
        private static readonly float[] DividerTopY = { 225f, 234f, 243f, 243f, 234f, 225f };
        private static readonly float[] DividerBotY = { 285f, 291f, 293f, 293f, 291f, 285f };

        private struct Spark
        {
            public bool active;
            public Vector2 p, v;
            public float age, life, size, drag;
            public Color col;
        }

        private struct Ring
        {
            public bool active;
            public Vector2 p;
            public float age, life, r0, r1;
            public Color col;
        }

        private struct Arc
        {
            public bool active;
            public int team;
            public Vector2 p0, p1, p2;
            public float age, life, width, seed;
            public bool ghost;
        }

        private struct PipePath
        {
            public Vector2[] pts;
            public float[] cumLen;
            public float totalLen;
        }

        private Texture2D _boardTex;
        private Texture2D _launcherTex;
        private Texture2D _pegTex;
        private Texture2D[] _marbleTex;
        private Texture2D[] _skillTex;
        private Texture2D _glowTex;
        private Texture2D _ringTex;
        private Texture2D _starTex;
        private Texture2D _trailTex;
        private Texture2D _wispTex;
        private Texture2D _sparkTex;
        private Texture2D _edgeFadeTex;

        private readonly PipePath[] _pipePaths;
        private readonly Spark[] _sparks;
        private readonly Ring[] _rings;
        private readonly Arc[] _arcs;
        private int _sparkCursor;
        private int _ringCursor;
        private int _arcCursor;

        private readonly Dictionary<long, string> _labelCache;
        private GUIStyle _labelStyle;
        private float _lastTime;
        private bool _hasTime;
        private const uint InitialFxSeed = 0x5A17C93Du;
        private uint _rng = InitialFxSeed;
        private bool _disposed;

        public PinView()
        {
            _sparks = new Spark[192];
            _rings = new Ring[32];
            _arcs = new Arc[24];
            _labelCache = new Dictionary<long, string>(128);
            PreseedLabels();

            _pipePaths = BuildPipePaths();

            _glowTex = BuildGlowTex(64);
            _ringTex = BuildRingTex(64);
            _starTex = BuildStarTex(64);
            _trailTex = BuildTrailTex(64, 16);
            _wispTex = BuildWispTex(64, 128);
            _sparkTex = BuildSparkTex(48, 12);
            _edgeFadeTex = BuildEdgeFadeTex(24, 4);
            _pegTex = BuildPegTex(60);
            _launcherTex = BuildLauncherTex(84, 108);

            _marbleTex = new Texture2D[4];
            for (int t = 0; t < 4; t++)
            {
                _marbleTex[t] = BuildMarbleTex(96, t);
            }

            _skillTex = new Texture2D[5];
            for (int s = 0; s < 5; s++)
            {
                _skillTex[s] = BuildSkillTex(156, 84, (Skill)s);
            }

            _boardTex = BuildBoardTex();
        }

        internal void Reset()
        {
            Array.Clear(_sparks, 0, _sparks.Length);
            Array.Clear(_rings, 0, _rings.Length);
            Array.Clear(_arcs, 0, _arcs.Length);
            _sparkCursor = _ringCursor = _arcCursor = 0;
            _rng = InitialFxSeed;
            _hasTime = false;
        }

        public void Draw(PinTable table, float time)
        {
            if (_disposed || table == null) return;

            float dt = 0f;
            if (_hasTime)
            {
                float d = time - _lastTime;
                if (d > 0f) dt = d > 0.05f ? 0.05f : d;
            }
            else
            {
                _hasTime = true;
            }
            _lastTime = time;
            StepFx(dt);

            EnsureStyles();

            Color savedColor = GUI.color;
            Matrix4x4 savedMatrix = GUI.matrix;

            try
            {
                // 1. Static 3x machined pinball chassis, brushed navy slate, scoops, plaques, return pipes.
                GUI.color = Color.white;
                GUI.DrawTexture(BoardRect, _boardTex);

                // 2. Subtle animated jade beacon glints near top launcher chevrons and side rail channels.
                DrawJadeAccents(time);

                // 3. Animated central blue wind wisps (air cushion between the two x2 banks).
                DrawWindWisps(time);

                // 4. Bottom scrolling silver embossed skill belt clipped cleanly to x: 21..351.
                DrawBelt(table.offset);

                // 5. Moving glowing pipe light dots travelling along return pipes & rail channels.
                DrawPipeLights(table.pipes);

                // 6. Exact 17 steel socket pegs + flash glints.
                DrawPegs(table.pins, table.flash);

                // 7. Rotating polished dark metal launcher pivoting at (186, 22).
                GUI.color = Color.white;
                GUI.matrix = TideGui.Rotated(savedMatrix, -table.angle, LauncherPivot);
                GUI.DrawTexture(LauncherRect, _launcherTex);
                GUI.matrix = savedMatrix;

                // 8. Marble tapering colored trails + glass marbles.
                DrawBalls(table.balls, time);

                // 9. Impact/redeem shockwave rings & velocity-aligned spark needles.
                DrawRings();
                DrawSparks();

                // 10. Crisp 3x scaled compact k/M numbers above marbles.
                DrawBallLabels(table.balls, savedMatrix);

                // 11. Curved glowing energy arcs to arena turrets (only element drawn past x=372).
                DrawArcs(savedMatrix, time);
            }
            finally
            {
                GUI.matrix = savedMatrix;
                GUI.color = savedColor;
            }
        }

        public void Impact(int team, Vector2 p, int kind)
        {
            if (_disposed) return;
            int t = ClampTeam(team);
            Color main = TeamMain[t];
            Color bright = TeamBright[t];

            if (kind == 0) // Peg hit
            {
                SpawnRing(p, 3f, 15f, 0.20f, new Color(bright.r, bright.g, bright.b, 0.72f));
                for (int i = 0; i < 5; i++)
                {
                    float a = RandRange(0f, Mathf.PI * 2f);
                    float sp = RandRange(45f, 125f);
                    Color c = (i & 1) == 0 ? Color.Lerp(bright, Color.white, 0.55f) : main;
                    SpawnSpark(p, new Vector2(Mathf.Cos(a) * sp, Mathf.Sin(a) * sp), RandRange(0.14f, 0.23f), RandRange(1.4f, 2.5f), 5.5f, c);
                }
            }
            else if (kind == 1) // Wall / divider hit
            {
                SpawnRing(p, 2f, 10f, 0.14f, new Color(bright.r, bright.g, bright.b, 0.45f));
                for (int i = 0; i < 3; i++)
                {
                    float a = RandRange(0f, Mathf.PI * 2f);
                    float sp = RandRange(30f, 88f);
                    SpawnSpark(p, new Vector2(Mathf.Cos(a) * sp, Mathf.Sin(a) * sp), RandRange(0.10f, 0.17f), RandRange(1.1f, 1.9f), 6.0f, bright);
                }
            }
            else if (kind == 2) // Multiplier scoop capture
            {
                Color gold = new Color(1.0f, 0.88f, 0.52f, 1f);
                SpawnRing(p, 4f, 26f, 0.30f, new Color(gold.r, gold.g, gold.b, 0.90f));
                SpawnRing(p, 3f, 18f, 0.22f, new Color(bright.r, bright.g, bright.b, 0.85f));
                for (int i = 0; i < 12; i++)
                {
                    float a = RandRange(-Mathf.PI * 0.92f, -Mathf.PI * 0.08f);
                    float sp = RandRange(65f, 170f);
                    Color c = (i % 3 == 0) ? gold : (i % 3 == 1 ? Color.white : main);
                    SpawnSpark(p, new Vector2(Mathf.Cos(a) * sp, Mathf.Sin(a) * sp), RandRange(0.22f, 0.38f), RandRange(1.6f, 3.0f), 4.2f, c);
                }
            }
            else // Launcher fire
            {
                for (int i = 0; i < 4; i++)
                {
                    float a = RandRange(Mathf.PI * 0.25f, Mathf.PI * 0.75f);
                    float sp = RandRange(45f, 110f);
                    SpawnSpark(p, new Vector2(Mathf.Cos(a) * sp, Mathf.Sin(a) * sp), RandRange(0.12f, 0.19f), RandRange(1.2f, 2.2f), 5.0f, Color.Lerp(bright, Color.white, 0.4f));
                }
            }
        }

        public void Redeem(int team, Skill skill, double amount, Vector2 p, bool ghost)
        {
            if (_disposed) return;
            int t = ClampTeam(team);
            Color main = TeamMain[t];
            Color bright = TeamBright[t];

            float mag = 0.2f;
            if (amount > 16.0 && !double.IsNaN(amount) && !double.IsInfinity(amount))
            {
                mag = Mathf.Clamp01((float)((Math.Log(amount, 2.0) - 4.0) / 25.0));
            }

            Vector2 origin = new Vector2(Mathf.Clamp(p.x, LeftWall + 2f, RightWall - 2f), Mathf.Clamp(p.y, 16f, 430f));

            // Bonus burst sparks & floor rings at redemption site.
            SpawnRing(origin, 4f, 28f + 16f * mag, 0.30f, new Color(bright.r, bright.g, bright.b, 0.95f));
            SpawnRing(origin, 2f, 18f + 10f * mag, 0.22f, new Color(1f, 1f, 1f, ghost ? 0.95f : 0.75f));

            int sparkCount = ghost ? 20 : 12 + (int)(mag * 8f);
            for (int i = 0; i < sparkCount; i++)
            {
                float a = RandRange(-Mathf.PI * 0.96f, -Mathf.PI * 0.04f);
                float sp = RandRange(65f, 195f + 75f * mag);
                Color c;
                int m = i % 3;
                if (m == 0) c = Color.Lerp(bright, Color.white, ghost ? 0.78f : 0.55f);
                else if (m == 1) c = main;
                else c = Color.Lerp(main, Color.white, 0.25f);
                SpawnSpark(origin, new Vector2(Mathf.Cos(a) * sp, Mathf.Sin(a) * sp), RandRange(0.24f, 0.44f), RandRange(1.6f, 3.2f), 3.8f, c);
            }

            // Curved color energy arc lasting exactly 0.32s to corresponding arena turret.
            Vector2 target = Turrets[t];
            float mx = (origin.x + target.x) * 0.5f;
            float my = (origin.y + target.y) * 0.5f;
            float bowX = ((t & 1) == 0 ? -42f : 28f) + RandRange(-22f, 22f);
            float bowY = ((t & 2) == 0 ? -56f : 28f) + RandRange(-18f, 18f);
            Vector2 ctrl = new Vector2(Mathf.Clamp(mx + bowX, 26f, 826f), Mathf.Clamp(my + bowY, 22f, 458f));

            ref Arc arc = ref _arcs[_arcCursor];
            _arcCursor = (_arcCursor + 1) % _arcs.Length;
            arc.active = true;
            arc.team = t;
            arc.p0 = origin;
            arc.p1 = ctrl;
            arc.p2 = target;
            arc.age = 0f;
            arc.life = ArcDuration;
            arc.width = (ghost ? 5.2f : 3.2f) + mag * 3.0f;
            arc.seed = RandRange(0f, 100f);
            arc.ghost = ghost;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            DestroyTex(ref _boardTex);
            DestroyTex(ref _launcherTex);
            DestroyTex(ref _pegTex);
            DestroyTex(ref _glowTex);
            DestroyTex(ref _ringTex);
            DestroyTex(ref _starTex);
            DestroyTex(ref _trailTex);
            DestroyTex(ref _wispTex);
            DestroyTex(ref _sparkTex);
            DestroyTex(ref _edgeFadeTex);

            if (_marbleTex != null)
            {
                for (int i = 0; i < _marbleTex.Length; i++) DestroyTex(ref _marbleTex[i]);
                _marbleTex = null;
            }
            if (_skillTex != null)
            {
                for (int i = 0; i < _skillTex.Length; i++) DestroyTex(ref _skillTex[i]);
                _skillTex = null;
            }
        }

        // =====================================================================
        // Runtime Draw Passes (zero per-frame allocations)
        // =====================================================================

        private void EnsureStyles()
        {
            if (_labelStyle != null) return;
            _labelStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 26,
                fontStyle = FontStyle.Bold,
                wordWrap = false,
                clipping = TextClipping.Overflow,
                padding = new RectOffset(0, 0, 0, 0),
                margin = new RectOffset(0, 0, 0, 0),
                richText = false
            };
            _labelStyle.normal.textColor = Color.white;
        }

        private void StepFx(float dt)
        {
            if (dt <= 0f) return;

            for (int i = 0; i < _sparks.Length; i++)
            {
                if (!_sparks[i].active) continue;
                _sparks[i].age += dt;
                if (_sparks[i].age >= _sparks[i].life)
                {
                    _sparks[i].active = false;
                    continue;
                }
                float damp = Mathf.Exp(-_sparks[i].drag * dt);
                _sparks[i].v.x *= damp;
                _sparks[i].v.y = _sparks[i].v.y * damp + 120f * dt;
                _sparks[i].p.x += _sparks[i].v.x * dt;
                _sparks[i].p.y += _sparks[i].v.y * dt;
            }

            for (int i = 0; i < _rings.Length; i++)
            {
                if (!_rings[i].active) continue;
                _rings[i].age += dt;
                if (_rings[i].age >= _rings[i].life) _rings[i].active = false;
            }

            for (int i = 0; i < _arcs.Length; i++)
            {
                if (!_arcs[i].active) continue;
                _arcs[i].age += dt;
                if (_arcs[i].age >= _arcs[i].life) _arcs[i].active = false;
            }
        }

        private void DrawJadeAccents(float time)
        {
            float pulse = 0.62f + 0.30f * Mathf.Sin(time * 2.4f);
            GUI.color = new Color(0.40f, 0.96f, 0.78f, 0.20f * pulse);
            GUI.DrawTexture(new Rect(142f, 10f, 18f, 14f), _glowTex);
            GUI.DrawTexture(new Rect(212f, 10f, 18f, 14f), _glowTex);

            float sidePulse = 0.55f + 0.35f * Mathf.Sin(time * 1.9f + 1.1f);
            GUI.color = new Color(0.38f, 0.95f, 0.76f, 0.16f * sidePulse);
            GUI.DrawTexture(new Rect(6f, 58f, 12f, 18f), _glowTex);
            GUI.DrawTexture(new Rect(354f, 58f, 12f, 18f), _glowTex);
            GUI.DrawTexture(new Rect(6f, 342f, 12f, 18f), _glowTex);
            GUI.DrawTexture(new Rect(354f, 342f, 12f, 18f), _glowTex);
        }

        private void DrawWindWisps(float time)
        {
            // Soft cool-blue air cushion ambient base between the x2 banks (x: 158..214, y: 202..272)
            float breathe = 0.85f + 0.15f * Mathf.Sin(time * 2.1f);
            GUI.color = new Color(0.34f, 0.70f, 0.92f, 0.16f * breathe);
            GUI.DrawTexture(new Rect(146f, 204f, 80f, 82f), _glowTex);
            GUI.color = new Color(0.46f, 0.82f, 1.00f, 0.14f * breathe);
            GUI.DrawTexture(new Rect(160f, 232f, 52f, 44f), _glowTex);

            // 9 curving upward-drifting translucent wind wisps fanning slightly outward.
            Matrix4x4 baseM = GUI.matrix;
            for (int i = 0; i < 9; i++)
            {
                float seed = i * 1.372f;
                float cycle = (time * (0.48f + (i % 3) * 0.11f) + i * 0.111f) % 1f;
                float fade = Mathf.Sin(cycle * Mathf.PI);
                fade *= fade;

                float fan = (i - 4) * 0.25f; // -1 .. +1
                float spread = 4f + cycle * 20f;
                float sway = Mathf.Sin(time * 2.3f + seed + cycle * 3.0f) * 3.2f;
                float cx = 186f + fan * spread + sway;
                float cy = 266f - cycle * 50f;
                float w = 9f + cycle * 11f;
                float h = 22f + cycle * 24f;
                float ang = fan * (16f + cycle * 18f) + Mathf.Cos(time * 1.8f + seed) * 5f;

                float alpha = (0.16f + (i % 2) * 0.08f) * fade;
                GUI.color = new Color(0.58f, 0.86f, 1.00f, alpha);
                GUI.matrix = TideGui.Rotated(baseM, ang, new Vector2(cx, cy));
                GUI.DrawTexture(new Rect(cx - w * 0.5f, cy - h * 0.5f, w, h), _wispTex);
            }
            GUI.matrix = baseM;
        }

        private void DrawBelt(float offset)
        {
            Skill[] belt = PinTable.belt;
            int count = belt.Length;
            float halfW = BeltButtonW * 0.5f;
            float y = BeltCenterY - BeltButtonH * 0.5f;

            GUI.color = Color.white;
            for (int i = 0; i < count; i++)
            {
                float u = (48f - BeltOrigin) + i * BeltSpacing + offset;
                u %= BeltPeriod;
                if (u < 0f) u += BeltPeriod;
                float baseCx = BeltOrigin + u;

                Texture2D tex = _skillTex[(int)belt[i]];
                DrawClippedBeltButton(baseCx - BeltPeriod, y, BeltButtonW, BeltButtonH, halfW, tex);
                DrawClippedBeltButton(baseCx, y, BeltButtonW, BeltButtonH, halfW, tex);
                DrawClippedBeltButton(baseCx + BeltPeriod, y, BeltButtonW, BeltButtonH, halfW, tex);
            }

            // Subtle dark edge vignette inside trough slots so scrolling buttons tuck naturally under chrome rails.
            Matrix4x4 baseM = GUI.matrix;
            GUI.color = Color.white;
            GUI.DrawTexture(new Rect(BeltClipLeft, 425.5f, 11f, 31f), _edgeFadeTex);
            GUI.matrix = TideGui.Rotated(baseM, 180f, new Vector2(BeltClipRight - 5.5f, 441f));
            GUI.DrawTexture(new Rect(BeltClipRight - 11f, 425.5f, 11f, 31f), _edgeFadeTex);
            GUI.matrix = baseM;
        }

        private static void DrawClippedBeltButton(float cx, float y, float w, float h, float halfW, Texture2D tex)
        {
            float left = cx - halfW;
            float right = cx + halfW;
            if (right <= BeltClipLeft || left >= BeltClipRight) return;

            float cl = left < BeltClipLeft ? BeltClipLeft : left;
            float cr = right > BeltClipRight ? BeltClipRight : right;
            float u0 = (cl - left) / w;
            float u1 = (cr - left) / w;

            GUI.DrawTextureWithTexCoords(
                new Rect(cl, y, cr - cl, h),
                tex,
                new Rect(u0, 0f, u1 - u0, 1f),
                true);
        }

        private void DrawPipeLights(List<PipeLight> pipes)
        {
            if (pipes == null) return;
            for (int i = 0; i < pipes.Count; i++)
            {
                PipeLight pl = pipes[i];
                if (pl == null) continue;
                int slot = pl.slot;
                if (slot < 0 || slot >= _pipePaths.Length) continue;
                int t = ClampTeam(pl.team);
                Color main = TeamMain[t];
                Color bright = TeamBright[t];
                float prog = Mathf.Clamp01(pl.progress);

                // Trailing luminous comet beads inside the glass pipe / chrome rail channel.
                for (int k = 3; k >= 0; k--)
                {
                    float tp = prog - k * 0.030f;
                    if (tp < 0f) continue;
                    Vector2 pos = SamplePipe(_pipePaths[slot], tp);
                    if (k == 0)
                    {
                        GUI.color = new Color(main.r, main.g, main.b, 0.58f);
                        GUI.DrawTexture(new Rect(pos.x - 9f, pos.y - 9f, 18f, 18f), _glowTex);
                        GUI.color = new Color(bright.r, bright.g, bright.b, 0.92f);
                        GUI.DrawTexture(new Rect(pos.x - 4.4f, pos.y - 4.4f, 8.8f, 8.8f), _glowTex);
                        GUI.color = Color.white;
                        GUI.DrawTexture(new Rect(pos.x - 2.3f, pos.y - 2.3f, 4.6f, 4.6f), _glowTex);
                    }
                    else
                    {
                        float f = 1f - k * 0.25f;
                        float sz = 7.5f - k * 1.4f;
                        GUI.color = new Color(main.r, main.g, main.b, 0.52f * f);
                        GUI.DrawTexture(new Rect(pos.x - sz, pos.y - sz, sz * 2f, sz * 2f), _glowTex);
                        GUI.color = new Color(bright.r, bright.g, bright.b, 0.65f * f);
                        GUI.DrawTexture(new Rect(pos.x - sz * 0.36f, pos.y - sz * 0.36f, sz * 0.72f, sz * 0.72f), _glowTex);
                    }
                }
            }
        }

        private void DrawPegs(Vector2[] pins, float[] flash)
        {
            if (pins == null) return;
            int n = pins.Length;
            GUI.color = Color.white;
            for (int i = 0; i < n; i++)
            {
                Vector2 p = pins[i];
                GUI.DrawTexture(new Rect(p.x - 10f, p.y - 10f, 20f, 20f), _pegTex);
            }

            if (flash == null) return;
            int fn = flash.Length < n ? flash.Length : n;
            for (int i = 0; i < fn; i++)
            {
                float f = flash[i];
                if (f <= 0f) continue;
                float u = Mathf.Clamp01(f / PinFlashDuration);
                Vector2 p = pins[i];

                // Soft ice-white radial flash + crisp diamond star glint on hit.
                float g = 10f + 12f * u;
                GUI.color = new Color(0.76f, 0.94f, 1.00f, 0.65f * u);
                GUI.DrawTexture(new Rect(p.x - g, p.y - g, g * 2f, g * 2f), _glowTex);

                float s = 8f + 10f * u;
                GUI.color = new Color(1.00f, 1.00f, 1.00f, 0.95f * u);
                GUI.DrawTexture(new Rect(p.x - s, p.y - s, s * 2f, s * 2f), _starTex);
            }
        }

        private void DrawBalls(List<Marble> balls, float time)
        {
            if (balls == null || balls.Count == 0) return;

            Matrix4x4 baseM = GUI.matrix;

            // Pass 1: Colored tapering trails behind all marbles.
            for (int i = 0; i < balls.Count; i++)
            {
                Marble m = balls[i];
                if (m == null) continue;
                float dx = m.p.x - m.old.x;
                float dy = m.p.y - m.old.y;
                float lenSq = dx * dx + dy * dy;
                if (lenSq < 0.36f) continue;

                float len = Mathf.Sqrt(lenSq);
                float drawnLen = Mathf.Min(36f, len * 2.1f + m.radius * 0.4f);
                float ang = Mathf.Atan2(dy, dx) * Mathf.Rad2Deg;
                int t = ClampTeam(m.team);
                Color main = TeamMain[t];
                Color bright = TeamBright[t];
                float alpha = m.ghost ? 0.42f : 0.72f;

                GUI.matrix = TideGui.Rotated(baseM, ang, m.p);

                // Wider soft colored glow taper.
                float wOuter = Mathf.Max(5.5f, m.radius * 1.45f);
                GUI.color = new Color(main.r, main.g, main.b, alpha * 0.62f);
                GUI.DrawTexture(new Rect(m.p.x - drawnLen, m.p.y - wOuter * 0.5f, drawnLen + 1.5f, wOuter), _trailTex);

                // Sharper bright inner core taper.
                float wInner = Mathf.Max(2.2f, m.radius * 0.56f);
                GUI.color = new Color(bright.r, bright.g, bright.b, alpha * 0.90f);
                GUI.DrawTexture(new Rect(m.p.x - drawnLen * 0.80f, m.p.y - wInner * 0.5f, drawnLen * 0.80f + 1f, wInner), _trailTex);
            }
            GUI.matrix = baseM;

            // Pass 2: Rich jewel glass marbles.
            for (int i = 0; i < balls.Count; i++)
            {
                Marble m = balls[i];
                if (m == null) continue;
                int t = ClampTeam(m.team);
                float r = Mathf.Max(4f, m.radius);

                // Sprite includes shadow & subtle caustic halo padding (radius occupies 34/48 of half-size).
                float drawHalf = r * (48f / 34f);

                if (m.ghost)
                {
                    float pulse = 0.58f + 0.16f * Mathf.Sin(time * 9f + i * 1.1f);
                    Color main = TeamMain[t];
                    GUI.color = new Color(main.r, main.g, main.b, 0.34f * pulse);
                    GUI.DrawTexture(new Rect(m.p.x - drawHalf * 1.35f, m.p.y - drawHalf * 1.35f, drawHalf * 2.7f, drawHalf * 2.7f), _glowTex);
                    GUI.color = new Color(1f, 1f, 1f, pulse);
                }
                else
                {
                    GUI.color = Color.white;
                }

                GUI.DrawTexture(new Rect(m.p.x - drawHalf, m.p.y - drawHalf, drawHalf * 2f, drawHalf * 2f), _marbleTex[t]);

                if (m.ghost)
                {
                    GUI.color = new Color(0.92f, 0.97f, 1f, 0.65f);
                    GUI.DrawTexture(new Rect(m.p.x - r * 1.28f, m.p.y - r * 1.28f, r * 2.56f, r * 2.56f), _ringTex);
                }
            }
        }

        private void DrawRings()
        {
            for (int i = 0; i < _rings.Length; i++)
            {
                ref Ring rg = ref _rings[i];
                if (!rg.active) continue;
                float u = rg.age / rg.life;
                float ease = 1f - (1f - u) * (1f - u);
                float r = rg.r0 + (rg.r1 - rg.r0) * ease;
                float a = rg.col.a * (1f - u);
                GUI.color = new Color(rg.col.r, rg.col.g, rg.col.b, a);
                GUI.DrawTexture(new Rect(rg.p.x - r, rg.p.y - r, r * 2f, r * 2f), _ringTex);
            }
        }

        private void DrawSparks()
        {
            Matrix4x4 baseM = GUI.matrix;
            for (int i = 0; i < _sparks.Length; i++)
            {
                ref Spark sp = ref _sparks[i];
                if (!sp.active) continue;
                float u = sp.age / sp.life;
                float alpha = (1f - u);
                alpha *= alpha;

                float speed = sp.v.magnitude;
                float len = Mathf.Clamp(speed * 0.055f + sp.size * 1.6f, 3.2f, 14f);
                float thick = sp.size * (0.65f + 0.55f * (1f - u));
                float ang = Mathf.Atan2(sp.v.y, sp.v.x) * Mathf.Rad2Deg;

                GUI.matrix = TideGui.Rotated(baseM, ang, sp.p);
                GUI.color = new Color(sp.col.r, sp.col.g, sp.col.b, alpha);
                GUI.DrawTexture(new Rect(sp.p.x - len * 0.72f, sp.p.y - thick * 0.5f, len, thick), _sparkTex);
            }
            GUI.matrix = baseM;
        }

        private void DrawBallLabels(List<Marble> balls, Matrix4x4 baseM)
        {
            if (balls == null || balls.Count == 0) return;

            for (int i = 0; i < balls.Count; i++)
            {
                Marble m = balls[i];
                if (m == null) continue;
                string txt = FormatCompact(m.value);

                float lx = Mathf.Clamp(m.p.x, LeftWall + 12f, RightWall - 12f);
                float ly = m.p.y - m.radius - 6.8f;
                if (ly < 10f) ly = m.p.y + m.radius + 7.2f;

                float scaleFactor = m.value >= 1000000.0 ? 1.07f : 1.0f;
                float inv = scaleFactor / 3f;

                GUI.matrix = baseM * Matrix4x4.TRS(new Vector3(lx, ly, 0f), Quaternion.identity, new Vector3(inv, inv, 1f));
                Rect rMain = new Rect(-110f, -20f, 220f, 40f);
                Rect rShadow = new Rect(-108.4f, -17.2f, 220f, 40f);
                Rect rOutline = new Rect(-111.2f, -19.2f, 220f, 40f);

                float alpha = m.ghost ? 0.85f : 1.0f;
                GUI.color = new Color(0f, 0f, 0f, 0.78f * alpha);
                GUI.Label(rShadow, txt, _labelStyle);
                GUI.color = new Color(0f, 0f, 0f, 0.42f * alpha);
                GUI.Label(rOutline, txt, _labelStyle);

                GUI.color = m.ghost ? new Color(0.92f, 0.97f, 1f, 0.95f) : Color.white;
                GUI.Label(rMain, txt, _labelStyle);
            }
            GUI.matrix = baseM;
        }

        private void DrawArcs(Matrix4x4 baseM, float time)
        {
            const int Segments = 20;
            for (int i = 0; i < _arcs.Length; i++)
            {
                ref Arc arc = ref _arcs[i];
                if (!arc.active) continue;

                float u = Mathf.Clamp01(arc.age / arc.life);
                float env = u < 0.16f ? (u / 0.16f) : Mathf.Pow(1f - (u - 0.16f) / 0.84f, 1.35f);
                float headT = Mathf.Clamp01(u * 1.48f);

                Color main = TeamMain[arc.team];
                Color bright = TeamBright[arc.team];

                Vector2 prev = EvalQuad(arc.p0, arc.p1, arc.p2, 0f);
                for (int s = 1; s <= Segments; s++)
                {
                    float t = s / (float)Segments;
                    if (t > headT + 0.04f) break;
                    Vector2 curr = EvalQuad(arc.p0, arc.p1, arc.p2, t);

                    // Subtle electric lateral jitter for energy wire liveliness.
                    float envSin = Mathf.Sin(t * Mathf.PI);
                    float wob = Mathf.Sin(t * 21f + time * 38f + arc.seed) * 3.4f * envSin * (1f - u * 0.5f);
                    Vector2 segD = curr - prev;
                    float segLen = segD.magnitude;
                    if (segLen < 0.5f) { prev = curr; continue; }

                    Vector2 n = new Vector2(-segD.y / segLen, segD.x / segLen);
                    Vector2 drawCurr = curr + n * wob;
                    Vector2 d = drawCurr - prev;
                    float len = d.magnitude;
                    float ang = Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg;
                    float segFade = env * (0.45f + 0.55f * Mathf.Clamp01(1f - Mathf.Abs(t - headT) * 1.15f));

                    GUI.matrix = TideGui.Rotated(baseM, ang, prev);

                    // Outer luminous team-colored wire glow.
                    float ow = arc.width * (2.6f - 0.8f * t);
                    GUI.color = new Color(main.r, main.g, main.b, 0.58f * segFade);
                    GUI.DrawTexture(new Rect(prev.x - 1.5f, prev.y - ow * 0.5f, len + 3.0f, ow), _sparkTex);

                    // Crisp bright inner core filament.
                    float iw = arc.width * (0.85f - 0.25f * t);
                    GUI.color = new Color(
                        Mathf.Lerp(bright.r, 1f, 0.58f),
                        Mathf.Lerp(bright.g, 1f, 0.58f),
                        Mathf.Lerp(bright.b, 1f, 0.58f),
                        0.96f * segFade);
                    GUI.DrawTexture(new Rect(prev.x - 1f, prev.y - iw * 0.5f, len + 2f, iw), _sparkTex);

                    prev = drawCurr;
                }
                GUI.matrix = baseM;

                // Bright racing energy head bead.
                Vector2 headPos = EvalQuad(arc.p0, arc.p1, arc.p2, headT);
                float hs = (7f + arc.width * 1.9f) * env;
                GUI.color = new Color(main.r, main.g, main.b, 0.72f * env);
                GUI.DrawTexture(new Rect(headPos.x - hs * 1.3f, headPos.y - hs * 1.3f, hs * 2.6f, hs * 2.6f), _glowTex);
                GUI.color = new Color(1f, 1f, 1f, 0.95f * env);
                GUI.DrawTexture(new Rect(headPos.x - hs * 0.52f, headPos.y - hs * 0.52f, hs * 1.04f, hs * 1.04f), _glowTex);

                // Turret arrival flare when pulse lands.
                if (u > 0.55f)
                {
                    float fu = (u - 0.55f) / 0.45f;
                    float fr = 12f + 22f * fu;
                    GUI.color = new Color(bright.r, bright.g, bright.b, 0.85f * (1f - fu));
                    GUI.DrawTexture(new Rect(arc.p2.x - fr, arc.p2.y - fr, fr * 2f, fr * 2f), _ringTex);
                    GUI.color = new Color(1f, 1f, 1f, 0.72f * (1f - fu));
                    GUI.DrawTexture(new Rect(arc.p2.x - 11f, arc.p2.y - 11f, 22f, 22f), _starTex);
                }
            }
        }

        // =====================================================================
        // Static 3x Board Procedural Baking (< 0.2s single pass + tight stamps)
        // =====================================================================

        private static Texture2D BuildBoardTex()
        {
            const int W = BoardTexW;
            const int H = BoardTexH;
            var px = new Color32[W * H];

            // Precompute 1D vertical background luminance curve for interior navy graphite.
            var bgBaseR = new float[H];
            var bgBaseG = new float[H];
            var bgBaseB = new float[H];
            for (int py = 0; py < H; py++)
            {
                float y = py / (float)Scale;
                float t = Mathf.Clamp01((y - 25f) / 398f);
                // Slightly lifted cool slate in upper-middle, rich darker navy near bottom.
                float midLift = Mathf.Exp(-((t - 0.48f) * (t - 0.48f)) / 0.14f);
                bgBaseR[py] = 24f + midLift * 14f - t * 3f;
                bgBaseG[py] = 33f + midLift * 19f - t * 4f;
                bgBaseB[py] = 45f + midLift * 24f - t * 5f;
            }

            // Pass 1: Fast full-board outer chrome double-rail frame, playfield navy-graphite slate & belt trough.
            for (int py = 0; py < H; py++)
            {
                int rowOff = (H - 1 - py) * W;
                float y = (py + 0.5f) / Scale;
                float rowR = bgBaseR[py];
                float rowG = bgBaseG[py];
                float rowB = bgBaseB[py];
                bool inMidY = y > 32f && y < 414f;

                for (int pxX = 0; pxX < W; pxX++)
                {
                    float x = (pxX + 0.5f) / Scale;

                    // Fast path for flat interior playfield pixels (skips rounded-rect SDF sqrt for ~75% of image!).
                    if (inMidY && x > 32f && x < 340f)
                    {
                        float dx = x - 186f;
                        float dy = y - 246f;
                        float centerGlow = 0f;
                        float d2 = dx * dx + dy * dy * 1.15f;
                        if (d2 < 10000f)
                        {
                            float g = 1f - d2 * 0.0001f;
                            centerGlow = g * g * 18f;
                        }

                        // Subtle vertical brushed metallic micro-grain on dark graphite navy slate.
                        uint h = (uint)(pxX * 374761393 + (py >> 2) * 668265263);
                        h = (h ^ (h >> 13)) * 1274126177u;
                        // Subtract in floating point so dark samples don't wrap to uint.MaxValue.
                        float brush = ((h & 255) - 128f) * 0.018f;
                        uint h2 = (uint)((pxX * 1597334677) ^ (py * 3812015801));
                        float grain = ((h2 & 255) - 128f) * 0.009f;

                        // Subtle dark vertical recess right behind the air cushion vent.
                        float ventShadow = 0f;
                        if (y > 205f && y < 292f && dx > -34f && dx < 34f)
                        {
                            float vx = 1f - Mathf.Abs(dx) / 34f;
                            float vy = 1f - Mathf.Abs(y - 248f) / 44f;
                            ventShadow = vx * vy * 6f;
                        }

                        byte r = ClampByte(rowR + centerGlow * 0.55f + brush + grain - ventShadow * 0.6f);
                        byte gC = ClampByte(rowG + centerGlow * 0.85f + brush + grain - ventShadow * 0.4f);
                        byte b = ClampByte(rowB + centerGlow * 1.18f + brush + grain);
                        px[rowOff + pxX] = new Color32(r, gC, b, 255);
                        continue;
                    }

                    // Outer rounded-rectangle chrome frame SDF.
                    float sdOut = SdRoundRect(x, y, 186f, 240f, 183f, 237f, 20f);
                    float dIn = -sdOut; // positive inside outer silhouette

                    float fr, fg, fb;
                    if (dIn < 0f)
                    {
                        // Medium-dark charcoal gutter matching reference outer surround + soft cast shadow.
                        float sh = Mathf.Clamp01(1f + sdOut / 5f);
                        float dark = sh * sh * 26f;
                        float edgeTint = 78f - Mathf.Abs(y - 240f) * 0.045f - dark;
                        fr = edgeTint;
                        fg = edgeTint + 1f;
                        fb = edgeTint + 3f;
                    }
                    else
                    {
                        // Playfield rounded interior aperture (x: 21..351, y: 25..423)
                        float sdPlay = SdRoundRect(x, y, 186f, 224f, 165f, 199f, 9f);
                        // Bottom skill belt trough aperture (x: 21..351, y: 425.5..456.5)
                        float sdBelt = SdRoundRect(x, y, 186f, 441f, 165f, 15.5f, 5f);

                        if (sdPlay < 0f)
                        {
                            // Playfield interior border with crisp AO bevel shadow.
                            float wallDist = -sdPlay;
                            float ao = wallDist < 12f ? (1f - wallDist / 12f) : 0f;
                            ao *= ao;
                            uint h = (uint)(pxX * 374761393 + (py >> 2) * 668265263);
                            h = (h ^ (h >> 13)) * 1274126177u;
                            float brush = ((h & 255) - 128f) * 0.018f;

                            // Extra subtle dark lip shadow along top rail y=25..31 and bottom floor y=417..423
                            float topAO = y < 34f ? (1f - (y - 25f) / 9f) : 0f;
                            float botAO = y > 415f ? (1f - (423f - y) / 8f) : 0f;
                            float shade = 1f - ao * 0.42f - topAO * topAO * 0.25f - botAO * botAO * 0.20f;

                            fr = (rowR + brush) * shade;
                            fg = (rowG + brush) * shade;
                            fb = (rowB + brush) * shade;
                            // Crisp dark recessed hairline directly at glass edge
                            if (wallDist < 1.1f)
                            {
                                float k = wallDist / 1.1f;
                                fr = Mathf.Lerp(10f, fr, k);
                                fg = Mathf.Lerp(14f, fg, k);
                                fb = Mathf.Lerp(19f, fb, k);
                            }
                        }
                        else if (sdBelt < 0f)
                        {
                            // Dark recessed conveyor trough housing behind scrolling silver skill buttons.
                            float bDist = -sdBelt;
                            float edgeSh = bDist < 4f ? (bDist / 4f) : 1f;
                            float vNorm = (y - 425.5f) / 31f;
                            float trough = 24f + Mathf.Sin(vNorm * Mathf.PI) * 14f;
                            trough *= (0.45f + 0.55f * edgeSh);
                            fr = trough;
                            fg = trough + 3f;
                            fb = trough + 6f;
                        }
                        else
                        {
                            // Dimensional double-beveled tubular chrome rail + recessed groove track.
                            float lightBias = 1f - Mathf.Clamp01(((x + y * 0.65f) - 100f) / 560f) * 0.22f;
                            EvalChromeRail(dIn, sdPlay, sdBelt, x, y, lightBias, out fr, out fg, out fb);
                        }
                    }

                    px[rowOff + pxX] = new Color32(ClampByte(fr), ClampByte(fg), ClampByte(fb), 255);
                }
            }

            // Pass 2: Machined chrome side & top rail clamp brackets + jade LED indicators + chevrons.
            StampRailClamp(px, W, H, 11.5f, 66f, 18.5f, 26f, true, true);
            StampRailClamp(px, W, H, 360.5f, 66f, 18.5f, 26f, true, true);
            StampRailClamp(px, W, H, 11.5f, 212f, 18.5f, 20f, true, false);
            StampRailClamp(px, W, H, 360.5f, 212f, 18.5f, 20f, true, false);
            StampRailClamp(px, W, H, 11.5f, 286f, 19.5f, 34f, true, false);
            StampRailClamp(px, W, H, 360.5f, 286f, 19.5f, 34f, true, false);
            StampRailClamp(px, W, H, 11.5f, 350f, 18.5f, 26f, true, true);
            StampRailClamp(px, W, H, 360.5f, 350f, 18.5f, 26f, true, true);
            // Horizontal top rail clamps flanking launcher.
            StampRailClamp(px, W, H, 108f, 12.5f, 24f, 18.5f, false, false);
            StampRailClamp(px, W, H, 264f, 12.5f, 24f, 18.5f, false, false);
            // Separator end mounting tabs flanking belt trough divider.
            StampSeparatorBar(px, W, H);

            // Tiny jade chevrons on top bezel flanking the launcher (<< left, >> right).
            StampChevron(px, W, H, 146.5f, 17f, -1f);
            StampChevron(px, W, H, 152.5f, 17f, -1f);
            StampChevron(px, W, H, 219.5f, 17f, 1f);
            StampChevron(px, W, H, 225.5f, 17f, 1f);

            // Subtle jade channel micro-ticks near mid vertical rails.
            StampJadeTick(px, W, H, 11.8f, 144f);
            StampJadeTick(px, W, H, 360.2f, 144f);

            // Pass 3: Multiplier scoop banks (backing steel plate, vertical steel divider fins,
            // return pipes curving in front of lower fins into side rail manifolds, then brass-steel lips & plaques).
            StampBankHousing(px, W, H, true);
            StampBankHousing(px, W, H, false);

            // Vertical divider fins & outer shoulder cheeks matching PinTable capsule coordinates.
            StampOuterShoulder(px, W, H, true);
            StampOuterShoulder(px, W, H, false);
            for (int i = 0; i < 6; i++)
            {
                StampDividerFin(px, W, H, DividerX[i], DividerTopY[i], DividerBotY[i]);
            }

            // 6 curved glass-chrome return pipes exiting beneath each scoop into the side rail manifolds.
            StampReturnPipe(px, W, H, 43f, 269f, 277.5f, true);
            StampReturnPipe(px, W, H, 87.5f, 277f, 285.5f, true);
            StampReturnPipe(px, W, H, 133f, 285f, 293.5f, true);
            StampReturnPipe(px, W, H, 239f, 285f, 293.5f, false);
            StampReturnPipe(px, W, H, 284.5f, 277f, 285.5f, false);
            StampReturnPipe(px, W, H, 329f, 269f, 277.5f, false);

            // 6 brass-steel curved cradle lips & circular dark plaques with crisp analytic vector glyphs.
            for (int s = 0; s < 6; s++)
            {
                float brassMix = (s == 0 || s == 5) ? 1.0f : (s == 1 || s == 4) ? 0.72f : 0.34f;
                StampScoopPlaque(px, W, H, PlaqueCenters[s].x, PlaqueCenters[s].y, PlaqueDigits[s], brassMix);
            }

            // Pass 4: Static top-center launcher chrome shroud / semicircular turret collar.
            StampLauncherShroud(px, W, H);

            // Small machined screws on corner mounts and bank plates.
            StampScrew(px, W, H, 25f, 230f, 1.8f);
            StampScrew(px, W, H, 347f, 230f, 1.8f);
            StampScrew(px, W, H, 25f, 266f, 1.7f);
            StampScrew(px, W, H, 347f, 266f, 1.7f);
            StampScrew(px, W, H, 65f, 248f, 1.4f);
            StampScrew(px, W, H, 110f, 256f, 1.4f);
            StampScrew(px, W, H, 262f, 256f, 1.4f);
            StampScrew(px, W, H, 307f, 248f, 1.4f);

            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false)
            {
                name = "PinView_Board",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return tex;
        }

        private static void EvalChromeRail(float dIn, float sdPlay, float sdBelt, float x, float y, float lightBias, out float r, out float g, out float b)
        {
            // Horizontal steel plate separating playfield & belt trough.
            if (y > 422.5f && y < 426.2f && x > 18f && x < 354f)
            {
                float t = (y - 422.5f) / 3.7f;
                float spec = Mathf.Exp(-((t - 0.24f) * (t - 0.24f)) / 0.045f);
                float baseV = (108f + spec * 124f - t * 66f) * lightBias;
                r = baseV; g = baseV + 3f; b = baseV + 7f;
                return;
            }

            float v;
            if (dIn < 1.0f)
            {
                // Outer crisp dark steel boundary outline.
                v = 24f + dIn * 24f;
                r = v; g = v + 2f; b = v + 5f;
                return;
            }
            if (dIn < 7.8f)
            {
                // Primary outer chrome tubular pipe (cross-section specular ribbon).
                float t = (dIn - 1.0f) / 6.8f;
                float cyl = Mathf.Sin(t * Mathf.PI);
                float spec1 = Mathf.Exp(-((t - 0.30f) * (t - 0.30f)) / 0.025f);
                float spec2 = Mathf.Exp(-((t - 0.72f) * (t - 0.72f)) / 0.04f) * 0.32f;
                v = (38f + cyl * 112f + spec1 * 118f + spec2 * 70f) * lightBias;
                r = v; g = v + 3f; b = v + 8f;
                return;
            }
            if (dIn < 10.6f)
            {
                // Recessed dark channel track where pipe light dots race upward to launcher!
                float t = (dIn - 7.8f) / 2.8f;
                float groove = Mathf.Sin(t * Mathf.PI);
                v = 24f + (1f - groove) * 18f;
                r = v; g = v + 3f; b = v + 7f;
                return;
            }
            if (dIn < 15.8f)
            {
                // Inner secondary chrome pipe flange.
                float t = (dIn - 10.6f) / 5.2f;
                float cyl = Mathf.Sin(t * Mathf.PI);
                float spec = Mathf.Exp(-((t - 0.28f) * (t - 0.28f)) / 0.032f);
                v = (46f + cyl * 96f + spec * 102f) * lightBias;
                r = v; g = v + 3f; b = v + 7f;
                return;
            }

            // Inner header/bezel brushed steel plate (top header y:18..25 and bevel around apertures).
            float edge = Mathf.Min(sdPlay, sdBelt);
            float rim = edge < 2.2f ? (1f - edge / 2.2f) : 0f;
            float baseSteel = (70f + rim * 102f) * lightBias;
            if (y < 25f && x > 22f && x < 350f)
            {
                float ty = (y - 18f) / 7f;
                baseSteel = (58f + Mathf.Sin(Mathf.Clamp01(ty) * Mathf.PI) * 34f + rim * 76f) * lightBias;
            }
            r = baseSteel; g = baseSteel + 4f; b = baseSteel + 9f;
        }

        private static void StampRailClamp(Color32[] px, int W, int H, float cx, float cy, float w, float h, bool vertical, bool jadeSlit)
        {
            float hw = w * 0.5f;
            float hh = h * 0.5f;
            GetBounds(cx - hw - 3f, cy - hh - 3f, cx + hw + 3f, cy + hh + 3f, W, H, out int x0, out int x1, out int y0, out int y1);
            for (int py = y0; py <= y1; py++)
            {
                float y = (py + 0.5f) / Scale;
                int row = (H - 1 - py) * W;
                for (int pxX = x0; pxX <= x1; pxX++)
                {
                    float x = (pxX + 0.5f) / Scale;
                    float sd = SdRoundRect(x, y, cx, cy, hw, hh, 2.4f);
                    if (sd > 1.5f) continue;

                    if (sd > 0.35f)
                    {
                        float sh = (1f - (sd - 0.35f) / 1.15f) * 0.50f;
                        px[row + pxX] = BlendRgb(px[row + pxX], 12f, 16f, 20f, sh);
                        continue;
                    }

                    float aa = Mathf.Clamp01(0.5f - sd * 1.4f);
                    float u = vertical ? (y - (cy - hh)) / h : (x - (cx - hw)) / w;
                    float v = vertical ? (x - (cx - hw)) / w : (y - (cy - hh)) / h;
                    float sheen = Mathf.Exp(-((u - 0.25f) * (u - 0.25f)) / 0.045f);
                    float edgeDark = (Mathf.Min(u, 1f - u) < 0.14f) ? 0.58f : 1f;
                    float steel = (96f + Mathf.Sin(v * Mathf.PI) * 52f + sheen * 88f) * edgeDark;

                    float r = steel, g = steel + 3f, b = steel + 7f;
                    // Recessed vertical seam groove
                    if (Mathf.Abs(u - 0.5f) < 0.055f)
                    {
                        r *= 0.48f; g *= 0.50f; b *= 0.54f;
                    }
                    // Optional tiny jade LED slit indicator
                    if (jadeSlit && vertical && Mathf.Abs(x - cx) < 1.3f && Mathf.Abs(y - cy) < 5.6f)
                    {
                        float jt = 1f - Mathf.Abs(y - cy) / 5.6f;
                        r = Mathf.Lerp(r, 98f, 0.72f * jt);
                        g = Mathf.Lerp(g, 240f, 0.85f * jt);
                        b = Mathf.Lerp(b, 198f, 0.82f * jt);
                    }
                    px[row + pxX] = BlendRgb(px[row + pxX], r, g, b, aa);
                }
            }

            if (vertical)
            {
                StampScrew(px, W, H, cx, cy - hh + 4.2f, 1.35f);
                StampScrew(px, W, H, cx, cy + hh - 4.2f, 1.35f);
            }
            else
            {
                StampScrew(px, W, H, cx - hw + 4.5f, cy, 1.35f);
                StampScrew(px, W, H, cx + hw - 4.5f, cy, 1.35f);
            }
        }

        private static void StampSeparatorBar(Color32[] px, int W, int H)
        {
            GetBounds(16f, 421.5f, 356f, 428.5f, W, H, out int x0, out int x1, out int y0, out int y1);
            for (int py = y0; py <= y1; py++)
            {
                float y = (py + 0.5f) / Scale;
                int row = (H - 1 - py) * W;
                float t = (y - 422.5f) / 3.8f;
                for (int pxX = x0; pxX <= x1; pxX++)
                {
                    float x = (pxX + 0.5f) / Scale;
                    if (y < 422.5f)
                    {
                        float ao = Mathf.Clamp01((y - 421.5f)) * 0.35f;
                        px[row + pxX] = BlendRgb(px[row + pxX], 8f, 11f, 15f, ao);
                        continue;
                    }
                    if (y > 426.3f)
                    {
                        float ao = Mathf.Clamp01(1f - (y - 426.3f) / 2.2f) * 0.60f;
                        px[row + pxX] = BlendRgb(px[row + pxX], 8f, 10f, 14f, ao);
                        continue;
                    }
                    float spec = Mathf.Exp(-((t - 0.24f) * (t - 0.24f)) / 0.045f);
                    float endCap = (x < 25f || x > 347f) ? 1.15f : 1f;
                    float v = (102f + spec * 128f - t * 62f) * endCap;
                    px[row + pxX] = new Color32(ClampByte(v), ClampByte(v + 3f), ClampByte(v + 8f), 255);
                }
            }
        }

        private static void StampChevron(Color32[] px, int W, int H, float cx, float cy, float dir)
        {
            GetBounds(cx - 5f, cy - 5f, cx + 5f, cy + 5f, W, H, out int x0, out int x1, out int y0, out int y1);
            Vector2 tip = new Vector2(cx + dir * 2.1f, cy);
            Vector2 top = new Vector2(cx - dir * 1.4f, cy - 2.6f);
            Vector2 bot = new Vector2(cx - dir * 1.4f, cy + 2.6f);
            for (int py = y0; py <= y1; py++)
            {
                float y = (py + 0.5f) / Scale;
                int row = (H - 1 - py) * W;
                for (int pxX = x0; pxX <= x1; pxX++)
                {
                    float x = (pxX + 0.5f) / Scale;
                    Vector2 p = new Vector2(x, y);
                    float d = Mathf.Min(DistToSeg(p, top, tip), DistToSeg(p, bot, tip));
                    if (d > 1.8f) continue;
                    float aa = Mathf.Clamp01((1.05f - d) * 2.2f);
                    float glow = Mathf.Clamp01(1f - d / 1.8f) * 0.35f;
                    px[row + pxX] = BlendRgb(px[row + pxX], 112f, 240f, 204f, Mathf.Max(aa, glow));
                }
            }
        }

        private static void StampJadeTick(Color32[] px, int W, int H, float cx, float cy)
        {
            GetBounds(cx - 3f, cy - 8f, cx + 3f, cy + 8f, W, H, out int x0, out int x1, out int y0, out int y1);
            for (int py = y0; py <= y1; py++)
            {
                float y = (py + 0.5f) / Scale;
                int row = (H - 1 - py) * W;
                float dy = Mathf.Abs(y - cy);
                if (dy > 6f) continue;
                float fy = 1f - dy / 6f;
                for (int pxX = x0; pxX <= x1; pxX++)
                {
                    float x = (pxX + 0.5f) / Scale;
                    float dx = Mathf.Abs(x - cx);
                    if (dx > 1.6f) continue;
                    float fx = 1f - dx / 1.6f;
                    px[row + pxX] = BlendRgb(px[row + pxX], 102f, 236f, 198f, fx * fy * 0.85f);
                }
            }
        }

        private static void StampBankHousing(Color32[] px, int W, int H, bool left)
        {
            // Dark recessed machined steel manifold plate behind each 3-scoop bank, sealing cleanly above pipes.
            float xMin = left ? 20f : 213f;
            float xMax = left ? 159f : 352f;
            GetBounds(xMin - 2f, 224f, xMax + 2f, 304f, W, H, out int x0, out int x1, out int y0, out int y1);
            for (int py = y0; py <= y1; py++)
            {
                float y = (py + 0.5f) / Scale;
                int row = (H - 1 - py) * W;
                for (int pxX = x0; pxX <= x1; pxX++)
                {
                    float x = (pxX + 0.5f) / Scale;
                    float sx = left ? x : (372f - x);
                    if (sx < 20f || sx > 158.5f) continue;

                    // Interpolated stepped top profile matching scoop pockets & sloped underside shield.
                    float topY;
                    if (sx < 65f) topY = Mathf.Lerp(232f, 240f, (sx - 20f) / 45f);
                    else if (sx < 110f) topY = Mathf.Lerp(240f, 248f, (sx - 65f) / 45f);
                    else topY = Mathf.Lerp(248f, 255f, (sx - 110f) / 48.5f);

                    float botY;
                    if (sx < 65f) botY = Mathf.Lerp(283f, 289f, (sx - 20f) / 45f);
                    else if (sx < 110f) botY = Mathf.Lerp(289f, 295f, (sx - 65f) / 45f);
                    else botY = Mathf.Lerp(295f, 298f, (sx - 110f) / 48.5f);

                    // Rounded inner-bottom corner near the air cushion gap.
                    if (sx > 142f && y > 280f)
                    {
                        float dCorner = Vector2.Distance(new Vector2(sx, y), new Vector2(142f, 282f));
                        if (dCorner > 16.5f) continue;
                    }

                    if (y < topY - 4f || y > botY + 8f) continue;

                    if (y > botY)
                    {
                        float sh = Mathf.Clamp01(1f - (y - botY) / 8f);
                        px[row + pxX] = BlendRgb(px[row + pxX], 8f, 11f, 16f, sh * sh * 0.58f);
                        continue;
                    }

                    if (y < topY)
                    {
                        // Soft inner dark recess cavity shading at top lip of each scoop.
                        float k = Mathf.Clamp01(1f - (topY - y) / 4f);
                        px[row + pxX] = BlendRgb(px[row + pxX], 14f, 18f, 25f, k * 0.55f);
                        continue;
                    }

                    float vt = (y - topY) / Mathf.Max(1f, botY - topY);
                    // Metallic brushed slate housing transitioning to darker underside bevel.
                    float baseV = 74f + (1f - vt) * 32f - (vt > 0.85f ? (vt - 0.85f) * 260f : 0f);
                    if (botY - y < 2.2f)
                    {
                        // Crisp underside chrome lip edge matching PinTable underside shield capsule.
                        float lt = 1f - (botY - y) / 2.2f;
                        baseV = Mathf.Lerp(baseV, 165f - lt * 95f, 0.72f);
                    }
                    px[row + pxX] = new Color32(ClampByte(baseV), ClampByte(baseV + 5f), ClampByte(baseV + 11f), 255);
                }
            }
        }

        private static void StampOuterShoulder(Color32[] px, int W, int H, bool left)
        {
            float cx = left ? 25f : 347f;
            GetBounds(cx - 8f, 213f, cx + 8f, 286f, W, H, out int x0, out int x1, out int y0, out int y1);
            for (int py = y0; py <= y1; py++)
            {
                float y = (py + 0.5f) / Scale;
                int row = (H - 1 - py) * W;
                for (int pxX = x0; pxX <= x1; pxX++)
                {
                    float x = (pxX + 0.5f) / Scale;
                    float sx = left ? x : (372f - x);
                    float w = y < 238f ? Mathf.Lerp(6.2f, 8.6f, (y - 216f) / 22f) : 8.6f;
                    float dx = sx - 21f;
                    if (dx < -0.5f || dx > w + 2f || y < 215f || y > 282f) continue;

                    // Slanted rounded shoulder top
                    float topCut = 216f + Mathf.Max(0f, dx - 1.5f) * 1.15f;
                    if (y < topCut - 1.4f) continue;

                    if (dx > w || y < topCut)
                    {
                        float sd = Mathf.Max(dx - w, topCut - y);
                        float sh = Mathf.Clamp01(1f - sd / 1.8f) * 0.48f;
                        px[row + pxX] = BlendRgb(px[row + pxX], 10f, 13f, 18f, sh);
                        continue;
                    }

                    float nt = dx / w;
                    float cyl = Mathf.Sin(nt * Mathf.PI);
                    float spec = Mathf.Exp(-((nt - 0.30f) * (nt - 0.30f)) / 0.045f);
                    float v = 86f + cyl * 54f + spec * 90f;
                    if (y < topCut + 2.2f) v += 52f * (1f - (y - topCut) / 2.2f);
                    if (dx > w - 1.2f) v *= 0.46f;
                    px[row + pxX] = new Color32(ClampByte(v), ClampByte(v + 4f), ClampByte(v + 9f), 255);
                }
            }
        }

        private static void StampDividerFin(Color32[] px, int W, int H, float xMid, float topY, float botY)
        {
            const float HalfCap = 3.2f;
            GetBounds(xMid - 8.5f, topY - 6f, xMid + 8.5f, botY + 4f, W, H, out int x0, out int x1, out int y0, out int y1);
            for (int py = y0; py <= y1; py++)
            {
                float y = (py + 0.5f) / Scale;
                int row = (H - 1 - py) * W;
                for (int pxX = x0; pxX <= x1; pxX++)
                {
                    float x = (pxX + 0.5f) / Scale;
                    float dx = Mathf.Abs(x - xMid);

                    float finHalf = y < topY + 20f
                        ? Mathf.Lerp(HalfCap, 5.2f, Mathf.Clamp01((y - topY) / 20f))
                        : 5.2f;

                    float sd;
                    if (y < topY)
                    {
                        sd = Vector2.Distance(new Vector2(x, y), new Vector2(xMid, topY)) - HalfCap;
                    }
                    else if (y > botY)
                    {
                        sd = Mathf.Max(dx - finHalf, y - botY);
                    }
                    else
                    {
                        sd = dx - finHalf;
                    }

                    if (sd > 2.4f) continue;
                    if (sd > 0.3f)
                    {
                        float sh = Mathf.Clamp01(1f - (sd - 0.3f) / 2.1f) * 0.52f;
                        px[row + pxX] = BlendRgb(px[row + pxX], 10f, 13f, 18f, sh);
                        continue;
                    }

                    float aa = Mathf.Clamp01(0.55f - sd * 1.6f);
                    float nt = ((x - xMid) + finHalf) / (finHalf * 2f); // 0..1 across width
                    float spec = Mathf.Exp(-((nt - 0.30f) * (nt - 0.30f)) / 0.048f);
                    float edge = (nt < 0.14f || nt > 0.86f) ? 0.52f : 1f;
                    float v = (88f + Mathf.Sin(nt * Mathf.PI) * 58f + spec * 96f) * edge;

                    // Bright rounded chrome tip cap at exact physics divider top!
                    if (y < topY + 3.5f)
                    {
                        float ct = Mathf.Clamp01(1f - Vector2.Distance(new Vector2(x, y), new Vector2(xMid - 0.8f, topY - 0.8f)) / 4.2f);
                        v += ct * 88f;
                    }

                    // Crisp dark center slit groove running down upper plate.
                    if (y > topY + 7f && y < topY + 28f && dx < 0.72f)
                    {
                        v *= 0.45f;
                    }

                    px[row + pxX] = BlendRgb(px[row + pxX], v, v + 4f, v + 9f, aa);
                }
            }
        }

        private static void StampReturnPipe(Color32[] px, int W, int H, float startX, float startY, float horizY, bool left)
        {
            // Smooth rounded glass-chrome pipe elbow from beneath plaque straight into side rail flange at x=21 or x=351.
            float elbowR = Mathf.Min(9f, horizY - startY);
            float bendY = horizY - elbowR;
            float railX = left ? 21f : 351f;
            float dir = left ? -1f : 1f;
            float arcCx = startX + dir * elbowR;
            float arcCy = bendY;

            const float OuterR = 3.6f;
            float minX = Mathf.Min(startX, railX) - 6f;
            float maxX = Mathf.Max(startX, railX) + 6f;
            GetBounds(minX, startY - 3f, maxX, horizY + 6f, W, H, out int x0, out int x1, out int y0, out int y1);

            for (int py = y0; py <= y1; py++)
            {
                float y = (py + 0.5f) / Scale;
                int row = (H - 1 - py) * W;
                for (int pxX = x0; pxX <= x1; pxX++)
                {
                    float x = (pxX + 0.5f) / Scale;

                    // Distance and normalized cross-section t in [-1, 1] (top/left = -1, bottom/right = +1).
                    float d;
                    float tAcross;
                    if (y < bendY && (left ? x >= arcCx : x <= arcCx))
                    {
                        d = Mathf.Abs(x - startX);
                        tAcross = (x - startX) / OuterR;
                    }
                    else if ((left ? x >= arcCx : x <= arcCx) && y >= bendY)
                    {
                        float rx = x - arcCx;
                        float ry = y - arcCy;
                        float distC = Mathf.Sqrt(rx * rx + ry * ry);
                        d = Mathf.Abs(distC - elbowR);
                        tAcross = (distC - elbowR) / OuterR;
                    }
                    else
                    {
                        d = Mathf.Abs(y - horizY);
                        tAcross = (y - horizY) / OuterR;
                    }

                    if (d > OuterR + 2.2f) continue;
                    if (d > OuterR + 0.35f)
                    {
                        float sh = Mathf.Clamp01(1f - (d - OuterR) / 2.2f) * 0.58f;
                        px[row + pxX] = BlendRgb(px[row + pxX], 6f, 9f, 13f, sh);
                        continue;
                    }

                    // Glass-steel hollow conduit cross-section: bright top/rim glass specular + dark hollow core.
                    float u = d / OuterR; // 0 center .. 1 wall
                    float aa = Mathf.Clamp01((OuterR + 0.45f - d) * 1.8f);
                    float r, g, b;
                    if (u > 0.72f)
                    {
                        // Outer chrome tube rim
                        float rimBias = tAcross < 0f ? 1.25f : 0.72f;
                        float v = (128f + (1f - (u - 0.72f) / 0.28f) * 58f) * rimBias;
                        r = v; g = v + 4f; b = v + 10f;
                    }
                    else
                    {
                        // Hollow dark glass lumen with bright upper specular glass streak.
                        float core = 24f + (1f - u) * 14f;
                        float glassSpec = Mathf.Exp(-((tAcross + 0.38f) * (tAcross + 0.38f)) / 0.055f);
                        float botBounce = Mathf.Exp(-((tAcross - 0.52f) * (tAcross - 0.52f)) / 0.08f) * 0.32f;
                        r = core + glassSpec * 155f + botBounce * 65f;
                        g = core + 6f + glassSpec * 170f + botBounce * 78f;
                        b = core + 13f + glassSpec * 185f + botBounce * 92f;
                    }

                    // Machined flange ring where pipe joins side chrome rail.
                    if (Mathf.Abs(x - railX) < 3.5f)
                    {
                        float ft = Mathf.Abs(x - railX) / 3.5f;
                        float fl = 130f + Mathf.Exp(-((tAcross + 0.32f) * (tAcross + 0.32f)) / 0.08f) * 90f - ft * 42f;
                        r = Mathf.Lerp(r, fl, 0.85f);
                        g = Mathf.Lerp(g, fl + 4f, 0.85f);
                        b = Mathf.Lerp(b, fl + 8f, 0.85f);
                    }

                    px[row + pxX] = BlendRgb(px[row + pxX], r, g, b, aa);
                }
            }
        }

        private static void StampScoopPlaque(Color32[] px, int W, int H, float cx, float cy, int digit, float brassMix)
        {
            const float CollarOuter = 16.0f;
            const float PlaqueR = 12.6f;
            const float FaceR = 10.6f;

            GetBounds(cx - 19f, cy - 16f, cx + 19f, cy + 19f, W, H, out int x0, out int x1, out int y0, out int y1);
            for (int py = y0; py <= y1; py++)
            {
                float y = (py + 0.5f) / Scale;
                int row = (H - 1 - py) * W;
                float dy = y - cy;
                for (int pxX = x0; pxX <= x1; pxX++)
                {
                    float x = (pxX + 0.5f) / Scale;
                    float dx = x - cx;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);

                    // Warm brushed brass-steel curved cradle lip wrapping around bottom half of plaque.
                    if (d > PlaqueR - 0.5f && d < CollarOuter + 2.2f && dy > -3.5f)
                    {
                        float topMask = Mathf.Clamp01((dy + 3.5f) / 3.2f);
                        if (d > CollarOuter + 0.3f)
                        {
                            float sh = Mathf.Clamp01(1f - (d - CollarOuter) / 2.0f) * 0.52f * topMask;
                            px[row + pxX] = BlendRgb(px[row + pxX], 8f, 10f, 14f, sh);
                        }
                        else
                        {
                            float t = (d - PlaqueR) / (CollarOuter - PlaqueR);
                            float cyl = Mathf.Sin(Mathf.Clamp01(t) * Mathf.PI);
                            float ang = Mathf.Atan2(dy, dx);
                            float spec = Mathf.Pow(Mathf.Max(0f, Mathf.Cos(ang - 0.9f)), 3f) * 0.65f +
                                         Mathf.Pow(Mathf.Max(0f, Mathf.Cos(ang - 2.3f)), 3f) * 0.45f;
                            float brR = Mathf.Lerp(148f, 212f, brassMix);
                            float brG = Mathf.Lerp(152f, 174f, brassMix);
                            float brB = Mathf.Lerp(158f, 106f, brassMix);
                            float gain = 0.48f + cyl * 0.52f + spec * 0.45f;
                            float aa = Mathf.Clamp01((CollarOuter + 0.4f - d) * 1.8f) * topMask;
                            px[row + pxX] = BlendRgb(px[row + pxX], brR * gain, brG * gain, brB * gain, aa);
                        }
                    }

                    // Circular plaque body.
                    if (d > PlaqueR + 1.8f) continue;
                    if (d > PlaqueR + 0.25f)
                    {
                        float sh = Mathf.Clamp01(1f - (d - PlaqueR) / 1.6f) * 0.62f;
                        px[row + pxX] = BlendRgb(px[row + pxX], 6f, 8f, 12f, sh);
                        continue;
                    }

                    float aaP = Mathf.Clamp01((PlaqueR + 0.4f - d) * 2.0f);
                    if (d > FaceR)
                    {
                        // Chrome beveled plaque rim.
                        float rt = (d - FaceR) / (PlaqueR - FaceR);
                        float sheen = Mathf.Clamp01((-dx - dy) / (PlaqueR * 1.4f));
                        float rim = 84f + Mathf.Sin(rt * Mathf.PI) * 92f + sheen * 78f;
                        px[row + pxX] = BlendRgb(px[row + pxX], rim, rim + 4f, rim + 10f, aaP);
                        continue;
                    }

                    // Deep dark matte charcoal-navy face with subtle upper-left glossy glass highlight.
                    float dome = 1f - (d / FaceR) * (d / FaceR);
                    float glass = Mathf.Exp(-(((dx + 3.5f) * (dx + 3.5f) + (dy + 4.2f) * (dy + 4.2f)) / 42f));
                    float fr = 15f + dome * 12f + glass * 24f;
                    float fg = 19f + dome * 15f + glass * 28f;
                    float fb = 25f + dome * 20f + glass * 36f;

                    // Crisp white analytic SDF glyphs: ×8, ×4, ×2
                    float gDist = EvalMultiplierGlyphDist(dx, dy, digit);
                    if (gDist < 1.35f)
                    {
                        float shG = Mathf.Clamp01((1.2f - EvalMultiplierGlyphDist(dx - 0.35f, dy - 0.55f, digit)) * 2.0f);
                        fr *= (1f - shG * 0.55f);
                        fg *= (1f - shG * 0.55f);
                        fb *= (1f - shG * 0.55f);
                        float ga = Mathf.Clamp01((0.92f - gDist) * 2.7f);
                        fr = Mathf.Lerp(fr, 246f, ga);
                        fg = Mathf.Lerp(fg, 250f, ga);
                        fb = Mathf.Lerp(fb, 255f, ga);
                    }

                    px[row + pxX] = new Color32(ClampByte(fr), ClampByte(fg), ClampByte(fb), 255);
                }
            }
        }

        private static float EvalMultiplierGlyphDist(float dx, float dy, int digit)
        {
            // '×' centered left at (-3.7, +0.35)
            Vector2 p = new Vector2(dx, dy);
            float dX = Mathf.Min(
                DistToSeg(p, new Vector2(-5.7f, -1.6f), new Vector2(-1.7f, 2.3f)),
                DistToSeg(p, new Vector2(-5.7f, 2.3f), new Vector2(-1.7f, -1.6f)));

            float dDig;
            if (digit == 2)
            {
                // Top curved arch of '2'
                Vector2 c = new Vector2(2.65f, -1.45f);
                float ang = Mathf.Atan2(dy - c.y, dx - c.x);
                float dArc;
                if (ang <= 0.42f && ang >= -2.75f)
                {
                    dArc = Mathf.Abs(Vector2.Distance(p, c) - 2.15f);
                }
                else
                {
                    dArc = Mathf.Min(
                        Vector2.Distance(p, c + new Vector2(Mathf.Cos(-2.75f), Mathf.Sin(-2.75f)) * 2.15f),
                        Vector2.Distance(p, c + new Vector2(Mathf.Cos(0.42f), Mathf.Sin(0.42f)) * 2.15f));
                }
                float dDiag = DistToSeg(p, new Vector2(4.62f, -0.57f), new Vector2(0.45f, 3.5f));
                float dBase = DistToSeg(p, new Vector2(0.45f, 3.5f), new Vector2(5.05f, 3.5f));
                dDig = Mathf.Min(dArc, Mathf.Min(dDiag, dBase));
            }
            else if (digit == 4)
            {
                float dStem = DistToSeg(p, new Vector2(3.85f, -3.65f), new Vector2(3.85f, 3.65f));
                float dDiag = DistToSeg(p, new Vector2(3.85f, -3.65f), new Vector2(-0.15f, 1.35f));
                float dBar = DistToSeg(p, new Vector2(-0.15f, 1.35f), new Vector2(5.35f, 1.35f));
                dDig = Mathf.Min(dStem, Mathf.Min(dDiag, dBar));
            }
            else // 8
            {
                float dTop = Mathf.Abs(Vector2.Distance(p, new Vector2(2.65f, -1.80f)) - 1.85f);
                float dBot = Mathf.Abs(Vector2.Distance(p, new Vector2(2.65f, 1.75f)) - 2.12f);
                dDig = Mathf.Min(dTop, dBot);
            }

            return Mathf.Min(dX, dDig);
        }

        private static void StampLauncherShroud(Color32[] px, int W, int H)
        {
            const float Cx = 186f;
            const float Cy = 22f;
            GetBounds(Cx - 28f, 3f, Cx + 28f, 48f, W, H, out int x0, out int x1, out int y0, out int y1);
            for (int py = y0; py <= y1; py++)
            {
                float y = (py + 0.5f) / Scale;
                int row = (H - 1 - py) * W;
                float dy = y - Cy;
                for (int pxX = x0; pxX <= x1; pxX++)
                {
                    float x = (pxX + 0.5f) / Scale;
                    float dx = x - Cx;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    if (d > 24.5f) continue;

                    // Outer dark drop shadow casting onto playfield slate.
                    if (d > 20.6f)
                    {
                        float sh = Mathf.Clamp01(1f - (d - 20.6f) / 3.9f) * 0.55f;
                        px[row + pxX] = BlendRgb(px[row + pxX], 6f, 9f, 14f, sh);
                        continue;
                    }

                    // Keep bottom front open for sweeping barrel arc (+/-45 deg), forming an armored chrome horseshoe collar!
                    float ang = Mathf.Atan2(dy, dx); // +PI/2 = straight down
                    float downDiff = Mathf.Abs(ang - Mathf.PI * 0.5f);
                    if (downDiff < 0.90f && d > 11.2f && y > Cy + 2f)
                    {
                        if (d < 16f)
                        {
                            // Subtle dark recess shadow behind barrel sweep.
                            float sh = Mathf.Clamp01(1f - (d - 11.2f) / 4.8f) * 0.42f;
                            px[row + pxX] = BlendRgb(px[row + pxX], 8f, 11f, 16f, sh);
                        }
                        continue;
                    }

                    float aa = Mathf.Clamp01((20.8f - d) * 1.8f);
                    if (d > 14.5f)
                    {
                        float rt = (d - 14.5f) / 6.1f;
                        float cyl = Mathf.Sin(rt * Mathf.PI);
                        float spec = Mathf.Exp(-((rt - 0.34f) * (rt - 0.34f)) / 0.045f);
                        float lightAng = Mathf.Clamp01((-dx * 0.4f - dy * 0.7f) / 22f + 0.55f);
                        float v = (68f + cyl * 78f + spec * 96f) * (0.65f + 0.35f * lightAng);
                        // Recessed inner seam ring
                        if (rt < 0.16f) v *= 0.52f;
                        px[row + pxX] = BlendRgb(px[row + pxX], v, v + 3f, v + 8f, aa);
                    }
                    else
                    {
                        // Dark machined turret socket well.
                        float wv = 22f + (1f - d / 14.5f) * 20f;
                        px[row + pxX] = BlendRgb(px[row + pxX], wv, wv + 4f, wv + 9f, 1f);
                    }
                }
            }

            // Tiny rivets flanking top shroud ears.
            StampScrew(px, W, H, 169f, 14f, 1.4f);
            StampScrew(px, W, H, 203f, 14f, 1.4f);
        }

        private static void StampScrew(Color32[] px, int W, int H, float cx, float cy, float r)
        {
            GetBounds(cx - r - 1.2f, cy - r - 1.2f, cx + r + 1.2f, cy + r + 1.2f, W, H, out int x0, out int x1, out int y0, out int y1);
            for (int py = y0; py <= y1; py++)
            {
                float y = (py + 0.5f) / Scale;
                int row = (H - 1 - py) * W;
                float dy = y - cy;
                for (int pxX = x0; pxX <= x1; pxX++)
                {
                    float x = (pxX + 0.5f) / Scale;
                    float dx = x - cx;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    if (d > r + 0.8f) continue;
                    if (d > r)
                    {
                        px[row + pxX] = BlendRgb(px[row + pxX], 14f, 18f, 22f, (1f - (d - r) / 0.8f) * 0.72f);
                        continue;
                    }
                    float t = d / r;
                    float hi = Mathf.Clamp01((-dx - dy) / (r * 1.4f) + 0.35f);
                    float v = 90f + hi * 115f - t * 38f;
                    // Slotted diagonal groove across screw head
                    if (Mathf.Abs(dx * 0.707f + dy * 0.707f) < r * 0.20f && d < r * 0.72f)
                    {
                        v *= 0.34f;
                    }
                    px[row + pxX] = BlendRgb(px[row + pxX], v, v + 3f, v + 6f, Mathf.Clamp01((r + 0.2f - d) * 3f));
                }
            }
        }

        // =====================================================================
        // Dynamic Component Sprite Baking (3x cached procedural assets)
        // =====================================================================

        private static Texture2D BuildPegTex(int size)
        {
            // Covers 20x20 artboard units centered at (0,0), physical PinRadius = 5.0
            var px = new Color32[size * size];
            float half = size * 0.5f;
            float unit = size / 20f; // 3 px per artboard unit

            for (int py = 0; py < size; py++)
            {
                int row = (size - 1 - py) * size;
                float y = (py + 0.5f - half) / unit;
                for (int pxX = 0; pxX < size; pxX++)
                {
                    float x = (pxX + 0.5f - half) / unit;
                    float d = Mathf.Sqrt(x * x + y * y);
                    float sdSh = Mathf.Sqrt((x - 0.8f) * (x - 0.8f) + (y - 1.5f) * (y - 1.5f));

                    float r = 0f, g = 0f, b = 0f, a = 0f;
                    if (sdSh < 7.8f)
                    {
                        float s = 1f - sdSh / 7.8f;
                        a = s * s * 0.62f;
                        r = 6f; g = 9f; b = 13f;
                    }

                    const float PegR = 5.5f;
                    if (d <= PegR + 0.55f)
                    {
                        float pa = Mathf.Clamp01((PegR + 0.45f - d) * 2.3f);
                        float pr, pg, pb;
                        if (d > 4.7f)
                        {
                            // Crisp outer dark steel rim.
                            float hi = Mathf.Clamp01((-x - y) / 8f + 0.35f);
                            float v = 36f + hi * 58f;
                            pr = v; pg = v + 3f; pb = v + 7f;
                        }
                        else if (d > 3.35f)
                        {
                            // Bright chamfered chrome ring.
                            float rt = (d - 3.35f) / 1.35f;
                            float hi = Mathf.Clamp01((-x - y) / 5.5f + 0.5f);
                            float arc = Mathf.Sin(rt * Mathf.PI);
                            float v = 104f + arc * 64f + hi * 90f;
                            pr = v; pg = v + 4f; pb = v + 9f;
                        }
                        else if (d > 1.75f)
                        {
                            // Recessed brushed dark steel inner well.
                            float hi = Mathf.Clamp01((x + y) / 5.5f + 0.25f);
                            float v = 34f + hi * 38f;
                            pr = v; pg = v + 4f; pb = v + 8f;
                        }
                        else
                        {
                            // Center bright stainless bolt dimple.
                            float ct = d / 1.75f;
                            float spec = Mathf.Exp(-(((x + 0.55f) * (x + 0.55f) + (y + 0.55f) * (y + 0.55f)) / 0.55f));
                            float v = 148f - ct * 42f + spec * 115f;
                            pr = v; pg = v + 3f; pb = v + 8f;
                        }

                        float invA = 1f - pa;
                        float outA = pa + a * invA;
                        r = (pr * pa + r * a * invA) / Mathf.Max(0.001f, outA);
                        g = (pg * pa + g * a * invA) / Mathf.Max(0.001f, outA);
                        b = (pb * pa + b * a * invA) / Mathf.Max(0.001f, outA);
                        a = outA;
                    }

                    px[row + pxX] = new Color32(ClampByte(r), ClampByte(g), ClampByte(b), ClampByte(a * 255f));
                }
            }

            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "PinView_Peg",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return tex;
        }

        private static Texture2D BuildLauncherTex(int w, int h)
        {
            // Covers 28x36 artboard units; pivot (0,0) maps to artboard offset (14, 10) from top-left!
            var px = new Color32[w * h];
            for (int py = 0; py < h; py++)
            {
                int row = (h - 1 - py) * w;
                float y = (py + 0.5f) / Scale - 10f; // -10 .. +26
                for (int pxX = 0; pxX < w; pxX++)
                {
                    float x = (pxX + 0.5f) / Scale - 14f; // -14 .. +14

                    float r = 0f, g = 0f, b = 0f, a = 0f;

                    // Soft shadow underneath barrel.
                    if (y > -2f && y < 23.5f && Mathf.Abs(x - 1.2f) < 8.5f)
                    {
                        float bw = Mathf.Lerp(8.5f, 6.2f, Mathf.Clamp01(y / 21f));
                        float d = Mathf.Max(Mathf.Abs(x - 1.2f) - bw, y - 22.5f);
                        if (d < 2.2f)
                        {
                            a = Mathf.Clamp01(1f - d / 2.2f) * 0.45f;
                            r = 5f; g = 8f; b = 12f;
                        }
                    }

                    // Tapered dark polished gunmetal barrel extending downward from pivot (0,0) to y=21.
                    if (y >= -2f && y <= 21.8f)
                    {
                        float bt = Mathf.Clamp01(y / 21f);
                        float halfW = Mathf.Lerp(7.8f, 5.4f, bt);
                        float ax = Mathf.Abs(x);
                        float sd = Mathf.Max(ax - halfW, y - 21.0f);
                        if (sd <= 0.55f)
                        {
                            float ba = Mathf.Clamp01((0.45f - sd) * 2.2f);
                            float nt = x / halfW; // -1..1
                            float specL = Mathf.Exp(-((nt + 0.36f) * (nt + 0.36f)) / 0.08f);
                            float specR = Mathf.Exp(-((nt - 0.72f) * (nt - 0.72f)) / 0.05f) * 0.45f;
                            float v = 32f + (1f - nt * nt) * 28f + specL * 112f + specR * 70f;
                            float br = v, bg = v + 4f, bb = v + 9f;

                            // Chrome collar band near muzzle tip.
                            if (y > 16.5f && y < 19.6f)
                            {
                                float cb = Mathf.Sin((y - 16.5f) / 3.1f * Mathf.PI);
                                br += cb * (62f + specL * 78f);
                                bg += cb * (65f + specL * 82f);
                                bb += cb * (70f + specL * 88f);
                            }
                            // Dark recessed muzzle bore rim + faint warm core glint.
                            if (y > 19.6f)
                            {
                                float inner = Mathf.Clamp01(1f - ax / (halfW * 0.76f));
                                br = Mathf.Lerp(br * 0.5f, 138f, inner * 0.65f);
                                bg = Mathf.Lerp(bg * 0.5f, 38f, inner * 0.55f);
                                bb = Mathf.Lerp(bb * 0.5f, 52f, inner * 0.55f);
                            }

                            float inv = 1f - ba;
                            float outA = ba + a * inv;
                            r = (br * ba + r * a * inv) / Mathf.Max(0.001f, outA);
                            g = (bg * ba + g * a * inv) / Mathf.Max(0.001f, outA);
                            b = (bb * ba + b * a * inv) / Mathf.Max(0.001f, outA);
                            a = outA;
                        }
                    }

                    // Circular brushed steel pivot hub housing centered at exact (0,0).
                    float dh = Mathf.Sqrt(x * x + y * y);
                    if (dh <= 9.2f)
                    {
                        float ha = Mathf.Clamp01((9.0f - dh) * 2.1f);
                        float hr, hg, hb;
                        if (dh > 6.8f)
                        {
                            float hi = Mathf.Clamp01((-x - y) / 10f + 0.45f);
                            float v = 92f + hi * 116f;
                            hr = v; hg = v + 4f; hb = v + 9f;
                        }
                        else if (dh > 3.4f)
                        {
                            float v = 34f + (1f - dh / 6.8f) * 32f + Mathf.Clamp01((-x - y) / 12f) * 40f;
                            hr = v; hg = v + 4f; hb = v + 8f;
                        }
                        else
                        {
                            float spec = Mathf.Exp(-(((x + 1.0f) * (x + 1.0f) + (y + 1.0f) * (y + 1.0f)) / 1.4f));
                            float v = 135f - dh * 18f + spec * 110f;
                            hr = v; hg = v + 3f; hb = v + 7f;
                        }

                        float inv = 1f - ha;
                        float outA = ha + a * inv;
                        r = (hr * ha + r * a * inv) / Mathf.Max(0.001f, outA);
                        g = (hg * ha + g * a * inv) / Mathf.Max(0.001f, outA);
                        b = (hb * ha + b * a * inv) / Mathf.Max(0.001f, outA);
                        a = outA;
                    }

                    px[row + pxX] = new Color32(ClampByte(r), ClampByte(g), ClampByte(b), ClampByte(a * 255f));
                }
            }

            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                name = "PinView_Launcher",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return tex;
        }

        internal static Texture2D BuildMarbleTex(int size, int team)
        {
            // Normalized coords where marble physical radius sits at r = 34/48 ≈ 0.708 (room for drop shadow & caustic halo).
            var px = new Color32[size * size];
            Color main = TeamMain[team];
            Color bright = TeamBright[team];
            Color deep = TeamDeep[team];
            const float SphereR = 34f / 48f;

            for (int py = 0; py < size; py++)
            {
                int row = (size - 1 - py) * size;
                float y = ((py + 0.5f) / size) * 2f - 1f; // -1 top .. +1 bottom
                for (int pxX = 0; pxX < size; pxX++)
                {
                    float x = ((pxX + 0.5f) / size) * 2f - 1f;
                    float d = Mathf.Sqrt(x * x + y * y);

                    float r = 0f, g = 0f, b = 0f, a = 0f;

                    // Soft dark contact drop shadow slightly down-right + subtle colored glass halo.
                    float sdSh = Mathf.Sqrt((x - 0.09f) * (x - 0.09f) + (y - 0.14f) * (y - 0.14f));
                    if (sdSh < SphereR * 1.24f)
                    {
                        float s = Mathf.Clamp01(1f - sdSh / (SphereR * 1.24f));
                        a = s * s * 0.54f;
                        r = 4f; g = 6f; b = 10f;
                    }
                    if (d > SphereR * 0.90f && d < 0.98f)
                    {
                        float h = 1f - (d - SphereR * 0.90f) / (0.98f - SphereR * 0.90f);
                        float ha = h * h * 0.30f;
                        float inv = 1f - ha;
                        float outA = ha + a * inv;
                        r = (main.r * 255f * ha + r * a * inv) / Mathf.Max(0.001f, outA);
                        g = (main.g * 255f * ha + g * a * inv) / Mathf.Max(0.001f, outA);
                        b = (main.b * 255f * ha + b * a * inv) / Mathf.Max(0.001f, outA);
                        a = outA;
                    }

                    if (d <= SphereR + 0.03f)
                    {
                        float nx = x / SphereR;
                        float ny = y / SphereR;
                        float nr = Mathf.Clamp01(d / SphereR);
                        float nz = Mathf.Sqrt(Mathf.Max(0f, 1f - nr * nr));
                        float ma = Mathf.Clamp01((SphereR + 0.025f - d) * 38f);

                        // Jewel-like dark shaded center with rich colored Fresnel rim.
                        float fresnel = Mathf.Pow(nr, 2.35f);
                        float innerRich = Mathf.Pow(nr, 1.35f);
                        float mr = Mathf.Lerp(deep.r, main.r, innerRich * 0.52f + fresnel * 0.92f);
                        float mg = Mathf.Lerp(deep.g, main.g, innerRich * 0.52f + fresnel * 0.92f);
                        float mb = Mathf.Lerp(deep.b, main.b, innerRich * 0.52f + fresnel * 0.92f);

                        // Subtle shaded underside darkening near lower edge for strong 3D spherical volume.
                        float underShade = Mathf.Clamp01((ny - 0.15f) / 0.85f);
                        float shadeK = 1f - underShade * 0.38f;
                        mr *= shadeK; mg *= shadeK; mb *= shadeK;

                        // Refracted glowing crescent caustic inside lower-right side of glass marble.
                        float cDx = nx - 0.30f;
                        float cDy = ny - 0.36f;
                        float cD = Mathf.Sqrt(cDx * cDx + cDy * cDy);
                        float caustic = Mathf.Exp(-((cD - 0.32f) * (cD - 0.32f)) / 0.045f) * Mathf.Clamp01((nx + ny) * 0.72f) * 0.82f;
                        mr = Mathf.Lerp(mr, bright.r, caustic);
                        mg = Mathf.Lerp(mg, bright.g, caustic);
                        mb = Mathf.Lerp(mb, bright.b, caustic);

                        // Crisp thin colored rim bounce hugging very edge of sphere.
                        float edgeGlow = Mathf.Exp(-((nr - 0.90f) * (nr - 0.90f)) / 0.008f) * (0.48f + 0.42f * nz);
                        mr = Mathf.Lerp(mr, bright.r, edgeGlow * 0.75f);
                        mg = Mathf.Lerp(mg, bright.g, edgeGlow * 0.75f);
                        mb = Mathf.Lerp(mb, bright.b, edgeGlow * 0.75f);

                        // Subtle wide upper-left glass window reflection arc.
                        float refDx = nx + 0.25f;
                        float refDy = ny + 0.30f;
                        float broadArc = Mathf.Exp(-((refDx * refDx + refDy * refDy) / 0.22f)) * 0.22f;
                        mr = Mathf.Lerp(mr, 1f, broadArc);
                        mg = Mathf.Lerp(mg, 1f, broadArc);
                        mb = Mathf.Lerp(mb, 1f, broadArc);

                        // Hard crisp angled oval top-left specular glint.
                        float sx = nx + 0.34f;
                        float sy = ny + 0.38f;
                        float rx = sx * 0.766f - sy * 0.642f;
                        float ry = sx * 0.642f + sy * 0.766f;
                        float specD = Mathf.Sqrt((rx / 0.20f) * (rx / 0.20f) + (ry / 0.11f) * (ry / 0.11f));
                        float hardSpec = Mathf.Clamp01((1.0f - specD) * 5.0f);

                        // Secondary micro pinprick glint.
                        float px2 = (nx + 0.12f) / 0.08f;
                        float py2 = (ny + 0.56f) / 0.07f;
                        float dotSpec = Mathf.Clamp01((1.0f - Mathf.Sqrt(px2 * px2 + py2 * py2)) * 4.0f) * 0.85f;
                        float spec = Mathf.Max(hardSpec, dotSpec);

                        mr = Mathf.Lerp(mr, 1f, spec);
                        mg = Mathf.Lerp(mg, 1f, spec);
                        mb = Mathf.Lerp(mb, 1f, spec);

                        // Crisp dark outer glass perimeter hairline.
                        if (nr > 0.94f)
                        {
                            float rimDark = (nr - 0.94f) / 0.06f * 0.55f;
                            mr *= (1f - rimDark);
                            mg *= (1f - rimDark);
                            mb *= (1f - rimDark);
                        }

                        float cr = Mathf.Clamp01(mr) * 255f;
                        float cg = Mathf.Clamp01(mg) * 255f;
                        float cb = Mathf.Clamp01(mb) * 255f;

                        float inv = 1f - ma;
                        float outA = ma + a * inv;
                        r = (cr * ma + r * a * inv) / Mathf.Max(0.001f, outA);
                        g = (cg * ma + g * a * inv) / Mathf.Max(0.001f, outA);
                        b = (cb * ma + b * a * inv) / Mathf.Max(0.001f, outA);
                        a = outA;
                    }

                    px[row + pxX] = new Color32(ClampByte(r), ClampByte(g), ClampByte(b), ClampByte(a * 255f));
                }
            }

            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "PinView_Marble_" + team,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return tex;
        }

        private static Texture2D BuildSkillTex(int w, int h, Skill skill)
        {
            // Silver embossed beveled button plaque: 3x of 52x28 artboard units.
            var px = new Color32[w * h];
            float cx = BeltButtonW * 0.5f;
            float cy = BeltButtonH * 0.5f;

            for (int py = 0; py < h; py++)
            {
                int row = (h - 1 - py) * w;
                float y = (py + 0.5f) / Scale;
                float dy = y - cy;
                for (int pxX = 0; pxX < w; pxX++)
                {
                    float x = (pxX + 0.5f) / Scale;
                    float dx = x - cx;

                    float sd = SdRoundRect(x, y, cx, cy, 24.4f, 12.6f, 3.2f);
                    if (sd > 1.2f)
                    {
                        px[row + pxX] = new Color32(0, 0, 0, 0);
                        continue;
                    }

                    if (sd > 0.25f)
                    {
                        float sa = Mathf.Clamp01(1f - (sd - 0.25f) / 0.95f) * 0.65f;
                        px[row + pxX] = new Color32(10, 14, 18, ClampByte(sa * 255f));
                        continue;
                    }

                    // Brushed silver-platinum embossed gradient.
                    float vNorm = y / BeltButtonH;
                    uint hv = (uint)((py * 2654435761u) ^ (pxX * 374761393u));
                    float grain = (((py * 1103515245 + 12345) >> 16) & 255) / 255f - 0.5f;
                    float fine = ((hv & 255) / 255f - 0.5f) * 2.2f;
                    float baseV = Mathf.Lerp(218f, 152f, vNorm) + grain * 6.5f + fine;

                    // Embossed top-left bright bevel, bottom-right darker chamfer.
                    if (sd > -1.35f)
                    {
                        float bt = (sd + 1.35f) / 1.35f;
                        if (dy < 0f && dx < 22f) baseV += bt * 34f;
                        else if (dy > 0f) baseV -= bt * 58f;
                        if (Mathf.Abs(dx) > 22.8f) baseV -= bt * 34f;
                    }

                    // Subtle stamped inner groove inset frame matching reference button aesthetic.
                    float sdIn = SdRoundRect(x, y, cx, cy, 21.8f, 10.1f, 2.2f);
                    if (Mathf.Abs(sdIn) < 0.65f)
                    {
                        float gFade = 1f - Mathf.Abs(sdIn) / 0.65f;
                        baseV -= gFade * 36f;
                    }

                    float r = baseV, g = baseV + 2f, b = baseV + 5f;

                    // Crisp dark geometric icon etched/stamped in center (zero emoji, zero letters).
                    float iconA = EvalSkillIconAlpha(skill, dx, dy);
                    if (iconA > 0f)
                    {
                        r = Mathf.Lerp(r, 26f, iconA);
                        g = Mathf.Lerp(g, 31f, iconA);
                        b = Mathf.Lerp(b, 38f, iconA);
                    }
                    else
                    {
                        // Tiny bottom-right embossed catchlight along icon contour.
                        float iconSh = EvalSkillIconAlpha(skill, dx - 0.45f, dy - 0.55f);
                        if (iconSh > 0f)
                        {
                            float hi = iconSh * 0.42f;
                            r = Mathf.Lerp(r, 246f, hi);
                            g = Mathf.Lerp(g, 249f, hi);
                            b = Mathf.Lerp(b, 253f, hi);
                        }
                    }

                    float alpha = Mathf.Clamp01(0.5f - sd * 2.2f);
                    px[row + pxX] = new Color32(ClampByte(r), ClampByte(g), ClampByte(b), ClampByte(alpha * 255f));
                }
            }

            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                name = "PinView_Skill_" + skill,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return tex;
        }

        private static float EvalSkillIconAlpha(Skill skill, float dx, float dy)
        {
            Vector2 p = new Vector2(dx, dy);
            switch (skill)
            {
                case Skill.Storm:
                {
                    // 3 tapering spiral vortex arms around a tight core dot.
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float dMin = r - 1.65f;
                    if (r > 0.6f && r < 9.5f)
                    {
                        for (int a = 0; a < 3; a++)
                        {
                            float baseAng = a * (Mathf.PI * 2f / 3f);
                            Vector2 prev = new Vector2(Mathf.Cos(baseAng) * 1.4f, Mathf.Sin(baseAng) * 1.4f);
                            for (int s = 1; s <= 10; s++)
                            {
                                float t = s / 10f;
                                float sr = Mathf.Lerp(1.4f, 8.8f, t);
                                float sa = baseAng + t * 2.05f;
                                Vector2 cur = new Vector2(Mathf.Cos(sa) * sr, Mathf.Sin(sa) * sr);
                                float thick = Mathf.Lerp(1.45f, 0.25f, t);
                                float ds = DistToSeg(p, prev, cur) - thick;
                                if (ds < dMin) dMin = ds;
                                prev = cur;
                            }
                        }
                    }
                    return Mathf.Clamp01((0.35f - dMin) * 2.6f);
                }

                case Skill.Gun:
                {
                    // 3 vertical bullets side-by-side with pointed ogive noses & rimmed bases.
                    float dMin = 100f;
                    for (int i = -1; i <= 1; i++)
                    {
                        float bx = i * 5.6f;
                        float ax = Mathf.Abs(dx - bx);
                        float d;
                        if (dy < -3.2f)
                        {
                            // Pointed ogive tip curve
                            float ty = Mathf.Clamp01((dy + 8.3f) / 5.1f);
                            float hw = Mathf.Sqrt(ty) * 1.72f;
                            d = Mathf.Max(ax - hw, -8.3f - dy);
                        }
                        else if (dy <= 6.2f)
                        {
                            d = ax - 1.76f;
                        }
                        else if (dy <= 7.8f)
                        {
                            d = Mathf.Max(ax - 2.02f, dy - 7.8f);
                        }
                        else
                        {
                            d = dy - 7.8f;
                        }

                        // Thin bright horizontal crimp grooves on bullet casing.
                        if (ax < 1.9f && (Mathf.Abs(dy + 2.4f) < 0.36f || Mathf.Abs(dy - 5.9f) < 0.36f))
                        {
                            d = Mathf.Max(d, 0.45f);
                        }
                        if (d < dMin) dMin = d;
                    }
                    return Mathf.Clamp01((0.30f - dMin) * 2.8f);
                }

                case Skill.Shield:
                {
                    // Classic crisp heraldic shield outline with subtle inner center emblem.
                    float ax = Mathf.Abs(dx);
                    float ny = Mathf.Clamp01((dy + 8.2f) / 16.6f); // 0 top .. 1 bottom tip
                    float halfW = ny < 0.44f
                        ? 7.3f - ny * 0.6f
                        : 7.04f * Mathf.Pow(Mathf.Max(0f, 1f - (ny - 0.44f) / 0.56f), 0.78f);
                    float sd = Mathf.Max(ax - halfW, Mathf.Max(-8.2f - dy, dy - 8.4f));

                    // Thick outer frame + recessed clear inner moat + smaller crisp solid shield crest inside.
                    float outerBorder = Mathf.Abs(sd + 1.05f) - 1.05f;
                    float innerCore = sd + 3.4f;
                    float dFinal = Mathf.Min(outerBorder, innerCore);
                    return Mathf.Clamp01((0.32f - dFinal) * 2.6f);
                }

                case Skill.Orb:
                {
                    // Ringed planet: dark solid sphere + tilted uniform-width elliptical ring passing in front with clean gap cut.
                    float rPlanet = Mathf.Sqrt(dx * dx + dy * dy);
                    float dSphere = rPlanet - 5.15f;

                    // Rotate coordinates by -25 deg for tilted Saturn ellipse.
                    const float CosA = 0.9063f;
                    const float SinA = 0.4226f;
                    const float Ea = 10.6f;
                    const float Eb = 3.05f;
                    float rx = dx * CosA - dy * SinA;
                    float ry = dx * SinA + dy * CosA;
                    float er = Mathf.Sqrt((rx / Ea) * (rx / Ea) + (ry / Eb) * (ry / Eb));
                    float gx = rx / (Ea * Ea);
                    float gy = ry / (Eb * Eb);
                    float gLen = Mathf.Max(0.001f, Mathf.Sqrt(gx * gx + gy * gy));
                    float dRing = Mathf.Abs(er - 1.0f) * er / gLen - 0.95f;

                    // Front half of ring (ry >= 0) cuts a crisp bright gap over the sphere.
                    bool frontRing = ry >= -0.2f;
                    float sphereMask = dSphere;
                    if (frontRing && dRing < 1.05f)
                    {
                        sphereMask = Mathf.Max(sphereMask, 1.05f - dRing);
                    }
                    // Hide back half of ring behind sphere.
                    float ringMask = dRing;
                    if (!frontRing && dSphere < 0.1f)
                    {
                        ringMask = 5f;
                    }
                    return Mathf.Clamp01((0.32f - Mathf.Min(sphereMask, ringMask)) * 2.6f);
                }

                default: // Skill.Snipe (comet streaking up-right)
                {
                    // Rotate into comet axis (+x along forward direction toward top-right).
                    const float Inv = 0.70710678f;
                    float u = (dx - dy) * Inv;   // forward (+ toward top-right)
                    float v = (dx + dy) * Inv;   // perpendicular

                    // Rounded streamlined comet head at u=+4.2.
                    float headR = Mathf.Sqrt(((u - 4.2f) / 3.6f) * ((u - 4.2f) / 3.6f) + (v / 2.35f) * (v / 2.35f));
                    float dHead = (headR - 1f) * 2.7f;

                    // Main central tapering tail trailing down-left to u=-8.5.
                    float dTail = 5f;
                    if (u <= 3.6f && u >= -9.0f)
                    {
                        float t = (u + 9.0f) / 12.6f; // 0 tip .. 1 head
                        float hw = 0.25f + t * 2.0f;
                        dTail = Mathf.Abs(v) - hw;
                    }

                    // Two sleek flanking velocity streaks.
                    float dStreak1 = DistToSeg(new Vector2(u, v), new Vector2(-8.2f, 3.8f), new Vector2(-0.5f, 3.8f)) - 0.72f;
                    float dStreak2 = DistToSeg(new Vector2(u, v), new Vector2(-6.5f, -3.7f), new Vector2(-0.8f, -3.7f)) - 0.65f;

                    float d = Mathf.Min(Mathf.Min(dHead, dTail), Mathf.Min(dStreak1, dStreak2));
                    return Mathf.Clamp01((0.30f - d) * 2.6f);
                }
            }
        }

        private static Texture2D BuildGlowTex(int size)
        {
            var px = new Color32[size * size];
            for (int py = 0; py < size; py++)
            {
                float y = ((py + 0.5f) / size) * 2f - 1f;
                int row = (size - 1 - py) * size;
                for (int pxX = 0; pxX < size; pxX++)
                {
                    float x = ((pxX + 0.5f) / size) * 2f - 1f;
                    float d = Mathf.Sqrt(x * x + y * y);
                    float a = 0f;
                    if (d < 1f)
                    {
                        float t = 1f - d;
                        a = t * t * (0.45f + 0.55f * t);
                    }
                    px[row + pxX] = new Color32(255, 255, 255, ClampByte(a * 255f));
                }
            }
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            tex.SetPixels32(px); tex.Apply(false, true);
            return tex;
        }

        private static Texture2D BuildRingTex(int size)
        {
            var px = new Color32[size * size];
            for (int py = 0; py < size; py++)
            {
                float y = ((py + 0.5f) / size) * 2f - 1f;
                int row = (size - 1 - py) * size;
                for (int pxX = 0; pxX < size; pxX++)
                {
                    float x = ((pxX + 0.5f) / size) * 2f - 1f;
                    float d = Mathf.Sqrt(x * x + y * y);
                    float a = Mathf.Exp(-((d - 0.80f) * (d - 0.80f)) / 0.011f);
                    if (d > 0.99f) a *= (1f - d) * 100f;
                    px[row + pxX] = new Color32(255, 255, 255, ClampByte(Mathf.Clamp01(a) * 255f));
                }
            }
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            tex.SetPixels32(px); tex.Apply(false, true);
            return tex;
        }

        private static Texture2D BuildStarTex(int size)
        {
            var px = new Color32[size * size];
            for (int py = 0; py < size; py++)
            {
                float y = ((py + 0.5f) / size) * 2f - 1f;
                int row = (size - 1 - py) * size;
                for (int pxX = 0; pxX < size; pxX++)
                {
                    float x = ((pxX + 0.5f) / size) * 2f - 1f;
                    float ax = Mathf.Abs(x), ay = Mathf.Abs(y);
                    float r = Mathf.Sqrt(ax * ax + ay * ay);
                    float spikeH = Mathf.Exp(-ay * 10f) * Mathf.Clamp01(1f - ax);
                    float spikeV = Mathf.Exp(-ax * 10f) * Mathf.Clamp01(1f - ay);
                    float core = Mathf.Exp(-r * r * 14f);
                    float a = Mathf.Clamp01(Mathf.Max(core, Mathf.Max(spikeH, spikeV)));
                    px[row + pxX] = new Color32(255, 255, 255, ClampByte(a * 255f));
                }
            }
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            tex.SetPixels32(px); tex.Apply(false, true);
            return tex;
        }

        private static Texture2D BuildTrailTex(int w, int h)
        {
            // Right edge (x=1) thick & bright; left edge (x=0) tapers smoothly to transparent tip.
            var px = new Color32[w * h];
            for (int py = 0; py < h; py++)
            {
                float ny = Mathf.Abs(((py + 0.5f) / h) * 2f - 1f);
                int row = (h - 1 - py) * w;
                for (int pxX = 0; pxX < w; pxX++)
                {
                    float u = (pxX + 0.5f) / w; // 0 tail .. 1 head
                    float halfW = 0.08f + 0.92f * u;
                    float prof = ny < halfW ? (1f - ny / halfW) : 0f;
                    float a = prof * prof * Mathf.Pow(u, 1.35f);
                    px[row + pxX] = new Color32(255, 255, 255, ClampByte(a * 255f));
                }
            }
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            tex.SetPixels32(px); tex.Apply(false, true);
            return tex;
        }

        private static Texture2D BuildWispTex(int w, int h)
        {
            // Organic softly curved wind plume fading cleanly at all 4 sides.
            var px = new Color32[w * h];
            for (int py = 0; py < h; py++)
            {
                float v = (py + 0.5f) / h; // 0 top .. 1 bottom
                float bend = Mathf.Sin(v * Mathf.PI) * 0.16f - 0.08f;
                float envY = Mathf.Sin(v * Mathf.PI);
                envY = Mathf.Pow(envY, 0.85f);
                int row = (h - 1 - py) * w;
                for (int pxX = 0; pxX < w; pxX++)
                {
                    float u = ((pxX + 0.5f) / w) * 2f - 1f - bend;
                    float hw = 0.24f + 0.42f * (1f - v);
                    float d = Mathf.Abs(u) / hw;
                    float core = Mathf.Exp(-d * d * 2.5f);
                    float streak = Mathf.Exp(-((u + 0.06f) * (u + 0.06f)) / 0.015f) * 0.65f;
                    float a = Mathf.Clamp01((core * 0.70f + streak) * envY);
                    px[row + pxX] = new Color32(255, 255, 255, ClampByte(a * 255f));
                }
            }
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            tex.SetPixels32(px); tex.Apply(false, true);
            return tex;
        }

        private static Texture2D BuildSparkTex(int w, int h)
        {
            var px = new Color32[w * h];
            for (int py = 0; py < h; py++)
            {
                float ny = Mathf.Abs(((py + 0.5f) / h) * 2f - 1f);
                int row = (h - 1 - py) * w;
                for (int pxX = 0; pxX < w; pxX++)
                {
                    float nx = Mathf.Abs(((pxX + 0.5f) / w) * 2f - 1f);
                    float a = Mathf.Clamp01(1f - nx) * Mathf.Exp(-ny * ny * 3.8f);
                    px[row + pxX] = new Color32(255, 255, 255, ClampByte(a * 255f));
                }
            }
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            tex.SetPixels32(px); tex.Apply(false, true);
            return tex;
        }

        private static Texture2D BuildEdgeFadeTex(int w, int h)
        {
            var px = new Color32[w * h];
            for (int pxX = 0; pxX < w; pxX++)
            {
                float u = (pxX + 0.5f) / w; // 0 dark left .. 1 transparent right
                float t = 1f - u;
                byte a = ClampByte(t * t * 185f);
                var c = new Color32(10, 14, 20, a);
                for (int py = 0; py < h; py++)
                {
                    px[py * w + pxX] = c;
                }
            }
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            tex.SetPixels32(px); tex.Apply(false, true);
            return tex;
        }

        // =====================================================================
        // Shared Pipe Polyline Geometry (exact match to baked static return pipes)
        // =====================================================================

        private static PipePath[] BuildPipePaths()
        {
            var arr = new PipePath[6];
            arr[0] = MakePipePath(43f, 269f, 277.5f, true);
            arr[1] = MakePipePath(87.5f, 277f, 285.5f, true);
            arr[2] = MakePipePath(133f, 285f, 293.5f, true);
            arr[3] = MakePipePath(239f, 285f, 293.5f, false);
            arr[4] = MakePipePath(284.5f, 277f, 285.5f, false);
            arr[5] = MakePipePath(329f, 269f, 277.5f, false);
            return arr;
        }

        private static PipePath MakePipePath(float startX, float startY, float horizY, bool left)
        {
            var list = new List<Vector2>(24);
            float dir = left ? -1f : 1f;
            float elbowR = Mathf.Min(9f, horizY - startY);
            float bendY = horizY - elbowR;
            float arcCx = startX + dir * elbowR;
            float arcCy = bendY;
            float railX = left ? 12.2f : 359.8f; // centerline of recessed dark channel inside outer chrome frame
            const float TopY = 12.2f;
            const float CornerR = 10.8f;
            float topArcCx = left ? (railX + CornerR) : (railX - CornerR);
            float topArcCy = TopY + CornerR;

            list.Add(new Vector2(startX, startY));
            for (int i = 0; i <= 6; i++)
            {
                float a = (left ? 0f : Mathf.PI) + (left ? (Mathf.PI * 0.5f) : (-Mathf.PI * 0.5f)) * (i / 6f);
                list.Add(new Vector2(arcCx + Mathf.Cos(a) * elbowR, arcCy + Mathf.Sin(a) * elbowR));
            }
            list.Add(new Vector2(railX, horizY));
            list.Add(new Vector2(railX, topArcCy));
            for (int i = 1; i <= 6; i++)
            {
                // Screen-space Y increases downward: left curves PI -> 1.5*PI; right curves 0 -> -0.5*PI.
                float a = (left ? Mathf.PI : 0f) + (left ? (Mathf.PI * 0.5f) : (-Mathf.PI * 0.5f)) * (i / 6f);
                list.Add(new Vector2(topArcCx + Mathf.Cos(a) * CornerR, topArcCy + Mathf.Sin(a) * CornerR));
            }
            list.Add(new Vector2(186f, TopY));

            Vector2[] pts = list.ToArray();
            float[] cum = new float[pts.Length];
            float total = 0f;
            for (int i = 1; i < pts.Length; i++)
            {
                total += Vector2.Distance(pts[i - 1], pts[i]);
                cum[i] = total;
            }
            return new PipePath { pts = pts, cumLen = cum, totalLen = total };
        }

        private static Vector2 SamplePipe(PipePath path, float t)
        {
            if (t <= 0f) return path.pts[0];
            if (t >= 1f) return path.pts[path.pts.Length - 1];
            float target = t * path.totalLen;
            for (int i = 1; i < path.cumLen.Length; i++)
            {
                if (target <= path.cumLen[i])
                {
                    float seg = path.cumLen[i] - path.cumLen[i - 1];
                    float k = seg > 0.0001f ? (target - path.cumLen[i - 1]) / seg : 0f;
                    return Vector2.Lerp(path.pts[i - 1], path.pts[i], k);
                }
            }
            return path.pts[path.pts.Length - 1];
        }

        // =====================================================================
        // Helpers: Label Formatting, Pools, SDF Math
        // =====================================================================

        private void PreseedLabels()
        {
            double v = 16.0;
            for (int i = 0; i <= 25; i++)
            {
                long key = (long)Math.Round(v);
                _labelCache[key] = FormatCompactUncached(v);
                v *= 2.0;
            }
        }

        private string FormatCompact(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value) || value < 0.0) return "0";
            long key = (long)Math.Round(value);
            if (_labelCache.TryGetValue(key, out string cached)) return cached;
            string s = FormatCompactUncached(value);
            if (_labelCache.Count < 512) _labelCache[key] = s;
            return s;
        }

        private static string FormatCompactUncached(double value)
        {
            if (value < 1000.0) return Math.Round(value).ToString("0");
            if (value < 1000000.0)
            {
                double k = value / 1000.0;
                return k < 10.0 ? k.ToString("0.0") + "k" : Math.Round(k).ToString("0") + "k";
            }
            double m = value / 1000000.0;
            if (m < 10.0) return m.ToString("0.00") + "M";
            if (m < 100.0) return m.ToString("0.0") + "M";
            return Math.Round(m).ToString("0") + "M";
        }

        private void SpawnSpark(Vector2 p, Vector2 v, float life, float size, float drag, Color col)
        {
            ref Spark sp = ref _sparks[_sparkCursor];
            _sparkCursor = (_sparkCursor + 1) % _sparks.Length;
            sp.active = true;
            sp.p = p;
            sp.v = v;
            sp.age = 0f;
            sp.life = life;
            sp.size = size;
            sp.drag = drag;
            sp.col = col;
        }

        private void SpawnRing(Vector2 p, float r0, float r1, float life, Color col)
        {
            ref Ring rg = ref _rings[_ringCursor];
            _ringCursor = (_ringCursor + 1) % _rings.Length;
            rg.active = true;
            rg.p = p;
            rg.age = 0f;
            rg.life = life;
            rg.r0 = r0;
            rg.r1 = r1;
            rg.col = col;
        }

        private float RandRange(float min, float max)
        {
            _rng = _rng * 1664525u + 1013904223u;
            return min + ((_rng & 0x00FFFFFFu) / 16777216f) * (max - min);
        }

        private static int ClampTeam(int team)
        {
            if (team < 0) return 0;
            if (team > 3) return 3;
            return team;
        }

        private static Vector2 EvalQuad(Vector2 p0, Vector2 p1, Vector2 p2, float t)
        {
            float it = 1f - t;
            return new Vector2(
                it * it * p0.x + 2f * it * t * p1.x + t * t * p2.x,
                it * it * p0.y + 2f * it * t * p1.y + t * t * p2.y);
        }

        private static float SdRoundRect(float px, float py, float cx, float cy, float hw, float hh, float r)
        {
            float qx = Mathf.Abs(px - cx) - (hw - r);
            float qy = Mathf.Abs(py - cy) - (hh - r);
            float ox = qx > 0f ? qx : 0f;
            float oy = qy > 0f ? qy : 0f;
            float outD = Mathf.Sqrt(ox * ox + oy * oy);
            float inD = Mathf.Min(Mathf.Max(qx, qy), 0f);
            return outD + inD - r;
        }

        private static float DistToSeg(Vector2 p, Vector2 a, Vector2 b)
        {
            float abx = b.x - a.x;
            float aby = b.y - a.y;
            float lenSq = abx * abx + aby * aby;
            float t = lenSq > 0.0001f ? Mathf.Clamp01(((p.x - a.x) * abx + (p.y - a.y) * aby) / lenSq) : 0f;
            float dx = p.x - (a.x + abx * t);
            float dy = p.y - (a.y + aby * t);
            return Mathf.Sqrt(dx * dx + dy * dy);
        }

        private static void GetBounds(float minX, float minY, float maxX, float maxY, int W, int H, out int x0, out int x1, out int y0, out int y1)
        {
            x0 = Mathf.Max(0, Mathf.FloorToInt(minX * Scale));
            x1 = Mathf.Min(W - 1, Mathf.CeilToInt(maxX * Scale));
            y0 = Mathf.Max(0, Mathf.FloorToInt(minY * Scale));
            y1 = Mathf.Min(H - 1, Mathf.CeilToInt(maxY * Scale));
        }

        private static Color32 BlendRgb(Color32 dst, float r, float g, float b, float alpha)
        {
            float a = Mathf.Clamp01(alpha);
            float inv = 1f - a;
            return new Color32(
                ClampByte(dst.r * inv + r * a),
                ClampByte(dst.g * inv + g * a),
                ClampByte(dst.b * inv + b * a),
                255);
        }

        private static byte ClampByte(float v)
        {
            if (v <= 0f) return 0;
            if (v >= 255f) return 255;
            return (byte)(v + 0.5f);
        }

        private static void DestroyTex(ref Texture2D tex)
        {
            if (tex == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(tex);
            else UnityEngine.Object.DestroyImmediate(tex);
            tex = null;
        }
    }
}
