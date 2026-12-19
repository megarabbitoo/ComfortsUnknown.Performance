using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace ComfortsUnknown.Performance;

[BepInPlugin("comfortsunknown.performance", "Comforts Unknown: Performance", "0.1.11")]
[BepInDependency("CasualtiesMP", BepInDependency.DependencyFlags.SoftDependency)]
public class Plugin : BaseUnityPlugin
{
	public const string Guid = "comfortsunknown.performance";

	public const string Name = "Comforts Unknown: Performance";

	public const string Version = "0.1.11";

	public const string Shown = "0.1.11";

	internal const int AfterOtherMods = 0;

	internal static ManualLogSource Log;

	internal static readonly List<Feature> Features = new List<Feature>
	{
		new PerformanceFixes(),
		new FarLights(),
		new FarSounds(),
		new FarUpdates(),
		new MouseMessages(),
		new TogetherFixes(),
		new Tradeoffs(),
		new FarAreas(),
		new EarlySounds(),
		new PerformanceOverlay(),
		new FpsCounter(),
		new RunningNotice()
	};

	private static readonly HashSet<Type> FailedPatches = new HashSet<Type>();

	private void Awake()
	{
		if (RightGame())
		{
			Setup();
		}
	}

	private bool RightGame()
	{
		if (!(typeof(PlayerCamera).Assembly.GetType("SteamManager") == null))
		{
			return true;
		}
		Logger.LogWarning("Comforts Unknown: Performance 0.1.11 is made for the full game, so it stays off in the free demo. The demo has its own file on the mod page.");
		return false;
	}

	private void Setup()
	{
		Log = Logger;
		bool flag = !File.Exists(Config.ConfigFilePath);
		VideoSettings.Init(Config);
		foreach (Feature feature in Features)
		{
			feature.Bind(Config);
		}
		if (flag)
		{
			BringOverOldSettings();
		}
		VideoSettings.AttachIfGameAlreadyLoaded();
		Harmony harmony = new Harmony("comfortsunknown.performance");
		ShortMethods.BeforeOurs(harmony);
		int num = 0;
		int num2 = 0;
		int num3 = 0;
		Type[] typesFromAssembly = AccessTools.GetTypesFromAssembly(typeof(Plugin).Assembly);
		foreach (Type type in typesFromAssembly)
		{
			try
			{
				if (type.GetCustomAttributes(typeof(HarmonyPatch), inherit: true).Length != 0)
				{
					if (harmony.CreateClassProcessor(type).Patch().Exists((MethodInfo m) => m != null))
					{
						num++;
					}
					else
					{
						num2++;
					}
				}
			}
			catch (Exception arg)
			{
				num3++;
				FailedPatches.Add(type);
				Log.LogError($"Patch {type.FullName} failed, so that part of the mod may be partly on and partly off: {arg}");
			}
		}
		ShortMethods.AfterOurs();
		GameObject gameObject = new GameObject("ComfortsUnknownPerformance")
		{
			hideFlags = HideFlags.HideAndDontSave
		};
		UnityEngine.Object.DontDestroyOnLoad(gameObject);
		gameObject.AddComponent<FeatureRunner>();
		Log.LogInfo(string.Format("{0} {1} is running on game version {2}: {3} patch groups applied, ", "Comforts Unknown: Performance", "0.1.11", Application.version, num) + $"{num2} not needed here, {num3} failed.");
	}

	internal static bool PatchFailed(Type patch)
	{
		return FailedPatches.Contains(patch);
	}

	private void BringOverOldSettings()
	{
		try
		{
			string path = Path.Combine(Paths.ConfigPath, "comfortsunknown.qol.cfg");
			if (!File.Exists(path))
			{
				return;
			}
			Dictionary<string, string> dictionary = new Dictionary<string, string>();
			string text = "";
			string[] array = File.ReadAllLines(path);
			for (int i = 0; i < array.Length; i++)
			{
				string text2 = array[i].Trim();
				if (text2.Length == 0 || text2.StartsWith("#"))
				{
					continue;
				}
				if (text2.StartsWith("[") && text2.EndsWith("]"))
				{
					text = text2.Substring(1, text2.Length - 2).Trim();
					continue;
				}
				int num = text2.IndexOf('=');
				if (num > 0)
				{
					dictionary[text + "\n" + text2.Substring(0, num).Trim()] = text2.Substring(num + 1).Trim();
				}
			}
			int num2 = 0;
			foreach (ConfigEntryBase item in Config.Keys.Select((ConfigDefinition k) => Config[k]).ToList())
			{
				if (dictionary.TryGetValue(item.Definition.Section + "\n" + item.Definition.Key, out var value))
				{
					try
					{
						item.SetSerializedValue(value);
						num2++;
					}
					catch
					{
					}
				}
			}
			if (num2 > 0)
			{
				Config.Save();
				Log.LogInfo($"Took over {num2} settings from Comforts Unknown's config file (this part used to be in that mod).");
			}
		}
		catch (Exception ex)
		{
			Log.LogWarning("Couldn't take over the old settings: " + ex.Message);
		}
	}
}
