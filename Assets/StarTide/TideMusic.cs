using System;
using UnityEngine;

namespace Tide
{
    // Two music voices share a DSP clock. Each plays its full file once,
    // with the next downbeat scheduled over the outgoing recording's tail.
    internal sealed partial class TideMusic
    {
        private enum Cue { Menu, Four, Three, Two, Results }

        private readonly struct Track
        {
            internal readonly string title;
            internal readonly double period;
            internal readonly AudioClip clip;

            internal Track(string title, double period)
            {
                this.title = title;
                this.period = period;
                clip = Resources.Load<AudioClip>("Music/" + title);
                if (!clip || clip.length <= period)
                    Debug.LogError($"Missing music or invalid loop point for {title}");
            }
        }

        // Seconds between matching beats, measured on the supplied recordings.
        // Bring the first three intros in one beat before their natural decay.
        // The finale has a quiet pickup and a much shorter tail.
        private readonly Track[] _tracks = {
            new("星噬", 180.0),
            new("星域争夺", 191.0),
            new("引力失控", 202.727),
            new("吞噬纪元", 192.0),
            new("唯一的恒星", 28.8)
        };

        private const float FadeOut = 1.25f, FadeIn = .65f;
        private const double Lead = .08;
        private AudioSource _current, _next;
        private double _start, _lastDsp;
        private float _level;
        private bool _announced;
        private double _noticeAt = double.NegativeInfinity;
        private Cue? _cue;

        internal float Gain { get; set; }
        internal bool Muted
        {
            set { _current.mute = _next.mute = value; }
        }
        internal string Title { get; private set; }
        internal float NoticeAge => (float)(Time.realtimeSinceStartupAsDouble - _noticeAt);

        internal TideMusic(GameObject host)
        {
            _current = Voice(host);
            _next = Voice(host);
        }

        private static AudioSource Voice(GameObject host)
        {
            var voice = host.AddComponent<AudioSource>();
            voice.playOnAwake = false;
            voice.loop = false;
            voice.spatialBlend = 0;
            voice.priority = 0;
            voice.volume = 0;
            return voice;
        }

        private static Cue Select(Battle battle)
        {
            if (battle == null) return Cue.Menu;
            if (battle.winner >= 0) return Cue.Results;
            int remaining = 0;
            foreach (var home in battle.bases)
                if (home.alive || home.Reviving) ++remaining;
            return remaining switch { 4 => Cue.Four, 3 => Cue.Three, _ => Cue.Two };
        }

        // Called after the entire frame of simulation, including seeks and
        // simultaneous eliminations. A fade always targets the latest state.
        internal void Update(Battle battle)
        {
            double now = AudioSettings.dspTime;
            float dt = (float)Math.Max(0, Math.Min(.1, now - _lastDsp));
            _lastDsp = now;
            Cue wanted = Select(battle);
            if (_cue != wanted)
            {
                _level = Mathf.MoveTowards(_level, 0f, dt / FadeOut);
                if (_level == 0f) Begin(wanted, now);
            }
            else if (now >= _start)
            {
                _level = Mathf.MoveTowards(_level, 1f, dt / FadeIn);
            }

            var track = _tracks[(int)_cue.Value];
            if (!track.clip) return;
            if (_level == 1f && !_announced && _current.isPlaying)
            {
                _announced = true;
                Title = track.title;
                _noticeAt = Time.realtimeSinceStartupAsDouble;
            }

            double age = now - _start;
            if (age >= track.clip.length)
            {
                // The second voice is already playing. Reuse the finished
                // voice for the next turn without restarting the new one.
                (_current, _next) = (_next, _current);
                _start += track.period;
                age = now - _start;
                Schedule(_next, track.clip, _start + track.period);
            }

            float volume = Gain * Mathf.SmoothStep(0, 1, _level);
            float overlap = (float)(track.clip.length - track.period);
            float elapsed = (float)(age - track.period);
            // Let the natural reverb decay under the returning intro. The
            // finale's first strong beat comes 1.2 s into its quiet pickup.
            float outTime = Mathf.Clamp01(elapsed / overlap);
            float inTime = Mathf.Clamp01(elapsed / Mathf.Min(1.15f, overlap));
            _current.volume = volume * Mathf.Cos(outTime * Mathf.PI * .5f);
            _next.volume = volume * Mathf.Sin(inTime * Mathf.PI * .5f);
        }

        private void Begin(Cue cue, double now)
        {
            Stop();
            _cue = cue;
            _announced = false;
            _start = now + Lead;
            var track = _tracks[(int)cue];
            if (!track.clip) return;
            Schedule(_current, track.clip, _start);
            Schedule(_next, track.clip, _start + track.period);
        }

        private static void Schedule(AudioSource source, AudioClip clip, double when)
        {
            source.volume = 0;
            source.clip = clip;
            source.PlayScheduled(when);
        }

        internal void Stop()
        {
            _current.Stop();
            _next.Stop();
            _current.clip = _next.clip = null;
        }
    }
}
