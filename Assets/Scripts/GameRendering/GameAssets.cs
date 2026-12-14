// Loads the game's assets by game path ("Environment/Common/RTS_TerrainLit.mat")
// from the installed game's AssetBundles. The editor's SanGamedata sets the
// loader at start (this assembly can't see the editor's code).
using System;
using UnityEngine;

public static class GameAssets
{
	public static Func<string, Type, UnityEngine.Object> Loader;

	public static T Load<T>(string gamePath) where T : UnityEngine.Object =>
		Loader == null || string.IsNullOrEmpty(gamePath) ? null : Loader(gamePath, typeof(T)) as T;
}
