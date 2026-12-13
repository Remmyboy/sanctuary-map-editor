using System;

namespace Sanctuary.MapGen
{
	public enum MapStyle
	{
		/// A canyon river splits the sides; a few fords and a central crossing.
		Rift,
		/// Tiered plateaus and ridgelines, no river.
		Highlands,
		/// A central lake (or frozen basin) ringed by hills with passes.
		Crater,
		/// Mostly high ground cut by low valleys: the lanes are canyons.
		Canyons,
		/// Lowland lakes between the plateaus; bases back onto the water.
		Lakes,
		/// Land ringed or flanked by sea, with bays, headlands and islands.
		Coast,
	}

	public sealed class GenOptions
	{
		public GenOptions Clone() => (GenOptions)MemberwiseClone();

		public long Seed = 1;
		/// Map name; the folder name is derived from it.
		public string Name;
		/// Playable width in metres: 256, 512, 1024, 2048 or 4096. The terrain is
		/// twice this, except at 2048 and 4096, where the whole terrain is played on.
		public int Playable = 512;
		public int Players = 2;
		/// Number of teams; 0 = two teams for an even player count, free
		/// for all otherwise. Players must divide evenly into teams.
		public int Teams;
		/// Null: chosen from the seed among those that fit the player count.
		public SymmetryKind? Symmetry;
		/// Null: chosen from the seed.
		public MapStyle? Style;
		public string Biome = "Highlands";
		/// Alloy count multiplier (1 = like the shipped 1v1 maps).
		public double Resources = 1;
		/// Prop density multiplier.
		public double Props = 1;
		/// Cliff and landform height multiplier.
		public double Relief = 1;
		/// Hydraulic erosion on/off (the slowest step).
		public bool Erode = true;

		public static readonly int[] Sizes = { 256, 512, 1024, 2048, 4096 };

		/// Most players that fit a size (about 16 000 m² each, as on the
		/// smallest shipped team maps).
		public static int MaxPlayers(int playable) => playable <= 256 ? 4 : playable <= 512 ? 8 : 16;

		/// The team count used: Teams, or the default for the player count.
		public int TeamCount => Teams > 0 ? Teams : Players % 2 == 0 ? 2 : Players;

		/// Teams that split a player count evenly (FFA last).
		public static int[] TeamChoices(int players)
		{
			var r = new System.Collections.Generic.List<int>();
			for (int t = 2; t <= players; t++) if (players % t == 0) r.Add(t);
			return r.ToArray();
		}

		public void Validate()
		{
			if (Array.IndexOf(Sizes, Playable) < 0)
				throw new ArgumentException("playable size must be 256, 512, 1024, 2048 or 4096");
			if (Players < 2 || Players > 16)
				throw new ArgumentException("players must be 2 to 16");
			if (Players > MaxPlayers(Playable))
				throw new ArgumentException($"at most {MaxPlayers(Playable)} players fit a {Playable} m map");
			int t = TeamCount;
			if (t < 2 || Players % t != 0)
				throw new ArgumentException($"{Players} players do not split into {t} teams");
			if (Symmetry.HasValue && Array.IndexOf(Sanctuary.MapGen.Symmetry.For(t), Symmetry.Value) < 0)
				throw new ArgumentException($"{Symmetry} symmetry does not fit {t} teams");
		}
	}
}
