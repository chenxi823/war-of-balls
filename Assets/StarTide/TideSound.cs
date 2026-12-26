using System;
using UnityEngine;
using Kind = Tide.BattleEffects.Kind;

namespace Tide
{
    public sealed class TideSound : IDisposable
    {
        // Effects are short, mono, preloaded samples. The music has its own
        // two sources and never participates in the effects volume budget.
        private enum Cue
        {
            Peg, Rail, Scoop, Launcher, Landing, Reload, Shield, Storm, Orb,
            ChargeHalf, Charge, ChargeDouble, ChargeQuad, RailShot,
            Breach, Arcing, Spark1, Spark2, Spark3, Deflect, Impact, Shatter, Supernova
        }

        private sealed class Voice
        {
            internal readonly AudioSource source;
            internal float level;

            internal Voice(GameObject host, int priority)
            {
                source = host.AddComponent<AudioSource>();
                source.playOnAwake = false;
                source.spatialBlend = 0;
                source.priority = priority;
                source.volume = 0;
            }

            internal void Start(AudioClip clip, float pitch, float pan, float offset = 0)
            {
                source.Stop();
                source.clip = clip;
                source.pitch = pitch;
                source.panStereo = pan;
                source.timeSamples = (int)(Mathf.Clamp01(offset) * (clip.samples - 1));
                source.volume = 0;
                source.Play();
            }

            internal void Stop()
            {
                source.Stop();
                level = 0;
            }
        }

        private sealed class Coil
        {
            internal Voice voice;
            internal Shot shot;
            internal bool seen;
        }

        private sealed class Arc
        {
            internal Voice voice;
            internal float until, nextSpark, pan;
        }

        internal readonly TideMusic Music;
        private readonly GameObject _host;
        private readonly AudioClip[] _clips;
        private readonly float[] _ready;
        private readonly Voice[] _table, _skills, _impacts;
        private readonly Coil[] _coils = new Coil[5];
        private readonly Arc[] _arcs = new Arc[4];
        private readonly int[] _deathTick = new int[4];
        private readonly System.Random _random = new(43761);
        private float _effectsGain = 1, _focusUntil, _mix = 1;
        private bool _muted, _finished;

        public bool Muted
        {
            get => _muted;
            set
            {
                if (_muted == value) return;
                _muted = value;
                Music.Muted = value;
                if (value) Silence();
            }
        }

        public TideSound()
        {
            _host = new GameObject("TideSound") { hideFlags = HideFlags.HideAndDontSave };
            if (Application.isPlaying) UnityEngine.Object.DontDestroyOnLoad(_host);
            Music = new TideMusic(_host);
            _clips = new AudioClip[Enum.GetValues(typeof(Cue)).Length];
            _ready = new float[_clips.Length];
            for (int i = 0; i < _clips.Length; ++i)
            {
                _clips[i] = Resources.Load<AudioClip>("Effects/" + (Cue)i);
                if (!_clips[i]) Debug.LogError($"Missing sound effect {(Cue)i}");
            }

            // Reserve voices so even a crowded board can't steal a cannon
            // shot, shattering shield or reactor detonation.
            _table = Pool(7, 170);
            _skills = Pool(6, 100);
            _impacts = Pool(5, 24);
            for (int i = 0; i < _coils.Length; ++i)
                _coils[i] = new Coil { voice = new Voice(_host, 48) };
            for (int i = 0; i < _arcs.Length; ++i)
            {
                _arcs[i] = new Arc { voice = new Voice(_host, 75) };
                _arcs[i].voice.source.loop = true;
            }
        }

        private Voice[] Pool(int count, int priority)
        {
            var pool = new Voice[count];
            for (int i = 0; i < count; ++i) pool[i] = new Voice(_host, priority);
            return pool;
        }

        internal void Levels(int music, int effects)
        {
            Music.Gain = .04f * music;
            _effectsGain = .1f * effects;
            if (effects == 0) Silence();
        }

        internal void Reset()
        {
            Silence();
            _finished = false;
            Array.Fill(_deathTick, -1);
        }

        private void Silence()
        {
            foreach (var v in _table) v.Stop();
            foreach (var v in _skills) v.Stop();
            foreach (var v in _impacts) v.Stop();
            StopContinuous();
            Array.Clear(_ready, 0, _ready.Length);
            _focusUntil = 0;
            _mix = 1;
        }

        private void StopContinuous()
        {
            foreach (var c in _coils)
            {
                if (c.shot != null) c.voice.Stop();
                c.shot = null;
            }
            foreach (var arc in _arcs)
            {
                if (arc.voice.level > 0) arc.voice.Stop();
                arc.until = arc.nextSpark = 0;
            }
        }

        private float Range(float a, float b) => Mathf.Lerp(a,b,(float)_random.NextDouble());

        private void Play(Voice[] pool, Cue cue, float level, float pan, float gap, float pitch = 1)
        {
            int index = (int)cue;
            float now = Time.unscaledTime;
            if (_muted || _effectsGain <= 0 || now < _ready[index] || !_clips[index]) return;
            Voice selected = null;
            float oldest = -1;
            foreach (var v in pool)
            {
                if (!v.source.isPlaying) { selected = v; oldest = 1; break; }
                float age = v.source.time / v.source.clip.length;
                if (age > oldest) { oldest = age; selected = v; }
            }
            if (oldest < .4f && pool != _impacts) return;
            _ready[index] = now + gap;
            selected.Start(_clips[index],pitch,pan);
            selected.level = level;
            if (pool == _impacts) _focusUntil = now + (cue == Cue.Supernova ? .53f : .29f);
        }

        internal void MenuSound(bool confirm)
        {
            Play(_table,confirm ? Cue.Scoop : Cue.Peg, confirm ? .052f : .067f,0,0,confirm ? 1.24f : 1.14f);
        }

        private static float TablePan(float x) => Mathf.Clamp((x-PinTable.CenterX)/355f,-.46f,.46f);

        internal void Impact(int team, Vector2 p, int kind)
        {
            if (_finished || _muted || _effectsGain == 0) return;
            float pitch = .94f + .039f*team + Range(-.05f,.05f);
            float pan = TablePan(p.x);
            switch (kind)
            {
                case 0: Play(_table,Cue.Peg,.032f,pan,.105f,pitch); break;
                case 1: Play(_table,Cue.Rail,.026f,pan,.15f,pitch); break;
                case 2: Play(_table,Cue.Scoop,.029f,pan,.20f,pitch); break;
                case 3: Play(_table,Cue.Launcher,.022f,pan,.17f,pitch); break;
            }
        }

        internal void Land(PinTable.SkillFlight flight)
        {
            if (!_finished) Play(_table,Cue.Landing,.058f,TablePan(flight.point.x),.1f,Range(.95f,1.07f));
        }

        internal void OnBurst(BattleEffects.Burst e)
        {
            if (_finished || _muted || _effectsGain == 0) return;
            float pan = (e.point.x/Battle.GridSize - .5f) * 1.12f;
            switch (e.kind)
            {
                case Kind.Launch:
                    // The four synchronized opening muzzles share one centred shot.
                    Play(_impacts,Cue.RailShot,.34f,e.size > 1 ? 0 : pan,.055f,Range(.96f,1.03f));
                    break;
                case Kind.Convergence:
                    Play(_impacts,Cue.Supernova,.265f,0,.12f,1.16f);
                    Play(_skills,Cue.Breach,.16f,0,.20f,.82f);
                    break;
                case Kind.Breach:
                case Kind.Strike:
                    // These are already aggregated, paid captures of hostile
                    // cells. One moving arc per faction, never one per pellet.
                    float now = Time.unscaledTime;
                    var arc = _arcs[e.team];
                    arc.pan = pan;
                    arc.until = now + .095f;
                    if (e.kind == Kind.Breach)
                    {
                        Play(_skills,Cue.Breach,.133f,pan,.17f,Range(.9f,1.1f));
                        arc.nextSpark = now + .10f;
                    }
                    else if (now >= arc.nextSpark)
                    {
                        arc.nextSpark = now + Range(.105f,.215f);
                        var spark = (Cue)((int)Cue.Spark1 + _random.Next(3));
                        Play(_skills,spark,.092f*e.size,pan,.115f,Range(.82f,1.19f));
                    }
                    break;
                case Kind.Shatter:
                    Play(_impacts,Cue.Shatter,.29f,pan,.085f,Range(.95f,1.04f));
                    break;
                case Kind.Nova:
                    _deathTick[e.team] = e.tick;
                    Play(_impacts,Cue.Supernova,.34f,pan*.58f,.12f,Range(.97f,1.02f));
                    break;
                case Kind.Collapse:
                    // The deathrattle spawns an orb in the same tick.
                    if (_deathTick[e.team] != e.tick)
                        Play(_skills,Cue.Orb,.125f,pan,.13f,Range(.94f,1.06f));
                    break;
                case Kind.Tempest: Play(_skills,Cue.Storm,.13f,pan,.16f); break;
                case Kind.Barrier: Play(_skills,Cue.Shield,.085f,pan,.14f); break;
                case Kind.Reload: Play(_skills,Cue.Reload,.105f,pan,.14f); break;
                case Kind.Rebound:
                    if (e.size > 1) Play(_skills,Cue.Impact,.048f,pan,.23f,.86f);
                    else Play(_skills,Cue.Deflect,.085f,pan,.18f,Range(.88f,1.1f));
                    break;
                case Kind.Contact:
                    if (e.size >= 1) Play(_skills,Cue.Impact,.068f,pan,.24f,Range(.95f,1.18f));
                    break;
            }
        }

        // The cannon's age is authoritative, including a seek or mid-charge
        // speed change. Pre-stretched takes preserve the sweep at all four speeds.
        private void Charges(Battle battle, float speed)
        {
            foreach (var c in _coils) c.seen = false;
            foreach (Shot shot in battle.shots)
            {
                if (!shot.Charging || (shot.opening && shot.team != battle.OpeningLeader)) continue;
                float rate = speed * Battle.ChargeTime / shot.ChargeDuration;
                Cue cue = rate <= .75f ? Cue.ChargeHalf : rate <= 1.5f ? Cue.Charge :
                    rate <= 3 ? Cue.ChargeDouble : Cue.ChargeQuad;
                AudioClip clip = _clips[(int)cue];
                float pitch = Mathf.Clamp(clip.length*speed*TideGame.BasePace/shot.ChargeDuration,.2f,3f);
                Coil coil = null;
                foreach (var c in _coils)
                {
                    if (c.shot == shot) { coil = c; break; }
                    if (coil == null && c.shot == null) coil = c;
                }
                if (coil == null) continue;
                float u = Mathf.Clamp01(1 + shot.age / shot.ChargeDuration);
                float pan = shot.opening ? 0 : (shot.p.x - .5f)*1.12f;
                var v = coil.voice;
                var src = v.source;
                if (coil.shot != shot || src.clip != clip ||
                    (u < .94f && (!src.isPlaying || Mathf.Abs(src.time - u * clip.length) > .16f)))
                {
                    v.Start(clip,pitch,pan,u);
                    coil.shot = shot;
                }
                src.panStereo = pan;
                src.pitch = pitch;
                v.level = .206f;
                coil.seen = true;
            }
            foreach (var c in _coils)
            {
                if (c.shot == null || c.seen) continue;
                c.voice.Stop();
                c.shot = null;
            }
        }

        private void Arcs(float dt)
        {
            foreach (var a in _arcs)
            {
                var v = a.voice;
                bool hot = Time.unscaledTime < a.until;
                if (!hot && v.level == 0) continue;
                if (hot && !v.source.isPlaying)
                    v.Start(_clips[(int)Cue.Arcing], Range(.91f,1.08f),a.pan,Range(0,.8f));
                v.source.panStereo = Mathf.MoveTowards(v.source.panStereo, a.pan, dt*5);
                v.level = Mathf.MoveTowards(v.level,hot ? .061f : 0,dt*(hot ? 1.95f : .68f));
                if (v.level == 0) v.Stop();
            }
        }

        internal void Update(Battle battle, bool paused, float speed)
        {
            Music.Update(battle);
            if (_muted || _effectsGain == 0) return;
            float dt = Mathf.Min(Time.unscaledDeltaTime,.1f);
            if (battle != null && battle.winner >= 0) _finished = true;
            if (battle == null || paused || _finished) StopContinuous();
            else
            {
                Charges(battle,speed);
                Arcs(dt);
            }

            // Only secondary effects yield to a major hit. The upper bound
            // on simultaneous peaks leaves room for both music voices.
            float focus = Mathf.Clamp01((_focusUntil - Time.unscaledTime)*6);
            float board = 1-.78f*focus, skills = 1-.5f*focus;
            // Keep the sweep audible above pin chatter and older beams.
            foreach (var c in _coils)
                if (c.shot != null) { board *= .56f; skills *= .7f; break; }
            float sum = 0;
            float Active(Voice v)
            {
                if (v.level > 0 && !v.source.isPlaying) v.level = 0;
                return v.level;
            }
            foreach (var v in _table) sum += Active(v)*board;
            foreach (var v in _skills) sum += Active(v)*skills;
            foreach (var v in _impacts) sum += Active(v);
            foreach (var c in _coils) sum += c.voice.level;
            foreach (var a in _arcs) sum += a.voice.level*skills;
            float budget = Mathf.Min(1, .53f / Mathf.Max(.001f,sum));
            _mix = Mathf.Min(budget,_mix+dt*3);
            float gain = _effectsGain * _mix;
            void Apply(Voice v, float scale)
            {
                if (v.level > 0) v.source.volume = gain * scale * v.level;
            }
            foreach (var v in _table) Apply(v,board);
            foreach (var v in _skills) Apply(v,skills);
            foreach (var v in _impacts) Apply(v,1);
            foreach (var c in _coils) Apply(c.voice,1);
            foreach (var a in _arcs) Apply(a.voice,skills);
        }

        public void Dispose()
        {
            if (!_host) return;
            Silence();
            Music.Stop();
            if (Application.isPlaying) UnityEngine.Object.Destroy(_host);
            else UnityEngine.Object.DestroyImmediate(_host);
        }
    }
}
