using UnityEngine;
using UnityEngine.UI;

namespace ComfortsUnknown.Performance;

internal static class ModCanvas
{
	private static GameObject _root;

	internal static Transform Get()
	{
		if (_root != null)
		{
			return _root.transform;
		}
		_root = new GameObject("ComfortsUnknownPerformance_Screen", typeof(RectTransform))
		{
			hideFlags = HideFlags.HideAndDontSave
		};
		Object.DontDestroyOnLoad(_root);
		Canvas canvas = _root.AddComponent<Canvas>();
		canvas.renderMode = RenderMode.ScreenSpaceOverlay;
		canvas.sortingOrder = 32000;
		CanvasScaler canvasScaler = _root.AddComponent<CanvasScaler>();
		canvasScaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
		canvasScaler.referenceResolution = new Vector2(1920f, 1080f);
		canvasScaler.matchWidthOrHeight = 1f;
		return _root.transform;
	}

	internal static RectTransform TopRightBox(string name, float opacity = 0.45f)
	{
		GameObject gameObject = new GameObject(name, typeof(RectTransform), typeof(Image));
		RectTransform rectTransform = (RectTransform)gameObject.transform;
		rectTransform.SetParent(Get(), worldPositionStays: false);
		Vector2 vector = (rectTransform.pivot = new Vector2(1f, 1f));
		Vector2 anchorMin = (rectTransform.anchorMax = vector);
		rectTransform.anchorMin = anchorMin;
		rectTransform.anchoredPosition = new Vector2(-100f, -8f);
		Image component = gameObject.GetComponent<Image>();
		component.color = new Color(0f, 0f, 0f, opacity);
		component.raycastTarget = false;
		return rectTransform;
	}
}
