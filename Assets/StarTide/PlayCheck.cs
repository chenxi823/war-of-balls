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
                if ((probe || menus) && !controlsComplete) Fail("Control probe did not finish");
                Application.Quit(failed ? 1 : 0);
                yield break;
            }
        }
    }

    public sealed partial class TideGame
    {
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
            if (_instance._page == Page.Match && !_instance._showingResults && white * 3 > slate)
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
