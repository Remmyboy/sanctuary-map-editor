// Is the mouse over the map, as opposed to a panel?
//
// The editor keeps that in Editing.MauseOnGameplay, set by enter and exit
// events on a full-screen UI element behind every panel (the "map catcher").
// Our IMGUI windows take no part in those events, so each one clears the flag
// while the mouse is inside it and must put it back when the mouse leaves.
// Asking EventSystem.IsPointerOverGameObject() for that is wrong: the catcher
// is itself a UI object, so it answers "yes, over UI" everywhere on the map,
// and the flag stayed false until the mouse crossed a real panel - the props
// brush never showed and clicks on the map did nothing.
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Sanctuary
{
	public static class SanctuaryPointer
	{
		static readonly List<RaycastResult> hits = new List<RaycastResult>();
		static GameObject catcher;

		/// True when the topmost UI element under the mouse is the map catcher
		/// (or there is none). Doesn't know about IMGUI windows: callers check
		/// their own rectangles first.
		public static bool OverMap()
		{
			var es = EventSystem.current;
			if (es == null) return true;
			hits.Clear();
			es.RaycastAll(new PointerEventData(es) { position = Input.mousePosition }, hits);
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
	}
}
