// The fog-of-war view switch (toolbar FoW button, -fow). The map's lighting
// itself is the game's own HDRP setup (SanctuaryHdrpLighting).
namespace Sanctuary
{
	public static class SanctuaryLighting
	{
		/// Draw the map as the game shows ground nobody can see under fog of
		/// war (View menu / F key toggle).
		public static bool FogOfWar;

		public static void SetFogOfWar(bool on)
		{
			FogOfWar = on;
			SanctuaryHdrpLighting.SetFogOfWar(on);
		}
	}
}
