using System;
using System.Collections;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace Tide
{
    // Opt-in smoke test for the actual desktop player, including GPU readback after OnGUI.
    internal sealed class PlayCheck : MonoBehaviour
    {
        internal static int draws;
        private static bool failed;
        internal static bool controlsComplete;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (Application.isEditor || Array.IndexOf(Environment.GetCommandLineArgs(), "-tideQA") < 0) return;
            var go = new GameObject(nameof(PlayCheck));
            DontDestroyOnLoad(go);
            go.AddComponent<PlayCheck>();
        }

        internal static void Fail(string reason)
        {
            failed = true;
            Debug.LogError("QA failed: " + reason);
        }

        private static string Option(string key, string fallback)
        {
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, key);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
        }

        private IEnumerator Start()
        {
            var dir = Path.GetFullPath("Captures");
            Directory.CreateDirectory(dir);
            var prefix = Path.GetFileName(Option("-qaTag", "player"));
            string[] times = Option("-shots", "1,5,12").Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            int[] shots = new int[times.Length];
            if (!int.TryParse(Option("-testFor", "20"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int duration)
                || duration <= 0 || shots.Length == 0)
            {
                Fail("Specify a positive -testFor and at least one -shots time.");
                Application.Quit(1);
                yield break;
            }
            for (int i = 0; i < times.Length; i++)
            {
                if (!int.TryParse(times[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out shots[i])
                    || shots[i] < 0 || shots[i] > duration || (i > 0 && shots[i] <= shots[i - 1]))
                {
                    Fail("Use increasing -shots times within the test duration.");
                    Application.Quit(1);
                    yield break;
                }
            }
            bool probe = Array.IndexOf(Environment.GetCommandLineArgs(), "-probe") >= 0;
            if (probe) StartCoroutine(TideGame.ControlProbe());
            bool menus = Array.IndexOf(Environment.GetCommandLineArgs(), "-menuProbe") >= 0;
            if (menus) StartCoroutine(TideGame.MenuProbe());
            bool music = Array.IndexOf(Environment.GetCommandLineArgs(), "-musicProbe") >= 0;
            if (music) StartCoroutine(TideGame.MusicProbe());
            bool effects = Array.IndexOf(Environment.GetCommandLineArgs(), "-effectsProbe") >= 0;
            if (effects) StartCoroutine(TideGame.EffectsProbe());
            var end = new WaitForEndOfFrame();
            int n = 0, frames = 0, slow = 0, samples = 0, lastDraws = 0;
            double start = Time.realtimeSinceStartupAsDouble, last = start, sample = start;
            Debug.Log($"QA start {Screen.width}x{Screen.height} {SystemInfo.graphicsDeviceName} {SystemInfo.graphicsDeviceType}");
            for (;;)
            {
                yield return end;
                double now = Time.realtimeSinceStartupAsDouble;
                double elapsed = now - start;
                if (now - last > 1.0 / 30.0) slow++;
                frames++;
                samples++;
                if (now - sample >= 10 || elapsed >= duration)
                {
                    Debug.Log($"QA elapsed={elapsed:F2} mean={frames/elapsed:F2} window={samples/(now-sample):F2} below30={slow} frames={frames}");
                    samples = 0;
                    sample = now;
                }
                last = now;
                if (n < shots.Length && elapsed >= shots[n])
                {
                    if (draws == lastDraws)
                    {
                        Fail("No game repaint. Run the player with its window visible.");
                        Application.Quit(1);
                        yield break;
                    }
                    lastDraws = draws;
                    // Read the same back buffer the user sees, after the final GUI pass.
                    var shot = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
                    try
                    {
                        shot.ReadPixels(new Rect(0, 0, shot.width, shot.height), 0, 0);
                        TideGame.CheckFrame(shot);
                        File.WriteAllBytes(Path.Combine(dir, prefix + shots[n++] + ".png"), shot.EncodeToPNG());
                    }
                    finally { Destroy(shot); }
                    Debug.Log($"QA shot at {elapsed:F1} drawn={Time.renderedFrameCount} repaints={draws} {Screen.width}x{Screen.height} {Screen.fullScreenMode}");
                }
                if (elapsed < duration) continue;
                if (n != shots.Length) Fail("Missing screenshots");
                if ((probe || menus || music || effects) && !controlsComplete) Fail("Control probe did not finish");
                Application.Quit(failed ? 1 : 0);
                yield break;
            }
        }
    }

    internal sealed partial class TideMusic
    {
        // The opt-in player probe skips the middle of each recording, then
        // exercises the normal overlapping handoff on the actual DSP clock.
        internal IEnumerator CheckLoop(string expected)
        {
            if (_current.clip == null || _current.clip.name != expected || Title != expected ||
                !_current.isPlaying || NoticeAge < 0 || NoticeAge > 3 || _level != 1)
            {
                PlayCheck.Fail($"Music switch: expected {expected}, got {Title} at {NoticeAge:F2}s");
                yield break;
            }
            Debug.Log($"QA music {Title} playing={_current.time:F2}s notice={NoticeAge:F2}s");
            yield return new WaitForSecondsRealtime(3.1f - NoticeAge);
            if (NoticeAge < 3) PlayCheck.Fail("Notice timing");

            var track = _tracks[(int)_cue.Value];
            var outgoing = _current;
            _next.Stop();
            int sample = (int)((track.period - 2) * track.clip.frequency);
            _current.timeSamples = sample;
            _start = AudioSettings.dspTime - (double)sample / track.clip.frequency;
            Schedule(_next, track.clip, _start + track.period);
            bool overlapping = false;
            var data = new float[1024];
            float peak = 0;
            double end = Time.realtimeSinceStartupAsDouble + 8.55;
            while (Time.realtimeSinceStartupAsDouble < end)
            {
                overlapping |= _current.isPlaying && _next.isPlaying &&
                    _current.volume > .04f && _next.volume > .04f && _next.timeSamples > 0;
                AudioListener.GetOutputData(data, 0);
                foreach (float v in data) peak = Mathf.Max(peak, Mathf.Abs(v));
                yield return null;
            }
            if (!overlapping || _current == outgoing || !_current.isPlaying || _current.clip != track.clip ||
                _current.time < 6 || _current.time > 7.2f || peak < .001f || NoticeAge < 10)
                PlayCheck.Fail($"Loop {expected}: overlap={overlapping}, position={_current.time:F3}, peak={peak:F4}");
            Debug.Log($"QA loop {expected} overlap={overlapping} position={_current.time:F3} peak={peak:F4}");
        }
    }

    public sealed partial class TideGame
    {
        internal static IEnumerator EffectsProbe()
        {
            var g = _instance;
            g.StartSession(17,0);
            g.SetSpeedIndex(1);
            g._sound.Levels(8,8);
            var sources = Resources.FindObjectsOfTypeAll<AudioSource>();
            int Playing(string name) => Array.FindAll(sources, s =>
                s && s.clip && s.clip.name == name && s.isPlaying && s.volume > 0 && !s.mute).Length;
            void Expect(string name, int count)
            {
                int n = Playing(name);
                if (n != count) PlayCheck.Fail($"{name} expected {count} voices, got {n}");
            }
            yield return new WaitForSecondsRealtime(.45f);
            Expect("ChargeDouble",1);
            yield return new WaitForSecondsRealtime(1.05f);
            Expect("RailShot",1);
            yield return new WaitForSecondsRealtime(.95f);
            Expect("Supernova",1);
            // Exercise a normal sniper and pooled projectiles after the opening.
            g.StartSession(17,6);
            var b = g._battle;
            // This probe exercises permanent eliminations and the finale.
            foreach (var home in b.bases) { home.ammo = 0; home.reviveUsed = true; }
            b.commander = 0;
            b.aimPoint = b.bases[1].p;
            b.bases[1].shield = 10000;
            b.Redeem(0,Skill.Snipe,6000000,Vector2.zero,false);
            var wait = new WaitForSecondsRealtime(.12f);
            yield return new WaitForSecondsRealtime(.45f);
            Expect("Charge",1);
            g.TogglePause();
            yield return wait;
            Expect("Charge",0);
            g.SetSpeedIndex(0);
            g.TogglePause();
            yield return wait;
            Expect("ChargeHalf",1);
            g.ToggleMute();
            yield return wait;
            Expect("ChargeHalf",0);
            g.ToggleMute();
            g.SetSpeedIndex(2);
            yield return wait;
            Expect("ChargeDouble",1);
            g._sound.Levels(8,0);
            yield return wait;
            Expect("ChargeDouble",0);
            Expect("星域争夺",1);
            g._sound.Levels(8,8);
            g.SetSpeedIndex(3);
            yield return wait;
            Expect("ChargeQuad",1);
            float deadline = Time.unscaledTime + 2;
            while (Playing("RailShot") == 0 && Time.unscaledTime < deadline) yield return null;
            Expect("RailShot",1);
            Expect("ChargeQuad",0);
            yield return new WaitForSecondsRealtime(.6f);
            Expect("Shatter",1);
            Expect("Supernova",1);
            Expect("Orb",0);
            if (g.ShowingResults) PlayCheck.Fail("Report before final elimination");
            b.bases[2].hp = b.bases[3].hp = 0;
            deadline = Time.unscaledTime + 1;
            while (b.winner < 0 && Time.unscaledTime < deadline) yield return null;
            if (b.winner != 0 || !g.ShowingResults || g._resultsElapsed != 0 || b.time != b.winnerAt || g._simAcc != 0)
                PlayCheck.Fail("Report did not start on winning frame");
            float belt = g._table.offset;
            yield return new WaitForSecondsRealtime(2.5f);
            if (g._table.offset != belt || b.time != b.winnerAt || g._resultsElapsed <= 0 ||
                g._sound.Music.Title != "唯一的恒星") PlayCheck.Fail("Report clock or finale music");
            Debug.Log($"QA immediate report winner={b.winner} time={b.time} locked={b.winnerAt} song={g._sound.Music.Title}");
            g.StartSession(17,0);
            yield return wait;
            if (g.ShowingResults || g._resultsElapsed != 0) PlayCheck.Fail("Stale report after restart");
            Expect("Supernova",0);
            Expect("Arcing",0);
            PlayCheck.controlsComplete = true;
            Debug.Log("QA effects complete: opening, charge speeds, pause, mute, levels, release, shield, knockout, report and reset");
        }

        internal static IEnumerator MusicProbe()
        {
            var g = _instance;
            var music = g._sound.Music;
            g._sound.Levels(8,0);
            g._music = 8;
            yield return new WaitForSecondsRealtime(1.6f);
            yield return music.CheckLoop("星噬");
            g.StartSession(17,0);
            g.SetSpeedIndex(3);
            foreach (var song in new[] { "星域争夺", "引力失控", "吞噬纪元", "唯一的恒星" })
            {
                yield return new WaitForSecondsRealtime(2.7f);
                yield return music.CheckLoop(song);
                if (g._battle.winner < 0)
                {
                    var home = Array.Find(g._battle.bases, b => b.alive);
                    home.reviveUsed = true;
                    home.shield = home.hp = 0;
                }
            }
            if (!g.ShowingResults) PlayCheck.Fail("Expected report during finale");
            g.ReturnHome();
            yield return new WaitForSecondsRealtime(2.7f);
            if (music.Title != "星噬") PlayCheck.Fail("Menu music did not resume");
            g.StartSession(18,0);
            g._battle.bases[0].reviveUsed = g._battle.bases[1].reviveUsed = true;
            g._battle.bases[0].hp = 0;
            yield return new WaitForSecondsRealtime(.35f);
            g._battle.bases[1].hp = 0;
            yield return new WaitForSecondsRealtime(2.5f);
            if (music.Title != "吞噬纪元") PlayCheck.Fail("Fast consecutive eliminations");
            PlayCheck.controlsComplete = true;
            Debug.Log("QA music complete");
        }

        internal static void CheckFrame(Texture2D shot)
        {
            ComputeViewport(out float scale, out float x0, out float y0);
            int lit = 0, white = 0, slate = 0;
            for (int y = 5; y < RefH; y += 10)
            for (int x = 5; x < RefW; x += 10)
            {
                var c = shot.GetPixel((int)(x0 + x * scale), shot.height - 1 - (int)(y0 + y * scale));
                if (c.r + c.g + c.b > 0.4f) lit++;
                // The upper pin field should be mostly dark, even during a payout.
                if (x >= 35 && x < 340 && y >= 45 && y < 210)
                {
                    slate++;
                    if (c.r > 0.70f && c.g > 0.70f && c.b > 0.70f) white++;
                }
            }
            if (lit == 0) PlayCheck.Fail("Blank frame");
            if (_instance._page == Page.Match && !_instance.ShowingResults && white * 3 > slate)
                PlayCheck.Fail($"Pin field washed out ({white}/{slate} white samples)");
        }

        internal static IEnumerator MenuProbe()
        {
            var g = _instance;
            var wait = new WaitForSecondsRealtime(2);
            void Pick(int row) { g.SelectRow(row); g.ConfirmRow(); }
            yield return wait;
            if (g._battle != null || g._page != Page.Title || !Screen.fullScreen ||
                Screen.width != Screen.mainWindowDisplayInfo.width || Screen.height != Screen.mainWindowDisplayInfo.height)
                PlayCheck.Fail("Expected native full-screen title before any battle");
            Pick(3);
            g.AdjustSetting(0, 1);
            yield return wait;
            if (Screen.fullScreen || g._page != Page.Settings) PlayCheck.Fail("Windowed settings");
            g.ToggleFullscreen();
            g.GoBack();
            Pick(2);
            yield return wait;
            if (!Screen.fullScreen || g._page != Page.Guide) PlayCheck.Fail("Fullscreen guide");
            g.GoBack();
            Pick(0);
            yield return wait;
            Pick(2);
            yield return wait;
            if (g._page != Page.Match || g._battle?.commander != 2) PlayCheck.Fail("Team start");
            MatchViewport(out float fit, out var origin);
            g.UpdateAim(origin + ArenaView.ToCanvas(g._battle.bases[0].p) * fit,true,false);
            yield return new WaitForSecondsRealtime(.25f);
            if (g._focusTarget != 0 || g._battle.bases[2].dir.y > -.99f) PlayCheck.Fail("Focus fire");
            g.UpdateAim(Vector2.zero,false,true);
            if (g._focusTarget != -1 || g._battle.aimPoint.HasValue) PlayCheck.Fail("Release focus");
            g.TogglePause();
            float before = g._battle.time;
            yield return wait;
            if (!g._paused || g._battle.time != before) PlayCheck.Fail("Pause menu");
            Pick(1);
            float original = g._arena.Effects.Intensity;
            Pick(4);
            if (g._page != Page.Settings || g._arena.Effects.Intensity == original ||
                g._pinView.Intensity != g._arena.Effects.Intensity) PlayCheck.Fail("Particle setting");
            g.AdjustSetting(4,-1);
            Pick(OptionLabels.Length);
            if (g._page != Page.Pause || g._arena.Effects.Intensity != original ||
                g._battle.time != before) PlayCheck.Fail("Restore particle setting");
            Pick(3);
            yield return wait;
            Pick(0);
            if (g._page != Page.Title || g._battle != null) PlayCheck.Fail("Home");
            Pick(1);
            yield return wait;
            if (g._battle?.commander != -1 || g._paused) PlayCheck.Fail("Spectator start");
            PlayCheck.controlsComplete = true;
            Debug.Log("QA menus complete");
        }

        internal static IEnumerator ControlProbe()
        {
            var g = _instance;
            yield return new WaitForSecondsRealtime(1.25f);
            int seed = g._seed;
            bool wasVisible = g._hudVisible;
            g.ActivateButton(BtnPause);
            g.ActivateButton(BtnMute);
            float before = g._battle.time;
            yield return new WaitForSecondsRealtime(2);
            if (!g._paused || before != g._battle.time || !g._sound.Muted) PlayCheck.Fail("Pause/mute");
            g.ActivateButton(BtnPause);
            g.SetSpeedIndex(1);
            yield return new WaitForSecondsRealtime(1);
            float normal = g._battle.time - before;
            before = g._battle.time;
            g.SetSpeedIndex(3);
            yield return new WaitForSecondsRealtime(1);
            float fast = g._battle.time - before;
            Debug.Log($"QA simulation seconds per real second 1x={normal:F3} 4x={fast:F3}");
            if (Mathf.Abs(normal - .5f) > .1f || Mathf.Abs(fast - 2f) > .35f) PlayCheck.Fail("Speed");
            g.ActivateButton(BtnHide);
            double start = Time.realtimeSinceStartupAsDouble;
            g.ActivateButton(BtnRestart);
            Debug.Log($"QA restart took {(Time.realtimeSinceStartupAsDouble - start) * 1000:F2} ms");
            if (g._hudVisible == wasVisible || g._seed != seed || g._battle.time != 0 || !g._sound.Muted) PlayCheck.Fail("Replay");
            yield return new WaitForSecondsRealtime(1);
            g.ActivateButton(BtnNewSeed);
            if (g._seed == seed || g._battle.time != 0) PlayCheck.Fail("Reseed");
            g.ActivateButton(BtnHide);
            g.ActivateButton(BtnMute);
            if (g._hudVisible != wasVisible || g._sound.Muted) PlayCheck.Fail("Restore controls");
            PlayCheck.controlsComplete = true;
            Debug.Log("QA controls complete");
        }
    }
}
