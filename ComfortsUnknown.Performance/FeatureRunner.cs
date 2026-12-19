using System.Diagnostics;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ComfortsUnknown.Performance;

internal sealed class FeatureRunner : MonoBehaviour
{
	private void Start()
	{
		ShortMethods.AfterOthers();
		SceneManager.sceneLoaded += (Scene scene, LoadSceneMode mode) =>
		{
			ShortMethods.AfterOthers();
		};
	}

	private void Update()
	{
		long timestamp = Stopwatch.GetTimestamp();
		long num = timestamp;
		foreach (Feature feature in Plugin.Features)
		{
			feature.RunUpdate();
			long timestamp2 = Stopwatch.GetTimestamp();
			feature.Ticks += timestamp2 - num;
			num = timestamp2;
		}
		PerformanceOverlay.AddModTime(num - timestamp);
	}

	private void LateUpdate()
	{
		long timestamp = Stopwatch.GetTimestamp();
		long num = timestamp;
		foreach (Feature feature in Plugin.Features)
		{
			feature.RunLateUpdate();
			long timestamp2 = Stopwatch.GetTimestamp();
			feature.Ticks += timestamp2 - num;
			num = timestamp2;
		}
		PerformanceOverlay.AddModTime(num - timestamp);
	}

	private void FixedUpdate()
	{
		foreach (Feature feature in Plugin.Features)
		{
			feature.RunFixedUpdate();
		}
	}

	private void OnApplicationPause(bool paused)
	{
		foreach (Feature feature in Plugin.Features)
		{
			feature.RunApplicationPause(paused);
		}
	}
}
