// Frame cap: the editor used to keep the GPU at 100%.
//
// The project has vsync on, and with vsync Unity ignores
// Application.targetFrameRate, so the editor drew a frame for every refresh
// of the monitor (144 or 240 a second on a fast screen), even while idle.
// Now vsync is off and the frame rate is capped:
//  - 60 fps while you work, 15 fps when the editor is in the background;
//  - after IdleSeconds with no mouse, keyboard or window change, only every
//    IdleInterval-th frame is drawn (15 fps). Scripts still run every
//    frame, so jobs finish just as fast; any input brings full speed back
//    on the next frame.
//
using UnityEngine;
using UnityEngine.Rendering;

namespace Sanctuary
{
	public sealed class SanctuaryFrameCap : MonoBehaviour
	{
		public const int ForegroundFps = 60, BackgroundFps = 15;
		const float IdleSeconds = 2f;
		const int IdleInterval = 4;

		bool focused = true;
		// scripted runs (tests, screenshots) have no input: never idle there,
		// so a capture never reads a frame that wasn't drawn
		static readonly bool scripted = System.Array.Exists(System.Environment.GetCommandLineArgs(), a =>
			a.StartsWith("-test") || a == "-guideshots" || a == "-screenshot" || a == "-uitour" || a == "-uidump"
			|| a == "-previewdebug" || a == "-generate" || a == "-quit");
		static readonly bool fpsLog = System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-fpslog") >= 0;
		int updates, drawn; float logAt;
		float lastInput;
		Vector3 lastMouse;
		int lastW, lastH;

		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
		static void Boot()
		{
			var go = new GameObject("SanctuaryFrameCap");
			go.AddComponent<SanctuaryFrameCap>();
			DontDestroyOnLoad(go);
		}

		void Awake()
		{
			QualitySettings.vSyncCount = 0;
			Apply();
		}

		void OnApplicationFocus(bool on)
		{
			focused = on;
			lastInput = Time.unscaledTime;
			Apply();
		}

		void Update()
		{
			// something else (AppMenu) may set its own rate on enable
			if (QualitySettings.vSyncCount != 0) QualitySettings.vSyncCount = 0;
			var mouse = Input.mousePosition;
			if (Input.anyKey || Input.mouseScrollDelta != Vector2.zero || (mouse - lastMouse).sqrMagnitude > 0.25f
				|| Screen.width != lastW || Screen.height != lastH)
				lastInput = Time.unscaledTime;
			lastMouse = mouse; lastW = Screen.width; lastH = Screen.height;
			Apply();
			if (fpsLog)
			{
				updates++; if (OnDemandRendering.willCurrentFrameRender) drawn++;
				if (Time.unscaledTime - logAt >= 5)
				{
					float s = Time.unscaledTime - logAt;
					Debug.Log($"Sanctuary fps: {updates / s:0.0} updates, {drawn / s:0.0} drawn a second (focused {focused}, vsync {QualitySettings.vSyncCount}, target {Application.targetFrameRate}, interval {OnDemandRendering.renderFrameInterval})");
					updates = drawn = 0; logAt = Time.unscaledTime;
				}
			}
		}

		void Apply()
		{
			int fps = focused ? ForegroundFps : BackgroundFps;
			if (Application.targetFrameRate != fps) Application.targetFrameRate = fps;
			bool idle = focused && !scripted && Time.unscaledTime - lastInput > IdleSeconds;
			int interval = idle ? IdleInterval : 1;
			if (OnDemandRendering.renderFrameInterval != interval) OnDemandRendering.renderFrameInterval = interval;
		}
	}
}
