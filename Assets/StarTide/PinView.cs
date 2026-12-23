using System;
using System.Collections.Generic;
using System.Globalization;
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
        private const float BeltPeriod = 330f;
        private const float BeltSpacing = 55f;
        private const float BeltOrigin = 20.5f;
        private const float BeltButtonW = 51f;
        private const float BeltButtonH = 38f;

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

        private readonly Dictionary<double, string> _labelCache = new(128);
        private GUIStyle _labelStyle, _skillStyle;
        private static readonly string[] Units = { "", "K", "M", "B", "T" };
        private readonly Font _font;
        private static readonly string[] SkillNames = { "风暴", "机枪", "护盾", "大球", "狙击" };
        private readonly GUIContent _measure = new GUIContent();
        private float _lastTime;
        private float _windTime;
        private bool _hasTime;
        private const uint InitialFxSeed = 0x5A17C93Du;
        private uint _rng = InitialFxSeed;
        private bool _disposed;

        public PinView(Font font = null)
        {
            _font = font;
            _sparks = new Spark[192];
            _rings = new Ring[32];
            _arcs = new Arc[24];
            _pipePaths = BuildPipePaths();

            _glowTex = BuildGlowTex(64);
            _ringTex = BuildRingTex(64);
            _starTex = BuildStarTex(64);
            _trailTex = BuildTrailTex(128, 48);
            _wispTex = BuildWispTex(64, 128);
            _sparkTex = BuildSparkTex(48, 12);
            _edgeFadeTex = BuildEdgeFadeTex(24, 4);
            _pegTex = BuildPegTex(60);
            _launcherTex = BuildLauncherTex(84, 108);

            _marbleTex = new Texture2D[4];
            for (int t = 0; t < 4; t++)
            {
                _marbleTex[t] = BuildMarbleTex(96, t, true);
            }

            _skillTex = new Texture2D[5];
            for (int s = 0; s < 5; s++)
            {
                _skillTex[s] = BuildSkillTex(153, 114, (Skill)s);
            }

            _boardTex = BuildBoardTex(_pipePaths);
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
                if (d > 0f)
                {
                    dt = Mathf.Min(.05f, d);
                    // Integrate the change in speed so rising wind never jumps in phase.
                    _windTime += d * Mathf.Lerp(1f, 1.55f, table.WindProgress);
                }
            }
            else
            {
                _hasTime = true;
                _windTime = time;
            }
            _lastTime = time;
            StepFx(dt);

            EnsureStyles();

            Color savedColor = GUI.color;
            Matrix4x4 savedMatrix = GUI.matrix;

            try
            {
                GUI.color = Color.white;
                GUI.DrawTexture(BoardRect, _boardTex);
                DrawWindWisps(_windTime, table.WindProgress);
                DrawBelt(table.offset);
                DrawPipeLights(table.pipes);
                DrawPegs(table.pins, table.flash);

                GUI.color = Color.white;
                GUI.matrix = TideGui.Rotated(savedMatrix, -table.angle, LauncherPivot);
                GUI.DrawTexture(LauncherRect, _launcherTex);
                GUI.matrix = savedMatrix;

                // 8. Marble tapering colored trails + glass marbles.
                DrawBalls(table.balls, time);

                // 9. Impact/redeem shockwave rings & velocity-aligned spark needles.
                DrawRings();
                DrawSparks();

                // 10. Compact values centered on the marbles.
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
                SpawnRing(p, 3f, 15f, 0.20f, new Color(bright.r, bright.g, bright.b, 0.42f));
                for (int i = 0; i < 3; i++)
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
                SpawnRing(p, 4f, 20f, 0.28f, new Color(gold.r, gold.g, gold.b, 0.54f));
                SpawnRing(p, 3f, 18f, 0.22f, new Color(bright.r, bright.g, bright.b, 0.85f));
                for (int i = 0; i < 6; i++)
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

            int sparkCount = ghost ? 9 : 6 + (int)(mag * 4f);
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
            arc.width = (ghost ? 1.7f : 1.1f) + mag * .6f;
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
            _skillStyle = new GUIStyle(_labelStyle) { font = _font, fontSize = 9 };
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

        private void DrawWindWisps(float time, float strength)
        {
            float center = PinTable.CenterX, half = PinTable.CushionHalfWidth;
            float top = PinTable.CushionTop, height = PinTable.CushionBottom - top;
            float glow = (.88f + .12f * Mathf.Sin(time * 2.1f)) * Mathf.Lerp(.85f, 1.16f, strength);
            GUI.color = new Color(.34f, .70f, .92f, .16f * glow);
            GUI.DrawTexture(new Rect(center - 1.35f*half, top, 2.7f*half, 1.16f*height), _glowTex);
            GUI.color = new Color(.46f, .82f, 1f, .14f * glow);
            GUI.DrawTexture(new Rect(center - half, top + .42f*height, 2f*half, .62f*height), _glowTex);

            // 9 curving upward-drifting translucent wind wisps fanning slightly outward.
            Matrix4x4 baseM = GUI.matrix;
            for (int i = 0; i < 9; i++)
            {
                float seed = i * 1.372f;
                float cycle = (time * (0.48f + (i % 3) * 0.11f) + i * 0.111f) % 1f;
                float fade = Mathf.Sin(cycle * Mathf.PI);
                fade *= fade;

                float fan = (i - 4) * 0.25f; // -1 .. +1
                float spread = half * (.14f + cycle * .68f);
                float sway = Mathf.Sin(time * 2.3f + seed + cycle * 3f) * half * .105f;
                float cx = center + fan * spread + sway;
                float cy = top + height * (.92f - cycle * .77f);
                float w = half * (.31f + cycle * .36f);
                float h = height * (.30f + cycle * .31f) * Mathf.Lerp(.92f, 1.12f, strength);
                float ang = fan * (16f + cycle * 18f) + Mathf.Cos(time * 1.8f + seed) * 5f;

                float alpha = (.16f + (i % 2) * .08f) * fade * glow;
                GUI.color = new Color(0.58f, 0.86f, 1.00f, alpha);
                GUI.matrix = TideGui.Rotated(baseM, ang, new Vector2(cx, cy));
                GUI.DrawTexture(new Rect(cx - w * 0.5f, cy - h * 0.5f, w, h), _wispTex);
            }
            GUI.matrix = baseM;
        }

        private void DrawBelt(float offset)
        {
            GUI.BeginGroup(new Rect(BeltClipLeft,420,BeltPeriod,42));
            try
            {
                for (int i = 0; i < PinTable.belt.Length; i++)
                {
                    float x = Mathf.Repeat(48f - BeltOrigin + i*BeltSpacing + offset,BeltPeriod) + BeltOrigin - BeltClipLeft;
                    int skill = (int)PinTable.belt[i];
                    DrawTile(x,skill);
                    if (x < BeltButtonW/2) DrawTile(x+BeltPeriod,skill);
                    if (x > BeltPeriod-BeltButtonW/2) DrawTile(x-BeltPeriod,skill);
                }
            }
            finally { GUI.EndGroup(); }
            Matrix4x4 m = GUI.matrix;
            GUI.color = Color.white;
            GUI.DrawTexture(new Rect(BeltClipLeft,420,10,42),_edgeFadeTex);
            GUI.matrix = TideGui.Rotated(m,180,new Vector2(BeltClipRight-5,441));
            GUI.DrawTexture(new Rect(BeltClipRight-10,420,10,42),_edgeFadeTex);
            GUI.matrix = m;
        }

        private void DrawTile(float x, int skill)
        {
            GUI.color = Color.white;
            GUI.DrawTexture(new Rect(x-BeltButtonW*.5f,2,BeltButtonW,38),_skillTex[skill]);
            GUI.color = new Color(.80f,.90f,.97f);
            GUI.Label(new Rect(x-24,4,48,13),SkillNames[skill],_skillStyle);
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

                // Fading beads trace each return channel.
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
                float g = 7f + 6f * u;
                GUI.color = new Color(0.76f, 0.94f, 1.00f, 0.32f * u);
                GUI.DrawTexture(new Rect(p.x - g, p.y - g, g * 2f, g * 2f), _glowTex);

                float s = 5f + 6f * u;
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

                // The table already smooths the history point in simulation time.
                // Length follows speed, including slow rolls and reversals on a peg.
                float len = Mathf.Sqrt(lenSq);
                float drawnLen = Mathf.Min(64f, len * 2.65f + m.radius * .72f);
                if (dx > .001f) drawnLen = Mathf.Min(drawnLen, len * (m.p.x - LeftWall) / dx);
                if (dx < -.001f) drawnLen = Mathf.Min(drawnLen, len * (m.p.x - RightWall) / dx);
                if (dy > .001f) drawnLen = Mathf.Min(drawnLen, len * (m.p.y - TopWall) / dy);
                if (dy < -.001f) drawnLen = Mathf.Min(drawnLen, len * (m.p.y - 423f) / dy);
                if (drawnLen <= m.radius) continue;
                float ang = Mathf.Atan2(dy, dx) * Mathf.Rad2Deg;
                int t = ClampTeam(m.team);
                Color main = TeamMain[t];
                Color bright = TeamBright[t];
                float alpha = (m.ghost ? .48f : .89f) * Mathf.SmoothStep(0f, 1f, len / 8f);

                GUI.matrix = TideGui.Rotated(baseM, ang, m.p);

                // A broad team-coloured plume with a shorter luminous core.
                float wOuter = m.radius * 2.48f;
                GUI.color = new Color(main.r, main.g, main.b, alpha);
                GUI.DrawTexture(new Rect(m.p.x - drawnLen, m.p.y - wOuter * .5f, drawnLen, wOuter), _trailTex);
                float wInner = m.radius * 1.24f;
                GUI.color = new Color(bright.r, bright.g, bright.b, alpha * .47f);
                GUI.DrawTexture(new Rect(m.p.x - drawnLen * .82f, m.p.y - wInner * .5f, drawnLen * .82f, wInner), _trailTex);
            }
            GUI.matrix = baseM;

            // Pass 2: Rich jewel glass marbles.
            for (int i = 0; i < balls.Count; i++)
            {
                Marble m = balls[i];
                if (m == null) continue;
                int t = ClampTeam(m.team);
                float r = m.radius;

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
                _measure.text = FormatCompact(m.value);
                Vector2 size = _labelStyle.CalcSize(_measure);
                float scale = Mathf.Min(.58f, 1.74f * m.radius / Mathf.Max(1f, size.x));
                GUI.matrix = baseM * Matrix4x4.TRS(m.p, Quaternion.identity, new Vector3(scale, scale, 1f));
                GUI.color = m.ghost ? new Color(0.92f, 0.97f, 1f, 0.95f) : Color.white;
                GUI.Label(new Rect(-.5f * size, size), _measure, _labelStyle);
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
                    float wob = Mathf.Sin(t * 21f + time * 38f + arc.seed) * .8f * envSin * (1f - u * 0.5f);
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
                    GUI.color = new Color(main.r, main.g, main.b, 0.31f * segFade);
                    GUI.DrawTexture(new Rect(prev.x - 1.5f, prev.y - ow * 0.5f, len + 3.0f, ow), _sparkTex);

                    // Crisp bright inner core filament.
                    float iw = arc.width * (0.85f - 0.25f * t);
                    GUI.color = new Color(
                        Mathf.Lerp(bright.r, 1f, 0.58f),
                        Mathf.Lerp(bright.g, 1f, 0.58f),
                        Mathf.Lerp(bright.b, 1f, 0.58f),
                        0.63f * segFade);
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
        // Static board and sprites
        // =====================================================================

        static Texture2D BakeTexture(int w, int h, Color32[] pixels)
        {
            var tex = new Texture2D(w,h,TextureFormat.RGBA32,false) {
                wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            tex.SetPixels32(pixels);
            tex.Apply(false,true);
            return tex;
        }

        // Faint guides follow the collision geometry and the exact return paths.
        private static Texture2D BuildBoardTex(PipePath[] paths)
        {
            const int w = BoardTexW, h = BoardTexH;
            var pixels = new Color32[w*h];
            for (int iy=0; iy<h; iy++)
            for (int ix=0; ix<w; ix++)
            {
                float x=(ix+.5f)/Scale, y=(iy+.5f)/Scale;
                float dx=(x-186)/186, dy=(y-206)/262;
                float light = Mathf.Clamp01(1 - .64f*dx*dx - dy*dy);
                Color32 c = new Color32(5,12,24,255);
                c = BlendRgb(c,9,30,50,light);
                float grid = Mathf.Min(Mathf.Abs(Mathf.Repeat(x-18,48)-24),Mathf.Abs(Mathf.Repeat(y+24,48)-24));
                if (grid < .48f) c = BlendRgb(c,80,134,159,(.48f-grid)*.16f);
                float edge = Mathf.Min(x-LeftWall,RightWall-x);
                if (edge < 0 || y < TopWall || y > 420) c = BlendRgb(c,3,9,18,.68f);
                if (Mathf.Abs(edge) < .55f) c = BlendRgb(c,95,149,169,.39f);
                if (Mathf.Abs(y-TopWall) < .42f && edge>0 && x%8 < 4) c=BlendRgb(c,126,176,196,.34f);
                if (y >= 420 && edge>=0) c = BlendRgb(c,9,20,32,.75f);
                pixels[(h-iy-1)*w+ix]=c;
            }

            void Stroke(Vector2 a, Vector2 b, float r, Color color)
            {
                float pad = r+.5f;
                GetBounds(Mathf.Min(a.x,b.x)-pad,Mathf.Min(a.y,b.y)-pad,
                          Mathf.Max(a.x,b.x)+pad,Mathf.Max(a.y,b.y)+pad,w,h,
                          out int x0,out int x1,out int y0,out int y1);
                for (int py=y0;py<=y1;py++)
                for (int px=x0;px<=x1;px++)
                {
                    float dist=DistToSeg(new Vector2((px+.5f)/Scale,(py+.5f)/Scale),a,b);
                    int at=(h-py-1)*w+px;
                    pixels[at]=BlendRgb(pixels[at],color.r*255,color.g*255,color.b*255,
                        Mathf.Clamp01(.5f+(r-dist)*Scale)*color.a);
                }
            }

            foreach (PipePath path in paths)
            {
                for (int j=1;j<path.pts.Length;j++)
                    Stroke(path.pts[j-1],path.pts[j],.54f,new Color(.085f,.19f,.25f,.68f));
            }

            foreach (var slot in PinTable.Slots)
            {
                Vector2 a=slot.tip, b=slot.foot;
                Stroke(a,b,2.75f,new Color(.36f,.55f,.65f,.86f));
                Stroke(a,b,2.05f,new Color(.079f,.17f,.235f));
                Stroke(a+Vector2.up*1.5f,a+Vector2.up*8,.52f,new Color(.56f,.92f,1,.68f));

                Vector2 center=slot.mouth;
                float halfWidth=(slot.right-slot.left)*.34f;
                Vector2 left=new Vector2(center.x-halfWidth,center.y+8);
                Stroke(left,left+Vector2.right*(2*halfWidth),.68f,new Color(.25f,.64f,.75f,.68f));
                GetBounds(center.x-14,center.y-10,center.x+14,center.y+10,w,h,
                    out int x0,out int x1,out int y0,out int y1);
                for (int py=y0;py<=y1;py++)
                for (int px=x0;px<=x1;px++)
                {
                    float x=(px+.5f)/Scale-center.x, y=(py+.5f)/Scale-center.y;
                    float gd=EvalMultiplierGlyphDist(x*.80f,y*.80f,slot.multiplier);
                    int at=(h-py-1)*w+px;
                    pixels[at]=BlendRgb(pixels[at],211,239,251,(.88f-gd)*3f);
                }
            }
            foreach (var slot in PinTable.Slots)
                Stroke(slot.outerFoot,slot.foot,1.1f,new Color(.22f,.4f,.51f));
            return BakeTexture(w,h,pixels);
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

        private static Texture2D BuildPegTex(int size)
        {
            var pixels = new Color32[size*size];
            for (int y=0;y<size;y++)
            for (int x=0;x<size;x++)
            {
                float dx=(x+.5f)/Scale-10, dy=(y+.5f)/Scale-10;
                float r=Mathf.Sqrt(dx*dx+dy*dy);
                Color c=Color.Lerp(new Color(.23f,.29f,.34f),new Color(.73f,.82f,.87f),
                    Mathf.Clamp01(.40f-.10f*dx+.12f*dy));
                float glint = Mathf.Exp(-((dx+.85f)*(dx+.85f)+(dy-.85f)*(dy-.85f))*1.8f);
                c = Color.Lerp(c,Color.white,.52f*glint);
                c.a=Mathf.Clamp01(3.2f-r);
                pixels[y*size+x]=c;
            }
            return BakeTexture(size,size,pixels);
        }

        private static Texture2D BuildLauncherTex(int w,int h)
        {
            var pixels=new Color32[w*h];
            for (int y=0;y<h;y++)
            for (int x=0;x<w;x++)
            {
                float dx=(x+.5f)/Scale-14, dy=(y+.5f)/Scale-10;
                float r=Mathf.Sqrt(dx*dx+dy*dy);
                float barrel=SdRoundRect(dx,dy,0,7,2.5f,7,1);
                Color c=Color.Lerp(new Color(.06f,.15f,.22f),new Color(.47f,.74f,.85f),
                    Mathf.Clamp01(1.15f-Mathf.Abs(r-6.7f)));
                if (r<2.8f || (dy>9 && barrel<0)) c=new Color(.38f,.89f,.96f);
                c.a=Mathf.Clamp01(.5f-Mathf.Min(r-7.1f,barrel)*3);
                pixels[(h-1-y)*w+x]=c;
            }
            return BakeTexture(w,h,pixels);
        }

        internal static Texture2D BuildMarbleTex(int size, int team, bool onBoard = false)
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

                        // Keep the board values on a saturated glass centre. A thin
                        // upper crescent catches the light above the text.
                        if (onBoard)
                        {
                            float lens = .16f + .76f * fresnel;
                            Color glass = Color.Lerp(deep, main, lens);
                            float crescent = Mathf.Exp(-Mathf.Pow((nr-.86f)/.075f,2f))
                                * Mathf.Clamp01(-ny-.32f*nx);
                            float edge = Mathf.Exp(-Mathf.Pow((nr-.965f)/.065f,2f));
                            float shine = .65f*crescent + .50f*edge + .76f*dotSpec;
                            glass = Color.Lerp(glass, bright, Mathf.Clamp01(caustic * .5f + .34f*edge));
                            glass = Color.Lerp(glass, Color.white, Mathf.Clamp01(shine));
                            mr = glass.r; mg = glass.g; mb = glass.b;
                        }
                        else if (nr > 0.94f)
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
            var px = new Color32[w*h];
            for (int y=0;y<h;y++)
            for (int x=0;x<w;x++)
            {
                float dx=(x+.5f)/Scale-BeltButtonW*.5f, dy=(y+.5f)/Scale-BeltButtonH*.5f;
                float sd=SdRoundRect(dx,dy,0,0,25,18.5f,2);
                Color c=Color.Lerp(new Color(.057f,.121f,.176f),new Color(.031f,.072f,.109f),.5f+dy/BeltButtonH);
                c=Color.Lerp(c,new Color(.17f,.30f,.39f),Mathf.Clamp01(sd+1));
                float icon=EvalSkillIconAlpha(skill,dx*1.37f,(dy-6.4f)*1.37f);
                c=Color.Lerp(c,new Color(.53f,.82f,.93f),icon);
                c.a=Mathf.Clamp01(.5f-sd*Scale);
                px[(h-y-1)*w+x]=c;
            }
            return BakeTexture(w,h,px);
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
                            d = Mathf.Max(ax - 2.02f, dy - 7.8f);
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
                    float halfW = .12f + .88f * Mathf.Sqrt(u);
                    float radial = Mathf.Clamp01(ny / halfW);
                    float prof = 1f - Mathf.SmoothStep(0f, 1f, radial);
                    float a = prof * Mathf.SmoothStep(0f, 1f, u);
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
            var arr = new PipePath[PinTable.Slots.Length];
            for (int i = 0; i < arr.Length; ++i)
            {
                Vector2 center = PinTable.Slots[i].mouth;
                arr[i] = MakePipePath(center.x, center.y + 12, center.y + 20.5f, center.x < BoardW*.5f);
            }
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
            float railX = left ? 12.2f : 359.8f; // centerline of return channel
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

        private string FormatCompact(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value) || value < 0.0) return "0";
            if (_labelCache.TryGetValue(value, out string cached)) return cached;
            string s = FormatCompactUncached(value);
            if (_labelCache.Count < 512) _labelCache[value] = s;
            return s;
        }

        private static string FormatCompactUncached(double value)
        {
            double scaled = value;
            int unit = 0;
            while (scaled >= 999.5)
            {
                if (++unit == Units.Length)
                    return value.ToString("0.#e0", CultureInfo.InvariantCulture);
                scaled /= 1000;
            }
            return scaled.ToString(scaled < 10 ? "0.#" : "0", CultureInfo.InvariantCulture) + Units[unit];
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
