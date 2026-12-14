// Copied unchanged from the game (Assets/Scripts/EM/Map/Water/WaterFFTSettings.cs).
// The simulation runs in game metres; the editor's 1/10 world scale is
// applied on the water material instead (see SanctuaryHdrpWater).
using System;
using UnityEngine;

namespace EM.Map
{
    /// <summary>Physical and artistic settings shared by all three wave cascades.</summary>
    [Serializable]
    public sealed class WaterFFTSettings
    {
        [Min(0.01f), Tooltip("Gravity acceleration, in metres per second squared.")]
        public float gravity = 6.5f;

        [Min(0.01f), Tooltip("Water depth, in metres. Affects dispersion and shallow-water attenuation.")]
        public float depth = 10f;

        [Range(0f, 1f), Tooltip("Horizontal displacement strength. Does not change vertical wave height.")]
        public float horizontalDisplacement = 1f;

        [Tooltip("Locally generated wind waves.")]
        public WaterFFTSpectrum local = WaterFFTSpectrum.LocalDefault;

        [Tooltip("Additional swell spectrum, added to the local wave spectrum.")]
        public WaterFFTSpectrum swell = WaterFFTSpectrum.SwellDefault;

        /// <summary>Rejects invalid values before they can introduce NaNs into the simulation.</summary>
        internal void Validate()
        {
            RequirePositive(gravity, nameof(gravity));
            RequirePositive(depth, nameof(depth));
            RequireFinite(horizontalDisplacement, nameof(horizontalDisplacement));
            local.Validate(nameof(local));
            swell.Validate(nameof(swell));
        }

        internal static void RequirePositive(float value, string parameter)
        {
            RequireFinite(value, parameter);
            if (value <= 0f)
                throw new ArgumentOutOfRangeException(parameter, "The value must be greater than zero.");
        }

        internal static void RequireFinite(float value, string parameter)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
                throw new ArgumentOutOfRangeException(parameter, "The value must be finite.");
        }
    }

    /// <summary>A JONSWAP/TMA spectrum with the same parameter meanings as the original system.</summary>
    [Serializable]
    public struct WaterFFTSpectrum
    {
        [Range(0f, 1f), Tooltip("Spectrum energy multiplier. Zero disables this spectrum.")]
        public float scale;

        public float scaleWithWindStrength;

        [Min(0.01f), Tooltip("Wind speed, in metres per second.")]
        public float windSpeed;

        //[Tooltip("Wind direction in degrees, measured in the world XZ plane.")]
        //public float windDirection;

        [Min(1f), Tooltip("Distance over which the wind develops waves, in metres.")]
        public float fetch;

        [Range(0f, 1f), Tooltip("Blends the original broad cosine distribution into the directional spectrum.")]
        public float spreadBlend;

        [Range(0f, 1f), Tooltip("Controls the directional concentration of the swell.")]
        public float swell;

        [Min(1f), Tooltip("JONSWAP peak enhancement (gamma). Higher values concentrate energy near the peak.")]
        public float peakEnhancement;

        [Min(0f), Tooltip("Suppresses short waves with exp(-(fade * waveNumber)^2).")]
        public float shortWavesFade;

        public static WaterFFTSpectrum LocalDefault => new()
        {
            scale = 1f, windSpeed = 0.8f, fetch = 20000f,
            spreadBlend = 0.75f, swell = 0.6f, peakEnhancement = 3f, shortWavesFade = 0.002f
        };

        public static WaterFFTSpectrum SwellDefault => new()
        {
            scale = 0.25f, windSpeed = 10f, fetch = 20000f,
            spreadBlend = 0.75f, swell = 0.8f, peakEnhancement = 2f, shortWavesFade = 0.05f
        };

        /// <summary>Packs the eight spectrum parameters into two shader vectors.</summary>
        internal void GetShaderParameters(float gravity, out Vector4 direction, out Vector4 energy)
        {
            // Disabled spectra still receive finite coefficients: 0 * NaN would not be zero.
            float speed = Mathf.Max(windSpeed, 0.01f);
            float distance = Mathf.Max(fetch, 1f);
            float alpha = 0.076f * Mathf.Pow(gravity * distance / (speed * speed), -0.22f);
            float peakOmega = 22f * Mathf.Pow(speed * distance / (gravity * gravity), -0.33f);
            WaterFFTSettings.RequirePositive(alpha, "JONSWAP alpha");
            WaterFFTSettings.RequirePositive(peakOmega, "JONSWAP peak frequency");

            direction = new Vector4(Mathf.Clamp01(scale) * Mathf.Lerp(1, WaterFFT.WindStrength, scaleWithWindStrength), WaterFFT.WindDirection * Mathf.Deg2Rad,
                Mathf.Clamp01(spreadBlend), Mathf.Clamp(swell, 0.01f, 1f));
            energy = new Vector4(alpha, peakOmega, Mathf.Max(peakEnhancement, 1f),
                Mathf.Max(shortWavesFade, 0f));
        }

        internal void Validate(string parameter)
        {
            WaterFFTSettings.RequireFinite(scale, parameter + ".scale");
            //WaterFFTSettings.RequireFinite(windDirection, parameter + ".windDirection");
            WaterFFTSettings.RequireFinite(spreadBlend, parameter + ".spreadBlend");
            WaterFFTSettings.RequireFinite(swell, parameter + ".swell");
            WaterFFTSettings.RequireFinite(windSpeed, parameter + ".windSpeed");
            WaterFFTSettings.RequireFinite(fetch, parameter + ".fetch");
            WaterFFTSettings.RequireFinite(peakEnhancement, parameter + ".peakEnhancement");
            WaterFFTSettings.RequireFinite(shortWavesFade, parameter + ".shortWavesFade");
            if (scale > 0f)
            {
                WaterFFTSettings.RequirePositive(windSpeed, parameter + ".windSpeed");
                WaterFFTSettings.RequirePositive(fetch, parameter + ".fetch");
            }
        }
    }
}
