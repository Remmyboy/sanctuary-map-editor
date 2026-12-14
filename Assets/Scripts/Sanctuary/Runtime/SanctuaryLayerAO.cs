// Ambient occlusion per terrain layer, for the game's lighting. The game's
// RTS/TerrainLit sends the blended layer mask's green channel, remapped
// by maskRemapMin/Max.y (TerrainSG_Splatmap.hlsl RemapMasksCustom: an
// inverse lerp, saturated), to HDRP's Ambient Occlusion
// (TerrainLit_ApplyTints: Ambient = Mask.G), which darkens the sky light
// but not the sun. Most layer masks average 0.55-0.75 there, so the sky
// lit side of every map drew too bright without it, most of all on maps
// with a low sun.
// Slice i of _SanAOArray is game layer i (0 = base); SanctuaryTerrain
// blends it with the same height blend as the colours and writes it to
// the GBuffer; SanctuaryPhysical.cginc applies it.
using Newtonsoft.Json.Linq;
using Sanctuary.MapFormat;
using UnityEngine;

namespace Sanctuary
{
	public static class SanctuaryLayerAO
	{
		const int Size = 256, Slices = 9;
		static Texture2DArray array;

		/// Rebuilds the slice for game layer i from the map's mask texture
		/// and remap. A layer without a mask gets no occlusion.
		public static void UpdateLayer(int i)
		{
			var m = SanctuaryMapLoader.Folder?.Map;
			if (m == null || i < 0 || i >= Slices) return;
			Ensure();
			var px = new Color32[Size * Size];
			var ao = Compute(m, i);
			for (int p = 0; p < px.Length; p++)
			{
				byte v = (byte)Mathf.RoundToInt((ao == null ? 1f : ao[p]) * 255f);
				px[p] = new Color32(v, v, v, 255);
			}
			array.SetPixels32(px, i, 0);
			array.Apply(true);
			Push();
		}

		public static void Push()
		{
			Shader.SetGlobalFloat("_SanAOOn", SanctuaryLighting.On && array != null ? 1f : 0f);
			if (array != null) Shader.SetGlobalTexture("_SanAOArray", array);
		}

		static void Ensure()
		{
			if (array != null) return;
			array = new Texture2DArray(Size, Size, Slices, TextureFormat.RGBA32, true, true)
			{
				name = "SanctuaryLayerAO", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 2,
			};
			var white = new Color32[Size * Size];
			for (int p = 0; p < white.Length; p++) white[p] = new Color32(255, 255, 255, 255);
			for (int s = 0; s < Slices; s++) array.SetPixels32(white, s, 0);
		}

		/// Size x Size AO values (texture row order) or null without a mask.
		static float[] Compute(SanMapDocument m, int i)
		{
			string path = m.GetStratumTexture(i, "mask");
			if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(m.GetStratumTexture(i, "albedo"))) return null;
			var mask = SanGamedata.LoadTexture(path, true);
			if (mask == null || !mask.isReadable) return null;
			var layer = m.StratumLayers?[i] as JObject;
			float lo = (float?)layer?["maskRemapMin"]?["y"] ?? 0f, hi = (float?)layer?["maskRemapMax"]?["y"] ?? 1f;
			float span = Mathf.Abs(hi - lo) < 1e-4f ? 1e-4f : hi - lo;
			// remap each texel at the smallest mip still at least Size wide,
			// then box-average down to Size
			int mip = 0;
			while (mip < mask.mipmapCount - 1 && (mask.width >> (mip + 1)) >= Size) mip++;
			var mp = mask.GetPixels(mip);
			int mw = Mathf.Max(1, mask.width >> mip), mh = Mathf.Max(1, mask.height >> mip);
			var sum = new float[Size * Size];
			var count = new int[Size * Size];
			for (int y = 0; y < mh; y++)
			{
				int ty = Mathf.Min(Size - 1, y * Size / mh);
				for (int x = 0; x < mw; x++)
				{
					int t = ty * Size + Mathf.Min(Size - 1, x * Size / mw);
					sum[t] += Mathf.Clamp01((mp[y * mw + x].g - lo) / span);
					count[t]++;
				}
			}
			for (int t = 0; t < sum.Length; t++) sum[t] = count[t] > 0 ? sum[t] / count[t] : 1f;
			return sum;
		}
	}
}
