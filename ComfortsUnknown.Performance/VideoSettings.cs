using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ComfortsUnknown.Performance;

internal static class VideoSettings
{
	[HarmonyPatch(typeof(Settings), "DefaultSettings")]
	private static class DefaultSettingsPatch
	{
		private static void Postfix(List<Setting> __result)
		{
			AppendTo(__result);
		}
	}

	[HarmonyPatch(typeof(Settings), "LoadSettings")]
	private static class LoadSettingsPatch
	{
		private static void Prefix()
		{
			_loading = true;
		}

		private static void Finalizer()
		{
			_loading = false;
			PullAll();
			if (!_reported && Settings.settings != null)
			{
				_reported = true;
				int num = Enumerable.Count(Entries, (Entry e) => Live(e.Name) != null);
				Plugin.Log.LogInfo($"Added {num} of {Entries.Count} options to the game's Settings menu (Video tab; hotkeys in Controls).");
			}
		}
	}

	[HarmonyPatch(typeof(Locale), "LoadLanguage")]
	private static class LanguagePatch
	{
		private static void Postfix()
		{
			InjectStrings();
		}
	}

	[HarmonyPatch(typeof(SettingsMenu), "Start")]
	private static class MenuOpenPatch
	{
		private static void Postfix(SettingsMenu __instance)
		{
			CustomizingOverlay = false;
			if (_config != null)
			{
				_config.SaveOnConfigSet = false;
				__instance.gameObject.AddComponent<PerformanceMenuWatcher>();
			}
		}
	}

	[HarmonyPatch(typeof(SettingsMenu), "SelectTab", new Type[] { typeof(Setting.SettingCategory) })]
	private static class SelectTabPatch
	{
		private static void Postfix(SettingsMenu __instance, Setting.SettingCategory category)
		{
			try
			{
				SetCustomizing(__instance, category == (Setting.SettingCategory)220);
				if (category == (Setting.SettingCategory)220 && __instance.buttons != null && __instance.buttons.Count > 0)
				{
					Image component = __instance.buttons[0].GetComponent<Image>();
					if (component != null)
					{
						component.sprite = __instance.buttonOpen;
					}
				}
				DecorateRows(__instance);
			}
			catch (Exception arg)
			{
				if (++_rowErrors == 1)
				{
					Plugin.Log.LogError($"Settings menu rows: {arg}");
				}
			}
		}
	}

	private abstract class Entry
	{
		public readonly string Name;

		public string Label;

		public string Description;

		public bool OnOverlayPage;

		public abstract ConfigEntryBase Config { get; }

		protected abstract Setting.SettingCategory Tab { get; }

		protected Entry(string name)
		{
			Name = name;
		}

		protected Entry(ConfigEntryBase cfg)
			: this(NameFor(cfg))
		{
		}

		public abstract Setting Create();

		public abstract void Pull(Setting live);

		public abstract void Push(Setting live);

		protected T Wire<T>(T setting) where T : Setting
		{
			setting.name = Name;
			setting.category = (OnOverlayPage ? ((Setting.SettingCategory)220) : Tab);
			setting.apply = () =>
			{
				if (_loading)
				{
					return;
				}
				try
				{
					Push(setting);
				}
				catch (Exception arg)
				{
					Plugin.Log.LogError($"Could not save option {Name}: {arg}");
				}
			};
			return setting;
		}
	}

	private sealed class BoolEntry : Entry
	{
		private readonly ConfigEntry<bool> _cfg;

		public override ConfigEntryBase Config => _cfg;

		protected override Setting.SettingCategory Tab => Setting.SettingCategory.Video;

		public BoolEntry(ConfigEntry<bool> cfg)
			: base(cfg)
		{
			_cfg = cfg;
		}

		public override Setting Create()
		{
			return Wire(new SettingBool
			{
				value = (bool)_cfg.DefaultValue
			});
		}

		public override void Pull(Setting live)
		{
			((SettingBool)live).value = _cfg.Value;
		}

		public override void Push(Setting live)
		{
			_cfg.Value = ((SettingBool)live).value;
		}
	}

	private sealed class KeyEntry : Entry
	{
		private readonly ConfigEntry<KeyCode> _cfg;

		public override ConfigEntryBase Config => _cfg;

		protected override Setting.SettingCategory Tab => Setting.SettingCategory.Input;

		public KeyEntry(ConfigEntry<KeyCode> cfg)
			: base(cfg)
		{
			_cfg = cfg;
		}

		public override Setting Create()
		{
			return Wire(new SettingKeybind
			{
				value = (KeyCode)_cfg.DefaultValue
			});
		}

		public override void Pull(Setting live)
		{
			SettingKeybind settingKeybind = (SettingKeybind)live;
			settingKeybind.value = _cfg.Value;
			KeyBinds.CacheBind(settingKeybind);
		}

		public override void Push(Setting live)
		{
			SettingKeybind settingKeybind = (SettingKeybind)live;
			if (settingKeybind.value == KeyCode.Escape || settingKeybind.value == KeyCode.Mouse0 || settingKeybind.value == KeyCode.Mouse1)
			{
				Pull(settingKeybind);
				return;
			}
			if (settingKeybind.value == KeyCode.Backspace)
			{
				settingKeybind.value = KeyCode.None;
				KeyBinds.CacheBind(settingKeybind);
			}
			_cfg.Value = settingKeybind.value;
		}
	}

	private sealed class ChoiceEntry : Entry
	{
		private readonly ConfigEntry<string> _cfg;

		public readonly string[] Choices;

		public readonly Func<string, string> Display;

		public override ConfigEntryBase Config => _cfg;

		protected override Setting.SettingCategory Tab => Setting.SettingCategory.Video;

		public ChoiceEntry(ConfigEntry<string> cfg, string[] choices, Func<string, string> display)
			: base(cfg)
		{
			_cfg = cfg;
			List<string> list = choices.ToList();
			if (!list.Contains((string)cfg.DefaultValue))
			{
				list.Insert(0, (string)cfg.DefaultValue);
			}
			Choices = list.ToArray();
			Display = display;
		}

		public override Setting Create()
		{
			return Wire(new SettingDropdown
			{
				choices = Choices,
				value = Math.Max(0, Array.IndexOf(Choices, (string)_cfg.DefaultValue))
			});
		}

		public override void Pull(Setting live)
		{
			SettingDropdown settingDropdown = (SettingDropdown)live;
			settingDropdown.choices = Choices;
			settingDropdown.value = Math.Max(0, Array.IndexOf(Choices, _cfg.Value));
		}

		public override void Push(Setting live)
		{
			SettingDropdown settingDropdown = (SettingDropdown)live;
			if (settingDropdown.value >= 0 && settingDropdown.value < Choices.Length)
			{
				_cfg.Value = Choices[settingDropdown.value];
			}
		}
	}

	private sealed class FloatEntry : Entry
	{
		private readonly ConfigEntry<float> _cfg;

		private readonly Func<float, string> _format;

		private readonly float _min;

		private readonly float _max;

		public override ConfigEntryBase Config => _cfg;

		protected override Setting.SettingCategory Tab => Setting.SettingCategory.Video;

		public FloatEntry(ConfigEntry<float> cfg, Func<float, string> format)
			: base(cfg)
		{
			_cfg = cfg;
			_format = format;
			AcceptableValueRange<float> acceptableValueRange = cfg.Description.AcceptableValues as AcceptableValueRange<float>;
			_min = acceptableValueRange?.MinValue ?? 0f;
			_max = acceptableValueRange?.MaxValue ?? 1f;
		}

		public override Setting Create()
		{
			return Wire(new SettingFloat
			{
				min = _min,
				max = _max,
				formatValue = _format,
				value = (float)_cfg.DefaultValue
			});
		}

		public override void Pull(Setting live)
		{
			((SettingFloat)live).value = Mathf.Clamp(_cfg.Value, _min, _max);
		}

		public override void Push(Setting live)
		{
			_cfg.Value = ((SettingFloat)live).value;
		}
	}

	private sealed class ButtonEntry : Entry
	{
		public readonly string ButtonText;

		public readonly Action<SettingsMenu> OnClick;

		public override ConfigEntryBase Config => null;

		protected override Setting.SettingCategory Tab => Setting.SettingCategory.Video;

		public ButtonEntry(string name, string buttonText, Action<SettingsMenu> onClick)
			: base(name)
		{
			ButtonText = buttonText;
			OnClick = onClick;
		}

		public override Setting Create()
		{
			return Wire(new SettingKeybind
			{
				value = KeyCode.None
			});
		}

		public override void Pull(Setting live)
		{
		}

		public override void Push(Setting live)
		{
		}
	}

	private sealed class Rule
	{
		public string Name;

		public Func<bool> Enabled;
	}

	private const string NamePrefix = "cuperf_";

	private const string LabelPrefix = "[Perf]";

	internal const Setting.SettingCategory OverlayPage = (Setting.SettingCategory)220;

	private const string PageNameKey = "settingspage220";

	private static readonly List<Entry> Entries = new List<Entry>();

	private static readonly List<Rule> Rules = new List<Rule>();

	private static readonly Dictionary<string, string> Strings = new Dictionary<string, string>();

	private static ConfigFile _config;

	private static bool _loading;

	private static bool _reported;

	private static Vector2 _panelHome;

	private static int _rowErrors;

	private static AccessTools.FieldRef<SettingsMenu, List<GameObject>> _rows;

	private static bool _rowsFailed;

	internal static bool CustomizingOverlay { get; private set; }

	internal static void Init(ConfigFile config)
	{
		_config = config;
		config.SettingChanged += (object _, SettingChangedEventArgs args) =>
		{
			foreach (Entry entry in Entries)
			{
				if (entry.Config != null && entry.Config == args.ChangedSetting)
				{
					Setting setting = Live(entry.Name);
					if (setting != null)
					{
						entry.Pull(setting);
					}
				}
			}
			if (SettingsMenu.instance != null)
			{
				ApplyRules(SettingsMenu.instance);
			}
		};
	}

	internal static void Toggle(ConfigEntry<bool> cfg, string label, string description, bool overlayPage = false)
	{
		Add(new BoolEntry(cfg), label, description, overlayPage);
	}

	internal static void Hotkey(ConfigEntry<KeyCode> cfg, string label)
	{
		Add(new KeyEntry(cfg), label, null, overlayPage: false);
	}

	internal static void Choice(ConfigEntry<string> cfg, string label, string description, string[] choices, Func<string, string> display)
	{
		Add(new ChoiceEntry(cfg, choices, display), label, description, overlayPage: false);
	}

	internal static void Slider(ConfigEntry<float> cfg, string label, string description, Func<float, string> format, bool overlayPage = false)
	{
		Add(new FloatEntry(cfg, format), label, description, overlayPage);
	}

	internal static void Button(string id, string label, string buttonText, string description, Action<SettingsMenu> onClick, bool overlayPage = false)
	{
		Add(new ButtonEntry("cuperf_" + id, buttonText, onClick), label, description, overlayPage);
	}

	internal static void EnableWhen(ConfigEntryBase target, Func<bool> enabled)
	{
		Rules.Add(new Rule
		{
			Name = NameFor(target),
			Enabled = enabled
		});
	}

	internal static void OpenOverlayPage(SettingsMenu menu)
	{
		menu.SelectTab((Setting.SettingCategory)220);
		if (menu.content != null)
		{
			menu.content.anchoredPosition = new Vector2(menu.content.anchoredPosition.x, 0f);
		}
	}

	internal static void OpenVideoTab(SettingsMenu menu)
	{
		menu.SelectTab(Setting.SettingCategory.Video);
	}

	private static string NameFor(ConfigEntryBase cfg)
	{
		return "cuperf_" + (cfg.Definition.Section + "_" + cfg.Definition.Key).ToLowerInvariant().Replace(" ", "");
	}

	private static void Add(Entry entry, string label, string description, bool overlayPage)
	{
		entry.Label = label;
		entry.Description = description;
		entry.OnOverlayPage = overlayPage;
		Entries.Add(entry);
	}

	private static void BuildStrings()
	{
		Strings.Clear();
		Strings["settingspage220"] = Lang.T("Video: performance overlay");
		string text = Lang.T("[Perf]") + " ";
		foreach (Entry entry in Entries)
		{
			Strings["gameset" + entry.Name] = (entry.OnOverlayPage ? "" : text) + Lang.T(entry.Label);
			if (entry.Description != null)
			{
				Strings["gameset" + entry.Name + "dsc"] = Lang.T(entry.Description);
			}
			if (entry is ChoiceEntry { Choices: var choices } choiceEntry)
			{
				foreach (string text2 in choices)
				{
					Strings["gameset" + entry.Name + text2] = ((choiceEntry.Display != null) ? choiceEntry.Display(text2) : text2);
				}
			}
		}
	}

	internal static void AttachIfGameAlreadyLoaded()
	{
		if (Settings.settings != null)
		{
			AppendTo(Settings.settings);
			PullAll();
		}
		InjectStrings();
	}

	private static Setting Live(string name)
	{
		return Settings.settings?.Find((Setting s) => s.name == name);
	}

	private static void AppendTo(List<Setting> list)
	{
		foreach (Entry entry in Entries)
		{
			if (!list.Exists((Setting s) => s.name == entry.Name))
			{
				list.Add(entry.Create());
			}
		}
	}

	private static void PullAll()
	{
		foreach (Entry entry in Entries)
		{
			Setting setting = Live(entry.Name);
			if (setting != null)
			{
				entry.Pull(setting);
			}
		}
	}

	private static void InjectStrings()
	{
		Dictionary<string, string> dictionary = Locale.currentLang?.other;
		if (dictionary == null)
		{
			return;
		}
		BuildStrings();
		foreach (KeyValuePair<string, string> @string in Strings)
		{
			dictionary[@string.Key] = @string.Value;
		}
	}

	internal static void MenuClosed()
	{
		CustomizingOverlay = false;
		if (_config != null)
		{
			_config.SaveOnConfigSet = true;
			_config.Save();
		}
	}

	private static List<GameObject> RowsOf(SettingsMenu menu)
	{
		if (_rowsFailed)
		{
			return null;
		}
		try
		{
			if (_rows == null)
			{
				_rows = AccessTools.FieldRefAccess<SettingsMenu, List<GameObject>>("spawnedSettings");
			}
			return _rows(menu);
		}
		catch (Exception ex)
		{
			_rowsFailed = true;
			Plugin.Log.LogWarning("Menu buttons and greyed-out options are off (the game changed): " + ex.Message);
			return null;
		}
	}

	private static GameObject FindRow(List<GameObject> rows, string optionName)
	{
		string other = Locale.GetOther("gameset" + optionName);
		foreach (GameObject row in rows)
		{
			if (!(row == null) && row.transform.childCount != 0)
			{
				TextMeshProUGUI component = row.transform.GetChild(0).GetComponent<TextMeshProUGUI>();
				if (!(component == null) && (component.text == other || component.text.StartsWith(other + "  <color=", StringComparison.Ordinal)))
				{
					return row;
				}
			}
		}
		return null;
	}

	private static void DecorateRows(SettingsMenu menu)
	{
		List<GameObject> list = RowsOf(menu);
		if (list == null)
		{
			return;
		}
		foreach (Entry entry in Entries)
		{
			ButtonEntry buttonEntry = entry as ButtonEntry;
			if (buttonEntry == null)
			{
				continue;
			}
			GameObject gameObject = FindRow(list, entry.Name);
			if (gameObject == null || gameObject.transform.childCount < 2)
			{
				continue;
			}
			Button component = gameObject.transform.GetChild(1).GetComponent<Button>();
			if (component == null)
			{
				continue;
			}
			component.onClick = new Button.ButtonClickedEvent();
			component.onClick.AddListener(() =>
			{
				PlayerCamera.PlayUISound("click");
				try
				{
					buttonEntry.OnClick(menu);
				}
				catch (Exception arg)
				{
					Plugin.Log.LogError($"Menu button '{buttonEntry.Label}': {arg}");
				}
			});
			TextMeshProUGUI componentInChildren = component.GetComponentInChildren<TextMeshProUGUI>();
			if (componentInChildren != null)
			{
				componentInChildren.text = Lang.T(buttonEntry.ButtonText);
			}
			UITooltip component2 = gameObject.transform.GetChild(0).GetComponent<UITooltip>();
			if (component2 != null && entry.Description != null)
			{
				component2.tipDesc = Lang.T(entry.Description);
			}
		}
		ApplyRules(menu);
	}

	private static void ApplyRules(SettingsMenu menu)
	{
		if (Rules.Count == 0)
		{
			return;
		}
		List<GameObject> list = RowsOf(menu);
		if (list == null)
		{
			return;
		}
		foreach (Rule rule in Rules)
		{
			GameObject gameObject = FindRow(list, rule.Name);
			if (!(gameObject == null))
			{
				bool flag = rule.Enabled();
				Selectable[] componentsInChildren = gameObject.GetComponentsInChildren<Selectable>(includeInactive: true);
				for (int i = 0; i < componentsInChildren.Length; i++)
				{
					componentsInChildren[i].interactable = flag;
				}
				TextMeshProUGUI[] componentsInChildren2 = gameObject.GetComponentsInChildren<TextMeshProUGUI>(includeInactive: true);
				foreach (TextMeshProUGUI obj in componentsInChildren2)
				{
					Color color = obj.color;
					color.a = (flag ? 1f : 0.35f);
					obj.color = color;
				}
			}
		}
	}

	private static void SetCustomizing(SettingsMenu menu, bool on)
	{
		RectTransform rectTransform = ((menu.buttons != null && menu.buttons.Count > 0) ? (menu.buttons[0].transform.parent as RectTransform) : null);
		if (on && !CustomizingOverlay && rectTransform != null)
		{
			_panelHome = rectTransform.anchoredPosition;
			Canvas componentInParent = rectTransform.GetComponentInParent<Canvas>();
			float num = ((componentInParent != null) ? ((RectTransform)componentInParent.rootCanvas.transform).rect.width : 0f);
			float num2 = Mathf.Max(0f, (num - rectTransform.rect.width) * 0.5f - 10f);
			rectTransform.anchoredPosition = _panelHome + new Vector2(PerformanceOverlay.OnRightHalf ? (0f - num2) : num2, 0f);
		}
		else if (!on && CustomizingOverlay && rectTransform != null)
		{
			rectTransform.anchoredPosition = _panelHome;
		}
		CustomizingOverlay = on;
	}

	internal static void OverlaySideChanged()
	{
		SettingsMenu instance = SettingsMenu.instance;
		if (!(instance == null) && CustomizingOverlay)
		{
			SetCustomizing(instance, on: false);
			SetCustomizing(instance, on: true);
		}
	}
}
