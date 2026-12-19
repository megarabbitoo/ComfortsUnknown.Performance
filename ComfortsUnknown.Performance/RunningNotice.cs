using BepInEx.Configuration;
using TMPro;
using UnityEngine;

namespace ComfortsUnknown.Performance;

internal sealed class RunningNotice : Feature
{
	internal static ConfigEntry<bool> Enabled;

	internal const string Line = "Comforts Unknown: Performance 0.1.11";

	private static readonly Color Green = new Color32(159, 214, 159, byte.MaxValue);

	private PreRunScript _menu;

	private TextMeshProUGUI _notice;

	private int _screenWidth;

	private int _screenHeight;

	public override void Bind(ConfigFile config)
	{
		Enabled = config.Bind("General", "ShowOnMainMenu", defaultValue: true, "Shows \"Comforts Unknown: Performance 0.1.11\" on the main menu, so you know it's running.");
		VideoSettings.Toggle(Enabled, "Show the mod on the main menu", "Shows the mod's name and version on the main menu, so you know it's running.");
	}

	protected override void Update()
	{
		PreRunScript instance = PreRunScript.instance;
		if (instance == null || instance.versionText == null)
		{
			return;
		}
		if (!Enabled.Value)
		{
			if (_notice != null && _notice.gameObject.activeSelf)
			{
				_notice.gameObject.SetActive(value: false);
			}
			return;
		}
		if (_notice == null || _menu != instance)
		{
			_menu = instance;
			_notice = Create(instance.versionText);
			_screenWidth = 0;
		}
		if (!_notice.gameObject.activeSelf)
		{
			_notice.gameObject.SetActive(value: true);
		}
		if (Screen.width != _screenWidth || Screen.height != _screenHeight)
		{
			_screenWidth = Screen.width;
			_screenHeight = Screen.height;
			Place(instance.versionText, _notice);
		}
	}

	private static TextMeshProUGUI Create(TextMeshProUGUI version)
	{
		GameObject gameObject = new GameObject("ComfortsUnknownPerformance_Notice", typeof(RectTransform));
		gameObject.transform.SetParent(version.transform.parent, worldPositionStays: false);
		gameObject.transform.SetSiblingIndex(version.transform.GetSiblingIndex() + 1);
		TextMeshProUGUI textMeshProUGUI = gameObject.AddComponent<TextMeshProUGUI>();
		textMeshProUGUI.font = version.font;
		textMeshProUGUI.fontSharedMaterial = version.fontSharedMaterial;
		textMeshProUGUI.enableAutoSizing = false;
		textMeshProUGUI.color = Green;
		textMeshProUGUI.alignment = TextAlignmentOptions.BottomRight;
		textMeshProUGUI.enableWordWrapping = false;
		textMeshProUGUI.overflowMode = TextOverflowModes.Overflow;
		textMeshProUGUI.richText = false;
		textMeshProUGUI.raycastTarget = false;
		textMeshProUGUI.text = "Comforts Unknown: Performance 0.1.11";
		return textMeshProUGUI;
	}

	private static void Place(TextMeshProUGUI version, TextMeshProUGUI notice)
	{
		version.ForceMeshUpdate();
		notice.fontSize = version.fontSize * 0.8f;
		Bounds textBounds = version.textBounds;
		RectTransform rectTransform = notice.rectTransform;
		Vector2 vector = (rectTransform.pivot = new Vector2(1f, 0f));
		Vector2 anchorMin = (rectTransform.anchorMax = vector);
		rectTransform.anchorMin = anchorMin;
		rectTransform.sizeDelta = notice.GetPreferredValues("Comforts Unknown: Performance 0.1.11");
		rectTransform.position = version.rectTransform.TransformPoint(new Vector3(textBounds.min.x - version.fontSize * 0.8f, textBounds.min.y, 0f));
	}
}
