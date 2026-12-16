using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using System.IO;
using Ozone.UI;

namespace EditMap
{

	public class NewMap : MonoBehaviour
	{

		public UiTextField Name;
		public UiTextField Desc;
		public Dropdown MapType;
		public Dropdown ArmyCount;
		public Dropdown Width;
		public Dropdown Height;
		public UiTextField InitialHeight;

		public Toggle Water;
		public UiTextField WaterElv;
		public UiTextField DepthElevation;
		public UiTextField AbyssElevation;

		private void OnEnable()
		{
			Clean();
		}

		/// Playable sizes in metres, as the rest of the editor shows them
		/// ("1024 m playable"). The game's template names use FA-style
		/// kilometres (SanMap_5km_Template is 512 m across), which read as
		/// ten times too big here, so they aren't shown.
		static readonly int[] Sizes = { 64, 128, 256, 512, 1024, 2048 };
		static readonly string[] SizeNames = { "64 m", "128 m", "256 m", "512 m", "1024 m", "2048 m" };

		static void SetSizes(Dropdown d)
		{
			if (d == null) return;
			d.ClearOptions();
			d.AddOptions(new List<string>(SizeNames));
		}

		public void Clean()
		{
			Name.SetValue("");
			Desc.SetValue("");
			MapType.value = 0;
			SetSizes(Width);
			SetSizes(Height);
			Width.value = 3;
			Height.value = 3;
			Width.RefreshShownValue();
			Height.RefreshShownValue();
			Sanctuary.SanctuaryNewMapDialog.Tidy(this);
			InitialHeight.SetValue(35);
            WaterElv.SetValue(30);
			DepthElevation.SetValue(25);
			AbyssElevation.SetValue(15);
		}

		public void ToggleWater()
		{
			WaterElv.gameObject.SetActive(Water.isOn);
			DepthElevation.gameObject.SetActive(Water.isOn);
			AbyssElevation.gameObject.SetActive(Water.isOn);
		}

		public void WaterChange()
		{			float water = WaterElv.value;
			float depth = DepthElevation.value;
			float abyss = AbyssElevation.value;

			if (water < 0)
				water = 0;
			else if (water > 256)
				water = 256;

			if (depth > water)
				depth = water;
			else if (depth < 0)
				depth = 0;

			if (abyss > depth)
				abyss = depth;
			else if (abyss < 0)
				abyss = 0;


			WaterElv.SetValue(water);
			DepthElevation.SetValue(depth);
			AbyssElevation.SetValue(abyss);
		}


		public void CreateMap()
		{
			if (string.IsNullOrEmpty(Name.text))
			{
				GenericPopup.ShowPopup(GenericPopup.PopupTypes.OneButton, "Warning", "Name must not be empty!", "OK", null);
				return;
			}

			// With a Sanctuary install, New Map makes a Sanctuary map. Width
			// and height are the playable area; the look comes from the open
			// Sanctuary map (or Two Step Shuffle).
			string sanMaps = Sanctuary.SanctuaryPaths.MyMapsDir;
			{
				string problem = Sanctuary.SanctuaryNewMap.Validate(Name.text, sanMaps);
				if (problem != null)
				{
					GenericPopup.ShowPopup(GenericPopup.PopupTypes.OneButton, "Warning", problem, "OK", null);
					return;
				}
				var o = new Sanctuary.MapFormat.NewMapOptions
				{
					Name = Name.text,
					Description = Desc.text ?? "",
					Author = Sanctuary.SanctuaryNewMapDialog.Author,
					PlayableWidth = SizeByValue(Width.value),
					PlayableLength = SizeByValue(Height.value),
					Armies = ArmyCount.value + 1,
					GroundHeight = InitialHeight.intValue,
					Water = Water.isOn,
					WaterLevel = WaterElv.intValue,
				};
				MapLuaParser.Current.StartCoroutine(Sanctuary.SanctuaryNewMap.Create(sanMaps, o));
				gameObject.SetActive(false);
				return;
			}
		}

		int SizeByValue(int value) => value >= 0 && value < Sizes.Length ? Sizes[value] : 512;
	}
}
