using System;
using System.Collections.Generic;
using System.Diagnostics;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace ComfortsUnknown.Performance;

internal sealed class EarlySounds : Feature
{
	[HarmonyPatch(typeof(GlobalDark), "Darken")]
	private static class LayerFilledPatch
	{
		private static void Postfix()
		{
			WorldGeneration world = WorldGeneration.world;
			if (!(world == null) && world.generatingWorld)
			{
				LoadRest("the layer's");
			}
		}
	}

	[HarmonyPatch(typeof(SpiderHandler), "Start")]
	private static class CreaturePatch
	{
		private static void Postfix(SpiderHandler __instance)
		{
			LoadTune(__instance.droneToPlay);
		}
	}

	[HarmonyPatch(typeof(LaserDroneScript), "Start")]
	private static class LaserDronePatch
	{
		private static void Postfix()
		{
			LoadTune(19);
		}
	}

	[HarmonyPatch(typeof(PlayerCamera), "Start")]
	private static class LoadPatch
	{
		private static void Postfix()
		{
			if (!Enabled.Value || PerformanceFixes.Suspended || Kept.Count > 0)
			{
				return;
			}
			try
			{
				Stopwatch stopwatch = Stopwatch.StartNew();
				string[] names = Names;
				foreach (string text in names)
				{
					AudioClip audioClip = Resources.Load<AudioClip>("Sounds/" + text);
					if (!(audioClip == null))
					{
						if (audioClip.loadState != AudioDataLoadState.Loaded && !audioClip.loadInBackground)
						{
							audioClip.LoadAudioData();
						}
						Kept.Add(audioClip);
					}
				}
				Plugin.Log.LogInfo($"Loaded {Kept.Count} sounds while loading ({stopwatch.ElapsedMilliseconds} ms).");
			}
			catch (Exception ex)
			{
				Plugin.Log.LogWarning("Loading sounds while loading: " + ex.Message);
			}
			LoadRest("the player's and the screen's");
		}
	}

	internal static ConfigEntry<bool> Enabled;

	private static readonly string[] Names = new string[256]
	{
		"BSSwing1", "BSSwing2", "BSSwing3", "BSSwing4", "BoneBreak1", "BoneBreak2", "BoneBreak3", "Saw", "Scald", "aedanalyze",
		"aedcharge", "aedfail", "aedstart", "animalhitsweet", "autopump", "backpack1", "backpack2", "bandage", "batteryinsert", "beartrap",
		"beartrapunlatch", "beep", "beep0", "beep1", "beep2", "beep3", "beep4", "beep5", "beep6", "beep7",
		"beep8", "beep9", "bloodvomitwarning", "blueHeartObtain", "blueheartbeat", "blueheartsfx", "bodyFall1", "bodyFall2", "bodyFall3", "bodyFall4",
		"bodyFall5", "boneHit", "boneweld", "bulbbreak", "bullethit", "burp", "bush1", "bush2", "bush3", "bush4",
		"bush5", "bushbig", "caveticks", "centrifuge", "click", "combine", "concrete", "containerBreak", "cream", "crystal",
		"crystalemp", "crystalenemydeath", "crystalenemylaugh", "crystalenemylodge", "crystalenemywindup", "crystalheal", "crystaltick", "cut1", "cut2", "cut3",
		"cut4", "cut5", "cuteye", "dirt", "disfigure", "dislocation", "dogshake", "drainuse", "drillpodrepair", "drillpoduse",
		"drink", "drip1", "drip10", "drip11", "drip12", "drip13", "drip14", "drip15", "drip16", "drip17",
		"drip18", "drip19", "drip2", "drip20", "drip21", "drip22", "drip23", "drip24", "drip3", "drip4",
		"drip5", "drip6", "drip7", "drip8", "drip9", "droneBreak", "droneClose", "droneFire1", "droneOpen", "droneOverheat",
		"drop", "eatCrunch", "eatFlesh", "endlabDoor", "error", "exert1", "exert2", "exert3", "exert4", "explosion",
		"fansnap", "fence", "fireworkpop", "flashlighttoggle", "flatline", "footstep/Rock/11", "geyseractivate", "geyserrumble", "glass", "glassshard",
		"goo", "gore", "gore1", "gore2", "gore3", "gore4", "gore5", "growl1", "growl10", "growl11",
		"growl2", "growl3", "growl4", "growl5", "growl6", "growl7", "growl8", "growl9", "guardswing", "gunjam",
		"gunloadmag", "gunloadshell", "gunrack", "gunsafety", "guntrigger", "gununloadmag", "gununrack", "harmSting", "headhit", "heartsplosion",
		"heartthump", "heartthump-heavy", "heartthump-heavy-monitor", "hookfire", "hookhit", "hookpull", "hookreturn", "instantearthquake", "jumppad", "laser",
		"laststanddrone", "laststandheartbeat", "lifePodHit", "lobotomy", "loudStab", "manualdefib", "medicalstation", "milspeech", "milspeechbad", "mindwipe",
		"mine", "miniClick", "mushroombounce", "music/levelup", "music/thornbackDefeat", "observerlaugh", "pills", "pistolshot", "piston", "plantslip",
		"prosthesisclick", "prosthesisrepair", "prostheticBreak", "prostheticapply", "puff", "receiptPrint", "receiptRip", "reload", "rifleshot", "robothit",
		"rock", "ropeplace", "rubber", "rustle", "sand", "scannerbeep", "scrapmetal", "selfdestruct1", "selfdestruct2", "selfharm",
		"selfharmtap", "shower", "shuttleNotice", "shuttleOpen", "sidestabber", "sonarcharge", "sonarmegaouchfixed", "sonarouch", "sonarouchblocked", "speech",
		"speechbad", "speechdune", "speechdunebad", "spiderbite", "spikestabber", "splint", "spray", "stalactitefall", "stalactitehit", "steel",
		"stretch", "stunhit", "suicide", "switch", "syringe", "techbounce", "tinnitus", "trash", "turretcount", "turretsee",
		"tutorialblockplace", "tutorialblockremove", "tutorialdispense", "tutorialdoorsequence", "tweezeruse", "unlock", "unpiston", "vomit1", "vomit2", "vomitwarning",
		"waterflow1", "waterflow2", "waterflow3", "waterpour", "wood", "zap"
	};

	private static readonly List<AudioClip> Kept = new List<AudioClip>();

	private static readonly HashSet<AudioClip> Asked = new HashSet<AudioClip>();

	private const float LongestSound = 45f;

	private const int LaserDroneTune = 19;

	public override void Bind(ConfigFile config)
	{
		Enabled = config.Bind("TradeOffs", "LoadSoundsWhileLoading", defaultValue: false, "The game loads a sound the first time it gets played, causing stutters. This mod loads all sounds when a level loads. But it will make the first level's loading about 2 seconds slower and take up more memory (about 155 MB).");
		VideoSettings.Toggle(Enabled, "Trade-off: load sounds while loading", Enabled.Description.Description);
		Enabled.SettingChanged += (object _, EventArgs __) =>
		{
			if (!Enabled.Value)
			{
				Kept.Clear();
				Asked.Clear();
			}
		};
	}

	private static void LoadTune(int index)
	{
		WorldGeneration world = WorldGeneration.world;
		if (Enabled.Value && !PerformanceFixes.Suspended && !(world == null) && world.generatingWorld)
		{
			List<DroneTrack> list = ((MusicManager.main != null) ? MusicManager.main.droneTracks : null);
			AudioClip audioClip = ((list != null && index >= 0 && index < list.Count) ? list[index].clip : null);
			if (!(audioClip == null) && audioClip.loadType != AudioClipLoadType.Streaming && audioClip.loadState == AudioDataLoadState.Unloaded && !audioClip.loadInBackground)
			{
				Stopwatch stopwatch = Stopwatch.StartNew();
				audioClip.LoadAudioData();
				Plugin.Log.LogInfo($"Loaded a fight's music while loading ({audioClip.name}, {stopwatch.ElapsedMilliseconds} ms).");
			}
		}
	}

	private static void LoadRest(string of)
	{
		if (!Enabled.Value || PerformanceFixes.Suspended)
		{
			return;
		}
		try
		{
			Stopwatch stopwatch = Stopwatch.StartNew();
			int num = 0;
			float num2 = 0f;
			AudioClip[] array = Resources.FindObjectsOfTypeAll<AudioClip>();
			foreach (AudioClip audioClip in array)
			{
				if (!(audioClip.length > 45f) && audioClip.loadType != AudioClipLoadType.Streaming && !audioClip.loadInBackground && audioClip.loadState == AudioDataLoadState.Unloaded && Asked.Add(audioClip))
				{
					audioClip.LoadAudioData();
					num++;
					num2 += audioClip.length;
				}
			}
			if (num > 0)
			{
				Plugin.Log.LogInfo($"Loaded {num} more sounds while loading, {of} ({num2:0} s of sound, {stopwatch.ElapsedMilliseconds} ms).");
			}
		}
		catch (Exception ex)
		{
			Plugin.Log.LogWarning("Loading sounds while loading: " + ex.Message);
		}
	}
}
