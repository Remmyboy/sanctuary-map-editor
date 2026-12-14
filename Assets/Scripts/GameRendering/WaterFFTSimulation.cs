// Copied unchanged from the game (Assets/Scripts/EM/Map/Water/WaterFFTSimulation.cs).
// The simulation runs in game metres; the editor's 1/10 world scale is
// applied on the water material instead (see SanctuaryHdrpWater).
using System;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace EM.Map
{
    /// <summary>
    /// Owns all GPU resources. Two packed complex fields per cascade share the same row/column FFT.
    /// The public water textures remain nine ordinary Texture2D resources.
    /// </summary>
    internal sealed class WaterFFTSimulation : IDisposable
    {
        internal const int CascadeCount = 3;
        internal const int MinimumResolution = 64;
        internal const int MaximumResolution = 1024;

        private readonly RenderTexture[] displacement = new RenderTexture[CascadeCount];
        private readonly RenderTexture[] derivatives = new RenderTexture[CascadeCount];
        private readonly RenderTexture[] turbulence = new RenderTexture[CascadeCount];
        private readonly int[] mergeKernels = new int[CascadeCount];
        private readonly int groups;
        private ComputeShader shader;
        private GraphicsBuffer twiddles;
        private CommandBuffer commands;
        private RenderTexture initialSpectrum;
        private RenderTexture waveData;
        private RenderTexture packedFields;
        private int initializeKernel;
        private int conjugateKernel;
        private int evolveKernel;
        private int horizontalKernel;
        private int verticalKernel;
        private Vector3 lengthScales;

        internal int Resolution { get; }
        internal ComputeShader SourceShader { get; }
        internal Texture2D NoiseTexture { get; }
        internal int NoiseSeed { get; }

        /// <summary>Allocates resources once and binds immutable kernel inputs on a private shader instance.</summary>
        internal WaterFFTSimulation(int resolution, ComputeShader source, Texture2D noise, int seed)
        {
            ValidateSupport(resolution, source, noise);
            Resolution = resolution;
            SourceShader = source;
            NoiseTexture = noise;
            NoiseSeed = seed;
            groups = (resolution + 7) / 8;

            try
            {
                shader = Object.Instantiate(source);
                shader.name = source.name + " (Water FFT instance)";
                shader.hideFlags = HideFlags.HideAndDontSave;
                commands = new CommandBuffer { name = "Water FFT" };
                FindKernels();
                AllocateTextures();
                CreateTwiddles();
                BindKernelResources();
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        /// <summary>Rebuilds only the initial spectrum. Called on settings changes, never unconditionally per frame.</summary>
        internal void UpdateSpectrum(WaterFFTSettings settings, Vector3 lengths)
        {
            settings.Validate();
            ValidateLengths(lengths);
            double maximumWaveNumber = Math.PI * Resolution * Math.Sqrt(2.0) / lengths.z;
            if (Math.Sqrt(settings.gravity * maximumWaveNumber) > 65504.0)
                throw new ArgumentException("Gravity and cascade lengths exceed the range of the half-precision wave-data texture.");
            lengthScales = lengths;
            settings.local.GetShaderParameters(settings.gravity, out Vector4 localDirection, out Vector4 localEnergy);
            settings.swell.GetShaderParameters(settings.gravity, out Vector4 swellDirection, out Vector4 swellEnergy);
            float boundary1 = 2f * Mathf.PI / lengths.y * 6f;
            float boundary2 = 2f * Mathf.PI / lengths.z * 6f;

            commands.Clear();
            commands.SetComputeFloatParam(shader, ShaderProperty.Gravity, settings.gravity);
            commands.SetComputeFloatParam(shader, ShaderProperty.Depth, settings.depth);
            commands.SetComputeFloatParam(shader, ShaderProperty.Lambda, Mathf.Clamp01(settings.horizontalDisplacement));
            commands.SetComputeVectorParam(shader, ShaderProperty.LocalDirection, localDirection);
            commands.SetComputeVectorParam(shader, ShaderProperty.LocalEnergy, localEnergy);
            commands.SetComputeVectorParam(shader, ShaderProperty.SwellDirection, swellDirection);
            commands.SetComputeVectorParam(shader, ShaderProperty.SwellEnergy, swellEnergy);
            commands.SetComputeVectorParam(shader, ShaderProperty.Cascade0, new Vector4(lengths.x, 0.0001f, boundary1, 0f));
            commands.SetComputeVectorParam(shader, ShaderProperty.Cascade1, new Vector4(lengths.y, boundary1, boundary2, 0f));
            commands.SetComputeVectorParam(shader, ShaderProperty.Cascade2, new Vector4(lengths.z, boundary2, 9999f, 0f));
            commands.DispatchCompute(shader, initializeKernel, groups, groups, CascadeCount);
            commands.DispatchCompute(shader, conjugateKernel, groups, groups, CascadeCount);
            Graphics.ExecuteCommandBuffer(commands);
        }

        /// <summary>Runs six compute dispatches for all cascades and generates the original derivative/foam mipmaps.</summary>
        internal void Evaluate(float time, float deltaTime, bool resetHistory)
        {
            commands.Clear();
            commands.BeginSample("Water FFT simulation");
            commands.SetComputeVectorParam(shader, ShaderProperty.Frame, new Vector4(time, deltaTime, resetHistory ? 1f : 0f, 0f));
            commands.DispatchCompute(shader, evolveKernel, groups, groups, CascadeCount);
            commands.DispatchCompute(shader, horizontalKernel, Resolution, CascadeCount * 2, 1);
            commands.DispatchCompute(shader, verticalKernel, Resolution, CascadeCount * 2, 1);
            for (int i = 0; i < CascadeCount; i++)
                commands.DispatchCompute(shader, mergeKernels[i], groups, groups, 1);
            for (int i = 0; i < CascadeCount; i++)
            {
                commands.GenerateMips(derivatives[i]);
                commands.GenerateMips(turbulence[i]);
            }
            commands.EndSample("Water FFT simulation");
            Graphics.ExecuteCommandBuffer(commands);
        }

        /// <summary>Publishes textures only after their first valid frame. Names match the original Shader Graph contract.</summary>
        internal void PublishGlobals()
        {
            for (int i = 0; i < CascadeCount; i++)
            {
                Shader.SetGlobalTexture(ShaderProperty.DisplacementGlobals[i], displacement[i]);
                Shader.SetGlobalTexture(ShaderProperty.DerivativesGlobals[i], derivatives[i]);
                Shader.SetGlobalTexture(ShaderProperty.TurbulenceGlobals[i], turbulence[i]);
            }
            Shader.SetGlobalFloat(ShaderProperty.LengthGlobals[0], lengthScales.x);
            Shader.SetGlobalFloat(ShaderProperty.LengthGlobals[1], lengthScales.y);
            Shader.SetGlobalFloat(ShaderProperty.LengthGlobals[2], lengthScales.z);
            Shader.SetGlobalFloat(ShaderProperty.Valid, 1f);
        }

        /// <summary>Removes references to released textures and provides flat-water defaults.</summary>
        internal static void ClearGlobals()
        {
            Shader.SetGlobalFloat(ShaderProperty.Valid, 0f);
            for (int i = 0; i < CascadeCount; i++)
            {
                Shader.SetGlobalTexture(ShaderProperty.DisplacementGlobals[i], Texture2D.blackTexture);
                Shader.SetGlobalTexture(ShaderProperty.DerivativesGlobals[i], Texture2D.blackTexture);
                Shader.SetGlobalTexture(ShaderProperty.TurbulenceGlobals[i], Texture2D.whiteTexture);
                Shader.SetGlobalFloat(ShaderProperty.LengthGlobals[i], 1f);
            }
        }

        internal RenderTexture GetDisplacement(int cascade) => displacement[ValidateCascade(cascade)];
        internal RenderTexture GetDerivatives(int cascade) => derivatives[ValidateCascade(cascade)];
        internal RenderTexture GetTurbulence(int cascade) => turbulence[ValidateCascade(cascade)];

        /// <summary>Used periodically to recover from a lost graphics device or externally released render textures.</summary>
        internal bool HasValidResources()
        {
            if (!IsCreated(initialSpectrum) || !IsCreated(waveData) || !IsCreated(packedFields))
                return false;
            for (int i = 0; i < CascadeCount; i++)
                if (!IsCreated(displacement[i]) || !IsCreated(derivatives[i]) || !IsCreated(turbulence[i]))
                    return false;
            return twiddles != null && twiddles.IsValid();
        }

        /// <summary>Releases GPU allocations and Unity objects. Safe after partial initialization and repeated calls.</summary>
        public void Dispose()
        {
            commands?.Dispose();
            commands = null;
            twiddles?.Dispose();
            twiddles = null;
            ReleaseTexture(ref initialSpectrum);
            ReleaseTexture(ref waveData);
            ReleaseTexture(ref packedFields);
            for (int i = 0; i < CascadeCount; i++)
            {
                ReleaseTexture(ref displacement[i]);
                ReleaseTexture(ref derivatives[i]);
                ReleaseTexture(ref turbulence[i]);
            }
            DestroyObject(shader);
            shader = null;
        }

        private void FindKernels()
        {
            initializeKernel = shader.FindKernel("InitializeSpectrum");
            conjugateKernel = shader.FindKernel("ConjugateSpectrum");
            evolveKernel = shader.FindKernel("EvolveSpectrum");
            horizontalKernel = shader.FindKernel("InverseFftHorizontal");
            verticalKernel = shader.FindKernel("InverseFftVertical");
            mergeKernels[0] = shader.FindKernel("MergeCascade0");
            mergeKernels[1] = shader.FindKernel("MergeCascade1");
            mergeKernels[2] = shader.FindKernel("MergeCascade2");
            if (!shader.IsSupported(initializeKernel) || !shader.IsSupported(conjugateKernel) ||
                !shader.IsSupported(evolveKernel) || !shader.IsSupported(horizontalKernel) || !shader.IsSupported(verticalKernel))
                throw new NotSupportedException("The Water FFT compute kernels are not supported on this device.");
            for (int i = 0; i < CascadeCount; i++)
                if (!shader.IsSupported(mergeKernels[i]))
                    throw new NotSupportedException("The Water FFT merge kernels are not supported on this device.");
        }

        private void AllocateTextures()
        {
            // Preserve the old half-precision initial data and full-precision FFT intermediates.
            initialSpectrum = CreateTexture("Initial spectrum", GraphicsFormat.R16G16B16A16_SFloat, CascadeCount);
            waveData = CreateTexture("Wave data", GraphicsFormat.R16G16B16A16_SFloat, CascadeCount);
            packedFields = CreateTexture("Packed fields", GraphicsFormat.R32G32B32A32_SFloat, CascadeCount * 2);
            for (int i = 0; i < CascadeCount; i++)
            {
                displacement[i] = CreateTexture($"Displacement C{i}", GraphicsFormat.R16G16B16A16_SFloat);
                derivatives[i] = CreateTexture($"Derivatives C{i}", GraphicsFormat.R16G16B16A16_SFloat, mips: true);
                turbulence[i] = CreateTexture($"Turbulence C{i}", GraphicsFormat.R32_SFloat, mips: true);
            }
        }

        private RenderTexture CreateTexture(string label, GraphicsFormat format, int slices = 1, bool mips = false)
        {
            var descriptor = new RenderTextureDescriptor(Resolution, Resolution)
            {
                graphicsFormat = format,
                depthBufferBits = 0,
                dimension = slices == 1 ? TextureDimension.Tex2D : TextureDimension.Tex2DArray,
                volumeDepth = slices,
                msaaSamples = 1,
                enableRandomWrite = true,
                useMipMap = mips,
                mipCount = mips ? Texture.GenerateAllMips : 1,
                autoGenerateMips = false
            };
            var texture = new RenderTexture(descriptor)
            {
                name = "Water FFT / " + label,
                hideFlags = HideFlags.HideAndDontSave,
                wrapMode = TextureWrapMode.Repeat,
                filterMode = slices == 1 ? FilterMode.Trilinear : FilterMode.Point,
                anisoLevel = slices == 1 ? 6 : 0
            };
            if (texture.Create())
                return texture;
            DestroyObject(texture);
            throw new InvalidOperationException("Could not create Water FFT texture: " + label);
        }

        /// <summary>Stores positive-angle inverse-FFT twiddles once; there is no trigonometry in the frame FFT.</summary>
        private void CreateTwiddles()
        {
            var values = new Vector2[Resolution / 2];
            for (int i = 0; i < values.Length; i++)
            {
                float angle = 2f * Mathf.PI * i / Resolution;
                values[i] = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            }
            twiddles = new GraphicsBuffer(GraphicsBuffer.Target.Structured, values.Length, 2 * sizeof(float));
            twiddles.SetData(values);
        }

        private void BindKernelResources()
        {
            int logSize = 0;
            for (int n = Resolution; n > 1; n >>= 1)
                logSize++;
            shader.SetInt(ShaderProperty.Size, Resolution);
            shader.SetInt(ShaderProperty.LogSize, logSize);
            shader.SetInt(ShaderProperty.NoiseSeed, NoiseSeed);
            shader.SetInt(ShaderProperty.UseNoise, NoiseTexture ? 1 : 0);
            shader.SetTexture(initializeKernel, ShaderProperty.Noise, NoiseTexture ? NoiseTexture : Texture2D.blackTexture);
            shader.SetTexture(initializeKernel, ShaderProperty.PackedOutput, packedFields);
            shader.SetTexture(initializeKernel, ShaderProperty.WaveOutput, waveData);
            shader.SetTexture(conjugateKernel, ShaderProperty.PackedInput, packedFields);
            shader.SetTexture(conjugateKernel, ShaderProperty.InitialOutput, initialSpectrum);
            shader.SetTexture(evolveKernel, ShaderProperty.InitialInput, initialSpectrum);
            shader.SetTexture(evolveKernel, ShaderProperty.WaveInput, waveData);
            shader.SetTexture(evolveKernel, ShaderProperty.PackedOutput, packedFields);
            BindFft(horizontalKernel);
            BindFft(verticalKernel);
            for (int i = 0; i < CascadeCount; i++)
            {
                shader.SetTexture(mergeKernels[i], ShaderProperty.PackedInput, packedFields);
                shader.SetTexture(mergeKernels[i], ShaderProperty.Displacement, displacement[i]);
                shader.SetTexture(mergeKernels[i], ShaderProperty.Derivatives, derivatives[i]);
                shader.SetTexture(mergeKernels[i], ShaderProperty.Turbulence, turbulence[i]);
            }
        }

        private void BindFft(int kernel)
        {
            shader.SetTexture(kernel, ShaderProperty.PackedOutput, packedFields);
            shader.SetBuffer(kernel, ShaderProperty.Twiddles, twiddles);
        }

        private static void ValidateSupport(int resolution, ComputeShader source, Texture2D noise)
        {
            if (!source)
                throw new ArgumentException("Assign WaterFFT.compute to Simulation Shader.");
            if (resolution < MinimumResolution || resolution > MaximumResolution || (resolution & (resolution - 1)) != 0)
                throw new ArgumentOutOfRangeException(nameof(resolution), "Resolution must be a power of two from 64 to 1024.");
            if (!SystemInfo.supportsComputeShaders || !SystemInfo.supports2DArrayTextures)
                throw new NotSupportedException("Water FFT requires compute shaders and 2D texture arrays.");
            if (noise && (noise.width != resolution || noise.height != resolution))
                throw new ArgumentException("Noise Texture must match Resolution, or be left empty for GPU-generated Gaussian noise.");
            ValidateFormat(GraphicsFormat.R16G16B16A16_SFloat, true);
            ValidateFormat(GraphicsFormat.R32G32B32A32_SFloat, false);
            ValidateFormat(GraphicsFormat.R32_SFloat, true);
        }

        private static void ValidateFormat(GraphicsFormat format, bool filtered)
        {
            if (!SystemInfo.IsFormatSupported(format, GraphicsFormatUsage.LoadStore) ||
                !SystemInfo.IsFormatSupported(format, GraphicsFormatUsage.Sample) ||
                (filtered && !SystemInfo.IsFormatSupported(format, GraphicsFormatUsage.Linear)))
                throw new NotSupportedException("Unsupported Water FFT texture format: " + format);
        }

        internal static void ValidateLengths(Vector3 lengths)
        {
            WaterFFTSettings.RequirePositive(lengths.x, "Length Scale 0");
            WaterFFTSettings.RequirePositive(lengths.y, "Length Scale 1");
            WaterFFTSettings.RequirePositive(lengths.z, "Length Scale 2");
            if (lengths.x <= lengths.y || lengths.y <= lengths.z || lengths.z < 0.1f)
                throw new ArgumentException("Cascade lengths must satisfy Length 0 > Length 1 > Length 2 >= 0.1 metres.");
        }

        private static int ValidateCascade(int cascade)
        {
            if ((uint)cascade >= CascadeCount)
                throw new ArgumentOutOfRangeException(nameof(cascade), "Cascade index must be 0, 1 or 2.");
            return cascade;
        }

        private static bool IsCreated(RenderTexture texture) => texture && texture.IsCreated();

        private static void ReleaseTexture(ref RenderTexture texture)
        {
            if (texture)
            {
                texture.Release();
                DestroyObject(texture);
            }
            texture = null;
        }

        private static void DestroyObject(Object value)
        {
            if (!value)
                return;
            if (Application.isPlaying)
                Object.Destroy(value);
            else
                Object.DestroyImmediate(value);
        }

        private static class ShaderProperty
        {
            internal static readonly int Size = Shader.PropertyToID("_Size");
            internal static readonly int LogSize = Shader.PropertyToID("_LogSize");
            internal static readonly int NoiseSeed = Shader.PropertyToID("_NoiseSeed");
            internal static readonly int UseNoise = Shader.PropertyToID("_UseNoiseTexture");
            internal static readonly int Noise = Shader.PropertyToID("_GaussianNoise");
            internal static readonly int Gravity = Shader.PropertyToID("_Gravity");
            internal static readonly int Depth = Shader.PropertyToID("_Depth");
            internal static readonly int Lambda = Shader.PropertyToID("_Lambda");
            internal static readonly int LocalDirection = Shader.PropertyToID("_LocalDirection");
            internal static readonly int LocalEnergy = Shader.PropertyToID("_LocalEnergy");
            internal static readonly int SwellDirection = Shader.PropertyToID("_SwellDirection");
            internal static readonly int SwellEnergy = Shader.PropertyToID("_SwellEnergy");
            internal static readonly int Cascade0 = Shader.PropertyToID("_Cascade0");
            internal static readonly int Cascade1 = Shader.PropertyToID("_Cascade1");
            internal static readonly int Cascade2 = Shader.PropertyToID("_Cascade2");
            internal static readonly int Frame = Shader.PropertyToID("_Frame");
            internal static readonly int PackedInput = Shader.PropertyToID("_PackedInput");
            internal static readonly int PackedOutput = Shader.PropertyToID("_PackedOutput");
            internal static readonly int InitialInput = Shader.PropertyToID("_InitialInput");
            internal static readonly int InitialOutput = Shader.PropertyToID("_InitialOutput");
            internal static readonly int WaveInput = Shader.PropertyToID("_WaveInput");
            internal static readonly int WaveOutput = Shader.PropertyToID("_WaveOutput");
            internal static readonly int Twiddles = Shader.PropertyToID("_Twiddles");
            internal static readonly int Displacement = Shader.PropertyToID("_Displacement");
            internal static readonly int Derivatives = Shader.PropertyToID("_Derivatives");
            internal static readonly int Turbulence = Shader.PropertyToID("_Turbulence");
            internal static readonly int Valid = Shader.PropertyToID("_WaterFFTValid");
            internal static readonly int[] DisplacementGlobals =
            {
                Shader.PropertyToID("_WaterDisplacement0"), Shader.PropertyToID("_WaterDisplacement1"), Shader.PropertyToID("_WaterDisplacement2")
            };
            internal static readonly int[] DerivativesGlobals =
            {
                Shader.PropertyToID("_WaterDerivatives0"), Shader.PropertyToID("_WaterDerivatives1"), Shader.PropertyToID("_WaterDerivatives2")
            };
            internal static readonly int[] TurbulenceGlobals =
            {
                Shader.PropertyToID("_WaterTurbulence0"), Shader.PropertyToID("_WaterTurbulence1"), Shader.PropertyToID("_WaterTurbulence2")
            };
            internal static readonly int[] LengthGlobals =
            {
                Shader.PropertyToID("_WaterLengthScale0"), Shader.PropertyToID("_WaterLengthScale1"), Shader.PropertyToID("_WaterLengthScale2")
            };
        }
    }
}
