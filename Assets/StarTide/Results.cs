using System;
using UnityEngine;

namespace Tide
{
    public sealed class Results : IDisposable
    {
        private const float ArtW = 852f;
        private const float ArtH = 480f;
        private const float PageDuration = 8f;
        private const float FadeInDuration = 0.55f;

        // Team order: red, green, blue, yellow (matches battle.bases[0..3]).
        private static readonly string[] TeamNames = { "红方", "绿方", "蓝方", "黄方" };
        private static readonly string[] SkillNames = { "风暴", "机枪", "护盾", "大球", "狙击" };
        private static readonly string[] RadarLabels = { "领土占比", "总兑现", "额外弹珠", "护盾兑现", "进攻兑现", "生存时长" };

        private static readonly Color[] TeamMain =
        {
            new Color(0.95f, 0.25f, 0.42f, 1f),
            new Color(0.18f, 0.88f, 0.56f, 1f),
            new Color(0.28f, 0.62f, 1.00f, 1f),
            new Color(0.98f, 0.72f, 0.22f, 1f)
        };

        private static readonly Color[] TeamLight =
        {
            new Color(1.00f, 0.62f, 0.72f, 1f),
            new Color(0.60f, 1.00f, 0.82f, 1f),
            new Color(0.64f, 0.86f, 1.00f, 1f),
            new Color(1.00f, 0.90f, 0.58f, 1f)
        };

        private static readonly Color TextPrimary = new Color(0.94f, 0.96f, 0.99f, 1f);
        private static readonly Color TextMuted = new Color(0.56f, 0.62f, 0.70f, 1f);
        private static readonly Color TextDim = new Color(0.40f, 0.45f, 0.53f, 1f);
        private static readonly Color Hairline = new Color(1f, 1f, 1f, 0.11f);
        private static readonly Color TrackColor = new Color(1f, 1f, 1f, 0.08f);

        private static readonly Vector2[] HexDirs = BuildHexDirs();

        private Texture2D _bgTex;
        private Texture2D[] _bubbleTex;
        private Texture2D _crownTex;
        private Texture2D _glowTex;
        private Texture2D _whiteTex;
        private Material _glMat;

        private Font _font;
        private bool _ownsFont;
        private GUIStyle _styleCenter;
        private GUIStyle _styleLeft;
        private GUIStyle _styleRight;

        // Cached snapshot so steady-state Draw() allocates zero strings per frame.
        private Battle _cachedBattle;
        private float _cachedTime = -1f;
        private int _cachedWinner = -99;
        private int _winnerIdx;
        private float _endTime;
        private readonly double[] _teamTotal = new double[4];
        private readonly double[] _teamOffense = new double[4];
        private readonly double[] _teamSurvive = new double[4];
        private readonly int[] _teamTopSkill = new int[4];
        private readonly int[] _rankOrder = { 0, 1, 2, 3 };
        private readonly string[] _strTotal = new string[4];
        private readonly string[] _strGlobalShare = new string[4];
        private readonly string[] _strLandShare = new string[4];
        private readonly string[] _strBonus = new string[4];
        private readonly string[] _strBreaks = new string[4];
        private readonly string[] _strShieldSkill = new string[4];
        private readonly string[] _strOffense = new string[4];
        private readonly string[] _strEndClock = new string[4];
        private readonly string[] _strEndTitle = new string[4];
        private readonly string[,] _strSkillVal = new string[4, 5];
        private readonly string[,] _strSkillPct = new string[4, 5];
        private readonly float[,] _radarNorm = new float[4, 6];
        private readonly float[,] _skillFrac = new float[4, 5];
        private readonly string[] _strRankLine = new string[4];
        private string _strIntroSub = "";
        private double _grandTotal;
        private bool _disposed;

        public Results()
        {
            _bgTex = BuildStarBgTex(852, 480);
            _bubbleTex = new Texture2D[4];
            for (int t = 0; t < 4; t++)
            {
                _bubbleTex[t] = BuildBubbleTex(192, t);
            }
            _crownTex = BuildCrownTex(160);
            _glowTex = BuildGlowTex(96);
            _whiteTex = new Texture2D(1, 1, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Point
            };
            _whiteTex.SetPixel(0, 0, Color.white);
            _whiteTex.Apply(false, true);

            Shader sh = Shader.Find("Hidden/Internal-Colored");
            if (sh != null)
            {
                _glMat = new Material(sh) { hideFlags = HideFlags.HideAndDontSave };
                _glMat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                _glMat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                _glMat.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);
                _glMat.SetInt("_ZWrite", 0);
            }

            try
            {
                Font osFont = Font.CreateDynamicFontFromOSFont(
                    new[] { "Microsoft YaHei", "Microsoft YaHei UI", "SimHei", "PingFang SC", "Noto Sans CJK SC", "Arial" },
                    32);
                if (osFont != null)
                {
                    _font = osFont;
                    _ownsFont = true;
                }
            }
            catch
            {
                _font = null;
                _ownsFont = false;
            }
        }

        internal void Reset() => _cachedBattle = null;

        public void Draw(Battle battle, float elapsed, bool controlsVisible = false)
        {
            if (_disposed || battle == null || battle.bases == null || battle.bases.Length < 4) return;

            EnsureStyles();
            EnsureSnapshot(battle);

            float t = elapsed < 0f ? 0f : elapsed;
            int page = ((int)(t / PageDuration)) % 3;
            float pageTime = t % PageDuration;
            float introAlpha = Mathf.Clamp01(t / FadeInDuration);
            float pageFade = Mathf.Clamp01(pageTime / 0.40f) * Mathf.Clamp01((PageDuration - pageTime) / 0.35f);
            float alpha = introAlpha * (t < 0.6f ? 1f : Mathf.Lerp(0.18f, 1f, pageFade));

            Color savedColor = GUI.color;
            Matrix4x4 savedMatrix = GUI.matrix;
            try
            {
                // Full-screen cosmic dark starfield background.
                GUI.color = new Color(1f, 1f, 1f, introAlpha);
                GUI.DrawTexture(new Rect(0f, 0f, ArtW, ArtH), _bgTex);

                if (page == 0)
                {
                    DrawIntroPage(savedMatrix, t, alpha);
                }
                else if (page == 1)
                {
                    DrawRadarPage(savedMatrix, alpha);
                }
                else
                {
                    DrawFirepowerPage(savedMatrix, alpha);
                }

                // Subtle rotating page indicator dots & R/N replay hint.
                if (!controlsVisible) DrawFooter(savedMatrix, page, introAlpha);
            }
            finally
            {
                GUI.matrix = savedMatrix;
                GUI.color = savedColor;
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            DestroyObj(ref _bgTex);
            DestroyObj(ref _crownTex);
            DestroyObj(ref _glowTex);
            DestroyObj(ref _whiteTex);
            if (_bubbleTex != null)
            {
                for (int i = 0; i < _bubbleTex.Length; i++) DestroyObj(ref _bubbleTex[i]);
                _bubbleTex = null;
            }
            DestroyObj(ref _glMat);
            if (_ownsFont && _font != null)
            {
                DestroyObj(ref _font);
            }
            _font = null;
            _ownsFont = false;
        }

        // =====================================================================
        // Page 0: Winner Crown in Glossy Faction Bubble (ref 1359.jpg)
        // =====================================================================

        private void DrawIntroPage(Matrix4x4 baseM, float elapsed, float alpha)
        {
            int w = _winnerIdx;
            Color main = TeamMain[w];
            Color light = TeamLight[w];

            float cx = ArtW * 0.5f;
            float cy = 204f + Mathf.Sin(elapsed * 1.45f) * 3.0f;
            float pulse = 0.88f + 0.12f * Mathf.Sin(elapsed * 2.3f);

            // Ambient faction radial aura.
            GUI.color = new Color(main.r, main.g, main.b, 0.34f * alpha * pulse);
            GUI.DrawTexture(new Rect(cx - 165f, cy - 165f, 330f, 330f), _glowTex);
            GUI.color = new Color(light.r, light.g, light.b, 0.18f * alpha * pulse);
            GUI.DrawTexture(new Rect(cx - 108f, cy - 108f, 216f, 216f), _glowTex);

            // Glossy faction bubble housing faceted brilliant gold crown.
            float bubbleR = 76f;
            GUI.color = new Color(1f, 1f, 1f, alpha);
            GUI.DrawTexture(new Rect(cx - bubbleR, cy - bubbleR, bubbleR * 2f, bubbleR * 2f), _bubbleTex[w]);

            float crownSize = 86f;
            GUI.color = new Color(1f, 0.96f, 0.84f, alpha);
            GUI.DrawTexture(new Rect(cx - crownSize * 0.5f, cy - crownSize * 0.50f, crownSize, crownSize), _crownTex);

            // Subtle title and live match headline below bubble.
            DrawText(baseM, cx, 304f, 460f, 34f, TeamNames[w] + "胜出", 26f, new Color(light.r, light.g, light.b, alpha), _styleCenter, true);
            DrawText(baseM, cx, 334f, 560f, 20f, _strIntroSub, 10.5f, WithAlpha(TextMuted, alpha), _styleCenter, false);

            // Crisp horizontal team standings strip sorted by finish order / share.
            float stripY = 382f;
            float cardW = 176f;
            float gap = 12f;
            float startX = cx - (cardW * 4f + gap * 3f) * 0.5f;

            for (int k = 0; k < 4; k++)
            {
                int t = _rankOrder[k];
                float x = startX + k * (cardW + gap);
                Color tc = TeamMain[t];
                Color tl = TeamLight[t];

                // Soft gradient card backing.
                GUI.color = new Color(tc.r * 0.20f, tc.g * 0.20f, tc.b * 0.20f, (k == 0 ? 0.52f : 0.30f) * alpha);
                GUI.DrawTexture(new Rect(x, stripY, cardW, 38f), _whiteTex);
                GUI.color = new Color(tc.r, tc.g, tc.b, (k == 0 ? 0.85f : 0.42f) * alpha);
                GUI.DrawTexture(new Rect(x, stripY, cardW, 1.5f), _whiteTex);
                GUI.DrawTexture(new Rect(x, stripY, 2f, 38f), _whiteTex);

                GUI.color = new Color(1f, 1f, 1f, alpha);
                GUI.DrawTexture(new Rect(x + 9f, stripY + 9f, 20f, 20f), _bubbleTex[t]);

                DrawText(baseM, x + 34f, stripY + 12f, 70f, 16f, _strRankLine[k], 10f, WithAlpha(tl, alpha), _styleLeft, false);
                DrawText(baseM, x + cardW - 8f, stripY + 12f, 72f, 16f, _strTotal[t], 10f, WithAlpha(TextPrimary, alpha), _styleRight, false);
                DrawText(baseM, x + 34f, stripY + 27f, 68f, 14f, _strLandShare[t], 8.8f, WithAlpha(TextMuted, alpha), _styleLeft, false);
                DrawText(baseM, x + cardW - 8f, stripY + 27f, 66f, 14f, _strEndClock[t], 8.8f, WithAlpha(TextDim, alpha), _styleRight, false);
            }
        }

        // =====================================================================
        // Page 1: 六维表现 (Radar Chart from actual metrics, ref 1369.jpg)
        // =====================================================================

        private void DrawRadarPage(Matrix4x4 baseM, float alpha)
        {
            DrawText(baseM, ArtW * 0.5f, 30f, 400f, 28f, "六维表现", 21f, WithAlpha(TextPrimary, alpha), _styleCenter, false);
            DrawText(baseM, ArtW * 0.5f, 52f, 440f, 18f, "实际战况统计 · 淘汰或判胜时定格", 9.6f, WithAlpha(TextMuted, alpha), _styleCenter, false);

            const float RadarY = 232f;
            const float RadarR = 42f;

            for (int t = 0; t < 4; t++)
            {
                float cx = 114f + 208f * t;
                Color main = TeamMain[t];
                Color light = TeamLight[t];
                bool isWin = (t == _winnerIdx);

                // Faction orb + name header.
                GUI.color = new Color(1f, 1f, 1f, alpha);
                GUI.DrawTexture(new Rect(cx - (isWin ? 37f : 30f), 79f, 24f, 24f), _bubbleTex[t]);
                DrawText(baseM, cx + 12f, 91f, 62f, 22f, isWin ? TeamNames[t] + " 胜" : TeamNames[t], 12.2f, WithAlpha(light, alpha), _styleCenter, false);

                // Radar grid & filled polygon (drawn via GL in current GUI.matrix coordinates).
                DrawHexRadar(cx, RadarY, RadarR, t, alpha);

                // 6 real metric callouts arranged cleanly around hexagon with zero overlap.
                // 0: Top (领土占比), 1: Top-Right (总兑现), 2: Bottom-Right (额外弹珠),
                // 3: Bottom (护盾兑现), 4: Bottom-Left (进攻兑现), 5: Top-Left (生存时长)
                DrawMetricCallout(baseM, cx, 134f, RadarLabels[0], _strLandShare[t], isWin ? light : TextPrimary, alpha, 92f);
                DrawMetricCallout(baseM, cx + 73f, 184f, RadarLabels[1], _strTotal[t], light, alpha, 62f);
                DrawMetricCallout(baseM, cx + 73f, 274f, RadarLabels[2], _strBonus[t], TextPrimary, alpha, 62f);
                DrawMetricCallout(baseM, cx, 316f, RadarLabels[3], _strShieldSkill[t], TextPrimary, alpha, 92f);
                DrawMetricCallout(baseM, cx - 73f, 274f, RadarLabels[4], _strOffense[t], TextPrimary, alpha, 62f);
                DrawMetricCallout(baseM, cx - 73f, 184f, RadarLabels[5], _strEndClock[t], TextPrimary, alpha, 62f);

                // Horizontal divider, shield-break count, and freeze timestamp.
                GUI.color = WithAlpha(Hairline, alpha);
                GUI.DrawTexture(new Rect(cx - 78f, 344f, 156f, 1f), _whiteTex);

                DrawText(baseM, cx, 358f, 120f, 16f, "破盾损失 " + _strBreaks[t] + " 次", 8.8f, WithAlpha(TextMuted, alpha), _styleCenter, false);
                DrawText(baseM, cx, 378f, 110f, 16f, _strEndTitle[t], 9.2f, WithAlpha(TextDim, alpha), _styleCenter, false);
                DrawText(baseM, cx, 405f, 130f, 28f, _strEndClock[t], 21f, WithAlpha(isWin ? light : main, alpha), _styleCenter, false);
            }
        }

        private void DrawMetricCallout(Matrix4x4 baseM, float cx, float cy, string label, string val, Color valColor, float alpha, float width)
        {
            DrawText(baseM, cx, cy - 7f, width, 14f, label, 8.2f, WithAlpha(TextDim, alpha), _styleCenter, false);
            DrawText(baseM, cx, cy + 7f, width, 16f, val, 10.6f, WithAlpha(valColor, alpha), _styleCenter, false);
        }

        private void DrawHexRadar(float cx, float cy, float R, int team, float alpha)
        {
            Color main = TeamMain[team];
            Color light = TeamLight[team];

            if (_glMat != null)
            {
                _glMat.SetPass(0);
                // OnGUI already applies the viewport transform to these GL vertices.

                // Concentric hexagonal grid rings.
                GL.Begin(GL.LINES);
                for (int ring = 1; ring <= 3; ring++)
                {
                    float rr = R * (ring / 3f);
                    GL.Color(new Color(1f, 1f, 1f, (ring == 3 ? 0.16f : 0.08f) * alpha));
                    for (int k = 0; k < 6; k++)
                    {
                        Vector2 a = HexDirs[k];
                        Vector2 b = HexDirs[(k + 1) % 6];
                        GL.Vertex3(cx + a.x * rr, cy + a.y * rr, 0f);
                        GL.Vertex3(cx + b.x * rr, cy + b.y * rr, 0f);
                    }
                }
                // Radial spokes.
                GL.Color(new Color(1f, 1f, 1f, 0.08f * alpha));
                for (int k = 0; k < 6; k++)
                {
                    GL.Vertex3(cx, cy, 0f);
                    GL.Vertex3(cx + HexDirs[k].x * R, cy + HexDirs[k].y * R, 0f);
                }
                GL.End();

                // Filled team polygon.
                GL.Begin(GL.TRIANGLES);
                Color centerCol = new Color(main.r, main.g, main.b, 0.18f * alpha);
                Color edgeCol = new Color(main.r, main.g, main.b, 0.36f * alpha);
                for (int k = 0; k < 6; k++)
                {
                    int k2 = (k + 1) % 6;
                    float r1 = R * _radarNorm[team, k];
                    float r2 = R * _radarNorm[team, k2];
                    GL.Color(centerCol);
                    GL.Vertex3(cx, cy, 0f);
                    GL.Color(edgeCol);
                    GL.Vertex3(cx + HexDirs[k].x * r1, cy + HexDirs[k].y * r1, 0f);
                    GL.Vertex3(cx + HexDirs[k2].x * r2, cy + HexDirs[k2].y * r2, 0f);
                }
                GL.End();

                // Glowing team polygon border.
                GL.Begin(GL.LINES);
                GL.Color(new Color(light.r, light.g, light.b, 0.92f * alpha));
                for (int k = 0; k < 6; k++)
                {
                    int k2 = (k + 1) % 6;
                    float r1 = R * _radarNorm[team, k];
                    float r2 = R * _radarNorm[team, k2];
                    GL.Vertex3(cx + HexDirs[k].x * r1, cy + HexDirs[k].y * r1, 0f);
                    GL.Vertex3(cx + HexDirs[k2].x * r2, cy + HexDirs[k2].y * r2, 0f);
                }
                GL.End();
            }

            // Crisp bright vertex dots.
            for (int k = 0; k < 6; k++)
            {
                float rk = R * _radarNorm[team, k];
                float vx = cx + HexDirs[k].x * rk;
                float vy = cy + HexDirs[k].y * rk;
                GUI.color = new Color(main.r, main.g, main.b, 0.50f * alpha);
                GUI.DrawTexture(new Rect(vx - 5f, vy - 5f, 10f, 10f), _glowTex);
                GUI.color = new Color(light.r, light.g, light.b, 0.95f * alpha);
                GUI.DrawTexture(new Rect(vx - 1.6f, vy - 1.6f, 3.2f, 3.2f), _whiteTex);
            }
        }

        // =====================================================================
        // Page 2: 阵营火力战报 (Actual Skill Totals, ref 1374.jpg)
        // =====================================================================

        private void DrawFirepowerPage(Matrix4x4 baseM, float alpha)
        {
            DrawText(baseM, ArtW * 0.5f, 28f, 420f, 28f, "阵营火力战报", 21f, WithAlpha(TextPrimary, alpha), _styleCenter, false);
            DrawText(baseM, ArtW * 0.5f, 50f, 460f, 18f, "实际技能兑现统计 · 红 / 绿 / 蓝 / 黄", 9.6f, WithAlpha(TextMuted, alpha), _styleCenter, false);

            float[] colX = { 216f, 388f, 560f, 732f };
            const float ColW = 148f;
            const float HalfCol = ColW * 0.5f;

            // Left column labels.
            DrawText(baseM, 114f, 117f, 84f, 18f, "总兑现", 9.6f, WithAlpha(TextMuted, alpha), _styleRight, false);
            DrawText(baseM, 114f, 140f, 84f, 16f, "全场占比", 8.8f, WithAlpha(TextDim, alpha), _styleRight, false);

            for (int s = 0; s < 5; s++)
            {
                float y = 180f + s * 33f;
                DrawText(baseM, 114f, y, 84f, 18f, SkillNames[s], 9.8f, WithAlpha(TextMuted, alpha), _styleRight, false);
            }

            DrawText(baseM, 114f, 368f, 84f, 16f, "破盾次数", 9.2f, WithAlpha(TextMuted, alpha), _styleRight, false);
            DrawText(baseM, 114f, 391f, 84f, 16f, "额外弹珠", 9.2f, WithAlpha(TextMuted, alpha), _styleRight, false);
            DrawText(baseM, 114f, 414f, 84f, 16f, "领土占比", 9.2f, WithAlpha(TextMuted, alpha), _styleRight, false);

            // Horizontal dividers spanning all columns.
            GUI.color = WithAlpha(Hairline, alpha);
            GUI.DrawTexture(new Rect(42f, 158f, 766f, 1f), _whiteTex);
            GUI.DrawTexture(new Rect(42f, 349f, 766f, 1f), _whiteTex);

            for (int t = 0; t < 4; t++)
            {
                float cx = colX[t];
                float left = cx - HalfCol;
                float right = cx + HalfCol;
                Color main = TeamMain[t];
                Color light = TeamLight[t];
                bool isWin = (t == _winnerIdx);

                // Faction orb + name + total.
                GUI.color = new Color(1f, 1f, 1f, alpha);
                GUI.DrawTexture(new Rect(cx - (isWin ? 35f : 28f), 76f, 22f, 22f), _bubbleTex[t]);
                DrawText(baseM, cx + 11f, 87f, 58f, 20f, isWin ? TeamNames[t] + " 胜" : TeamNames[t], 11.4f, WithAlpha(light, alpha), _styleCenter, false);

                DrawText(baseM, cx, 118f, ColW, 28f, _strTotal[t], 22f, WithAlpha(light, alpha), _styleCenter, false);
                DrawText(baseM, cx, 140f, ColW, 16f, _strGlobalShare[t], 9.4f, WithAlpha(TextPrimary, alpha), _styleCenter, false);

                // 5 real skill rows (Storm, Gun, Shield, Orb, Snipe).
                int bestSkill = _teamTopSkill[t];
                for (int s = 0; s < 5; s++)
                {
                    float y = 180f + s * 33f;
                    bool isBest = (s == bestSkill && _teamTotal[t] > 0.0);
                    Color vc = isBest ? light : TextPrimary;
                    Color pc = isBest ? light : TextMuted;

                    DrawText(baseM, left, y - 3f, 84f, 16f, _strSkillVal[t, s], 9.8f, WithAlpha(vc, alpha), _styleLeft, false);
                    DrawText(baseM, right, y - 3f, 56f, 16f, _strSkillPct[t, s], 9.2f, WithAlpha(pc, alpha), _styleRight, false);

                    // Crisp thin horizontal percentage bar underneath.
                    float barY = y + 8f;
                    GUI.color = WithAlpha(TrackColor, alpha);
                    GUI.DrawTexture(new Rect(left, barY, ColW, 2.5f), _whiteTex);
                    float fw = ColW * Mathf.Clamp01(_skillFrac[t, s]);
                    if (fw > 0.5f)
                    {
                        GUI.color = new Color(isBest ? light.r : main.r, isBest ? light.g : main.g, isBest ? light.b : main.b, (isBest ? 0.95f : 0.72f) * alpha);
                        GUI.DrawTexture(new Rect(left, barY, fw, 2.5f), _whiteTex);
                    }
                }

                // Bottom real stat counts (breaks = own shield losses, bonus = extra marbles, share = territory).
                DrawText(baseM, cx, 368f, ColW, 16f, _strBreaks[t], 9.8f, WithAlpha(TextPrimary, alpha), _styleCenter, false);
                DrawText(baseM, cx, 391f, ColW, 16f, _strBonus[t], 9.8f, WithAlpha(TextPrimary, alpha), _styleCenter, false);
                DrawText(baseM, cx, 414f, ColW, 16f, _strLandShare[t], 9.8f, WithAlpha(light, alpha), _styleCenter, false);
            }
        }

        private void DrawFooter(Matrix4x4 baseM, int page, float alpha)
        {
            // Minimal 3-dot page indicator.
            float cx = ArtW * 0.5f;
            for (int p = 0; p < 3; p++)
            {
                bool active = (p == page);
                float dx = cx + (p - 1) * 14f;
                float w = active ? 10f : 4f;
                GUI.color = active ? new Color(1f, 1f, 1f, 0.78f * alpha) : new Color(1f, 1f, 1f, 0.24f * alpha);
                GUI.DrawTexture(new Rect(dx - w * 0.5f, 439f, w, 3f), _whiteTex);
            }

            DrawText(baseM, cx, 456f, 360f, 18f, "按 R 重开本局  ·  按 N 开启新局", 9.6f, WithAlpha(TextDim, alpha), _styleCenter, false);
        }

        // =====================================================================
        // Real Metric Snapshot & Zero-Alloc Formatting
        // =====================================================================

        private void EnsureSnapshot(Battle battle)
        {
            if (ReferenceEquals(_cachedBattle, battle) &&
                _cachedWinner == battle.winner &&
                Mathf.Approximately(_cachedTime, battle.time))
            {
                return;
            }

            _cachedBattle = battle;
            _cachedWinner = battle.winner;
            _cachedTime = battle.time;

            _endTime = battle.winner >= 0 && battle.winnerAt > 0f ? battle.winnerAt : battle.time;
            if (_endTime < 0f) _endTime = 0f;

            _grandTotal = 0.0;
            double maxTotal = 1.0;
            double maxLand = 0.01;
            double maxBonus = 1.0;
            double maxShieldSkill = 1.0;
            double maxOffense = 1.0;
            double maxSurvive = Math.Max(1.0, _endTime);

            for (int t = 0; t < 4; t++)
            {
                BaseState b = battle.bases[t];
                double sum = 0.0;
                int topSkill = 0;
                double topVal = -1.0;
                if (b != null && b.totals != null)
                {
                    int n = b.totals.Length < 5 ? b.totals.Length : 5;
                    for (int s = 0; s < n; s++)
                    {
                        double v = b.totals[s];
                        if (double.IsNaN(v) || double.IsInfinity(v) || v < 0.0) v = 0.0;
                        sum += v;
                        if (v > topVal) { topVal = v; topSkill = s; }
                    }
                }
                _teamTotal[t] = sum;
                _teamTopSkill[t] = topSkill;
                _grandTotal += sum;

                double shSkill = (b != null && b.totals != null && b.totals.Length > 2) ? SafePos(b.totals[2]) : 0.0;
                double off = Math.Max(0.0, sum - shSkill);
                double surv = (b != null && !b.alive && b.deathTime > 0f) ? b.deathTime : _endTime;
                double land = b != null ? Mathf.Clamp01(b.share) : 0f;
                double bon = b != null ? Math.Max(0, b.bonus) : 0;

                _teamOffense[t] = off;
                _teamSurvive[t] = surv;

                if (sum > maxTotal) maxTotal = sum;
                if (land > maxLand) maxLand = land;
                if (bon > maxBonus) maxBonus = bon;
                if (shSkill > maxShieldSkill) maxShieldSkill = shSkill;
                if (off > maxOffense) maxOffense = off;
                if (surv > maxSurvive) maxSurvive = surv;
            }

            // Winner resolution: trust battle.winner, fallback to highest live share / total.
            if (battle.winner >= 0 && battle.winner < 4)
            {
                _winnerIdx = battle.winner;
            }
            else
            {
                int best = 0;
                float bestScore = -1f;
                for (int t = 0; t < 4; t++)
                {
                    BaseState b = battle.bases[t];
                    float sc = (b != null && b.alive ? 10f : 0f) + (b != null ? b.share : 0f);
                    if (sc > bestScore) { bestScore = sc; best = t; }
                }
                _winnerIdx = best;
            }

            // Sort rank order: winner first, then alive/latest deathTime, then land share.
            for (int i = 0; i < 4; i++) _rankOrder[i] = i;
            for (int i = 0; i < 3; i++)
            {
                for (int j = i + 1; j < 4; j++)
                {
                    if (RankKey(battle, _rankOrder[j]) > RankKey(battle, _rankOrder[i]))
                    {
                        int tmp = _rankOrder[i];
                        _rankOrder[i] = _rankOrder[j];
                        _rankOrder[j] = tmp;
                    }
                }
            }

            for (int t = 0; t < 4; t++)
            {
                BaseState b = battle.bases[t];
                double sum = _teamTotal[t];
                double gPct = _grandTotal > 0.0 ? (sum / _grandTotal) * 100.0 : 0.0;
                double land = b != null ? Mathf.Clamp01(b.share) : 0f;
                int bon = b != null ? Math.Max(0, b.bonus) : 0;
                int brk = b != null ? Math.Max(0, b.breaks) : 0;
                double shSkill = (b != null && b.totals != null && b.totals.Length > 2) ? SafePos(b.totals[2]) : 0.0;

                _strTotal[t] = FormatCompact(sum);
                _strGlobalShare[t] = gPct.ToString("0.00") + "%";
                _strLandShare[t] = (land * 100.0).ToString("0.00") + "%";
                _strBonus[t] = bon.ToString();
                _strBreaks[t] = brk.ToString();
                _strShieldSkill[t] = FormatCompact(shSkill);
                _strOffense[t] = FormatCompact(_teamOffense[t]);
                _strEndClock[t] = FormatClock((float)_teamSurvive[t]);
                _strEndTitle[t] = (t == _winnerIdx) ? "判胜时刻" : ((b != null && !b.alive) ? "淘汰时刻" : "终局时刻");

                for (int s = 0; s < 5; s++)
                {
                    double sv = (b != null && b.totals != null && s < b.totals.Length) ? SafePos(b.totals[s]) : 0.0;
                    double frac = sum > 0.0 ? sv / sum : 0.0;
                    _skillFrac[t, s] = (float)frac;
                    _strSkillVal[t, s] = FormatCompact(sv);
                    _strSkillPct[t, s] = (frac * 100.0).ToString("0.0") + "%";
                }

                // Normalized radar polygon radii (0.14 minimum so polygon stays legible even at 0).
                _radarNorm[t, 0] = Mathf.Lerp(0.14f, 1.0f, (float)(land / maxLand));
                _radarNorm[t, 1] = Mathf.Lerp(0.14f, 1.0f, (float)(sum / maxTotal));
                _radarNorm[t, 2] = Mathf.Lerp(0.14f, 1.0f, (float)(bon / maxBonus));
                _radarNorm[t, 3] = Mathf.Lerp(0.14f, 1.0f, (float)(shSkill / maxShieldSkill));
                _radarNorm[t, 4] = Mathf.Lerp(0.14f, 1.0f, (float)(_teamOffense[t] / maxOffense));
                _radarNorm[t, 5] = Mathf.Lerp(0.14f, 1.0f, (float)(_teamSurvive[t] / maxSurvive));
            }

            for (int k = 0; k < 4; k++)
            {
                _strRankLine[k] = (k + 1) + ". " + TeamNames[_rankOrder[k]];
            }

            _strIntroSub = "终局时刻 " + FormatClock(_endTime) +
                           "  ·  领土占比 " + _strLandShare[_winnerIdx] +
                           "  ·  总兑现 " + _strTotal[_winnerIdx];
        }

        private double RankKey(Battle battle, int t)
        {
            if (t == _winnerIdx) return 1e9;
            BaseState b = battle.bases[t];
            if (b == null) return 0.0;
            if (b.alive) return 1e6 + b.share * 1000.0;
            return b.deathTime * 10.0 + b.share;
        }

        private static double SafePos(double v)
        {
            if (double.IsNaN(v) || double.IsInfinity(v) || v < 0.0) return 0.0;
            return v;
        }

        private static string FormatClock(float sec)
        {
            int total = Mathf.Max(0, Mathf.FloorToInt(sec));
            int m = total / 60;
            int s = total % 60;
            return m.ToString("00") + ":" + s.ToString("00");
        }

        private static string FormatCompact(double value)
        {
            if (value <= 0.0 || double.IsNaN(value) || double.IsInfinity(value)) return "0";
            if (value < 1000.0) return Math.Round(value).ToString("0");
            if (value < 1000000.0)
            {
                double k = value / 1000.0;
                return k < 10.0 ? k.ToString("0.00") + "K" : (k < 100.0 ? k.ToString("0.0") + "K" : Math.Round(k).ToString("0") + "K");
            }
            if (value < 1000000000.0)
            {
                double m = value / 1000000.0;
                return m < 10.0 ? m.ToString("0.00") + "M" : (m < 100.0 ? m.ToString("0.0") + "M" : Math.Round(m).ToString("0") + "M");
            }
            double b = value / 1000000000.0;
            return b < 10.0 ? b.ToString("0.000") + "B" : b.ToString("0.00") + "B";
        }

        // =====================================================================
        // Crisp 3x Scaled Text Rendering Helpers
        // =====================================================================

        private void EnsureStyles()
        {
            if (_styleCenter != null) return;
            Font f = _font != null ? _font : GUI.skin.font;

            _styleCenter = MakeStyle(f, TextAnchor.MiddleCenter);
            _styleLeft = MakeStyle(f, TextAnchor.MiddleLeft);
            _styleRight = MakeStyle(f, TextAnchor.MiddleRight);
        }

        private static GUIStyle MakeStyle(Font f, TextAnchor align)
        {
            var s = new GUIStyle(GUI.skin.label)
            {
                font = f,
                fontSize = 32,
                alignment = align,
                wordWrap = false,
                clipping = TextClipping.Overflow,
                padding = new RectOffset(0, 0, 0, 0),
                margin = new RectOffset(0, 0, 0, 0),
                richText = false
            };
            s.normal.textColor = Color.white;
            return s;
        }

        private static void DrawText(Matrix4x4 baseM, float x, float y, float w, float h, string text, float ptSize, Color col, GUIStyle style, bool shadow)
        {
            if (string.IsNullOrEmpty(text)) return;
            float s = ptSize / 32f;
            float lw = w / s;
            float lh = h / s;
            float ox = style.alignment == TextAnchor.MiddleLeft ? 0f : (style.alignment == TextAnchor.MiddleRight ? -lw : -lw * 0.5f);
            Rect r = new Rect(ox, -lh * 0.5f, lw, lh);

            GUI.matrix = baseM * Matrix4x4.TRS(new Vector3(x, y, 0f), Quaternion.identity, new Vector3(s, s, 1f));
            if (shadow)
            {
                GUI.color = new Color(0f, 0f, 0f, col.a * 0.65f);
                GUI.Label(new Rect(r.x + 1.5f, r.y + 2.2f, r.width, r.height), text, style);
            }
            GUI.color = col;
            GUI.Label(r, text, style);
            GUI.matrix = baseM;
        }

        private static Color WithAlpha(Color c, float a)
        {
            return new Color(c.r, c.g, c.b, c.a * a);
        }

        // =====================================================================
        // Procedural Assets (Starfield, Glossy Faction Bubble, Faceted Crown)
        // =====================================================================

        private static Vector2[] BuildHexDirs()
        {
            var dirs = new Vector2[6];
            for (int i = 0; i < 6; i++)
            {
                float a = -Mathf.PI * 0.5f + i * (Mathf.PI / 3f);
                dirs[i] = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
            }
            return dirs;
        }

        private static Texture2D BuildStarBgTex(int w, int h)
        {
            var px = new Color32[w * h];
            float cx = w * 0.5f;
            float cy = h * 0.45f;
            float invDiag = 1f / Mathf.Sqrt(cx * cx + cy * cy);

            for (int y = 0; y < h; y++)
            {
                int row = (h - 1 - y) * w;
                float dy = y - cy;
                for (int x = 0; x < w; x++)
                {
                    float dx = x - cx;
                    float d = Mathf.Sqrt(dx * dx + dy * dy) * invDiag;
                    float vig = Mathf.Clamp01(1f - d * 0.72f);
                    float r = 6f + vig * 10f;
                    float g = 9f + vig * 13f;
                    float b = 15f + vig * 18f;
                    px[row + x] = new Color32(ClampByte(r), ClampByte(g), ClampByte(b), 255);
                }
            }

            // Scatter crisp procedural stars with varied brightness & soft micro-halos.
            uint rng = 0x9E3779B9u;
            for (int i = 0; i < 240; i++)
            {
                float sx = Next01(ref rng) * (w - 4) + 2f;
                float sy = Next01(ref rng) * (h - 4) + 2f;
                float bright = Mathf.Pow(Next01(ref rng), 2.8f);
                float sr = Mathf.Lerp(0.45f, 1.45f, bright);
                float tint = Next01(ref rng);
                float cr = Mathf.Lerp(210f, 255f, tint);
                float cg = Mathf.Lerp(224f, 250f, tint * 0.7f);
                float cb = Mathf.Lerp(255f, 232f, tint);
                float str = Mathf.Lerp(0.28f, 0.95f, bright);

                int x0 = Mathf.Max(0, Mathf.FloorToInt(sx - 3f));
                int x1 = Mathf.Min(w - 1, Mathf.CeilToInt(sx + 3f));
                int y0 = Mathf.Max(0, Mathf.FloorToInt(sy - 3f));
                int y1 = Mathf.Min(h - 1, Mathf.CeilToInt(sy + 3f));
                for (int py = y0; py <= y1; py++)
                {
                    int row = (h - 1 - py) * w;
                    for (int pxX = x0; pxX <= x1; pxX++)
                    {
                        float ddx = pxX - sx;
                        float ddy = py - sy;
                        float dd = Mathf.Sqrt(ddx * ddx + ddy * ddy);
                        float core = Mathf.Exp(-(dd * dd) / (sr * sr * 0.65f));
                        float halo = Mathf.Exp(-(dd * dd) / (sr * sr * 3.8f)) * 0.28f;
                        float k = Mathf.Clamp01((core + halo) * str);
                        if (k < 0.01f) continue;
                        int idx = row + pxX;
                        px[idx] = new Color32(
                            ClampByte(px[idx].r + cr * k),
                            ClampByte(px[idx].g + cg * k),
                            ClampByte(px[idx].b + cb * k),
                            255);
                    }
                }
            }

            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                name = "Results_Bg",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return tex;
        }

        private static Texture2D BuildBubbleTex(int size, int team)
        {
            var px = new Color32[size * size];
            Color main = TeamMain[team];
            Color light = TeamLight[team];
            const float SphereR = 0.80f;

            for (int py = 0; py < size; py++)
            {
                int row = (size - 1 - py) * size;
                float y = ((py + 0.5f) / size) * 2f - 1f;
                for (int pxX = 0; pxX < size; pxX++)
                {
                    float x = ((pxX + 0.5f) / size) * 2f - 1f;
                    float d = Mathf.Sqrt(x * x + y * y);

                    float r = 0f, g = 0f, b = 0f, a = 0f;

                    // Soft outer colored aura glow.
                    if (d > SphereR * 0.82f && d < 1.0f)
                    {
                        float h = 1f - (d - SphereR * 0.82f) / (1.0f - SphereR * 0.82f);
                        a = h * h * 0.42f;
                        r = main.r * 255f;
                        g = main.g * 255f;
                        b = main.b * 255f;
                    }

                    if (d <= SphereR + 0.025f)
                    {
                        float nr = Mathf.Clamp01(d / SphereR);
                        float nx = x / SphereR;
                        float ny = y / SphereR;
                        float ma = Mathf.Clamp01((SphereR + 0.02f - d) * 45f);

                        // Translucent deep glossy glass interior with strong refractive Fresnel rim.
                        float fres = Mathf.Pow(nr, 2.5f);
                        float baseAlpha = Mathf.Clamp01(0.28f + fres * 0.72f);
                        float mr = Mathf.Lerp(main.r * 0.14f, main.r, 0.25f + fres * 0.85f);
                        float mg = Mathf.Lerp(main.g * 0.14f, main.g, 0.25f + fres * 0.85f);
                        float mb = Mathf.Lerp(main.b * 0.14f, main.b, 0.25f + fres * 0.85f);

                        // Sharp glass caustic rim highlight.
                        float rimArc = Mathf.Exp(-((nr - 0.94f) * (nr - 0.94f)) / 0.005f);
                        float rimBias = 0.45f + 0.55f * Mathf.Clamp01((-nx - ny) * 0.6f + 0.45f);
                        float lowerBounce = Mathf.Exp(-((nr - 0.86f) * (nr - 0.86f)) / 0.015f) * Mathf.Clamp01(ny * 0.9f) * 0.70f;
                        mr = Mathf.Lerp(mr, light.r, Mathf.Clamp01(rimArc * rimBias * 0.92f + lowerBounce));
                        mg = Mathf.Lerp(mg, light.g, Mathf.Clamp01(rimArc * rimBias * 0.92f + lowerBounce));
                        mb = Mathf.Lerp(mb, light.b, Mathf.Clamp01(rimArc * rimBias * 0.92f + lowerBounce));

                        // Crisp angled top-left glass specular oval + pinprick highlight.
                        float sx = nx + 0.36f;
                        float sy = ny + 0.40f;
                        float rx = sx * 0.766f - sy * 0.642f;
                        float ry = sx * 0.642f + sy * 0.766f;
                        float specD = Mathf.Sqrt((rx / 0.24f) * (rx / 0.24f) + (ry / 0.12f) * (ry / 0.12f));
                        float spec = Mathf.Clamp01((1f - specD) * 4.5f);
                        float dot = Mathf.Clamp01((1f - Mathf.Sqrt(((nx + 0.16f) / 0.08f) * ((nx + 0.16f) / 0.08f) + ((ny + 0.60f) / 0.07f) * ((ny + 0.60f) / 0.07f))) * 4.0f) * 0.8f;
                        float sp = Mathf.Max(spec, dot);
                        mr = Mathf.Lerp(mr, 1f, sp);
                        mg = Mathf.Lerp(mg, 1f, sp);
                        mb = Mathf.Lerp(mb, 1f, sp);
                        baseAlpha = Mathf.Max(baseAlpha, sp * 0.95f);

                        float srcA = ma * baseAlpha;
                        float inv = 1f - srcA;
                        float outA = srcA + a * inv;
                        r = (Mathf.Clamp01(mr) * 255f * srcA + r * a * inv) / Mathf.Max(0.001f, outA);
                        g = (Mathf.Clamp01(mg) * 255f * srcA + g * a * inv) / Mathf.Max(0.001f, outA);
                        b = (Mathf.Clamp01(mb) * 255f * srcA + b * a * inv) / Mathf.Max(0.001f, outA);
                        a = outA;
                    }

                    px[row + pxX] = new Color32(ClampByte(r), ClampByte(g), ClampByte(b), ClampByte(a * 255f));
                }
            }

            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "Results_Bubble_" + team,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return tex;
        }

        private static Texture2D BuildCrownTex(int size)
        {
            // Faceted brilliant gold crown with center diamond cutout matching ref 1359.jpg.
            var px = new Color32[size * size];
            Vector2 pL = new Vector2(-0.62f, -0.18f);
            Vector2 pLV = new Vector2(-0.30f, 0.02f);
            Vector2 pC = new Vector2(0.00f, -0.56f);
            Vector2 pRV = new Vector2(0.30f, 0.02f);
            Vector2 pR = new Vector2(0.62f, -0.18f);
            Vector2 bR = new Vector2(0.47f, 0.34f);
            Vector2 bL = new Vector2(-0.47f, 0.34f);

            for (int py = 0; py < size; py++)
            {
                int row = (size - 1 - py) * size;
                float y = ((py + 0.5f) / size) * 2f - 1f;
                for (int pxX = 0; pxX < size; pxX++)
                {
                    float x = ((pxX + 0.5f) / size) * 2f - 1f;
                    Vector2 p = new Vector2(x, y);

                    // Main crown silhouette union of 3 sharp triangular peaks + trapezoidal body.
                    bool inBody =
                        PointInTri(p, bL, pL, pLV) ||
                        PointInTri(p, bL, pLV, pC) ||
                        PointInTri(p, bL, pC, bR) ||
                        PointInTri(p, bR, pC, pRV) ||
                        PointInTri(p, bR, pRV, pR);

                    // Base pedestal band.
                    bool inBand = y >= 0.35f && y <= 0.49f && Mathf.Abs(x) <= 0.46f - (y - 0.35f) * 0.14f;

                    // Center diamond jewel cutout.
                    float diamond = Mathf.Abs(x) / 0.115f + Mathf.Abs(y - 0.02f) / 0.165f;
                    bool inHole = diamond < 0.96f;

                    if ((!inBody || inHole) && !inBand)
                    {
                        // Soft warm gold inner ambient glow halo around crown.
                        float gd = Mathf.Sqrt(x * x + (y + 0.02f) * (y + 0.02f));
                        float ha = gd < 0.85f ? Mathf.Pow(1f - gd / 0.85f, 2.2f) * 0.25f : 0f;
                        px[row + pxX] = new Color32(255, 210, 96, ClampByte(ha * 255f));
                        continue;
                    }

                    // Rich multi-faceted metallic gold lighting.
                    float lum;
                    if (inBand)
                    {
                        float bt = (y - 0.35f) / 0.14f;
                        lum = 0.72f + Mathf.Sin(bt * Mathf.PI) * 0.28f - x * 0.22f;
                        if (Mathf.Abs(y - 0.42f) < 0.015f) lum *= 0.65f;
                    }
                    else
                    {
                        // Crisp left/right metallic facet split along x=0 & side peak ridges.
                        float ridge = x < 0f ? 0.94f : 0.64f;
                        if (PointInTri(p, bL, pL, pLV)) ridge = 0.78f;
                        else if (PointInTri(p, bR, pRV, pR)) ridge = 0.50f;
                        float grad = 0.86f - (y + 0.56f) * 0.25f;
                        lum = ridge * grad + Mathf.Exp(-((x + 0.08f) * (x + 0.08f) + (y + 0.32f) * (y + 0.32f)) / 0.08f) * 0.28f;
                        if (diamond < 1.18f && diamond >= 0.96f) lum += 0.25f;
                    }

                    float r = Mathf.Clamp01(lum * 1.12f) * 255f;
                    float g = Mathf.Clamp01(lum * 0.88f) * 255f;
                    float b = Mathf.Clamp01(lum * 0.38f + (lum > 0.95f ? (lum - 0.95f) * 1.8f : 0f)) * 255f;
                    px[row + pxX] = new Color32(ClampByte(r), ClampByte(g), ClampByte(b), 255);
                }
            }

            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "Results_Crown",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return tex;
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
                    float a = d < 1f ? Mathf.Pow(1f - d, 2.2f) : 0f;
                    px[row + pxX] = new Color32(255, 255, 255, ClampByte(a * 255f));
                }
            }
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            tex.SetPixels32(px); tex.Apply(false, true);
            return tex;
        }

        private static bool PointInTri(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            float d1 = (p.x - b.x) * (a.y - b.y) - (a.x - b.x) * (p.y - b.y);
            float d2 = (p.x - c.x) * (b.y - c.y) - (b.x - c.x) * (p.y - c.y);
            float d3 = (p.x - a.x) * (c.y - a.y) - (c.x - a.x) * (p.y - a.y);
            bool hasNeg = (d1 < 0f) || (d2 < 0f) || (d3 < 0f);
            bool hasPos = (d1 > 0f) || (d2 > 0f) || (d3 > 0f);
            return !(hasNeg && hasPos);
        }

        private static float Next01(ref uint s)
        {
            s = s * 1664525u + 1013904223u;
            return (s & 0x00FFFFFFu) / 16777216f;
        }

        private static byte ClampByte(float v)
        {
            if (v <= 0f) return 0;
            if (v >= 255f) return 255;
            return (byte)(v + 0.5f);
        }

        private static void DestroyObj<T>(ref T obj) where T : UnityEngine.Object
        {
            if (obj == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(obj);
            else UnityEngine.Object.DestroyImmediate(obj);
            obj = null;
        }
    }
}
