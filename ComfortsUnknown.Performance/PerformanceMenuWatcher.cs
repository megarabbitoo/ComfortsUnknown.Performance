using UnityEngine;

namespace ComfortsUnknown.Performance;

internal sealed class PerformanceMenuWatcher : MonoBehaviour
{
	private void OnDestroy()
	{
		VideoSettings.MenuClosed();
	}
}
