using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Tide
{
    // Cell timestamps keep the lasting trails. Only heads, short highlights
    // and the sniper's individual spiral filaments need separate geometry.
    internal sealed class ParticleTrails : IDisposable
    {
        const int Resolution = 1536;
        internal const int History = 37;
        const float TailRatio = .56f;

        // One stroke is a tapered line segment. A negative radius denotes a round head.
        struct Stroke
        {
            public Vector4 ends, style;
        }

        sealed class Swarm
        {
            public Shot owner;
            public int team, cursor, count, stride;
            public float lastAge, updated;
            public bool[] alive;
            public readonly bool[] gathering = new bool[History];
            public Vector2[] points;

            public void Record(Shot s, Battle battle)
            {
                owner = s;
                if (stride != s.members.Length)
                {
                    stride = s.members.Length;
                    count = 0;
                    if (alive == null || alive.Length < History * stride)
                    {
                        alive = new bool[History * stride];
                        points = new Vector2[History * stride];
                    }
                }
                team = s.team;
                lastAge = s.age;
                updated = battle.time;
                cursor = (cursor + 1) % History;
                count = Mathf.Min(count + 1, History);
                gathering[cursor] = s.Charging;
                for (int i = 0; i < stride; ++i)
                {
                    int slot = cursor * stride + i;
                    alive[slot] = s.members[i].energy > 0;
                    points[slot] = s.members[i].p;
                }
            }
        }

        readonly List<Swarm> _swarms = new List<Swarm>(8);
        readonly BattleParticles _effects = new BattleParticles();
        readonly Stack<Swarm> _free = new Stack<Swarm>();
        readonly CommandBuffer _commands = new CommandBuffer { name = "StarTide particle trails" };
        readonly MaterialPropertyBlock _props = new MaterialPropertyBlock();
        readonly Material _material;
        readonly RenderTexture _surface;
        ComputeBuffer _gpu;
        Stroke[] _strokes = new Stroke[8192];
        int _count;
        int _renderedTick = -1;
        Battle _renderedBattle;
        BattleEffects _renderedEffects;
        float _renderedIntensity;

        public ParticleTrails()
        {
            var shader = Resources.Load<Shader>("ParticleTrails");
            if (!shader) throw new InvalidOperationException("Missing ParticleTrails shader");
            _material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            _surface = new RenderTexture(Resolution, Resolution, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear)
            {
                name = "StarTide projectiles", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp
            };
            _surface.Create();
        }

        public void Reset()
        {
            _renderedTick = -1;
            _renderedBattle = null;
            _renderedEffects = null;
            foreach (var swarm in _swarms)
            {
                swarm.owner = null;
                _free.Push(swarm);
            }
            _swarms.Clear();
        }

        public void Sample(Battle battle)
        {
            foreach (Shot s in battle.shots)
            {
                if (s.skill != Skill.Snipe) continue;
                Swarm swarm = null;
                foreach (var active in _swarms)
                {
                    if (active.owner == s && active.lastAge < s.age) { swarm = active; break; }
                }
                if (swarm == null)
                {
                    swarm = _free.Count > 0 ? _free.Pop() : new Swarm();
                    swarm.count = 0;
                    _swarms.Add(swarm);
                }
                swarm.Record(s, battle);
            }

            for (int i = _swarms.Count - 1; i >= 0; --i)
            {
                var swarm = _swarms[i];
                if (swarm.updated == battle.time) continue;
                swarm.owner = null;
                if (battle.time - swarm.updated < (History - 1) / 60f) continue;
                _swarms.RemoveAt(i);
                _free.Push(swarm);
            }
        }

        void Add(Vector2 a, Vector2 b, float color, float radius, float startAlpha, float endAlpha)
        {
            if (_count == _strokes.Length) Array.Resize(ref _strokes, _count * 2);
            _strokes[_count++] = new Stroke
            {
                ends = new Vector4(a.x, a.y, b.x, b.y),
                style = new Vector4(color, radius, startAlpha, endAlpha)
            };
        }

        void DrawSwarm(Swarm swarm, float now)
        {
            int stride = swarm.stride;
            float elapsed = (now - swarm.updated) * 60f;
            for (int k = swarm.count - 2; k >= 0; --k)
            {
                int newer = (swarm.cursor - k + History) % History;
                int older = (newer + History - 1) % History;
                float opacity = 1f - (elapsed + k) / (History - 1);
                if (opacity <= 0f) continue;
                float a = Mathf.Max(0, opacity - 1f / (History - 1));
                for (int i = 0; i < stride; ++i)
                {
                    if (!swarm.alive[newer * stride + i]) continue;
                    Vector2 oldPoint = swarm.points[older * stride + i];
                    Vector2 newPoint = swarm.points[newer * stride + i];
                    if ((newPoint - oldPoint).sqrMagnitude < 1e-10f) continue;
                    // Gathering happens above the field, before ownership changes.
                    float tint = (swarm.gathering[older] ? 8 : 4) + swarm.team + (i % 7) * .09f;
                    Add(oldPoint, newPoint, tint, Battle.SnipeRadius * TailRatio, .36f * a, .36f * opacity);
                }
            }
            if (swarm.owner == null) return;
            for (int i = 0; i < stride; ++i)
            {
                if (!swarm.alive[swarm.cursor * stride + i]) continue;
                Vector2 head = swarm.points[swarm.cursor * stride + i];
                Add(head, head, 4 + swarm.team + (i % 7) * .09f, -Battle.SnipeRadius, 1, 1);
            }
        }

        // The visible tip is the simulated pellet itself. Keep the highlight on
        // its current leg only. The field retains the path behind a reflection.
        void DrawGun(Shot s)
        {
            float tint = Mathf.Repeat(s.speed * 5932f, 1);
            float color = 12 + s.team + tint * .48f;
            float length = s.speed * Mathf.Min(s.legAge, .15f + .06f*tint);
            if (length > 0)
                Add(s.p - s.dir * length, s.p, color, s.radius * TailRatio, 0, .52f);
            Add(s.p, s.p, color, -s.radius, 1, 1);
        }

        void DrawLights(Battle battle)
        {
            foreach (var point in battle.lightPoints)
            {
                var home = battle.bases[point.team];
                float flight = point.age - point.delay;
                float alpha = Mathf.Clamp01(point.age * 8f);
                if (!home.alive) alpha *= .42f * Mathf.Clamp01(-flight * 4f);
                // A short, curved glimmer follows the dot across any territory.
                float tint = 16 + point.team;
                Vector2 p = point.Position(home.p);
                if (flight > 0)
                {
                    Vector2 mid = point.Position(home.p, .026f);
                    Add(point.Position(home.p, .064f), mid, tint, .00060f, 0, .27f);
                    Add(mid, p, tint, .00078f, .27f, .66f);
                }
                else alpha *= .77f + .18f * Mathf.Sin(8 * flight);
                Add(p, p, tint, -.00164f, 1, alpha);
            }
        }

        public Texture Composite(Battle battle, Texture background, ComputeBuffer cells)
        {
            // IMGUI often repaints the same tick twice at 1x, and continually
            // while paused. Reuse the composite until simulation or view changes.
            if (battle == _renderedBattle && battle.tick == _renderedTick &&
                battle.effects == _renderedEffects && (battle.effects?.Intensity ?? 1f) == _renderedIntensity &&
                _surface.IsCreated()) return _surface;
            _count = 0;
            DrawLights(battle);
            foreach (Shot s in battle.shots)
                if (s.skill == Skill.Gun) DrawGun(s);
            foreach (var end in battle.gunEnds)
            {
                float fade = 1 - (battle.tick - end.tick) / (float)Battle.GunFadeTicks;
                Add(end.point, end.point, 12 + end.team, -Battle.GunRadius, 1, fade * fade);
            }
            foreach (Wave w in battle.waves)
            {
                if (w.members == null) continue;
                for (int i = 0; i < w.members.Length; ++i)
                {
                    Shot particle = w.members[i];
                    if (particle.energy <= 0) continue;
                    float light = .86f + .14f * Mathf.Sin(17*w.radius + i*13.5f);
                    Add(particle.p, particle.p, w.team, -particle.radius*.92f, light, light);
                }
            }
            foreach (Swarm swarm in _swarms) DrawSwarm(swarm, battle.time);
            if (_effects.Prepare(battle) == 0 && _count == 0) return background;

            if (_count > 0 && (_gpu == null || _gpu.count < _count))
            {
                _gpu?.Release();
                _gpu = new ComputeBuffer(_strokes.Length, 32, ComputeBufferType.Structured);
            }
            if (_count != 0) _gpu.SetData(_strokes, 0, 0, _count);
            if (!_surface.IsCreated()) _surface.Create();
            _commands.Clear();
            _commands.Blit(background, _surface);
            _commands.SetRenderTarget(_surface);
            _props.Clear();
            _props.SetFloat("_PixelSize", 1f / Resolution);
            _props.SetInt("_GridSize", Battle.GridSize);
            if (_count > 0)
            {
                // Four owner bits per shooter. The same material may be reused
                // for a normal match immediately after an alliance match.
                int allies = 0;
                if (battle.lab != null)
                    for (int team = 0; team < 4; ++team)
                    for (int owner = 0; owner < 4; ++owner)
                        if (battle.Allied(team, owner)) allies |= 1 << (4 * team + owner);
                _props.SetInt("_TrailAllies", allies);
                _props.SetBuffer("_Strokes", _gpu);
                _props.SetBuffer("_Cells", cells);
                _commands.DrawProcedural(Matrix4x4.identity, _material, 0, MeshTopology.Triangles, 6, _count, _props);
            }
            _effects.Draw(_commands, _material, _props);
            Graphics.ExecuteCommandBuffer(_commands);
            _renderedTick = battle.tick;
            _renderedBattle = battle;
            _renderedEffects = battle.effects;
            _renderedIntensity = battle.effects?.Intensity ?? 1f;
            return _surface;
        }

        static void DestroyAsset(UnityEngine.Object asset)
        {
            if (Application.isPlaying) UnityEngine.Object.Destroy(asset);
            else UnityEngine.Object.DestroyImmediate(asset);
        }

        public void Dispose()
        {
            Reset();
            _commands.Release();
            _effects.Dispose();
            _gpu?.Release();
            _surface.Release();
            DestroyAsset(_surface);
            DestroyAsset(_material);
        }
    }
}
