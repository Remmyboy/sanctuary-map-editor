using UnityEngine;
using UnityEngine.UI;
using System.Collections.Generic;
using B83.Image.BMP;
using System.IO;
using SFB;
using Ozone.UI;

namespace EditMap
{
	public class TerrainInfo : ToolPage
	{
		[Header("Terrain Info")]
		public Editing Edit;
		public Camera GameplayCamera;

		public UiTextField BrushSize;
		public UiTextField BrushStrength;

		//public Slider BrushSizeSlider;
		//public InputField BrushSize;
		//public Slider BrushStrengthSlider;
		//public InputField BrushStrength;
		//public Slider BrushRotationSlider;
		public UiTextField BrushRotation;

		public UiTextField BrushTarget;
		public UiTextField BrushMini;
		public UiTextField BrushMax;

		public InputField TerrainSet;
		public InputField TerrainAdd;
		public InputField TerrainScale;
		public Toggle TerrainScale_Height;
		public InputField TerrainScale_HeightValue;

		public GameObject BrushListObject;
		public Transform BrushListPivot;
		public Material TerrainMaterial;

		public Toggle[] BrushTypes;

		public LayerMask TerrainMask;
		public List<Toggle> BrushToggles;
		public ToggleGroup ToogleGroup;

		[Header("State")]
		public bool Invert;
		public bool Smooth;


		//PaintWithBrush.BrushData TerrainBrush = new PaintWithBrush.BrushData();

		void OnEnable()
		{
			BrushGenerator.Current.LoadBrushes();

			if (!BrusheshLoaded) LoadBrushes();
			UpdateMenu();
			ResetBrushes();
			SetBrush();
		}

		void ResetBrushes()
		{
			LastRotation = BrushRotation.intValue;
		}

		void SetBrush()
		{
			TerrainMaterial.SetInteger("_Brush", 1);
			BrushGenerator.SetFalloff(SelectedFalloff, LastRotation);
			TerrainMaterial.SetTexture("_BrushTex", (Texture)BrushGenerator.Current.Brushes[SelectedFalloff]);

			for (int i = 0; i < BrushTypes.Length; i++)
				if (BrushTypes[i].isOn) {
					ChangeBrush(i);
					break;
				}
		}

		void OnDisable()
		{
			TerrainMaterial.SetInteger("_Brush", 0);
		}

		
		public static bool TerrainPageChange = false;
		public override bool ChangePage(int PageId)
		{
			TerrainPageChange = true;

			bool pageChanged = base.ChangePage(PageId);
			if (pageChanged)
			{
				switch (CurrentPage)
				{
					case 0:
						SetBrush();
						break;
					case 2:
						TerrainMaterial.SetInteger("_Brush", 1);
						break;
					default:
						TerrainMaterial.SetInteger("_Brush", 0);
						break;
				}
			}
			
			TerrainPageChange = false;
			return pageChanged;
		}


		#region Load all brushes
		bool BrusheshLoaded = false;
		string StructurePath;
		public void LoadBrushes()
		{
			Clean();

			StructurePath = MapLuaParser.GetDataPath() + "/Structure/"; ;

			StructurePath += "brush";

			if (!Directory.Exists(StructurePath))
			{
				Debug.LogError("Cant find brush folder at: " + StructurePath);
				return;
			}

			BrushToggles = new List<Toggle>();

			for (int i = 0; i < BrushGenerator.Current.Brushes.Count; i++)
			{
				GameObject NewBrush = Instantiate(BrushListObject) as GameObject;
				NewBrush.transform.SetParent(BrushListPivot, false);
				NewBrush.transform.localScale = Vector3.one;
				string ThisName = BrushGenerator.Current.BrushesNames[i];
				BrushToggles.Add(NewBrush.GetComponent<BrushListId>().SetBrushList(ThisName, BrushGenerator.Current.Brushes[i], i));
				NewBrush.GetComponent<BrushListId>().Controler = this;
			}

			foreach (Toggle tog in BrushToggles)
			{
				tog.isOn = false;
				//tog.group = ToogleGroup;
			}
			BrushToggles[0].isOn = true;
			SelectedFalloff = 0;

			BrusheshLoaded = true;
		}

		void Clean()
		{
			BrusheshLoaded = false;
			foreach (Transform child in BrushListPivot) Destroy(child.gameObject);
		}

		#endregion

		#region Update tool
		bool PaintStarted = false;
		bool TerainChanged = false;
		float[,] beginHeights;

		Vector3 BeginMousePos;
		float StrengthBeginValue;
		bool ChangingStrength;
		float SizeBeginValue;
		bool ChangingSize;
		bool ChangingRotation;
		void Update()
		{
			Invert = Input.GetKey(KeyCode.LeftAlt);
			Smooth = Input.GetKey(KeyCode.LeftShift);
			KeepHeightsInOrder();

			if (CurrentPage != 0)
				return;

			if (PaintStarted && Input.GetMouseButtonUp(0))
			{
				ScmapEditor.SyncHeightmap(true);
				
			}

			if (Edit.MauseOnGameplay || ChangingStrength || ChangingSize || ChangingRotation)
			{
				if (!ChangingSize && (KeyboardManager.BrushStrengthHold() || ChangingStrength))
				{
					// Change Strength
					if (Input.GetMouseButtonDown(0))
					{
						ChangingStrength = true;
						BeginMousePos = Input.mousePosition;
						StrengthBeginValue = BrushStrength.value;
					}
					else if (Input.GetMouseButtonUp(0))
					{
						ChangingStrength = false;
					}
					if (ChangingStrength)
					{
						BrushStrength.SetValue((int)Mathf.Clamp(StrengthBeginValue - (BeginMousePos.x - Input.mousePosition.x), 0, 100));
						//BrushStrengthSlider.value = Mathf.Clamp(StrengthBeginValue - (BeginMousePos.x - Input.mousePosition.x), 0, 100);
						UpdateMenu(true);
						//UpdateBrushPosition(true);

					}
				}
				else if (KeyboardManager.BrushSizeHold() || ChangingSize)
				{
					// Change Size
					if (Input.GetMouseButtonDown(0))
					{
						ChangingSize = true;
						BeginMousePos = Input.mousePosition;
						SizeBeginValue = BrushSize.value;
					}
					else if (Input.GetMouseButtonUp(0))
					{
						ChangingSize = false;
					}
					if (ChangingSize)
					{
						BrushSize.SetValue(Mathf.Clamp(SizeBeginValue - (BeginMousePos.x - Input.mousePosition.x), 1, 256));
						//BrushSizeSlider.value = Mathf.Clamp(SizeBeginValue - (BeginMousePos.x - Input.mousePosition.x), 1, 256);
						UpdateMenu(true);
						UpdateBrushPosition(true);

					}
				}
				else if (KeyboardManager.BrushRotate() || ChangingRotation)
				{
					if (Input.GetMouseButtonDown(0))
					{
						ChangingRotation = true;
						BeginMousePos = Input.mousePosition;
						SizeBeginValue = BrushSize.value;
					}
					else if (Input.GetMouseButtonUp(0))
					{
						ChangingRotation = false;
					}
					if (ChangingRotation)
					{
						BrushRotation.SetValue((SizeBeginValue - (BeginMousePos.x - Input.mousePosition.x)) % 360);
						UpdateMenu(true);
						UpdateBrushPosition(true);
					}
				}
				else
				{
					if (!PaintStarted && Input.GetKey(KeyCode.LeftControl))
					{
						if (CameraControler.Current.DragStartedGameplay)
						{
							if (UpdateBrushPosition(false))
							{
							}
						}

						if (Input.GetMouseButtonDown(0))
						{
							BrushTarget.SetValue(CameraControler.GetLastScmHeight());
							UpdateMenu(true);
						}
						else if (Input.GetMouseButtonDown(1))
						{
							BrushMini.SetValue(CameraControler.GetLastScmHeight());
							UpdateMenu(true);
						}
						else if (Input.GetMouseButtonDown(2))
						{
							BrushMax.SetValue(CameraControler.GetLastScmHeight());
							UpdateMenu(true);
						}
					}
					else if (Edit.MauseOnGameplay && Input.GetMouseButtonDown(0))
					{
						if (UpdateBrushPosition(true))
						{
							GenerateControlTex.StopGenerateNormal();
							ScmapEditor.Current.TerrainMaterial.SetInteger("_GeneratingNormal", 1);
							PaintStarted = true;
							SymmetryPaint();
						}
					}
					else if (Input.GetMouseButton(0))
					{
						if (CameraControler.Current.DragStartedGameplay)
						{
							if (UpdateBrushPosition(false))
							{
							}
							SymmetryPaint();
						}
					}
					else if (Input.GetMouseButtonUp(0))
					{

					}
					else
					{
						UpdateBrushPosition(true);
					}
				}
			}

			if (!CameraControler.IsInputFieldFocused())// Ignore all unput
			{
				if (Input.GetMouseButton(0))
				{
				}
				else if (KeyboardManager.SwitchTypeNext())
				{
					int SelectedBrush = 0;
					for (int i = 0; i < BrushTypes.Length; i++)
					{
						if (BrushTypes[i].isOn)
						{
							SelectedBrush = i;
							//BrushTypes[i].isOn = false;
						}
					}

					SelectedBrush++;
					if (SelectedBrush >= BrushTypes.Length)
						SelectedBrush = 0;

					BrushTypes[SelectedBrush].isOn = true;
				}
				else if (KeyboardManager.SwitchType1())
				{
					BrushTypes[0].isOn = true;
				}
				else if (KeyboardManager.SwitchType2())
				{
					BrushTypes[1].isOn = true;
				}
				else if (KeyboardManager.SwitchType3())
				{
					BrushTypes[2].isOn = true;
				}
				else if (KeyboardManager.SwitchType4())
				{
					BrushTypes[3].isOn = true;
				}

				if (KeyboardManager.IncreaseTarget())
				{
					if (BrushTarget.value < MapTop)
						BrushTarget.SetValue((int)BrushTarget.value + 1);
				}
				else if (KeyboardManager.DecreaseTarget())
				{
					if (BrushTarget.value > 0)
						BrushTarget.SetValue((int)BrushTarget.value - 1);
				}
			}


			if (Input.GetMouseButtonUp(0))
			{
				if (TerainChanged)
				{
					Undo.RegisterUndo(new UndoHistory.HistoryTerrainHeight(), new UndoHistory.HistoryTerrainHeight.TerrainHeightHistoryParameter(beginHeights));
					TerainChanged = false;
				}

				if (Painting)
				{
					Painting = false;
					RegenerateMaps();
				}

				PaintStarted = false;
			}



			BrushGenerator.RegeneratePaintBrushIfNeeded();
		}
		public float NormalizedMin = 0;
		public float NormalizedMax = 1;

		/// The map's full height in metres. FA maps were 256 tall, and the
		/// brush fields started at 256; every brush clamps the ground under it
		/// to [Min height, Max height], so on a 410 m Sanctuary map a stroke
		/// over high ground cut it down to 256 m.
		static float MapTop => ScmapEditor.Current.Data.size.y * 10f;

		/// On map load: min/max span the whole map, target stays inside it.
		public void FitHeightRange()
		{
			BrushMini.SetValue(0f);
			BrushMax.SetValue(MapTop);
			if (BrushTarget.value > MapTop) BrushTarget.SetValue(MapTop);
			NormalizedMin = 0;
			NormalizedMax = 1;
			lastTarget = float.NaN;
		}

		/// Keeps min <= target <= max, so the range can't silently stop the
		/// Standard brush (Standard moves towards the target, clamped to
		/// min..max: a stray Ctrl+middle-click that set max below the target
		/// used to leave it doing nothing). A new target widens the range to
		/// take it in; a new min or max pulls the target inside, where it shows.
		float lastTarget = float.NaN, lastMin = float.NaN, lastMax = float.NaN;
		void KeepHeightsInOrder()
		{
			if (BrushTarget == null || BrushMini == null || BrushMax == null) return;
			float t = BrushTarget.value, mn = BrushMini.value, mx = BrushMax.value;
			if (float.IsNaN(lastTarget)) { lastTarget = t; lastMin = mn; lastMax = mx; }
			bool changed = false;
			if (t != lastTarget)
			{
				if (t < mn) { mn = t; changed = true; }
				if (t > mx) { mx = t; changed = true; }
			}
			else if (mn != lastMin || mx != lastMax)
			{
				if (mn > mx) { if (mn != lastMin) mx = mn; else mn = mx; changed = true; }
				if (t < mn || t > mx) { t = Mathf.Clamp(t, mn, mx); BrushTarget.SetValue(t); }
			}
			if (changed) { BrushMini.SetValue(mn); BrushMax.SetValue(mx); }
			if (changed || t != lastTarget || mn != lastMin || mx != lastMax)
			{
				lastTarget = t; lastMin = mn; lastMax = mx;
				UpdateMenu(true);
			}
		}

		int LastRotation = 0;
		public void UpdateMenu(bool Slider = false)
		{
			if (Slider)
			{

			}

			NormalizedMin = BrushMini.value / ScmapEditor.Current.Data.size.y / 10f;
			NormalizedMax = BrushMax.value / ScmapEditor.Current.Data.size.y / 10f;

			if (LastRotation != BrushRotation.intValue)
			{
				LastRotation = BrushRotation.intValue;
				if (LastRotation == 0)
				{
					BrushGenerator.Current.RotatedBrush = BrushGenerator.Current.Brushes[SelectedFalloff];
				}
				else
				{
					BrushGenerator.Current.RotatedBrush = BrushGenerator.rotateTexture(BrushGenerator.Current.Brushes[SelectedFalloff], LastRotation);
				}

				TerrainMaterial.SetTexture("_BrushTex", (Texture)BrushGenerator.Current.RotatedBrush);
				BrushGenerator.RegeneratePaintBrushIfNeeded(true);
			}
		}
		#endregion

		#region Set Heightmap

		public void SetTerrainHeight()
		{
			int h = ScmapEditor.Current.Teren.terrainData.heightmapResolution;
			int w = ScmapEditor.Current.Teren.terrainData.heightmapResolution;
			ScmapEditor.GetAllHeights(ref beginHeights);

			float Value = float.Parse(TerrainSet.text) * 0.1f;
			Value /= ScmapEditor.TerrainHeight;

			float[,] heights = ScmapEditor.Current.Teren.terrainData.GetHeights(0, 0, ScmapEditor.Current.Teren.terrainData.heightmapResolution, ScmapEditor.Current.Teren.terrainData.heightmapResolution);

			for (int i = 0; i < ScmapEditor.Current.Teren.terrainData.heightmapResolution; i++)
			{
				for (int j = 0; j < ScmapEditor.Current.Teren.terrainData.heightmapResolution; j++)
				{
					heights[i, j] = Value;
				}
			}

			Undo.RegisterUndo(new UndoHistory.HistoryTerrainHeight(), new UndoHistory.HistoryTerrainHeight.TerrainHeightHistoryParameter(beginHeights));

			ScmapEditor.SetAllHeights(heights);

			//ScmapEditor.Current.Teren.terrainData.SetHeights(0, 0, heights);
			RegenerateMaps();
			OnTerrainChanged();

		}

		public void AddTerrainHeight()
		{
			int h = ScmapEditor.Current.Teren.terrainData.heightmapResolution;
			int w = ScmapEditor.Current.Teren.terrainData.heightmapResolution;
			ScmapEditor.GetAllHeights(ref beginHeights);
			Undo.RegisterUndo(new UndoHistory.HistoryTerrainHeight(), new UndoHistory.HistoryTerrainHeight.TerrainHeightHistoryParameter(beginHeights));

			float Value = float.Parse(TerrainAdd.text) * 0.1f;
			Value /= ScmapEditor.TerrainHeight;

			float[,] heights = ScmapEditor.Current.Teren.terrainData.GetHeights(0, 0, ScmapEditor.Current.Teren.terrainData.heightmapResolution, ScmapEditor.Current.Teren.terrainData.heightmapResolution);

			for (int i = 0; i < ScmapEditor.Current.Teren.terrainData.heightmapResolution; i++)
			{
				for (int j = 0; j < ScmapEditor.Current.Teren.terrainData.heightmapResolution; j++)
				{
					heights[i, j] += Value;
				}
			}
			ScmapEditor.SetAllHeights(heights);
			//ScmapEditor.Current.Teren.terrainData.SetHeights(0, 0, heights);
			RegenerateMaps();
			OnTerrainChanged();
		}

		/// Raw value per unit of normalised height. Sanctuary's heightmap.raw
		/// divides by 65536 (SanHeightmap.RawScale); FA's 32768 doubled or
		/// halved every height going in or out.
		static double RawHeightScale => Sanctuary.SanctuaryMapLoader.IsActive ? Sanctuary.MapFormat.SanHeightmap.RawScale : ScmapEditor.HeightResize;
		static ushort ToRaw(float v) => (ushort)Mathf.Clamp((float)System.Math.Round(v * RawHeightScale), 0f, 65535f);

		/// A 16-bit greyscale PNG laid out as the game's own editor writes it
		/// (MapEditorTerrain.ExportPngHeightmap): north at the top, 0..1 = the
		/// map's whole height range.
		internal static void WritePngHeightmap(string path, float[,] data)
		{
			int h = data.GetLength(0), w = data.GetLength(1);
			var tex = new Texture2D(w, h, UnityEngine.Experimental.Rendering.GraphicsFormat.R16_UNorm, UnityEngine.Experimental.Rendering.TextureCreationFlags.None);
			var px = new ushort[w * h];
			for (int y = 0; y < h; y++)
				for (int x = 0; x < w; x++)
					px[x + y * w] = (ushort)Mathf.Clamp(Mathf.RoundToInt(data[y, x] * 65535f), 0, 65535);
			tex.SetPixelData(px, 0);
			tex.Apply(false);
			File.WriteAllBytes(path, tex.EncodeToPNG());
			Destroy(tex);
		}

		/// The reverse, resampled to the terrain's resolution if it differs.
		internal static bool ReadPngHeightmap(string path, float[,] data)
		{
			int h = data.GetLength(0), w = data.GetLength(1);
			float[,] img;
			int iw, ih;
			try { img = Sanctuary.MapFormat.SanPng.ReadFirstChannel(File.ReadAllBytes(path), out iw, out ih); }
			catch (System.Exception e) { Debug.LogWarning("Heightmap PNG: " + e.Message); return false; }
			// Image row 0 is the top (north); terrain row 0 is south.
			for (int y = 0; y < h; y++)
				for (int x = 0; x < w; x++)
				{
					if (iw == w && ih == h) { data[y, x] = img[h - 1 - y, x]; continue; }
					float fx = (x + 0.5f) / w * iw - 0.5f, fy = (h - 1 - y + 0.5f) / h * ih - 0.5f;
					int x0 = Mathf.Clamp(Mathf.FloorToInt(fx), 0, iw - 1), y0 = Mathf.Clamp(Mathf.FloorToInt(fy), 0, ih - 1);
					int x1 = Mathf.Min(x0 + 1, iw - 1), y1 = Mathf.Min(y0 + 1, ih - 1);
					float tx = Mathf.Clamp01(fx - x0), ty = Mathf.Clamp01(fy - y0);
					data[y, x] = Mathf.Lerp(Mathf.Lerp(img[y0, x0], img[y0, x1], tx), Mathf.Lerp(img[y1, x0], img[y1, x1], tx), ty);
				}
			Debug.Log($"Heightmap PNG {iw}x{ih} read into {w}x{h}");
			return true;
		}

		public void ExportHeightmap()
		{
			var extensions = new[]
			{
				new ExtensionFilter("16-bit PNG (the game's editor)", new string[]{"png" }),
				new ExtensionFilter("Heightmap", new string[]{"raw" }),
				new ExtensionFilter("WM Heightmap", new string[]{"r16" })
			};

			var paths = StandaloneFileBrowser.SaveFilePanel("Export heightmap", DefaultPath, "heightmap", extensions);


			if (paths == null || string.IsNullOrEmpty(paths))
				return;


			int h = ScmapEditor.Current.Teren.terrainData.heightmapResolution;
			int w = ScmapEditor.Current.Teren.terrainData.heightmapResolution;

			float[,] data = ScmapEditor.Current.Teren.terrainData.GetHeights(0, 0, w, h);

			if (paths.ToLower().EndsWith(".png"))
			{
				WritePngHeightmap(paths, data);
				EnvPaths.SetLastPath(ExportPathKey, System.IO.Path.GetDirectoryName(paths));
				GenericInfoPopup.ShowInfo("Heightmap export success!\n" + System.IO.Path.GetFileName(paths));
				return;
			}

			using (BinaryWriter writer = new BinaryWriter(new System.IO.FileStream(paths, System.IO.FileMode.Create)))
			{
				for (int y = 0; y < h; y++)
				{
					for (int x = 0; x < w; x++)
					{
						// float v = (float)(((double)reader.ReadUInt16() - 0.5) / (double)HeightConversion); << Import

						ushort ThisPixel = ToRaw(data[h - (y + 1), x]);
						writer.Write(System.BitConverter.GetBytes(ThisPixel));
					}
				}
				writer.Close();
			}
			EnvPaths.SetLastPath(ExportPathKey, System.IO.Path.GetDirectoryName(paths));
			GenericInfoPopup.ShowInfo("Heightmap export success!\n" + System.IO.Path.GetFileName(paths));
		}

		public Texture2D ExportAs;
		const string ExportPathKey = "TerrainHeightmapExport";
		static string DefaultPath
		{
			get
			{
				string ToReturn = EnvPaths.GetLastPath(ExportPathKey, EnvPaths.GetMapsPath() + MapLuaParser.Current.FolderName);
				Debug.Log("Default path: " + EnvPaths.GetMapsPath() + MapLuaParser.Current.FolderName);
				Debug.Log("Last path: " + ToReturn);

				if (string.IsNullOrEmpty(ToReturn) || !Directory.Exists(ToReturn))
				{
					Debug.Log("Send my documents " + EnvPaths.MyDocuments);
					return EnvPaths.MyDocuments;
				}

				return ToReturn;
			}
		}

		public void ExportWithSizeHeightmap()
		{

			int scale = int.Parse(TerrainScale.text);
			scale = Mathf.Clamp(scale, 129, 2049);

			//string Filename = EnvPaths.GetMapsPath() + MapLuaParser.Current.FolderName + "/heightmap.raw";

			var extensions = new[]
{
				new ExtensionFilter("Heightmap", new string[]{"raw" })
				//new ExtensionFilter("Stratum mask", "raw, bmp")
			};

			var paths = StandaloneFileBrowser.SaveFilePanel("Export heightmap scalled", DefaultPath, "heightmap", extensions);


			if (paths == null || string.IsNullOrEmpty(paths))
				return;

			float h = ScmapEditor.Current.Teren.terrainData.heightmapResolution;
			float w = ScmapEditor.Current.Teren.terrainData.heightmapResolution;

			float[,] data = ScmapEditor.Current.Teren.terrainData.GetHeights(0, 0, (int)w, (int)h);

			ExportAs = new Texture2D((int)w, (int)h, TextureFormat.RGB24, false, true);

			Debug.Log(w + ", " + h);

			float HeightValue = 1;
			HeightValue = float.Parse(TerrainScale_HeightValue.text);
			if (HeightValue < 0) HeightValue = 1;

			for (int y = 0; y < h; y++)
			{
				for (int x = 0; x < w; x++)
				{
					float Value = data[y, x];// / HeightConversion;

					if (TerrainScale_Height.isOn)
					{
						Value *= HeightValue;
					}
					//float ColorR = (Mathf.Floor(Value) * (1f / 255f));
					//float ColorG = (Value - Mathf.Floor(Value));

					ExportAs.SetPixel((int)(h - (y + 1)), x, new Color(Value, 0, 0));
				}
			}
			ExportAs.Apply();

			bool differentSize = w != scale || h != scale;

			h = scale;
			w = scale;

			using (BinaryWriter writer = new BinaryWriter(new System.IO.FileStream(paths, System.IO.FileMode.Create)))
			{
				Color pixel = Color.black;

				for (int y = 0; y < h; y++)
				{
					for (int x = 0; x < w; x++)
					{
						if (differentSize)
							pixel = ExportAs.GetPixelBilinear(y / h, x / w);
						else
							pixel = ExportAs.GetPixel(y, x);
						//float value = (pixel.r + pixel.g * (1f / 255f));
						float value = pixel.r;
						//uint ThisPixel = (uint)(value * HeightConversion);
						ushort ThisPixel = ToRaw(value);
						writer.Write(System.BitConverter.GetBytes(ThisPixel));
					}
				}
				writer.Close();
			}
			//ExportAs = null;
			EnvPaths.SetLastPath(ExportPathKey, System.IO.Path.GetDirectoryName(paths));

			GenericInfoPopup.ShowInfo("Rescaled Heightmap export success!\n" + System.IO.Path.GetFileName(paths));
		}

		public void ImportHeightmap()
		{
			var extensions = new[]
			{
				new ExtensionFilter("Heightmap", new string[]{"png", "raw", "r16", "bmp" })
			};

			var paths = StandaloneFileBrowser.OpenFilePanel("Import heightmap", DefaultPath, extensions, false);


			if (paths == null || paths.Length == 0 || string.IsNullOrEmpty(paths[0]))
				return;

			int h = ScmapEditor.Current.Teren.terrainData.heightmapResolution;
			int w = ScmapEditor.Current.Teren.terrainData.heightmapResolution;
			ScmapEditor.GetAllHeights(ref beginHeights);
			Undo.RegisterUndo(new UndoHistory.HistoryTerrainHeight(), new UndoHistory.HistoryTerrainHeight.TerrainHeightHistoryParameter(beginHeights));


			float[,] data = new float[h, w];
			//float[,] old = ScmapEditor.Current.Teren.terrainData.GetHeights(0, 0, w, h);

			if (paths[0].ToLower().EndsWith("png"))
			{
				if (!ReadPngHeightmap(paths[0], data))
				{
					GenericPopup.ShowPopup(GenericPopup.PopupTypes.Error, "Error", "Couldn't read that PNG.", "OK", null);
					return;
				}
			}
			else if (paths[0].ToLower().EndsWith("bmp"))
			{
				BMPLoader loader = new BMPLoader();
				BMPImage img = loader.LoadBMP(paths[0]);
				Debug.Log(img.info.compressionMethod + ", " + img.info.nBitsPerPixel + ", " + img.rMask + ", " + img.imageData[0].r);
				Texture2D ImportedImage = img.ToTexture2D();


				if (ImportedImage.width != h || ImportedImage.height != w)
				{
					Debug.Log("Wrong size");
					TextureScale.Bilinear(ImportedImage, h, w);
					ImportedImage.Apply(false);
				}

				Color[] ImportedColors = ImportedImage.GetPixels();

				for (int y = 0; y < h; y++)
				{
					for (int x = 0; x < w; x++)
					{
						data[y, x] = (float)ImportedColors[x + y * w].r / 0.567f; // 0.58
					}
				}
			}
			else
			{
				using (var file = System.IO.File.OpenRead(paths[0]))
				using (var reader = new System.IO.BinaryReader(file))
				{
					long CheckValue = 2;
					CheckValue *= (long)(w);
					CheckValue *= (long)(h);
					long FileLength = file.Length;

					if (FileLength != CheckValue)
					{
						reader.Dispose();
						file.Dispose();
						GenericPopup.ShowPopup(GenericPopup.PopupTypes.Error, "Error", "Selected heightmap has wrong size. Remember that heightmaps need to be map size plus one. E.g. 513px.\nFilesize is: " + FileLength + " Byte, should be: " + CheckValue + " Byte.", "OK", null);
						return;
					}

					for (int y = 0; y < h; y++)
					{
						for (int x = 0; x < w; x++)
						{
							float v = (float)(reader.ReadUInt16() / RawHeightScale);
							data[h - (y + 1), x] = v;
						}
					}
				}
			}

			//ScmapEditor.Current.Teren.terrainData.SetHeights(0, 0, data);
			ScmapEditor.SetAllHeights(data);
			RegenerateMaps();
			OnTerrainChanged();
			EnvPaths.SetLastPath(ExportPathKey, Path.GetDirectoryName(paths[0]));
			GenericInfoPopup.ShowInfo("Heightmap import success!\n" + Path.GetFileName(paths[0]));
		}
		#endregion

		public void RegenerateMaps()
		{
			GenerateControlTex.GenerateWater();
			GenerateControlTex.GenerateNormal();

		}

		#region Brush Update
		int SelectedBrush = 0;
		public void ChangeBrush(int id)
		{
			if (gameObject.activeSelf && BrushTypes[id].isOn)
			{
				SelectedBrush = id;
			}
		}

		int SelectedFalloff = 0;
		public void ChangeFalloff(int id)
		{
			if (!gameObject.activeSelf)
				return;

			SelectedFalloff = id;

			for (int i = 0; i < BrushToggles.Count; i++)
			{
				if (i == SelectedFalloff)
					continue;
				BrushToggles[i].isOn = false;
			}
			LastRotation = BrushRotation.intValue;

			BrushGenerator.SetFalloff(SelectedFalloff, LastRotation);

			TerrainMaterial.SetTexture("_BrushTex", (Texture)BrushGenerator.Current.RotatedBrush);
			//BrushGenerator.RegeneratePaintBrushIfNeeded(true);
		}


		Vector3 BrushPos;
		Vector3 MouseBeginClick;
		bool UpdateBrushPosition(bool Forced = false)
		{
			//Debug.Log(Vector3.Distance(MouseBeginClick, Input.mousePosition));
			if (Forced || Vector3.Distance(MouseBeginClick, Input.mousePosition) > 1) { }
			else
			{
				return false;
			}
			float SizeXprop = MapLuaParser.GetMapSizeX() / 512f;
			float SizeZprop = MapLuaParser.GetMapSizeY() / 512f;
			float BrushSizeValue = BrushSize.value;


			MouseBeginClick = Input.mousePosition;
			Ray ray = Camera.main.ScreenPointToRay(Input.mousePosition);
			RaycastHit hit;
			if (Physics.Raycast(ray, out hit, 2000, TerrainMask))
			{
				BrushPos = hit.point;
				BrushPos.y = ScmapEditor.Current.Teren.SampleHeight(BrushPos);

				Vector3 tempCoord = ScmapEditor.Current.Teren.gameObject.transform.InverseTransformPoint(BrushPos);
				Vector3 coord = Vector3.zero;

				float SizeX = (int)((BrushSizeValue / SizeXprop) * 100) * 0.01f;
				float SizeZ = (int)((BrushSizeValue / SizeZprop) * 100) * 0.01f;
				coord.x = (tempCoord.x - SizeX * MapLuaParser.GetMapSizeX() * 0.0001f) / ScmapEditor.Current.Teren.terrainData.size.x;
				coord.z = (tempCoord.z - SizeZ * MapLuaParser.GetMapSizeY() * 0.0001f) / ScmapEditor.Current.Teren.terrainData.size.z;

				TerrainMaterial.SetFloat("_BrushSize", BrushSizeValue / ((SizeXprop + SizeZprop) / 2f));
				TerrainMaterial.SetFloat("_BrushUvX", coord.x);
				TerrainMaterial.SetFloat("_BrushUvY", coord.z);

				return true;
			}
			return false;
		}
		#endregion


		#region Painting
		bool _Painting = false;
		bool Painting
		{
			set
			{
				_Painting = value;
				TerrainMaterial.SetInteger("_BrushPainting", _Painting ? (1) : (0));
			}
			get
			{
				return _Painting;
			}
		}

		void SymmetryPaint()
		{
			Painting = true;
			BrushGenerator.Current.GenerateSymmetry(BrushPos);

			for (int i = 0; i < BrushGenerator.Current.PaintPositions.Length; i++)
			{
				Paint(BrushGenerator.Current.PaintPositions[i], i);
			}
		}

		void Paint(Vector3 AtPosition, int id = 0)
		{
			int BrushPaintType = SelectedBrush;


			if (Smooth)
				BrushPaintType = 2; // Smooth



			int hmWidth = ScmapEditor.Current.Teren.terrainData.heightmapResolution;
			int hmHeight = ScmapEditor.Current.Teren.terrainData.heightmapResolution;

			Vector3 tempCoord = ScmapEditor.Current.Teren.gameObject.transform.InverseTransformPoint(AtPosition);
			Vector3 coord = Vector3.zero;
			coord.x = tempCoord.x / ScmapEditor.Current.Teren.terrainData.size.x;
			//coord.y = tempCoord.y / ScmapEditor.Current.Teren.terrainData.size.y;
			coord.z = tempCoord.z / ScmapEditor.Current.Teren.terrainData.size.z;

			if (coord.x > 1) return;
			if (coord.x < 0) return;
			if (coord.z > 1) return;
			if (coord.z < 0) return;


			// get the position of the terrain heightmap where this game object is
			int posXInTerrain = (int)(coord.x * hmWidth);
			int posYInTerrain = (int)(coord.z * hmHeight);
			// we set an offset so that all the raising terrain is under this game object
			int size = BrushSize.intValue;

			if (BrushPaintType == 2 && size < 8)
				size = 8;


			int offset = size / 2;
			// get the heights of the terrain under this game object

			// Horizontal Brush Offsets
			int OffsetLeft = 0;
			if (posXInTerrain - offset < 0) OffsetLeft = Mathf.Abs(posXInTerrain - offset);
			int OffsetRight = 0;
			if (posXInTerrain - offset + size > ScmapEditor.Current.Teren.terrainData.heightmapResolution) OffsetRight = posXInTerrain - offset + size - ScmapEditor.Current.Teren.terrainData.heightmapResolution;

			// Vertical Brush Offsets
			int OffsetDown = 0;
			if (posYInTerrain - offset < 0) OffsetDown = Mathf.Abs(posYInTerrain - offset);
			int OffsetTop = 0;
			if (posYInTerrain - offset + size > ScmapEditor.Current.Teren.terrainData.heightmapResolution) OffsetTop = posYInTerrain - offset + size - ScmapEditor.Current.Teren.terrainData.heightmapResolution;

			//float[,] heights = ScmapEditor.Current.Teren.terrainData.GetHeights(posXInTerrain - offset + OffsetLeft, posYInTerrain - offset + OffsetDown, (size - OffsetLeft) - OffsetRight, (size - OffsetDown) - OffsetTop);

			int GetX = posXInTerrain - offset + OffsetLeft;
			int GetY = posYInTerrain - offset + OffsetDown;


			int SizeDown = (size - OffsetDown) - OffsetTop;
			int SizeLeft = (size - OffsetLeft) - OffsetRight;

			ScmapEditor.GetValues(GetX, GetY, SizeDown, SizeLeft);


			float CenterHeight = 0;

			int i = 0;
			int j = 0;
			int x = 0;
			int y = 0;
			float SampleBrush = 0;
			float PixelPower = 0;

			if (SelectedBrush == 1)
			{
				float Count = 0;
				for (i = 0; i < ScmapEditor.LastGetWidth; i++)
				{
					for (j = 0; j < ScmapEditor.LastGetHeight; j++)
					{
						// Brush strength
						x = (int)(((i + OffsetDown) / (float)size) * BrushGenerator.Current.PaintImageWidths[id]);
						y = (int)(((j + OffsetLeft) / (float)size) * BrushGenerator.Current.PaintImageHeights[id]);

						if (x < 0 || y < 0 || x >= BrushGenerator.Current.PaintImageWidths[id] || y >= BrushGenerator.Current.PaintImageHeights[id])
							continue;
						SampleBrush = Mathf.Clamp01(BrushGenerator.Current.Values[id][y + BrushGenerator.Current.PaintImageHeights[id] * x] - 0.0255f);
						CenterHeight += ScmapEditor.ReturnValues[i, j] * SampleBrush;
						Count += SampleBrush;
					}
				}
				CenterHeight /= Count;
			}
			else if (SelectedBrush == 3)
			{
				float Count = 0;
				for (i = 0; i < ScmapEditor.LastGetWidth; i++)
				{
					for (j = 0; j < ScmapEditor.LastGetHeight; j++)
					{
						// Brush strength
						x = (int)(((i + OffsetDown) / (float)size) * BrushGenerator.Current.PaintImageWidths[id]);
						y = (int)(((j + OffsetLeft) / (float)size) * BrushGenerator.Current.PaintImageHeights[id]);

						if (x < 0 || y < 0 || x >= BrushGenerator.Current.PaintImageWidths[id] || y >= BrushGenerator.Current.PaintImageHeights[id])
							continue;
						SampleBrush = Mathf.Clamp01(BrushGenerator.Current.Values[id][y + BrushGenerator.Current.PaintImageHeights[id] * x] - 0.0255f);
						CenterHeight += ScmapEditor.ReturnValues[i, j] * SampleBrush;
						Count += SampleBrush;
					}
				}
				CenterHeight /= Count;
			}


			float TargetHeight = Mathf.Clamp((Invert ? MapTop : BrushTarget.value) / ScmapEditor.Current.Data.size.y / 10f, NormalizedMin, NormalizedMax);

			float BrushStrenghtValue = BrushStrength.value;
			//float PaintStrength = BrushStrenghtValue * 0.00005f * (Invert ? (-1) : 1);

			float StrengthMultiplier = 1;
			switch (BrushPaintType)
			{
				case 1: // Flatten
					StrengthMultiplier = BrushGenerator.Current.HeightmapBlurStrength.Evaluate(BrushStrenghtValue) * 0.00008f;
					break;
				case 2: // Smooth
					StrengthMultiplier = BrushGenerator.Current.HeightmapBlurStrength.Evaluate(BrushStrenghtValue) * Mathf.Clamp(size / 10f, 0, 20) * 0.01f;
					break;
				case 3: // Sharp
					StrengthMultiplier = BrushGenerator.Current.HeightmapBlurStrength.Evaluate(BrushStrenghtValue) * 0.00008f;
					break;
				default:
					StrengthMultiplier = BrushGenerator.Current.HeightmapPaintStrength.Evaluate(BrushStrenghtValue) * 0.00008f * (Invert ? (-1) : 1);
					break;
			}

			//float SizeSmooth = Mathf.Clamp01(size / 10f) * 15;

			for (i = 0; i < ScmapEditor.LastGetWidth; i++)
			{
				for (j = 0; j < ScmapEditor.LastGetHeight; j++)
				{
					// Brush strength
					x = (int)(((i + OffsetDown) / (float)size) * BrushGenerator.Current.PaintImageWidths[id]);
					y = (int)(((j + OffsetLeft) / (float)size) * BrushGenerator.Current.PaintImageHeights[id]);

					if (x < 0 || y < 0 || x >= BrushGenerator.Current.PaintImageWidths[id] || y >= BrushGenerator.Current.PaintImageHeights[id])
						continue;
					SampleBrush = Mathf.Clamp01(BrushGenerator.Current.Values[id][y + BrushGenerator.Current.PaintImageHeights[id] * x] - 0.0255f);


					if (SampleBrush > 0)
					{
						//if (i < 0 || j < 0 || i >= ScmapEditor.LastGetWidth || j >= ScmapEditor.LastGetHeight)
						//	continue;

						switch (BrushPaintType)
						{
							case 1: // Flatten
								PixelPower = Mathf.Pow(Mathf.Abs(ScmapEditor.ReturnValues[i, j] - CenterHeight), 0.454545f) + 1;
								PixelPower /= 2f;
								ScmapEditor.ReturnValues[i, j] = MoveToValue(ScmapEditor.ReturnValues[i, j], CenterHeight, StrengthMultiplier * SampleBrush * PixelPower, 0, ScmapEditor.MaxElevation);
								break;
							case 2: // Smooth
								CenterHeight = GetNearValues(ref ScmapEditor.ReturnValues, i, j);
								PixelPower = Mathf.Pow(Mathf.Abs(ScmapEditor.ReturnValues[i, j] - CenterHeight), 0.454545f) + 1;
								PixelPower /= 2f;
								ScmapEditor.ReturnValues[i, j] = Mathf.Lerp(ScmapEditor.ReturnValues[i, j], CenterHeight, PixelPower * StrengthMultiplier * Mathf.Pow(SampleBrush, 2));
								break;
							case 3: // Sharp
								PixelPower = Mathf.Pow(Mathf.Abs(ScmapEditor.ReturnValues[i, j] - CenterHeight), 0.454545f) + 1;
								PixelPower /= 2f;
								ScmapEditor.ReturnValues[i, j] = MoveToValue(ScmapEditor.ReturnValues[i, j], CenterHeight, -StrengthMultiplier * SampleBrush * PixelPower, NormalizedMin, NormalizedMax);
								break;
							default:
								ScmapEditor.ReturnValues[i, j] = MoveToValue(ScmapEditor.ReturnValues[i, j], TargetHeight, SampleBrush * StrengthMultiplier, NormalizedMin, NormalizedMax);
								break;
						}

						/*if (FafEditorSettings.IsHeightmapClamp)
						{
							if (ScmapEditor.ReturnValues[i, j] > HeightmapMax)
								ScmapEditor.ReturnValues[i, j] = HeightmapMax;
							else if (ScmapEditor.ReturnValues[i, j] < HeightmapMin)
								ScmapEditor.ReturnValues[i, j] = HeightmapMin;
						}*/

					}
				}
			}

			// set the new height
			if (!TerainChanged)
			{
				ScmapEditor.GetAllHeights(ref beginHeights);

				TerainChanged = true;
			}

			//ScmapEditor.Current.Teren.terrainData.SetHeightsDelayLOD(posXInTerrain - offset + OffsetLeft, posYInTerrain - offset + OffsetDown, heights);

			ScmapEditor.ApplyChanges(GetX, GetY);

			//Markers.MarkersControler.UpdateMarkersHeights();

			OnTerrainChanged();
		}

		float MoveToValue(float current, float target, float speed, float min, float max)
		{
			current = Mathf.Clamp(current, min, max);

			if (current > target)
			{
				return Mathf.Clamp(current - speed, target, max);
			}
			else
			{
				return Mathf.Clamp(current + speed, min, target);
			}
		}


		public void OnTerrainChanged()
		{
			Markers.MarkersControler.UpdateMarkersHeights();

			if (ScmapEditor.Current.Slope)
				GenerateControlTex.Current.GenerateSlopeTexture();
		}

		float GetNearValues(ref float[,] heigths, int x, int y, int range = 1)
		{
			float ToReturn = 0f;
			float Count = 0;

			if (x > 0)
			{
				ToReturn += heigths[x - 1, y];
				Count++;
			}
			if (x < heigths.GetLength(0) - 1)
			{
				ToReturn += heigths[x + 1, y];
				Count++;
			}

			if (y > 0)
			{
				ToReturn += heigths[x, y - 1];
				Count++;
			}
			if (y < heigths.GetLength(1) - 1)
			{
				ToReturn += heigths[x, y + 1];
				Count++;
			}

			return ToReturn / Count;
		}
		#endregion
	}
}