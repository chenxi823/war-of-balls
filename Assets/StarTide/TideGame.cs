using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Tide
{
    internal static class TideGui
    {
        // Rotate in the 852 x 480 canvas before applying viewport scale and letterboxing.
        internal static Matrix4x4 Rotated(Matrix4x4 viewport, float degrees, Vector2 center)
        {
            Vector3 p = center;
            Quaternion rotation = Quaternion.Euler(0f, 0f, degrees);
            return viewport * Matrix4x4.TRS(p - rotation * p, rotation, Vector3.one);
        }
    }

    public sealed partial class TideGame : MonoBehaviour
    {
        private const float RefW = 852f;
        private const float RefH = 480f;

        private const float BattleDt = 1f / 60f;
        private const float TableDt = 1f / 120f;
        private const float MinFluidWallDt = (1f / 60f) - 0.002f;
        private const float MaxFluidDt = 0.067f;
        private const float SeekFluidTailSeconds = 20f;

        private const float ConquerStartSeconds = 6f;
        private const float ResultsDelaySeconds = 13f;
        private const float ControlsShowSeconds = 3f;

        private const int TeamCount = 4;
        private const float FountainRotateSpeed = 1.4f;
        private const float SpearDuration = 5f;

        private const float StripW = 672f;
        private const float StripH = 30f;
        private const float StripBottomMargin = 8f;

        private const int BtnPause = 0;
        private const int BtnSpeedDown = 1;
        private const int BtnSpeedCycle = 2;
        private const int BtnSpeedUp = 3;
        private const int BtnRestart = 4;
        private const int BtnNewSeed = 5;
        private const int BtnHide = 6;
        private const int BtnFullscreen = 7;
        private const int BtnMute = 8;
        private const int BtnMenu = 9;
        private const int BtnCount = 10;

        private static readonly float[] Speeds = { 0.5f, 1f, 2f, 4f };
        private static readonly Vector2 ArenaCenter = new Vector2(0.5f, 0.5f);

        private static TideGame _instance;

        private PinTable _table;
        private Battle _battle;
        private StarFluid _fluid;
        private ArenaView _arena;
        private PinView _pinView;
        private TideSound _sound;
        private Results _results;

        private int _seed;
        private float _speed = 1f;
        private int _speedIndex = 1;
        private bool _paused;
        private bool _muted;
        private bool _hudVisible = true;
        private bool _showingResults;
        private float _resultsElapsed;

        private float _simAcc;
        private float _fluidWallAcc;
        private float _pendingFluidSimDt;
        private int _battleTicksSinceFluid;
        private bool _fastForwarding;
        private bool _skipFluid;

        private float _controlsTimer;
        private Vector2 _lastMouseScreen;
        private bool _hasLastMouse;
        private int _hoverBtn = -1;

        private readonly Rect[] _btnRects = new Rect[BtnCount];
        private Rect _stripRect;
        private Rect _infoRect;

        private Font _font;
        private Texture2D _pixelTex;
        private Texture2D _stripBgTex;
        private Texture2D _stripBorderTex;
        private Texture2D _btnBgTex;
        private GUIStyle _stripBgStyle;
        private GUIStyle _stripBorderStyle;
        private GUIStyle _btnBgStyle;
        private GUIStyle _infoStyle;
        private GUIStyle _btnStyle;
        private readonly GUIContent _tmpContent = new GUIContent();

        private int _cachedSeconds = -1;
        private int _cachedSeed = int.MinValue;
        private string _infoText = "";
        private float _cachedSpeed = -1f;
        private string _speedText = "1x";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (_instance != null)
            {
                return;
            }

            GameObject go = new GameObject("TideGame");
            DontDestroyOnLoad(go);
            _instance = go.AddComponent<TideGame>();
        }

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Destroy(gameObject);
                return;
            }

            _instance = this;
            DontDestroyOnLoad(gameObject);

            Application.targetFrameRate = 60;
            QualitySettings.vSyncCount = 0;
            Application.runInBackground = true;

            ConfigureCamera();
            BuildUiResources();
            BuildLayout();

            int seed = GeneratePositiveSeed();
            float seekSeconds = 0f;
            float cliSpeed = -1f;
            ParseCommandLine(ref seed, ref cliSpeed, ref seekSeconds);
            _hudVisible = Array.IndexOf(Environment.GetCommandLineArgs(), "-hideHud") < 0;

            if (cliSpeed > 0f)
            {
                SetSpeedValue(cliSpeed);
            }

            _sound = new TideSound();
            SetupFrontEnd();
            var args = Environment.GetCommandLineArgs();
            bool direct = Array.Exists(args, s => s.Equals("-seed", StringComparison.OrdinalIgnoreCase)
                || s.Equals("-seek", StringComparison.OrdinalIgnoreCase) || s.Equals("-speed", StringComparison.OrdinalIgnoreCase)
                || s == "-hideHud" || s == "-probe" || s == "-spectate");
            if (direct) StartSession(seed, seekSeconds);
            else OpenPage(Page.Title);
        }

        private void Update()
        {
            if (UpdateFrontEnd() || _battle == null) return;

            HandleHotkeys();
            if (_page != Page.Match) return;
            if (_showingResults)
            {
                UpdateReport();
                return;
            }
            HandlePointer();
            if (_page != Page.Match) return;
            UpdateAim(_pointer, Input.GetMouseButtonDown(0), Input.GetMouseButtonDown(1));

            float rawDt = Time.unscaledDeltaTime;
            if (rawDt < 0f || float.IsNaN(rawDt) || float.IsInfinity(rawDt))
            {
                rawDt = 0f;
            }
            else if (rawDt > 0.1f)
            {
                rawDt = 0.1f;
            }

            if (_controlsTimer > 0f)
            {
                _controlsTimer -= rawDt;
                if (_controlsTimer < 0f)
                {
                    _controlsTimer = 0f;
                }
            }

            _simAcc += rawDt * _speed;
            _fluidWallAcc += rawDt;

            int maxSteps = Mathf.Max(8, Mathf.CeilToInt(_speed * 6f));
            int steps = 0;
            bool enteredResults = false;

            while (_simAcc >= BattleDt && steps < maxSteps)
            {
                _simAcc -= BattleDt;
                steps++;

                _table.Step(TableDt);
                _table.Step(TableDt);
                _battle.Step(BattleDt);

                _battleTicksSinceFluid++;
                _pendingFluidSimDt += BattleDt;

                if (_battle.winner != -1 && (_battle.time - _battle.winnerAt) >= ResultsDelaySeconds)
                {
                    enteredResults = true;
                    break;
                }
            }

            if (enteredResults)
            {
                StepFluidNow(_pendingFluidSimDt);
                _showingResults = true;
                _resultsElapsed = 0f;
                _simAcc = 0f;
                return;
            }

            // 1x: 1 fluid step per 2 battle ticks (30 Hz); faster speeds cap at 60 Hz wall-clock.
            if (_battleTicksSinceFluid >= 2 && _fluidWallAcc >= MinFluidWallDt)
            {
                StepFluidNow(_pendingFluidSimDt);
            }
        }

        private void OnGUI()
        {
            Event ev = Event.current;
            if (ev == null || ev.type != EventType.Repaint)
            {
                return;
            }

            Matrix4x4 prevMatrix = GUI.matrix;
            Color prevColor = GUI.color;

            try
            {
                GUI.matrix = Matrix4x4.identity;
                ComputeViewport(out float scale, out float offX, out float offY);
                DrawBackdrop(offX, offY);
                GUI.matrix = Matrix4x4.TRS(new Vector3(offX, offY, 0f), Quaternion.identity, new Vector3(scale, scale, 1f));
                GUI.color = Color.white;
                if (_battle != null && _page != Page.Launch)
                {
                    if (!_showingResults || _resultsElapsed < .6f)
                    {
                        _arena.Draw(_battle, _fluid != null ? _fluid.Image : null);
                        _pinView.Draw(_table, _battle.time);
                    }
                    if (_showingResults)
                    {
                        _results.Draw(_battle, _resultsElapsed);
                        if (_page == Page.Match && _hudVisible) DrawReportActions();
                    }
                    else if (_page == Page.Match)
                    {
                        DrawAim();
                        if (_hudVisible && _controlsTimer > 0f) DrawControlsStrip();
                    }
                }
                DrawFrontEnd(scale, offX, offY);
                PlayCheck.draws++;
            }
            finally
            {
                GUI.matrix = prevMatrix;
                GUI.color = prevColor;
            }
        }

        private void OnDestroy()
        {
            DisposeSession();
            DisposeFrontEnd();

            if (_sound != null)
            {
                _sound.Dispose();
                _sound = null;
            }

            DestroyAsset(ref _font);
            DestroyAsset(ref _pixelTex);
            DestroyAsset(ref _stripBgTex);
            DestroyAsset(ref _stripBorderTex);
            DestroyAsset(ref _btnBgTex);

            if (_instance == this)
            {
                _instance = null;
            }
        }

        private void StartSession(int seed, float seekSeconds)
        {
            DetachBattle();
            OpenPage(Page.Match);
            _hoverBtn = -1;
            _hasLastMouse = false;
            _controlsTimer = 0;
            _focusTarget = -1;

            _seed = seed > 0 ? seed : GeneratePositiveSeed();
            Debug.Log($"Tide seed={_seed} speed={_speed} seek={seekSeconds}");
            _paused = false;
            _showingResults = false;
            _resultsElapsed = 0f;
            _simAcc = 0f;
            _fluidWallAcc = 0f;
            _pendingFluidSimDt = 0f;
            _battleTicksSinceFluid = 0;
            _fastForwarding = false;
            _skipFluid = false;
            _cachedSeconds = -1;
            _cachedSeed = int.MinValue;

            _table = new PinTable(_seed);
            _battle = new Battle(_seed) { commander = _player };
            // Keep the baked textures and GPU buffers, clear only the previous round's state.
            if (_fluid == null) _fluid = new StarFluid(1024);
            else _fluid.Reset();
            if (_arena == null) _arena = new ArenaView();
            else _arena.Reset();
            if (_pinView == null) _pinView = new PinView();
            else _pinView.Reset();
            if (_results == null) _results = new Results();
            else _results.Reset();

            if (_sound != null)
            {
                _sound.Muted = _muted;
            }

            _table.Redeem = OnTableRedeem;
            _table.Impact = OnTableImpact;
            _battle.Bonus = _table.Bonus;
            _battle.Killed = OnBattleKilled;
            _battle.Ink = OnBattleInk;

            if (seekSeconds > 0f)
            {
                FastForward(seekSeconds);
            }
        }

        private void DetachBattle()
        {
            if (_table != null)
            {
                _table.Redeem = null;
                _table.Impact = null;
                _table = null;
            }

            if (_battle != null)
            {
                _battle.Bonus = null;
                _battle.Killed = null;
                _battle.Ink = null;
                _battle = null;
            }
        }

        private void DisposeSession()
        {
            DetachBattle();
            if (_results != null)
            {
                _results.Dispose();
                _results = null;
            }

            if (_pinView != null)
            {
                _pinView.Dispose();
                _pinView = null;
            }

            if (_arena != null)
            {
                _arena.Dispose();
                _arena = null;
            }

            if (_fluid != null)
            {
                _fluid.Dispose();
                _fluid = null;
            }
        }

        private void FastForward(float seekSeconds)
        {
            int targetTicks = Mathf.Max(0, Mathf.RoundToInt(seekSeconds / BattleDt));
            int fluidTailTicks = Mathf.RoundToInt(SeekFluidTailSeconds / BattleDt);
            int fluidStartTick = Mathf.Max(0, targetTicks - fluidTailTicks);

            _fastForwarding = true;
            try
            {
                for (int tick = 0; tick < targetTicks; tick++)
                {
                    if (_battle.winner != -1 && (_battle.time - _battle.winnerAt) >= ResultsDelaySeconds)
                    {
                        _showingResults = true;
                        _resultsElapsed = (targetTicks - tick) * BattleDt;
                        break;
                    }

                    bool enableFluid = tick >= fluidStartTick;
                    _skipFluid = !enableFluid;

                    _table.Step(TableDt);
                    _table.Step(TableDt);
                    _battle.Step(BattleDt);

                    bool hitResults = _battle.winner != -1 && (_battle.time - _battle.winnerAt) >= ResultsDelaySeconds;
                    if (enableFluid)
                    {
                        _battleTicksSinceFluid++;
                        _pendingFluidSimDt += BattleDt;
                        if (_battleTicksSinceFluid >= 2 || tick == targetTicks - 1 || hitResults)
                        {
                            StepFluidNow(_pendingFluidSimDt);
                        }
                    }

                    if (hitResults)
                    {
                        if (!enableFluid && _fluid != null && _battle.winner != -1)
                        {
                            _fluid.Conquer(_battle.winner, 1f);
                            _fluid.Step(BattleDt * 2f, _battle.time);
                        }
                        _showingResults = true;
                        _resultsElapsed = (targetTicks - 1 - tick) * BattleDt;
                        break;
                    }
                }
            }
            finally
            {
                _fastForwarding = false;
                _skipFluid = false;
                _simAcc = 0f;
                _fluidWallAcc = 0f;
                _battleTicksSinceFluid = 0;
                _pendingFluidSimDt = 0f;
            }
        }

        private void OnTableRedeem(int team, Skill skill, double amount, Vector2 point, bool ghost)
        {
            _battle.Redeem(team, skill, amount, point, ghost);
            if (!_fastForwarding)
            {
                _pinView.Redeem(team, skill, amount, point, ghost);
                if (_sound != null)
                {
                    _sound.Cast(team, skill, amount, point, ghost);
                }
            }
        }

        private void OnTableImpact(int team, Vector2 point, int kind)
        {
            if (!_fastForwarding)
            {
                _pinView.Impact(team, point, kind);
                if (_sound != null)
                {
                    _sound.Impact(team, point, kind);
                }
            }
        }

        private void OnBattleKilled(int team)
        {
            Debug.Log($"Tide eliminated={team} at={_battle.time:F2}");
            _table.Kill(team);
            if (!_fastForwarding && _sound != null)
            {
                _sound.Kill(team);
            }
        }

        private void OnBattleInk(int team, Vector2 p, Vector2 velocity, float radius, float power)
        {
            if (!_skipFluid && _fluid != null)
            {
                _fluid.Add(team, p, velocity, radius, power);
            }
        }

        private void StepFluidNow(float fluidDt)
        {
            if (_fluid == null || _battle == null)
            {
                return;
            }

            float t = _battle.time;

            for (int team = 0; team < TeamCount; team++)
            {
                BaseState b = _battle.bases[team];
                if (!b.alive)
                {
                    continue;
                }

                // Rotating fountain around corner turret.
                float a = team * (Mathf.PI * 0.5f) + t * FountainRotateSpeed;
                Vector2 d = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                _fluid.Add(team, b.p + d * 0.04f, d * 0.18f, 0.07f, 0.5f);

                // Ongoing directed ink from turret barrel.
                _fluid.Add(team, b.p + b.dir * 0.055f, b.dir * 0.30f, 0.03f, 0.50f);

                // Opening spear lunging toward center during first 5 seconds.
                if (t < SpearDuration)
                {
                    Vector2 toCenter = ArenaCenter - b.p;
                    Vector2 spearPos = b.p + toCenter * (t / SpearDuration);
                    Vector2 spearDir = toCenter.sqrMagnitude > 1e-6f ? toCenter.normalized : b.dir;
                    _fluid.Add(team, spearPos, spearDir * 0.32f, 0.022f, 0.96f);
                }
            }

            for (int i = 0; i < _battle.shots.Count; i++)
            {
                Shot shot = _battle.shots[i];
                if (shot.skill == Skill.Orb)
                {
                    _fluid.Add(shot.team, shot.p, shot.dir * 0.2f, shot.radius * 1.12f, 0.95f);
                }
                else if (shot.skill == Skill.Snipe)
                {
                    _fluid.Add(shot.team, shot.p, shot.dir * 0.65f, 0.014f, 0.72f);
                }
            }

            for (int i = 0; i < _battle.waves.Count; i++)
            {
                Wave w = _battle.waves[i];
                if (w.life > 0f)
                {
                    _fluid.Ring(w.team, w.p, w.radius, 0.75f);
                }
            }

            if (_battle.winner != -1)
            {
                float postWin = t - _battle.winnerAt;
                if (postWin >= ConquerStartSeconds)
                {
                    float progress = Mathf.Clamp01((postWin - ConquerStartSeconds) / (ResultsDelaySeconds - ConquerStartSeconds));
                    if (progress > 0f)
                    {
                        _fluid.Conquer(_battle.winner, progress);
                    }
                }
            }

            _fluid.Step(Mathf.Clamp(fluidDt, 0f, MaxFluidDt), t);
            _battleTicksSinceFluid = 0;
            _pendingFluidSimDt = 0f;
            _fluidWallAcc = 0f;
        }

        private void HandleHotkeys()
        {
            if (Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.Escape))
            {
                TogglePause();
                return;
            }
            if (Input.GetKeyDown(KeyCode.Minus) || Input.GetKeyDown(KeyCode.KeypadMinus))
            {
                ChangeSpeed(-1);
            }
            if (Input.GetKeyDown(KeyCode.Equals) || Input.GetKeyDown(KeyCode.KeypadPlus) || Input.GetKeyDown(KeyCode.Plus))
            {
                ChangeSpeed(1);
            }
            if (Input.GetKeyDown(KeyCode.Alpha1) || Input.GetKeyDown(KeyCode.Keypad1))
            {
                SetSpeedIndex(0);
            }
            if (Input.GetKeyDown(KeyCode.Alpha2) || Input.GetKeyDown(KeyCode.Keypad2))
            {
                SetSpeedIndex(1);
            }
            if (Input.GetKeyDown(KeyCode.Alpha3) || Input.GetKeyDown(KeyCode.Keypad3))
            {
                SetSpeedIndex(2);
            }
            if (Input.GetKeyDown(KeyCode.Alpha4) || Input.GetKeyDown(KeyCode.Keypad4))
            {
                SetSpeedIndex(3);
            }
            if (Input.GetKeyDown(KeyCode.R))
            {
                StartSession(_seed, 0f);
            }
            if (Input.GetKeyDown(KeyCode.N))
            {
                StartSession(GeneratePositiveSeed(), 0f);
            }
            if (Input.GetKeyDown(KeyCode.H))
            {
                ToggleHud();
            }
        }

        private void HandlePointer()
        {
            Vector3 mp = Input.mousePosition;
            Vector2 screenPos = new Vector2(mp.x, Screen.height - mp.y);

            if (!_hasLastMouse)
            {
                _lastMouseScreen = screenPos;
                _hasLastMouse = true;
            }
            else if ((screenPos - _lastMouseScreen).sqrMagnitude > 1f)
            {
                _lastMouseScreen = screenPos;
                if (_hudVisible && (_player < 0 || _showingResults || screenPos.y > Screen.height * 0.85f))
                {
                    _controlsTimer = ControlsShowSeconds;
                }
            }

            _hoverBtn = -1;
            if (!_hudVisible || (_controlsTimer <= 0f && !_paused))
            {
                return;
            }

            ComputeViewport(out float scale, out float offX, out float offY);
            if (scale <= 1e-5f)
            {
                return;
            }

            Vector2 logical = new Vector2((screenPos.x - offX) / scale, (screenPos.y - offY) / scale);
            for (int i = 0; i < BtnCount; i++)
            {
                if (_btnRects[i].Contains(logical))
                {
                    _hoverBtn = i;
                    _controlsTimer = ControlsShowSeconds;
                    break;
                }
            }

            if (Input.GetMouseButtonDown(0) && _hoverBtn >= 0)
            {
                ActivateButton(_hoverBtn);
            }
        }

        private void ActivateButton(int idx)
        {
            if (idx != BtnHide && _hudVisible)
            {
                _controlsTimer = ControlsShowSeconds;
            }

            switch (idx)
            {
                case BtnPause:
                    TogglePause();
                    break;
                case BtnSpeedDown:
                    ChangeSpeed(-1);
                    break;
                case BtnSpeedCycle:
                    SetSpeedIndex((_speedIndex + 1) % Speeds.Length);
                    break;
                case BtnSpeedUp:
                    ChangeSpeed(1);
                    break;
                case BtnRestart:
                    StartSession(_seed, 0f);
                    break;
                case BtnNewSeed:
                    StartSession(GeneratePositiveSeed(), 0f);
                    break;
                case BtnHide:
                    ToggleHud();
                    break;
                case BtnFullscreen:
                    ToggleFullscreen();
                    break;
                case BtnMute:
                    ToggleMute();
                    break;
                case BtnMenu:
                    TogglePause();
                    break;
            }
        }

        private void TogglePause()
        {
            OpenPage(_paused ? Page.Match : Page.Pause);
            _controlsTimer = 0;
        }

        private void ChangeSpeed(int delta)
        {
            SetSpeedIndex(Mathf.Clamp(_speedIndex + delta, 0, Speeds.Length - 1));
        }

        private void SetSpeedIndex(int idx)
        {
            _controlsTimer = ControlsShowSeconds;
            _speedIndex = Mathf.Clamp(idx, 0, Speeds.Length - 1);
            _speed = Speeds[_speedIndex];
            UpdateSpeedText();
        }

        private void SetSpeedValue(float speed)
        {
            _speed = Mathf.Clamp(speed, 0.1f, 16f);
            int bestIdx = 1;
            float bestDiff = float.MaxValue;
            for (int i = 0; i < Speeds.Length; i++)
            {
                float diff = Mathf.Abs(Speeds[i] - _speed);
                if (diff < bestDiff)
                {
                    bestDiff = diff;
                    bestIdx = i;
                }
            }
            _speedIndex = bestIdx;
            UpdateSpeedText();
        }

        private void ToggleHud()
        {
            _hudVisible = !_hudVisible;
            _controlsTimer = _hudVisible ? ControlsShowSeconds : 0f;
            if (!_hudVisible)
            {
                _hoverBtn = -1;
            }
        }

        private void ToggleFullscreen()
        {
            SetDisplay(!Screen.fullScreen, true);
        }

        private void ToggleMute()
        {
            _controlsTimer = ControlsShowSeconds;
            _muted = !_muted;
            SaveOption("Muted", _muted ? 1 : 0);
            if (_sound != null)
            {
                _sound.Muted = _muted;
            }
        }

        private void DrawControlsStrip()
        {
            EnsureStyles();

            float alpha = _paused ? 1f : Mathf.Clamp01(_controlsTimer / 0.35f);

            // Dark translucent glass pill with crisp 9-sliced edge highlight.
            GUI.color = new Color(0.02f, 0.05f, 0.10f, 0.95f * alpha);
            _stripBgStyle.Draw(_stripRect, false, false, false, false);

            GUI.color = new Color(0.68f, 0.80f, 0.94f, 0.24f * alpha);
            _stripBorderStyle.Draw(_stripRect, false, false, false, false);

            // Time mm:ss and seed readout.
            int totalSec = Mathf.Max(0, Mathf.FloorToInt(_battle.winner < 0 ? _battle.time : _battle.winnerAt));
            if (totalSec != _cachedSeconds || _seed != _cachedSeed)
            {
                _cachedSeconds = totalSec;
                _cachedSeed = _seed;
                int min = totalSec / 60;
                int sec = totalSec % 60;
                _infoText = string.Concat(
                    min < 10 ? "0" : "",
                    min.ToString(CultureInfo.InvariantCulture),
                    ":",
                    sec < 10 ? "0" : "",
                    sec.ToString(CultureInfo.InvariantCulture),
                    "  种子 ",
                    _seed.ToString(CultureInfo.InvariantCulture));
            }

            _tmpContent.text = _infoText;
            GUI.color = new Color(0.90f, 0.94f, 0.99f, 0.92f * alpha);
            GUI.Label(_infoRect, _tmpContent, _infoStyle);

            // Hairline dividers framing speed cluster.
            GUI.color = new Color(0.70f, 0.82f, 0.95f, 0.16f * alpha);
            GUI.DrawTexture(new Rect(_infoRect.xMax + 3f, _stripRect.y + 6f, 1f, _stripRect.height - 12f), _pixelTex);
            GUI.DrawTexture(new Rect(_btnRects[BtnSpeedUp].xMax + 4f, _stripRect.y + 6f, 1f, _stripRect.height - 12f), _pixelTex);

            DrawButton(BtnPause, _paused ? "继续" : "暂停", alpha, _paused);
            DrawButton(BtnSpeedDown, "-", alpha, false);
            DrawButton(BtnSpeedCycle, _speedText, alpha, false);
            DrawButton(BtnSpeedUp, "+", alpha, false);
            DrawButton(BtnRestart, "重开", alpha, false);
            DrawButton(BtnNewSeed, "新局", alpha, false);
            DrawButton(BtnHide, "隐藏", alpha, false);
            DrawButton(BtnFullscreen, Screen.fullScreen ? "窗口" : "全屏", alpha, false);
            DrawButton(BtnMute, _muted ? "静音" : "声音", alpha, _muted);
            DrawButton(BtnMenu, "菜单", alpha, false);
        }

        private void DrawButton(int idx, string text, float alpha, bool highlighted)
        {
            Rect r = _btnRects[idx];
            bool hovered = _hoverBtn == idx;

            if (highlighted)
            {
                GUI.color = new Color(0.22f, 0.56f, 0.88f, (hovered ? 0.55f : 0.38f) * alpha);
            }
            else if (hovered)
            {
                GUI.color = Fade(Gold, .95f * alpha);
            }
            else
            {
                GUI.color = new Color(0.95f, 0.98f, 1.00f, 0.08f * alpha);
            }
            _btnBgStyle.Draw(r, false, false, false, false);

            _tmpContent.text = text;
            GUI.color = hovered && !highlighted ? Fade(Ink,alpha) : highlighted
                ? new Color(1f, 1f, 1f, 0.98f * alpha)
                : new Color(0.86f, 0.91f, 0.97f, 0.90f * alpha);
            GUI.Label(r, _tmpContent, _btnStyle);
        }

        private void UpdateSpeedText()
        {
            if (Mathf.Approximately(_speed, _cachedSpeed))
            {
                return;
            }
            _cachedSpeed = _speed;
            _speedText = _speed.ToString("0.##", CultureInfo.InvariantCulture) + "x";
        }

        private void BuildLayout()
        {
            float sx = (RefW - StripW) * 0.5f;
            float sy = RefH - StripH - StripBottomMargin;
            _stripRect = new Rect(sx, sy, StripW, StripH);

            float y = sy + 4f;
            float h = StripH - 8f;
            float x = sx + 8f;

            _infoRect = new Rect(x, y, 164f, h);
            x += 164f + 8f;

            _btnRects[BtnPause] = new Rect(x, y, 52f, h); x += 52f + 4f;
            _btnRects[BtnSpeedDown] = new Rect(x, y, 22f, h); x += 22f + 3f;
            _btnRects[BtnSpeedCycle] = new Rect(x, y, 42f, h); x += 42f + 3f;
            _btnRects[BtnSpeedUp] = new Rect(x, y, 22f, h); x += 22f + 9f;
            _btnRects[BtnRestart] = new Rect(x, y, 50f, h); x += 50f + 4f;
            _btnRects[BtnNewSeed] = new Rect(x, y, 50f, h); x += 50f + 4f;
            _btnRects[BtnHide] = new Rect(x, y, 50f, h); x += 50f + 4f;
            _btnRects[BtnFullscreen] = new Rect(x, y, 50f, h); x += 50f + 4f;
            _btnRects[BtnMute] = new Rect(x, y, 50f, h); x += 50f + 4f;
            _btnRects[BtnMenu] = new Rect(x, y, 50f, h);
        }

        private void BuildUiResources()
        {
            _font = Font.CreateDynamicFontFromOSFont(
                new[] { "Microsoft YaHei", "Microsoft YaHei UI", "SimHei", "DengXian", "Arial" },
                12);

            _pixelTex = MakeSolidTexture(Color.white);
            _stripBgTex = MakeRoundedRectTexture(24, 24, 8f, false);
            _stripBorderTex = MakeRoundedRectTexture(24, 24, 8f, true);
            _btnBgTex = MakeRoundedRectTexture(16, 16, 5f, false);
        }

        private void EnsureStyles()
        {
            if (_infoStyle != null && _btnStyle != null)
            {
                return;
            }

            Font font = _font != null ? _font : GUI.skin.font;

            _stripBgStyle = new GUIStyle
            {
                normal = { background = _stripBgTex },
                border = new RectOffset(9, 9, 9, 9)
            };

            _stripBorderStyle = new GUIStyle
            {
                normal = { background = _stripBorderTex },
                border = new RectOffset(9, 9, 9, 9)
            };

            _btnBgStyle = new GUIStyle
            {
                normal = { background = _btnBgTex },
                border = new RectOffset(6, 6, 6, 6)
            };

            _infoStyle = new GUIStyle(GUI.skin.label)
            {
                font = font,
                fontSize = 11,
                alignment = TextAnchor.MiddleCenter,
                wordWrap = false,
                clipping = TextClipping.Clip,
                padding = new RectOffset(0, 0, 0, 0),
                margin = new RectOffset(0, 0, 0, 0)
            };
            _infoStyle.normal.textColor = Color.white;

            _btnStyle = new GUIStyle(GUI.skin.label)
            {
                font = font,
                fontSize = 11,
                alignment = TextAnchor.MiddleCenter,
                wordWrap = false,
                clipping = TextClipping.Clip,
                padding = new RectOffset(0, 0, 0, 0),
                margin = new RectOffset(0, 0, 0, 0)
            };
            _btnStyle.normal.textColor = Color.white;
        }

        private static void ConfigureCamera()
        {
            Camera cam = Camera.main;
            if (cam != null)
            {
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = Color.black;
                cam.cullingMask = 0;
                cam.allowHDR = false;

                UniversalAdditionalCameraData camData = cam.GetComponent<UniversalAdditionalCameraData>();
                if (camData != null)
                {
                    camData.renderPostProcessing = false;
                }
            }

            RenderSettings.skybox = null;
        }

        private static void ComputeViewport(out float scale, out float offX, out float offY)
        {
            float sw = Screen.width;
            float sh = Screen.height;
            scale = Mathf.Min(sw / RefW, sh / RefH);
            offX = (sw - RefW * scale) * 0.5f;
            offY = (sh - RefH * scale) * 0.5f;
        }

        private static void ParseCommandLine(ref int seed, ref float speed, ref float seekSeconds)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                if (string.IsNullOrEmpty(arg))
                {
                    continue;
                }

                if (string.Equals(arg, "-seed", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    if (int.TryParse(args[++i], NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedSeed) && parsedSeed > 0)
                    {
                        seed = parsedSeed;
                    }
                }
                else if (string.Equals(arg, "-speed", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    if (float.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out float parsedSpeed) && parsedSpeed > 0f)
                    {
                        speed = parsedSpeed;
                    }
                }
                else if (string.Equals(arg, "-seek", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    if (float.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out float parsedSeek) && parsedSeek >= 0f)
                    {
                        seekSeconds = parsedSeek;
                    }
                }
            }
        }

        private static int GeneratePositiveSeed()
        {
            int entropy = Environment.TickCount ^ unchecked((int)DateTime.UtcNow.Ticks) ^ Guid.NewGuid().GetHashCode();
            System.Random rng = new System.Random(entropy);
            return rng.Next(1, int.MaxValue);
        }

        private static Texture2D MakeSolidTexture(Color color)
        {
            Texture2D tex = new Texture2D(1, 1, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Point,
                hideFlags = HideFlags.HideAndDontSave
            };
            tex.SetPixel(0, 0, color);
            tex.Apply(false, true);
            return tex;
        }

        private static Texture2D MakeRoundedRectTexture(int w, int h, float radius, bool borderOnly)
        {
            Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };

            Color32[] pixels = new Color32[w * h];
            float hw = w * 0.5f;
            float hh = h * 0.5f;
            float r = Mathf.Min(radius, Mathf.Min(hw, hh) - 1f);

            for (int y = 0; y < h; y++)
            {
                float py = Mathf.Abs((y + 0.5f) - hh) - (hh - r - 0.5f);
                for (int x = 0; x < w; x++)
                {
                    float px = Mathf.Abs((x + 0.5f) - hw) - (hw - r - 0.5f);
                    float ox = px > 0f ? px : 0f;
                    float oy = py > 0f ? py : 0f;
                    float dist = Mathf.Sqrt(ox * ox + oy * oy) + Mathf.Min(Mathf.Max(px, py), 0f) - r;

                    float alpha;
                    if (borderOnly)
                    {
                        float outer = Mathf.Clamp01(0.5f - dist);
                        float inner = Mathf.Clamp01(-0.5f - dist);
                        alpha = outer - inner;
                    }
                    else
                    {
                        alpha = Mathf.Clamp01(0.5f - dist);
                    }

                    byte a = (byte)Mathf.RoundToInt(alpha * 255f);
                    pixels[y * w + x] = new Color32(255, 255, 255, a);
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, true);
            return tex;
        }

        private static void DestroyAsset<T>(ref T asset) where T : UnityEngine.Object
        {
            if (asset != null)
            {
                Destroy(asset);
                asset = null;
            }
        }
    }
}
