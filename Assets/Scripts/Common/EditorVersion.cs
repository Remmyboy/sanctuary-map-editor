using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;
using System.Collections;
using System;

public class EditorVersion : MonoBehaviour
{
	/// Shown on the start screen, in the status bar and in the readme.
	public const string Disclaimer = "Unofficial personal project. Not affiliated with or endorsed by the developers or publishers of Sanctuary: Shattered Sun.";

	private const string EditorBuildVersion = "v0.3.9"; // Sanctuary Map Editor; the FAF editor it grew from was v1.2
	private const string EditorPrereleaseTag = "";  // add rcX here for release candidates
	public bool SearchForNew = true;

	public static string Current => EditorPrereleaseTag.Length == 0 ? EditorBuildVersion : EditorBuildVersion + "-" + EditorPrereleaseTag;

	string VersionString
	{
		get
		{
			if (EditorPrereleaseTag.Length == 0)
				return EditorBuildVersion;

			return EditorBuildVersion + "-" + EditorPrereleaseTag;
		}
	}

	void Start()
	{
		GetComponent<Text>().text = VersionString;
		Debug.Log("Editor version: " + VersionString);
		// Updates: Sanctuary.SanctuaryUpdater checks the GitHub releases and installs them.
	}
}
