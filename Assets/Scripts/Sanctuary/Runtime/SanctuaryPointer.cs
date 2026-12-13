// Is the mouse over the map, as opposed to a panel?
//
// The editor keeps that in Editing.MauseOnGameplay. The original editor set it only
// from enter and exit events on a full-screen UI element behind every panel
// (the "map catcher"), which miss cases: a map that opens under a still mouse
// never gets an "enter", so the flag stayed false (no zooming in, no brush)
// until the mouse crossed a panel. Our IMGUI windows take no part in those
// events at all. So the flag is now worked out every frame, before anything
// reads it: over the map when the topmost UI element under the mouse is the
// catcher (or there is none) and no IMGUI window that registered here holds
// the mouse.
//
// Asking EventSystem.IsPointerOverGameObject() for that is wrong: the catcher
// is itself a UI object, so it answers "yes, over UI" everywhere on the map.
//
// Also here: the editor keeps running (slowly) while another window has the
// focus, so it doesn't freeze half-drawn behind other windows and a roll
// carries on generating; and the click that brings the window back to the
// front doesn't paint or place anything.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Sanctuary
{
	public static class SanctuaryPointer
	{
		static readonly List<RaycastResult> hits = new List<RaycastResult>();
		static readonly List<Func<Vector2, bool>> windows = new List<Func<Vector2, bool>>();
		static GameObject catcher;

		/// An IMGUI window's "does it hold this point" test (GUI coordinates,
		/// y down). The test should check that the window is showing.
		public static void Register(Func<Vector2, bool> holds) { if (!windows.Contains(holds)) windows.Add(holds); }
		public static void Unregister(Func<Vector2, bool> holds) => windows.Remove(holds);

		/// The mouse in GUI coordinates (y down).
		public static Vector2 Gui => new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);

		/// True when a registered IMGUI window holds the mouse.
		public static bool OverWindow()
		{
			var g = Gui;
			for (int i = windows.Count - 1; i >= 0; i--)
			{
				try { if (windows[i](g)) return true; }
				catch (Exception) { windows.RemoveAt(i); } // its window was destroyed
			}
			return false;
		}

		/// True when the topmost UI element under the mouse is the map catcher
		/// (or there is none). Doesn't know about IMGUI windows: see OverWindow.
		public static bool OverMap() => OverMapAt(Input.mousePosition);

		public static bool OverMapAt(Vector2 screen)
		{
			var es = EventSystem.current;
			if (es == null) return true;
			hits.Clear();
			es.RaycastAll(new PointerEventData(es) { position = screen }, hits);
			if (hits.Count == 0) return true;
			var top = hits[0].gameObject;
			return top != null && (top == catcher || IsCatcher(top));
		}

		static bool IsCatcher(GameObject go)
		{
			var t = go.GetComponent<EventTrigger>();
			if (t == null) return false;
			foreach (var e in t.triggers)
				for (int i = 0; i < e.callback.GetPersistentEventCount(); i++)
					if (e.callback.GetPersistentMethodName(i) == "ChangePointerInGameplay" && e.eventID == EventTriggerType.PointerEnter)
					{
						catcher = go;
						return true;
					}
			return false;
		}

		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
		static void Boot()
		{
			var go = new GameObject("SanctuaryPointer");
			go.AddComponent<Tracker>();
			UnityEngine.Object.DontDestroyOnLoad(go);
		}

		/// Sets the flag each frame, before the editor's own scripts read it.
		[DefaultExecutionOrder(-900)]
		sealed class Tracker : MonoBehaviour
		{
			const int BackgroundFps = 15, ForegroundFps = 60;
			bool focused = true;
			// after the window comes back: no map clicks until the buttons are up
			bool swallow;
			float backAt;

			void Awake() => Application.runInBackground = true;

			void OnApplicationFocus(bool on)
			{
				if (on == focused) return;
				focused = on;
				Application.targetFrameRate = on ? ForegroundFps : BackgroundFps;
				// Alt-tab: the Alt release goes to the other window, so the editor
				// would go on reading Alt as held (inverted brushes, erase).
				Input.ResetInputAxes();
				if (on) { swallow = true; backAt = Time.unscaledTime; }
			}

			void Update()
			{
				var edit = MapLuaParser.Current?.EditMenu;
				if (edit == null) return;
				if (!focused) { edit.MauseOnGameplay = false; return; }
				if (swallow)
				{
					bool held = Input.GetMouseButton(0) || Input.GetMouseButton(1) || Input.GetMouseButton(2);
					// the focusing click can arrive a frame or two after the focus
					if (held || Time.unscaledTime - backAt < 0.2f) { edit.MauseOnGameplay = false; return; }
					swallow = false;
				}
				edit.MauseOnGameplay = OverMap() && !OverWindow();
			}
		}
	}
}
