using BepInEx.Configuration;
using TMPro;
using UnityEngine;

namespace ComfortsUnknown.Performance;

internal sealed class FpsCounter : Feature
{
	private const float Interval = 0.5f;

	private const float Padding = 6f;

	internal static ConfigEntry<bool> Enabled;

	private GameObject _root;

	private RectTransform _box;

	private TextMeshProUGUI _text;

	private int _frames;

	private float _elapsed;

	public override void Bind(ConfigFile config)
	{
		Enabled = config.Bind("FpsCounter", "Show", defaultValue: true, "Show FPS, simple as that!");
		VideoSettings.Toggle(Enabled, "FPS counter", Enabled.Description.Description);
	}

	protected override void Update()
	{
		if (!Enabled.Value || PerformanceOverlay.Visible)
		{
			if (_root != null && _root.activeSelf)
			{
				_root.SetActive(value: false);
			}
			_frames = 0;
			_elapsed = 0f;
		}
		else
		{
			if (_root == null && !Create())
			{
				return;
			}
			if (!_root.activeSelf)
			{
				_root.SetActive(value: true);
			}
			_frames++;
			_elapsed += Time.unscaledDeltaTime;
			if (!(_elapsed < 0.5f))
			{
				int num = Mathf.RoundToInt((float)_frames / _elapsed);
				_frames = 0;
				_elapsed = 0f;
				TMP_FontAsset tMP_FontAsset = Game.UiFont();
				if (tMP_FontAsset != null && _text.font != tMP_FontAsset)
				{
					_text.font = tMP_FontAsset;
				}
				_text.text = num + " FPS";
				Vector2 preferredValues = _text.GetPreferredValues(_text.text);
				_box.sizeDelta = new Vector2(preferredValues.x + 12f, preferredValues.y + 12f);
			}
		}
	}

	private bool Create()
	{
		TMP_FontAsset tMP_FontAsset = Game.UiFont();
		if (tMP_FontAsset == null)
		{
			return false;
		}
		_box = ModCanvas.TopRightBox("ComfortsUnknown_Fps");
		_box.sizeDelta = new Vector2(80f, 30f);
		_root = _box.gameObject;
		GameObject gameObject = new GameObject("Text", typeof(RectTransform));
		RectTransform rectTransform = (RectTransform)gameObject.transform;
		rectTransform.SetParent(_box, worldPositionStays: false);
		rectTransform.anchorMin = Vector2.zero;
		rectTransform.anchorMax = Vector2.one;
		Vector2 offsetMin = (rectTransform.offsetMax = Vector2.zero);
		rectTransform.offsetMin = offsetMin;
		_text = gameObject.AddComponent<TextMeshProUGUI>();
		_text.font = tMP_FontAsset;
		_text.fontSize = 18f;
		_text.color = new Color(0.9f, 0.9f, 0.9f);
		_text.alignment = TextAlignmentOptions.Center;
		_text.enableWordWrapping = false;
		_text.raycastTarget = false;
		_text.text = "-- FPS";
		_frames = 0;
		_elapsed = 0f;
		return true;
	}
}
