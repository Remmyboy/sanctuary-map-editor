// sanmapgen: generate Sanctuary: Shattered Sun maps from the command line.
//   dotnet run --project Tools~/SanMapGen -- --seed 42 --size 512 --players 2
using System;
using System.Globalization;
using System.IO;
using Sanctuary.MapGen;

static class Program
{
	const string DefaultMaps = @"D:\SteamLibrary\steamapps\common\Sanctuary Shattered Sun Playtest\engine\Sanctuary_Data\Maps";

	static int Main(string[] args)
	{
		var o = new GenOptions();
		string maps = Environment.GetEnvironmentVariable("SANCTUARY_MAPS") ?? DefaultMaps;
		string outDir = null;
		int count = 1;
		bool result = false;
		CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
		try
		{
			for (int i = 0; i < args.Length; i++)
			{
				string a = args[i];
				string V() => i + 1 < args.Length ? args[++i] : throw new ArgumentException("missing value for " + a);
				switch (a)
				{
					case "--seed": o.Seed = long.Parse(V()); break;
					case "--name": o.Name = V(); break;
					case "--size": o.Playable = int.Parse(V()); break;
					case "--players": o.Players = int.Parse(V()); break;
					case "--teams": o.Teams = int.Parse(V()); break;
					case "--ffa": o.Teams = -1; break;
					case "--symmetry": o.Symmetry = Enum.Parse<SymmetryKind>(V(), true); break;
					case "--style": o.Style = Enum.Parse<MapStyle>(V(), true); break;
					case "--biome": o.Biome = V(); break;
					case "--resources": o.Resources = double.Parse(V()); break;
					case "--props": o.Props = double.Parse(V()); break;
					case "--relief": o.Relief = double.Parse(V()); break;
					case "--no-erosion": o.Erode = false; break;
					case "--debug": Generator.Debug = true; break;
					case "--detail": Detail.DetailStrength = float.Parse(V()); break;
					case "--detail-base": Detail.BaseStrength = float.Parse(V()); break;
					case "--maps": maps = V(); break;
					case "--out": outDir = V(); break;
					case "--count": count = int.Parse(V()); break;
					case "--result": result = true; break;
					case "-h": case "--help": Usage(); return 0;
					default: throw new ArgumentException("unknown option " + a);
				}
			}
		}
		catch (Exception e) { Console.Error.WriteLine(e.Message); Usage(); return 2; }
		if (o.Teams < 0) o.Teams = o.Players;

		int failures = 0;
		for (int k = 0; k < count; k++)
		{
			var run = o;
			if (k > 0) { run = o.Clone(); run.Seed = o.Seed + k; run.Name = null; }
			var t0 = DateTime.Now;
			GenResult r;
			try { r = Generator.Generate(run, maps, s => Console.WriteLine($"[{(DateTime.Now - t0).TotalSeconds,6:0.0}s] {s}"), outDir); }
			catch (Exception e) when (result)
			{
				Console.WriteLine(ExternalGenerator.ResultLine(null, e.Message));
				return 3;
			}
			if (result) Console.WriteLine(ExternalGenerator.ResultLine(r, null));
			Console.WriteLine($"{(r.Report.Ok ? "OK" : "FAILED CHECKS")}: {r.Folder} ({r.PropCount} props, {r.Elapsed.TotalSeconds:0.0} s)");
			if (!r.Report.Ok) failures++;
		}
		return failures == 0 ? 0 : 1;
	}

	static void Usage() => Console.WriteLine(@"sanmapgen [options]
  --seed N           random seed (default 1)
  --name TEXT        map name (default: made from the seed)
  --size 256|512|1024|2048|4096  playable size in metres (default 512; at most 4
                     players on 256, 8 on 512, 16 from 1024 up)
  --players 2-16     (default 2)
  --teams N          teams the players split into evenly (default 2 for an
                     even count, else free for all)
  --ffa              every player on their own team
  --symmetry Point2|MirrorX|MirrorZ|Diagonal (2 teams), Quad|Rotate (4 teams);
                     other team counts always turn (Rotate) on a round map
  --style Highlands|Canyons|Rift|Crater|Lakes|Coast
  --biome Highlands|Desert|Winter
  --resources X  --props X  --relief X   multipliers (default 1)
  --no-erosion
  --detail X  --detail-base X   surface detail in tint_geometry (default 1, 0 = none)
  --maps DIR         the game's Maps folder (env SANCTUARY_MAPS); biome templates are read from it
  --out DIR          write the map here instead of the Maps folder
  --count N          generate N maps with seeds seed..seed+N-1
  --result           end with one ""RESULT {json}"" line (folder, report, notes,
                     time; or the error) for the editor to read");
}
