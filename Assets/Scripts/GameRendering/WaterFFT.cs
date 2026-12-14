// Ported from the game (Assets/Scripts/EM/Map/Water/WaterFFT.cs).
// Sanctuary changes: the #if UNITY_EDITOR edit-mode tooling (EditorTick,
// play-mode and assembly-reload hooks, prefab-stage checks) is removed; the
// editor is a player build and ticks from Update. Nothing else changed: the
// simulation runs in game metres and the editor's 1/10 world scale is applied
// on the water material (see SanctuaryHdrpWater).
using System;
using Unity.Profiling;
using UnityEngine;

namespace EM.Map
{
    /// <summary>
    /// Three-cascade FFT water simulation. One enabled scene instance owns the global water textures;
    /// additional instances wait until the current owner is disabled or destroyed.
    /// </summary>
    [ExecuteAlways, DisallowMultipleComponent]
    [AddComponentMenu("Rendering/Water FFT")]
    public sealed class WaterFFT : MonoBehaviour
    {
        [Header("Simulation")]
        [SerializeField, Tooltip("The unified WaterFFT.compute asset supplied with this component.")]
        private ComputeShader simulationShader;

        [SerializeField, Tooltip("Power-of-two simulation resolution: 64, 128, 256, 512 or 1024.")]
        private int size = 256;

        [Tooltip("Optional linear RG Gaussian-noise texture matching the simulation resolution. Leave empty to generate noise on the GPU.")]
        public Texture2D noiseTexture;

        [SerializeField, Tooltip("Deterministic seed used only when Noise Texture is empty.")]
        private int noiseSeed = 1;

        [Tooltip("Freezes waves and foam. Textures remain valid and bound globally.")]
        public bool paused;

        [Min(0f), Tooltip("Wave phase speed multiplier. Foam recovery retains the original real-time rate.")]
        public float timeSpeedMultiplier = 0.3f;

        [Header("Waves")]
        [SerializeField, Tooltip("The original field names are retained to preserve inline scene/prefab settings.")]
        private WaterFFTSettings wavesSettings = new();

        [Header("Cascade Lengths (metres)")]
        [SerializeField, Min(0.1f), Tooltip("World-space repetition length of the large-wave cascade. Must exceed Length Scale 1.")]
        private float lengthScale0 = 200f;

        [SerializeField, Min(0.1f), Tooltip("World-space repetition length of the medium-wave cascade. Must exceed Length Scale 2.")]
        private float lengthScale1 = 10f;

        [SerializeField, Min(0.1f), Tooltip("World-space repetition length of the small-wave cascade.")]
        private float lengthScale2 = 2f;

        [Header("Editor Preview")]
        [SerializeField, Range(1, 60), Tooltip("Maximum edit-mode update rate. Does not limit the runtime simulation.")]
        private int editModeFramesPerSecond = 30;

        public const string SimulationShaderPath = "Shaders/WaterFFT/ComputeShaders/WaterFFT.compute";

        private static readonly ProfilerMarker UpdateMarker = new("Water FFT.Update");
        private static WaterFFT activeOwner;
        private WaterFFTSimulation simulation;
        private double simulationTime;
        private bool spectrumDirty = true;
        private bool rebuildRequested = true;
        private bool initializationFailed;
        private bool simulationWasPlaying;
        private bool duplicateReported;
        private int resourceCheckCounter;

        public static float WindStrength { get; private set; } = 1;
        public static float WindDirection { get; private set; } = 0;

        /// <summary>The instance currently publishing the global FFT textures, or null.</summary>
        public static WaterFFT Active => activeOwner;

        /// <summary>Shared phase-speed multiplier. Zero freezes the simulation without releasing textures.</summary>
        public static float GlobalTimeSpeedMultiplier { get; set; } = 1f;

        /// <summary>Compatibility alias for scripts using the original misspelled field name.</summary>
        [Obsolete("Use GlobalTimeSpeedMultiplier.")]
        public static float globalimeSpeedMultiplier
        {
            get => GlobalTimeSpeedMultiplier;
            set => GlobalTimeSpeedMultiplier = value;
        }

        /// <summary>After changing these settings from code, call RequestSpectrumUpdate().</summary>
        public WaterFFTSettings Settings => wavesSettings;
        public int Resolution => size;
        public double SimulationTime => simulationTime;
        public bool IsReady => activeOwner == this && simulation != null;

        /// <summary>Gets an output texture, or null while this component is inactive. Cascade index is 0, 1 or 2.</summary>
        public RenderTexture GetDisplacement(int cascade) => simulation?.GetDisplacement(cascade);
        public RenderTexture GetDerivatives(int cascade) => simulation?.GetDerivatives(cascade);
        public RenderTexture GetTurbulence(int cascade) => simulation?.GetTurbulence(cascade);

        /// <summary>Schedules a spectrum refresh on the next tick, including while paused. Keeps allocated textures.</summary>
        public void RequestSpectrumUpdate()
        {
            spectrumDirty = true;
            initializationFailed = false;
        }

        /// <summary>Schedules complete resource recreation. Use after changing the noise source from code.</summary>
        [ContextMenu("Rebuild Simulation")]
        public void RebuildSimulation()
        {
            rebuildRequested = true;
            initializationFailed = false;
        }

        public void SetSimulationShader(ComputeShader shader)
        {
            simulationShader = shader;
            RebuildSimulation();
        }

        /// <summary>Preserves the original API: value changes swell energy; angle changes both wind directions.</summary>
        public void SetWindStrength(float value, float angle)
        {
            if(WindStrength == value && WindDirection == angle)
                return;

            WindStrength = value;
            WindDirection = angle;
            spectrumDirty = true;
        }

        /// <summary>Compatibility API. Values are now global and shared by all consuming shaders.</summary>
        public void SetFloat(int id, float value) => Shader.SetGlobalFloat(id, value);
        public float GetFloat(int id) => Shader.GetGlobalFloat(id);
        public void SetColor(int id, Color value) => Shader.SetGlobalColor(id, value);
        public Color GetColor(int id) => Shader.GetGlobalColor(id);

        private void OnEnable()
        {
            RebuildSimulation();
            // Sanctuary: the game's UNITY_EDITOR hooks (EditorApplication.update etc.) are removed.
            Tick(0f);
        }

        private void OnDisable()
        {
            ReleaseSimulation();
            if (activeOwner == this)
                activeOwner = null;
        }

        // OnValidate can run during deserialization. Only mark state here; do not touch Unity GPU APIs.
        private void OnValidate() => RequestSpectrumUpdate();

        private void Update()
        {
            if (Application.IsPlaying(gameObject))
                Tick(Time.deltaTime);
        }

        /// <summary>Advances time and records work without per-frame settings uploads or managed allocations.</summary>
        private bool Tick(float deltaTime)
        {
            if (!CanSimulate() || simulationShader == null || !TryAcquireOwnership() || initializationFailed)
                return false;

            using var scope = UpdateMarker.Auto();
            try
            {
                bool playing = Application.IsPlaying(gameObject);
                if (simulation != null && simulationWasPlaying != playing)
                    rebuildRequested = true;
                if (++resourceCheckCounter >= 60)
                {
                    resourceCheckCounter = 0;
                    if (simulation != null && !simulation.HasValidResources())
                        rebuildRequested = true;
                }

                // Structural settings are compared only when the Inspector/API requests an update.
                if (spectrumDirty && simulation != null &&
                    (simulation.Resolution != size || simulation.SourceShader != simulationShader ||
                     simulation.NoiseTexture != noiseTexture || simulation.NoiseSeed != noiseSeed))
                    rebuildRequested = true;

                bool resetHistory = false;
                bool publish = false;
                bool forceFrame = false;
                if (rebuildRequested || simulation == null)
                {
                    ReleaseSimulation();
                    ValidateSettings();
                    simulation = new WaterFFTSimulation(size, simulationShader, noiseTexture, noiseSeed);
                    simulationWasPlaying = playing;
                    rebuildRequested = false;
                    spectrumDirty = true;
                }

                if (spectrumDirty)
                {
                    ValidateSettings();
                    simulation.UpdateSpectrum(wavesSettings, new Vector3(lengthScale0, lengthScale1, lengthScale2));
                    spectrumDirty = false;
                    forceFrame = true;
                    resetHistory = true;
                    publish = true;
                }

                float speed = timeSpeedMultiplier * GlobalTimeSpeedMultiplier;
                WaterFFTSettings.RequireFinite(speed, nameof(GlobalTimeSpeedMultiplier));
                bool advance = !paused && speed != 0f && deltaTime > 0f;
                if (advance)
                    simulationTime += deltaTime * speed;
                if (!forceFrame && !advance)
                    return false;

                simulation.Evaluate((float)simulationTime, advance ? deltaTime : 0f, resetHistory);
                if (publish)
                    simulation.PublishGlobals();
                return true;
            }
            catch (Exception exception)
            {
                ReleaseSimulation();
                initializationFailed = true;
                Debug.LogError("Water FFT stopped: " + exception.Message + "\nChange settings or use Rebuild Simulation to retry.", this);
                return false;
            }
        }

        private void ValidateSettings()
        {
            if (wavesSettings == null)
                wavesSettings = new WaterFFTSettings();
            wavesSettings.Validate();
            WaterFFTSimulation.ValidateLengths(new Vector3(lengthScale0, lengthScale1, lengthScale2));
        }

        private bool TryAcquireOwnership()
        {
            if (!activeOwner)
                activeOwner = this;
            if (activeOwner == this)
            {
                duplicateReported = false;
                return true;
            }
            if (!duplicateReported)
            {
                Debug.LogWarning("Another Water FFT instance owns the global textures. This instance will wait until the owner is disabled.", this);
                duplicateReported = true;
            }
            return false;
        }

        private bool CanSimulate()
        {
            if (!isActiveAndEnabled || !gameObject.scene.IsValid() || !gameObject.scene.isLoaded)
                return false;
            // Sanctuary: the game's UNITY_EDITOR prefab-stage / play-mode checks are removed.
            return true;
        }

        /// <summary>Unbinds globals before disposing textures. Retains phase time for disable/enable cycles.</summary>
        private void ReleaseSimulation()
        {
            if (activeOwner == this)
                WaterFFTSimulation.ClearGlobals();
            simulation?.Dispose();
            simulation = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            // Also runs when Enter Play Mode has domain reload disabled.
            activeOwner = null;
            GlobalTimeSpeedMultiplier = 1f;
            WaterFFTSimulation.ClearGlobals();
        }
    }
}
