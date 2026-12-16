// Draws the editor's terrain overlays (Hidden/Sanctuary/TerrainOverlay) after
// post-processing on the main camera. The editor's tools still set their
// overlay properties on MapScene.TerrainMaterial (the old terrain material,
// no longer drawn); they are copied across each frame.
using System;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

[Serializable]
public class TerrainOverlayPass : CustomPass
{
	static readonly string[] Ints = { "_Grid", "_Lines", "_GridType", "_Slope", "_Brush", "_BrushPainting", "_HideTerrainType", "_SelectedStratum" };
	static readonly string[] Floats = { "TerrainScale", "_TerrainTypeCapacity", "_BrushSize", "_BrushUvX", "_BrushUvY" };
	static readonly string[] Textures = { "_GridTexture", "_SlopeTex", "_BrushTex", "_TerrainTypeAlbedo", "UtilitySamplerA", "UtilitySamplerB" };
	static readonly int SourceId = Shader.PropertyToID("_OvSource"), TerrainId = Shader.PropertyToID("_OvTerrain");

	Material mat;
	RTHandle copy;

	protected override void Setup(ScriptableRenderContext renderContext, CommandBuffer cmd)
	{
		var sh = Resources.Load<Shader>("Shaders/Overlay/TerrainOverlay");
		if (sh != null) mat = CoreUtils.CreateEngineMaterial(sh);
		copy = RTHandles.Alloc(Vector2.one, TextureXR.slices, dimension: TextureXR.dimension,
			colorFormat: GraphicsFormat.R16G16B16A16_SFloat, useDynamicScale: true, name: "TerrainOverlayCopy");
	}

	protected override void Cleanup()
	{
		CoreUtils.Destroy(mat);
		copy?.Release();
	}

	static bool Any(Material src)
	{
		if (Shader.GetGlobalInt("_ShowMask") == 1 || Shader.GetGlobalInt("_HideTextures") == 1 || Shader.GetGlobalInt("_ShowNormals") == 1
			|| Shader.GetGlobalFloat("_SanPathOn") > 0.5f) return true;
		if (src == null) return false;
		return src.GetInteger("_Grid") > 0 || src.GetInteger("_Lines") > 0 || src.GetInteger("_Slope") > 0
			|| src.GetInteger("_Brush") > 0 || src.GetInteger("_HideTerrainType") == 0;
	}

	protected override void Execute(CustomPassContext ctx)
	{
		var cam = ctx.hdCamera.camera;
		if (mat == null || cam == null || cam != Camera.main || PreviewTex.IsPreview) return;
		var scene = MapScene.Current;
		var src = scene != null ? scene.TerrainMaterial : null;
		var terrain = scene != null ? scene.Teren : null;
		if (terrain == null || terrain.terrainData == null || !Any(src)) return;

		if (src != null)
		{
			foreach (var n in Ints) if (src.HasProperty(n)) mat.SetInteger(n, src.GetInteger(n));
			foreach (var n in Floats) if (src.HasProperty(n)) mat.SetFloat(n, src.GetFloat(n));
			foreach (var n in Textures) if (src.HasProperty(n)) mat.SetTexture(n, src.GetTexture(n) ?? Texture2D.blackTexture);
		}
		// Layer masks for the mask view: the editor's own copies (row 0 north,
		// as the overlay's UV); nothing puts them on the old material any more.
		if (scene.map != null)
		{
			if (scene.map.TexturemapTex != null) mat.SetTexture("UtilitySamplerA", scene.map.TexturemapTex);
			if (scene.map.TexturemapTex2 != null) mat.SetTexture("UtilitySamplerB", scene.map.TexturemapTex2);
		}
		var p = terrain.GetPosition();
		var size = terrain.terrainData.size;
		mat.SetVector(TerrainId, new Vector4(p.x, p.z, size.x, size.z));

		CustomPassUtils.Copy(ctx, ctx.cameraColorBuffer, copy);
		mat.SetTexture(SourceId, copy);
		CoreUtils.SetRenderTarget(ctx.cmd, ctx.cameraColorBuffer);
		CoreUtils.DrawFullScreen(ctx.cmd, mat, shaderPassId: 0);
	}
}
