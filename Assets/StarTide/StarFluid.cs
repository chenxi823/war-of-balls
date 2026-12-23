using System;
using UnityEngine;

namespace Tide
{
    public sealed class StarFluid : IDisposable
    {
        private const int MaxSplats = 128;
        private const int MaxRings = 16;
        private const int BufferStrideBytes = 32;
        private const int JacobiIterations = 12;
        private const float MaxDt = 0.067f;
        private const float FlowPeriod = 6.5f;

        private struct SplatData
        {
            public Vector4 p0; // xy = pos (top-left origin, y down), zw = velocity (uv/sec)
            public Vector4 p1; // x = radius, y = power, z = team (0..3), w = seed
        }

        private struct RingData
        {
            public Vector4 p0; // xy = center (top-left origin, y down), z = radius, w = power
            public Vector4 p1; // x = team (0..3), y = bandWidth, z = seed, w = unused
        }

        // Shader property IDs
        private static readonly int IdSimSize = Shader.PropertyToID("_SimSize");
        private static readonly int IdSimMax = Shader.PropertyToID("_SimMax");
        private static readonly int IdInvSimSize = Shader.PropertyToID("_InvSimSize");
        private static readonly int IdOutSize = Shader.PropertyToID("_OutSize");
        private static readonly int IdInvOutSize = Shader.PropertyToID("_InvOutSize");

        private static readonly int IdDt = Shader.PropertyToID("_Dt");
        private static readonly int IdTimeSec = Shader.PropertyToID("_TimeSec");
        private static readonly int IdFlowPeriod = Shader.PropertyToID("_FlowPeriod");
        private static readonly int IdResetFlowA = Shader.PropertyToID("_ResetFlowA");
        private static readonly int IdResetFlowB = Shader.PropertyToID("_ResetFlowB");

        private static readonly int IdVorticityStrength = Shader.PropertyToID("_VorticityStrength");
        private static readonly int IdVelDamping = Shader.PropertyToID("_VelDamping");
        private static readonly int IdCurlTurbStrength = Shader.PropertyToID("_CurlTurbStrength");
        private static readonly int IdMaxSpeed = Shader.PropertyToID("_MaxSpeed");
        private static readonly int IdPressureWarmStart = Shader.PropertyToID("_PressureWarmStart");
        private static readonly int IdDyeDecay = Shader.PropertyToID("_DyeDecay");
        private static readonly int IdCompRate = Shader.PropertyToID("_CompRate");
        private static readonly int IdFrontSpeed = Shader.PropertyToID("_FrontSpeed");

        private static readonly int IdSplatCount = Shader.PropertyToID("_SplatCount");
        private static readonly int IdSplats = Shader.PropertyToID("_Splats");
        private static readonly int IdRingCount = Shader.PropertyToID("_RingCount");
        private static readonly int IdRings = Shader.PropertyToID("_Rings");
        private static readonly int IdConquerTeam = Shader.PropertyToID("_ConquerTeam");
        private static readonly int IdConquerProgress = Shader.PropertyToID("_ConquerProgress");

        private static readonly int IdVelRead = Shader.PropertyToID("_VelRead");
        private static readonly int IdVelWrite = Shader.PropertyToID("_VelWrite");
        private static readonly int IdDivRead = Shader.PropertyToID("_DivRead");
        private static readonly int IdDivWrite = Shader.PropertyToID("_DivWrite");
        private static readonly int IdPressureRead = Shader.PropertyToID("_PressureRead");
        private static readonly int IdPressureWrite = Shader.PropertyToID("_PressureWrite");
        private static readonly int IdDyeRead = Shader.PropertyToID("_DyeRead");
        private static readonly int IdDyeWrite = Shader.PropertyToID("_DyeWrite");
        private static readonly int IdAuxRead = Shader.PropertyToID("_AuxRead");
        private static readonly int IdAuxWrite = Shader.PropertyToID("_AuxWrite");
        private static readonly int IdFlowRead = Shader.PropertyToID("_FlowRead");
        private static readonly int IdFlowWrite = Shader.PropertyToID("_FlowWrite");
        private static readonly int IdImageWrite = Shader.PropertyToID("_ImageWrite");

        private readonly int _outSize;
        private readonly int _simSize;
        private readonly int _simGroups8;
        private readonly int _simGroups16;
        private readonly int _outGroups8;

        private ComputeShader _cs;
        private readonly int _kClearSim;
        private readonly int _kSplat;
        private readonly int _kAdvectVel;
        private readonly int _kCurl;
        private readonly int _kVorticity;
        private readonly int _kDivergence;
        private readonly int _kJacobi;
        private readonly int _kProject;
        private readonly int _kAdvectDyeAuxFlow;
        private readonly int _kRender;

        private RenderTexture _velA;
        private RenderTexture _velB;
        private RenderTexture _div;
        private RenderTexture _pressureA;
        private RenderTexture _pressureB;
        private RenderTexture _dyeA;
        private RenderTexture _dyeB;
        private RenderTexture _auxA;
        private RenderTexture _auxB;
        private RenderTexture _flowA;
        private RenderTexture _flowB;
        private RenderTexture _image;

        private ComputeBuffer _splatBuffer;
        private readonly SplatData[] _splats;
        private int _splatCount;

        private ComputeBuffer _ringBuffer;
        private readonly RingData[] _rings;
        private int _ringCount;

        private int _conquerTeam;
        private float _conquerProgress;

        private uint _seedCounter;
        private float _lastTime;
        private int _lastPeriodA;
        private int _lastPeriodB;
        private bool _hasPeriodState;
        private bool _disposed;

        public RenderTexture Image => _image;

        public StarFluid(int size = 1024)
        {
            _outSize = Mathf.Clamp(size, 64, 4096);
            int targetSim = Mathf.Min(512, _outSize);
            targetSim = Mathf.Clamp(((targetSim + 15) / 16) * 16, 64, 512);
            _simSize = targetSim;

            _simGroups8 = (_simSize + 7) / 8;
            _simGroups16 = (_simSize + 15) / 16;
            _outGroups8 = (_outSize + 7) / 8;

            ComputeShader asset = Resources.Load<ComputeShader>("StarFluid");
            if (asset == null)
                throw new InvalidOperationException("StarFluid: failed to load Resources/StarFluid.compute.");

            _cs = UnityEngine.Object.Instantiate(asset);

            _kClearSim = _cs.FindKernel("ClearSim");
            _kSplat = _cs.FindKernel("Splat");
            _kAdvectVel = _cs.FindKernel("AdvectVel");
            _kCurl = _cs.FindKernel("Curl");
            _kVorticity = _cs.FindKernel("Vorticity");
            _kDivergence = _cs.FindKernel("Divergence");
            _kJacobi = _cs.FindKernel("Jacobi");
            _kProject = _cs.FindKernel("Project");
            _kAdvectDyeAuxFlow = _cs.FindKernel("AdvectDyeAuxFlow");
            _kRender = _cs.FindKernel("Render");

            _velA = CreateRT(_simSize, "StarFluid_VelA");
            _velB = CreateRT(_simSize, "StarFluid_VelB");
            _div = CreateRT(_simSize, "StarFluid_Div");
            _pressureA = CreateRT(_simSize, "StarFluid_PressureA");
            _pressureB = CreateRT(_simSize, "StarFluid_PressureB");
            _dyeA = CreateRT(_simSize, "StarFluid_DyeA");
            _dyeB = CreateRT(_simSize, "StarFluid_DyeB");
            _auxA = CreateRT(_simSize, "StarFluid_AuxA");
            _auxB = CreateRT(_simSize, "StarFluid_AuxB");
            _flowA = CreateRT(_simSize, "StarFluid_FlowA");
            _flowB = CreateRT(_simSize, "StarFluid_FlowB");
            _image = CreateRT(_outSize, "StarFluid_Image");

            _splats = new SplatData[MaxSplats];
            _splatBuffer = new ComputeBuffer(MaxSplats, BufferStrideBytes, ComputeBufferType.Structured);

            _rings = new RingData[MaxRings];
            _ringBuffer = new ComputeBuffer(MaxRings, BufferStrideBytes, ComputeBufferType.Structured);

            // Push invariant parameters once — tuned for calm, cohesive silk fronts
            _cs.SetInt(IdSimSize, _simSize);
            _cs.SetInt(IdSimMax, _simSize - 1);
            _cs.SetFloat(IdInvSimSize, 1.0f / _simSize);
            _cs.SetInt(IdOutSize, _outSize);
            _cs.SetFloat(IdInvOutSize, 1.0f / _outSize);
            _cs.SetFloat(IdFlowPeriod, FlowPeriod);

            _cs.SetFloat(IdVorticityStrength, 0.55f);
            _cs.SetFloat(IdVelDamping, 0.58f);
            _cs.SetFloat(IdCurlTurbStrength, 0.038f);
            _cs.SetFloat(IdMaxSpeed, 1.15f);
            _cs.SetFloat(IdPressureWarmStart, 0.72f);
            _cs.SetFloat(IdDyeDecay, 0.0012f);
            _cs.SetFloat(IdCompRate, 7.5f);
            _cs.SetFloat(IdFrontSpeed, 0.015f);

            Reset();
        }

        public void Reset()
        {
            if (_disposed)
                return;

            _seedCounter = 0;
            _splatCount = 0;
            _ringCount = 0;
            _conquerTeam = 0;
            _conquerProgress = 0f;
            _lastTime = 0f;
            _lastPeriodA = 0;
            _lastPeriodB = 0;
            _hasPeriodState = false;

            _cs.SetFloat(IdTimeSec, 0f);
            _cs.SetFloat(IdDt, 0f);

            _cs.SetTexture(_kClearSim, IdVelWrite, _velA);
            _cs.SetTexture(_kClearSim, IdDivWrite, _div);
            _cs.SetTexture(_kClearSim, IdPressureWrite, _pressureA);
            _cs.SetTexture(_kClearSim, IdDyeWrite, _dyeA);
            _cs.SetTexture(_kClearSim, IdAuxWrite, _auxA);
            _cs.SetTexture(_kClearSim, IdFlowWrite, _flowA);
            _cs.Dispatch(_kClearSim, _simGroups8, _simGroups8, 1);

            _cs.SetTexture(_kClearSim, IdVelWrite, _velB);
            _cs.SetTexture(_kClearSim, IdDivWrite, _div);
            _cs.SetTexture(_kClearSim, IdPressureWrite, _pressureB);
            _cs.SetTexture(_kClearSim, IdDyeWrite, _dyeB);
            _cs.SetTexture(_kClearSim, IdAuxWrite, _auxB);
            _cs.SetTexture(_kClearSim, IdFlowWrite, _flowB);
            _cs.Dispatch(_kClearSim, _simGroups8, _simGroups8, 1);

            DispatchRender();
        }

        public void Add(int team, Vector2 p, Vector2 velocity, float radius, float power)
        {
            if (_disposed || _splatCount >= MaxSplats)
                return;
            if ((uint)team >= 4u)
                return;
            if (!IsFinite(p.x) || !IsFinite(p.y) || !IsFinite(velocity.x) || !IsFinite(velocity.y) ||
                !IsFinite(radius) || !IsFinite(power))
                return;
            if (radius <= 0f)
                return;

            float clampedRadius = Mathf.Clamp(radius, 0.002f, 0.35f);
            float clampedPower = Mathf.Clamp01(power);

            float vx = velocity.x;
            float vy = velocity.y;
            float speedSq = vx * vx + vy * vy;
            if (clampedPower <= 0f && speedSq <= 1e-6f)
                return;

            const float maxAddSpeed = 1.6f;
            if (speedSq > maxAddSpeed * maxAddSpeed)
            {
                float s = maxAddSpeed / Mathf.Sqrt(speedSq);
                vx *= s;
                vy *= s;
            }

            _seedCounter++;
            float seed = (_seedCounter * 0.61803398875f) % 1.0f;

            _splats[_splatCount] = new SplatData
            {
                p0 = new Vector4(p.x, p.y, vx, vy),
                p1 = new Vector4(clampedRadius, clampedPower, team, seed)
            };
            _splatCount++;
        }

        public void Ring(int team, Vector2 p, float radius, float power)
        {
            if (_disposed || _ringCount >= MaxRings)
                return;
            if ((uint)team >= 4u)
                return;
            if (!IsFinite(p.x) || !IsFinite(p.y) || !IsFinite(radius) || !IsFinite(power))
                return;
            if (radius < 0f || radius > 1.55f)
                return;

            float clampedPower = Mathf.Clamp01(power);
            if (clampedPower <= 0f)
                return;

            _seedCounter++;
            float seed = (_seedCounter * 0.754877666f) % 1.0f;
            float bandWidth = Mathf.Lerp(0.026f, 0.048f, clampedPower);

            _rings[_ringCount] = new RingData
            {
                p0 = new Vector4(p.x, p.y, radius, clampedPower),
                p1 = new Vector4(team, bandWidth, seed, 0f)
            };
            _ringCount++;
        }

        public void Conquer(int team, float progress)
        {
            if (_disposed || (uint)team >= 4u || !IsFinite(progress))
                return;

            float clamped = Mathf.Clamp01(progress);
            if (clamped <= 0f)
                return;

            _conquerTeam = team;
            _conquerProgress = clamped;
        }

        public void Step(float dt, float time)
        {
            if (_disposed)
                return;

            if (!IsFinite(dt))
                dt = 0f;
            if (!IsFinite(time))
                time = _lastTime;

            float clampedDt = Mathf.Clamp(dt, 0f, MaxDt);
            _lastTime = time;

            int periodA = Mathf.FloorToInt(time / FlowPeriod);
            int periodB = Mathf.FloorToInt(time / FlowPeriod + 0.5f);
            int resetFlowA = 0;
            int resetFlowB = 0;
            if (!_hasPeriodState)
            {
                _hasPeriodState = true;
                _lastPeriodA = periodA;
                _lastPeriodB = periodB;
            }
            else
            {
                if (periodA != _lastPeriodA)
                {
                    resetFlowA = 1;
                    _lastPeriodA = periodA;
                }
                if (periodB != _lastPeriodB)
                {
                    resetFlowB = 1;
                    _lastPeriodB = periodB;
                }
            }

            _cs.SetFloat(IdDt, clampedDt);
            _cs.SetFloat(IdTimeSec, time);
            _cs.SetInt(IdResetFlowA, resetFlowA);
            _cs.SetInt(IdResetFlowB, resetFlowB);

            // 1. Apply queued splats, rings, and optional conquer flood (consumed/cleared unconditionally)
            int splatCount = _splatCount;
            int ringCount = _ringCount;
            int conquerTeam = _conquerTeam;
            float conquerProgress = _conquerProgress;
            _splatCount = 0;
            _ringCount = 0;
            _conquerProgress = 0f;

            if (splatCount > 0 || ringCount > 0 || conquerProgress > 0f)
            {
                if (splatCount > 0)
                    _splatBuffer.SetData(_splats, 0, 0, splatCount);
                if (ringCount > 0)
                    _ringBuffer.SetData(_rings, 0, 0, ringCount);

                _cs.SetInt(IdSplatCount, splatCount);
                _cs.SetInt(IdRingCount, ringCount);
                _cs.SetInt(IdConquerTeam, conquerTeam);
                _cs.SetFloat(IdConquerProgress, conquerProgress);
                _cs.SetBuffer(_kSplat, IdSplats, _splatBuffer);
                _cs.SetBuffer(_kSplat, IdRings, _ringBuffer);
                _cs.SetTexture(_kSplat, IdVelRead, _velA);
                _cs.SetTexture(_kSplat, IdDyeRead, _dyeA);
                _cs.SetTexture(_kSplat, IdAuxRead, _auxA);
                _cs.SetTexture(_kSplat, IdVelWrite, _velB);
                _cs.SetTexture(_kSplat, IdDyeWrite, _dyeB);
                _cs.SetTexture(_kSplat, IdAuxWrite, _auxB);
                _cs.Dispatch(_kSplat, _simGroups16, _simGroups16, 1);

                Swap(ref _velA, ref _velB);
                Swap(ref _dyeA, ref _dyeB);
                Swap(ref _auxA, ref _auxB);
            }

            if (clampedDt > 1e-6f)
            {
                // 2. Self-advect velocity + damping + broad gentle curl swirl inside active dye
                _cs.SetTexture(_kAdvectVel, IdVelRead, _velA);
                _cs.SetTexture(_kAdvectVel, IdDyeRead, _dyeA);
                _cs.SetTexture(_kAdvectVel, IdVelWrite, _velB);
                _cs.Dispatch(_kAdvectVel, _simGroups8, _simGroups8, 1);
                Swap(ref _velA, ref _velB);

                // 3. Curl -> _div.y
                _cs.SetTexture(_kCurl, IdVelRead, _velA);
                _cs.SetTexture(_kCurl, IdDivWrite, _div);
                _cs.Dispatch(_kCurl, _simGroups8, _simGroups8, 1);

                // 4. Gentle vorticity confinement
                _cs.SetTexture(_kVorticity, IdVelRead, _velA);
                _cs.SetTexture(_kVorticity, IdDivRead, _div);
                _cs.SetTexture(_kVorticity, IdVelWrite, _velB);
                _cs.Dispatch(_kVorticity, _simGroups8, _simGroups8, 1);
                Swap(ref _velA, ref _velB);

                // 5. Divergence -> _div.x & warm-start pressure
                _cs.SetTexture(_kDivergence, IdVelRead, _velA);
                _cs.SetTexture(_kDivergence, IdPressureRead, _pressureA);
                _cs.SetTexture(_kDivergence, IdDivWrite, _div);
                _cs.SetTexture(_kDivergence, IdPressureWrite, _pressureB);
                _cs.Dispatch(_kDivergence, _simGroups8, _simGroups8, 1);
                Swap(ref _pressureA, ref _pressureB);

                // 6. Pressure Poisson Jacobi iterations
                for (int i = 0; i < JacobiIterations; i++)
                {
                    _cs.SetTexture(_kJacobi, IdDivRead, _div);
                    _cs.SetTexture(_kJacobi, IdPressureRead, _pressureA);
                    _cs.SetTexture(_kJacobi, IdPressureWrite, _pressureB);
                    _cs.Dispatch(_kJacobi, _simGroups8, _simGroups8, 1);
                    Swap(ref _pressureA, ref _pressureB);
                }

                // 7. Subtract pressure gradient & enforce wall slip bounds
                _cs.SetTexture(_kProject, IdVelRead, _velA);
                _cs.SetTexture(_kProject, IdPressureRead, _pressureA);
                _cs.SetTexture(_kProject, IdVelWrite, _velB);
                _cs.Dispatch(_kProject, _simGroups8, _simGroups8, 1);
                Swap(ref _velA, ref _velB);

                // 8. Advect dye (continuity + cardinal front growth + competition + slow decay) + aux + flow
                _cs.SetTexture(_kAdvectDyeAuxFlow, IdVelRead, _velA);
                _cs.SetTexture(_kAdvectDyeAuxFlow, IdDyeRead, _dyeA);
                _cs.SetTexture(_kAdvectDyeAuxFlow, IdAuxRead, _auxA);
                _cs.SetTexture(_kAdvectDyeAuxFlow, IdFlowRead, _flowA);
                _cs.SetTexture(_kAdvectDyeAuxFlow, IdDyeWrite, _dyeB);
                _cs.SetTexture(_kAdvectDyeAuxFlow, IdAuxWrite, _auxB);
                _cs.SetTexture(_kAdvectDyeAuxFlow, IdFlowWrite, _flowB);
                _cs.Dispatch(_kAdvectDyeAuxFlow, _simGroups8, _simGroups8, 1);
                Swap(ref _dyeA, ref _dyeB);
                Swap(ref _auxA, ref _auxB);
                Swap(ref _flowA, ref _flowB);
            }

            // 9. Render deep rich silk-smoke plasma + starfield (y-reversed for GUI.DrawTexture)
            DispatchRender();
        }

        private void DispatchRender()
        {
            _cs.SetTexture(_kRender, IdDyeRead, _dyeA);
            _cs.SetTexture(_kRender, IdAuxRead, _auxA);
            _cs.SetTexture(_kRender, IdFlowRead, _flowA);
            _cs.SetTexture(_kRender, IdVelRead, _velA);
            _cs.SetTexture(_kRender, IdImageWrite, _image);
            _cs.Dispatch(_kRender, _outGroups8, _outGroups8, 1);
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;

            ReleaseRT(ref _velA);
            ReleaseRT(ref _velB);
            ReleaseRT(ref _div);
            ReleaseRT(ref _pressureA);
            ReleaseRT(ref _pressureB);
            ReleaseRT(ref _dyeA);
            ReleaseRT(ref _dyeB);
            ReleaseRT(ref _auxA);
            ReleaseRT(ref _auxB);
            ReleaseRT(ref _flowA);
            ReleaseRT(ref _flowB);
            ReleaseRT(ref _image);

            if (_splatBuffer != null)
            {
                _splatBuffer.Release();
                _splatBuffer = null;
            }

            if (_ringBuffer != null)
            {
                _ringBuffer.Release();
                _ringBuffer = null;
            }

            if (_cs != null)
            {
                DestroyObj(_cs);
                _cs = null;
            }
        }

        private static RenderTexture CreateRT(int size, string rtName)
        {
            var rt = new RenderTexture(size, size, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear)
            {
                name = rtName,
                enableRandomWrite = true,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                useMipMap = false,
                autoGenerateMips = false,
                anisoLevel = 0
            };
            rt.Create();
            return rt;
        }

        private static void ReleaseRT(ref RenderTexture rt)
        {
            if (rt == null)
                return;
            rt.Release();
            DestroyObj(rt);
            rt = null;
        }

        private static void DestroyObj(UnityEngine.Object obj)
        {
            if (Application.isPlaying)
                UnityEngine.Object.Destroy(obj);
            else
                UnityEngine.Object.DestroyImmediate(obj);
        }

        private static void Swap(ref RenderTexture a, ref RenderTexture b)
        {
            RenderTexture t = a;
            a = b;
            b = t;
        }

        private static bool IsFinite(float v)
        {
            return !float.IsNaN(v) && !float.IsInfinity(v);
        }
    }
}
