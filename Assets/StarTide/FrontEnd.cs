using System;
using UnityEngine;

namespace Tide
{
    public sealed partial class TideGame
    {
        private enum Page { Title, Teams, Guide, Settings, Pause, Leave, Quit, Launch, Match, Lab }
        private Page _page;
        private int _selection, _hoverRow = -1, _player = -1, _focusTarget = -1;
        private int _music, _effects, _startSpeed, _particles;
        private static readonly string[] ParticleLabels = { "柔和", "标准", "华丽" };
        private float _openedAt, _selectionAt, _displaySettle;
        private bool _qa, _lastFull;
        private int _windowW, _windowH;
        private Vector2 _pointer, _previousPointer;
        private static readonly string[] Sides = { "红方", "绿方", "蓝方", "黄方" };
        private static readonly Color[] SideColors = {
            new Color(1,.36f,.46f), new Color(.29f,1,.66f), new Color(.32f,.76f,1), new Color(1,.78f,.27f) };
        private static readonly Rect FullButton = new Rect(743, 14, 91, 24);
        private static readonly Rect MuteButton = new Rect(712, 14, 26, 24);
        private static readonly Rect BackButton = new Rect(595, 83, 27, 27);
        private const string Pref = "StarTide.";
        private float PageAge => Time.unscaledTime - _openedAt;

        private void SetupFrontEnd()
        {
            string[] args = Environment.GetCommandLineArgs();
            _qa = Array.IndexOf(args, "-tideQA") >= 0;
            _music = Mathf.Clamp(PlayerPrefs.GetInt(Pref + "Music", 8), 0, 10);
            _effects = Mathf.Clamp(PlayerPrefs.GetInt(Pref + "Effects", 8), 0, 10);
            _startSpeed = Mathf.Clamp(PlayerPrefs.GetInt(Pref + "Speed", 1), 0, 3);
            _particles = Mathf.Clamp(PlayerPrefs.GetInt(Pref + "Particles", 2), 0, ParticleLabels.Length-1);
            _muted = !_qa && PlayerPrefs.GetInt(Pref + "Muted", 0) == 1;
            _sound.Muted = _muted;
            _sound.Levels(_music, _effects);
            _lastFull = Screen.fullScreen;
            if (!Application.isEditor && !Array.Exists(args, a => a.StartsWith("-screen-", StringComparison.OrdinalIgnoreCase)))
                SetDisplay(_qa || PlayerPrefs.GetInt(Pref + "Fullscreen", 1) == 1, false);
            CreateMenuArt();
        }

        private void SaveOption(string key, int value)
        {
            if (_qa || Application.isEditor) return;
            PlayerPrefs.SetInt(Pref + key, value);
            PlayerPrefs.Save();
        }

        private void SetDisplay(bool full, bool remember)
        {
            if (Application.isEditor) return;
            var display = Screen.mainWindowDisplayInfo;
            int w = display.width > 0 ? display.width : Screen.currentResolution.width;
            int h = display.height > 0 ? display.height : Screen.currentResolution.height;
            if (full)
            {
                if (!Screen.fullScreen && remember)
                {
                    _windowW = Screen.width;
                    _windowH = Screen.height;
                }
                Screen.SetResolution(w, h, FullScreenMode.FullScreenWindow);
            }
            else
            {
                if (_windowW <= 0 || _windowH <= 0 || _windowW > w - 48 || _windowH > h - 90)
                {
                    float s = Mathf.Min(w * .75f / 16f, h * .75f / 9f);
                    _windowW = Mathf.RoundToInt(s * 16);
                    _windowH = Mathf.RoundToInt(s * 9);
                }
                Screen.SetResolution(_windowW, _windowH, FullScreenMode.Windowed);
            }
            _lastFull = full;
            _displaySettle = Time.unscaledTime + .65f;
            if (remember) SaveOption("Fullscreen", full ? 1 : 0);
        }

        private void OpenPage(Page page, int selected = 0)
        {
            _page = page;
            _selection = selected;
            _hoverRow = -1;
            _openedAt = _selectionAt = Time.unscaledTime;
            _paused = _battle != null && page != Page.Match;
            _previousPointer = LogicalPointer();
            if (page == Page.Match) _hasLastMouse = false;
        }

        private static Vector2 LogicalPointer()
        {
            ComputeViewport(out float s, out float x, out float y);
            var p = Input.mousePosition;
            return new Vector2(p.x - x, Screen.height - p.y - y) / Mathf.Max(s, .001f);
        }

        private int Rows => _page switch {
            Page.Title => TitleLabels.Length, Page.Pause => LabPlaying ? 5 : 4, Page.Settings => OptionLabels.Length+1, Page.Teams => 4,
            Page.Quit or Page.Leave => 2, _ => 1
        };

        private Rect Row(int i)
        {
            switch (_page)
            {
                case Page.Title: return new Rect(69, 190 + i * 41, 199, 34);
                case Page.Teams: return new Rect(249 + i * 91, 191, 81, 110);
                case Page.Settings: return new Rect(266, 137 + i * 39, 320, 33);
                case Page.Pause: return LabPlaying ? new Rect(313, 155 + i * 40, 226, 33) : new Rect(313, 168 + i * 47, 226, 36);
                case Page.Quit:
                case Page.Leave: return new Rect(272 + i * 160, 266, 148, 36);
                default: return new Rect(336, 337, 180, 33);
            }
        }

        private void GoBack()
        {
            _sound.MenuSound(false);
            switch (_page)
            {
                case Page.Title: OpenPage(Page.Quit, 1); break;
                case Page.Pause: TogglePause(); break;
                case Page.Quit: OpenPage(Page.Title, 5); break;
                case Page.Leave: OpenPage(Page.Pause, 3); break;
                case Page.Teams: OpenPage(Page.Title); break;
                case Page.Settings: OpenPage(_battle == null ? Page.Title : Page.Pause, _battle == null ? 4 : 1); break;
                case Page.Guide: OpenPage(_battle == null ? Page.Title : Page.Pause, _battle == null ? 3 : 2); break;
                case Page.Lab: OpenPage(Page.Title, 2); break;
            }
        }

        private void SelectRow(int index)
        {
            if (_selection == index) return;
            _selection = index;
            _selectionAt = Time.unscaledTime;
            _sound.MenuSound(false);
        }

        private bool UpdateFrontEnd()
        {
            bool enter = Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter);
            bool alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
            // Unity handles Alt+Enter. Adopt the result after its asynchronous window change.
            if (!Application.isEditor && Time.unscaledTime >= _displaySettle && _lastFull != Screen.fullScreen)
                SetDisplay(Screen.fullScreen, true);
            if (alt && enter) return true;
            if (Input.GetKeyDown(KeyCode.F11)) ToggleFullscreen();
            if (Input.GetKeyDown(KeyCode.M) && _labEdit == null) ToggleMute();
            _pointer = LogicalPointer();
            if (_page == Page.Lab) { UpdateLab(enter); return true; }
            if (_page == Page.Match) return false;
            if (_page == Page.Launch)
            {
                if (PageAge > .27f)
                {
                    SetSpeedIndex(_startSpeed);
                    StartSession(GeneratePositiveSeed(), 0);
                }
                return true;
            }

            bool click = Input.GetMouseButtonDown(0);
            if (Input.GetKeyDown(KeyCode.Escape) || Input.GetMouseButtonDown(1)
                || (_page != Page.Title && _page != Page.Quit && _page != Page.Leave && click && BackButton.Contains(_pointer)))
            {
                GoBack();
                return true;
            }
            if (_page == Page.Title && click)
            {
                if (FullButton.Contains(_pointer)) { ToggleFullscreen(); return true; }
                if (MuteButton.Contains(_pointer)) { ToggleMute(); return true; }
            }
            if (_page == Page.Pause && Input.GetKeyDown(KeyCode.Space)) { TogglePause(); return true; }

            bool moved = (_pointer - _previousPointer).sqrMagnitude > .25f;
            if (moved) _previousPointer = _pointer;
            _hoverRow = -1;
            for (int i = 0; i < Rows; i++)
                if (Row(i).Contains(_pointer)) { _hoverRow = i; break; }
            if ((moved || click) && _hoverRow >= 0) SelectRow(_hoverRow);

            int delta = Input.GetKeyDown(KeyCode.UpArrow) || Input.GetKeyDown(KeyCode.W) ? -1 :
                        Input.GetKeyDown(KeyCode.DownArrow) || Input.GetKeyDown(KeyCode.S) ? 1 : 0;
            int side = Input.GetKeyDown(KeyCode.LeftArrow) || Input.GetKeyDown(KeyCode.A) ? -1 :
                       Input.GetKeyDown(KeyCode.RightArrow) || Input.GetKeyDown(KeyCode.D) ? 1 : 0;
            if (_page == Page.Settings && side != 0 && _selection < OptionLabels.Length) { AdjustSetting(_selection, side); return true; }
            if (side != 0) delta = side;
            if (delta != 0) SelectRow((_selection + delta + Rows) % Rows);
            if (click && _hoverRow >= 0 || enter || Input.GetKeyDown(KeyCode.Space))
                ConfirmRow(click && _pointer.x < Row(_selection).x + 236 ? -1 : 1);
            return true;
        }

        private void ConfirmRow(int direction = 1)
        {
            _sound.MenuSound(true);
            switch (_page)
            {
                case Page.Title:
                    switch (_selection)
                    {
                        case 0: OpenPage(Page.Teams); break;
                        case 1: BeginRound(-1); break;
                        case 2: OpenLab(); break;
                        case 3: OpenPage(Page.Guide); break;
                        case 4: OpenPage(Page.Settings); break;
                        case 5: OpenPage(Page.Quit, 1); break;
                    }
                    break;
                case Page.Teams: BeginRound(_selection); break;
                case Page.Pause:
                    switch (_selection)
                    {
                        case 0: TogglePause(); break;
                        case 1: OpenPage(Page.Settings); break;
                        case 2: OpenPage(Page.Guide); break;
                        case 3: OpenPage(Page.Leave, 1); break;
                        case 4:
                            if (LabPlaying) { _battle.FinishLab(); OpenPage(Page.Match); _hudVisible=true; }
                            break;
                    }
                    break;
                case Page.Settings:
                    if (_selection == OptionLabels.Length) GoBack();
                    else AdjustSetting(_selection, direction);
                    break;
                case Page.Guide: GoBack(); break;
                case Page.Quit:
                    if (_selection == 0) Application.Quit(); else GoBack();
                    break;
                case Page.Leave:
                    if (_selection == 1) { GoBack(); break; }
                    ReturnHome();
                    break;
            }
        }

        private void BeginRound(int team, LabRules experiment = null)
        {
            _labSession=experiment;
            _player = team;
            _hudVisible = true;
            OpenPage(Page.Launch);
        }

        private void AdjustSetting(int option, int delta)
        {
            switch (option)
            {
                case 0: ToggleFullscreen(); break;
                case 1: _music = Mathf.Clamp(_music + delta, 0, 10); SaveOption("Music", _music); break;
                case 2: _effects = Mathf.Clamp(_effects + delta, 0, 10); SaveOption("Effects", _effects); break;
                case 3: _startSpeed = (_startSpeed + delta + Speeds.Length) % Speeds.Length;
                    SaveOption("Speed", _startSpeed); break;
                case 4:
                    _particles = (_particles + delta + ParticleLabels.Length) % ParticleLabels.Length;
                    SaveOption("Particles", _particles);
                    ApplyParticleLevel();
                    break;
            }
            if (option == 1 || option == 2)
            {
                if (_muted && delta > 0) ToggleMute();
                _sound.Levels(_music, _effects);
                _sound.MenuSound(false);
            }
        }

        private void ApplyParticleLevel()
        {
            float intensity = _particles == 0 ? .34f : _particles == 1 ? .68f : 1f;
            if (_arena != null) _arena.Effects.Intensity = intensity;
            if (_pinView != null) _pinView.Intensity = intensity;
        }

        private void ReturnHome()
        {
            DetachBattle();
            _labSession=null;
            _player = -1;
            OpenPage(Page.Title);
        }

        private static readonly string[] ReportActions = { "对局名次", "五维表现", "火力战报", "再来一局", "主菜单" };
        private int CurrentReport => (int)(_resultsElapsed / Results.PageDuration) % 3;
        private static Rect ReportButton(int index) => new Rect(170 + index*101 + (index >= 3 ? 17 : 0), 439, 94, 27);

        private void UpdateReport()
        {
            _resultsElapsed += Mathf.Min(.1f, Time.unscaledDeltaTime);
            int next = -1;
            if (Input.GetKeyDown(KeyCode.LeftArrow)) next = (CurrentReport + 2) % 3;
            if (Input.GetKeyDown(KeyCode.RightArrow)) next = (CurrentReport + 1) % 3;
            if (_hudVisible && Input.GetMouseButtonDown(0))
                for (int i = 0; i < ReportActions.Length; i++)
                    if (ReportButton(i).Contains(_pointer)) next = i;
            if (next < 0) return;
            _sound.MenuSound(true);
            if (next == 4) ReturnHome();
            else if (next == 3) StartSession(GeneratePositiveSeed(), 0);
            else _resultsElapsed = next * Results.PageDuration + .6f;
        }

        private void UpdateAim(Vector2 pointer, bool select, bool release)
        {
            if (_player < 0) return;
            if (_battle.winner >= 0 || !_battle.bases[_player].alive)
            {
                _battle.aimPoint = null;
                return;
            }
            MatchViewport(out float fit, out var origin);
            Vector2 p = ArenaView.FromCanvas((pointer - origin) / fit);
            bool inside = p.x >= 0 && p.x <= 1 && p.y >= 0 && p.y <= 1 && _hoverBtn < 0;
            if (release || (_focusTarget >= 0 && !_battle.bases[_focusTarget].alive))
                _focusTarget = -1;
            if (inside && select)
            {
                _focusTarget = -1;
                for (int i = 0; i < 4; i++)
                    if (i != _player && !_battle.Allied(i,_player) && _battle.bases[i].alive && (p - _battle.bases[i].p).sqrMagnitude < .013f)
                    {
                        _focusTarget = i;
                        _sound.MenuSound(true);
                        break;
                    }
            }
            _battle.aimPoint = _focusTarget >= 0 ? _battle.bases[_focusTarget].p :
                               inside ? p : (Vector2?)null;
        }
    }
}
