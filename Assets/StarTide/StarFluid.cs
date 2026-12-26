using System;
using UnityEngine;

namespace Tide
{
    // Stateless view of the battle grid. One texel maps to exactly one cell.
    // Replays and fast-forward can render the last tick directly.
    public sealed class StarFluid : IDisposable
    {
        const int Size = Battle.GridSize;
        const int Groups = (Size + 7) / 8;
        const int HaloSize = Size / 4, HaloGroups = (HaloSize + 7) / 8;
        readonly ComputeShader _shader;
        readonly ComputeBuffer _cells;
        ComputeBuffer _trailOffsets;
        readonly Vector4[] _guards = new Vector4[4], _targets = new Vector4[4];
        internal ComputeBuffer Cells => _cells;
        readonly RenderTexture _horizontal, _coverage, _image, _zones, _edgeA, _edgeB;
        readonly int _reduce, _blurX, _blurY, _seed, _jump, _render;
        Battle _lastBattle;
        int _lastTick = -1;
        bool _disposed;

        public StarFluid()
        {
            var asset = Resources.Load<ComputeShader>("StarFluid");
            if (!asset) throw new InvalidOperationException("Missing StarFluid.compute");
            _shader = UnityEngine.Object.Instantiate(asset);
            _reduce = _shader.FindKernel("Reduce");
            _blurX = _shader.FindKernel("BlurX");
            _blurY = _shader.FindKernel("BlurY");
            _seed = _shader.FindKernel("SeedBoundary");
            _jump = _shader.FindKernel("Jump");
            _render = _shader.FindKernel("Render");
            _shader.SetTexture(_render, "_Sky", Resources.Load<Texture2D>("EclipseSky"));
            _shader.SetInt("_Size", Size);
            _shader.SetVector("_TrailSeconds", new Vector4(Battle.ShortTrail, Battle.StormTrail, Battle.OrbTrail, 0));

            _cells = new ComputeBuffer(Size * Size, sizeof(uint), ComputeBufferType.Structured);
            _horizontal = Surface("StarTide horizontal coverage", HaloSize);
            _coverage = Surface("StarTide local coverage", HaloSize);
            _zones = Surface("StarTide land weights", HaloSize);
            _edgeA = Surface("StarTide edge sites", HaloSize);
            _edgeB = Surface("StarTide nearest sites", HaloSize);
            _image = Surface("StarTide territory");
        }

        public Texture Render(Battle battle)
        {
            if (_disposed || battle == null) return null;
            if (battle == _lastBattle && battle.tick == _lastTick && _image.IsCreated())
                return _image;

            // Unity can discard render surfaces on a display mode change.
            if (!_horizontal.IsCreated()) _horizontal.Create();
            if (!_coverage.IsCreated()) _coverage.Create();
            if (!_zones.IsCreated()) _zones.Create();
            if (!_edgeA.IsCreated()) _edgeA.Create();
            if (!_edgeB.IsCreated()) _edgeB.Create();
            if (!_image.IsCreated()) _image.Create();
            _cells.SetData(battle.cells);
            foreach (var b in battle.bases)
            {
                int t = b.team;
                bool active = b.alive && battle.winner == -1;
                _guards[t] = new Vector4(b.p.x * Size, b.p.y * Size, active ? b.DefenseGridRadiusSq : -1, 0);
                int i = b.defenseCell;
                _targets[t] = active && i >= 0
                    ? new Vector4(i % Size + .5f, i / Size + .5f, battle.cells[i] & 7u, 0)
                    : Vector4.zero;
            }
            _shader.SetVectorArray("_Guards", _guards);
            _shader.SetVectorArray("_Targets", _targets);
            _shader.SetInt("_Tick", battle.tick);
            _shader.SetInt("_Collecting", battle.CollectingLights && battle.winner < 0 ? 1 : 0);
            _shader.SetBuffer(_reduce, "_Cells", _cells);
            _shader.SetTexture(_reduce, "_Output", _coverage);
            _shader.Dispatch(_reduce, HaloGroups, HaloGroups, 1);
            _shader.SetTexture(_blurX, "_Coverage", _coverage);
            _shader.SetTexture(_blurX, "_Output", _horizontal);
            _shader.Dispatch(_blurX, HaloGroups, HaloGroups, 1);
            _shader.SetTexture(_blurY, "_Coverage", _horizontal);
            _shader.SetTexture(_blurY, "_Original", _coverage);
            _shader.SetTexture(_blurY, "_Output", _zones);
            _shader.Dispatch(_blurY, HaloGroups, HaloGroups, 1);
            // Find distances to the visible front at quarter resolution. Only
            // the shading uses these weights, never collision or scoring.
            _shader.SetTexture(_seed, "_Zones", _zones);
            _shader.SetTexture(_seed, "_Output", _edgeA);
            _shader.Dispatch(_seed, HaloGroups, HaloGroups, 1);
            var src = _edgeA;
            var dst = _edgeB;
            for (int stride = 32; stride >= 1; stride >>= 1)
            {
                _shader.SetInt("_Stride", stride);
                _shader.SetTexture(_jump, "_Sites", src);
                _shader.SetTexture(_jump, "_Output", dst);
                _shader.Dispatch(_jump, HaloGroups, HaloGroups, 1);
                (src, dst) = (dst, src);
            }
            _shader.SetTexture(_render, "_Sites", src);
            _shader.SetBuffer(_render, "_Cells", _cells);
            var offsets = battle.TrailOffsets;
            if (offsets != null)
            {
                _trailOffsets ??= new ComputeBuffer(offsets.Length, sizeof(uint), ComputeBufferType.Structured);
                _trailOffsets.SetData(offsets);
            }
            // Unity requires a bound buffer even when the kernel skips reads.
            _shader.SetInt("_HasTrailOffsets", offsets == null ? 0 : 1);
            _shader.SetBuffer(_render, "_TrailOffsets", offsets == null ? _cells : _trailOffsets);
            _shader.SetTexture(_render, "_Zones", _zones);
            _shader.SetTexture(_render, "_Output", _image);
            _shader.Dispatch(_render, Groups, Groups, 1);

            _lastBattle = battle;
            _lastTick = battle.tick;
            return _image;
        }

        static RenderTexture Surface(string name, int size = Size)
        {
            return new RenderTexture(size, size, 0, size == Size ? RenderTextureFormat.ARGB32 : RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
            {
                name = name, enableRandomWrite = true,
                filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp
            };
        }

        internal void Reset()
        {
            _lastBattle = null;
            _lastTick = -1;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Reset();
            _cells.Release();
            _trailOffsets?.Release();
            DestroyAsset(_horizontal);
            DestroyAsset(_coverage);
            DestroyAsset(_zones);
            DestroyAsset(_edgeA);
            DestroyAsset(_edgeB);
            DestroyAsset(_image);
            DestroyAsset(_shader);
        }

        static void DestroyAsset(UnityEngine.Object asset)
        {
            if (asset is RenderTexture rt) rt.Release();
            if (Application.isPlaying) UnityEngine.Object.Destroy(asset);
            else UnityEngine.Object.DestroyImmediate(asset);
        }
    }
}
