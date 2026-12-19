using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace ComfortsUnknown.Performance;

internal sealed class TogetherFixes : Feature
{
	private sealed class Copy
	{
		public MethodBase Original;

		public HarmonyPatchType Type;

		public MethodInfo Method;

		public int Priority;

		public string[] Before;

		public string[] After;
	}

	private sealed class Timer
	{
		public MethodBase Original;

		public MethodInfo Method;

		public bool IsPrefix;

		public int Priority;
	}

	[HarmonyPatch]
	private static class QuietLogPatch
	{
		private static bool Prepare()
		{
			return AllParts;
		}

		private static IEnumerable<MethodBase> TargetMethods()
		{
			string[] array = new string[6] { "SyncCreate", "SyncDestroy", "BodyCreate", "BodyDestroy", "PlayerCreate", "PlayerDestroy" };
			foreach (string name in array)
			{
				MethodBase methodBase = TogetherMethod("Together.ItemUpdateInator", name);
				if (methodBase != null)
				{
					yield return methodBase;
				}
			}
		}

		private static bool Prefix()
		{
			if (On)
			{
				return Verbose();
			}
			return true;
		}
	}

	private struct ChunkSpot
	{
		public int RendererX;

		public int RendererY;

		public int TableX;

		public int TableY;
	}

	[HarmonyPatch]
	private static class ChunkChecksPatch
	{
		private static bool Prepare()
		{
			if (AllParts)
			{
				return SleepReady();
			}
			return false;
		}

		private static MethodBase TargetMethod()
		{
			return TogetherMethod("Together.ChunkSleep", "WakeFreshChunks");
		}

		private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
		{
			List<CodeInstruction> list = instructions.ToList();
			try
			{
				Type type = AccessTools.TypeByName("Together.ChunkSleep");
				MethodInfo method = AccessTools.DeclaredMethod(type, "ChunkIsHot", new Type[1] { typeof(long) });
				MethodInfo method2 = AccessTools.DeclaredMethod(type, "ChunkShown", new Type[1] { typeof(long) });
				List<CodeInstruction> list2 = list.Select((CodeInstruction c) => new CodeInstruction(c)).ToList();
				int num = 0;
				foreach (CodeInstruction item in list2)
				{
					if (item.Calls(method))
					{
						item.operand = AccessTools.Method(typeof(TogetherFixes), "ChunkHot");
					}
					else
					{
						if (!item.Calls(method2))
						{
							continue;
						}
						item.operand = AccessTools.Method(typeof(TogetherFixes), "ChunkDrawn");
					}
					item.opcode = OpCodes.Call;
					num++;
				}
				if (num != 2)
				{
					Plugin.Log.LogWarning($"Faster Casualties: Together: its chunk sleep looks different ({num} of 2 checks found).");
				}
				return (num > 0) ? list2 : list;
			}
			catch (Exception ex)
			{
				Plugin.Log.LogWarning("Faster Casualties: Together: its chunk sleep couldn't be changed, so it's left as it is: " + ex.Message);
				return list;
			}
		}
	}

	[HarmonyPatch]
	private static class SleepWakePatch
	{
		private static bool Prepare()
		{
			if (AllParts)
			{
				return SleepReady();
			}
			return false;
		}

		private static MethodBase TargetMethod()
		{
			return TogetherMethod("Together.ChunkSleep", "Wake", new Type[1] { _entryType });
		}

		private static bool Prefix(object entry, bool __runOriginal)
		{
			if (!__runOriginal)
			{
				return false;
			}
			if (!On)
			{
				return true;
			}
			GameObject gameObject = _entryGo(entry);
			if (gameObject != null && (_entryAsleep(entry) || !gameObject.activeSelf || gameObject.transform.parent != null))
			{
				return true;
			}
			WakesSkipped++;
			return false;
		}
	}

	[HarmonyPatch]
	private static class HostSyncPatch
	{
		private static bool Prepare()
		{
			if (AllParts)
			{
				return HostSyncReady();
			}
			return false;
		}

		private static MethodBase TargetMethod()
		{
			return TogetherMethod("Together.ClientMain", "Client_SendCharacterSyncPacket");
		}

		private static bool Prefix(bool __runOriginal)
		{
			if (!__runOriginal)
			{
				return false;
			}
			if (!On || !_netServer())
			{
				return true;
			}
			object[] array = new object[1];
			if (!(bool)_tryLocalNetBody.Invoke(null, array) || !(_netBodyBody.Invoke(array[0], null) is Body body) || body == null)
			{
				return true;
			}
			if (_worldGenerated())
			{
				object[] array2 = new object[3] { _hostId, null, null };
				if (!(bool)_tryPlayerFromId.Invoke(null, array2) || array2[1] == null || !(bool)_playerIsLocal.Invoke(array2[1], null))
				{
					return true;
				}
			}
			HostSyncsSkipped++;
			return false;
		}
	}

	[HarmonyPatch]
	private static class SyncTimerPatch
	{
		private static bool Prepare()
		{
			if (Applies)
			{
				return SyncReady();
			}
			return false;
		}

		private static MethodBase TargetMethod()
		{
			return TogetherMethod("Together.ClientMain", "Update");
		}

		private static void Prefix(object __instance)
		{
			_clientMain = __instance;
		}
	}

	[HarmonyPatch]
	private static class SyncSentPatch
	{
		private static bool Prepare()
		{
			if (Applies)
			{
				return SyncReady();
			}
			return false;
		}

		private static MethodBase TargetMethod()
		{
			return TogetherMethod("Together.ClientMain", "Client_SendCharacterSyncPacket");
		}

		private static void Postfix()
		{
			if (SyncRateOn && _clientMain != null)
			{
				_lastSync(_clientMain) = Time.realtimeSinceStartupAsDouble;
			}
		}
	}

	[HarmonyPatch]
	private static class LiquidGuardPatch
	{
		private static bool Prepare()
		{
			if (Applies)
			{
				return GameFields("its LiquidAffect guard", () =>
				{
					if (_liquidBody == null)
					{
						_liquidBody = AccessTools.FieldRefAccess<LiquidAffect, Rigidbody2D>("rb");
					}
					if (_liquidLimb == null)
					{
						_liquidLimb = AccessTools.FieldRefAccess<LiquidAffect, Limb>("limb");
					}
				});
			}
			return false;
		}

		private static MethodBase TargetMethod()
		{
			return TogetherMethod("Together.LiquidAffect_FixedUpdate_NullGuard_MultiplayerPatch", "Prefix");
		}

		private static bool Prefix(LiquidAffect __0, ref bool __result, bool __runOriginal)
		{
			if (!__runOriginal)
			{
				return false;
			}
			if (!On)
			{
				return true;
			}
			__result = _liquidBody(__0) != null && WorldGeneration.world != null && FluidManager.main != null && LimbReady(_liquidLimb(__0));
			return false;
		}

		private static bool LimbReady(Limb limb)
		{
			if (!(limb == null))
			{
				if (limb.body != null)
				{
					return limb.body.talker != null;
				}
				return false;
			}
			return true;
		}
	}

	[HarmonyPatch]
	private static class DecayPatch
	{
		private static bool Prepare()
		{
			return Applies;
		}

		private static MethodBase TargetMethod()
		{
			return TogetherMethod("Together.Item_HandleDecay_MultiplayerPatch", "Prefix");
		}

		private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
		{
			List<CodeInstruction> list = instructions.ToList();
			try
			{
				MethodInfo method = AccessTools.PropertyGetter(typeof(Item), "Stats");
				MethodInfo operand = AccessTools.Method(typeof(TogetherFixes), "StatsInDecay");
				int num = 0;
				List<CodeInstruction> list2 = list.Select((CodeInstruction c) => new CodeInstruction(c)).ToList();
				foreach (CodeInstruction item in list2)
				{
					if (item.Calls(method))
					{
						item.opcode = OpCodes.Call;
						item.operand = operand;
						num++;
					}
				}
				if (num == 0)
				{
					Plugin.Log.LogWarning("Faster Casualties: Together: its item decay looks different, so it's left as it is.");
				}
				return list2;
			}
			catch (Exception ex)
			{
				Plugin.Log.LogWarning("Faster Casualties: Together: its item decay couldn't be changed, so it's left as it is: " + ex.Message);
				return list;
			}
		}
	}

	[HarmonyPatch(typeof(WorldGeneration), "UpdateChunkVisibility")]
	private static class ShownPatch
	{
		private static bool Prepare()
		{
			if (AllParts)
			{
				return CameraFound();
			}
			return false;
		}

		private static void Postfix(WorldGeneration __instance)
		{
			if (__instance.generatingWorld || _worldCamera(__instance) == null)
			{
				_shownWorld = null;
				return;
			}
			WindowOf(__instance, out _shownX, out _shownY);
			_shownWorld = __instance;
			_shownChunks = __instance.renderChunks;
		}
	}

	[HarmonyPatch(typeof(WorldGeneration), "DisableAllChunks")]
	private static class HiddenPatch
	{
		private static bool Prepare()
		{
			return AllParts;
		}

		private static void Postfix()
		{
			_shownWorld = null;
		}
	}

	[HarmonyPatch]
	private static class EnsureRenderersPatch
	{
		private static bool Prepare()
		{
			if (AllParts)
			{
				return CameraFound();
			}
			return false;
		}

		private static MethodBase TargetMethod()
		{
			return TogetherMethod("Together.ChunkSleep", "EnsureRenderers");
		}

		private static bool Prefix()
		{
			if (!On)
			{
				return true;
			}
			WorldGeneration world = WorldGeneration.world;
			if (world == null || world.generatingWorld || !world.worldExists || _worldCamera(world) == null)
			{
				return true;
			}
			if ((object)world != _shownWorld || world.renderChunks != _shownChunks)
			{
				return true;
			}
			WindowOf(world, out var x, out var y);
			if (x == _shownX)
			{
				return y != _shownY;
			}
			return true;
		}
	}

	[HarmonyPatch]
	private static class CutscenePatch
	{
		private static bool Prepare()
		{
			return Applies;
		}

		private static MethodBase TargetMethod()
		{
			return TogetherMethod("Together.SharedMain", "Update");
		}

		private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
		{
			List<CodeInstruction> list = instructions.ToList();
			try
			{
				return Swap(list.Select((CodeInstruction c) => new CodeInstruction(c)).ToList());
			}
			catch (Exception ex)
			{
				Plugin.Log.LogWarning("Faster Casualties: Together: its cutscene check couldn't be changed, so it's left as it is: " + ex.Message);
				return list;
			}
		}

		private static MethodInfo Plain(Type type, string name, params Type[] parameters)
		{
			return type.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public).FirstOrDefault((MethodInfo m) => m.Name == name && !m.IsGenericMethodDefinition && (from p in m.GetParameters()
				select p.ParameterType).SequenceEqual(parameters));
		}

		private static List<CodeInstruction> Swap(List<CodeInstruction> codes)
		{
			MethodInfo methodInfo = Plain(typeof(Traverse), "Create", typeof(object));
			MethodInfo methodInfo2 = Plain(typeof(Traverse), "Field", typeof(string));
			MethodInfo methodInfo3 = AccessTools.Method(typeof(TogetherFixes), "CutsceneOf");
			if (methodInfo == null || methodInfo2 == null || methodInfo3 == null)
			{
				throw new MissingMethodException("Traverse.Create(object) / Field(string)");
			}
			int num = 0;
			for (int i = 0; i + 3 < codes.Count; i++)
			{
				if (codes[i].Calls(methodInfo) && !(codes[i + 1].opcode != OpCodes.Ldstr) && !(codes[i + 1].operand as string != "cutsceneActive") && codes[i + 2].Calls(methodInfo2) && codes[i + 3].operand is MethodInfo methodInfo4 && !(methodInfo4.Name != "GetValue") && methodInfo4.IsGenericMethod && !(methodInfo4.GetGenericArguments()[0] != typeof(bool)))
				{
					codes[i].opcode = OpCodes.Call;
					codes[i].operand = methodInfo3;
					for (int j = 1; j <= 3; j++)
					{
						codes[i + j].opcode = OpCodes.Nop;
						codes[i + j].operand = null;
					}
					num++;
				}
			}
			if (num == 0)
			{
				Plugin.Log.LogWarning("Faster Casualties: Together: its cutscene check looks different, so it's left as it is.");
			}
			return codes;
		}
	}

	[HarmonyPatch]
	private static class NamePatch
	{
		private static bool Prepare()
		{
			return Applies;
		}

		private static MethodBase TargetMethod()
		{
			return TogetherMethod("Together.Multiplayer", "SanitizeTextInput", new Type[1] { typeof(string) });
		}

		private static bool Prefix(string s, ref string __result, bool __runOriginal)
		{
			if (!__runOriginal)
			{
				return false;
			}
			if (!On || s == null || (object)s != _cleanName)
			{
				return true;
			}
			__result = s;
			return false;
		}

		private static void Postfix(string __result, bool __runOriginal)
		{
			if (__runOriginal)
			{
				_cleanName = __result;
			}
		}
	}

	internal static ConfigEntry<bool> Enabled;

	private static readonly string[] CheckedVersions = new string[2] { "5.5.0", "5.5.4" };

	private const string OptimizerId = "com.local.krokv5.optimization";

	private static string _version;

	private static bool? _applies;

	private static readonly List<Copy> Copies = new List<Copy>();

	private static bool _copiesFound;

	private static bool _copiesOut;

	private static FieldInfo _verbose;

	private static readonly List<Timer> Timers = new List<Timer>();

	private static bool _timersFound;

	private static bool _timersOut;

	private static Type _entryType;

	private static AccessTools.FieldRef<object, GameObject> _entryGo;

	private static AccessTools.FieldRef<object, bool> _entryAsleep;

	private static Func<long, bool> _chunkIsHot;

	private static Func<long, bool> _chunkShown;

	private static Func<bool> _netRunning;

	private static Func<bool> _netServer;

	private static Func<object> _itemSlot;

	private static Func<bool[,]> _simTable;

	private static IList _simKeeps;

	private static MethodBase[] _lookups;

	private static bool? _sleepReady;

	internal static long ChunkChecksAnswered;

	internal static long WakesSkipped;

	private static readonly Dictionary<long, ChunkSpot> Spots = new Dictionary<long, ChunkSpot>();

	private static WorldGeneration _spotsWorld;

	private static int _spotsSize;

	private static uint _spotsHalfWidth;

	private static uint _spotsHalfHeight;

	private static uint _spotsWidth;

	private static uint _spotsHeight;

	private static bool _plainLookups;

	private static MethodInfo _tryLocalNetBody;

	private static MethodInfo _tryPlayerFromId;

	private static MethodInfo _netBodyBody;

	private static MethodInfo _playerIsLocal;

	private static Func<bool> _worldGenerated;

	private static object _hostId;

	private static bool? _hostSyncReady;

	internal static long HostSyncsSkipped;

	private static AccessTools.FieldRef<object, double> _lastSync;

	private static object _clientMain;

	private static bool? _syncReady;

	private static AccessTools.FieldRef<LiquidAffect, Rigidbody2D> _liquidBody;

	private static AccessTools.FieldRef<LiquidAffect, Limb> _liquidLimb;

	private static AccessTools.FieldRef<WorldGeneration, Camera> _worldCamera;

	private static WorldGeneration _shownWorld;

	private static object _shownChunks;

	private static int _shownX;

	private static int _shownY;

	private static string _cleanName;

	internal static bool Applies
	{
		get
		{
			if (_applies.HasValue)
			{
				return _applies.Value;
			}
			bool flag = false;
			try
			{
				if (TogetherMod.Active)
				{
					Type type = AccessTools.TypeByName("Together.BuildInfo");
					_version = ((type != null) ? (AccessTools.Field(type, "MOD_VERSION")?.GetValue(null) as string) : null);
					flag = _version != null && Enumerable.Contains(CheckedVersions, _version);
					if (!flag)
					{
						Plugin.Log.LogInfo("Faster Casualties: Together: it's version " + (_version ?? "?") + ", not one this was checked against (" + string.Join(", ", CheckedVersions) + "), so it's left as it is.");
					}
					else if (_version != CheckedVersions[0])
					{
						Plugin.Log.LogInfo("Faster Casualties: Together: version " + _version + ": the parts that still match its code are on.");
					}
				}
			}
			catch
			{
				flag = false;
			}
			_applies = flag;
			return flag;
		}
	}

	private static bool AllParts
	{
		get
		{
			if (Applies)
			{
				return _version == CheckedVersions[0];
			}
			return false;
		}
	}

	internal static bool On
	{
		get
		{
			if (Applies && Enabled.Value)
			{
				return !PerformanceFixes.Suspended;
			}
			return false;
		}
	}

	internal static int CopiesOut
	{
		get
		{
			if (!_copiesOut)
			{
				return 0;
			}
			return Copies.Count;
		}
	}

	internal static int TimersOut
	{
		get
		{
			if (!_timersOut)
			{
				return 0;
			}
			return Timers.Count;
		}
	}

	internal static bool SyncRateOn
	{
		get
		{
			if (Applies && Tradeoffs.CoopMovementRate != null && Tradeoffs.CoopMovementRate.Value)
			{
				return !PerformanceFixes.Suspended;
			}
			return false;
		}
	}

	public override void Bind(ConfigFile config)
	{
		Enabled = config.Bind("Performance", "TogetherFixes", defaultValue: true, "Casualties: Together does some of its work twice; this mod does it only once and more efficiently, though the impact is minimal. Only for Together 5.5.0 and 5.5.4.");
		VideoSettings.Toggle(Enabled, "Faster Casualties: Together", Enabled.Description.Description);
		VideoSettings.EnableWhen(Enabled, () => Applies);
	}

	private static MethodBase TogetherMethod(string type, string name, Type[] parameters = null)
	{
		Type type2 = AccessTools.TypeByName(type);
		if (!(type2 != null))
		{
			return null;
		}
		return AccessTools.DeclaredMethod(type2, name, parameters);
	}

	protected override void Update()
	{
		if (Applies)
		{
			if (!_copiesFound)
			{
				FindCopies();
			}
			bool flag = On && Copies.Count > 0;
			if (flag != _copiesOut)
			{
				SetCopiesOut(flag);
			}
			if (!_timersFound)
			{
				FindTimers();
			}
			bool flag2 = On && Timers.Count > 0 && !Verbose();
			if (flag2 != _timersOut)
			{
				SetTimersOut(flag2);
			}
		}
	}

	private static void FindCopies()
	{
		_copiesFound = true;
		try
		{
			Type tick = AccessTools.TypeByName("Together.ItemTick");
			if (tick == null)
			{
				return;
			}
			MethodBase[] array = new MethodBase[2]
			{
				AccessTools.DeclaredMethod(typeof(Item), "Update"),
				AccessTools.DeclaredMethod(typeof(WorldGeneration), "GetClosestChunkRenderer")
			};
			foreach (MethodBase original in array)
			{
				Patches patches = ((original != null) ? Harmony.GetPatchInfo(original) : null);
				List<Copy> found;
				bool onlyCopies;
				if (patches != null)
				{
					found = new List<Copy>();
					onlyCopies = true;
					Look(patches.Prefixes, HarmonyPatchType.Prefix);
					Look(patches.Postfixes, HarmonyPatchType.Postfix);
					Look(patches.Transpilers, HarmonyPatchType.Transpiler);
					Look(patches.Finalizers, HarmonyPatchType.Finalizer);
					if (onlyCopies)
					{
						Copies.AddRange(found);
					}
				}
				void Look(IList<Patch> list, HarmonyPatchType type)
				{
					foreach (Patch p in list)
					{
						if (!(p.owner != "com.local.krokv5.optimization"))
						{
							if (!(p.PatchMethod.DeclaringType == tick) || !list.Any((Patch q) => q.owner == "CasualtiesMP" && q.PatchMethod == p.PatchMethod))
							{
								onlyCopies = false;
							}
							else
							{
								found.Add(new Copy
								{
									Original = original,
									Type = type,
									Method = p.PatchMethod,
									Priority = p.priority,
									Before = p.before,
									After = p.after
								});
							}
						}
					}
				}
			}
		}
		catch (Exception ex)
		{
			Copies.Clear();
			Plugin.Log.LogWarning("Faster Casualties: Together: its item tick looks different, so it's left as it is: " + ex.Message);
		}
	}

	private static void SetCopiesOut(bool @out)
	{
		_copiesOut = @out;
		try
		{
			Harmony harmony = new Harmony("com.local.krokv5.optimization");
			foreach (MethodBase original in Copies.Select((Copy c) => c.Original).Distinct().ToList())
			{
				if (@out)
				{
					harmony.Unpatch(original, HarmonyPatchType.All, "com.local.krokv5.optimization");
					continue;
				}
				foreach (Copy item in Copies.Where((Copy c) => c.Original == original))
				{
					HarmonyMethod harmonyMethod = new HarmonyMethod(item.Method, item.Priority, item.Before, item.After);
					harmony.Patch(original, (item.Type == HarmonyPatchType.Prefix) ? harmonyMethod : null, (item.Type == HarmonyPatchType.Postfix) ? harmonyMethod : null, (item.Type == HarmonyPatchType.Transpiler) ? harmonyMethod : null, (item.Type == HarmonyPatchType.Finalizer) ? harmonyMethod : null, null);
				}
			}
		}
		catch (Exception arg)
		{
			Copies.Clear();
			Plugin.Log.LogError($"Faster Casualties: Together: couldn't change its item tick, so it's left as it is now: {arg}");
		}
	}

	private static bool Verbose()
	{
		try
		{
			if (_verbose == null)
			{
				_verbose = AccessTools.Field(AccessTools.TypeByName("Together.DebugMenuSettings"), "is_verbose");
			}
			return _verbose == null || (bool)_verbose.GetValue(null);
		}
		catch
		{
			return true;
		}
	}

	private static void FindTimers()
	{
		_timersFound = true;
		if (!AllParts)
		{
			return;
		}
		try
		{
			Type type = AccessTools.TypeByName("Together.FrameBuckets");
			if (type == null)
			{
				return;
			}
			foreach (MethodBase item in Harmony.GetAllPatchedMethods().ToList())
			{
				Patches patchInfo = Harmony.GetPatchInfo(item);
				if (patchInfo == null)
				{
					continue;
				}
				foreach (Patch prefix in patchInfo.Prefixes)
				{
					if (prefix.owner == "CasualtiesMP" && prefix.PatchMethod.DeclaringType?.DeclaringType == type)
					{
						Timers.Add(new Timer
						{
							Original = item,
							Method = prefix.PatchMethod,
							IsPrefix = true,
							Priority = prefix.priority
						});
					}
				}
				foreach (Patch postfix in patchInfo.Postfixes)
				{
					if (postfix.owner == "CasualtiesMP" && postfix.PatchMethod.DeclaringType?.DeclaringType == type)
					{
						Timers.Add(new Timer
						{
							Original = item,
							Method = postfix.PatchMethod,
							IsPrefix = false,
							Priority = postfix.priority
						});
					}
				}
			}
		}
		catch (Exception ex)
		{
			Timers.Clear();
			Plugin.Log.LogWarning("Faster Casualties: Together: its timing looks different, so it's left as it is: " + ex.Message);
		}
	}

	private static void SetTimersOut(bool @out)
	{
		_timersOut = @out;
		try
		{
			Harmony harmony = new Harmony("CasualtiesMP");
			foreach (Timer timer in Timers)
			{
				if (@out)
				{
					harmony.Unpatch(timer.Original, timer.Method);
					continue;
				}
				HarmonyMethod harmonyMethod = new HarmonyMethod(timer.Method, timer.Priority);
				harmony.Patch(timer.Original, timer.IsPrefix ? harmonyMethod : null, timer.IsPrefix ? null : harmonyMethod);
			}
		}
		catch (Exception arg)
		{
			Timers.Clear();
			Plugin.Log.LogError($"Faster Casualties: Together: couldn't change its timing, so it's left as it is now: {arg}");
		}
	}

	private static Func<T> StaticGetter<T>(FieldInfo field)
	{
		DynamicMethod dynamicMethod = new DynamicMethod("ComfortsUnknown_Read_" + field.Name, typeof(T), Type.EmptyTypes, typeof(TogetherFixes).Module, skipVisibility: true);
		ILGenerator iLGenerator = dynamicMethod.GetILGenerator();
		iLGenerator.Emit(OpCodes.Ldsfld, field);
		iLGenerator.Emit(OpCodes.Ret);
		return (Func<T>)dynamicMethod.CreateDelegate(typeof(Func<T>));
	}

	private static void FindNet()
	{
		if (_netServer == null)
		{
			Type type = AccessTools.TypeByName("Together.Net");
			_netRunning = AccessTools.MethodDelegate<Func<bool>>(AccessTools.PropertyGetter(type, "IsRunning"));
			_netServer = AccessTools.MethodDelegate<Func<bool>>(AccessTools.PropertyGetter(type, "IsServer"));
		}
	}

	private static bool SleepReady()
	{
		if (_sleepReady.HasValue)
		{
			return _sleepReady.Value;
		}
		bool flag = false;
		try
		{
			Type type = AccessTools.TypeByName("Together.ChunkSleep");
			Type type2 = AccessTools.TypeByName("Together.SharedMain");
			FieldInfo fieldInfo = AccessTools.Field(AccessTools.TypeByName("Together.ItemTick"), "_slot");
			FieldInfo fieldInfo2 = ((type2 != null) ? AccessTools.Field(type2, "CHUNKS_VISIBLE_TO_PLAYERS") : null);
			FieldInfo fieldInfo3 = AccessTools.Field(AccessTools.TypeByName("Together.SimKeep"), "Live");
			_entryType = ((type != null) ? AccessTools.Inner(type, "Entry") : null);
			if (_entryType != null && fieldInfo != null && fieldInfo.IsStatic && fieldInfo2 != null && fieldInfo2.IsStatic && fieldInfo2.FieldType == typeof(bool[,]) && fieldInfo3 != null && fieldInfo3.IsStatic && fieldInfo3.IsInitOnly)
			{
				FindNet();
				_entryGo = AccessTools.FieldRefAccess<GameObject>(_entryType, "Go");
				_entryAsleep = AccessTools.FieldRefAccess<bool>(_entryType, "Asleep");
				_chunkIsHot = AccessTools.MethodDelegate<Func<long, bool>>(AccessTools.DeclaredMethod(type, "ChunkIsHot", new Type[1] { typeof(long) }));
				_chunkShown = AccessTools.MethodDelegate<Func<long, bool>>(AccessTools.DeclaredMethod(type, "ChunkShown", new Type[1] { typeof(long) }));
				_itemSlot = StaticGetter<object>(fieldInfo);
				_simTable = StaticGetter<bool[,]>(fieldInfo2);
				_simKeeps = fieldInfo3.GetValue(null) as IList;
				_lookups = new MethodBase[5]
				{
					AccessTools.DeclaredMethod(typeof(WorldGeneration), "WorldToBlockPos", new Type[1] { typeof(Vector2) }),
					AccessTools.DeclaredMethod(typeof(WorldGeneration), "BlockToChunkPos", new Type[1] { typeof(Vector2Int) }),
					AccessTools.DeclaredMethod(typeof(WorldGeneration), "GetClosestChunkRenderer", new Type[1] { typeof(Vector2Int) }),
					AccessTools.DeclaredMethod(type2, "PositionIsInSimulatedChunk", new Type[1] { typeof(Vector2) }),
					AccessTools.DeclaredMethod(type2, "PositionIsInSimulatedChunk_BlockPos", new Type[1] { typeof(Vector2Int) })
				};
				flag = _simKeeps != null && _lookups.All((MethodBase m) => m != null);
			}
		}
		catch (Exception ex)
		{
			Plugin.Log.LogWarning("Faster Casualties: Together: its chunk sleep looks different, so it's left as it is: " + ex.Message);
		}
		_sleepReady = flag;
		return flag;
	}

	private static bool SpotsHold(WorldGeneration world)
	{
		int cHUNKSIZE = WorldGeneration.CHUNKSIZE;
		uint halfWidth = world.halfWidth;
		uint halfHeight = world.halfHeight;
		uint chunkWidth = world.chunkWidth;
		uint chunkHeight = world.chunkHeight;
		if ((object)world != _spotsWorld || cHUNKSIZE != _spotsSize || halfWidth != _spotsHalfWidth || halfHeight != _spotsHalfHeight || chunkWidth != _spotsWidth || chunkHeight != _spotsHeight)
		{
			Spots.Clear();
			_spotsWorld = world;
			_spotsSize = cHUNKSIZE;
			_spotsHalfWidth = halfWidth;
			_spotsHalfHeight = halfHeight;
			_spotsWidth = chunkWidth;
			_spotsHeight = chunkHeight;
			_plainLookups = _lookups.All(PlainLookup);
		}
		return _plainLookups;
	}

	private static bool PlainLookup(MethodBase method)
	{
		Patches patchInfo = Harmony.GetPatchInfo(method);
		return patchInfo?.Prefixes.Concat(patchInfo.Postfixes).Concat(patchInfo.Transpilers).Concat(patchInfo.Finalizers)
			.All((Patch p) => p.PatchMethod.DeclaringType?.FullName == "Together.ItemTick") ?? true;
	}

	private static ChunkSpot SpotOf(WorldGeneration world, long key)
	{
		if (Spots.TryGetValue(key, out var value))
		{
			return value;
		}
		int cHUNKSIZE = WorldGeneration.CHUNKSIZE;
		int num = (int)(key >> 32);
		int num2 = (int)key;
		Vector2 pos = new Vector2((float)(num * cHUNKSIZE + cHUNKSIZE / 2) - (float)world.halfWidth, (float)(num2 * cHUNKSIZE + cHUNKSIZE / 2) - (float)world.halfHeight);
		Vector2Int pos2 = world.WorldToBlockPos(pos);
		value.RendererX = (int)Math.Clamp(pos2.x / cHUNKSIZE, 0L, world.chunkWidth - 1);
		value.RendererY = (int)Math.Clamp(pos2.y / cHUNKSIZE, 0L, world.chunkHeight - 1);
		Vector2Int vector2Int = world.BlockToChunkPos(pos2);
		value.TableX = vector2Int.x;
		value.TableY = vector2Int.y;
		Spots[key] = value;
		return value;
	}

	internal static bool ChunkHot(long key)
	{
		WorldGeneration world = WorldGeneration.world;
		if (!On || !SleepReady() || world == null || WorldGeneration.CHUNKSIZE < 1 || _simKeeps.Count > 0 || !_netRunning() || !_netServer() || !SpotsHold(world))
		{
			return _chunkIsHot(key);
		}
		bool[,] array = _simTable();
		if (array == null)
		{
			return _chunkIsHot(key);
		}
		ChunkSpot chunkSpot = SpotOf(world, key);
		ChunkChecksAnswered++;
		return array[Mathf.Clamp(chunkSpot.TableX, 0, array.GetLength(0) - 1), Mathf.Clamp(chunkSpot.TableY, 0, array.GetLength(1) - 1)];
	}

	internal static bool ChunkDrawn(long key)
	{
		WorldGeneration world = WorldGeneration.world;
		if (!On || !SleepReady() || world == null || WorldGeneration.CHUNKSIZE < 1 || world.renderChunks == null || _itemSlot() != null || !SpotsHold(world))
		{
			return _chunkShown(key);
		}
		if (!world.worldExists)
		{
			return false;
		}
		ChunkSpot chunkSpot = SpotOf(world, key);
		TilemapRenderer tilemapRenderer = world.renderChunks[chunkSpot.RendererX, chunkSpot.RendererY];
		ChunkChecksAnswered++;
		if (tilemapRenderer != null)
		{
			return tilemapRenderer.enabled;
		}
		return false;
	}

	private static bool HostSyncReady()
	{
		if (_hostSyncReady.HasValue)
		{
			return _hostSyncReady.Value;
		}
		bool flag = false;
		try
		{
			Type type = AccessTools.TypeByName("Together.ScavPlayer");
			Type type2 = AccessTools.TypeByName("Together.Net");
			MethodInfo methodInfo = AccessTools.DeclaredMethod(AccessTools.TypeByName("Together.ServerMain"), "ServerReceiver__ClientCharacterSyncUpdate");
			MethodInfo methodInfo2 = AccessTools.DeclaredMethod(type2, "InvokeServerMessage");
			FindNet();
			_tryLocalNetBody = AccessTools.DeclaredMethod(type, "TryGetLocalNetBody");
			_tryPlayerFromId = AccessTools.DeclaredMethod(type, "TryGetPlayerAndNetBodyFromClientId");
			_netBodyBody = AccessTools.PropertyGetter(AccessTools.TypeByName("Together.NetBody"), "body");
			_playerIsLocal = AccessTools.PropertyGetter(type, "IsLocal");
			_worldGenerated = AccessTools.MethodDelegate<Func<bool>>(AccessTools.DeclaredMethod(AccessTools.TypeByName("CasualtiesTogetherUtils.Util"), "IsWorldGenerated"));
			_hostId = Activator.CreateInstance(AccessTools.TypeByName("Together.knetid"), (ushort)0);
			List<MethodBase> list = (from m in AccessTools.GetDeclaredMethods(type2)
				where m.Name == "Client_Send"
				select m).Cast<MethodBase>().Concat(new MethodBase[2] { methodInfo2, methodInfo }).ToList();
			flag = _tryLocalNetBody != null && _tryPlayerFromId != null && _netBodyBody != null && _playerIsLocal != null && methodInfo != null && methodInfo2 != null && list.Count >= 4 && list.All((MethodBase m) => Harmony.GetPatchInfo(m) == null);
		}
		catch (Exception ex)
		{
			Plugin.Log.LogWarning("Faster Casualties: Together: its movement packets look different, so they're left as they are: " + ex.Message);
		}
		_hostSyncReady = flag;
		return flag;
	}

	private static bool SyncReady()
	{
		if (_syncReady.HasValue)
		{
			return _syncReady.Value;
		}
		try
		{
			_lastSync = AccessTools.FieldRefAccess<double>(AccessTools.TypeByName("Together.ClientMain"), "_last_sync_time");
		}
		catch (Exception ex)
		{
			Plugin.Log.LogWarning("Co-op movement trade-off: Together's movement timer looks different, so it's left as it is: " + ex.Message);
			_lastSync = null;
		}
		_syncReady = _lastSync != null;
		return _syncReady.Value;
	}

	private static bool GameFields(string part, Action lookUp)
	{
		try
		{
			lookUp();
			return true;
		}
		catch (Exception ex)
		{
			Plugin.Log.LogWarning("Faster Casualties: Together: the game looks different (game updated?), so " + part + " is left as it is: " + ex.Message);
			return false;
		}
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	internal static ItemInfo StatsInDecay(Item item)
	{
		if (!On)
		{
			return item.Stats;
		}
		return PerformanceFixes.StatsFor(item);
	}

	private static bool CameraFound()
	{
		return GameFields("the chunk view", () =>
		{
			if (_worldCamera == null)
			{
				_worldCamera = AccessTools.FieldRefAccess<WorldGeneration, Camera>("mainCam");
			}
		});
	}

	private static void WindowOf(WorldGeneration world, out int x, out int y)
	{
		Vector3 position = _worldCamera(world).transform.position;
		x = (int)position.x / WorldGeneration.CHUNKSIZE - 3 + (int)((float)world.chunkWidth * 0.5f);
		y = (int)position.y / WorldGeneration.CHUNKSIZE - 3 + (int)((float)world.chunkHeight * 0.5f);
	}

	internal static bool CutsceneOf(object world)
	{
		if (!On || !(world is WorldGeneration worldGeneration))
		{
			return Traverse.Create(world).Field("cutsceneActive").GetValue<bool>();
		}
		return worldGeneration.cutsceneActive;
	}
}
