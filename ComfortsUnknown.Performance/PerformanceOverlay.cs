using System;
using System.Diagnostics;
using System.Text;
using BepInEx.Configuration;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ComfortsUnknown.Performance;

internal sealed class PerformanceOverlay : Feature
{
	private sealed class Part
	{
		public string Id;

		public string Name;

		public string Description;

		public ConfigEntry<bool> Show;

		public bool On
		{
			get
			{
				if (Show != null)
				{
					return Show.Value;
				}
				return true;
			}
		}
	}

	internal static ConfigEntry<bool> Enabled;

	internal static ConfigEntry<KeyCode> ToggleKey;

	internal static ConfigEntry<float> Size;

	internal static ConfigEntry<float> Opacity;

	internal static ConfigEntry<bool> Dock;

	internal static ConfigEntry<float> PosX;

	internal static ConfigEntry<float> PosY;

	private static readonly Part FrameGraph = new Part
	{
		Id = "FrameGraph",
		Name = "Graph of recent frames",
		Description = "The last 5 seconds of frames: bars above the line are below 60 FPS, and a white tick marks each memory clean-up."
	};

	private static readonly Part FpsGraph = new Part
	{
		Id = "FpsGraph",
		Name = "FPS graph",
		Description = "Frames per second over the last 30 seconds (blue while the compare key has the fixes off)."
	};

	private static readonly Part Cleanups = new Part
	{
		Id = "Cleanups",
		Name = "Memory clean-ups",
		Description = "How often the game stops to clean up its memory (a tiny stutter each time)."
	};

	private static readonly Part NewData = new Part
	{
		Id = "NewData",
		Name = "New data per frame",
		Description = "How much new data each frame makes: what the memory clean-ups have to clear away (it can miss some, so it may be more)."
	};

	private static readonly Part Memory = new Part
	{
		Id = "Memory",
		Name = "Script memory",
		Description = "How much memory the game's scripts (and mods) hold, including what the next memory clean-up will clear. Textures, sounds and the like aren't counted."
	};

	private static readonly Part LineOfSight = new Part
	{
		Id = "LineOfSight",
		Name = "Line of sight",
		Description = "Whether the darkness beyond walls is drawn (only while you're unchipped), and how often it's redrawn. In a run."
	};

	private static readonly Part Skipped = new Part
	{
		Id = "Skipped",
		Name = "Lights, scripts and effects skipped",
		Description = "How many far-away lights, idle scripts and idle blood effects the mod is skipping right now. In a run."
	};

	private static readonly Part GameSpeed = new Part
	{
		Id = "GameSpeed",
		Name = "Game speed",
		Description = "The game speed, while it's fast-forwarded."
	};

	private static readonly Part ModLine = new Part
	{
		Id = "ModStatus",
		Name = "Mod on or off",
		Description = "Whether the mod's fixes are on, and the key that switches them off to compare."
	};

	private static readonly Part TradeoffsLine = new Part
	{
		Id = "Tradeoffs",
		Name = "Trade-offs in use",
		Description = "Which trade-offs are on, if any."
	};

	private static readonly Part ModCost = new Part
	{
		Id = "ModCost",
		Name = "This mod's per-frame code",
		Description = "How long this mod's per-frame code takes each frame (its changes inside the game's own code aren't counted)."
	};

	private static readonly Part Legend = new Part
	{
		Id = "Legend",
		Name = "Graph legend",
		Description = "What the white ticks and the line in the graph of recent frames mean (shown with that graph)."
	};

	private static readonly Part[] Parts = new Part[12]
	{
		FrameGraph, FpsGraph, Cleanups, NewData, Memory, LineOfSight, Skipped, GameSpeed, ModLine, TradeoffsLine,
		ModCost, Legend
	};

	private static bool _refresh;

	private bool _wasRight = true;

	private static long _modTicks;

	private const int GraphWidth = 300;

	private const int GraphHeight = 64;

	private const float GraphMaxMs = 33.333332f;

	private const float SlotSeconds = 1f / 60f;

	private const float Padding = 8f;

	private static readonly Color32 Fast = new Color32(110, 200, 110, byte.MaxValue);

	private static readonly Color32 Fine = new Color32(200, 200, 90, byte.MaxValue);

	private static readonly Color32 Slow = new Color32(230, 150, 60, byte.MaxValue);

	private static readonly Color32 Hitch = new Color32(230, 70, 70, byte.MaxValue);

	private static readonly Color32 Line = new Color32(byte.MaxValue, byte.MaxValue, byte.MaxValue, 45);

	private static readonly Color32 Tick = new Color32(byte.MaxValue, byte.MaxValue, byte.MaxValue, byte.MaxValue);

	private static readonly Color32 Empty = new Color32(0, 0, 0, 0);

	private const int FpsHeight = 72;

	private const float FpsSlotSeconds = 0.1f;

	private static readonly Color32 FpsOn = new Color32(90, 170, 95, byte.MaxValue);

	private static readonly Color32 FpsOnTop = new Color32(170, 240, 170, byte.MaxValue);

	private static readonly Color32 FpsOff = new Color32(95, 120, 200, byte.MaxValue);

	private static readonly Color32 FpsOffTop = new Color32(165, 185, 250, byte.MaxValue);

	private RawImage _fpsGraph;

	private Texture2D _fpsTexture;

	private TextMeshProUGUI _fpsCaption;

	private readonly float[] _fpsValues = new float[300];

	private readonly bool[] _fpsFixesOff = new bool[300];

	private readonly Color32[] _fpsColumn = new Color32[72];

	private int _fpsHead;

	private float _fpsSlotFrames;

	private float _fpsSlotTime;

	private float _fpsCeiling = 120f;

	private bool _fpsDirty;

	private GameObject _root;

	private RectTransform _box;

	private Image _background;

	private TextMeshProUGUI _header;

	private TextMeshProUGUI _body;

	private RawImage _graph;

	private Texture2D _texture;

	private readonly Color32[] _column = new Color32[64];

	private int _head;

	private bool _textureDirty;

	private readonly float[] _recent = new float[1000];

	private readonly float[] _sorted = new float[1000];

	private int _recentNext;

	private int _recentCount;

	private float _slotTime;

	private float _slotWorst;

	private bool _slotCollected;

	private float _windowTime;

	private float _windowMs;

	private double _windowModMs;

	private int _windowFrames;

	private int _shownCollections;

	private long _windowAllocated;

	private long _lastMemory;

	private int _lastCollectionCount;

	private float _shownSince;

	private readonly float[] _collectionTimes = new float[512];

	private int _collectionNext;

	private int _collectionCount;

	private readonly StringBuilder _sb = new StringBuilder(512);

	private bool _compact;

	private string _captionLanguage;

	private KeyCode _captionKey;

	private int _losComputedBefore;

	private int _losSkippedBefore;

	internal static bool Visible { get; private set; }

	internal static bool OnRightHalf
	{
		get
		{
			if (Dock != null && !Dock.Value)
			{
				return PosX.Value >= 50f;
			}
			return true;
		}
	}

	internal static void AddModTime(long ticks)
	{
		_modTicks += ticks;
	}

	public override void Bind(ConfigFile config)
	{
		Enabled = config.Bind("PerformanceOverlay", "Show", defaultValue: false, "A detailed, customizable stats screen, kind of like Minecraft's F3. Shows your FPS, graphs of recent frames, how often the game cleans up memory, and which options are on.");
		ToggleKey = config.Bind("PerformanceOverlay", "ToggleKey", KeyCode.F3, "Shows or hides the performance overlay.");
		Size = config.Bind("PerformanceOverlay", "Size", 100f, new ConfigDescription("Size of the overlay, its graphs and text together, in percent.", new AcceptableValueRange<float>(50f, 150f)));
		Opacity = config.Bind("PerformanceOverlay", "BackgroundOpacity", 72f, new ConfigDescription("How dark the box behind the overlay is, in percent, from see-through (0) to solid black (100).", new AcceptableValueRange<float>(0f, 100f)));
		Dock = config.Bind("PerformanceOverlay", "DockTopRight", defaultValue: true, "Keep the overlay in the top-right corner, left of the depth bar. Off: use the position sliders.");
		PosX = config.Bind("PerformanceOverlay", "OverlayX", 100f, new ConfigDescription("Horizontal position when not in the top-right corner, in percent of the screen width (0 = left edge, 100 = right edge).", new AcceptableValueRange<float>(0f, 100f)));
		PosY = config.Bind("PerformanceOverlay", "OverlayY", 0f, new ConfigDescription("Vertical position when not in the top-right corner, in percent of the screen height (0 = top edge, 100 = bottom edge).", new AcceptableValueRange<float>(0f, 100f)));
		Part[] parts = Parts;
		foreach (Part part in parts)
		{
			part.Show = config.Bind("PerformanceOverlay", "Show" + part.Id, defaultValue: true, "Show this in the performance overlay: " + part.Description);
		}
		VideoSettings.Toggle(Enabled, "Performance overlay", Enabled.Description.Description);
		VideoSettings.Button("overlay_customize", "Customize performance overlay", "Customize", "Choose what the performance overlay shows, its size and where it sits. The overlay appears next to the menu and changes as you go.", VideoSettings.OpenOverlayPage);
		VideoSettings.Hotkey(ToggleKey, "Show/hide performance overlay");
		VideoSettings.Button("overlay_back", "Back to the Video tab", "Back", null, VideoSettings.OpenVideoTab, overlayPage: true);
		VideoSettings.Slider(Size, "Size", "Size of the performance overlay, its graphs and text together.", (float v) => Mathf.RoundToInt(v) + "%", overlayPage: true);
		VideoSettings.Slider(Opacity, "Background opacity", "How dark the box behind the overlay is, from see-through (0%) to solid black (100%).", (float v) => Mathf.RoundToInt(v) + "%", overlayPage: true);
		VideoSettings.Toggle(Dock, "In the top-right corner", "Keeps the overlay in the top-right corner, left of the depth bar. Off: place it with the two sliders below.", overlayPage: true);
		VideoSettings.Slider(PosX, "Place, left to right", "From the left edge (0%) to the right edge (100%). Only when the overlay isn't in the top-right corner.", (float v) => Mathf.RoundToInt(v) + "%", overlayPage: true);
		VideoSettings.Slider(PosY, "Place, top to bottom", "From the top (0%) to the bottom (100%). Only when the overlay isn't in the top-right corner.", (float v) => Mathf.RoundToInt(v) + "%", overlayPage: true);
		VideoSettings.EnableWhen(PosX, () => !Dock.Value);
		VideoSettings.EnableWhen(PosY, () => !Dock.Value);
		parts = Parts;
		foreach (Part part2 in parts)
		{
			VideoSettings.Toggle(part2.Show, part2.Name, part2.Description, overlayPage: true);
		}
		config.SettingChanged += (object _, SettingChangedEventArgs args) =>
		{
			if (args.ChangedSetting.Definition.Section == "PerformanceOverlay")
			{
				_refresh = true;
			}
		};
	}

	protected override void Update()
	{
		if (Game.Pressed(ToggleKey.Value) && !Game.ConsoleOpen && !Game.IsTyping() && SettingsMenu.instance == null)
		{
			Enabled.Value = !Enabled.Value;
		}
		bool customizingOverlay = VideoSettings.CustomizingOverlay;
		if (!Enabled.Value && !customizingOverlay)
		{
			if (_root != null && _root.activeSelf)
			{
				_root.SetActive(value: false);
			}
			Visible = false;
		}
		else
		{
			if (_root == null && !Create())
			{
				return;
			}
			if (!_root.activeSelf || !Visible)
			{
				_root.SetActive(value: true);
				Restart();
				_refresh = true;
			}
			Visible = true;
			bool flag = SettingsMenu.instance != null && !customizingOverlay;
			if (flag != _compact || _refresh)
			{
				_compact = flag;
				_refresh = false;
				_graph.gameObject.SetActive(!flag && FrameGraph.On);
				_fpsGraph.gameObject.SetActive(!flag && FpsGraph.On);
				_fpsCaption.gameObject.SetActive(!flag && FpsGraph.On);
				_body.gameObject.SetActive(!flag);
				Place();
				if (_windowFrames > 0)
				{
					WriteText();
				}
				else
				{
					Layout();
				}
			}
			Sample();
		}
	}

	private void Place()
	{
		float num = Mathf.Clamp(Size.Value, 50f, 200f) / 100f;
		_box.localScale = new Vector3(num, num, 1f);
		float num2 = Mathf.Clamp01(Opacity.Value / 100f);
		_background.color = new Color(0f, 0f, 0f, num2);
		_background.enabled = num2 > 0f;
		if (Dock.Value)
		{
			RectTransform box = _box;
			RectTransform box2 = _box;
			Vector2 vector = (_box.pivot = new Vector2(1f, 1f));
			Vector2 anchorMin = (box2.anchorMax = vector);
			box.anchorMin = anchorMin;
			_box.anchoredPosition = new Vector2(-100f, -8f);
		}
		else
		{
			Vector2 vector4 = new Vector2(Mathf.Clamp01(PosX.Value / 100f), 1f - Mathf.Clamp01(PosY.Value / 100f));
			RectTransform box3 = _box;
			RectTransform box4 = _box;
			Vector2 vector = (_box.pivot = vector4);
			Vector2 anchorMin = (box4.anchorMax = vector);
			box3.anchorMin = anchorMin;
			_box.anchoredPosition = Vector2.zero;
		}
		bool onRightHalf = OnRightHalf;
		if (onRightHalf != _wasRight)
		{
			_wasRight = onRightHalf;
			VideoSettings.OverlaySideChanged();
		}
	}

	private void Restart()
	{
		_modTicks = 0L;
		_recentNext = (_recentCount = 0);
		_slotTime = (_slotWorst = 0f);
		_slotCollected = false;
		_windowTime = (_windowMs = 0f);
		_windowModMs = 0.0;
		_windowFrames = (_shownCollections = 0);
		_windowAllocated = 0L;
		_collectionNext = (_collectionCount = 0);
		_shownSince = Time.unscaledTime;
		_lastMemory = GC.GetTotalMemory(forceFullCollection: false);
		_lastCollectionCount = GC.CollectionCount(0);
		for (int i = 0; i < _fpsValues.Length; i++)
		{
			_fpsValues[i] = -1f;
		}
		_fpsHead = 0;
		_fpsSlotFrames = (_fpsSlotTime = 0f);
		_fpsCeiling = 120f;
		RedrawFps();
	}

	private void Sample()
	{
		float unscaledDeltaTime = Time.unscaledDeltaTime;
		float num = unscaledDeltaTime * 1000f;
		double num2 = (double)_modTicks * 1000.0 / (double)Stopwatch.Frequency;
		_modTicks = 0L;
		int num3 = GC.CollectionCount(0);
		bool flag = num3 != _lastCollectionCount;
		if (flag)
		{
			for (int i = _lastCollectionCount; i < num3; i++)
			{
				_collectionTimes[_collectionNext] = Time.unscaledTime;
				_collectionNext = (_collectionNext + 1) % _collectionTimes.Length;
				if (_collectionCount < _collectionTimes.Length)
				{
					_collectionCount++;
				}
			}
			_shownCollections += num3 - _lastCollectionCount;
		}
		_lastCollectionCount = num3;
		long totalMemory = GC.GetTotalMemory(forceFullCollection: false);
		if (totalMemory > _lastMemory)
		{
			_windowAllocated += totalMemory - _lastMemory;
		}
		_lastMemory = totalMemory;
		_recent[_recentNext] = num;
		_recentNext = (_recentNext + 1) % _recent.Length;
		if (_recentCount < _recent.Length)
		{
			_recentCount++;
		}
		_slotWorst = Mathf.Max(_slotWorst, num);
		_slotCollected |= flag;
		_slotTime += unscaledDeltaTime;
		int num4 = 0;
		while (_slotTime >= 1f / 60f && num4 < 300)
		{
			DrawColumn(_slotWorst, _slotCollected);
			_slotCollected = false;
			_slotTime -= 1f / 60f;
			if (_slotTime < 1f / 60f)
			{
				_slotWorst = 0f;
			}
			num4++;
		}
		if (_slotTime >= 1f / 60f)
		{
			_slotTime = 0f;
		}
		if (_textureDirty && _graph.gameObject.activeSelf)
		{
			_texture.Apply(updateMipmaps: false);
			_graph.uvRect = new Rect((float)_head / 300f, 0f, 1f, 1f);
			_textureDirty = false;
		}
		_fpsSlotTime += unscaledDeltaTime;
		_fpsSlotFrames++;
		if (_fpsSlotTime >= 0.1f)
		{
			float num5 = _fpsSlotFrames / _fpsSlotTime;
			int num6 = Mathf.FloorToInt(_fpsSlotTime / 0.1f);
			for (int num7 = Mathf.Min(num6, 300); num7 > 0; num7--)
			{
				PushFps(num5, PerformanceFixes.Suspended);
			}
			_fpsSlotFrames = num5 * (_fpsSlotTime = ((num6 > 300) ? 0f : Mathf.Max(0f, _fpsSlotTime - (float)num6 * 0.1f)));
		}
		if (_fpsDirty && _fpsGraph.gameObject.activeSelf)
		{
			_fpsTexture.Apply(updateMipmaps: false);
			_fpsGraph.uvRect = new Rect((float)_fpsHead / 300f, 0f, 1f, 1f);
			_fpsDirty = false;
		}
		_windowFrames++;
		_windowMs += num;
		_windowModMs += num2;
		_windowTime += unscaledDeltaTime;
		if (_windowTime >= 0.5f)
		{
			WriteText();
		}
	}

	private void DrawColumn(float ms, bool collected)
	{
		int num = Mathf.Clamp(Mathf.RoundToInt(ms / 33.333332f * 64f), 1, 64);
		Color32 color;
		if (ms <= 8.333333f)
		{
			color = Fast;
		}
		else if (ms <= 16.666666f)
		{
			color = Fine;
		}
		else
		{
			color = ((ms <= 33.333332f) ? Slow : Hitch);
		}
		for (int i = 0; i < 64; i++)
		{
			Color32 color2;
			if (i < num)
			{
				color2 = color;
			}
			else
			{
				color2 = ((i == 32) ? Line : Empty);
			}
			if (collected && i >= 58)
			{
				color2 = Tick;
			}
			_column[i] = color2;
		}
		_texture.SetPixels32(_head, 0, 1, 64, _column);
		_head = (_head + 1) % 300;
		_textureDirty = true;
	}

	private void PushFps(float fps, bool fixesOff)
	{
		_fpsValues[_fpsHead] = fps;
		_fpsFixesOff[_fpsHead] = fixesOff;
		int fpsHead = _fpsHead;
		_fpsHead = (_fpsHead + 1) % 300;
		float num = 0f;
		float[] fpsValues = _fpsValues;
		foreach (float num2 in fpsValues)
		{
			if (num2 > num)
			{
				num = num2;
			}
		}
		float num3 = Mathf.Max(60f, Mathf.Ceil(num * 1.1f / 50f) * 50f);
		if (num3 > _fpsCeiling || num3 < _fpsCeiling * 0.6f)
		{
			_fpsCeiling = num3;
			RedrawFps();
		}
		else
		{
			DrawFpsColumn(fpsHead);
			_fpsDirty = true;
		}
	}

	private void DrawFpsColumn(int x)
	{
		float num = _fpsValues[x];
		int num2 = ((!(num < 0f)) ? Mathf.Clamp(Mathf.RoundToInt(num / _fpsCeiling * 72f), 1, 72) : 0);
		bool b = _fpsFixesOff[x];
		Color32 color = (b ? FpsOff : FpsOn);
		Color32 color2 = (b ? FpsOffTop : FpsOnTop);
		int num3 = Mathf.Min(Mathf.RoundToInt(60f / _fpsCeiling * 72f), 71);
		for (int i = 0; i < 72; i++)
		{
			ref Color32 reference = ref _fpsColumn[i];
			Color32 color3;
			if (i < num2 - 1)
			{
				color3 = color;
			}
			else if (i == num2 - 1)
			{
				color3 = color2;
			}
			else
			{
				color3 = ((i == num3) ? Line : Empty);
			}
			reference = color3;
		}
		_fpsTexture.SetPixels32(x, 0, 1, 72, _fpsColumn);
	}

	private void RedrawFps()
	{
		if (!(_fpsTexture == null))
		{
			for (int i = 0; i < 300; i++)
			{
				DrawFpsColumn(i);
			}
			_fpsDirty = true;
			WriteCaption();
		}
	}

	private void WriteCaption()
	{
		_captionLanguage = Locale.currentLangName;
		_captionKey = PerformanceFixes.CompareKey.Value;
		_fpsCaption.text = Lang.T("FPS, last 30 s (graph top: {0:0})", _fpsCeiling) + ((_captionKey == KeyCode.None) ? "" : ("  |  " + Lang.T("{0}blue{1}: fixes off ({2})", "<color=#8ea4f0>", "</color>", _captionKey)));
	}

	private void WriteText()
	{
		float num = (float)_windowFrames / _windowTime;
		float num2 = _windowMs / (float)_windowFrames;
		Array.Copy(_recent, _sorted, _recentCount);
		Array.Sort(_sorted, 0, _recentCount);
		float num3 = _sorted[Math.Max(0, (int)((float)_recentCount * 0.99f) - 1)];
		_header.text = Lang.T("{0:0} FPS  |  {1:0.00} ms  |  slowest 1%: {2:0.0} ms", num, num2, num3);
		float unscaledTime = Time.unscaledTime;
		float num4 = Mathf.Clamp(unscaledTime - _shownSince, 0.5f, 5f);
		int num5 = 0;
		for (int i = 0; i < _collectionCount; i++)
		{
			if (unscaledTime - _collectionTimes[i] <= num4)
			{
				num5++;
			}
		}
		bool customizingOverlay = VideoSettings.CustomizingOverlay;
		_sb.Clear();
		if (Cleanups.On)
		{
			AddLine(Lang.T("Memory clean-ups: {0:0.0} per second ({1} since opened)", (float)num5 / num4, _shownCollections));
		}
		if (NewData.On)
		{
			AddLine(Lang.T("New data: at least {0:0.0} KB per frame", (double)_windowAllocated / 1024.0 / (double)_windowFrames));
		}
		if (Memory.On)
		{
			AddLine(Lang.T("Script memory: {0:0} MB", (double)GC.GetTotalMemory(forceFullCollection: false) / 1048576.0));
		}
		WorldGeneration world = WorldGeneration.world;
		PlayerCamera main = PlayerCamera.main;
		int num6 = PerformanceFixes.LosComputed - _losComputedBefore;
		int num7 = PerformanceFixes.LosSkipped - _losSkippedBefore;
		_losComputedBefore = PerformanceFixes.LosComputed;
		_losSkippedBefore = PerformanceFixes.LosSkipped;
		bool flag = world != null && main != null && main.body != null;
		if (LineOfSight.On)
		{
			if (flag && WorldGeneration.lineOfSightEnabled)
			{
				string text = ((num6 + num7 > 0) ? Lang.T("Line of sight: {0} rays, redrawn {1}% of frames", PlayerCamera.lineOfSightRes, 100 * num6 / (num6 + num7)) : Lang.T("Line of sight: {0} rays", PlayerCamera.lineOfSightRes));
				AddLine(PerformanceFixes.On(PerformanceFixes.LineOfSight) ? text : (text + " " + Lang.T("(fix off)")));
			}
			else if (flag)
			{
				AddLine(Lang.T("Line of sight: off"));
			}
			else if (customizingOverlay)
			{
				Hint(LineOfSight.Name, "in a run");
			}
		}
		if (Skipped.On)
		{
			bool flag2 = false;
			if (flag && FarLights.Known > 0)
			{
				AddLine(Lang.T("2D lights: {0} on, {1} far ones skipped", FarLights.Known - FarLights.SwitchedOff, FarLights.SwitchedOff));
				flag2 = true;
			}
			if (flag && FarUpdates.Known > 0)
			{
				AddLine(Lang.T("Idle scripts skipped: {0} of {1}", FarUpdates.Paused, FarUpdates.Known));
				flag2 = true;
			}
			if (flag && PerformanceFixes.EffectsKnown > 0)
			{
				AddLine(Lang.T("Idle blood effects paused: {0} of {1}", PerformanceFixes.EffectsPaused, PerformanceFixes.EffectsKnown));
				flag2 = true;
			}
			if (flag && PerformanceFixes.AnimatorsKnown > 0)
			{
				AddLine(Lang.T("Idle animations skipped: {0} of {1}", PerformanceFixes.AnimatorsOff, PerformanceFixes.AnimatorsKnown));
				flag2 = true;
			}
			if (!flag2 & customizingOverlay)
			{
				Hint(Skipped.Name, "in a run");
			}
		}
		if (GameSpeed.On)
		{
			if (flag && Time.timeScale > 1.01f)
			{
				AddLine(Lang.T("Game speed: x{0:0}", Time.timeScale));
			}
			else if (customizingOverlay)
			{
				Hint(GameSpeed.Name, "while fast-forwarded");
			}
		}
		if (ModLine.On)
		{
			KeyCode value = PerformanceFixes.CompareKey.Value;
			string text2 = ((value == KeyCode.None) ? "" : (" " + Lang.T("({0} to compare)", value)));
			AddLine(PerformanceFixes.Suspended ? ("<color=#ff8080>" + Lang.T("Performance fixes: OFF, original game") + "</color>" + text2) : ("<color=#9fd69f>" + Lang.T("Performance fixes: ON") + "</color>" + text2));
		}
		if (TradeoffsLine.On)
		{
			int length = _sb.Length;
			AppendTradeoffs();
			if ((_sb.Length == length) & customizingOverlay)
			{
				Hint("Trade-offs", "when one is on");
			}
		}
		if (ModCost.On)
		{
			AddLine(Lang.T("This mod's per-frame code: {0:0.000} ms", _windowModMs / (double)_windowFrames));
		}
		if (Legend.On && FrameGraph.On)
		{
			AddLine("<size=80%><color=#a0a0a0>" + Lang.T("Ticks: memory clean-ups  |  line: 60 FPS") + "</color></size>");
		}
		if (_sb.Length > 0 && _sb[_sb.Length - 1] == '\n')
		{
			_sb.Length--;
		}
		_body.text = _sb.ToString();
		if (_captionLanguage != Locale.currentLangName || _captionKey != PerformanceFixes.CompareKey.Value)
		{
			WriteCaption();
		}
		UpdateFontAndLayout();
	}

	private void AddLine(string text)
	{
		_sb.Append(text).Append('\n');
	}

	private void Hint(string name, string when)
	{
		AddLine("<color=#8a8a8a>" + Lang.T("{0}: (shown {1})", Lang.T(name), Lang.T(when)) + "</color>");
	}

	private void AppendTradeoffs()
	{
		if (!PerformanceFixes.Suspended)
		{
			if (Tradeoffs.LineOfSightEvery.Value != "1")
			{
				AddLine(Lang.T("Trade-off: line of sight every {0} frames", Tradeoffs.LineOfSightEvery.Value));
			}
			if (Tradeoffs.StainLimit.Value != "Unlimited")
			{
				AddLine(Lang.T("Trade-off: {0} blood stains at most", Tradeoffs.StainLimit.Value));
			}
			if (Tradeoffs.PhysicsQuality.Value != "Game")
			{
				AddLine((Tradeoffs.PhysicsQuality.Value == "Low") ? Lang.T("Trade-off: physics low") : Lang.T("Trade-off: physics medium"));
			}
			if (FarAreas.Mode.Value != "Off")
			{
				AddLine((FarAreas.Mode.Value == "Aggressive") ? Lang.T("Trade-off: far-away pause, aggressive ({0} asleep)", FarAreas.Asleep) : Lang.T("Trade-off: far-away pause, careful ({0} asleep)", FarAreas.Asleep));
			}
			if (Tradeoffs.CoopMovementRate.Value && TogetherFixes.Applies)
			{
				AddLine(Lang.T("Trade-off: co-op movement at Together's rate"));
			}
			if (EarlySounds.Enabled.Value)
			{
				AddLine(Lang.T("Trade-off: sounds loaded while loading"));
			}
		}
	}

	private void UpdateFontAndLayout()
	{
		TMP_FontAsset tMP_FontAsset = Game.UiFont();
		if (tMP_FontAsset != null && _header.font != tMP_FontAsset)
		{
			TextMeshProUGUI header = _header;
			TMP_FontAsset font = (_body.font = tMP_FontAsset);
			header.font = font;
		}
		Layout();
		_windowTime = (_windowMs = 0f);
		_windowModMs = 0.0;
		_windowFrames = 0;
		_windowAllocated = 0L;
	}

	private void Layout()
	{
		Vector2 preferredValues = _header.GetPreferredValues(_header.text);
		if (_compact)
		{
			_header.rectTransform.anchoredPosition = new Vector2(8f, -8f);
			_header.rectTransform.sizeDelta = preferredValues;
			_box.sizeDelta = new Vector2(preferredValues.x + 16f, preferredValues.y + 16f);
			return;
		}
		bool flag = FrameGraph.On;
		bool flag2 = FpsGraph.On;
		bool flag3 = _body.text.Length > 0;
		Vector2 vector = (flag3 ? _body.GetPreferredValues(_body.text) : Vector2.zero);
		Vector2 vector2 = (flag2 ? _fpsCaption.GetPreferredValues(_fpsCaption.text) : Vector2.zero);
		float num = Mathf.Max((flag | flag2) ? 300f : 0f, preferredValues.x, vector.x, vector2.x);
		_header.rectTransform.anchoredPosition = new Vector2(8f, -8f);
		_header.rectTransform.sizeDelta = new Vector2(num, preferredValues.y);
		float num2 = 8f + preferredValues.y;
		if (flag)
		{
			RectTransform rectTransform = _graph.rectTransform;
			num2 += 4f;
			rectTransform.anchoredPosition = new Vector2(8f, 0f - num2);
			rectTransform.sizeDelta = new Vector2(300f, 64f);
			num2 += 64f;
		}
		if (flag2)
		{
			num2 += 4f;
			_fpsCaption.rectTransform.anchoredPosition = new Vector2(8f, 0f - num2);
			_fpsCaption.rectTransform.sizeDelta = new Vector2(num, vector2.y);
			num2 += vector2.y + 2f;
			RectTransform rectTransform2 = _fpsGraph.rectTransform;
			rectTransform2.anchoredPosition = new Vector2(8f, 0f - num2);
			rectTransform2.sizeDelta = new Vector2(300f, 72f);
			num2 += 72f;
		}
		if (flag3)
		{
			num2 += 4f;
			_body.rectTransform.anchoredPosition = new Vector2(8f, 0f - num2);
			_body.rectTransform.sizeDelta = new Vector2(num, vector.y);
			num2 += vector.y;
		}
		_box.sizeDelta = new Vector2(num + 16f, num2 + 8f);
	}

	private bool Create()
	{
		TMP_FontAsset tMP_FontAsset = Game.UiFont();
		if (tMP_FontAsset == null)
		{
			return false;
		}
		_box = ModCanvas.TopRightBox("ComfortsUnknown_Performance", 0.72f);
		_background = _box.GetComponent<Image>();
		_root = _box.gameObject;
		_header = AddText("Header", tMP_FontAsset, 17f);
		_body = AddText("Details", tMP_FontAsset, 15f);
		_texture = new Texture2D(300, 64, TextureFormat.RGBA32, mipChain: false)
		{
			filterMode = FilterMode.Point,
			wrapMode = TextureWrapMode.Repeat,
			hideFlags = HideFlags.HideAndDontSave
		};
		Color32[] array = new Color32[19200];
		for (int i = 0; i < 64; i++)
		{
			for (int j = 0; j < 300; j++)
			{
				array[i * 300 + j] = ((i == 32) ? Line : Empty);
			}
		}
		_texture.SetPixels32(array);
		_texture.Apply(updateMipmaps: false);
		GameObject gameObject = new GameObject("Graph", typeof(RectTransform), typeof(RawImage));
		RectTransform rectTransform = (RectTransform)gameObject.transform;
		rectTransform.SetParent(_box, worldPositionStays: false);
		Vector2 vector = (rectTransform.pivot = new Vector2(0f, 1f));
		Vector2 anchorMin = (rectTransform.anchorMax = vector);
		rectTransform.anchorMin = anchorMin;
		_graph = gameObject.GetComponent<RawImage>();
		_graph.texture = _texture;
		_graph.raycastTarget = false;
		_fpsCaption = AddText("FpsCaption", tMP_FontAsset, 13f);
		_fpsCaption.color = new Color(0.7f, 0.7f, 0.7f);
		_fpsTexture = new Texture2D(300, 72, TextureFormat.RGBA32, mipChain: false)
		{
			filterMode = FilterMode.Point,
			wrapMode = TextureWrapMode.Repeat,
			hideFlags = HideFlags.HideAndDontSave
		};
		GameObject gameObject2 = new GameObject("FpsGraph", typeof(RectTransform), typeof(RawImage));
		RectTransform rectTransform2 = (RectTransform)gameObject2.transform;
		rectTransform2.SetParent(_box, worldPositionStays: false);
		vector = (rectTransform2.pivot = new Vector2(0f, 1f));
		anchorMin = (rectTransform2.anchorMax = vector);
		rectTransform2.anchorMin = anchorMin;
		_fpsGraph = gameObject2.GetComponent<RawImage>();
		_fpsGraph.texture = _fpsTexture;
		_fpsGraph.raycastTarget = false;
		for (int k = 0; k < _fpsValues.Length; k++)
		{
			_fpsValues[k] = -1f;
		}
		RedrawFps();
		_fpsTexture.Apply(updateMipmaps: false);
		_header.text = "-- FPS";
		_body.text = "";
		Layout();
		return true;
	}

	private TextMeshProUGUI AddText(string name, TMP_FontAsset font, float size)
	{
		GameObject gameObject = new GameObject(name, typeof(RectTransform));
		RectTransform rectTransform = (RectTransform)gameObject.transform;
		rectTransform.SetParent(_box, worldPositionStays: false);
		Vector2 vector = (rectTransform.pivot = new Vector2(0f, 1f));
		Vector2 anchorMin = (rectTransform.anchorMax = vector);
		rectTransform.anchorMin = anchorMin;
		TextMeshProUGUI textMeshProUGUI = gameObject.AddComponent<TextMeshProUGUI>();
		textMeshProUGUI.font = font;
		textMeshProUGUI.fontSize = size;
		textMeshProUGUI.color = new Color(0.92f, 0.92f, 0.92f);
		textMeshProUGUI.alignment = TextAlignmentOptions.TopLeft;
		textMeshProUGUI.enableWordWrapping = false;
		textMeshProUGUI.richText = true;
		textMeshProUGUI.raycastTarget = false;
		return textMeshProUGUI;
	}
}
