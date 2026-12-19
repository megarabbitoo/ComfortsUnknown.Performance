using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace ComfortsUnknown.Performance;

internal sealed class FarAreas : Feature
{
	private sealed class Owner
	{
		public GameObject Go;

		public Transform T;

		public int Index = -1;

		public int SleepingAt = -1;

		public bool IsAsleep;

		public bool IsItem;

		public int Chunk = -1;

		public int ChunkAt = -1;

		public float FarSince = -1f;

		public int Allowed;

		public string KeptBy;
	}

	[HarmonyPatch]
	private static class StartPatch
	{
		private static IEnumerable<MethodBase> TargetMethods()
		{
			yield return AccessTools.DeclaredMethod(typeof(Item), "Start");
			yield return AccessTools.DeclaredMethod(typeof(BuildingEntity), "Start");
		}

		private static void Postfix(Component __instance)
		{
			Register(__instance);
		}
	}

	internal static ConfigEntry<string> Mode;

	private static readonly string[] Choices = new string[3] { "Off", "Careful", "Aggressive" };

	private const int SleepsPerFrame = 48;

	private const int ChecksPerFrame = 192;

	private const float FarFor = 2f;

	private const float ViewMargin = 16f;

	internal static int Asleep;

	internal static int Known;

	private static readonly HashSet<string> NeverAsleep = new HashSet<string>
	{
		"LifepodPump", "MedStationScript", "DrillPod", "CargoDrillPod", "CaveTickSpawner", "EPdaScript", "WatchScript", "SurvivorNote", "MindwipeScript", "Vomiter",
		"SelfHarmer", "TraderScript", "Talker", "EndLabScript", "GuardScript", "GuardSpawner", "ShuttleStartOpen", "SurgicalDeviceBehavior", "BlueHeart", "ElderThornbackBehaviour",
		"BatteryRecharger", "ScrapEaterScript", "AutoPump", "BioTerminalScript", "TerminalScript", "Heater", "TurretScript", "CeilingTurret", "LaserDroneScript", "LaserDroneCryoLine",
		"DroneScript", "SoundCannon", "RadioactiveObject", "Body", "Limb", "CrystalEnemy"
	};

	private static readonly Dictionary<Type, bool> KindAllowed = new Dictionary<Type, bool>();

	private static readonly List<MonoBehaviour> Scratch = new List<MonoBehaviour>();

	private static readonly List<Owner> All = new List<Owner>();

	private static readonly Dictionary<GameObject, Owner> ByObject = new Dictionary<GameObject, Owner>();

	private static readonly List<Owner> Sleeping = new List<Owner>();

	private static List<Owner>[] _byChunk = new List<Owner>[0];

	private static bool[] _awake = new bool[0];

	private static bool[] _drawn = new bool[0];

	private static WorldGeneration _world;

	private static int _cursor;

	private static bool _broken;

	private static int _seenSwitches = -1;

	private static int _nextLook;

	private static Vector2Int _home;

	private static Vector2Int _viewMin = new Vector2Int(-1, -1);

	private static Vector2Int _viewMax = new Vector2Int(-1, -1);

	private static bool _wasCareful;

	private static readonly List<int> PendingChunks = new List<int>();

	public override void Bind(ConfigFile config)
	{
		Mode = config.Bind("TradeOffs", "PauseFarAreas", "Off", new ConfigDescription("Ignore off-screen items and buildings until you are near them. Careful: Keeps a buffer zone around your screen so everything starts working before you see them. Aggressive: Only keeps the area around your screen running. (Things that can still reach you off-screen, like turrets and sound cannons, and machines that work off-screen, like pumps and recharging stations, still work). It will switch itself off while Casualties: Together is active. Values: Off (Original), Careful or Aggressive.", new AcceptableValueList<string>(Choices)));
		VideoSettings.Choice(Mode, "Trade-off: pause far-away areas", "Ignore off-screen items and buildings until you are near them. Careful: Keeps a buffer zone around your screen so everything starts working before you see them. Aggressive: Only keeps the area around your screen running. (Things that can still reach you off-screen, like turrets and sound cannons, and machines that work off-screen, like pumps and recharging stations, still work). It will switch itself off while Casualties: Together is active.", Choices, (string v) => Lang.T((v == "Off") ? "Off (Original)" : v));
	}

	private static string KeptAwakeBy(GameObject go)
	{
		Scratch.Clear();
		go.GetComponentsInChildren(includeInactive: true, Scratch);
		foreach (MonoBehaviour item in Scratch)
		{
			if (item == null)
			{
				continue;
			}
			Type type = item.GetType();
			if (!KindAllowed.TryGetValue(type, out var value))
			{
				value = true;
				Type type2 = type;
				while (type2 != null && type2 != typeof(MonoBehaviour))
				{
					if (NeverAsleep.Contains(type2.Name))
					{
						value = false;
					}
					type2 = type2.BaseType;
				}
				KindAllowed[type] = value;
			}
			if (!value)
			{
				return type.Name;
			}
		}
		return null;
	}

	private static bool Still(GameObject go)
	{
		Rigidbody2D component = go.GetComponent<Rigidbody2D>();
		if (!(component == null) && component.simulated && component.bodyType != RigidbodyType2D.Static)
		{
			return component.IsSleeping();
		}
		return true;
	}

	internal static GameObject OwnerOf(Transform t)
	{
		GameObject result = null;
		Transform transform = t;
		while (transform != null)
		{
			if (transform.GetComponent<Item>() != null || transform.GetComponent<BuildingEntity>() != null)
			{
				result = transform.gameObject;
			}
			transform = transform.parent;
		}
		return result;
	}

	private static void Register(Component c)
	{
		if (!(c == null) && !TogetherMod.Active)
		{
			GameObject gameObject = c.gameObject;
			if (!ByObject.ContainsKey(gameObject) && !(OwnerOf(gameObject.transform) != gameObject))
			{
				Owner owner = new Owner
				{
					Go = gameObject,
					T = gameObject.transform,
					Index = All.Count,
					IsItem = (c is Item)
				};
				All.Add(owner);
				ByObject[gameObject] = owner;
				Known = All.Count;
			}
		}
	}

	protected override void LateUpdate()
	{
		if (_broken)
		{
			return;
		}
		try
		{
			WorldGeneration world = WorldGeneration.world;
			if (Mode.Value == "Off" || PerformanceFixes.Suspended || TogetherMod.Active || world == null || !world.worldExists || world.generatingWorld || world.renderChunks == null)
			{
				if (Asleep > 0)
				{
					WakeAll();
				}
				_seenSwitches = -1;
				if ((Time.frameCount & 7) == 0)
				{
					PruneSome();
				}
			}
			else
			{
				if ((object)world != _world)
				{
					NewWorld(world);
				}
				Step(world);
			}
		}
		catch (Exception arg)
		{
			_broken = true;
			Plugin.Log.LogError($"Pause far-away areas stopped, everything is back on: {arg}");
			try
			{
				WakeAll();
			}
			catch
			{
			}
		}
	}

	private static void PruneSome()
	{
		for (int i = 0; i < 192; i++)
		{
			if (All.Count <= 0)
			{
				break;
			}
			if (_cursor >= All.Count)
			{
				_cursor = 0;
			}
			Owner owner = All[_cursor];
			if (owner.Go == null)
			{
				Forget(owner);
			}
			else
			{
				_cursor++;
			}
		}
	}

	private static void NewWorld(WorldGeneration world)
	{
		WakeAll();
		_world = world;
		int length = world.renderChunks.GetLength(0);
		int length2 = world.renderChunks.GetLength(1);
		_byChunk = new List<Owner>[length * length2];
		_awake = new bool[length * length2];
		_drawn = new bool[length * length2];
		for (int i = 0; i < _awake.Length; i++)
		{
			_awake[i] = true;
		}
		_seenSwitches = -1;
		for (int num = All.Count - 1; num >= 0; num--)
		{
			if (All[num].Go == null)
			{
				Forget(All[num]);
			}
		}
	}

	private static void Step(WorldGeneration world)
	{
		TilemapRenderer[,] renderChunks = world.renderChunks;
		int length = renderChunks.GetLength(0);
		int length2 = renderChunks.GetLength(1);
		bool flag = Mode.Value != "Aggressive";
		PlayerCamera main = PlayerCamera.main;
		Vector2Int vector2Int = ((main != null && main.body != null) ? world.BlockToChunkPos(world.WorldToBlockPos(main.body.transform.position)) : new Vector2Int(-9, -9));
		Vector2Int vector2Int2 = new Vector2Int(-1, -1);
		Vector2Int vector2Int3 = new Vector2Int(-1, -1);
		Camera main2 = Camera.main;
		if (main2 != null)
		{
			Vector2 vector = main2.transform.position;
			float num = main2.orthographicSize + 16f;
			float num2 = main2.orthographicSize * main2.aspect + 16f;
			vector2Int2 = world.BlockToChunkPos(world.WorldToBlockPos(new Vector2(vector.x - num2, vector.y - num)));
			vector2Int3 = world.BlockToChunkPos(world.WorldToBlockPos(new Vector2(vector.x + num2, vector.y + num)));
		}
		if (FarUpdates.ChunkSwitches != _seenSwitches || vector2Int != _home || vector2Int2 != _viewMin || vector2Int3 != _viewMax || flag != _wasCareful || !FarUpdates.ChunksWatched || Time.frameCount >= _nextLook)
		{
			_seenSwitches = FarUpdates.ChunkSwitches;
			_home = vector2Int;
			_viewMin = vector2Int2;
			_viewMax = vector2Int3;
			_wasCareful = flag;
			_nextLook = Time.frameCount + 30;
			FindAwakeArea(renderChunks, length, length2, vector2Int, flag);
		}
		WakeSome(flag);
		SleepSome(world);
	}

	private static void FindAwakeArea(TilemapRenderer[,] renderers, int w, int h, Vector2Int home, bool careful)
	{
		for (int i = 0; i < w; i++)
		{
			for (int j = 0; j < h; j++)
			{
				TilemapRenderer tilemapRenderer = renderers[i, j];
				_drawn[i * h + j] = tilemapRenderer == null || tilemapRenderer.enabled;
			}
		}
		for (int k = 0; k < w; k++)
		{
			for (int l = 0; l < h; l++)
			{
				bool flag = (Mathf.Abs(k - home.x) <= 1 && Mathf.Abs(l - home.y) <= 1) || InView(k, l);
				int num = (careful ? 1 : 0);
				for (int m = -num; m <= num; m++)
				{
					if (flag)
					{
						break;
					}
					for (int n = -num; n <= num; n++)
					{
						if (flag)
						{
							break;
						}
						int num2 = k + m;
						int num3 = l + n;
						if (num2 >= 0 && num3 >= 0 && num2 < w && num3 < h && _drawn[num2 * h + num3])
						{
							flag = true;
						}
					}
				}
				int num4 = k * h + l;
				if (flag && !_awake[num4])
				{
					WakeChunk(num4, (careful && _drawn[num4]) || InView(k, l));
				}
				else if (InView(k, l))
				{
					WakeChunk(num4, atOnce: true);
				}
				_awake[num4] = flag;
			}
		}
	}

	private static bool InView(int x, int y)
	{
		if (x >= _viewMin.x && x <= _viewMax.x && y >= _viewMin.y && y <= _viewMax.y)
		{
			return _viewMax.x >= 0;
		}
		return false;
	}

	private static void SleepSome(WorldGeneration world)
	{
		int num = 0;
		float unscaledTime = Time.unscaledTime;
		int num2 = Feature.Paced(192);
		while (num2 > 0 && All.Count > 0 && num < 48)
		{
			if (_cursor >= All.Count)
			{
				_cursor = 0;
			}
			Owner owner = All[_cursor];
			if (owner.Go == null)
			{
				Forget(owner);
			}
			else
			{
				_cursor++;
				if (!owner.IsAsleep && owner.Allowed >= 0 && owner.Go.activeSelf && (!owner.IsItem || !(owner.T.parent != null)))
				{
					int num3 = ChunkOf(world, owner.T.position);
					if (_awake[num3])
					{
						owner.FarSince = -1f;
					}
					else if (owner.FarSince < 0f)
					{
						owner.FarSince = unscaledTime;
					}
					else if (!(unscaledTime - owner.FarSince < 2f))
					{
						if (owner.Allowed == 0)
						{
							owner.KeptBy = KeptAwakeBy(owner.Go);
							owner.Allowed = ((owner.KeptBy == null) ? 1 : (-1));
						}
						if ((owner.IsItem || !(OwnerOf(owner.T) != owner.Go)) && owner.Allowed >= 0 && Still(owner.Go))
						{
							Sleep(owner, num3);
							num++;
						}
					}
				}
			}
			num2--;
		}
	}

	internal static string Diagnose()
	{
		WorldGeneration world = WorldGeneration.world;
		if (world == null || _awake.Length == 0)
		{
			return "no world";
		}
		int num = 0;
		int num2 = 0;
		int num3 = 0;
		int num4 = 0;
		int num5 = 0;
		int num6 = 0;
		int num7 = 0;
		int num8 = 0;
		int num9 = 0;
		Dictionary<string, int> dictionary = new Dictionary<string, int>();
		foreach (Owner item in All)
		{
			if (item.Go == null)
			{
				num2++;
			}
			else if (item.IsAsleep)
			{
				num++;
			}
			else if (!item.Go.activeSelf)
			{
				num3++;
			}
			else if (item.T.parent != null)
			{
				num4++;
			}
			else if (_awake[ChunkOf(world, item.T.position)])
			{
				num5++;
			}
			else if (item.Allowed < 0)
			{
				num6++;
				dictionary.TryGetValue(item.KeptBy ?? "?", out var value);
				dictionary[item.KeptBy ?? "?"] = value + 1;
			}
			else if (item.Allowed == 0)
			{
				num9++;
			}
			else if (!Still(item.Go))
			{
				num7++;
			}
			else
			{
				num8++;
			}
		}
		int num10 = _awake.Count((bool a) => a);
		int num11 = _drawn.Count((bool d) => d);
		return $"{All.Count} known: {num} asleep, {num5} in the awake area ({num10} of {_awake.Length} chunks awake, {num11} drawn), " + string.Format("{0} kept awake ({1}), ", num6, string.Join(", ", from k in dictionary.OrderByDescending((KeyValuePair<string, int> k) => k.Value).Take(8)
			select $"{k.Key} {k.Value}")) + $"{num7} moving, {num4} inside something, {num3} switched off by something else, {num8} waiting their turn, " + $"{num9} not looked at yet, {num2} gone";
	}

	private static int ChunkOf(WorldGeneration world, Vector2 position)
	{
		Vector2Int vector2Int = world.BlockToChunkPos(world.WorldToBlockPos(position));
		return vector2Int.x * world.renderChunks.GetLength(1) + vector2Int.y;
	}

	private static void Sleep(Owner o, int chunk)
	{
		o.Go.SetActive(value: false);
		FarUpdates.SetDormant(o.Go, dormant: true);
		o.IsAsleep = true;
		o.FarSince = -1f;
		o.Chunk = chunk;
		List<Owner> list = _byChunk[chunk] ?? (_byChunk[chunk] = new List<Owner>());
		o.ChunkAt = list.Count;
		list.Add(o);
		o.SleepingAt = Sleeping.Count;
		Sleeping.Add(o);
		Asleep = Sleeping.Count;
	}

	private static void Wake(Owner o)
	{
		if (!o.IsAsleep)
		{
			return;
		}
		o.IsAsleep = false;
		if (o.Chunk >= 0 && o.Chunk < _byChunk.Length && _byChunk[o.Chunk] != null)
		{
			List<Owner> list = _byChunk[o.Chunk];
			int num = list.Count - 1;
			if (o.ChunkAt >= 0 && o.ChunkAt <= num && list[o.ChunkAt] == o)
			{
				list[o.ChunkAt] = list[num];
				list[o.ChunkAt].ChunkAt = o.ChunkAt;
				list.RemoveAt(num);
			}
		}
		o.Chunk = (o.ChunkAt = -1);
		int num2 = Sleeping.Count - 1;
		if (o.SleepingAt >= 0 && o.SleepingAt <= num2 && Sleeping[o.SleepingAt] == o)
		{
			Sleeping[o.SleepingAt] = Sleeping[num2];
			Sleeping[o.SleepingAt].SleepingAt = o.SleepingAt;
			Sleeping.RemoveAt(num2);
		}
		o.SleepingAt = -1;
		Asleep = Sleeping.Count;
		if (o.Go != null)
		{
			o.Go.SetActive(value: true);
		}
		FarUpdates.SetDormant(o.Go, dormant: false);
	}

	private static bool WakeOneOf(List<Owner> list)
	{
		if (list == null || list.Count == 0)
		{
			return false;
		}
		for (int num = list.Count - 1; num >= 0; num--)
		{
			if (!list[num].IsItem)
			{
				Wake(list[num]);
				return true;
			}
		}
		Wake(list[list.Count - 1]);
		return true;
	}

	private static void WakeChunk(int chunk, bool atOnce)
	{
		List<Owner> list = ((chunk < _byChunk.Length) ? _byChunk[chunk] : null);
		if (list == null || list.Count == 0)
		{
			return;
		}
		if (atOnce)
		{
			while (WakeOneOf(list))
			{
			}
		}
		else if (!PendingChunks.Contains(chunk))
		{
			PendingChunks.Add(chunk);
		}
	}

	private static void WakeSome(bool careful)
	{
		int num = 96;
		int num2 = PendingChunks.Count - 1;
		while (num2 >= 0 && num > 0)
		{
			int num3 = PendingChunks[num2];
			List<Owner> list = _byChunk[num3];
			bool flag = careful && _drawn[num3];
			while ((flag || num > 0) && WakeOneOf(list))
			{
				num--;
			}
			if (list == null || list.Count == 0)
			{
				PendingChunks.RemoveAt(num2);
			}
			num2--;
		}
		int num4 = ((!(_world != null) || _world.renderChunks == null) ? 1 : _world.renderChunks.GetLength(1));
		for (int num5 = PendingChunks.Count - 1; num5 >= 0; num5--)
		{
			int num6 = PendingChunks[num5];
			if ((careful && _drawn[num6]) || InView(num6 / num4, num6 % num4))
			{
				while (WakeOneOf(_byChunk[num6]))
				{
				}
				PendingChunks.RemoveAt(num5);
			}
		}
	}

	private static void WakeAll()
	{
		for (int num = Sleeping.Count - 1; num >= 0; num--)
		{
			if (num < Sleeping.Count)
			{
				Wake(Sleeping[num]);
			}
		}
		PendingChunks.Clear();
		Asleep = 0;
	}

	private static void Forget(Owner o)
	{
		if (o.IsAsleep)
		{
			Wake(o);
		}
		if ((object)o.Go != null)
		{
			ByObject.Remove(o.Go);
		}
		int num = All.Count - 1;
		if (o.Index >= 0 && o.Index <= num && All[o.Index] == o)
		{
			All[o.Index] = All[num];
			All[o.Index].Index = o.Index;
			All.RemoveAt(num);
		}
		o.Index = -1;
		Known = All.Count;
	}
}
