using System;
using UnityEngine;

namespace Tide
{
    public sealed class TideSound : IDisposable
    {
        private const int SampleRate = 22050;
        private const int PoolSize = 12;

        // Soft pentatonic chime frequencies per faction (Ruby, Emerald, Sapphire, Gold).
        private static readonly float[] TeamPitch = { 1.00f, 1.1225f, 1.2599f, 1.4983f };

        private GameObject _host;
        private AudioSource _bgm;
        private AudioSource[] _pool;
        private int _poolCursor;

        private AudioClip _bgmClip;
        private AudioClip[] _impactClips; // 0 peg, 1 rail, 2 multiplier, 3 launch
        private AudioClip[] _skillClips;  // 0 storm, 1 gun, 2 shield, 3 orb, 4 snipe
        private AudioClip _killClip;

        private readonly float[] _impactLastTime = new float[4];
        private readonly float[] _skillLastTime = new float[5];
        private float _killLastTime = -10f;
        private bool _muted;
        private float _effectsGain = 1f;
        private bool _disposed;
        private uint _rng = 0x73F1A92Du;

        public bool Muted
        {
            get => _muted;
            set
            {
                if (_muted == value) return;
                _muted = value;
                if (_bgm != null) _bgm.mute = _muted;
                if (_pool != null)
                {
                    for (int i = 0; i < _pool.Length; i++)
                    {
                        if (_pool[i] != null) _pool[i].mute = _muted;
                    }
                }
            }
        }

        public TideSound()
        {
            _host = new GameObject("TideSound") { hideFlags = HideFlags.HideAndDontSave };
            if (Application.isPlaying) UnityEngine.Object.DontDestroyOnLoad(_host);

            _bgmClip = SynthAmbientLoop(12.0f);
            _impactClips = new[]
            {
                SynthPeg(),
                SynthRail(),
                SynthMultiplier(),
                SynthLaunch()
            };
            _skillClips = new[]
            {
                SynthStorm(),
                SynthGun(),
                SynthShield(),
                SynthOrb(),
                SynthSnipe()
            };
            _killClip = SynthKill();

            _bgm = _host.AddComponent<AudioSource>();
            _bgm.playOnAwake = false;
            _bgm.loop = true;
            _bgm.spatialBlend = 0f;
            _bgm.volume = 0.14f;
            _bgm.clip = _bgmClip;
            _bgm.Play();

            _pool = new AudioSource[PoolSize];
            for (int i = 0; i < PoolSize; i++)
            {
                var src = _host.AddComponent<AudioSource>();
                src.playOnAwake = false;
                src.loop = false;
                src.spatialBlend = 0f;
                _pool[i] = src;
            }

            for (int i = 0; i < _impactLastTime.Length; i++) _impactLastTime[i] = -10f;
            for (int i = 0; i < _skillLastTime.Length; i++) _skillLastTime[i] = -10f;
        }

        internal void Levels(int music, int effects)
        {
            _bgm.volume = 0.014f * music;
            _effectsGain = effects * 0.1f;
            if (effects == 0) foreach (var source in _pool) source.Stop();
        }

        internal void MenuSound(bool confirm)
        {
            if (_muted || _disposed) return;
            PlayOne(_impactClips[confirm ? 2 : 0], confirm ? 0.13f : 0.06f, confirm ? 1.15f : 1.6f, 0);
        }

        public void Impact(int team, Vector2 p, int kind)
        {
            if (_disposed || _muted || kind < 0 || kind >= _impactClips.Length) return;
            float now = Time.realtimeSinceStartup;
            float minGap = kind == 0 ? 0.042f : (kind == 1 ? 0.065f : (kind == 2 ? 0.08f : 0.075f));
            if (now - _impactLastTime[kind] < minGap) return;
            _impactLastTime[kind] = now;

            int t = ClampTeam(team);
            float vol = kind == 0 ? 0.10f : (kind == 1 ? 0.055f : (kind == 2 ? 0.19f : 0.07f));
            float pitch = TeamPitch[t] * (kind == 1 ? 0.92f : 1.0f) * RandRange(0.97f, 1.03f);
            float pan = Mathf.Clamp((p.x - 186f) / 220f, -0.55f, 0.55f);
            PlayOne(_impactClips[kind], vol, pitch, pan);
        }

        public void Cast(int team, Skill skill, double amount, Vector2 p, bool deathrattle)
        {
            if (_disposed || _muted) return;
            int idx = (int)skill;
            if (idx < 0 || idx >= _skillClips.Length) return;

            float now = Time.realtimeSinceStartup;
            float minGap = skill == Skill.Gun ? 0.09f : 0.11f;
            if (now - _skillLastTime[idx] < minGap) return;
            _skillLastTime[idx] = now;

            float mag = 0.25f;
            if (amount > 16.0 && !double.IsNaN(amount) && !double.IsInfinity(amount))
            {
                mag = Mathf.Clamp01((float)((Math.Log(amount, 2.0) - 4.0) / 25.0));
            }

            int t = ClampTeam(team);
            float baseVol = skill == Skill.Gun ? 0.085f : (skill == Skill.Storm ? 0.18f : 0.14f);
            float vol = baseVol * (0.72f + 0.55f * mag) * (deathrattle ? 1.15f : 1f);
            float pitch = TeamPitch[t] * (deathrattle ? 1.15f : 1.0f) * RandRange(0.98f, 1.02f);
            float pan = deathrattle ? ((t & 1) == 0 ? -.35f : .35f)
                                    : Mathf.Clamp((p.x - 186f) / 260f, -0.45f, 0.45f);
            PlayOne(_skillClips[idx], Mathf.Min(0.32f, vol), pitch, pan);
        }

        public void Kill(int team)
        {
            if (_disposed || _muted) return;
            float now = Time.realtimeSinceStartup;
            if (now - _killLastTime < 0.25f) return;
            _killLastTime = now;

            int t = ClampTeam(team);
            PlayOne(_killClip, 0.26f, Mathf.Lerp(0.88f, 1.04f, t / 3f), 0f);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            if (_bgm != null) { _bgm.Stop(); _bgm.clip = null; }
            if (_pool != null)
            {
                for (int i = 0; i < _pool.Length; i++)
                {
                    if (_pool[i] != null) { _pool[i].Stop(); _pool[i].clip = null; }
                }
                _pool = null;
            }

            DestroyObj(ref _bgmClip);
            DestroyObj(ref _killClip);
            if (_impactClips != null)
            {
                for (int i = 0; i < _impactClips.Length; i++) DestroyObj(ref _impactClips[i]);
                _impactClips = null;
            }
            if (_skillClips != null)
            {
                for (int i = 0; i < _skillClips.Length; i++) DestroyObj(ref _skillClips[i]);
                _skillClips = null;
            }
            DestroyObj(ref _host);
        }

        private void PlayOne(AudioClip clip, float volume, float pitch, float pan)
        {
            if (clip == null || _pool == null) return;
            AudioSource src = null;
            for (int i = 0; i < _pool.Length; i++)
            {
                int idx = (_poolCursor + i) % _pool.Length;
                if (!_pool[idx].isPlaying)
                {
                    src = _pool[idx];
                    _poolCursor = (idx + 1) % _pool.Length;
                    break;
                }
            }
            if (src == null)
            {
                src = _pool[_poolCursor];
                _poolCursor = (_poolCursor + 1) % _pool.Length;
            }
            src.clip = clip;
            src.volume = volume * _effectsGain;
            src.pitch = pitch;
            src.panStereo = pan;
            src.mute = _muted;
            src.Play();
        }

        // =====================================================================
        // Procedural Synthesizers (quiet, warm, cosmic ambient & glassy chimes)
        // =====================================================================

        private static AudioClip SynthAmbientLoop(float seconds)
        {
            int n = (int)(SampleRate * seconds);
            var data = new float[n];
            // Soft Dmaj9 / F#m7 dreamy cosmic loop (exact integer cycle counts for click-free looping).
            float[] freqs = { 146.83f, 220.00f, 277.18f, 329.63f, 440.00f, 554.37f };
            float[] amps = { 0.22f, 0.16f, 0.12f, 0.11f, 0.06f, 0.04f };
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SampleRate;
                float u = i / (float)n;
                float s = 0f;
                for (int k = 0; k < freqs.Length; k++)
                {
                    float cycles = Mathf.Round(freqs[k] * seconds);
                    float phase = 2f * Mathf.PI * cycles * u;
                    float swell = 0.55f + 0.45f * Mathf.Sin(2f * Mathf.PI * (k + 1) * u + k * 0.9f);
                    s += Mathf.Sin(phase) * amps[k] * swell;
                }
                // Delicate periodic crystalline harp pulses (integer-aligned to loop).
                float beat = (u * 8f) % 1f;
                int noteIdx = ((int)(u * 8f)) % 4;
                float chimeF = Mathf.Round((noteIdx == 0 ? 587.33f : noteIdx == 1 ? 659.25f : noteIdx == 2 ? 739.99f : 880.00f) * seconds) / seconds;
                float env = Mathf.Exp(-beat * 5.5f) * Mathf.Clamp01(beat * 40f);
                s += Mathf.Sin(2f * Mathf.PI * chimeF * t) * env * 0.06f;
                data[i] = Mathf.Clamp(s * 0.55f, -0.95f, 0.95f);
            }
            return MakeClip("Tide_Ambient", data);
        }

        private static AudioClip SynthPeg()
        {
            int n = (int)(SampleRate * 0.11f);
            var data = new float[n];
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SampleRate;
                float env = Mathf.Exp(-t * 36f) * Mathf.Clamp01(t * 900f);
                float s = Mathf.Sin(2f * Mathf.PI * 1046.5f * t) * 0.72f +
                          Mathf.Sin(2f * Mathf.PI * 2093.0f * t) * 0.28f;
                data[i] = s * env * 0.65f;
            }
            return MakeClip("Tide_Peg", data);
        }

        private static AudioClip SynthRail()
        {
            int n = (int)(SampleRate * 0.065f);
            var data = new float[n];
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SampleRate;
                float env = Mathf.Exp(-t * 58f) * Mathf.Clamp01(t * 1000f);
                float s = Mathf.Sin(2f * Mathf.PI * 420f * t) * 0.68f +
                          Mathf.Sin(2f * Mathf.PI * 780f * t) * 0.32f;
                data[i] = s * env * 0.5f;
            }
            return MakeClip("Tide_Rail", data);
        }

        private static AudioClip SynthMultiplier()
        {
            int n = (int)(SampleRate * 0.28f);
            var data = new float[n];
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SampleRate;
                float e1 = Mathf.Exp(-t * 13f) * Mathf.Clamp01(t * 600f);
                float t2 = Mathf.Max(0f, t - 0.055f);
                float e2 = t >= 0.055f ? Mathf.Exp(-t2 * 11f) * Mathf.Clamp01(t2 * 600f) : 0f;
                float s = Mathf.Sin(2f * Mathf.PI * 783.99f * t) * e1 * 0.55f +
                          Mathf.Sin(2f * Mathf.PI * 1174.66f * t2) * e2 * 0.60f +
                          Mathf.Sin(2f * Mathf.PI * 1567.98f * t2) * e2 * 0.22f;
                data[i] = s * 0.72f;
            }
            return MakeClip("Tide_Mult", data);
        }

        private static AudioClip SynthLaunch()
        {
            int n = (int)(SampleRate * 0.09f);
            var data = new float[n];
            float phase = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SampleRate;
                float freq = Mathf.Lerp(260f, 115f, t / 0.09f);
                phase += 2f * Mathf.PI * freq / SampleRate;
                float env = Mathf.Exp(-t * 42f) * Mathf.Clamp01(t * 700f);
                data[i] = Mathf.Sin(phase) * env * 0.55f;
            }
            return MakeClip("Tide_Launch", data);
        }

        private AudioClip SynthStorm()
        {
            int n = (int)(SampleRate * 0.44f);
            var data = new float[n];
            float lp = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SampleRate;
                float env = Mathf.Sin(Mathf.Clamp01(t / 0.44f) * Mathf.PI);
                env = Mathf.Pow(env, 0.85f);
                float noise = RandRange(-1f, 1f);
                lp += (noise - lp) * 0.09f;
                float chord = Mathf.Sin(2f * Mathf.PI * 293.66f * t) * 0.30f +
                              Mathf.Sin(2f * Mathf.PI * 440.00f * t) * 0.24f +
                              Mathf.Sin(2f * Mathf.PI * 659.25f * t) * 0.16f;
                data[i] = (lp * 0.55f + chord * 0.55f) * env * 0.72f;
            }
            return MakeClip("Tide_Storm", data);
        }

        private static AudioClip SynthGun()
        {
            int n = (int)(SampleRate * 0.075f);
            var data = new float[n];
            float phase = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SampleRate;
                float f = Mathf.Lerp(540f, 210f, t / 0.075f);
                phase += 2f * Mathf.PI * f / SampleRate;
                float env = Mathf.Exp(-t * 50f) * Mathf.Clamp01(t * 950f);
                data[i] = Mathf.Sin(phase) * env * 0.55f;
            }
            return MakeClip("Tide_Gun", data);
        }

        private static AudioClip SynthShield()
        {
            int n = (int)(SampleRate * 0.36f);
            var data = new float[n];
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SampleRate;
                float env = Mathf.Exp(-t * 8.5f) * Mathf.Clamp01(t * 320f);
                float s = Mathf.Sin(2f * Mathf.PI * 587.33f * t) * 0.52f +
                          Mathf.Sin(2f * Mathf.PI * 880.00f * t) * 0.34f +
                          Mathf.Sin(2f * Mathf.PI * 1760.00f * t) * 0.14f;
                data[i] = s * env * 0.65f;
            }
            return MakeClip("Tide_Shield", data);
        }

        private static AudioClip SynthOrb()
        {
            int n = (int)(SampleRate * 0.38f);
            var data = new float[n];
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SampleRate;
                float env = Mathf.Sin(Mathf.Clamp01(t / 0.38f) * Mathf.PI);
                float s = Mathf.Sin(2f * Mathf.PI * 196.00f * t) * 0.55f +
                          Mathf.Sin(2f * Mathf.PI * 293.66f * t) * 0.30f +
                          Mathf.Sin(2f * Mathf.PI * 392.00f * t) * 0.15f;
                data[i] = s * env * 0.68f;
            }
            return MakeClip("Tide_Orb", data);
        }

        private static AudioClip SynthSnipe()
        {
            int n = (int)(SampleRate * 0.24f);
            var data = new float[n];
            float phase = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SampleRate;
                float f = Mathf.Lerp(1760f, 880f, Mathf.Clamp01(t / 0.18f));
                phase += 2f * Mathf.PI * f / SampleRate;
                float env = Mathf.Exp(-t * 16f) * Mathf.Clamp01(t * 950f);
                data[i] = (Mathf.Sin(phase) * 0.72f + Mathf.Sin(phase * 1.5f) * 0.28f) * env * 0.62f;
            }
            return MakeClip("Tide_Snipe", data);
        }

        private static AudioClip SynthKill()
        {
            int n = (int)(SampleRate * 0.90f);
            var data = new float[n];
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SampleRate;
                float env = Mathf.Exp(-t * 3.8f) * Mathf.Clamp01(t * 220f);
                float s = Mathf.Sin(2f * Mathf.PI * 110.00f * t) * 0.48f +
                          Mathf.Sin(2f * Mathf.PI * 164.81f * t) * 0.28f +
                          Mathf.Sin(2f * Mathf.PI * 220.00f * t) * 0.16f +
                          Mathf.Sin(2f * Mathf.PI * 523.25f * t) * Mathf.Exp(-t * 7.5f) * 0.18f;
                data[i] = s * env * 0.78f;
            }
            return MakeClip("Tide_Kill", data);
        }

        private static AudioClip MakeClip(string name, float[] data)
        {
            var clip = AudioClip.Create(name, data.Length, 1, SampleRate, false);
            clip.SetData(data, 0);
            return clip;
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

        private static void DestroyObj<T>(ref T obj) where T : UnityEngine.Object
        {
            if (obj == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(obj);
            else UnityEngine.Object.DestroyImmediate(obj);
            obj = null;
        }
    }
}
