using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.Tilemaps;

namespace ComfortsUnknown.Performance;

internal sealed class FarUpdates : Feature
{
	private enum Watch
	{
		EveryFrame,
		WhenTold,
		Never
	}

	private abstract class Kind
	{
		public string Name;

		public Type Type;

		public bool LeftAlone;

		public bool WaitFirst;

		public bool FarOnly;

		public Watch How;

		public int Group;

		public Action<Behaviour> RunOnce;

		public Action<Behaviour> WhileOff;

		public readonly List<Entry> Off = new List<Entry>();

		public abstract bool Idle(Entry e, bool far);

		public abstract bool StillIdle(Entry e);
	}

	private sealed class ItemKind : Kind
	{
		public override bool Idle(Entry e, bool far)
		{
			if (far)
			{
				return StillIdle(e);
			}
			return false;
		}

		public override bool StillIdle(Entry e)
		{
			Item item = (Item)e.B;
			Rigidbody2D rb = item.rb;
			LiquidAffect affect = item.affect;
			if (rb != null && affect != null)
			{
				if (rb.simulated || affect.enabled)
				{
					return e.T.parent != null;
				}
				return true;
			}
			return false;
		}
	}

	private sealed class BuildingKind : Kind
	{
		public BuildingKind()
		{
			_buildingBody = AccessTools.FieldRefAccess<BuildingEntity, Rigidbody2D>("rb");
		}

		public override bool Idle(Entry e, bool far)
		{
			if (far)
			{
				return StillIdle(e);
			}
			return false;
		}

		public override bool StillIdle(Entry e)
		{
			BuildingEntity buildingEntity = (BuildingEntity)e.B;
			Rigidbody2D rigidbody2D = _buildingBody(buildingEntity);
			if (rigidbody2D != null && !buildingEntity.ignoreBodyOptimize)
			{
				return rigidbody2D.bodyType == RigidbodyType2D.Static;
			}
			return false;
		}
	}

	private sealed class IKKind : Kind
	{
		public override bool Idle(Entry e, bool far)
		{
			if (far && StillIdle(e))
			{
				return Parked(e);
			}
			return false;
		}

		public override bool StillIdle(Entry e)
		{
			return !((IKHandle)e.B).alwaysUpdate;
		}
	}

	private sealed class SpiderKind : Kind
	{
		public SpiderKind()
		{
			_spiderBody = AccessTools.FieldRefAccess<SpiderHandler, Rigidbody2D>("rb");
			_spiderBuilding = AccessTools.FieldRefAccess<SpiderHandler, BuildingEntity>("bld");
		}

		public override bool Idle(Entry e, bool far)
		{
			if (far)
			{
				return StillIdle(e);
			}
			return false;
		}

		public override bool StillIdle(Entry e)
		{
			SpiderHandler instance = (SpiderHandler)e.B;
			Rigidbody2D rigidbody2D = _spiderBody(instance);
			BuildingEntity buildingEntity = _spiderBuilding(instance);
			if (rigidbody2D != null && buildingEntity != null && !buildingEntity.ignoreBodyOptimize)
			{
				return rigidbody2D.bodyType == RigidbodyType2D.Static;
			}
			return false;
		}
	}

	private sealed class BushKind : Kind
	{
		public BushKind()
		{
			_bushTime = AccessTools.FieldRefAccess<BushCol, float>("time");
		}

		public override bool Idle(Entry e, bool far)
		{
			return StillIdle(e);
		}

		public override bool StillIdle(Entry e)
		{
			return _bushTime((BushCol)e.B) < 0f;
		}
	}

	private sealed class FenceKind : Kind
	{
		public FenceKind()
		{
			_fenceCooldown = AccessTools.FieldRefAccess<BarbedFence, float>("soundPlayCooldown");
		}

		public override bool Idle(Entry e, bool far)
		{
			return StillIdle(e);
		}

		public override bool StillIdle(Entry e)
		{
			return _fenceCooldown((BarbedFence)e.B) <= 0f;
		}
	}

	private sealed class JumpPadKind : Kind
	{
		public JumpPadKind()
		{
			_jumpCooldown = AccessTools.FieldRefAccess<JumpPadScript, float>("cooldown");
			_jumpLight = AccessTools.FieldRefAccess<JumpPadScript, Light2D>("light");
			_jumpChild = AccessTools.FieldRefAccess<JumpPadScript, Renderer>("child");
		}

		public override bool Idle(Entry e, bool far)
		{
			Renderer renderer = _jumpChild((JumpPadScript)e.B);
			if (StillIdle(e) && renderer != null)
			{
				return renderer.enabled;
			}
			return false;
		}

		public override bool StillIdle(Entry e)
		{
			JumpPadScript instance = (JumpPadScript)e.B;
			Light2D light2D = _jumpLight(instance);
			if (_jumpCooldown(instance) <= 0f && light2D != null)
			{
				return light2D.intensity == 0f;
			}
			return false;
		}
	}

	private sealed class ShowerKind : Kind
	{
		public ShowerKind()
		{
			_showerActive = AccessTools.FieldRefAccess<LifepodShower, float>("timeActive");
		}

		public override bool Idle(Entry e, bool far)
		{
			return StillIdle(e);
		}

		public override bool StillIdle(Entry e)
		{
			return !(_now - _showerActive((LifepodShower)e.B) < 3f);
		}
	}

	private sealed class GeyserKind : Kind
	{
		public GeyserKind()
		{
			_geyserRumble = AccessTools.FieldRefAccess<GeyserScript, float>("rumbleTime");
			_geyserActivated = AccessTools.FieldRefAccess<GeyserScript, float>("activateTime");
			_geyserLastHp = AccessTools.FieldRefAccess<GeyserScript, float>("lastHp");
			_geyserBuilding = AccessTools.FieldRefAccess<GeyserScript, BuildingEntity>("bld");
			_geyserOrigin = AccessTools.FieldRefAccess<GeyserScript, Vector2>("origPos");
		}

		public override bool Idle(Entry e, bool far)
		{
			if ((object)e.Building == null)
			{
				BuildingEntity buildingEntity = _geyserBuilding((GeyserScript)e.B);
				if (buildingEntity == null)
				{
					return false;
				}
				e.Building = buildingEntity;
				if (!GeysersOn.TryGetValue(buildingEntity, out var value))
				{
					value = (GeysersOn[buildingEntity] = new List<Entry>(1));
				}
				value.Add(e);
			}
			if (!StillIdle(e))
			{
				return false;
			}
			Transform parent = e.T.parent;
			if (parent == null)
			{
				return false;
			}
			Vector3 position = parent.position;
			Vector2 vector = _geyserOrigin((GeyserScript)e.B);
			if (position.x == vector.x && position.y == vector.y)
			{
				return position.z == 0f;
			}
			return false;
		}

		public override bool StillIdle(Entry e)
		{
			GeyserScript instance = (GeyserScript)e.B;
			BuildingEntity buildingEntity = _geyserBuilding(instance);
			if (buildingEntity != null && !(_geyserRumble(instance) > 0f) && !(_now - _geyserActivated(instance) < 4.5f))
			{
				return _geyserLastHp(instance) == buildingEntity.health;
			}
			return false;
		}
	}

	private sealed class CrateKind : Kind
	{
		public CrateKind()
		{
			_crateBody = AccessTools.FieldRefAccess<DamagingCrate, Rigidbody2D>("rb");
			_crateSpeed = AccessTools.FieldRefAccess<DamagingCrate, Vector2>("prevFrameSpeed");
		}

		public override bool Idle(Entry e, bool far)
		{
			if (far && StillIdle(e))
			{
				return ExactlyZero(_crateSpeed((DamagingCrate)e.B));
			}
			return false;
		}

		private static bool ExactlyZero(Vector2 v)
		{
			if (BitConverter.SingleToInt32Bits(v.x) == 0)
			{
				return BitConverter.SingleToInt32Bits(v.y) == 0;
			}
			return false;
		}

		public override bool StillIdle(Entry e)
		{
			Rigidbody2D rigidbody2D = _crateBody((DamagingCrate)e.B);
			if (rigidbody2D != null)
			{
				return rigidbody2D.bodyType == RigidbodyType2D.Static;
			}
			return false;
		}
	}

	private sealed class PlantKind : Kind
	{
		public PlantKind()
		{
			_plantHolding = AccessTools.FieldRefAccess<GrabberPlant, Rigidbody2D>("grabBody");
		}

		public override bool Idle(Entry e, bool far)
		{
			if (far)
			{
				return StillIdle(e);
			}
			return false;
		}

		public override bool StillIdle(Entry e)
		{
			return _plantHolding((GrabberPlant)e.B) == null;
		}
	}

	private sealed class FireKind : Kind
	{
		public FireKind()
		{
			_fireFrame = AccessTools.FieldRefAccess<CampfireAnimation, float>("index");
			_fireSprites = AccessTools.FieldRefAccess<CampfireAnimation, Sprite[]>("fireSprites");
			WhileOff = (Behaviour b) =>
			{
				CampfireAnimation instance = (CampfireAnimation)b;
				ref float reference = ref _fireFrame(instance);
				reference += Time.deltaTime * 28f;
				if ((int)reference >= _fireSprites(instance).Length)
				{
					reference = 0f;
				}
			};
		}

		public override bool Idle(Entry e, bool far)
		{
			if (far)
			{
				return _fireSprites((CampfireAnimation)e.B) != null;
			}
			return false;
		}

		public override bool StillIdle(Entry e)
		{
			return true;
		}
	}

	private sealed class ChunkKind : Kind
	{
		public override bool Idle(Entry e, bool far)
		{
			return far;
		}

		public override bool StillIdle(Entry e)
		{
			return true;
		}
	}

	private sealed class WaterKind : Kind
	{
		public WaterKind()
		{
			_waterFill = AccessTools.FieldRefAccess<WaterContainerItem, SpriteRenderer>("fillRenderer");
			_waterPicture = AccessTools.FieldRefAccess<WaterContainerItem, SpriteRenderer>("_renderer");
		}

		public override bool Idle(Entry e, bool far)
		{
			return Quiet(e, far);
		}

		public override bool StillIdle(Entry e)
		{
			return Quiet(e, e.Chunk >= 0 && e.Chunk < _drawn.Length && !_drawn[e.Chunk]);
		}

		private static bool Quiet(Entry e, bool far)
		{
			WaterContainerItem waterContainerItem = (WaterContainerItem)e.B;
			SpriteRenderer spriteRenderer = _waterPicture(waterContainerItem);
			if (spriteRenderer == null)
			{
				return false;
			}
			bool enabled = spriteRenderer.enabled;
			if (enabled && !far)
			{
				return false;
			}
			if (waterContainerItem.hasSprite && _waterFill(waterContainerItem).enabled != enabled)
			{
				return false;
			}
			if (e.ParentRead && !e.FillsItself)
			{
				return true;
			}
			Transform parent = e.T.parent;
			if (!e.ParentRead || (object)parent != e.Parent)
			{
				e.Parent = parent;
				e.ParentRead = true;
				e.InContainer = parent != null && parent.GetComponent<Container>() != null;
				e.FillsItself = waterContainerItem.AutoFill;
			}
			if (!e.InContainer)
			{
				return !e.FillsItself;
			}
			return true;
		}
	}

	private sealed class ChargerKind : Kind
	{
		public ChargerKind()
		{
			_chargerSlots = AccessTools.FieldRefAccess<BatteryRecharger, Item[]>("items");
		}

		public override bool Idle(Entry e, bool far)
		{
			return StillIdle(e);
		}

		public override bool StillIdle(Entry e)
		{
			Item[] array = _chargerSlots((BatteryRecharger)e.B);
			if (array == null)
			{
				return false;
			}
			for (int i = 0; i < array.Length; i++)
			{
				if (array[i] != null)
				{
					return false;
				}
			}
			return true;
		}
	}

	private sealed class PodKind : Kind
	{
		public PodKind()
		{
			_podWorks = AccessTools.FieldRefAccess<DrillPod, bool>("working");
			_podHeld = AccessTools.FieldRefAccess<DrillPod, float>("timeHeld");
		}

		public override bool Idle(Entry e, bool far)
		{
			return StillIdle(e);
		}

		public override bool StillIdle(Entry e)
		{
			if (!_podWorks((DrillPod)e.B))
			{
				return !(_podHeld((DrillPod)e.B) > 0f);
			}
			return false;
		}
	}

	private sealed class NestKind : Kind
	{
		public override bool Idle(Entry e, bool far)
		{
			return true;
		}

		public override bool StillIdle(Entry e)
		{
			return true;
		}
	}

	private sealed class TalkerKind : Kind
	{
		public TalkerKind()
		{
			_talkerLine = AccessTools.FieldRefAccess<Talker, string>("currentString");
			_talkerTime = AccessTools.FieldRefAccess<Talker, float>("timeSinceTalked");
			Action<Talker> update = AccessTools.MethodDelegate<Action<Talker>>(AccessTools.DeclaredMethod(typeof(Talker), "Update"));
			Action<Talker> late = AccessTools.MethodDelegate<Action<Talker>>(AccessTools.DeclaredMethod(typeof(Talker), "LateUpdate"));
			RunOnce = (Behaviour b) =>
			{
				update((Talker)b);
				late((Talker)b);
			};
		}

		public override bool Idle(Entry e, bool far)
		{
			Talker talker = (Talker)e.B;
			if (_talkerTime(talker) > 3.5f && talker.body == null && talker.text != null && string.IsNullOrEmpty(talker.text.text))
			{
				return StillIdle(e);
			}
			return false;
		}

		public override bool StillIdle(Entry e)
		{
			string text = _talkerLine((Talker)e.B);
			if (text != null)
			{
				return text.Length == 0;
			}
			return false;
		}
	}

	private sealed class TraderKind : Kind
	{
		public TraderKind()
		{
			_traderStands = AccessTools.FieldRefAccess<TraderScript, float>("standAmount");
			_traderSways = AccessTools.FieldRefAccess<TraderScript, float>("standVelocity");
			_traderBuilding = AccessTools.FieldRefAccess<TraderScript, BuildingEntity>("build");
			WhileOff = (Behaviour b) =>
			{
				TraderScript traderScript = (TraderScript)b;
				ref float reference = ref _traderStands(traderScript);
				ref float reference2 = ref _traderSways(traderScript);
				reference2 += (traderScript.standTarget + Mathf.Sin(Time.time * 1.7f) * 0.06f * ((_traderBuilding(traderScript).health > 200f) ? 1f : 0f) - reference - 0.06f) * Time.deltaTime * 0.2f;
				reference2 /= 1f + Time.deltaTime * 4f;
				if (Time.timeScale > 0f)
				{
					reference += reference2;
				}
			};
		}

		public override bool Idle(Entry e, bool far)
		{
			if (far)
			{
				return _traderBuilding((TraderScript)e.B) != null;
			}
			return false;
		}

		public override bool StillIdle(Entry e)
		{
			return _traderBuilding((TraderScript)e.B) != null;
		}
	}

	private sealed class Entry
	{
		public Behaviour B;

		public Transform T;

		public Kind K;

		public int Index = -1;

		public int PausedAt = -1;

		public int Chunk = -1;

		public int Home = -1;

		public int ChunkAt = -1;

		public int Since;

		public bool Never;

		public bool Pending;

		public GameObject Owner;

		public bool Dormant;

		public GameObject Go;

		public BuildingEntity Building;

		public bool OnMovingCrystal;

		public Transform Parent;

		public bool ParentRead;

		public bool InContainer;

		public bool FillsItself;
	}

	[HarmonyPatch]
	private static class StartPatch
	{
		private static IEnumerable<MethodBase> TargetMethods()
		{
			Type[] array = new Type[13]
			{
				typeof(Item),
				typeof(BuildingEntity),
				typeof(IKHandle),
				typeof(SpiderHandler),
				typeof(JumpPadScript),
				typeof(GeyserScript),
				typeof(DamagingCrate),
				typeof(GrabberPlant),
				typeof(CampfireAnimation),
				typeof(WaterContainerItem),
				typeof(BatteryRecharger),
				typeof(Talker),
				typeof(TraderScript)
			};
			for (int i = 0; i < array.Length; i++)
			{
				MethodInfo methodInfo = AccessTools.DeclaredMethod(array[i], "Start");
				if (methodInfo != null)
				{
					yield return methodInfo;
				}
			}
			MethodInfo methodInfo2 = AccessTools.DeclaredMethod(typeof(LifepodShower), "Awake");
			if (methodInfo2 != null)
			{
				yield return methodInfo2;
			}
		}

		private static void Postfix(Behaviour __instance)
		{
			Register(__instance);
		}
	}

	[HarmonyPatch]
	private static class ItemWatch
	{
		private static IEnumerable<MethodBase> TargetMethods()
		{
			return from m in ItemWatchers()
				where m != null && m.GetParameters().Length != 0
				select m;
		}

		private static void Postfix(object[] __args)
		{
			if (__args.Length != 0 && __args[0] is Item b)
			{
				Told(b);
			}
		}
	}

	[HarmonyPatch]
	private static class UnloadAllWatch
	{
		private static bool Prepare()
		{
			return Find(typeof(Container), "UnloadAllItems") != null;
		}

		private static MethodBase TargetMethod()
		{
			return Find(typeof(Container), "UnloadAllItems");
		}

		private static void Prefix(Container __instance, out List<Item> __state)
		{
			__state = null;
			if (ByScript.Count == 0 || __instance == null)
			{
				return;
			}
			foreach (Transform item in __instance.transform)
			{
				if (item.TryGetComponent<Item>(out var component))
				{
					if (__state == null)
					{
						__state = new List<Item>();
					}
					__state.Add(component);
				}
			}
		}

		private static void Postfix(List<Item> __state)
		{
			if (__state == null)
			{
				return;
			}
			foreach (Item item in __state)
			{
				Told(item);
			}
		}
	}

	[HarmonyPatch]
	private static class BodyWatch
	{
		private static IEnumerable<MethodBase> TargetMethods()
		{
			return from m in BodyWatchers()
				where m != null
				select m;
		}

		private static void Postfix(Component __instance)
		{
			ToldWhole(__instance);
		}
	}

	[HarmonyPatch]
	private static class DamageWatch
	{
		private static bool Prepare()
		{
			return DamageCheck() != null;
		}

		private static MethodBase TargetMethod()
		{
			return DamageCheck();
		}

		private static void Postfix(BuildingEntity __instance)
		{
			if (GeysersOn.Count != 0 && (object)__instance != null && GeysersOn.TryGetValue(__instance, out var value))
			{
				for (int i = 0; i < value.Count; i++)
				{
					Changed(value[i]);
				}
			}
		}
	}

	[HarmonyPatch]
	private static class FanWatch
	{
		private static AccessTools.FieldRef<FanTrap, bool> _loose;

		private static bool Prepare()
		{
			try
			{
				_loose = _loose ?? AccessTools.FieldRefAccess<FanTrap, bool>("dislodged");
				return true;
			}
			catch
			{
				return false;
			}
		}

		private static MethodBase TargetMethod()
		{
			return Find(typeof(FanTrap), "OnWillRenderObject");
		}

		private static void Prefix(FanTrap __instance, out bool __state)
		{
			__state = _loose(__instance);
		}

		private static void Postfix(FanTrap __instance, bool __state)
		{
			if (!__state && _loose(__instance))
			{
				ToldWhole(__instance);
			}
		}
	}

	[HarmonyPatch]
	private static class TouchWatch
	{
		private static IEnumerable<MethodBase> TargetMethods()
		{
			return from w in TouchWatchers
				select Find(w.Type, w.Method, w.Takes) into m
				where m != null
				select m;
		}

		private static void Postfix(Behaviour __instance)
		{
			if ((object)__instance != null && ByScript.Count > 0 && ByScript.TryGetValue(__instance, out var value))
			{
				Changed(value);
			}
		}
	}

	[HarmonyPatch]
	private static class ChunkWatch
	{
		private static IEnumerable<MethodBase> TargetMethods()
		{
			return from m in ChunkWatchers()
				where m != null
				select m;
		}

		private static void Postfix()
		{
			_chunksChanged = true;
			ChunkSwitches++;
		}
	}

	internal static ConfigEntry<bool> Enabled;

	private const int PauseChecksPerFrame = 128;

	private const int MoveChecksPerFrame = 128;

	private const int SpareChecksPerFrame = 16;

	private const int SpareChunkReadsPerFrame = 16;

	internal static int Paused;

	internal static int Known;

	internal static bool Measure = false;

	internal static readonly long[] StepTicks = new long[4];

	internal static int RunOnceCount;

	internal static int WakeCount;

	internal static int PauseCount;

	internal static int OffWholeCount;

	internal static readonly Dictionary<string, long[]> MovesByKind = new Dictionary<string, long[]>();

	private const int ItemsGroup = 1;

	private const int BodiesGroup = 2;

	private static AccessTools.FieldRef<BuildingEntity, Rigidbody2D> _buildingBody;

	private static AccessTools.FieldRef<SpiderHandler, Rigidbody2D> _spiderBody;

	private static AccessTools.FieldRef<SpiderHandler, BuildingEntity> _spiderBuilding;

	private static AccessTools.FieldRef<BushCol, float> _bushTime;

	private static AccessTools.FieldRef<BarbedFence, float> _fenceCooldown;

	private static AccessTools.FieldRef<JumpPadScript, float> _jumpCooldown;

	private static AccessTools.FieldRef<JumpPadScript, Light2D> _jumpLight;

	private static AccessTools.FieldRef<JumpPadScript, Renderer> _jumpChild;

	private static AccessTools.FieldRef<LifepodShower, float> _showerActive;

	private static AccessTools.FieldRef<GeyserScript, float> _geyserRumble;

	private static AccessTools.FieldRef<GeyserScript, float> _geyserActivated;

	private static AccessTools.FieldRef<GeyserScript, float> _geyserLastHp;

	private static AccessTools.FieldRef<GeyserScript, BuildingEntity> _geyserBuilding;

	private static AccessTools.FieldRef<GeyserScript, Vector2> _geyserOrigin;

	private static AccessTools.FieldRef<DamagingCrate, Rigidbody2D> _crateBody;

	private static AccessTools.FieldRef<DamagingCrate, Vector2> _crateSpeed;

	private static AccessTools.FieldRef<GrabberPlant, Rigidbody2D> _plantHolding;

	private static AccessTools.FieldRef<CampfireAnimation, float> _fireFrame;

	private static AccessTools.FieldRef<CampfireAnimation, Sprite[]> _fireSprites;

	private static AccessTools.FieldRef<WaterContainerItem, SpriteRenderer> _waterFill;

	private static AccessTools.FieldRef<WaterContainerItem, SpriteRenderer> _waterPicture;

	private static AccessTools.FieldRef<BatteryRecharger, Item[]> _chargerSlots;

	private static AccessTools.FieldRef<DrillPod, bool> _podWorks;

	private static AccessTools.FieldRef<DrillPod, float> _podHeld;

	private static AccessTools.FieldRef<Talker, string> _talkerLine;

	private static AccessTools.FieldRef<Talker, float> _talkerTime;

	private static AccessTools.FieldRef<TraderScript, float> _traderStands;

	private static AccessTools.FieldRef<TraderScript, float> _traderSways;

	private static AccessTools.FieldRef<TraderScript, BuildingEntity> _traderBuilding;

	private static Dictionary<Type, Kind> _kinds;

	private static readonly List<Kind> KindList = new List<Kind>();

	private static readonly List<Entry> All = new List<Entry>();

	private static readonly List<Entry> PendingList = new List<Entry>();

	private static readonly Dictionary<Behaviour, Entry> ByScript = new Dictionary<Behaviour, Entry>();

	private static readonly Dictionary<GameObject, List<Entry>> ByOwner = new Dictionary<GameObject, List<Entry>>();

	private static readonly Dictionary<BuildingEntity, List<Entry>> GeysersOn = new Dictionary<BuildingEntity, List<Entry>>();

	private static List<Entry>[] _byChunk = new List<Entry>[0];

	private static float _now;

	private static Kind _fireKind;

	private static int _swapsSeen;

	private static bool[] _drawn = new bool[0];

	private static WorldGeneration _world;

	private static int _pauseCursor;

	private static int _entryErrors;

	private static int _chunkCursor;

	private static int _moveKind;

	private static int _moveCursor;

	private static int _spareKind;

	private static int _spareCursor;

	private static bool _broken;

	private static bool _scannedThisWorld;

	private static bool _chunksChanged = true;

	private static bool? _chunkWatchOk;

	internal static int ChunkSwitches;

	private static readonly (Type Type, string Method, Type[] Takes)[] TouchWatchers = new (Type, string, Type[])[8]
	{
		(typeof(BushCol), "OnTriggerEnter2D", Type.EmptyTypes),
		(typeof(BarbedFence), "OnTriggerEnter2D", Type.EmptyTypes),
		(typeof(JumpPadScript), "OnCollisionEnter2D", Type.EmptyTypes),
		(typeof(LifepodShower), "Activate", Type.EmptyTypes),
		(typeof(GeyserScript), "OnTriggerEnter2D", Type.EmptyTypes),
		(typeof(BatteryRecharger), "OnUse", Type.EmptyTypes),
		(typeof(DrillPod), "OnUse", Type.EmptyTypes),
		(typeof(Talker), "Talk", new Type[4]
		{
			typeof(List<string>),
			typeof(Limb),
			typeof(bool),
			typeof(bool)
		})
	};

	private static Dictionary<Type, Kind> Kinds
	{
		get
		{
			if (_kinds != null)
			{
				return _kinds;
			}
			Dictionary<Type, Kind> kinds = new Dictionary<Type, Kind>();
			Add<Item>(() => new ItemKind(), farOnly: true, Watch.WhenTold, 1);
			Add<BuildingEntity>(() => new BuildingKind(), farOnly: true, Watch.WhenTold, 2);
			Add<IKHandle>(() => new IKKind(), farOnly: true, Watch.Never);
			Add<GrabberPlant>(() => new PlantKind(), farOnly: true, Watch.Never);
			Add<SpiderHandler>(() => new SpiderKind(), farOnly: true, Watch.WhenTold, 2);
			Add<BushCol>(() => new BushKind(), farOnly: false, Watch.WhenTold);
			Add<BarbedFence>(() => new FenceKind(), farOnly: false, Watch.WhenTold);
			Add<JumpPadScript>(() => new JumpPadKind(), farOnly: false, Watch.WhenTold);
			Add<LifepodShower>(() => new ShowerKind(), farOnly: false, Watch.WhenTold);
			Add<GeyserScript>(() => new GeyserKind(), farOnly: false, Watch.WhenTold);
			Add<DamagingCrate>(() => new CrateKind(), farOnly: true, Watch.WhenTold, 2);
			Add<ChunkScript>(() => new ChunkKind(), farOnly: true, Watch.Never);
			Add<WaterContainerItem>(() => new WaterKind(), farOnly: true, Watch.EveryFrame);
			Add<BatteryRecharger>(() => new ChargerKind(), farOnly: false, Watch.WhenTold, 0, 1334033154u);
			Add<DrillPod>(() => new PodKind(), farOnly: false, Watch.WhenTold, 0, 835500555u);
			Add<CaveTickSpawner>(() => new NestKind(), farOnly: false, Watch.Never, 0, 1745826656u);
			Add<Talker>(() => new TalkerKind(), farOnly: false, Watch.WhenTold, 0, 2552669427u);
			Add<TraderScript>(() => new TraderKind(), farOnly: true, Watch.Never, 0, 1225356843u);
			try
			{
				if (FireUpdateAsChecked())
				{
					Add<CampfireAnimation>(() => new FireKind(), farOnly: true, Watch.Never);
					kinds.TryGetValue(typeof(CampfireAnimation), out _fireKind);
				}
				else
				{
					Plugin.Log.LogWarning("Skip idle updates: the fires' animation looks different (game updated?), left to the game.");
				}
			}
			catch (Exception ex)
			{
				Plugin.Log.LogWarning("Skip idle updates: the fires' animation couldn't be checked, left to the game: " + ex.Message);
			}
			_kinds = kinds;
			CheckWatches();
			return _kinds;
			void Add<T>(Func<Kind> make, bool farOnly, Watch how, int group = 0, uint code = 0u) where T : Behaviour
			{
				try
				{
					if (code != 0)
					{
						uint num = CodeNumber(typeof(T));
						if (num != code)
						{
							throw new InvalidOperationException($"its code is another one, {num:X8}");
						}
					}
					Kind kind = make();
					kind.Name = typeof(T).Name;
					kind.Type = typeof(T);
					kind.FarOnly = farOnly;
					kind.How = how;
					kind.Group = group;
					if (kind.RunOnce == null)
					{
						kind.RunOnce = UpdateOf<T>();
					}
					kinds[typeof(T)] = kind;
					KindList.Add(kind);
				}
				catch (Exception ex2)
				{
					Plugin.Log.LogWarning("Skip idle updates: " + typeof(T).Name + " looks different (game updated?), left to the game: " + ex2.Message);
				}
			}
		}
	}

	internal static bool ChunksWatched
	{
		get
		{
			if (!_chunkWatchOk.HasValue)
			{
				_chunkWatchOk = ChunkWatchers().All((MethodBase m) => Watched(m, typeof(ChunkWatch)));
			}
			return _chunkWatchOk.Value;
		}
	}

	private static void Lap(int step, ref long at)
	{
		long timestamp = Stopwatch.GetTimestamp();
		StepTicks[step] += timestamp - at;
		at = timestamp;
	}

	private static void CountMove(Kind kind, bool? relocated)
	{
		if (!MovesByKind.TryGetValue(kind.Name, out var value))
		{
			value = (MovesByKind[kind.Name] = new long[3]);
		}
		if (!relocated.HasValue)
		{
			value[0]++;
			return;
		}
		value[1]++;
		if (relocated.Value)
		{
			value[2]++;
		}
	}

	public override void Bind(ConfigFile config)
	{
		Enabled = config.Bind("Performance", "FarUpdates", defaultValue: true, "The game runs things every frame even when they have nothing to do, like idle jump pads and geysers, bottles in your bags, or far-away creatures it has already paused. This mod skips them until they have something to do again, so nothing you see changes. Only works solo.");
		VideoSettings.Toggle(Enabled, "Skip idle updates", Enabled.Description.Description);
	}

	private static Action<Behaviour> UpdateOf<T>() where T : Behaviour
	{
		MethodInfo methodInfo = AccessTools.Method(typeof(T), "Update");
		if (methodInfo == null)
		{
			throw new MissingMethodException(typeof(T).Name + ".Update");
		}
		Action<T> call = AccessTools.MethodDelegate<Action<T>>(methodInfo);
		return (Behaviour b) =>
		{
			call((T)b);
		};
	}

	private static bool Parked(Entry ik)
	{
		if ((object)ik.Owner == null || !ByOwner.TryGetValue(ik.Owner, out var value))
		{
			return true;
		}
		for (int i = 0; i < value.Count; i++)
		{
			Entry entry = value[i];
			if (!(entry.K is IKKind) && entry.PausedAt < 0 && entry.B != null && entry.B.isActiveAndEnabled)
			{
				return false;
			}
		}
		return true;
	}

	private static bool FireUpdateAsChecked()
	{
		MethodInfo methodInfo = AccessTools.DeclaredMethod(typeof(CampfireAnimation), "Update");
		if (methodInfo == null)
		{
			return false;
		}
		HashSet<string> hashSet = new HashSet<string>
		{
			"get_sortingOrder", "set_sortingOrder", "get_transform", "get_zero", "set_eulerAngles", "get_parent", "get_position", "get_up", "op_Multiply", "op_Addition",
			"set_position", "get_time", "PerlinNoise1D", "set_intensity", "set_sprite", "get_deltaTime"
		};
		int num = 0;
		int num2 = 0;
		foreach (KeyValuePair<OpCode, object> item in PatchProcessor.ReadMethodBody(methodInfo))
		{
			OpCode key = item.Key;
			if (key == OpCodes.Call || key == OpCodes.Callvirt)
			{
				if (!(item.Value is MethodBase methodBase) || !hashSet.Contains(methodBase.Name))
				{
					return false;
				}
			}
			else if (key == OpCodes.Ldc_R4 && item.Value is float num3 && num3 == 28f)
			{
				num++;
			}
			else if (key == OpCodes.Stfld && item.Value is FieldInfo { Name: "index" })
			{
				num2++;
			}
			else if (key == OpCodes.Stfld || key == OpCodes.Stsfld || key == OpCodes.Stelem_Ref)
			{
				return false;
			}
		}
		if (num == 1)
		{
			return num2 == 2;
		}
		return false;
	}

	internal static uint CodeNumber(Type type)
	{
		uint number = 2166136261u;
		string[] array = new string[2] { "Update", "LateUpdate" };
		foreach (string name in array)
		{
			MethodInfo method = type.GetMethod(name, BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
			if (method == null)
			{
				continue;
			}
			foreach (KeyValuePair<OpCode, object> item in PatchProcessor.ReadMethodBody(method))
			{
				Mix(item.Key.Name);
				if (item.Value is MemberInfo { DeclaringType: var declaringType } memberInfo)
				{
					Mix(declaringType?.Name + "." + memberInfo.Name);
				}
				else if (item.Value is string || item.Value is IConvertible)
				{
					Mix(Convert.ToString(item.Value, CultureInfo.InvariantCulture));
				}
			}
		}
		return number;
		void Mix(string s)
		{
			foreach (char c in s)
			{
				number = (number ^ c) * 16777619;
			}
		}
	}

	internal static void Register(Behaviour b)
	{
		Register(b, -1);
	}

	private static void Register(Behaviour b, int home)
	{
		if (_broken || b == null || TogetherMod.Active || ByScript.ContainsKey(b) || !Kinds.TryGetValue(b.GetType(), out var value) || b is IKHandle { alwaysUpdate: not false } || (b is BuildingEntity instance && _buildingBody(instance) == null) || (b is Talker talker && talker.body != null))
		{
			return;
		}
		Entry entry = new Entry
		{
			B = b,
			T = b.transform,
			Go = b.gameObject,
			K = value,
			Index = All.Count,
			Owner = FarAreas.OwnerOf(b.transform),
			Home = home,
			Since = Time.frameCount
		};
		if (value is FireKind)
		{
			CrystalBehaviour componentInParent = b.GetComponentInParent<CrystalBehaviour>();
			entry.OnMovingCrystal = componentInParent != null && Crystals.CanMove(componentInParent);
		}
		All.Add(entry);
		ByScript[b] = entry;
		if (entry.Owner != null)
		{
			if (!ByOwner.TryGetValue(entry.Owner, out var value2))
			{
				value2 = (ByOwner[entry.Owner] = new List<Entry>(2));
			}
			value2.Add(entry);
		}
		Known = All.Count;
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
			if (!Enabled.Value || PerformanceFixes.Suspended || world == null || !world.worldExists || world.generatingWorld || world.renderChunks == null || TogetherMod.Active)
			{
				if (Paused > 0)
				{
					TickOff();
					WakeAll();
				}
				if (world == null || world.generatingWorld)
				{
					_scannedThisWorld = false;
				}
				_chunksChanged = true;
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
				if (!_scannedThisWorld)
				{
					ScanWorld();
				}
				Step(world);
			}
		}
		catch (Exception arg)
		{
			_broken = true;
			Plugin.Log.LogError($"Skip idle updates stopped, everything is back on: {arg}");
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
		for (int i = 0; i < 128; i++)
		{
			if (All.Count <= 0)
			{
				break;
			}
			if (_pauseCursor >= All.Count)
			{
				_pauseCursor = 0;
			}
			Entry entry = All[_pauseCursor];
			if (entry.B == null)
			{
				Forget(entry);
			}
			else
			{
				_pauseCursor++;
			}
		}
	}

	private static void NewWorld(WorldGeneration world)
	{
		WakeAll();
		_world = world;
		int num = world.renderChunks.GetLength(0) * world.renderChunks.GetLength(1);
		_byChunk = new List<Entry>[num];
		_drawn = new bool[num];
		for (int i = 0; i < num; i++)
		{
			_drawn[i] = true;
		}
		_chunksChanged = true;
		_chunkCursor = 0;
		for (int num2 = All.Count - 1; num2 >= 0; num2--)
		{
			if (All[num2].B == null)
			{
				Forget(All[num2]);
			}
		}
	}

	private static void ScanWorld()
	{
		_scannedThisWorld = true;
		foreach (Kind value in Kinds.Values)
		{
			OtherMods.Hooks hooks = OtherMods.PerFrameHooks(value.Type, out var who);
			value.LeftAlone = hooks == OtherMods.Hooks.Other;
			value.WaitFirst = hooks == OtherMods.Hooks.FindOnly;
			if (value.LeftAlone)
			{
				OtherMods.Tell("Skip idle updates", value.Name, who);
			}
		}
		BushCol[] array = UnityEngine.Object.FindObjectsOfType<BushCol>();
		for (int i = 0; i < array.Length; i++)
		{
			Register(array[i]);
		}
		BarbedFence[] array2 = UnityEngine.Object.FindObjectsOfType<BarbedFence>();
		for (int i = 0; i < array2.Length; i++)
		{
			Register(array2[i]);
		}
		DrillPod[] array3 = UnityEngine.Object.FindObjectsOfType<DrillPod>();
		for (int i = 0; i < array3.Length; i++)
		{
			Register(array3[i]);
		}
		CaveTickSpawner[] array4 = UnityEngine.Object.FindObjectsOfType<CaveTickSpawner>();
		for (int i = 0; i < array4.Length; i++)
		{
			Register(array4[i]);
		}
		TilemapRenderer[,] renderChunks = WorldGeneration.world.renderChunks;
		int length = renderChunks.GetLength(1);
		for (int j = 0; j < renderChunks.GetLength(0); j++)
		{
			for (int k = 0; k < length; k++)
			{
				TilemapRenderer tilemapRenderer = renderChunks[j, k];
				ChunkScript chunkScript = ((tilemapRenderer != null) ? tilemapRenderer.GetComponent<ChunkScript>() : null);
				if (chunkScript != null && chunkScript.renderer == tilemapRenderer)
				{
					Register(chunkScript, j * length + k);
				}
			}
		}
	}

	private static int ChunkOf(WorldGeneration world, Vector2 position)
	{
		Vector2Int vector2Int = world.BlockToChunkPos(world.WorldToBlockPos(position));
		return vector2Int.x * world.renderChunks.GetLength(1) + vector2Int.y;
	}

	private static void TickOff()
	{
		for (int i = 0; i < KindList.Count; i++)
		{
			Kind kind = KindList[i];
			if (kind.WhileOff == null)
			{
				continue;
			}
			List<Entry> off = kind.Off;
			for (int j = 0; j < off.Count; j++)
			{
				Entry entry = off[j];
				if (!entry.Dormant && !(entry.B == null) && entry.Go.activeInHierarchy)
				{
					kind.WhileOff(entry.B);
				}
			}
		}
	}

	private static void Step(WorldGeneration world)
	{
		_now = Time.time;
		TickOff();
		TilemapRenderer[,] renderChunks = world.renderChunks;
		int length = renderChunks.GetLength(1);
		long at = (Measure ? Stopwatch.GetTimestamp() : 0);
		int num = _drawn.Length;
		if (_chunksChanged || !ChunksWatched)
		{
			_chunksChanged = false;
			for (int i = 0; i < num; i++)
			{
				ReadChunk(renderChunks, length, i);
			}
		}
		else
		{
			int num2 = Feature.Paced(16);
			while (num2 > 0 && num > 0)
			{
				if (_chunkCursor >= num)
				{
					_chunkCursor = 0;
				}
				ReadChunk(renderChunks, length, _chunkCursor++);
				num2--;
			}
		}
		bool flag = Crystals.Swaps != _swapsSeen;
		_swapsSeen = Crystals.Swaps;
		if (_fireKind != null && _fireKind.Off.Count > 0)
		{
			List<Entry> off = _fireKind.Off;
			for (int num3 = off.Count - 1; num3 >= 0; num3--)
			{
				if (num3 < off.Count)
				{
					Entry entry = off[num3];
					if ((entry.OnMovingCrystal || flag) && !entry.Dormant && !(entry.B == null))
					{
						MovedTo(entry, ChunkOf(world, entry.T.position));
					}
				}
			}
		}
		if (Measure)
		{
			Lap(0, ref at);
		}
		for (int j = 0; j < KindList.Count; j++)
		{
			if (KindList[j].How == Watch.EveryFrame)
			{
				CheckAll(KindList[j]);
			}
		}
		for (int k = 0; k < PendingList.Count; k++)
		{
			Entry entry2 = PendingList[k];
			entry2.Pending = false;
			Check(entry2);
		}
		PendingList.Clear();
		for (int num4 = Feature.Paced(16); num4 > 0; num4--)
		{
			Entry entry3 = NextOff(ref _spareKind, ref _spareCursor, farOnly: false);
			if (entry3 == null)
			{
				break;
			}
			Check(entry3);
		}
		if (Measure)
		{
			Lap(1, ref at);
		}
		int num5 = Feature.Paced(128);
		while (num5 > 0 && All.Count > 0)
		{
			if (_pauseCursor >= All.Count)
			{
				_pauseCursor = 0;
			}
			Entry entry4 = All[_pauseCursor];
			if (entry4.B == null)
			{
				Forget(entry4);
			}
			else
			{
				_pauseCursor++;
				if (!entry4.Never && !entry4.Dormant && entry4.PausedAt < 0 && !entry4.K.LeftAlone && entry4.B.isActiveAndEnabled && (!entry4.K.WaitFirst || Time.frameCount - entry4.Since >= 2))
				{
					int num6 = -1;
					bool far = true;
					if (entry4.K.FarOnly)
					{
						num6 = ((entry4.Home >= 0) ? entry4.Home : ChunkOf(world, entry4.T.position));
						far = !_drawn[num6];
					}
					if (entry4.K.Idle(entry4, far))
					{
						Pause(entry4, num6);
					}
				}
			}
			num5--;
		}
		if (Measure)
		{
			Lap(2, ref at);
		}
		for (int num7 = Feature.Paced(128); num7 > 0; num7--)
		{
			Entry entry5 = NextOff(ref _moveKind, ref _moveCursor, farOnly: true);
			if (entry5 == null)
			{
				break;
			}
			if (!entry5.Dormant && entry5.Home < 0 && !entry5.OnMovingCrystal && !(entry5.B == null))
			{
				Transform t = entry5.T;
				if (Measure)
				{
					CountMove(entry5.K, null);
				}
				if (t.hasChanged)
				{
					t.hasChanged = false;
					int num8 = ChunkOf(world, t.position);
					if (Measure)
					{
						CountMove(entry5.K, num8 != entry5.Chunk);
					}
					MovedTo(entry5, num8);
					if ((object)entry5.Owner != null && ByOwner.TryGetValue(entry5.Owner, out var value))
					{
						for (int l = 0; l < value.Count; l++)
						{
							Entry entry6 = value[l];
							if (entry6 != entry5 && (object)entry6.T == t && entry6.PausedAt >= 0 && entry6.K.FarOnly && entry6.Home < 0)
							{
								MovedTo(entry6, num8);
							}
						}
					}
				}
			}
		}
		if (Measure)
		{
			Lap(3, ref at);
		}
	}

	private static void MovedTo(Entry e, int chunk)
	{
		if (chunk != e.Chunk)
		{
			if (_drawn[chunk])
			{
				Wake(e);
			}
			else
			{
				MoveToChunk(e, chunk);
			}
		}
	}

	private static void ReadChunk(TilemapRenderer[,] renderers, int height, int i)
	{
		TilemapRenderer tilemapRenderer = renderers[i / height, i % height];
		bool flag = tilemapRenderer == null || tilemapRenderer.enabled;
		if (flag && !_drawn[i])
		{
			WakeChunk(i);
		}
		_drawn[i] = flag;
	}

	private static void Check(Entry e)
	{
		if (e.PausedAt < 0 || e.Dormant)
		{
			return;
		}
		if (e.B == null)
		{
			Forget(e);
			return;
		}
		if (!e.Go.activeInHierarchy)
		{
			OffWholeCount++;
			Wake(e);
			return;
		}
		try
		{
			if (!e.K.StillIdle(e))
			{
				RunOnceCount++;
				e.K.RunOnce(e.B);
				if (!e.K.StillIdle(e) || !e.K.Idle(e, !e.K.FarOnly || !_drawn[e.Chunk]))
				{
					Wake(e);
				}
			}
		}
		catch (Exception ex)
		{
			e.Never = true;
			Wake(e);
			if (++_entryErrors <= 3)
			{
				Plugin.Log.LogWarning("Skip idle updates: a " + e.K.Name + " failed, so it's left to the game: " + ex.Message);
			}
		}
	}

	private static void CheckAll(Kind kind)
	{
		List<Entry> off = kind.Off;
		for (int num = off.Count - 1; num >= 0; num--)
		{
			if (num < off.Count)
			{
				Check(off[num]);
			}
		}
	}

	private static Entry NextOff(ref int kindAt, ref int cursor, bool farOnly)
	{
		for (int i = 0; i <= KindList.Count; i++)
		{
			if (kindAt >= KindList.Count)
			{
				kindAt = 0;
				cursor = 0;
			}
			Kind kind = KindList[kindAt];
			if ((!farOnly || kind.FarOnly) && cursor < kind.Off.Count)
			{
				return kind.Off[cursor++];
			}
			kindAt++;
			cursor = 0;
		}
		return null;
	}

	private static void Pause(Entry e, int chunk)
	{
		PauseCount++;
		e.B.enabled = false;
		e.PausedAt = e.K.Off.Count;
		e.K.Off.Add(e);
		Paused++;
		if (chunk >= 0)
		{
			AddToChunk(e, chunk);
		}
	}

	private static void Wake(Entry e)
	{
		WakeCount++;
		RemoveFromPaused(e);
		RemoveFromChunk(e);
		if (e.B != null)
		{
			e.B.enabled = true;
		}
		if (e.K is IKKind || (object)e.Owner == null || !ByOwner.TryGetValue(e.Owner, out var value))
		{
			return;
		}
		for (int i = 0; i < value.Count; i++)
		{
			if (value[i].K is IKKind && value[i].PausedAt >= 0)
			{
				Wake(value[i]);
			}
		}
	}

	private static void WakeChunk(int chunk)
	{
		List<Entry> list = ((chunk < _byChunk.Length) ? _byChunk[chunk] : null);
		if (list == null)
		{
			return;
		}
		for (int num = list.Count - 1; num >= 0; num--)
		{
			if (num < list.Count)
			{
				Wake(list[num]);
			}
		}
	}

	private static void WakeAll()
	{
		foreach (Kind kind in KindList)
		{
			for (int num = kind.Off.Count - 1; num >= 0; num--)
			{
				if (num < kind.Off.Count)
				{
					Wake(kind.Off[num]);
				}
			}
		}
		Paused = 0;
		foreach (Entry pending in PendingList)
		{
			pending.Pending = false;
		}
		PendingList.Clear();
		_chunksChanged = true;
	}

	private static void Forget(Entry e)
	{
		RemoveFromPaused(e);
		RemoveFromChunk(e);
		if ((object)e.B != null)
		{
			ByScript.Remove(e.B);
		}
		if ((object)e.Building != null && GeysersOn.TryGetValue(e.Building, out var value))
		{
			value.Remove(e);
			if (value.Count == 0)
			{
				GeysersOn.Remove(e.Building);
			}
		}
		if ((object)e.Owner != null && ByOwner.TryGetValue(e.Owner, out var value2))
		{
			value2.Remove(e);
			if (value2.Count == 0)
			{
				ByOwner.Remove(e.Owner);
			}
		}
		int num = All.Count - 1;
		if (e.Index >= 0 && e.Index <= num && All[e.Index] == e)
		{
			All[e.Index] = All[num];
			All[e.Index].Index = e.Index;
			All.RemoveAt(num);
		}
		e.Index = -1;
		Known = All.Count;
	}

	private static void RemoveFromPaused(Entry e)
	{
		if (e.PausedAt >= 0)
		{
			List<Entry> off = e.K.Off;
			int num = off.Count - 1;
			if (e.PausedAt <= num && off[e.PausedAt] == e)
			{
				off[e.PausedAt] = off[num];
				off[e.PausedAt].PausedAt = e.PausedAt;
				off.RemoveAt(num);
				Paused--;
			}
			e.PausedAt = -1;
		}
	}

	private static void AddToChunk(Entry e, int chunk)
	{
		if (chunk >= 0 && chunk < _byChunk.Length)
		{
			List<Entry> list = _byChunk[chunk] ?? (_byChunk[chunk] = new List<Entry>());
			e.Chunk = chunk;
			e.ChunkAt = list.Count;
			list.Add(e);
		}
	}

	private static void RemoveFromChunk(Entry e)
	{
		if (e.Chunk < 0 || e.Chunk >= _byChunk.Length || _byChunk[e.Chunk] == null)
		{
			e.Chunk = (e.ChunkAt = -1);
			return;
		}
		List<Entry> list = _byChunk[e.Chunk];
		int num = list.Count - 1;
		if (e.ChunkAt >= 0 && e.ChunkAt <= num && list[e.ChunkAt] == e)
		{
			list[e.ChunkAt] = list[num];
			list[e.ChunkAt].ChunkAt = e.ChunkAt;
			list.RemoveAt(num);
		}
		e.Chunk = (e.ChunkAt = -1);
	}

	private static void MoveToChunk(Entry e, int chunk)
	{
		RemoveFromChunk(e);
		AddToChunk(e, chunk);
	}

	internal static void SetDormant(GameObject owner, bool dormant)
	{
		if ((object)owner == null || !ByOwner.TryGetValue(owner, out var value))
		{
			return;
		}
		Transform transform = ((dormant && owner != null) ? owner.transform : null);
		foreach (Entry item in value)
		{
			item.Dormant = transform != null && item.T != null && item.T.IsChildOf(transform);
			if (!dormant)
			{
				Changed(item);
			}
		}
	}

	private static void Changed(Entry e)
	{
		if (e.PausedAt >= 0 && !e.Pending)
		{
			e.Pending = true;
			PendingList.Add(e);
		}
	}

	private static MethodBase Find(Type type, string name, params Type[] parameters)
	{
		try
		{
			return AccessTools.DeclaredMethod(type, name, (parameters.Length != 0) ? parameters : null);
		}
		catch
		{
			return null;
		}
	}

	private static IEnumerable<MethodBase> ItemWatchers()
	{
		yield return Find(typeof(Body), "DropItem", typeof(Item));
		yield return Find(typeof(Body), "DropWearable", typeof(Item));
		yield return Find(typeof(Container), "UnloadItem");
		yield return Find(typeof(Container), "UnloadAllItems");
	}

	private static IEnumerable<MethodBase> BodyWatchers()
	{
		yield return Find(typeof(StalactiteDropper), "Drop");
		yield return Find(typeof(LaserDroneScript), "Open");
	}

	private static IEnumerable<MethodBase> ChunkWatchers()
	{
		yield return Find(typeof(WorldGeneration), "UpdateChunkVisibility");
		yield return Find(typeof(WorldGeneration), "DisableAllChunks");
	}

	private static bool Watched(MethodBase method, Type by)
	{
		if (method != null)
		{
			return Harmony.GetPatchInfo(method)?.Postfixes.Any((Patch p) => p.PatchMethod.DeclaringType == by) ?? false;
		}
		return false;
	}

	private static void CheckWatches()
	{
		bool flag = ItemWatchers().All((MethodBase m) => Watched(m, typeof(ItemWatch)) || Watched(m, typeof(UnloadAllWatch)));
		bool flag2 = BodyWatchers().All((MethodBase m) => Watched(m, typeof(BodyWatch))) && Watched(Find(typeof(FanTrap), "OnWillRenderObject"), typeof(FanWatch));
		bool flag3 = Watched(DamageCheck(), typeof(DamageWatch));
		if (!ChunksWatched)
		{
			Plugin.Log.LogWarning("Skip idle updates: the game's chunk switching isn't where it was (game updated?), so every chunk is read every frame.");
		}
		foreach (KeyValuePair<Type, Kind> pair in _kinds)
		{
			Kind value = pair.Value;
			if (value.How == Watch.WhenTold)
			{
				bool flag4 = TouchWatchers.Any(((Type Type, string Method, Type[] Takes) w) => w.Type == pair.Key && Watched(Find(w.Type, w.Method, w.Takes), typeof(TouchWatch)));
				if (!((value.Group == 1) ? flag : ((value.Group == 2) ? flag2 : ((pair.Key == typeof(GeyserScript)) ? (flag3 & flag4) : flag4))))
				{
					value.How = Watch.EveryFrame;
					Plugin.Log.LogWarning("Skip idle updates: what changes a " + value.Name + " isn't where it was (game updated?), so they're looked at every frame.");
				}
			}
		}
	}

	private static MethodBase DamageCheck()
	{
		return Find(typeof(BuildingEntity), "CheckDamage");
	}

	private static void Told(Behaviour b)
	{
		if ((object)b != null && ByScript.Count > 0 && ByScript.TryGetValue(b, out var value))
		{
			Changed(value);
		}
	}

	private static void ToldWhole(Component c)
	{
		if ((object)c == null || ByScript.Count == 0)
		{
			return;
		}
		GameObject gameObject = FarAreas.OwnerOf(c.transform);
		if ((object)gameObject != null && ByOwner.TryGetValue(gameObject, out var value))
		{
			for (int i = 0; i < value.Count; i++)
			{
				Changed(value[i]);
			}
		}
	}

	internal static string Describe()
	{
		return string.Join(", ", from k in KindList
			where k.Off.Count > 0
			orderby k.Off.Count descending
			select $"{k.Name} {k.Off.Count}");
	}

	internal static string DescribeMoved(int most)
	{
		WorldGeneration world = WorldGeneration.world;
		List<string> list = new List<string>();
		if (world == null || world.renderChunks == null)
		{
			return "";
		}
		foreach (Kind kind in KindList)
		{
			if (!kind.FarOnly)
			{
				continue;
			}
			foreach (Entry item in kind.Off)
			{
				if (item.Dormant || item.B == null || item.Home >= 0)
				{
					continue;
				}
				int num = ChunkOf(world, item.T.position);
				if (num != item.Chunk && world.GetClosestChunkRenderer(world.WorldToBlockPos(item.T.position)).enabled)
				{
					string text = ((item.Owner != null && ByOwner.TryGetValue(item.Owner, out var value)) ? string.Join("/", (from m in value
						where m.PausedAt < 0 && m.B != null
						select m.K.Name).Distinct()) : "");
					list.Add(kind.Name + " '" + item.B.name + "' of '" + ((item.Owner != null) ? item.Owner.name : "nothing") + "'" + ((text.Length > 0) ? (" (on there: " + text + ")") : "") + $", chunk {item.Chunk} -> {num}, moved flag {item.T.hasChanged}");
					if (list.Count >= most)
					{
						return string.Join("; ", list);
					}
				}
			}
		}
		return string.Join("; ", list);
	}

	internal static List<Behaviour> SwitchedOff()
	{
		return (from e in KindList.SelectMany((Kind k) => k.Off)
			where e.B != null
			select e.B).ToList();
	}

	internal static string DescribeWatches()
	{
		return string.Join(", ", KindList.Select((Kind k) =>
		{
			string name = k.Name;
			string text = ((k.How == Watch.WhenTold) ? "watched" : ((k.How == Watch.Never) ? "chunk only" : "every frame"));
			return name + " " + text;
		})) + "; chunks " + (ChunksWatched ? "watched" : "read every frame");
	}

	internal static int Unnoticed(out int missedChunk, out int moved, out string example)
	{
		int num = 0;
		missedChunk = (moved = 0);
		example = null;
		WorldGeneration world = WorldGeneration.world;
		if (world == null || world.renderChunks == null || _drawn.Length == 0)
		{
			return 0;
		}
		_now = Time.time;
		bool flag = _chunksChanged || !ChunksWatched;
		foreach (Kind kind in KindList)
		{
			bool flag2 = kind.How == Watch.EveryFrame;
			foreach (Entry item in kind.Off)
			{
				if (item.Dormant || item.Pending || item.B == null)
				{
					continue;
				}
				bool flag3;
				try
				{
					flag3 = kind.StillIdle(item);
				}
				catch
				{
					flag3 = false;
				}
				if (!flag3 && !flag2)
				{
					num++;
					example = example ?? (kind.Name + " '" + item.B.name + "' (its own state)");
				}
				if (!kind.FarOnly | flag)
				{
					continue;
				}
				if (kind is WaterKind)
				{
					SpriteRenderer spriteRenderer = _waterPicture((WaterContainerItem)item.B);
					if ((object)spriteRenderer != null && !spriteRenderer.enabled)
					{
						continue;
					}
				}
				int num2 = ((item.Home >= 0) ? item.Home : ChunkOf(world, item.T.position));
				TilemapRenderer tilemapRenderer = ((item.Home >= 0) ? world.renderChunks[item.Home / world.renderChunks.GetLength(1), item.Home % world.renderChunks.GetLength(1)] : world.GetClosestChunkRenderer(world.WorldToBlockPos(item.T.position)));
				if (!(tilemapRenderer == null) && tilemapRenderer.enabled)
				{
					if (num2 == item.Chunk)
					{
						missedChunk++;
						example = example ?? (kind.Name + " '" + item.B.name + "' (its chunk is drawn)");
					}
					else
					{
						moved++;
					}
				}
			}
		}
		return num;
	}
}
