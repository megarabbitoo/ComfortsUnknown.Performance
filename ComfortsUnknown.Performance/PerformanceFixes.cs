using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using BepInEx.Configuration;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.LowLevel;
using UnityEngine.PlayerLoop;
using UnityEngine.Rendering.Universal;
using UnityEngine.Tilemaps;
using UnityEngine.UI;

namespace ComfortsUnknown.Performance;

internal sealed class PerformanceFixes : Feature
{
	[HarmonyPatch(typeof(WorldGeneration), "UpdateChunk")]
	private static class ChunkRefreshPatch
	{
		[HarmonyPriority(0)]
		private static bool Prefix(WorldGeneration __instance, Vector2Int chunk, bool __runOriginal)
		{
			if (!__runOriginal)
			{
				ForgetChunk(chunk);
				return false;
			}
			bool flag = _burstDepth > 0 && On(FasterLayerLoading);
			if ((!flag && !On(FasterBlockChanges)) || !WorldFields())
			{
				return true;
			}
			Tilemap[,] array = _worldChunks(__instance);
			ushort[,] array2 = _worldBlocks(__instance);
			TileBase[] tiles = __instance.tiles;
			if (array == null || array2 == null || tiles == null)
			{
				return true;
			}
			if ((uint)chunk.x >= (uint)array.GetLength(0) || (uint)chunk.y >= (uint)array.GetLength(1))
			{
				return true;
			}
			int num = RefreshChunkTiles(__instance, chunk, array, array2, tiles);
			if (num < 0)
			{
				ForgetChunk(chunk);
				return true;
			}
			if (flag)
			{
				BurstRefreshes++;
				BurstTilesSet += num;
			}
			else
			{
				ChunkRefreshes++;
				TilesSet += num;
			}
			__instance.ChunkUpdated[chunk.x, chunk.y].Invoke();
			return false;
		}

		private static void Postfix(Vector2Int chunk, bool __runOriginal)
		{
			if (__runOriginal)
			{
				ForgetChunk(chunk);
			}
		}
	}

	[HarmonyPatch]
	private static class SingleTilePatch
	{
		private static MethodBase Target()
		{
			return AccessTools.Method(typeof(WorldGeneration), "UpdateTile");
		}

		private static bool Prepare()
		{
			return Target() != null;
		}

		private static MethodBase TargetMethod()
		{
			return Target();
		}

		private static void Prefix(Vector2Int pos)
		{
			ForgetChunk(new Vector2Int(pos.x / WorldGeneration.CHUNKSIZE, pos.y / WorldGeneration.CHUNKSIZE));
		}
	}

	private sealed class Emitter
	{
		internal BleedParticle Script;

		internal ParticleSystem System;

		internal bool Off;
	}

	[HarmonyPatch(typeof(BleedParticle), "Start")]
	private static class BleedStartPatch
	{
		private static void Postfix(BleedParticle __instance)
		{
			if (!_emittersBroken)
			{
				ParticleSystem particleSystem = _bleedSystem(__instance);
				if (!(particleSystem == null) && _bleedBuffer(__instance) != null)
				{
					Emitters.Add(new Emitter
					{
						Script = __instance,
						System = particleSystem
					});
				}
			}
		}
	}

	[HarmonyPatch(typeof(BleedParticle), "Update")]
	private static class BleedParticlePatch
	{
		[HarmonyPriority(0)]
		private static bool Prefix(BleedParticle __instance, bool __runOriginal)
		{
			if (!__runOriginal)
			{
				return false;
			}
			if (!On(IdleBlood) || _bleedSystem == null)
			{
				return true;
			}
			ParticleSystem particleSystem = _bleedSystem(__instance);
			if (particleSystem == null || _bleedBuffer(__instance) == null || particleSystem.particleCount != 0)
			{
				return true;
			}
			BloodChecksSkipped++;
			return false;
		}
	}

	[StructLayout(LayoutKind.Sequential, Size = 1)]
	private struct BloodChecksStep
	{
	}

	private sealed class ChunkNote
	{
		internal Tilemap Map;

		internal ulong[] Blocks;
	}

	private struct TileKind
	{
		internal TileBase Tile;

		internal Color Color;

		internal Matrix4x4 Own;
	}

	private sealed class TrackedBody
	{
		public Rigidbody2D Body;

		public Transform T;

		public GameObject Go;

		public Item Item;

		public BuildingEntity Building;

		public float Reach = -1f;

		public int Next = -1;

		public int Index;

		public bool Parked;

		public Vector2 PlacedAt;

		public bool PlacedIn;
	}

	[HarmonyPatch]
	private static class ItemReleasePatch
	{
		private static IEnumerable<MethodBase> TargetMethods()
		{
			return from m in ItemReleases()
				where m != null
				select m;
		}

		private static void Postfix(object[] __args)
		{
			if (__args.Length != 0 && __args[0] is Item item && item != null)
			{
				Unpark(item.rb);
			}
		}
	}

	[HarmonyPatch]
	private static class UnloadAllPatch
	{
		private static bool Prepare()
		{
			return GravityFind(typeof(Container), "UnloadAllItems") != null;
		}

		private static MethodBase TargetMethod()
		{
			return GravityFind(typeof(Container), "UnloadAllItems");
		}

		private static void Prefix(Container __instance, out List<Rigidbody2D> __state)
		{
			__state = null;
			if (GravityParked == 0 || __instance == null)
			{
				return;
			}
			foreach (Transform item in __instance.transform)
			{
				if (item.TryGetComponent<Item>(out var component) && !(component.rb == null))
				{
					if (__state == null)
					{
						__state = new List<Rigidbody2D>();
					}
					__state.Add(component.rb);
				}
			}
		}

		private static void Postfix(List<Rigidbody2D> __state)
		{
			if (__state == null)
			{
				return;
			}
			foreach (Rigidbody2D item in __state)
			{
				Unpark(item);
			}
		}
	}

	[HarmonyPatch]
	private static class BodyReleasePatch
	{
		private static IEnumerable<MethodBase> TargetMethods()
		{
			return from m in BodyReleases()
				where m != null
				select m;
		}

		private static void Postfix(Component __instance)
		{
			UnparkAll(__instance);
		}
	}

	[HarmonyPatch]
	private static class FanLoosePatch
	{
		private static AccessTools.FieldRef<FanTrap, bool> _loose;

		private static bool Prepare()
		{
			try
			{
				_loose = _loose ?? AccessTools.FieldRefAccess<FanTrap, bool>("dislodged");
				return GravityFind(typeof(FanTrap), "OnWillRenderObject") != null;
			}
			catch
			{
				return false;
			}
		}

		private static MethodBase TargetMethod()
		{
			return GravityFind(typeof(FanTrap), "OnWillRenderObject");
		}

		private static void Prefix(FanTrap __instance, out bool __state)
		{
			__state = _loose(__instance);
		}

		private static void Postfix(FanTrap __instance, bool __state)
		{
			if (!__state && _loose(__instance))
			{
				UnparkAll(__instance);
			}
		}
	}

	[HarmonyPatch]
	private static class BodyMadePatch
	{
		private static IEnumerable<MethodBase> TargetMethods()
		{
			return Targets();
		}

		internal static IEnumerable<MethodBase> Targets()
		{
			MethodInfo[] methods = typeof(UnityEngine.Object).GetMethods(BindingFlags.Static | BindingFlags.Public);
			foreach (MethodInfo methodInfo in methods)
			{
				if (methodInfo.Name == "Instantiate" && !methodInfo.IsGenericMethodDefinition)
				{
					yield return methodInfo;
				}
			}
			yield return AccessTools.Method(typeof(GameObject), "AddComponent", new Type[1] { typeof(Type) });
		}

		private static void Postfix(UnityEngine.Object __result)
		{
			Made(__result);
		}
	}

	private struct ItemName
	{
		internal Item Item;

		internal string Name;

		internal string Wet;

		internal string Text;

		internal string After;

		internal bool Favourite;

		internal float Condition;

		internal int Shown;
	}

	[HarmonyPatch(typeof(Item), "fullName", MethodType.Getter)]
	private static class ItemNamePatch
	{
		[HarmonyPriority(0)]
		private static bool Prefix(Item __instance, ref string __result, bool __runOriginal, out int __state)
		{
			__state = -1;
			if (!__runOriginal)
			{
				return false;
			}
			if (!On(LessGarbage) || PlayerCamera.main == null)
			{
				return true;
			}
			string text = (string.IsNullOrEmpty(__instance.label) ? __instance.Stats.fullName : __instance.label);
			string text2 = (__instance.isWet ? Locale.GetOther("wet") : null);
			string text3 = ((NameAfter != null) ? NameAfter(__instance) : null);
			float condition = __instance.condition;
			int num = -1;
			for (int i = 0; i < ItemNames.Length; i++)
			{
				ref ItemName reference = ref ItemNames[i];
				if ((object)reference.Item != __instance)
				{
					continue;
				}
				if (reference.Text != null && (object)reference.Name == text && (object)reference.Wet == text2 && reference.Favourite == __instance.favourited && string.Equals(reference.After, text3))
				{
					if (reference.Condition != condition && reference.Shown != -1 && ShownCondition(condition) == reference.Shown)
					{
						reference.Condition = condition;
					}
					if (reference.Condition == condition)
					{
						ItemNamesKept++;
						__result = reference.Text;
						return false;
					}
				}
				num = i;
				break;
			}
			if (num < 0)
			{
				num = _nextItemName;
				_nextItemName = (_nextItemName + 1) % ItemNames.Length;
			}
			ItemNames[num] = new ItemName
			{
				Item = __instance,
				Name = text,
				Wet = text2,
				After = text3,
				Favourite = __instance.favourited,
				Condition = condition,
				Shown = ShownCondition(condition)
			};
			__state = num;
			return true;
		}

		[HarmonyPriority(800)]
		private static void Postfix(string __result, int __state)
		{
			if (__state >= 0)
			{
				ItemNames[__state].Text = __result;
				ItemNamesMade++;
			}
		}
	}

	[HarmonyPatch(typeof(PlayerCamera), "HandleBlockHover")]
	private static class BlockHoverPatch
	{
		private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
		{
			MethodInfo info = AccessTools.Method(typeof(WorldGeneration), "GetBlockInfo");
			MethodInfo damage = AccessTools.Method(typeof(WorldGeneration), "GetBlockDamage");
			List<CodeInstruction> list = instructions.ToList();
			int num = Enumerable.Count(list, (CodeInstruction c) => c.Calls(info));
			int num2 = Enumerable.Count(list, (CodeInstruction c) => c.Calls(damage));
			if (num != 1 || num2 != 1)
			{
				Plugin.Log.LogWarning($"Less throwaway data: the block under the mouse is looked up differently (game updated?), so it's left as it is (found {num} and {num2} calls, 1 of each expected).");
				return list;
			}
			foreach (CodeInstruction item in list)
			{
				string text;
				if (item.Calls(info))
				{
					text = "HoverInfo";
				}
				else
				{
					text = (item.Calls(damage) ? "HoverDamage" : null);
				}
				if (text != null)
				{
					item.opcode = OpCodes.Call;
					item.operand = AccessTools.Method(typeof(PerformanceFixes), text);
				}
			}
			return list;
		}
	}

	[HarmonyPatch(typeof(BuildingEntity), "fullNameDisplay", MethodType.Getter)]
	private static class BuildingNamePatch
	{
		[HarmonyPriority(0)]
		private static bool Prefix(BuildingEntity __instance, ref string __result, bool __runOriginal)
		{
			if (!__runOriginal)
			{
				return false;
			}
			if (!On(LessGarbage))
			{
				return true;
			}
			string fullName = __instance.fullName;
			int num = Mathf.RoundToInt(__instance.health);
			if (_buildingText == null || num != _buildingHealth || (object)fullName != _buildingName)
			{
				_buildingText = fullName + " (" + num + ")";
				_buildingName = fullName;
				_buildingHealth = num;
			}
			__result = _buildingText;
			return false;
		}
	}

	private sealed class IdleAnimator
	{
		internal Animator Animator;

		internal SpikeStabberScript Trap;

		internal int KnownSince;

		internal bool Off;
	}

	[HarmonyPatch(typeof(SpikeStabberScript), "Start")]
	private static class TrapAnimatorPatch
	{
		private static void Postfix(SpikeStabberScript __instance)
		{
			if (!Stopped(IdleAnimations) && TrapsWatched && __instance.TryGetComponent<Animator>(out var component))
			{
				IdleAnimator idleAnimator = new IdleAnimator
				{
					Animator = component,
					Trap = __instance,
					KnownSince = Time.frameCount
				};
				IdleAnimators.Add(idleAnimator);
				TrapAnimators[__instance] = idleAnimator;
			}
		}
	}

	[HarmonyPatch(typeof(Climbable), "Start")]
	private static class RopeAnimatorPatch
	{
		private static void Postfix(Climbable __instance)
		{
			if (!Stopped(IdleAnimations) && __instance.TryGetComponent<Animator>(out var component))
			{
				IdleAnimators.Add(new IdleAnimator
				{
					Animator = component,
					KnownSince = Time.frameCount
				});
			}
		}
	}

	[HarmonyPatch(typeof(SpikeStabberScript), "Stab")]
	private static class TrapGoesOffPatch
	{
		[HarmonyPriority(800)]
		private static void Prefix(SpikeStabberScript __instance)
		{
			if (!TrapAnimators.TryGetValue(__instance, out var value))
			{
				return;
			}
			TrapAnimators.Remove(__instance);
			int num = IdleAnimators.IndexOf(value);
			if (num >= 0)
			{
				IdleAnimators.RemoveAt(num);
				if (num < _nextAnimator)
				{
					_nextAnimator--;
				}
			}
			if (value.Off)
			{
				value.Off = false;
				AnimatorsOff--;
				AnimatorsWoken++;
				if (value.Animator != null)
				{
					value.Animator.enabled = true;
				}
			}
		}
	}

	private sealed class Effect
	{
		internal ParticleSystem System;

		internal SpiderHandler Spider;

		internal BuildingEntity Building;

		internal float MaxHealth;

		internal Limb Limb;

		internal bool Paused;

		internal float Clock;

		internal float Duration;

		internal float Speed;

		internal bool Unscaled;
	}

	[HarmonyPatch(typeof(SpiderHandler), "Start")]
	private static class SpiderBloodPatch
	{
		private static void Postfix(SpiderHandler __instance)
		{
			if (!(EmissionOwner == null) && !_effectsBroken)
			{
				Register(EmissionOwner.GetValue(_spiderBlood(__instance)) as ParticleSystem, __instance, null);
			}
		}
	}

	[HarmonyPatch(typeof(Limb), "Awake")]
	private static class LimbBloodPatch
	{
		private static void Postfix(Limb __instance)
		{
			if (!_effectsBroken && !TogetherMod.Active)
			{
				Register(_limbBlood(__instance), null, __instance);
				Register(_limbWaterBlood(__instance), null, __instance);
			}
		}
	}

	[StructLayout(LayoutKind.Sequential, Size = 1)]
	private struct PauseIdleEffectsStep
	{
	}

	private sealed class SlotState
	{
		internal InvButton Slot;

		internal Transform Place;

		internal Item TextItem;

		internal bool Known;

		internal Item Item;

		internal string Id;

		internal SpriteRenderer Look;

		internal Sprite Sprite;

		internal Image Image;

		internal Color Color;

		internal float Condition;

		internal int Swatch;

		internal WaterContainerItem Liquid;

		internal bool ShowsLiquid;

		internal Sprite LiquidSprite;

		internal int Liquids;

		internal string[] LiquidIds;

		internal float[] LiquidAmounts;

		internal float Bar;

		internal Color BarColor;

		internal bool PictureOn;

		internal bool WaterOn;

		internal float WaterLevel;

		internal Color WaterColor;

		internal float Reach;

		internal int Layout;
	}

	private sealed class ByReference<T> : IEqualityComparer<T> where T : class
	{
		public bool Equals(T a, T b)
		{
			return a == b;
		}

		public int GetHashCode(T o)
		{
			return RuntimeHelpers.GetHashCode(o);
		}
	}

	[HarmonyPatch(typeof(InvButton), "UpdateGraphic")]
	private static class SlotPatch
	{
		private static readonly MethodInfo GameText = AccessTools.Method(typeof(PlayerCamera), "ItemHoverDescription");

		private static readonly MethodInfo SetFillAmount = AccessTools.PropertySetter(typeof(Image), "fillAmount");

		[HarmonyPriority(0)]
		private static bool Prefix(InvButton __instance, out SlotState __state, bool __runOriginal)
		{
			__state = null;
			_slot = __instance;
			if (!__runOriginal || !On(FasterSlots) || __instance.slot >= 0 || !SlotFields())
			{
				return true;
			}
			SlotState slotState = StateOf(__instance);
			if (SlotUnchanged(slotState))
			{
				slotState.Image.color = slotState.Color;
				SlotsLeft++;
				return false;
			}
			slotState.Known = false;
			__state = slotState;
			return true;
		}

		[HarmonyPriority(800)]
		private static void Postfix(SlotState __state)
		{
			if (__state != null)
			{
				SlotsSet++;
				RememberSlot(__state);
			}
		}

		private static void Finalizer()
		{
			_slot = null;
		}

		private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
		{
			int texts = 0;
			foreach (CodeInstruction instruction in instructions)
			{
				if (instruction.Calls(GameText))
				{
					instruction.operand = AccessTools.Method(typeof(PerformanceFixes), "SlotText");
					texts++;
				}
				else if (instruction.Calls(SetFillAmount))
				{
					instruction.opcode = OpCodes.Call;
					instruction.operand = AccessTools.Method(typeof(PerformanceFixes), "SetSlotBar");
				}
				yield return instruction;
			}
			if (texts != 1)
			{
				Plugin.Log.LogWarning($"Faster inventory slots: InvButton.UpdateGraphic looks different (game updated?); changed {texts} of 1 places.");
			}
		}
	}

	private sealed class BagList
	{
		internal Transform[] Children = new Transform[16];

		internal Item[] Items = new Item[16];

		internal string[] Ids = new string[16];

		internal ItemInfo[] Infos = new ItemInfo[16];
	}

	[HarmonyPatch(typeof(Container), "GetHoldingWeight")]
	private static class BagWeightPatch
	{
		[HarmonyPriority(0)]
		private static bool Prefix(Container __instance, ref float __result, bool __runOriginal)
		{
			if (!__runOriginal || !On(FasterSlots))
			{
				return true;
			}
			__result = HoldingWeight(__instance);
			return false;
		}
	}

	[HarmonyPatch(typeof(PlayerCamera), "UpdateContainerInfoText")]
	private static class BagTextPatch
	{
		[HarmonyPriority(0)]
		private static bool Prefix(PlayerCamera __instance, bool __runOriginal)
		{
			if (!__runOriginal || !On(FasterSlots))
			{
				return true;
			}
			Container currentContainer = __instance.currentContainer;
			if (currentContainer == null)
			{
				return false;
			}
			float holdingWeight = currentContainer.GetHoldingWeight();
			if ((object)currentContainer != _bagShown || holdingWeight != _bagShownWeight || currentContainer.maxWeight != _bagShownMax || _bagShownText == null)
			{
				_bagShown = currentContainer;
				_bagShownWeight = holdingWeight;
				_bagShownMax = currentContainer.maxWeight;
				_bagShownText = $"{holdingWeight:0.##}/{currentContainer.maxWeight:0.##}u";
			}
			__instance.containerText.text = _bagShownText;
			SetSlotBar(__instance.containerFill, holdingWeight / currentContainer.maxWeight);
			Image containerIcon = __instance.containerIcon;
			containerIcon.sprite = currentContainer.GetComponent<SpriteRenderer>().sprite;
			containerIcon.rectTransform.sizeDelta = PlayerCamera.ImageSizeDelta(containerIcon.sprite.texture, 4f, 36f);
			return false;
		}
	}

	[HarmonyPatch(typeof(PlayerCamera), "RepopulateContainer")]
	private static class SlotCanvasPatch
	{
		private static void Postfix(PlayerCamera __instance)
		{
			_slotLayout++;
			PlaceSlots(__instance);
		}
	}

	[HarmonyPatch(typeof(AltHoverScript), "Update")]
	private static class ItemLabelsPatch
	{
		[HarmonyPriority(0)]
		private static bool Prefix(AltHoverScript __instance, List<ItemLabel> ___activeLabels, bool ___active, bool __runOriginal)
		{
			if (!__runOriginal)
			{
				return false;
			}
			if (On(HiddenUi))
			{
				bool valueOrDefault = _labelsShared == true;
				bool flag;
				if (!_labelsShared.HasValue)
				{
					valueOrDefault = OtherPatchers(AccessTools.Method(typeof(AltHoverScript), "Update")).Any();
					_labelsShared = valueOrDefault;
					flag = valueOrDefault;
				}
				else
				{
					flag = valueOrDefault;
				}
				if (!flag)
				{
					if (___active || ___activeLabels.Count > 0 || (object)_labelsOf != __instance)
					{
						_labelsOf = ((___active || ___activeLabels.Count > 0) ? null : __instance);
						return true;
					}
					KeyCode bind = KeyBinds.GetBind("altview");
					if (!AltHoverScript.toggleActivated)
					{
						return Input.GetKey(bind);
					}
					return Input.GetKeyDown(bind);
				}
			}
			return true;
		}
	}

	private sealed class ChunkRow
	{
		internal TileBase[] Tiles;

		internal ulong[] Blocks;

		internal int[] Changed;

		internal int Count;

		internal int First;
	}

	[HarmonyPatch(typeof(WorldGeneration), "UpdateWorld")]
	private static class WorldRefreshPatch
	{
		[HarmonyPriority(0)]
		private static bool Prefix(WorldGeneration __instance, bool __runOriginal)
		{
			if (!__runOriginal)
			{
				ForgetAllChunks();
				return false;
			}
			if (On(FasterLayerLoading) && WorldFields() && RefreshWorldTiles(__instance))
			{
				return false;
			}
			ForgetAllChunks();
			return true;
		}
	}

	[HarmonyPatch]
	private static class BlockBurstPatch
	{
		private static bool Prepare()
		{
			return BurstMethods().Any();
		}

		private static IEnumerable<MethodBase> TargetMethods()
		{
			return BurstMethods();
		}

		private static void Prefix()
		{
			_burstDepth++;
		}

		private static Exception Finalizer(Exception __exception)
		{
			if (--_burstDepth < 0)
			{
				_burstDepth = 0;
			}
			return __exception;
		}
	}

	[HarmonyPatch(typeof(FluidManager), "StartFill")]
	private static class LiquidFillPatch
	{
		[HarmonyPriority(0)]
		private static bool Prefix(FluidManager __instance, Vector2Int pos, byte fill, int max, bool __runOriginal)
		{
			if (!__runOriginal)
			{
				return false;
			}
			if (!On(FasterLayerLoading) || !FillFields() || !WorldFields())
			{
				return true;
			}
			WorldGeneration world = WorldGeneration.world;
			byte[,] fluid = __instance.fluid;
			if (world == null || fluid == null || _filling)
			{
				return true;
			}
			ushort[,] array = _worldBlocks(world);
			int width = (int)world.width;
			int height = (int)world.height;
			if (array == null || array.GetLength(0) != width || array.GetLength(1) != height || fluid.GetLength(0) != width || fluid.GetLength(1) != height)
			{
				return true;
			}
			int num = width * height;
			if (_fillMarks == null || _fillMarks.Length != num)
			{
				_fillMarks = new byte[num];
			}
			if (_fillNumber == byte.MaxValue)
			{
				Array.Clear(_fillMarks, 0, num);
				_fillNumber = 0;
			}
			_fillNumber++;
			_fillBlocks = array;
			_fillFluid = fluid;
			_fillWidth = width;
			_fillHeight = height;
			_fillCount = 0;
			_fillMax = max;
			_filling = true;
			FillCells.Clear();
			_fillPos() = FillCells;
			try
			{
				FillDown(pos.x, pos.y);
			}
			finally
			{
				_floodFillCount() = _fillCount;
				_filling = false;
				_fillBlocks = null;
				_fillFluid = null;
			}
			if (_fillCount <= max)
			{
				foreach (Vector2Int fillCell in FillCells)
				{
					fluid[fillCell.x, fillCell.y] = fill;
				}
			}
			FillCells.Clear();
			LiquidFills++;
			return false;
		}
	}

	private delegate bool GlobalColorFn(int sortingLayer, int blendStyle, out Color color);

	[HarmonyPatch]
	private static class LightRunPatch
	{
		private static MethodBase TargetMethod()
		{
			return AccessTools.Method(AccessTools.TypeByName("UnityEngine.Rendering.Universal.Render2DLightingPass"), "DrawLayerBatches");
		}

		private static bool Prepare()
		{
			return TargetMethod() != null;
		}

		private static void Prefix(object __instance, object layerBatches, int batchCount, int startIndex)
		{
			_runOn = false;
			_groups = null;
			_sharing = 0uL;
			if ((!On(FasterLightDrawing) && !LightShareCompare) || layerBatches == null)
			{
				return;
			}
			try
			{
				if (!LightShareReady())
				{
					return;
				}
				object value = _passData.GetValue(__instance);
				object obj = ((value != null) ? _cullResult.GetValue(value) : null);
				if (obj == null)
				{
					return;
				}
				if (_visibleLights == null)
				{
					_visibleLights = AccessTools.Property(obj.GetType(), "visibleLights");
				}
				if (!(_visibleLights?.GetValue(obj) is List<Light2D> list))
				{
					return;
				}
				for (int i = 0; i < list.Count; i++)
				{
					Light2D light2D = list[i];
					if (light2D != null && ((light2D.shadowsEnabled && light2D.shadowIntensity > 0f) || light2D.normalMapQuality != Light2D.NormalMapQuality.Disabled))
					{
						return;
					}
				}
				_groups = layerBatches;
				_groupsStart = startIndex;
				_groupsEnd = Math.Min(batchCount, startIndex + 64);
				_groupsDrawn = (_groupsReleased = 0);
				_lastDrawn = -1;
				_runLights = list;
				_runOn = true;
				if (LightShareCompare)
				{
					LightSharePairs.Clear();
				}
			}
			catch (Exception e)
			{
				LightShareFailed(e);
			}
		}

		private static Exception Finalizer(Exception __exception)
		{
			try
			{
				if (_groups != null && _sharing != 0L)
				{
					PutBackOwnTargets();
				}
			}
			catch (Exception e)
			{
				LightShareFailed(e);
			}
			_runOn = false;
			_groups = null;
			_runLights = null;
			return __exception;
		}
	}

	[HarmonyPatch]
	private static class LightGroupPatch
	{
		private static MethodBase TargetMethod()
		{
			return AccessTools.Method(AccessTools.TypeByName("UnityEngine.Rendering.Universal.RendererLighting"), "RenderLights");
		}

		private static bool Prepare()
		{
			return TargetMethod() != null;
		}

		[HarmonyPriority(0)]
		private static bool Prefix(int layerToRender, bool __runOriginal)
		{
			if (!_runOn)
			{
				return true;
			}
			if (!__runOriginal)
			{
				_runOn = false;
				return false;
			}
			try
			{
				int num = _groupsStart + _groupsDrawn++;
				if (num >= _groupsEnd || _groupLayer(_groups, num) != layerToRender)
				{
					_runOn = false;
					return true;
				}
				int lastDrawn = _lastDrawn;
				_lastDrawn = num;
				if (lastDrawn < _groupsStart || lastDrawn != num - 1 || !SameLights(lastDrawn, num))
				{
					LightGroupsDrawn++;
					return true;
				}
				if (LightShareCompare)
				{
					LightSharePairs.Add(lastDrawn);
					LightSharePairs.Add(num);
					LightGroupsDrawn++;
					return true;
				}
				_groupCopyTargets(_groups, num, _ownTargets, num - _groupsStart);
				_groupCopyTargets(_groups, lastDrawn, _groups, num);
				_sharing |= (ulong)(1L << num - _groupsStart);
				LightGroupsShared++;
				return false;
			}
			catch (Exception e)
			{
				LightShareFailed(e);
				return true;
			}
		}
	}

	[HarmonyPatch]
	private static class LightReleasePatch
	{
		private static MethodBase TargetMethod()
		{
			return AccessTools.Method(AccessTools.TypeByName("UnityEngine.Rendering.Universal.LayerBatch"), "ReleaseRT");
		}

		private static bool Prepare()
		{
			return TargetMethod() != null;
		}

		private static void Prefix()
		{
			if (_groups == null || _sharing == 0L)
			{
				return;
			}
			try
			{
				int num = _groupsReleased++;
				if (num < 64 && (_sharing & (ulong)(1L << num)) != 0L)
				{
					_groupCopyTargets(_ownTargets, num, _groups, _groupsStart + num);
					_sharing &= (ulong)(~(1L << num));
				}
			}
			catch (Exception e)
			{
				LightShareFailed(e);
			}
		}
	}

	private sealed class NearItem
	{
		internal Item Item;

		internal string Id;

		internal GameObject Go;

		internal Transform Place;

		internal Transform Parent;

		internal bool Loose;

		internal bool WearsOut;

		internal TilemapRenderer Chunk;

		internal SpriteRenderer Picture;

		internal LiquidAffect Liquid;
	}

	private sealed class Upkeep
	{
		internal ConfigEntry<bool> Fix;

		internal string Name;

		internal Action Step;

		internal Action PutBack;

		internal bool Stopped;
	}

	[HarmonyPatch(typeof(Item), "Update")]
	private static class ItemUpdatePatch
	{
		private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
		{
			return UseItemShortcuts(instructions, "Item.Update");
		}
	}

	[HarmonyPatch(typeof(Item), "HandleDecay")]
	private static class ItemDecayPatch
	{
		private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
		{
			return UseItemShortcuts(instructions, "Item.HandleDecay");
		}
	}

	[HarmonyPatch(typeof(WaterContainerItem), "Capacity", MethodType.Getter)]
	private static class ContainerCapacityPatch
	{
		private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
		{
			return UseItemShortcuts(instructions, "WaterContainerItem.Capacity");
		}
	}

	[HarmonyPatch(typeof(WaterContainerItem), "AutoFill", MethodType.Getter)]
	private static class ContainerAutoFillPatch
	{
		private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
		{
			return UseItemShortcuts(instructions, "WaterContainerItem.AutoFill");
		}
	}

	[HarmonyPatch(typeof(UIUtil), "GetEventSystemRaycastResults")]
	private static class PointerResultsPatch
	{
		[HarmonyPriority(0)]
		private static bool Prefix(Vector2? pos, ref List<RaycastResult> __result, bool __runOriginal)
		{
			if (!__runOriginal)
			{
				return false;
			}
			if (!On(LessGarbage))
			{
				return true;
			}
			EventSystem current = EventSystem.current;
			if (current == null)
			{
				return true;
			}
			if (_pointer == null || (object)current != _pointerSystem)
			{
				_pointer = new PointerEventData(current);
				_pointerSystem = current;
			}
			_pointer.position = pos ?? ((Vector2)Input.mousePosition);
			List<RaycastResult> list = RentResultList();
			current.RaycastAll(_pointer, list);
			__result = list;
			return false;
		}
	}

	[HarmonyPatch(typeof(MusicManager), "Update")]
	private static class MusicPatch
	{
		private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
		{
			List<CodeInstruction> list = instructions.ToList();
			int num = Enumerable.Count(list, IsFlags);
			int num2 = Enumerable.Count(list, IsLevels);
			int num3 = Enumerable.Count(list, IsLoudest);
			if (num != 1 || num2 != 1 || num3 != 1)
			{
				Plugin.Log.LogWarning("Less throwaway data: the music code looks different (game updated?), so it's left as it is " + $"(found {num}, {num2} and {num3} of the 3 things it reuses, 1 of each expected).");
				return list;
			}
			foreach (CodeInstruction item in list)
			{
				string text;
				if (IsFlags(item))
				{
					text = "DroneFlags";
				}
				else if (IsLevels(item))
				{
					text = "DroneLevels";
				}
				else
				{
					text = (IsLoudest(item) ? "LoudestDrone" : null);
				}
				if (text != null)
				{
					item.opcode = OpCodes.Call;
					item.operand = AccessTools.Method(typeof(PerformanceFixes), text);
				}
			}
			return list;
		}

		private static bool IsFlags(CodeInstruction code)
		{
			if (code.opcode == OpCodes.Newarr)
			{
				return object.Equals(code.operand, typeof(bool));
			}
			return false;
		}

		private static bool IsLevels(CodeInstruction code)
		{
			if (code.opcode == OpCodes.Newarr)
			{
				return object.Equals(code.operand, typeof(float));
			}
			return false;
		}

		private static bool IsLoudest(CodeInstruction code)
		{
			if (code.operand is MethodInfo { Name: "Max" } methodInfo && methodInfo.DeclaringType == typeof(Enumerable) && methodInfo.IsGenericMethod && methodInfo.GetGenericArguments()[0] == typeof(AudioSource))
			{
				return methodInfo.ReturnType == typeof(float);
			}
			return false;
		}
	}

	[HarmonyPatch(typeof(WaterContainerItem), "CurrentTotal", MethodType.Getter)]
	private static class LiquidTotalPatch
	{
		[HarmonyPriority(0)]
		private static bool Prefix(WaterContainerItem __instance, ref float __result, bool __runOriginal)
		{
			if (!__runOriginal)
			{
				return false;
			}
			if (!On(LessGarbage) || TogetherMod.Active)
			{
				return true;
			}
			List<LiquidStack> stack = __instance.stack;
			if (stack == null)
			{
				return true;
			}
			double num = 0.0;
			for (int i = 0; i < stack.Count; i++)
			{
				num += (double)stack[i].amount;
			}
			__result = (float)num;
			return false;
		}
	}

	[HarmonyPatch]
	private static class UnitsPatch
	{
		private static bool IsGetDropdown(object operand)
		{
			if (operand is MethodInfo { Name: "Get" } methodInfo && methodInfo.DeclaringType == typeof(Settings) && methodInfo.IsGenericMethod)
			{
				return methodInfo.GetGenericArguments()[0] == typeof(SettingDropdown);
			}
			return false;
		}

		private static IEnumerable<MethodBase> TargetMethods()
		{
			return from m in AccessTools.GetDeclaredMethods(typeof(Units))
				where m.IsStatic && m.GetMethodBody() != null && PatchProcessor.ReadMethodBody(m).Any((KeyValuePair<OpCode, object> code) => IsGetDropdown(code.Value))
				select m;
		}

		private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
		{
			List<CodeInstruction> list = instructions.ToList();
			foreach (CodeInstruction item in list)
			{
				if ((item.opcode == OpCodes.Call || item.opcode == OpCodes.Callvirt) && IsGetDropdown(item.operand))
				{
					item.opcode = OpCodes.Call;
					item.operand = AccessTools.Method(typeof(PerformanceFixes), "UnitsSetting");
				}
			}
			return list;
		}
	}

	private sealed class FormattedText
	{
		public int Bits;

		public int Whole;

		public string Unit;

		public CultureInfo Culture;

		public string Text;
	}

	[HarmonyPatch(typeof(WorldGeneration), "TotalDepthString")]
	private static class DepthTextPatch
	{
		[HarmonyPriority(0)]
		private static bool Prefix(WorldGeneration __instance, ref string __result, bool __runOriginal)
		{
			if (!__runOriginal)
			{
				return false;
			}
			if (!On(LessGarbage))
			{
				return true;
			}
			float distance = __instance.PlayerTotalDepthMeters();
			__result = DistanceText(Units.ConvertDistance(distance), Units.DistanceUnit(), DepthText);
			return false;
		}
	}

	[HarmonyPatch(typeof(WorldGeneration), "RadlineTotalDepthString")]
	private static class RadlineTextPatch
	{
		[HarmonyPriority(0)]
		private static bool Prefix(WorldGeneration __instance, ref string __result, bool __runOriginal)
		{
			if (!__runOriginal)
			{
				return false;
			}
			if (!On(LessGarbage))
			{
				return true;
			}
			float distance = __instance.RadlineTotalDepthMeters();
			__result = DistanceText(Units.ConvertDistance(distance), Units.DistanceUnit(), RadlineText);
			return false;
		}
	}

	private struct Joined
	{
		public string A;

		public string B;

		public string C;

		public string Text;

		public int Parts;
	}

	[HarmonyPatch]
	private static class HealthViewNumbersPatch
	{
		private static IEnumerable<MethodBase> TargetMethods()
		{
			string[] array = new string[2] { "UpdateView", "UpdateSkillUI" };
			foreach (string text in array)
			{
				MethodInfo methodInfo = AccessTools.DeclaredMethod(typeof(WoundView), text);
				if (methodInfo != null)
				{
					yield return methodInfo;
				}
				else
				{
					Plugin.Log.LogWarning("Less throwaway data: WoundView." + text + " wasn't found (game updated?).");
				}
			}
		}

		private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
		{
			MethodInfo method = AccessTools.Method(typeof(int), "ToString", new Type[0]);
			MethodInfo method2 = AccessTools.Method(typeof(string), "Format", new Type[2]
			{
				typeof(string),
				typeof(object)
			});
			List<CodeInstruction> list = instructions.ToList();
			int num = 0;
			foreach (CodeInstruction item in list)
			{
				string text;
				if (item.Calls(method))
				{
					text = "NumberText";
				}
				else
				{
					text = (item.Calls(method2) ? "FormatText" : null);
				}
				if (text != null)
				{
					item.opcode = OpCodes.Call;
					item.operand = AccessTools.Method(typeof(PerformanceFixes), text);
					num++;
				}
			}
			if (num == 0)
			{
				Plugin.Log.LogWarning("Less throwaway data: WoundView." + original.Name + " looks different (game updated?), so it's left as it is.");
			}
			return list;
		}
	}

	[HarmonyPatch]
	private static class CirclePullPatch
	{
		private static MethodBase TargetMethod()
		{
			return AccessTools.DeclaredMethod(AccessTools.TypeByName("CrystalGravity"), "Update");
		}

		private static bool Prepare()
		{
			return TargetMethod() != null;
		}

		private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
		{
			MethodInfo all = AccessTools.Method(typeof(Physics2D), "OverlapCircleAll", new Type[2]
			{
				typeof(Vector2),
				typeof(float)
			});
			MethodInfo destroy = AccessTools.Method(typeof(UnityEngine.Object), "Destroy", new Type[1] { typeof(UnityEngine.Object) });
			List<CodeInstruction> list = instructions.ToList();
			int num = ((!(all == null)) ? Enumerable.Count(list, (CodeInstruction c) => c.Calls(all)) : 0);
			int num2 = ((!(destroy == null)) ? Enumerable.Count(list, (CodeInstruction c) => c.Calls(destroy)) : 0);
			if (num != 1 || num2 != 1)
			{
				Plugin.Log.LogWarning("Faster gravity crystals and Less throwaway data: a deeper layer's circle check looks different " + $"(game updated?), so it's left as it is (found {num} checks and {num2} removals, 1 of each expected).");
				return list;
			}
			foreach (CodeInstruction item in list)
			{
				if (item.Calls(all))
				{
					item.opcode = OpCodes.Call;
					item.operand = AccessTools.Method(typeof(PerformanceFixes), "CircleHits");
				}
				else if (item.Calls(destroy))
				{
					item.opcode = OpCodes.Call;
					item.operand = AccessTools.Method(typeof(PerformanceFixes), "DestroyRing");
				}
			}
			return list;
		}
	}

	private sealed class ChildWalker : IEnumerator, IDisposable
	{
		private Transform _outer;

		private int _index = -1;

		private bool _inUse;

		private static readonly Stack<ChildWalker> Free = new Stack<ChildWalker>();

		public object Current => _outer.GetChild(_index);

		internal static ChildWalker Rent(Transform outer)
		{
			ChildWalker childWalker = ((Free.Count > 0) ? Free.Pop() : new ChildWalker());
			childWalker._outer = outer;
			childWalker._index = -1;
			childWalker._inUse = true;
			return childWalker;
		}

		public bool MoveNext()
		{
			int childCount = _outer.childCount;
			return ++_index < childCount;
		}

		public void Reset()
		{
			_index = -1;
		}

		public void Dispose()
		{
			if (_inUse)
			{
				_inUse = false;
				_outer = null;
				Free.Push(this);
			}
		}
	}

	[HarmonyPatch]
	private static class WornItemsPatch
	{
		private static IEnumerable<MethodBase> TargetMethods()
		{
			MethodInfo[] array = new MethodInfo[3]
			{
				AccessTools.DeclaredMethod(typeof(Body), "GetWearable", new Type[1] { typeof(string) }),
				AccessTools.DeclaredMethod(typeof(Body), "HasWearable", new Type[1] { typeof(string) }),
				AccessTools.DeclaredMethod(typeof(Body), "LimbByName", new Type[1] { typeof(string) })
			};
			foreach (MethodInfo methodInfo in array)
			{
				if (methodInfo != null)
				{
					yield return methodInfo;
				}
			}
		}

		private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
		{
			List<CodeInstruction> list = instructions.ToList();
			MethodInfo method = AccessTools.Method(typeof(Transform), "GetEnumerator");
			MethodInfo method2 = AccessTools.PropertyGetter(typeof(UnityEngine.Object), "name");
			int num = 0;
			foreach (CodeInstruction item in list)
			{
				string text;
				if (item.Calls(method))
				{
					text = "Children";
				}
				else
				{
					text = ((original.Name == "LimbByName" && item.Calls(method2)) ? "LimbName" : null);
				}
				if (text != null)
				{
					item.opcode = OpCodes.Call;
					item.operand = AccessTools.Method(typeof(PerformanceFixes), text);
					num++;
				}
			}
			if (num == 0)
			{
				Plugin.Log.LogWarning("Less throwaway data: Body." + original.Name + " looks different (game updated?), so it's left as it is.");
			}
			return list;
		}
	}

	[HarmonyPatch]
	private static class PlayerCodePatch
	{
		private static readonly string[] BodyMethods = new string[7] { "get_legSpeedMult", "HandleBody", "HandleCirculation", "HandleGroundedState", "HandleVisuals", "HandlePhysics", "TryStepUp" };

		private static readonly string[] CameraMethods = new string[4] { "HandleWorldHover", "HandleAmbientSound", "HandleBlockPlaceGhost", "HandleTimescaleIcons" };

		private static readonly (Type, string)[] OtherScripts = new (Type, string)[13]
		{
			(typeof(GrabberPlant), "Update"),
			(typeof(SpiderHandler), "Update"),
			(typeof(TurretScript), "Update"),
			(typeof(PistonScript), "Update"),
			(typeof(ScannerScript), "Update"),
			(typeof(ScarfPhysics), "LateUpdate"),
			(typeof(GuardScript), "Update"),
			(typeof(CrystalEnemy), "Update"),
			(typeof(BlueHeart), "Update"),
			(typeof(CeilingTurret), "OnWillRenderObject"),
			(typeof(StalactiteDropper), "OnWillRenderObject"),
			(typeof(GunmineScript), "OnWillRenderObject"),
			(typeof(FanTrap), "OnWillRenderObject")
		};

		private static bool Prepare(MethodBase original)
		{
			if (original == null || !BrokenPatchOn(original, out var owner, out var parameter))
			{
				return true;
			}
			Plugin.Log.LogWarning("Less throwaway data: " + original.DeclaringType?.Name + "." + original.Name + " has a patch from " + owner + " that can't go in (it asks for \"" + parameter + "\"), so it's left as it is.");
			return false;
		}

		private static Exception Cleanup(MethodBase original, Exception exception)
		{
			if (original == null || exception == null)
			{
				return exception;
			}
			Plugin.Log.LogWarning("Less throwaway data: " + original.DeclaringType?.Name + "." + original.Name + " couldn't be patched, so it's left as it is (" + exception.GetBaseException().Message + ").");
			return null;
		}

		private static bool BrokenPatchOn(MethodBase original, out string owner, out string parameter)
		{
			owner = (parameter = null);
			try
			{
				Patches patchInfo = Harmony.GetPatchInfo(original);
				if (patchInfo == null)
				{
					return false;
				}
				List<(Patch, bool)> list = (from p in patchInfo.Prefixes.Concat(patchInfo.Finalizers)
					select (p: p, false)).Concat(patchInfo.Postfixes.Select((Patch p) => (p: p, true))).ToList();
				HashSet<string> hashSet = new HashSet<string>(from p in original.GetParameters()
					select p.Name);
				foreach (var item4 in list)
				{
					Patch item = item4.Item1;
					hashSet.Add(item.PatchMethod?.DeclaringType?.FullName ?? "");
				}
				foreach (var item5 in list)
				{
					Patch item2 = item5.Item1;
					bool item3 = item5.Item2;
					parameter = UnknownParameter(item2.PatchMethod, hashSet, item3);
					if (parameter != null)
					{
						owner = item2.owner;
						return true;
					}
				}
			}
			catch (Exception)
			{
			}
			owner = (parameter = null);
			return false;
		}

		private static string UnknownParameter(MethodInfo patch, HashSet<string> known, bool postfix)
		{
			if (patch == null || patch is DynamicMethod)
			{
				return null;
			}
			if (!patch.IsDefined(typeof(HarmonyArgument), inherit: true))
			{
				Type declaringType = patch.DeclaringType;
				if ((object)declaringType == null || !declaringType.IsDefined(typeof(HarmonyArgument), inherit: true))
				{
					ParameterInfo[] parameters = patch.GetParameters();
					for (int i = 0; i < parameters.Length; i++)
					{
						ParameterInfo parameterInfo = parameters[i];
						if ((!((i == 0) & postfix) || !(patch.ReturnType != typeof(void)) || !(parameterInfo.ParameterType == patch.ReturnType)) && parameterInfo.Name != null && !parameterInfo.Name.StartsWith("__", StringComparison.Ordinal) && !known.Contains(parameterInfo.Name) && !parameterInfo.IsDefined(typeof(HarmonyArgument), inherit: true) && !typeof(Delegate).IsAssignableFrom(parameterInfo.ParameterType))
						{
							return parameterInfo.Name;
						}
					}
					return null;
				}
			}
			return null;
		}

		private static IEnumerable<MethodBase> TargetMethods()
		{
			string[] bodyMethods = BodyMethods;
			foreach (string text in bodyMethods)
			{
				MethodInfo methodInfo = AccessTools.DeclaredMethod(typeof(Body), text);
				if (methodInfo != null)
				{
					yield return methodInfo;
				}
				else
				{
					Plugin.Log.LogWarning("Less throwaway data: Body." + text + " wasn't found (game updated?).");
				}
			}
			bodyMethods = CameraMethods;
			foreach (string text2 in bodyMethods)
			{
				MethodInfo methodInfo2 = AccessTools.DeclaredMethod(typeof(PlayerCamera), text2);
				if (methodInfo2 != null)
				{
					yield return methodInfo2;
				}
				else
				{
					Plugin.Log.LogWarning("Less throwaway data: PlayerCamera." + text2 + " wasn't found (game updated?).");
				}
			}
			(Type, string)[] otherScripts = OtherScripts;
			for (int i = 0; i < otherScripts.Length; i++)
			{
				(Type, string) tuple = otherScripts[i];
				Type item = tuple.Item1;
				string item2 = tuple.Item2;
				MethodInfo methodInfo3 = AccessTools.DeclaredMethod(item, item2);
				if (methodInfo3 != null)
				{
					yield return methodInfo3;
					continue;
				}
				Plugin.Log.LogWarning("Less throwaway data: " + item.Name + "." + item2 + " wasn't found (game updated?).");
			}
		}

		private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
		{
			List<CodeInstruction> list = instructions.ToList();
			int num = ReuseArgumentArrays(list);
			if (original.Name == "HandleCirculation" || original.Name == "HandleTimescaleIcons")
			{
				num += ReuseNumberTexts(list);
			}
			if (original.Name == "HandleVisuals")
			{
				num += ReuseClipChecks(list);
			}
			if (original.DeclaringType == typeof(TurretScript))
			{
				num += ReuseRayHits(list);
			}
			if (original.DeclaringType == typeof(SpiderHandler) || original.DeclaringType == typeof(GuardScript) || original.DeclaringType == typeof(CeilingTurret))
			{
				num += ReuseLineHits(list);
			}
			if (num == 0)
			{
				Plugin.Log.LogWarning("Less throwaway data: " + original.DeclaringType?.Name + "." + original.Name + " looks different (game updated?), so it's left as it is.");
			}
			return list;
		}
	}

	[HarmonyPatch(typeof(PlayerCamera), "HandleAlertPopupOpacity")]
	private static class AlertPopupPatch
	{
		private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
		{
			return SwapSetter(instructions, AccessTools.PropertySetter(typeof(Graphic), "color"), "SetColorIfSeen", 2, "the notification popup");
		}
	}

	[HarmonyPatch(typeof(PlayerCamera), "HandleUnconsciousScreen")]
	private static class SleepMeterPatch
	{
		private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
		{
			return SwapSetter(instructions, AccessTools.PropertySetter(typeof(Image), "fillAmount"), "SetFillIfSeen", 1, "the sleep meter");
		}

		private static void Postfix()
		{
			Image pendingFillImage = _pendingFillImage;
			if (!(pendingFillImage == null))
			{
				_pendingFillImage = null;
				if (pendingFillImage.color.a > 0f)
				{
					pendingFillImage.fillAmount = _pendingFill;
				}
			}
		}
	}

	private enum BuildingWork
	{
		Some,
		NeverAny,
		NoneWhileHeld
	}

	[HarmonyPatch(typeof(BuildingEntity), "Start")]
	private static class BuildingStartPatch
	{
		private static void Postfix(BuildingEntity __instance)
		{
			TryIdle(__instance);
		}
	}

	[HarmonyPatch(typeof(StalactiteDropper), "Start")]
	private static class StalactiteStartPatch
	{
		private static void Postfix(StalactiteDropper __instance)
		{
			TakeHold(__instance);
		}
	}

	[HarmonyPatch(typeof(LaserDroneScript), "Open")]
	private static class DroneOpenPatch
	{
		private static void Postfix(LaserDroneScript __instance)
		{
			TakeHold(__instance);
		}
	}

	[HarmonyPatch(typeof(StalactiteDropper), "Drop")]
	private static class StalactiteDropPatch
	{
		private static void Postfix(StalactiteDropper __instance)
		{
			if (HeldBuildings.Count != 0 && !(__instance == null))
			{
				BuildingEntity component = __instance.GetComponent<BuildingEntity>();
				if (component != null && !component.ignoreBodyOptimize)
				{
					LetGo(component, -1, late: false);
				}
			}
		}
	}

	[HarmonyPatch(typeof(FluidManager), "RenderFluids")]
	private static class FluidParticlesPatch
	{
		[HarmonyPriority(0)]
		private static bool Prefix(FluidManager __instance, bool __runOriginal)
		{
			if (!__runOriginal)
			{
				return false;
			}
			if (!On(LessGarbage) || _fluidSystemsMissing || TogetherMod.Active)
			{
				return true;
			}
			List<ParticleSystem> list;
			try
			{
				if (_fluidSystems == null)
				{
					_fluidSystems = AccessTools.FieldRefAccess<FluidManager, List<ParticleSystem>>("liquidParticles");
				}
				list = _fluidSystems(__instance);
			}
			catch
			{
				_fluidSystemsMissing = true;
				return true;
			}
			WorldGeneration world = WorldGeneration.world;
			byte[,] fluid = __instance.fluid;
			int num = ((__instance.LiquidParticlePrefabs != null) ? __instance.LiquidParticlePrefabs.Count : 0);
			if (list == null || world == null || fluid == null || list.Count < num)
			{
				return true;
			}
			if (_fluidBuffers.Length < num)
			{
				Array.Resize(ref _fluidBuffers, num);
				Array.Resize(ref _fluidCounts, num);
			}
			for (int i = 0; i < num; i++)
			{
				_fluidCounts[i] = 0;
				if (_fluidBuffers[i] == null)
				{
					_fluidBuffers[i] = new ParticleSystem.Particle[256];
				}
			}
			(RangeI, RangeI) tuple = __instance.SimulationRange();
			RangeI item = tuple.Item1;
			RangeI item2 = tuple.Item2;
			for (int j = item.min; j < item.max; j++)
			{
				for (int k = item2.min; k < item2.max; k++)
				{
					byte b = fluid[j, k];
					if (b != 0)
					{
						int num2 = b - 1;
						if (num2 >= num)
						{
							return true;
						}
						bool flag = fluid[j, k + 1] == 0 && (fluid[j + 1, k] == 0 || fluid[j - 1, k] == 0);
						ParticleSystem.Particle[] array = _fluidBuffers[num2];
						int num3 = _fluidCounts[num2];
						if (num3 == array.Length)
						{
							Array.Resize(ref array, num3 * 2);
							_fluidBuffers[num2] = array;
						}
						array[num3] = new ParticleSystem.Particle
						{
							position = world.BlockToWorldPos(new Vector2Int(j, k)) + (flag ? new Vector2(0f, -0.3125f) : Vector2.zero),
							startLifetime = 999f,
							remainingLifetime = 999f,
							startColor = Color.white,
							startSize3D = new Vector2(1.25f, flag ? 0.625f : 1.25f)
						};
						_fluidCounts[num2] = num3 + 1;
					}
				}
			}
			for (int l = 0; l < num; l++)
			{
				list[l].SetParticles(_fluidBuffers[l], _fluidCounts[l]);
			}
			return false;
		}
	}

	[HarmonyPatch]
	private static class RandomizeTilesPatch
	{
		private static MethodBase TargetMethod()
		{
			return AccessTools.EnumeratorMoveNext(AccessTools.Method(typeof(ChunkScript), "RandomizeTiles"));
		}

		private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
		{
			MethodInfo method = AccessTools.Method(typeof(WorldGeneration), "GetBlockInfo");
			FieldInfo field = AccessTools.Field(typeof(BlockInfo), "noVariation");
			List<CodeInstruction> list = instructions.ToList();
			int num = 0;
			for (int i = 0; i + 1 < list.Count; i++)
			{
				if (list[i].Calls(method) && list[i + 1].LoadsField(field))
				{
					list[i].opcode = OpCodes.Call;
					list[i].operand = AccessTools.Method(typeof(PerformanceFixes), "NoVariation");
					list[i + 1].opcode = OpCodes.Nop;
					list[i + 1].operand = null;
					num++;
				}
			}
			if (num != 1)
			{
				Plugin.Log.LogWarning($"Less throwaway data: ChunkScript.RandomizeTiles looks different (game updated?); changed {num} of 1 places.");
			}
			return list;
		}
	}

	[HarmonyPatch(typeof(ScrapEaterScript), "Update")]
	private static class ScrapEaterPatch
	{
		[HarmonyPriority(0)]
		private static bool Prefix(ScrapEaterScript __instance, bool __runOriginal)
		{
			if (!__runOriginal)
			{
				return false;
			}
			if (!On(LessGarbage))
			{
				return true;
			}
			BuildingEntity build = __instance.build;
			if (build == null || build.id == null)
			{
				return true;
			}
			if (!DescriptionKeys.TryGetValue(build.id, out var value))
			{
				value = (DescriptionKeys[build.id] = build.id + "dsc");
			}
			string building = Locale.GetBuilding(value);
			int num = Mathf.RoundToInt(__instance.scrapAmount / ScrapEaterScript.target * 100f);
			int instanceID = __instance.GetInstanceID();
			if (ScrapEaterTexts.TryGetValue(instanceID, out (string, int, string) value2) && (object)value2.Item1 == building && value2.Item2 == num && (object)build.description == value2.Item3)
			{
				return false;
			}
			string item = (build.description = building.Replace("<>", num.ToString()));
			if (ScrapEaterTexts.Count > 256)
			{
				ScrapEaterTexts.Clear();
			}
			ScrapEaterTexts[instanceID] = (building, num, item);
			return false;
		}
	}

	[HarmonyPatch(typeof(PlayerCamera), "RefreshRecipeList")]
	private static class RecipeListReachPatch
	{
		[HarmonyPriority(800)]
		private static void Prefix()
		{
			_reach = null;
			_reachShared = On(FasterCraftingList);
		}

		private static void Finalizer()
		{
			_reachShared = false;
			_reach = null;
		}
	}

	[HarmonyPatch(typeof(Recipe), "GetItemsForRecipe")]
	private static class ItemsForRecipePatch
	{
		[HarmonyPriority(0)]
		private static bool Prefix(Recipe __instance, ref List<Item> __result, bool __runOriginal)
		{
			if (!__runOriginal)
			{
				return false;
			}
			if (!_reachShared || TogetherMod.SessionRunning)
			{
				return true;
			}
			List<Item> list = SharedReach();
			if (list == null)
			{
				return true;
			}
			List<Item> list2 = new List<Item>();
			List<Item> list3 = new List<Item>();
			foreach (RecipeItem item in __instance.items)
			{
				Item matchingItem = item.GetMatchingItem(list, list3);
				if (matchingItem == null)
				{
					__result = null;
					return false;
				}
				list2.Add(matchingItem);
				if (item.destroyItem && !item.isLiquid)
				{
					list3.Add(matchingItem);
				}
			}
			__result = list2;
			return false;
		}
	}

	[HarmonyPatch(typeof(Recipe), "GetItemsForRecipeThorough")]
	private static class ItemsForRecipeThoroughPatch
	{
		[HarmonyPriority(0)]
		private static bool Prefix(Recipe __instance, ref List<Item> __result, bool __runOriginal)
		{
			if (!__runOriginal)
			{
				return false;
			}
			if (!_reachShared || TogetherMod.SessionRunning)
			{
				return true;
			}
			List<Item> list = SharedReach();
			if (list == null)
			{
				return true;
			}
			List<Item> list2 = new List<Item>();
			List<Item> list3 = new List<Item>();
			foreach (RecipeItem item in __instance.items)
			{
				Item matchingItem = item.GetMatchingItem(list, list3);
				if (matchingItem != null)
				{
					list2.Add(matchingItem);
					if (item.destroyItem && !item.isLiquid)
					{
						list3.Add(matchingItem);
					}
				}
				else
				{
					list2.Add(null);
				}
			}
			__result = list2;
			return false;
		}
	}

	[HarmonyPatch(typeof(PlayerCamera), "Start")]
	private static class CursorWarmupPatch
	{
		private static void Postfix(PlayerCamera __instance)
		{
			if (!On(CursorWarmup) || __instance.cursors == null)
			{
				return;
			}
			try
			{
				Texture2D[] cursors = __instance.cursors;
				foreach (Texture2D texture2D in cursors)
				{
					if (texture2D != null)
					{
						Cursor.SetCursor(texture2D, Vector2.zero, CursorMode.Auto);
					}
				}
			}
			catch (Exception ex)
			{
				Plugin.Log.LogWarning("Preparing cursors: " + ex.Message);
			}
		}
	}

	[HarmonyPatch(typeof(GlobalDark), "DistortStr")]
	private static class DistortPatch
	{
		[HarmonyPriority(0)]
		private static bool Prefix(GlobalDark __instance, string str, ref string __result, bool __runOriginal)
		{
			if (!__runOriginal)
			{
				return false;
			}
			if (!On(LessGarbage) || str == null || string.IsNullOrEmpty(__instance.distortionChars))
			{
				return true;
			}
			__result = Distort(str, __instance.distortionAmount, __instance.distortionChars);
			return false;
		}
	}

	[HarmonyPatch(typeof(WorldGeneration), "Linecast")]
	private static class LinecastPatch
	{
		[HarmonyPriority(0)]
		private static bool Prefix(WorldGeneration __instance, Vector2 startWorld, Vector2 endWorld, ref Vector2 hitEntryPosition, ref float distance, ref bool __result, bool __runOriginal)
		{
			if (!__runOriginal)
			{
				return false;
			}
			if (!On(LineOfSight) || _gridMissing)
			{
				return true;
			}
			ushort[,] array;
			try
			{
				if (_gridBlocks == null)
				{
					_gridBlocks = AccessTools.FieldRefAccess<WorldGeneration, ushort[,]>("worldBlocks");
				}
				array = _gridBlocks(__instance);
			}
			catch
			{
				_gridMissing = true;
				Plugin.Log.LogWarning("Faster line of sight: the world's block grid looks different (game updated?), so the line casts are left as they are.");
				return true;
			}
			if (array == null)
			{
				return true;
			}
			__result = GridLinecast(array, __instance.halfWidth, __instance.halfHeight, __instance.width, __instance.height, startWorld, endWorld, out hitEntryPosition, out distance);
			return false;
		}
	}

	[HarmonyPatch(typeof(PlayerCamera), "HandleLineOfSight")]
	private static class RayLoopPatch
	{
		[HarmonyPriority(0)]
		private static bool Prefix(PlayerCamera __instance, bool __runOriginal)
		{
			if (!__runOriginal)
			{
				return false;
			}
			if (!On(LineOfSight) || _gridMissing || !WorldGeneration.lineOfSightEnabled)
			{
				return true;
			}
			WorldGeneration world = WorldGeneration.world;
			Body body = __instance.body;
			GameObject lOSHole = __instance.LOSHole;
			if (world == null || body == null || lOSHole == null || !RayLoopOurs(world))
			{
				return true;
			}
			ushort[,] array;
			try
			{
				if (_gridBlocks == null)
				{
					_gridBlocks = AccessTools.FieldRefAccess<WorldGeneration, ushort[,]>("worldBlocks");
				}
				array = _gridBlocks(world);
			}
			catch
			{
				_gridMissing = true;
				return true;
			}
			if (array == null || !UpdateWarningArrow(__instance))
			{
				return true;
			}
			List<Vector2> list = HitPointList();
			Vector2 vector = body.transform.position;
			VisionMask component = lOSHole.GetComponent<VisionMask>();
			_farDistance = component.farDistance;
			SightJob sightJob = FinishRays(world, array, vector);
			Vector2[] points = sightJob.Points;
			FarPoints.Clear();
			for (int i = 0; i < points.Length; i++)
			{
				Vector2 vector2 = points[i];
				if (list.Count <= 0 || !(list[list.Count - 1] == vector2))
				{
					list.Add(vector2);
					FarPoints.Add(sightJob.Far[i]);
				}
			}
			_farPointsKnown = true;
			try
			{
				component.UpdateMask(vector, list);
			}
			finally
			{
				_farPointsKnown = false;
			}
			_losDrawnHere = true;
			return false;
		}
	}

	[HarmonyPatch(typeof(PlayerCamera), "HandleLineOfSight")]
	private static class HitPointsPatch
	{
		private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
		{
			List<CodeInstruction> list = instructions.ToList();
			ConstructorInfo listCtor = AccessTools.Constructor(typeof(List<Vector2>), new Type[0]);
			int num = Enumerable.Count(list, (CodeInstruction c) => c.opcode == OpCodes.Newobj && object.Equals(c.operand, listCtor));
			int index = list.FindIndex((CodeInstruction c) => c.opcode == OpCodes.Newobj && object.Equals(c.operand, listCtor));
			if (num != 1)
			{
				Plugin.Log.LogWarning("Faster line of sight: the game's line of sight looks different (game updated?), so its list of " + $"hit points is left as it is (found {num} of 1).");
				return list;
			}
			list[index].opcode = OpCodes.Call;
			list[index].operand = AccessTools.Method(typeof(PerformanceFixes), "HitPointList");
			return list;
		}
	}

	[HarmonyPatch(typeof(VisionMask), "UpdateMask")]
	private static class MaskPatch
	{
		[HarmonyPriority(0)]
		private static bool Prefix(VisionMask __instance, Vector2 playerPos, List<Vector2> hitPoints, Mesh ___mesh, bool __runOriginal, out bool __state)
		{
			__state = false;
			if (!__runOriginal || !On(LineOfSight) || ___mesh == null || _maskDiffers || _maskWithTexture < 0)
			{
				if ((object)___mesh == _maskMesh)
				{
					_maskMesh = null;
				}
				__state = __runOriginal && _maskWithTexture < 0 && !_maskDiffers && On(LineOfSight) && ___mesh != null && hitPoints != null && hitPoints.Count >= 3;
				return __runOriginal;
			}
			if (hitPoints == null || hitPoints.Count < 3)
			{
				return false;
			}
			BuildMask(___mesh, playerPos, hitPoints, __instance.farDistance);
			return false;
		}

		private static void Postfix(VisionMask __instance, Vector2 playerPos, List<Vector2> hitPoints, Mesh ___mesh, bool __state, bool __runOriginal)
		{
			if (__state & __runOriginal)
			{
				CompareMask(___mesh, playerPos, hitPoints, __instance.farDistance);
			}
		}
	}

	[HarmonyPatch]
	private static class BlockChangePatch
	{
		private static readonly string[] Writers = new string[9] { "SetBlock", "SetBlockNoUpdate", "GenerateObjectAtPos", "GenerateObjectAtPosFast", "GenerateBlockCircle", "SimpleBlockCircle", "UpdateChunk", "UpdateChunkClosest", "UpdateWorld" };

		private static IEnumerable<MethodBase> TargetMethods()
		{
			return from m in typeof(WorldGeneration).GetMethods(AccessTools.all | BindingFlags.DeclaredOnly)
				where Enumerable.Contains(Writers, m.Name) && !m.IsAbstract && !m.ContainsGenericParameters
				select m;
		}

		private static void Postfix(MethodBase __originalMethod)
		{
			if (object.Equals(_changePlaced, __originalMethod))
			{
				_changePlaced = null;
			}
			else
			{
				_blockChanges++;
			}
		}
	}

	[HarmonyPatch]
	private static class CellChangePatch
	{
		private static bool Prepare()
		{
			return TargetMethods().Any();
		}

		private static IEnumerable<MethodBase> TargetMethods()
		{
			string[] array = new string[2] { "SetBlock", "SetBlockNoUpdate" };
			foreach (string name in array)
			{
				MethodInfo methodInfo = AccessTools.DeclaredMethod(typeof(WorldGeneration), name, new Type[2]
				{
					typeof(Vector2Int),
					typeof(ushort)
				});
				if (methodInfo != null)
				{
					yield return methodInfo;
				}
			}
		}

		[HarmonyPriority(800)]
		private static void Postfix(WorldGeneration __instance, Vector2Int pos, MethodBase __originalMethod)
		{
			BlocksChanged(__instance, pos.x, pos.y, pos.x, pos.y, __originalMethod);
		}
	}

	[HarmonyPatch(typeof(WorldGeneration), "SetBlock", new Type[]
	{
		typeof(int),
		typeof(int),
		typeof(ushort)
	})]
	private static class CellXYChangePatch
	{
		[HarmonyPriority(800)]
		private static void Postfix(WorldGeneration __instance, int x, int y, MethodBase __originalMethod)
		{
			BlocksChanged(__instance, x, y, x, y, __originalMethod);
		}
	}

	[HarmonyPatch(typeof(WorldGeneration), "SetBlock", new Type[]
	{
		typeof(Vector2),
		typeof(ushort)
	})]
	private static class CellWorldChangePatch
	{
		[HarmonyPriority(800)]
		private static void Postfix(WorldGeneration __instance, Vector2 pos, MethodBase __originalMethod)
		{
			Vector2Int vector2Int = __instance.WorldToBlockPos(pos);
			BlocksChanged(__instance, vector2Int.x, vector2Int.y, vector2Int.x, vector2Int.y, __originalMethod);
		}
	}

	[HarmonyPatch(typeof(WorldGeneration), "UpdateChunk", new Type[] { typeof(Vector2Int) })]
	private static class ChunkChangePatch
	{
		[HarmonyPriority(800)]
		private static void Postfix(WorldGeneration __instance, Vector2Int chunk, MethodBase __originalMethod)
		{
			int cHUNKSIZE = WorldGeneration.CHUNKSIZE;
			BlocksChanged(__instance, chunk.x * cHUNKSIZE, chunk.y * cHUNKSIZE, chunk.x * cHUNKSIZE + cHUNKSIZE - 1, chunk.y * cHUNKSIZE + cHUNKSIZE - 1, __originalMethod);
		}
	}

	[HarmonyPatch(typeof(WorldGeneration), "UpdateChunkClosest", new Type[] { typeof(Vector2Int) })]
	private static class ChunkOfChangePatch
	{
		[HarmonyPriority(800)]
		private static void Postfix(WorldGeneration __instance, Vector2Int pos, MethodBase __originalMethod)
		{
			int cHUNKSIZE = WorldGeneration.CHUNKSIZE;
			int num = pos.x / cHUNKSIZE;
			int num2 = pos.y / cHUNKSIZE;
			BlocksChanged(__instance, num * cHUNKSIZE, num2 * cHUNKSIZE, num * cHUNKSIZE + cHUNKSIZE - 1, num2 * cHUNKSIZE + cHUNKSIZE - 1, __originalMethod);
		}
	}

	[HarmonyPatch(typeof(WorldGeneration), "GenerateBlockCircle")]
	private static class CircleChangePatch
	{
		[HarmonyPriority(800)]
		private static void Postfix(WorldGeneration __instance, Vector2 pos, int size, MethodBase __originalMethod)
		{
			AreaChanged(__instance, pos.x - (float)size - 1f, pos.y - (float)size - 1f, pos.x + (float)size + 1f, pos.y + (float)size + 1f, __originalMethod);
		}
	}

	[HarmonyPatch(typeof(WorldGeneration), "SimpleBlockCircle")]
	private static class BlockCircleChangePatch
	{
		[HarmonyPriority(800)]
		private static void Postfix(WorldGeneration __instance, Vector2Int pos, int size, MethodBase __originalMethod)
		{
			BlocksChanged(__instance, pos.x - size - 1, pos.y - size - 1, pos.x + size + 1, pos.y + size + 1, __originalMethod);
		}
	}

	[HarmonyPatch(typeof(VisionMask), "ClearMask")]
	private static class MaskClearedPatch
	{
		private static void Postfix()
		{
			_losValid = false;
			_maskMesh = null;
		}
	}

	[HarmonyPatch(typeof(PlayerCamera), "HandleLineOfSight")]
	private static class LineOfSightSkipPatch
	{
		[HarmonyPriority(800)]
		private static bool Prefix(PlayerCamera __instance, bool __runOriginal)
		{
			if (!__runOriginal)
			{
				return false;
			}
			_losRan = true;
			if (!WorldGeneration.lineOfSightEnabled)
			{
				_losValid = false;
				return true;
			}
			WorldGeneration world = WorldGeneration.world;
			Body body = __instance.body;
			if (world == null || body == null || !_losValid)
			{
				return true;
			}
			Vector2 vector = body.transform.position;
			if ((((object)world != _losWorld || world.generatingWorld || !vector.Equals(_losPosition) || PlayerCamera.lineOfSightRes != _losRays || _blockChanges != _losBlockChanges || !On(LineOfSight)) && !Tradeoffs.SkipLineOfSightThisFrame(_losRedrawnAt)) || !UpdateWarningArrow(__instance))
			{
				return true;
			}
			_losRan = false;
			LosSkipped++;
			return false;
		}

		private static void Postfix(PlayerCamera __instance, bool __runOriginal)
		{
			bool losDrawnHere = _losDrawnHere;
			_losDrawnHere = false;
			if ((__runOriginal || losDrawnHere) && _losRan && WorldGeneration.lineOfSightEnabled)
			{
				_losRedrawnAt = Time.frameCount;
				WorldGeneration world = WorldGeneration.world;
				Body body = __instance.body;
				if (!(world == null) && !(body == null))
				{
					LosComputed++;
					_losWorld = world;
					_losPosition = body.transform.position;
					_losRays = PlayerCamera.lineOfSightRes;
					_losBlockChanges = _blockChanges;
					_losValid = !world.generatingWorld;
				}
			}
		}
	}

	private sealed class Ingredient
	{
		internal Item Item;

		internal string Id;

		internal float Condition;

		internal bool Skipped;

		internal bool Full;

		internal WaterContainerItem Water;

		internal ItemInfo Stats;
	}

	private sealed class RecipeEntry
	{
		internal Recipe Recipe;

		internal Color Color;

		internal Color IntColor;

		internal bool Can;

		internal bool Made;

		internal int Order;
	}

	[HarmonyPatch(typeof(PlayerCamera), "RefreshRecipeList")]
	private static class RecipeBoxesPatch
	{
		[HarmonyPriority(0)]
		private static bool Prefix(PlayerCamera __instance, bool __runOriginal)
		{
			ForgetRecipeEntries();
			if (!__runOriginal)
			{
				return false;
			}
			if (!On(FasterCraftingList) || !RecipeListFields() || RecipeListShared())
			{
				return true;
			}
			if (__instance.recipeListContent == null || __instance.recipeScrollRect == null)
			{
				return true;
			}
			RefreshVisibleRecipes(__instance);
			return false;
		}
	}

	[HarmonyPatch(typeof(GlobalDark), "Darken")]
	private static class PrepareCraftingPatch
	{
		private static void Postfix()
		{
			WorldGeneration world = WorldGeneration.world;
			PlayerCamera main = PlayerCamera.main;
			if (world == null || !world.generatingWorld || main == null || (object)_craftingPrepared == main || !On(FasterCraftingList))
			{
				return;
			}
			_craftingPrepared = main;
			GameObject craftingPanel = main.craftingPanel;
			if (craftingPanel == null || craftingPanel.activeSelf || main.body == null || main.recipeListContent == null)
			{
				return;
			}
			try
			{
				craftingPanel.SetActive(value: true);
				main.RefreshRecipeList();
			}
			catch (Exception ex)
			{
				Plugin.Log.LogInfo("Faster crafting list: the crafting screen couldn't be prepared while loading (" + ex.Message + "); its first opening takes longer.");
			}
			finally
			{
				craftingPanel.SetActive(value: false);
			}
		}
	}

	[HarmonyPatch(typeof(PlayerCamera), "RefreshRecipeList")]
	private static class RecipePartsPatch
	{
		private static void Postfix(PlayerCamera __instance)
		{
			QuietRecipeParts(__instance);
		}
	}

	[HarmonyPatch]
	private static class RecipeIconPatch
	{
		private static MethodBase TargetMethod()
		{
			return AccessTools.Method("TMPro.TMP_SubMeshUI:AddSubTextObject");
		}

		private static bool Prepare()
		{
			return TargetMethod() != null;
		}

		private static void Postfix(TMP_SubMeshUI __result, TextMeshProUGUI __0)
		{
			if (RecipeTextsQuiet.Count != 0 && !(__result == null) && !(__0 == null) && RecipeTextsQuiet.Contains(__0.GetInstanceID()) && On(FasterCraftingList) && __result.raycastTarget)
			{
				__result.raycastTarget = false;
				RecipePartsQuiet.Add(__result);
			}
		}
	}

	private sealed class SightJob
	{
		internal readonly Vector2[] Directions;

		internal readonly Vector2[] Points;

		internal readonly Vector2[] Far;

		internal readonly int[] Finished;

		internal readonly int Groups;

		internal ushort[,] Blocks;

		internal float HalfWidth;

		internal float HalfHeight;

		internal float FarDistance;

		internal long Width;

		internal long Height;

		internal Vector2 From;

		internal int BlockChanges;

		internal int Frame;

		internal long FarChanges;

		internal int Next;

		internal SightJob(Vector2[] directions)
		{
			Directions = directions;
			Points = new Vector2[directions.Length];
			Far = new Vector2[directions.Length];
			Groups = (directions.Length + 32 - 1) / 32;
			Finished = new int[Groups];
			for (int i = 0; i < Groups; i++)
			{
				Finished[i] = 1;
			}
			Next = Groups;
		}

		internal bool AllFinished()
		{
			for (int i = 0; i < Groups; i++)
			{
				if (Volatile.Read(ref Finished[i]) == 0)
				{
					return false;
				}
			}
			return true;
		}
	}

	[HarmonyPatch(typeof(PlayerCamera), "ClearContainer")]
	private static class ClearSlotsPatch
	{
		[HarmonyPriority(0)]
		private static bool Prefix(PlayerCamera __instance, bool __runOriginal)
		{
			_othersOnSlots = ReusingSlots && OthersOnSlots();
			if (!__runOriginal)
			{
				return false;
			}
			List<GameObject> containerUnloadButtons = __instance.containerUnloadButtons;
			if (!ReusingSlots || _othersOnSlots || containerUnloadButtons == null || (object)_slotPoolOf != __instance.contPopulate?.transform)
			{
				ForgetSlotPool();
				return true;
			}
			int num = 0;
			for (int i = 0; i < containerUnloadButtons.Count; i++)
			{
				GameObject gameObject = containerUnloadButtons[i];
				if (num < _slotsUsed && num < SlotPool.Count && SlotPool[num] != null && SlotPool[num].gameObject == gameObject)
				{
					num++;
				}
				else if (gameObject != null && !InSlotPool(gameObject))
				{
					UnityEngine.Object.Destroy(gameObject);
				}
			}
			containerUnloadButtons.Clear();
			for (int num2 = Mathf.Min(_slotsUsed, SlotPool.Count) - 1; num2 >= 0; num2--)
			{
				InvButton invButton = SlotPool[num2];
				if (!(invButton != null) || !(invButton.refItem != null))
				{
					if (invButton != null)
					{
						UnityEngine.Object.Destroy(invButton.gameObject);
					}
					SlotShapes.Remove(invButton);
					SlotPool.RemoveAt(num2);
				}
			}
			_slotsUsed = 0;
			_slotsLeftOn = true;
			return false;
		}
	}

	[HarmonyPatch(typeof(PlayerCamera), "RepopulateContainer")]
	private static class MakeSlotsPatch
	{
		private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
		{
			int makes = 0;
			foreach (CodeInstruction instruction in instructions)
			{
				if (instruction.operand is MethodInfo methodInfo && methodInfo.DeclaringType == typeof(UnityEngine.Object) && methodInfo.Name == "Instantiate" && !methodInfo.IsGenericMethod && methodInfo.GetParameters().Length == 2 && methodInfo.GetParameters()[1].ParameterType == typeof(Transform))
				{
					instruction.opcode = OpCodes.Call;
					instruction.operand = AccessTools.Method(typeof(PerformanceFixes), "MakeSlot");
					makes++;
				}
				yield return instruction;
			}
			if (makes != 1)
			{
				Plugin.Log.LogWarning($"Faster inventory slots: PlayerCamera.RepopulateContainer looks different (game updated?); changed {makes} of 1 places.");
			}
		}

		private static void Postfix()
		{
			SwitchOffSpareSlots();
		}
	}

	[HarmonyPatch(typeof(Talker), "Start")]
	private static class SpeechTextMadePatch
	{
		private static void Prefix(Talker __instance, out bool __state)
		{
			__state = !__instance.text;
		}

		private static void Postfix(Talker __instance, bool __state, bool __runOriginal)
		{
			if ((__state & __runOriginal) && (bool)__instance.text)
			{
				SpeechTexts[__instance.GetInstanceID()] = __instance.text;
			}
		}
	}

	[HarmonyPatch(typeof(Talker), "OnDestroy")]
	private static class SpeechTextLeftPatch
	{
		private static void Postfix(Talker __instance)
		{
			int instanceID = __instance.GetInstanceID();
			if (SpeechTexts.TryGetValue(instanceID, out var value))
			{
				SpeechTexts.Remove(instanceID);
				if (On(HiddenUi) && (bool)value && (object)value == __instance.text)
				{
					UnityEngine.Object.Destroy(value.gameObject);
					SpeechTextsGone++;
				}
			}
		}
	}

	[HarmonyPatch]
	private static class TerrainNoisePatch
	{
		private static MethodBase Target()
		{
			MethodInfo methodInfo = AccessTools.Method(typeof(WorldGeneration), "WorldGenerateTerrain");
			if (!(methodInfo == null))
			{
				return AccessTools.EnumeratorMoveNext(methodInfo);
			}
			return null;
		}

		private static bool Prepare()
		{
			return Target() != null;
		}

		private static MethodBase TargetMethod()
		{
			return Target();
		}

		private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
		{
			ConstructorInfo make = AccessTools.Constructor(typeof(FastNoiseLite), new Type[1] { typeof(int) });
			MethodInfo ask = AccessTools.Method(typeof(FastNoiseLite), "GetNoise", new Type[2]
			{
				typeof(float),
				typeof(float)
			});
			int made = 0;
			int asked = 0;
			foreach (CodeInstruction instruction in instructions)
			{
				if (make != null && instruction.opcode == OpCodes.Newobj && object.Equals(instruction.operand, make))
				{
					instruction.opcode = OpCodes.Call;
					instruction.operand = AccessTools.Method(typeof(PerformanceFixes), "TerrainNoiseMade");
					made++;
				}
				else if (ask != null && instruction.Calls(ask))
				{
					instruction.opcode = OpCodes.Call;
					instruction.operand = AccessTools.Method(typeof(PerformanceFixes), "TerrainNoiseAt");
					asked++;
				}
				yield return instruction;
			}
			if (made != 27 || (asked != 31 && asked != 32))
			{
				Plugin.Log.LogWarning($"Faster terrain generation: the terrain step looks different (game updated?); found {made} of 27 noise makers and {asked} of 32 places asking for noise.");
			}
		}

		private static void Postfix(bool __result)
		{
			if (!__result)
			{
				StopNoiseWork();
			}
		}

		private static Exception Finalizer(Exception __exception)
		{
			if (__exception != null)
			{
				StopNoiseWork();
			}
			return __exception;
		}
	}

	internal static ConfigEntry<bool> FasterBlockChanges;

	internal static long ChunkRefreshes;

	internal static long TilesSet;

	private static AccessTools.FieldRef<WorldGeneration, ushort[,]> _worldBlocks;

	private static AccessTools.FieldRef<WorldGeneration, Tilemap[,]> _worldChunks;

	private static bool _worldFieldsMissing;

	internal static ConfigEntry<bool> IdleBlood;

	private static AccessTools.FieldRef<BleedParticle, ParticleSystem> _bleedSystem;

	private static AccessTools.FieldRef<BleedParticle, ParticleSystem.Particle[]> _bleedBuffer;

	private static readonly List<Emitter> Emitters = new List<Emitter>();

	private static bool _emittersBroken;

	private static bool _emittersToldOther;

	private static int _nextEmitterCheck;

	internal static int EmittersOff;

	internal static long BloodChecksSkipped;

	internal static long EmitterFramesOff;

	private static Tilemap[,] _noteChunks;

	private static ChunkNote[,] _chunkNotes;

	private static TileKind[] _tileKinds;

	private static WorldGeneration _tileKindsWorld;

	private static bool _tilesPlain;

	private static ulong[] _chunkNow;

	private static TileBase[] _chunkTiles;

	private static int[] _chunkChanges;

	private const int Held = 1073741824;

	private static readonly TileChangeData[][] TileBatches = new TileChangeData[4][]
	{
		new TileChangeData[1024],
		new TileChangeData[256],
		new TileChangeData[64],
		new TileChangeData[16]
	};

	private static int _blockCopy;

	internal static ConfigEntry<bool> FasterGravity;

	internal static long GravityAsked;

	internal static long GravitySkipped;

	internal static long GravityUnseen;

	internal static long GravityRecounts;

	internal static long GravityParkedWrong;

	internal static long GravityFarWithoutAsking;

	internal static int GravityParked;

	internal static readonly Collider2D[] NoColliders = new Collider2D[0];

	private const float GravityCell = 16f;

	private const float GravitySearch = 32f;

	private const float GravityWide = 24f;

	private const float GravityMargin = 2f;

	private const float GravitySlack = 4f;

	private const float GravityRecountSeconds = 2f;

	private const int GravityReachPerFrame = 16;

	private const int GravityChunkReadsPerFrame = 16;

	private const int GravityUnsettledFrames = 3;

	private static readonly List<TrackedBody> TrackedBodies = new List<TrackedBody>();

	private static readonly Dictionary<Rigidbody2D, TrackedBody> KnownBodies = new Dictionary<Rigidbody2D, TrackedBody>();

	private static readonly List<TrackedBody> WideBodies = new List<TrackedBody>();

	private static readonly List<Rigidbody2D> MadeBodies = new List<Rigidbody2D>();

	private static readonly List<Collider2D> BodyColliders = new List<Collider2D>();

	private static int[] _gravityCells = new int[0];

	private static int _gravityCellsX;

	private static int _gravityCellsY;

	private static int _gravityGridFrame = -1;

	private static int _reachCursor;

	private static float _gravityLeft;

	private static float _gravityBottom;

	private static float _nextRecount;

	private static bool _gravityTracking;

	private static bool _gravityTrusted;

	private static bool[] _gravityDrawn = new bool[0];

	private static int _gravityChunkCursor;

	private static int _gravitySwitchesSeen = -1;

	private static int _gravityUnsettledUntil;

	private static float _gravitySpeed = -1f;

	private static bool _gravityParkingTrusted;

	private static AccessTools.FieldRef<BuildingEntity, Rigidbody2D> _gravityBuildingBody;

	private static bool _gravityBuildingBodyMissing;

	private static readonly List<Rigidbody2D> ReleasedBodies = new List<Rigidbody2D>();

	private static bool? _bodyHooksOk;

	private static bool? _releasesWatched;

	private static readonly AccessTools.FieldRef<Item, string> NameAfter = ((AccessTools.DeclaredField(typeof(Item), "nameAppend")?.FieldType == typeof(string)) ? AccessTools.FieldRefAccess<Item, string>("nameAppend") : null);

	private static readonly ItemName[] ItemNames = new ItemName[8];

	private static int _nextItemName;

	internal static long ItemNamesMade;

	internal static long ItemNamesKept;

	private static BlockInfo _hoverInfo;

	private static WorldGeneration _hoverWorld;

	private static Language _hoverLanguage;

	private static ushort _hoverBlock;

	private static int _hoverAskedAt;

	private const int HoverKeptFrames = 100;

	private static string _buildingText;

	private static string _buildingName;

	private static int _buildingHealth;

	internal static ConfigEntry<bool> IdleAnimations;

	private const string TrapController = "SpikeStabber";

	private const string RopeController = "climbingropeextended";

	private const int AnimatorChecksPerFrame = 8;

	private const int AnimatorFramesFirst = 3;

	private static readonly List<IdleAnimator> IdleAnimators = new List<IdleAnimator>();

	private static readonly Dictionary<SpikeStabberScript, IdleAnimator> TrapAnimators = new Dictionary<SpikeStabberScript, IdleAnimator>();

	private static int _nextAnimator;

	internal static int AnimatorsOff;

	internal static long AnimatorsWoken;

	internal static readonly HashSet<Animator> AnimatorsLeftAlone = new HashSet<Animator>();

	private static bool? _trapsWatched;

	internal static ConfigEntry<bool> IdleEffects;

	private static readonly List<Effect> Effects = new List<Effect>();

	private static readonly List<Effect> PausedEffects = new List<Effect>();

	private static int _nextCheck;

	private static float _longestFrame;

	private static bool _effectsBroken;

	internal static int EffectsPaused;

	internal static long EffectsWoken;

	internal static long EffectsWokenLate;

	private static AccessTools.FieldRef<SpiderHandler, BuildingEntity> _spiderBuilding;

	private static AccessTools.FieldRef<SpiderHandler, float> _spiderMaxHealth;

	private static AccessTools.FieldRef<SpiderHandler, ParticleSystem.EmissionModule> _spiderBlood;

	private static AccessTools.FieldRef<Limb, ParticleSystem> _limbBlood;

	private static AccessTools.FieldRef<Limb, ParticleSystem> _limbWaterBlood;

	private static readonly FieldInfo EmissionOwner = AccessTools.Field(typeof(ParticleSystem.EmissionModule), "m_ParticleSystem");

	private const float BarStep = 0.002f;

	private static readonly Dictionary<InvButton, SlotState> Slots = new Dictionary<InvButton, SlotState>(new ByReference<InvButton>());

	private static readonly List<InvButton> GoneSlots = new List<InvButton>();

	private static int _slotPruneAt = 512;

	internal static int SlotPrunes;

	internal static long SlotsSet;

	internal static long SlotsLeft;

	private static InvButton _slot;

	private static AccessTools.FieldRef<InvButton, UITooltip> _slotTooltip;

	private static AccessTools.FieldRef<InvButton, Image> _slotImage;

	private static bool _slotFieldsMissing;

	private static readonly Vector3[] Corners = new Vector3[4];

	private static Transform _slotRoot;

	private static Canvas _slotCanvas;

	private static int _mouseFrame = -1;

	private static Vector2 _mouse;

	private static int _slotLayout;

	private static float _slotScale;

	private const float MouseMargin = 40f;

	private static readonly Dictionary<Container, BagList> Bags = new Dictionary<Container, BagList>(new ByReference<Container>());

	private static Dictionary<string, ItemInfo> _bagInfos;

	private static Container _bagShown;

	private static float _bagShownWeight;

	private static float _bagShownMax;

	private static string _bagShownText;

	internal static bool SlotsOwnCanvas = true;

	private static GameObject _slotsHolder;

	private static bool _slotCanvasWanted;

	private static AltHoverScript _labelsOf;

	private static bool? _labelsShared;

	internal static ConfigEntry<bool> FasterLayerLoading;

	internal static long WorldRefreshes;

	internal static long WorldTilesSet;

	internal static long BurstRefreshes;

	internal static long BurstTilesSet;

	internal static long LiquidFills;

	private static ChunkRow[] _chunkRows;

	private static int[] _rowOrder;

	private static int _burstDepth;

	private static AccessTools.FieldRef<List<Vector2Int>> _fillPos;

	private static AccessTools.FieldRef<int> _floodFillCount;

	private static bool _fillFieldsMissing;

	private static readonly List<Vector2Int> FillCells = new List<Vector2Int>();

	private static ushort[,] _fillBlocks;

	private static byte[,] _fillFluid;

	private static byte[] _fillMarks;

	private static int _fillWidth;

	private static int _fillHeight;

	private static int _fillCount;

	private static int _fillMax;

	private static byte _fillNumber;

	private static bool _filling;

	internal static ConfigEntry<bool> FasterLightDrawing;

	internal static long LightGroupsDrawn;

	internal static long LightGroupsShared;

	internal static bool LightShareCompare;

	internal static readonly List<int> LightSharePairs = new List<int>();

	private const int MostGroups = 64;

	private static Func<object, int, int> _groupLayer;

	private static Func<object, int, uint> _groupStyles;

	private static Func<object, int, uint> _groupLitStyles;

	private static Func<object, int, bool> _groupNormals;

	private static Action<object, int, object, int> _groupCopyTargets;

	private static GlobalColorFn _globalColor;

	private static Func<Light2D, int, bool> _litLayer;

	private static FieldInfo _passData;

	private static PropertyInfo _cullResult;

	private static PropertyInfo _visibleLights;

	private static Array _ownTargets;

	private static bool? _lightShareOk;

	private static object _groups;

	private static int _groupsStart;

	private static int _groupsEnd;

	private static int _groupsDrawn;

	private static int _groupsReleased;

	private static int _lastDrawn;

	private static ulong _sharing;

	private static List<Light2D> _runLights;

	private static bool _runOn;

	private const int NearItemsPerFrame = 12;

	private static readonly List<NearItem> NearItems = new List<NearItem>();

	private static readonly List<KeyValuePair<Item, int>> NewNearItems = new List<KeyValuePair<Item, int>>();

	private static int _nearCursor;

	private static int _nearSwitches;

	private static bool _nearFast;

	private static bool _nearLiquids;

	private static Action<Item> _itemUpdate;

	private static Action<LiquidAffect> _liquidStep;

	internal static long NearItemChecks;

	internal static long NearItemReleases;

	internal static bool NoNearItems;

	internal static ConfigEntry<bool> QuietCleanup;

	internal static ConfigEntry<bool> LineOfSight;

	internal static ConfigEntry<bool> CursorWarmup;

	internal static ConfigEntry<bool> FasterItems;

	internal static ConfigEntry<bool> LessGarbage;

	internal static ConfigEntry<bool> HiddenUi;

	internal static ConfigEntry<bool> FasterSlots;

	internal static ConfigEntry<bool> IdleBuildingsFix;

	internal static ConfigEntry<bool> FasterCraftingList;

	private static Upkeep[] _upkeeps = new Upkeep[0];

	private static Upkeep[] _lateUpkeeps = new Upkeep[0];

	private static List<ConfigEntry<bool>> _stopped;

	private static bool _wasPaused;

	private static bool _wasLoading = true;

	private static bool _wasMenu;

	internal static int QuietCleanups;

	internal static ConfigEntry<KeyCode> CompareKey;

	internal static bool Suspended;

	private static Item _statsItem;

	private static string _statsId;

	private static Dictionary<string, ItemInfo> _statsTable;

	private static ItemInfo _stats;

	private static PointerEventData _pointer;

	private static EventSystem _pointerSystem;

	private static List<List<RaycastResult>> _freeLists = new List<List<RaycastResult>>();

	private static List<List<RaycastResult>> _listsThisFrame = new List<List<RaycastResult>>();

	private static List<List<RaycastResult>> _listsLastFrame = new List<List<RaycastResult>>();

	private static int _listFrame = -1;

	private static bool[] _droneOn;

	private static float[] _droneLevels;

	private static readonly FormattedText DepthText = new FormattedText();

	private static readonly FormattedText RadlineText = new FormattedText();

	private static float[][] _floatArgs = new float[16][];

	private static string[][] _nameArgs = new string[32][];

	private static int _floatSites;

	private static int _nameSites;

	private static readonly string[] Numbers = new string[1024];

	private static readonly Joined[] JoinedTexts = new Joined[8];

	private static int _nextJoined;

	private static readonly List<AnimatorClipInfo> ClipList = new List<AnimatorClipInfo>(4);

	private static readonly AnimatorClipInfo[][] ClipArrays = new AnimatorClipInfo[8][];

	private static readonly Dictionary<int, string> ClipNames = new Dictionary<int, string>();

	private static readonly Dictionary<string, string[]> FormattedNumbers = new Dictionary<string, string[]>();

	private static RaycastHit2D[] _rayBuffer = new RaycastHit2D[32];

	private static RaycastHit2D[][] _raysByCount = new RaycastHit2D[33][];

	private static RaycastHit2D[] _lineBuffer = new RaycastHit2D[32];

	private static RaycastHit2D[][] _linesByCount = new RaycastHit2D[33][];

	private static Collider2D[] _circleBuffer = new Collider2D[64];

	private static Collider2D[][] _circlesByCount = new Collider2D[65][];

	private static readonly Dictionary<int, string> LimbNames = new Dictionary<int, string>();

	private static Image _pendingFillImage;

	private static float _pendingFill;

	private static readonly HashSet<BuildingEntity> IdleBuildings = new HashSet<BuildingEntity>();

	private static readonly List<BuildingEntity> HeldBuildings = new List<BuildingEntity>();

	private static int _nextHeldCheck;

	private static readonly List<(BuildingEntity building, int frame)> PendingBuildings = new List<(BuildingEntity, int)>();

	private static AccessTools.FieldRef<BuildingEntity, Rigidbody2D> _buildingBody;

	private static bool _buildingsIdle;

	private static bool _buildingFieldMissing;

	private static float _nextBuildingPrune;

	internal static long HeldBuildingsWoken;

	internal static long HeldBuildingsWokenLate;

	private static ParticleSystem.Particle[][] _fluidBuffers = new ParticleSystem.Particle[0][];

	private static int[] _fluidCounts = new int[0];

	private static AccessTools.FieldRef<FluidManager, List<ParticleSystem>> _fluidSystems;

	private static bool _fluidSystemsMissing;

	private static bool[] _noVariation = new bool[0];

	private static bool[] _noVariationKnown = new bool[0];

	private static WorldGeneration _noVariationWorld;

	private static readonly Dictionary<int, (string template, int percent, string text)> ScrapEaterTexts = new Dictionary<int, (string, int, string)>();

	private static readonly Dictionary<string, string> DescriptionKeys = new Dictionary<string, string>();

	private static bool _reachShared;

	private static List<Item> _reach;

	private static float[] _distortRolls = new float[0];

	private static char[] _distortPicks = new char[0];

	private static string _distortPicksFrom;

	private static readonly string[] DistortIn = new string[2];

	private static readonly string[] DistortOut = new string[2];

	private static readonly float[] DistortAmount = new float[2];

	private static readonly string[] DistortChars = new string[2];

	private static int _distortNext;

	private static AccessTools.FieldRef<WorldGeneration, ushort[,]> _gridBlocks;

	private static bool _gridMissing;

	private static Vector2[] _rayDirections = new Vector2[0];

	private static int _rayDirectionsFor = int.MinValue;

	private static WorldGeneration _rayLoopCheckedFor;

	private static bool _rayLoopChecked;

	private static bool _rayLoopOurs;

	private static bool _rayLoopTold;

	private static bool _losDrawnHere;

	private static readonly List<Vector2> HitPoints = new List<Vector2>(1024);

	private static readonly List<Vector2> FarPoints = new List<Vector2>(1024);

	private static bool _farPointsKnown;

	private static Vector3[] _maskCorners = new Vector3[0];

	private static int[] _maskTriangles = new int[0];

	private static Vector2[] _maskTexture = new Vector2[0];

	private static Mesh _maskMesh;

	private static int _maskPoints;

	private static int _maskWithTexture = -1;

	private static bool _maskDiffers;

	private static Mesh _maskCompared;

	private const float LosReach = 54f;

	private static int _blockChanges;

	private static MethodBase _changePlaced;

	private static int _losBlockChanges = -1;

	private static Vector2 _losPosition;

	private static int _losRays = -1;

	private static WorldGeneration _losWorld;

	private static bool _losValid;

	private static bool _losRan;

	private static int _losRedrawnAt = -1000;

	private static AccessTools.FieldRef<PlayerCamera, float> _warnTime;

	private static AccessTools.FieldRef<PlayerCamera, Vector2> _warnFrom;

	private static bool _warnMissing;

	internal static int LosComputed;

	internal static int LosSkipped;

	internal static long LosFarChanges;

	private static readonly List<Ingredient> Ingredients = new List<Ingredient>();

	private static readonly List<Item> UsedUp = new List<Item>();

	private static readonly List<Item> Reachable = new List<Item>();

	private static bool _ingredientsPicked;

	private const string QualityOfLifeMod = "comfortsunknown.qol";

	private const float BoxStep = 64f;

	private static readonly HashSet<string> RecipeListMods = new HashSet<string> { "CasualtiesMP", "net.cucorelib", "comfortsunknown.qol" };

	private static List<RecipeEntry> _recipeEntries;

	private static List<GameObject> _recipeEntryBoxes;

	private static PlayerCamera _recipeCamera;

	private static ScrollRect _recipeScroll;

	private static int _recipeBoxesLeft;

	private static float _boxTop;

	private static float _boxBottom;

	private static AccessTools.FieldRef<PlayerCamera, Item> _recipeItemFilter;

	private static AccessTools.FieldRef<PlayerCamera, Recipes.RecipeCategory?> _recipeCategory;

	private static bool _recipeListMissing;

	private static bool _recipeBoxFailed;

	private static bool? _recipeListShared;

	private static Func<Recipe, object> _recipePlans;

	internal static int RecipeBoxesMade;

	private static readonly Comparison<RecipeEntry> RecipeOrder = (RecipeEntry a, RecipeEntry b) =>
	{
		if (a.Can == b.Can)
		{
			if (a.Recipe.INT == b.Recipe.INT)
			{
				return a.Order.CompareTo(b.Order);
			}
			return a.Recipe.INT.CompareTo(b.Recipe.INT);
		}
		return (!a.Can) ? 1 : (-1);
	};

	private static bool _recipeNamesKnown;

	private static Color? _canName;

	private static Color? _cannotName;

	private static PlayerCamera _craftingPrepared;

	private static readonly List<Graphic> RecipePartsQuiet = new List<Graphic>();

	private static readonly HashSet<int> RecipeTextsQuiet = new HashSet<int>();

	private static AccessTools.FieldRef<PlayerCamera, List<GameObject>> _recipeBoxes;

	private static bool _recipeBoxesMissing;

	private static bool _recipePartsWanted;

	private const int RaysPerGroup = 32;

	private const float RayReach = 50f;

	private static SightJob _sight;

	private static AutoResetEvent _sightWake;

	private static bool _sightThreadFailed;

	internal static bool SightAlone;

	internal static long SightAhead;

	internal static long SightAgain;

	internal static long SightHelped;

	private static float _farDistance = 50f;

	private static readonly List<InvButton> SlotPool = new List<InvButton>();

	private static readonly Dictionary<InvButton, int> SlotShapes = new Dictionary<InvButton, int>(new ByReference<InvButton>());

	private static int _slotsUsed;

	private static bool _slotsLeftOn;

	private static Transform _slotPoolOf;

	private static UnityEngine.Object _slotModel;

	private static Vector2 _slotModelSize;

	private static Vector3 _slotModelScale;

	internal static long SlotsMade;

	internal static long SlotsReused;

	internal static bool NoSlotReuse;

	private static bool _othersOnSlots;

	private static string _othersOnSlotsTold;

	private static readonly MethodBase[] SlotMethods = new MethodBase[2]
	{
		AccessTools.Method(typeof(PlayerCamera), "ClearContainer"),
		AccessTools.Method(typeof(PlayerCamera), "RepopulateContainer")
	};

	private static readonly Dictionary<int, TextMeshPro> SpeechTexts = new Dictionary<int, TextMeshPro>();

	internal static int SpeechTextsGone;

	internal static ConfigEntry<bool> FasterTerrain;

	internal static long TerrainAsked;

	internal static long TerrainHanded;

	internal static long TerrainSessions;

	internal static long TerrainDiffer;

	internal static bool TerrainCheckAll = false;

	internal static string TerrainLastSummary = "";

	private const int NoiseRing = 128;

	private const int NoiseMostHelpers = 15;

	private static readonly List<FastNoiseLite> NoiseMade = new List<FastNoiseLite>();

	private static NoiseAhead _noiseAhead;

	private static long _noiseStartedAt;

	private static bool _noiseBroken;

	internal static int EmittersKnown => Emitters.Count;

	internal static int AnimatorsKnown => IdleAnimators.Count;

	private static bool TrapsWatched
	{
		get
		{
			if (!_trapsWatched.HasValue)
			{
				bool flag = false;
				MethodInfo methodInfo = AccessTools.DeclaredMethod(typeof(SpikeStabberScript), "Stab");
				Patches patches = ((methodInfo != null) ? Harmony.GetPatchInfo(methodInfo) : null);
				if (patches != null)
				{
					foreach (Patch prefix in patches.Prefixes)
					{
						if (prefix.PatchMethod.DeclaringType == typeof(TrapGoesOffPatch))
						{
							flag = true;
						}
					}
				}
				_trapsWatched = flag && !Plugin.PatchFailed(typeof(TrapGoesOffPatch));
				if (!_trapsWatched.Value)
				{
					Plugin.Log.LogWarning("Skip idle animations: traps going off can't be seen (game updated?), so traps are left as the game has them.");
				}
			}
			return _trapsWatched.Value;
		}
	}

	internal static int EffectsKnown => Effects.Count;

	internal static int NearItemCount => NearItems.Count;

	internal static int RecipeBoxesLeft => _recipeBoxesLeft;

	internal static int RecipePartsQuietCount => RecipePartsQuiet.Count;

	private static bool ReusingSlots
	{
		get
		{
			if (On(FasterSlots))
			{
				return !NoSlotReuse;
			}
			return false;
		}
	}

	internal static int SpeechTextsKnown => SpeechTexts.Count;

	private static void BindBlockChanges(ConfigFile config)
	{
		FasterBlockChanges = config.Bind("Performance", "FasterBlockChanges", defaultValue: true, "Whenever a block breaks or gets placed, the game sets all 4,096 tiles around it again. This mod only sets the tiles that actually changed.");
		VideoSettings.Toggle(FasterBlockChanges, "Faster block changes", FasterBlockChanges.Description.Description);
	}

	private static bool WorldFields()
	{
		if (_worldChunks != null)
		{
			return true;
		}
		if (_worldFieldsMissing)
		{
			return false;
		}
		try
		{
			_worldBlocks = AccessTools.FieldRefAccess<WorldGeneration, ushort[,]>("worldBlocks");
			_worldChunks = AccessTools.FieldRefAccess<WorldGeneration, Tilemap[,]>("chunks");
			return true;
		}
		catch (Exception ex)
		{
			_worldBlocks = null;
			_worldFieldsMissing = true;
			Plugin.Log.LogWarning("Faster block changes is off: the game's world isn't laid out as it was (game updated?): " + ex.Message);
			return false;
		}
	}

	private static void BindBloodChecks(ConfigFile config)
	{
		IdleBlood = config.Bind("Performance", "IdleBloodChecks", defaultValue: true, "The game checks blood drops every frame even if nothing is bleeding (including your limbs and other creatures). This mod skips those checks while there are no drops.");
		VideoSettings.Toggle(IdleBlood, "Skip idle blood checks", IdleBlood.Description.Description);
		try
		{
			_bleedSystem = AccessTools.FieldRefAccess<BleedParticle, ParticleSystem>("part");
			_bleedBuffer = AccessTools.FieldRefAccess<BleedParticle, ParticleSystem.Particle[]>("particles");
		}
		catch (Exception ex)
		{
			_bleedSystem = null;
			_emittersBroken = true;
			Plugin.Log.LogWarning("Skip idle blood checks: the game's blood drops look different (game updated?), so it's off: " + ex.Message);
			return;
		}
		try
		{
			InstallBloodStep();
		}
		catch (Exception ex2)
		{
			_emittersBroken = true;
			Plugin.Log.LogWarning("Skip idle blood checks: the emitters can't be switched off (" + ex2.Message + "), so each one's own check is skipped instead.");
		}
	}

	private static void InstallBloodStep()
	{
		PlayerLoopSystem currentPlayerLoop = PlayerLoop.GetCurrentPlayerLoop();
		for (int i = 0; i < currentPlayerLoop.subSystemList.Length; i++)
		{
			if (!(currentPlayerLoop.subSystemList[i].type != typeof(Update)))
			{
				List<PlayerLoopSystem> list = currentPlayerLoop.subSystemList[i].subSystemList.ToList();
				int num = list.FindIndex((PlayerLoopSystem s) => s.type == typeof(Update.ScriptRunBehaviourUpdate));
				if (num < 0)
				{
					break;
				}
				list.Insert(num, new PlayerLoopSystem
				{
					type = typeof(BloodChecksStep),
					updateDelegate = BeforeUpdateScripts
				});
				currentPlayerLoop.subSystemList[i].subSystemList = list.ToArray();
				PlayerLoop.SetPlayerLoop(currentPlayerLoop);
				return;
			}
		}
		throw new InvalidOperationException("the engine's script step wasn't found");
	}

	private static void BeforeUpdateScripts()
	{
		if (Emitters.Count == 0 || _emittersBroken)
		{
			return;
		}
		long timestamp = Stopwatch.GetTimestamp();
		try
		{
			SwitchEmitters();
		}
		catch (Exception arg)
		{
			_emittersBroken = true;
			Plugin.Log.LogError($"Skip idle blood checks failed to switch the emitters, so each one's own check is skipped instead now: {arg}");
			foreach (Emitter emitter in Emitters)
			{
				try
				{
					if (emitter.Off && emitter.Script != null)
					{
						emitter.Script.enabled = true;
					}
				}
				catch
				{
				}
			}
			Emitters.Clear();
			EmittersOff = 0;
		}
		PerformanceOverlay.AddModTime(Stopwatch.GetTimestamp() - timestamp);
	}

	private static void SwitchEmitters()
	{
		bool flag = On(IdleBlood) && EmittersMaySwitch();
		if (!flag && EmittersOff == 0)
		{
			for (int num = Mathf.Min(Emitters.Count, 4); num > 0; num--)
			{
				if (_nextEmitterCheck >= Emitters.Count)
				{
					_nextEmitterCheck = 0;
				}
				Emitter emitter = Emitters[_nextEmitterCheck];
				if (emitter.System == null || emitter.Script == null)
				{
					DropEmitter(_nextEmitterCheck);
				}
				else
				{
					_nextEmitterCheck++;
				}
			}
			return;
		}
		int num2 = 0;
		for (int num3 = Emitters.Count - 1; num3 >= 0; num3--)
		{
			Emitter emitter2 = Emitters[num3];
			BleedParticle script = emitter2.Script;
			if (emitter2.System == null || script == null)
			{
				if (emitter2.Off && script != null)
				{
					script.enabled = true;
				}
				DropEmitter(num3);
			}
			else
			{
				bool flag2 = flag && emitter2.System.particleCount == 0;
				if (emitter2.Off)
				{
					if (flag2)
					{
						num2++;
					}
					else
					{
						emitter2.Off = false;
						script.enabled = true;
					}
				}
				else if (flag2 && script.enabled)
				{
					script.enabled = false;
					emitter2.Off = true;
					num2++;
				}
			}
		}
		EmittersOff = num2;
		EmitterFramesOff += num2;
	}

	private static void DropEmitter(int index)
	{
		Emitters[index] = Emitters[Emitters.Count - 1];
		Emitters.RemoveAt(Emitters.Count - 1);
	}

	private static bool EmittersMaySwitch()
	{
		if (OtherMods.PerFrameHooks(typeof(BleedParticle), out var who) != OtherMods.Hooks.Other)
		{
			return true;
		}
		if (!_emittersToldOther)
		{
			_emittersToldOther = true;
			Plugin.Log.LogInfo("Skip idle blood checks: the blood emitters stay on, since another mod (" + who + ") runs code in their per-frame update; each one's own check is still skipped while it has no drops.");
		}
		return false;
	}

	private static bool BlockCopyWorks()
	{
		if (_blockCopy != 0)
		{
			return _blockCopy > 0;
		}
		try
		{
			ushort[,] array = new ushort[3, 7];
			for (int i = 0; i < 3; i++)
			{
				for (int j = 0; j < 7; j++)
				{
					array[i, j] = (ushort)(i * 100 + j + 1);
				}
			}
			ulong[] array2 = new ulong[2];
			Buffer.BlockCopy(array, 18, array2, 8, 8);
			_blockCopy = ((array2[0] == 0L && array2[1] == 29836798509711463L) ? 1 : (-1));
		}
		catch (Exception)
		{
			_blockCopy = -1;
		}
		if (_blockCopy < 0)
		{
			Plugin.Log.LogInfo("Faster layer loading reads the world's blocks one at a time here.");
		}
		return _blockCopy > 0;
	}

	private static void ReadChunkBlocks(ushort[,] blocks, int x0, int y0, int size, ulong[] dest)
	{
		if (BlockCopyWorks())
		{
			int length = blocks.GetLength(1);
			int num = size * 2;
			for (int i = 0; i < size; i++)
			{
				Buffer.BlockCopy(blocks, ((x0 + i) * length + y0) * 2, dest, i * num, num);
			}
			return;
		}
		int num2 = 0;
		for (int j = 0; j < size; j++)
		{
			for (int k = 0; k < size; k += 4)
			{
				dest[num2++] = blocks[x0 + j, y0 + k] | ((ulong)blocks[x0 + j, y0 + k + 1] << 16) | ((ulong)blocks[x0 + j, y0 + k + 2] << 32) | ((ulong)blocks[x0 + j, y0 + k + 3] << 48);
			}
		}
	}

	private static int BlockAt(ulong[] packed, int cell)
	{
		return (ushort)(packed[cell >> 2] >> ((cell & 3) << 4));
	}

	private static void ForgetChunkNotes()
	{
		if (_chunkNotes == null)
		{
			return;
		}
		ChunkNote[,] chunkNotes = _chunkNotes;
		foreach (ChunkNote chunkNote in chunkNotes)
		{
			if (chunkNote != null)
			{
				chunkNote.Map = null;
			}
		}
	}

	private static void ForgetChunk(Vector2Int chunk)
	{
		if (_chunkNotes != null && (uint)chunk.x < (uint)_chunkNotes.GetLength(0) && (uint)chunk.y < (uint)_chunkNotes.GetLength(1))
		{
			ChunkNote chunkNote = _chunkNotes[chunk.x, chunk.y];
			if (chunkNote != null)
			{
				chunkNote.Map = null;
			}
		}
	}

	private static void KnowWorld(WorldGeneration world, Tilemap[,] chunks, TileBase[] tiles)
	{
		if (_noteChunks != chunks)
		{
			_noteChunks = chunks;
			int length = chunks.GetLength(0);
			int length2 = chunks.GetLength(1);
			if (_chunkNotes == null || _chunkNotes.GetLength(0) != length || _chunkNotes.GetLength(1) != length2)
			{
				_chunkNotes = new ChunkNote[length, length2];
			}
			else
			{
				ForgetChunkNotes();
			}
		}
		bool flag = _tileKinds != null && _tileKinds.Length == tiles.Length && (object)_tileKindsWorld == world;
		int num = 0;
		while (flag && num < tiles.Length)
		{
			flag = (object)_tileKinds[num].Tile == tiles[num];
			num++;
		}
		if (flag)
		{
			return;
		}
		ForgetChunkNotes();
		_tileKindsWorld = world;
		_tileKinds = new TileKind[tiles.Length];
		_tilesPlain = true;
		for (int i = 0; i < tiles.Length; i++)
		{
			TileKind tileKind = new TileKind
			{
				Tile = tiles[i],
				Color = Color.white,
				Own = Matrix4x4.identity
			};
			if (tiles[i] is Tile tile && tile.GetType() == typeof(Tile))
			{
				tileKind.Color = tile.color;
				tileKind.Own = tile.transform;
			}
			else if ((object)tiles[i] != null)
			{
				_tilesPlain = false;
			}
			_tileKinds[i] = tileKind;
		}
	}

	private static void MakeChunkBuffers(int cells)
	{
		if (_chunkTiles == null || _chunkTiles.Length != cells)
		{
			_chunkTiles = new TileBase[cells];
			_chunkChanges = new int[cells];
			_chunkNow = new ulong[cells / 4];
		}
	}

	private static int RefreshChunkTiles(WorldGeneration world, Vector2Int chunk, Tilemap[,] chunks, ushort[,] blocks, TileBase[] tiles)
	{
		int cHUNKSIZE = WorldGeneration.CHUNKSIZE;
		int hALFCHUNKSIZE = world.HALFCHUNKSIZE;
		int num = cHUNKSIZE * cHUNKSIZE;
		int num2 = chunk.x * cHUNKSIZE;
		int num3 = chunk.y * cHUNKSIZE;
		Tilemap tilemap = chunks[chunk.x, chunk.y];
		if ((UnityEngine.Object)(object)tilemap == null || cHUNKSIZE <= 0 || cHUNKSIZE % 4 != 0 || num2 + cHUNKSIZE > blocks.GetLength(0) || num3 + cHUNKSIZE > blocks.GetLength(1) || (long)blocks.Length * 2L > int.MaxValue)
		{
			return -1;
		}
		MakeChunkBuffers(num);
		KnowWorld(world, chunks, tiles);
		ReadChunkBlocks(blocks, num2, num3, cHUNKSIZE, _chunkNow);
		ulong[] chunkNow = _chunkNow;
		ChunkNote chunkNote = _chunkNotes[chunk.x, chunk.y];
		int num4 = 0;
		int num5 = tiles.Length;
		if (chunkNote != null && chunkNote.Map == tilemap && world.generatingWorld)
		{
			ulong[] blocks2 = chunkNote.Blocks;
			for (int i = 0; i < chunkNow.Length; i++)
			{
				ulong num6 = chunkNow[i];
				ulong num7 = blocks2[i];
				if (num6 == num7)
				{
					continue;
				}
				for (int j = 0; j < 4; j++)
				{
					int num8 = (ushort)(num6 >> (j << 4));
					int num9 = (ushort)(num7 >> (j << 4));
					if (num8 != num9)
					{
						if (num8 >= num5)
						{
							return -1;
						}
						if ((object)tiles[num8] != tiles[num9])
						{
							_chunkChanges[num4++] = (((object)tiles[num9] == null) ? (i * 4 + j) : ((i * 4 + j) | 0x40000000));
						}
					}
				}
			}
		}
		else
		{
			if (tilemap.GetTilesBlockNonAlloc(new BoundsInt(-hALFCHUNKSIZE, -hALFCHUNKSIZE, 0, cHUNKSIZE, cHUNKSIZE, 1), _chunkTiles) != num)
			{
				return -1;
			}
			num4 = CompareChunk(chunkNow, _chunkTiles, tiles, cHUNKSIZE, _chunkChanges);
			if (num4 < 0)
			{
				return -1;
			}
			if (chunkNote == null)
			{
				ChunkNote[,] chunkNotes = _chunkNotes;
				int x = chunk.x;
				int y = chunk.y;
				ChunkNote chunkNote2 = new ChunkNote
				{
					Blocks = new ulong[chunkNow.Length]
				};
				chunkNote = chunkNote2;
				chunkNotes[x, y] = chunkNote2;
			}
		}
		chunkNote.Map = null;
		if (num4 > 0)
		{
			SetChunkTiles(tilemap, chunkNow, _chunkChanges, num4, cHUNKSIZE, hALFCHUNKSIZE);
		}
		_chunkNow = chunkNote.Blocks;
		chunkNote.Blocks = chunkNow;
		chunkNote.Map = tilemap;
		return num4;
	}

	private static int CompareChunk(ulong[] now, TileBase[] held, TileBase[] tiles, int size, int[] changed)
	{
		int result = 0;
		int num = tiles.Length;
		int num2 = 0;
		for (int i = 0; i < size; i++)
		{
			int num3 = 0;
			while (num3 < size)
			{
				int num4 = BlockAt(now, num2);
				if (num4 >= num)
				{
					return -1;
				}
				TileBase tileBase = held[i + num3 * size];
				if ((object)tileBase != tiles[num4])
				{
					changed[result++] = (((object)tileBase == null) ? num2 : (num2 | 0x40000000));
				}
				num3++;
				num2++;
			}
		}
		return result;
	}

	private static void SetChunkTiles(Tilemap map, ulong[] now, int[] cells, int count, int size, int half)
	{
		int i = 0;
		if (_tilesPlain)
		{
			TileChangeData[][] tileBatches = TileBatches;
			foreach (TileChangeData[] array in tileBatches)
			{
				for (; count - i >= array.Length; i += array.Length)
				{
					for (int k = 0; k < array.Length; k++)
					{
						array[k] = TileFor(map, cells[i + k], now, size, half);
					}
					map.SetTiles(array, ignoreLockFlags: true);
				}
			}
		}
		for (; i < count; i++)
		{
			int num = cells[i] & -1073741825;
			ref TileKind reference = ref _tileKinds[BlockAt(now, num)];
			Vector3Int position = new Vector3Int(num / size - half, num % size - half, 0);
			map.SetTile(position, reference.Tile);
		}
	}

	private static TileChangeData TileFor(Tilemap map, int change, ulong[] now, int size, int half)
	{
		int num = change & -1073741825;
		ref TileKind reference = ref _tileKinds[BlockAt(now, num)];
		Vector3Int position = new Vector3Int(num / size - half, num % size - half, 0);
		Matrix4x4 transform = (((change & 0x40000000) != 0 && (object)reference.Tile != null) ? map.GetTransformMatrix(position) : reference.Own);
		return new TileChangeData(position, reference.Tile, reference.Color, transform);
	}

	private static void BindGravityChecks(ConfigFile config)
	{
		FasterGravity = config.Bind("Performance", "FasterGravityCrystals", defaultValue: true, "Deeper down, crystals that pull or push look for everything around them every frame, which is slow. This mod skips that search while nothing that can move is close enough, because the crystal would only find things that can't move, and it leaves those alone.");
		VideoSettings.Toggle(FasterGravity, "Faster gravity crystals", FasterGravity.Description.Description);
	}

	private static void UpdateGravityChecks()
	{
		if (_gravityTracking)
		{
			WorldGeneration world = WorldGeneration.world;
			if (world == null || world.generatingWorld || !world.worldExists || !On(FasterGravity) || TogetherMod.Active)
			{
				StopTracking();
			}
			else if (_gravityTrusted && Time.unscaledTime >= _nextRecount)
			{
				Recount();
			}
		}
	}

	internal static bool NothingMovesNear(Vector2 point, float radius)
	{
		if (!On(FasterGravity) || TogetherMod.Active || Physics2D.autoSyncTransforms || !BodyHooksOk())
		{
			return false;
		}
		WorldGeneration world = WorldGeneration.world;
		if (world == null || world.generatingWorld || !world.worldExists)
		{
			return false;
		}
		if (!_gravityTracking)
		{
			StartTracking(world);
		}
		if (!_gravityTrusted)
		{
			return false;
		}
		if (_gravityGridFrame != Time.frameCount || FarUpdates.ChunkSwitches != _gravitySwitchesSeen || Time.timeScale != _gravitySpeed)
		{
			BuildGrid();
		}
		GravityAsked++;
		float num = radius + 32f;
		int num2 = CellX(point.x - num);
		int num3 = CellX(point.x + num);
		int num4 = CellY(point.y - num);
		int num5 = CellY(point.y + num);
		for (int i = num4; i <= num5; i++)
		{
			for (int j = num2; j <= num3; j++)
			{
				for (int num6 = _gravityCells[j + i * _gravityCellsX]; num6 >= 0; num6 = TrackedBodies[num6].Next)
				{
					if (MightBeFound(TrackedBodies[num6], point, radius))
					{
						return false;
					}
				}
			}
		}
		for (int k = 0; k < WideBodies.Count; k++)
		{
			if (MightBeFound(WideBodies[k], point, radius))
			{
				return false;
			}
		}
		GravitySkipped++;
		return true;
	}

	private static bool MightBeFound(TrackedBody b, Vector2 point, float radius)
	{
		if (b.PlacedIn && b.Reach >= 0f)
		{
			float num = radius + b.Reach + 2f + 4f;
			if ((b.PlacedAt - point).sqrMagnitude > num * num)
			{
				GravityFarWithoutAsking++;
				return false;
			}
		}
		Rigidbody2D body = b.Body;
		if (body == null || !body.simulated || !b.Go.activeInHierarchy)
		{
			return false;
		}
		if (body.bodyType != RigidbodyType2D.Dynamic)
		{
			return false;
		}
		float sqrMagnitude = (body.position - point).sqrMagnitude;
		if (b.Reach >= 0f)
		{
			float num2 = radius + b.Reach + 2f + 4f;
			if (sqrMagnitude > num2 * num2)
			{
				return false;
			}
		}
		float num3 = radius + MeasureReach(b) + 2f;
		return sqrMagnitude <= num3 * num3;
	}

	private static float MeasureReach(TrackedBody b)
	{
		Rigidbody2D body = b.Body;
		Vector2 position = body.position;
		float num = 0f;
		int attachedColliders = body.GetAttachedColliders(BodyColliders);
		for (int i = 0; i < attachedColliders; i++)
		{
			Collider2D collider2D = BodyColliders[i];
			if (!(collider2D == null))
			{
				Bounds bounds = collider2D.bounds;
				float num2 = Mathf.Max(Mathf.Abs(bounds.min.x - position.x), Mathf.Abs(bounds.max.x - position.x));
				float num3 = Mathf.Max(Mathf.Abs(bounds.min.y - position.y), Mathf.Abs(bounds.max.y - position.y));
				num = Mathf.Max(num, Mathf.Sqrt(num2 * num2 + num3 * num3));
			}
		}
		BodyColliders.Clear();
		if (num > b.Reach)
		{
			b.Reach = num;
		}
		return b.Reach;
	}

	private static int CellX(float x)
	{
		return Mathf.Clamp((int)((x - _gravityLeft) / 16f), 0, _gravityCellsX - 1);
	}

	private static int CellY(float y)
	{
		return Mathf.Clamp((int)((y - _gravityBottom) / 16f), 0, _gravityCellsY - 1);
	}

	private static void StartTracking(WorldGeneration world)
	{
		StopTracking();
		_gravityTracking = true;
		_gravityTrusted = true;
		_gravityParkingTrusted = true;
		_gravitySwitchesSeen = -1;
		_gravitySpeed = -1f;
		_gravityLeft = 0f - (float)world.halfWidth - 16f;
		_gravityBottom = 0f - (float)world.halfHeight - 16f;
		_gravityCellsX = Mathf.Max(1, (int)((float)world.width / 16f) + 3);
		_gravityCellsY = Mathf.Max(1, (int)((float)world.height / 16f) + 3);
		if (_gravityCells.Length != _gravityCellsX * _gravityCellsY)
		{
			_gravityCells = new int[_gravityCellsX * _gravityCellsY];
		}
		Rigidbody2D[] array = UnityEngine.Object.FindObjectsOfType<Rigidbody2D>(includeInactive: true);
		for (int i = 0; i < array.Length; i++)
		{
			Track(array[i]);
		}
		_nextRecount = Time.unscaledTime + 2f;
	}

	private static void StopTracking()
	{
		_gravityTracking = false;
		TrackedBodies.Clear();
		KnownBodies.Clear();
		WideBodies.Clear();
		GravityParked = 0;
		_gravityGridFrame = -1;
	}

	private static void Track(Rigidbody2D body)
	{
		if (body == null || KnownBodies.ContainsKey(body))
		{
			return;
		}
		if (body.GetComponent<ChunkScript>() != null)
		{
			KnownBodies[body] = null;
			return;
		}
		TrackedBody trackedBody = new TrackedBody
		{
			Body = body,
			T = body.transform,
			Go = body.gameObject,
			Index = TrackedBodies.Count,
			Item = body.GetComponent<Item>(),
			Building = body.GetComponent<BuildingEntity>()
		};
		KnownBodies[body] = trackedBody;
		TrackedBodies.Add(trackedBody);
		if (_gravityGridFrame == Time.frameCount)
		{
			AddToGrid(trackedBody, trackedBody.Index, mayPark: false);
		}
	}

	internal static void Made(UnityEngine.Object made)
	{
		if (!_gravityTracking || (object)made == null)
		{
			return;
		}
		if (made is Rigidbody2D body)
		{
			Track(body);
			return;
		}
		GameObject gameObject = made as GameObject;
		if ((object)gameObject == null && made is Component component)
		{
			gameObject = component.gameObject;
		}
		if (!(gameObject == null))
		{
			gameObject.GetComponentsInChildren(includeInactive: true, MadeBodies);
			for (int i = 0; i < MadeBodies.Count; i++)
			{
				Track(MadeBodies[i]);
			}
			MadeBodies.Clear();
		}
	}

	private static void BuildGrid()
	{
		_gravityGridFrame = Time.frameCount;
		for (int num = TrackedBodies.Count - 1; num >= 0; num--)
		{
			TrackedBody trackedBody = TrackedBodies[num];
			if (!(trackedBody.Body != null))
			{
				KnownBodies.Remove(trackedBody.Body);
				if (trackedBody.Parked)
				{
					GravityParked--;
				}
				int index = TrackedBodies.Count - 1;
				TrackedBodies[num] = TrackedBodies[index];
				TrackedBodies[num].Index = num;
				TrackedBodies.RemoveAt(index);
			}
		}
		bool flag = MayPark();
		for (int i = 0; i < _gravityCells.Length; i++)
		{
			_gravityCells[i] = -1;
		}
		WideBodies.Clear();
		for (int j = 0; j < 16; j++)
		{
			if (TrackedBodies.Count <= 0)
			{
				break;
			}
			if (_reachCursor >= TrackedBodies.Count)
			{
				_reachCursor = 0;
			}
			TrackedBody trackedBody2 = TrackedBodies[_reachCursor++];
			if (!trackedBody2.Parked && trackedBody2.Body.simulated && trackedBody2.Go.activeInHierarchy)
			{
				MeasureReach(trackedBody2);
			}
		}
		for (int k = 0; k < TrackedBodies.Count; k++)
		{
			TrackedBody trackedBody3 = TrackedBodies[k];
			if (trackedBody3.Parked)
			{
				if (flag)
				{
					continue;
				}
				trackedBody3.Parked = false;
				GravityParked--;
			}
			AddToGrid(trackedBody3, k, flag);
		}
	}

	private static void AddToGrid(TrackedBody b, int index, bool mayPark)
	{
		Rigidbody2D body = b.Body;
		bool simulated = body.simulated;
		bool activeInHierarchy = b.Go.activeInHierarchy;
		Vector2 vector;
		if ((mayPark & activeInHierarchy) && HeldStill(b, simulated))
		{
			vector = b.T.position;
			int num = GravityChunkOf(vector);
			if (num >= 0 && !_gravityDrawn[num])
			{
				b.Parked = true;
				GravityParked++;
				return;
			}
			if (simulated)
			{
				vector = body.position;
			}
		}
		else
		{
			vector = ((simulated & activeInHierarchy) ? body.position : ((Vector2)b.T.position));
		}
		b.PlacedAt = vector;
		b.PlacedIn = simulated & activeInHierarchy;
		if (b.Reach > 24f)
		{
			WideBodies.Add(b);
			return;
		}
		int num2 = CellX(vector.x) + CellY(vector.y) * _gravityCellsX;
		b.Next = _gravityCells[num2];
		_gravityCells[num2] = index;
	}

	private static bool HeldStill(TrackedBody b, bool simulated)
	{
		if ((object)b.Item != null)
		{
			if (!simulated && b.Item != null)
			{
				return (object)b.Item.rb == b.Body;
			}
			return false;
		}
		if ((object)b.Building == null || _gravityBuildingBodyMissing || b.Building == null)
		{
			return false;
		}
		if (_gravityBuildingBody == null)
		{
			try
			{
				_gravityBuildingBody = AccessTools.FieldRefAccess<BuildingEntity, Rigidbody2D>("rb");
			}
			catch
			{
				_gravityBuildingBodyMissing = true;
				return false;
			}
		}
		if ((object)_gravityBuildingBody(b.Building) == b.Body && !b.Building.ignoreBodyOptimize)
		{
			return b.Body.bodyType == RigidbodyType2D.Static;
		}
		return false;
	}

	private static int GravityChunkOf(Vector2 position)
	{
		WorldGeneration world = WorldGeneration.world;
		Vector2Int vector2Int = world.BlockToChunkPos(world.WorldToBlockPos(position));
		int num = vector2Int.x * world.renderChunks.GetLength(1) + vector2Int.y;
		if (num < 0 || num >= _gravityDrawn.Length)
		{
			return -1;
		}
		return num;
	}

	private static bool MayPark()
	{
		int frameCount = Time.frameCount;
		float timeScale = Time.timeScale;
		if (timeScale != _gravitySpeed)
		{
			_gravitySpeed = timeScale;
			_gravityUnsettledUntil = frameCount + 3;
		}
		TilemapRenderer[,] renderChunks = WorldGeneration.world.renderChunks;
		if (renderChunks == null)
		{
			_gravitySwitchesSeen = FarUpdates.ChunkSwitches;
			return false;
		}
		int length = renderChunks.GetLength(1);
		int num = renderChunks.GetLength(0) * length;
		if (_gravityDrawn.Length != num)
		{
			_gravityDrawn = new bool[num];
			_gravitySwitchesSeen = -1;
		}
		int chunkSwitches = FarUpdates.ChunkSwitches;
		if (chunkSwitches != _gravitySwitchesSeen)
		{
			bool flag = _gravitySwitchesSeen < 0 || chunkSwitches - _gravitySwitchesSeen > 1;
			_gravitySwitchesSeen = chunkSwitches;
			for (int i = 0; i < num; i++)
			{
				bool flag2 = ReadDrawn(renderChunks, length, i);
				if (flag2 != _gravityDrawn[i])
				{
					_gravityDrawn[i] = flag2;
					flag = true;
				}
			}
			if (flag)
			{
				_gravityUnsettledUntil = frameCount + 3;
			}
		}
		else
		{
			for (int j = 0; j < 16; j++)
			{
				if (num <= 0)
				{
					break;
				}
				if (_gravityChunkCursor >= num)
				{
					_gravityChunkCursor = 0;
				}
				int num2 = _gravityChunkCursor++;
				bool flag3 = ReadDrawn(renderChunks, length, num2);
				if (flag3 != _gravityDrawn[num2])
				{
					_gravityDrawn[num2] = flag3;
					_gravityUnsettledUntil = frameCount + 3;
				}
			}
		}
		if (frameCount >= _gravityUnsettledUntil && _gravityParkingTrusted && FarUpdates.ChunksWatched)
		{
			return ReleasesWatched();
		}
		return false;
	}

	private static bool ReadDrawn(TilemapRenderer[,] renderers, int height, int i)
	{
		TilemapRenderer tilemapRenderer = renderers[i / height, i % height];
		if (!(tilemapRenderer == null))
		{
			return tilemapRenderer.enabled;
		}
		return true;
	}

	private static void Unpark(Rigidbody2D body)
	{
		if (GravityParked != 0 && (object)body != null && KnownBodies.TryGetValue(body, out var value) && value != null && value.Parked && !(value.Body == null))
		{
			value.Parked = false;
			GravityParked--;
			if (_gravityGridFrame == Time.frameCount)
			{
				AddToGrid(value, value.Index, mayPark: false);
			}
		}
	}

	private static void UnparkAll(Component c)
	{
		if (GravityParked != 0 && (object)c != null && !(c == null))
		{
			c.GetComponentsInChildren(includeInactive: true, ReleasedBodies);
			for (int i = 0; i < ReleasedBodies.Count; i++)
			{
				Unpark(ReleasedBodies[i]);
			}
			ReleasedBodies.Clear();
			Rigidbody2D componentInParent = c.GetComponentInParent<Rigidbody2D>();
			if (componentInParent != null)
			{
				Unpark(componentInParent);
			}
		}
	}

	private static void Recount()
	{
		_nextRecount = Time.unscaledTime + 2f;
		GravityRecounts++;
		string text = null;
		int num = 0;
		Rigidbody2D[] array = UnityEngine.Object.FindObjectsOfType<Rigidbody2D>(includeInactive: true);
		foreach (Rigidbody2D rigidbody2D in array)
		{
			if (!KnownBodies.ContainsKey(rigidbody2D))
			{
				num++;
				if (text == null)
				{
					text = rigidbody2D.name;
				}
			}
		}
		if (num > 0)
		{
			GravityUnseen += num;
			_gravityTrusted = false;
			Plugin.Log.LogWarning($"Faster gravity crystals: {num} physics bodies turned up that weren't seen being made (the first: " + "'" + text + "'), so on this layer every crystal's check is made again.");
		}
		else
		{
			if (GravityParked == 0 || !_gravityParkingTrusted || FarUpdates.ChunkSwitches != _gravitySwitchesSeen || Time.timeScale != _gravitySpeed)
			{
				return;
			}
			int num2 = 0;
			text = null;
			foreach (TrackedBody trackedBody in TrackedBodies)
			{
				if (!trackedBody.Parked || trackedBody.Body == null || !trackedBody.Go.activeInHierarchy)
				{
					continue;
				}
				if (HeldStill(trackedBody, trackedBody.Body.simulated))
				{
					int num3 = GravityChunkOf(trackedBody.T.position);
					if (num3 >= 0 && !_gravityDrawn[num3])
					{
						continue;
					}
				}
				num2++;
				if (text == null)
				{
					text = trackedBody.Body.name;
				}
			}
			if (num2 != 0)
			{
				GravityParkedWrong += num2;
				_gravityParkingTrusted = false;
				Plugin.Log.LogWarning($"Faster gravity crystals: {num2} physics bodies held still far away were set going some way it doesn't watch (the first: " + "'" + text + "'), so on this layer every body is read again each frame.");
			}
		}
	}

	private static bool BodyHooksOk()
	{
		if (_bodyHooksOk.HasValue)
		{
			return _bodyHooksOk.Value;
		}
		int num = 0;
		int num2 = 0;
		foreach (MethodBase item in BodyMadePatch.Targets())
		{
			num++;
			if (Patched(item, typeof(BodyMadePatch)))
			{
				num2++;
			}
		}
		_bodyHooksOk = num > 0 && num2 == num;
		if (!_bodyHooksOk.Value)
		{
			Plugin.Log.LogWarning($"Faster gravity crystals is off: only {num2} of the {num} ways of making things could be watched.");
		}
		return _bodyHooksOk.Value;
	}

	private static bool ReleasesWatched()
	{
		if (_releasesWatched.HasValue)
		{
			return _releasesWatched.Value;
		}
		bool flag = ItemReleases().All((MethodBase m) => Patched(m, typeof(ItemReleasePatch))) && Patched(GravityFind(typeof(Container), "UnloadAllItems"), typeof(UnloadAllPatch)) && BodyReleases().All((MethodBase m) => Patched(m, typeof(BodyReleasePatch))) && Patched(GravityFind(typeof(FanTrap), "OnWillRenderObject"), typeof(FanLoosePatch));
		_releasesWatched = flag;
		if (!flag)
		{
			Plugin.Log.LogWarning("Faster gravity crystals: what sets a still body going isn't where it was (game updated?), so every body is read each frame.");
		}
		return flag;
	}

	private static bool Patched(MethodBase m, Type by)
	{
		if (m == null)
		{
			return false;
		}
		Patches patchInfo = Harmony.GetPatchInfo(m);
		if (patchInfo == null)
		{
			return false;
		}
		foreach (Patch postfix in patchInfo.Postfixes)
		{
			if (postfix.owner == "comfortsunknown.performance" && postfix.PatchMethod.DeclaringType == by)
			{
				return true;
			}
		}
		return false;
	}

	private static MethodBase GravityFind(Type type, string name, params Type[] parameters)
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

	private static IEnumerable<MethodBase> ItemReleases()
	{
		yield return GravityFind(typeof(Body), "DropItem", typeof(Item));
		yield return GravityFind(typeof(Body), "DropWearable", typeof(Item));
		yield return GravityFind(typeof(Container), "UnloadItem");
	}

	private static IEnumerable<MethodBase> BodyReleases()
	{
		yield return GravityFind(typeof(StalactiteDropper), "Drop");
		yield return GravityFind(typeof(LaserDroneScript), "Open");
	}

	private static int ShownCondition(float condition)
	{
		Color color = PlayerCamera.main.itemConditionGradient.Evaluate(condition);
		int num = Mathf.Clamp(Mathf.RoundToInt(color.r * 255f), 0, 255);
		int num2 = Mathf.Clamp(Mathf.RoundToInt(color.g * 255f), 0, 255);
		int num3 = Mathf.Clamp(Mathf.RoundToInt(color.b * 255f), 0, 255);
		int num4;
		int num5;
		if (condition < 0.01f)
		{
			num4 = ((condition > 0f) ? 1 : 0);
			if (num4 != 0)
			{
				num5 = 127;
				goto IL_008c;
			}
		}
		else
		{
			num4 = 0;
		}
		num5 = Mathf.FloorToInt(condition * 100f);
		goto IL_008c;
		IL_008c:
		int num6 = num5;
		if (num4 == 0 && (num6 < 0 || num6 >= 127))
		{
			return -1;
		}
		return (num6 << 24) | (num << 16) | (num2 << 8) | num3;
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static BlockInfo HoverInfo(WorldGeneration world, ushort block)
	{
		if (!On(LessGarbage))
		{
			return world.GetBlockInfo(block);
		}
		if (_hoverInfo == null || block != _hoverBlock || (object)world != _hoverWorld || Locale.currentLang != _hoverLanguage || Time.frameCount - _hoverAskedAt >= 100)
		{
			_hoverInfo = world.GetBlockInfo(block);
			_hoverBlock = block;
			_hoverWorld = world;
			_hoverLanguage = Locale.currentLang;
			_hoverAskedAt = Time.frameCount;
		}
		return _hoverInfo;
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static BlockDamage HoverDamage(WorldGeneration world, Vector2Int at)
	{
		if (!On(LessGarbage))
		{
			return world.GetBlockDamage(at);
		}
		List<BlockDamage> blockDamages = world.blockDamages;
		for (int i = 0; i < blockDamages.Count; i++)
		{
			if (blockDamages[i].pos == at)
			{
				return blockDamages[i];
			}
		}
		return null;
	}

	private static void BindIdleAnimations(ConfigFile config)
	{
		IdleAnimations = config.Bind("Performance", "IdleAnimations", defaultValue: true, "The game animates every trap that stabs and every climbing rope every frame, even when the trap hasn't gone off and the rope has already unrolled. This mod skips those until they move.");
		VideoSettings.Toggle(IdleAnimations, "Skip idle animations", IdleAnimations.Description.Description);
	}

	private static void UpdateIdleAnimations()
	{
		if (IdleAnimators.Count == 0)
		{
			return;
		}
		if (!On(IdleAnimations))
		{
			if (AnimatorsOff > 0)
			{
				WakeAnimators();
			}
			ForgetGoneAnimators();
			return;
		}
		for (int i = 0; i < 8; i++)
		{
			if (IdleAnimators.Count <= 0)
			{
				break;
			}
			if (_nextAnimator >= IdleAnimators.Count)
			{
				_nextAnimator = 0;
			}
			IdleAnimator idleAnimator = IdleAnimators[_nextAnimator];
			if (idleAnimator.Animator == null)
			{
				ForgetAnimator(_nextAnimator);
				continue;
			}
			_nextAnimator++;
			if (!idleAnimator.Off && idleAnimator.Animator.isActiveAndEnabled && NothingMovesIn(idleAnimator) && (AnimatorsLeftAlone.Count <= 0 || !AnimatorsLeftAlone.Contains(idleAnimator.Animator)))
			{
				idleAnimator.Animator.enabled = false;
				idleAnimator.Off = true;
				AnimatorsOff++;
			}
		}
	}

	private static bool NothingMovesIn(IdleAnimator a)
	{
		Animator animator = a.Animator;
		if (Time.frameCount - a.KnownSince < 3 || !animator.isInitialized)
		{
			return false;
		}
		if (animator.layerCount != 1 || animator.parameterCount != 0 || animator.IsInTransition(0))
		{
			return false;
		}
		int currentAnimatorClipInfoCount = animator.GetCurrentAnimatorClipInfoCount(0);
		if (a.Trap != null)
		{
			if (currentAnimatorClipInfoCount != 0)
			{
				return false;
			}
		}
		else
		{
			AnimatorStateInfo currentAnimatorStateInfo = animator.GetCurrentAnimatorStateInfo(0);
			if (currentAnimatorClipInfoCount != 1 || currentAnimatorStateInfo.loop || currentAnimatorStateInfo.normalizedTime < 1f)
			{
				return false;
			}
		}
		RuntimeAnimatorController runtimeAnimatorController = animator.runtimeAnimatorController;
		if (runtimeAnimatorController != null)
		{
			return runtimeAnimatorController.name == ((a.Trap != null) ? "SpikeStabber" : "climbingropeextended");
		}
		return false;
	}

	private static void WakeAnimators()
	{
		foreach (IdleAnimator idleAnimator in IdleAnimators)
		{
			if (idleAnimator.Off)
			{
				idleAnimator.Off = false;
				if (idleAnimator.Animator != null)
				{
					idleAnimator.Animator.enabled = true;
				}
			}
		}
		AnimatorsOff = 0;
	}

	private static void ForgetAnimators()
	{
		WakeAnimators();
		IdleAnimators.Clear();
		TrapAnimators.Clear();
		_nextAnimator = 0;
	}

	private static void ForgetAnimator(int index)
	{
		IdleAnimator idleAnimator = IdleAnimators[index];
		if (idleAnimator.Off)
		{
			AnimatorsOff--;
		}
		if ((object)idleAnimator.Trap != null)
		{
			TrapAnimators.Remove(idleAnimator.Trap);
		}
		int index2 = IdleAnimators.Count - 1;
		IdleAnimators[index] = IdleAnimators[index2];
		IdleAnimators.RemoveAt(index2);
	}

	private static void ForgetGoneAnimators()
	{
		for (int i = 0; i < 8; i++)
		{
			if (IdleAnimators.Count <= 0)
			{
				break;
			}
			if (_nextAnimator >= IdleAnimators.Count)
			{
				_nextAnimator = 0;
			}
			if (IdleAnimators[_nextAnimator].Animator == null)
			{
				ForgetAnimator(_nextAnimator);
			}
			else
			{
				_nextAnimator++;
			}
		}
	}

	private static void BindIdleEffects(ConfigFile config)
	{
		IdleEffects = config.Bind("Performance", "PauseIdleBloodEffects", defaultValue: true, "Pauses blood effects that can't start bleeding yet.");
		VideoSettings.Toggle(IdleEffects, "Pause idle blood effects", IdleEffects.Description.Description);
		try
		{
			_spiderBuilding = AccessTools.FieldRefAccess<SpiderHandler, BuildingEntity>("bld");
			_spiderMaxHealth = AccessTools.FieldRefAccess<SpiderHandler, float>("maxHealth");
			_spiderBlood = AccessTools.FieldRefAccess<SpiderHandler, ParticleSystem.EmissionModule>("emmis");
			_limbBlood = AccessTools.FieldRefAccess<Limb, ParticleSystem>("bleedPart");
			_limbWaterBlood = AccessTools.FieldRefAccess<Limb, ParticleSystem>("waterBleedPart");
			InstallEffectsStep();
		}
		catch (Exception ex)
		{
			_effectsBroken = true;
			Plugin.Log.LogWarning("Pause idle blood effects couldn't start, so it's off: " + ex.Message);
		}
	}

	private static void Register(ParticleSystem system, SpiderHandler spider, Limb limb)
	{
		if (!(system == null) && !_effectsBroken)
		{
			Effect effect = new Effect
			{
				System = system,
				Spider = spider,
				Limb = limb
			};
			if (spider != null)
			{
				effect.Building = _spiderBuilding(spider);
				effect.MaxHealth = _spiderMaxHealth(spider);
			}
			Effects.Add(effect);
		}
	}

	private static void InstallEffectsStep()
	{
		PlayerLoopSystem currentPlayerLoop = PlayerLoop.GetCurrentPlayerLoop();
		for (int i = 0; i < currentPlayerLoop.subSystemList.Length; i++)
		{
			if (!(currentPlayerLoop.subSystemList[i].type != typeof(PreLateUpdate)))
			{
				List<PlayerLoopSystem> list = currentPlayerLoop.subSystemList[i].subSystemList.ToList();
				int num = list.FindIndex((PlayerLoopSystem s) => s.type == typeof(PreLateUpdate.ParticleSystemBeginUpdateAll));
				if (num < 0)
				{
					break;
				}
				list.Insert(num, new PlayerLoopSystem
				{
					type = typeof(PauseIdleEffectsStep),
					updateDelegate = BeforeParticleStep
				});
				currentPlayerLoop.subSystemList[i].subSystemList = list.ToArray();
				PlayerLoop.SetPlayerLoop(currentPlayerLoop);
				return;
			}
		}
		throw new InvalidOperationException("the engine's particle step wasn't found");
	}

	private static void BeforeParticleStep()
	{
		if (Effects.Count == 0 || _effectsBroken)
		{
			return;
		}
		long timestamp = Stopwatch.GetTimestamp();
		try
		{
			StepEffects();
		}
		catch (Exception arg)
		{
			_effectsBroken = true;
			Plugin.Log.LogError($"Pause idle blood effects failed, so it's off now: {arg}");
			foreach (Effect pausedEffect in PausedEffects)
			{
				try
				{
					if (pausedEffect.Paused)
					{
						Wake(pausedEffect, late: true);
					}
				}
				catch
				{
				}
			}
			PausedEffects.Clear();
		}
		PerformanceOverlay.AddModTime(Stopwatch.GetTimestamp() - timestamp);
	}

	private static void StepEffects()
	{
		float deltaTime = Time.deltaTime;
		float unscaledDeltaTime = Time.unscaledDeltaTime;
		bool flag = On(IdleEffects);
		_longestFrame = Mathf.Max(unscaledDeltaTime, _longestFrame * 0.995f);
		float ahead = Mathf.Max(0.05f, 4f * _longestFrame) * Time.timeScale;
		for (int num = PausedEffects.Count - 1; num >= 0; num--)
		{
			Effect effect = PausedEffects[num];
			if (effect.Paused)
			{
				if (flag && !CouldBleedNextFrame(effect, ahead))
				{
					effect.Clock = Advanced(effect, deltaTime, unscaledDeltaTime);
					continue;
				}
				Wake(effect, late: false);
			}
			PausedEffects[num] = PausedEffects[PausedEffects.Count - 1];
			PausedEffects.RemoveAt(PausedEffects.Count - 1);
		}
		CheckInTurn(flag, deltaTime, unscaledDeltaTime, ahead);
		EffectsPaused = PausedEffects.Count;
	}

	private static bool CouldBleedNextFrame(Effect e, float ahead)
	{
		if ((object)e.Spider != null)
		{
			BuildingEntity building = e.Building;
			if ((object)building != null)
			{
				return building.health < e.MaxHealth;
			}
			return true;
		}
		Body body = e.Limb.body;
		if ((object)body != null)
		{
			return body.limbBloodUpdateTimer + ahead > 0.2f;
		}
		return true;
	}

	private static void CheckInTurn(bool on, float dt, float unscaledDt, float ahead)
	{
		int num = Mathf.Min(Effects.Count, on ? 6 : 2);
		for (int i = 0; i < num; i++)
		{
			if (_nextCheck >= Effects.Count)
			{
				_nextCheck = 0;
			}
			int index = _nextCheck++;
			Effect effect = Effects[index];
			ParticleSystem system = effect.System;
			if (system == null || (((object)effect.Spider != null) ? (effect.Spider == null) : (effect.Limb == null)))
			{
				if (effect.Paused)
				{
					Wake(effect, late: false);
				}
				Effects[index] = Effects[Effects.Count - 1];
				Effects.RemoveAt(Effects.Count - 1);
			}
			else
			{
				if (!on)
				{
					continue;
				}
				if (effect.Paused)
				{
					if (!system.isPaused || !Quiet(system))
					{
						Wake(effect, late: true);
					}
				}
				else if (!CouldBleedNextFrame(effect, ahead) && system.isPlaying && system.gameObject.activeInHierarchy && Quiet(system))
				{
					Pause(effect, dt, unscaledDt);
					if (effect.Paused)
					{
						PausedEffects.Add(effect);
					}
				}
			}
		}
	}

	private static bool Quiet(ParticleSystem system)
	{
		if (system.particleCount != 0)
		{
			return false;
		}
		ParticleSystem.EmissionModule emission = system.emission;
		if (emission.enabled && emission.rateOverTimeMultiplier == 0f && emission.rateOverDistanceMultiplier == 0f)
		{
			return emission.burstCount == 0;
		}
		return false;
	}

	private static void Pause(Effect e, float dt, float unscaledDt)
	{
		ParticleSystem system = e.System;
		ParticleSystem.MainModule main = system.main;
		if (main.loop && !(main.duration <= 0f))
		{
			e.Duration = main.duration;
			e.Speed = main.simulationSpeed;
			e.Unscaled = main.useUnscaledTime;
			e.Clock = system.time;
			system.Pause(withChildren: false);
			e.Paused = true;
			e.Clock = Advanced(e, dt, unscaledDt);
		}
	}

	private static float Advanced(Effect e, float dt, float unscaledDt)
	{
		float num;
		for (num = e.Clock + (e.Unscaled ? unscaledDt : dt) * e.Speed; num >= e.Duration; num -= e.Duration)
		{
		}
		return num;
	}

	private static void Wake(Effect e, bool late)
	{
		e.Paused = false;
		ParticleSystem system = e.System;
		if (!(system == null) && system.isPaused && system.gameObject.activeInHierarchy)
		{
			system.Play(withChildren: false);
			system.time = e.Clock;
			if (late)
			{
				EffectsWokenLate++;
			}
			else
			{
				EffectsWoken++;
			}
		}
	}

	private static bool SlotFields()
	{
		if (_slotImage != null)
		{
			return true;
		}
		if (_slotFieldsMissing)
		{
			return false;
		}
		try
		{
			_slotTooltip = AccessTools.FieldRefAccess<InvButton, UITooltip>("tooltip");
			_slotImage = AccessTools.FieldRefAccess<InvButton, Image>("image");
			return true;
		}
		catch
		{
			_slotFieldsMissing = true;
			Plugin.Log.LogWarning("Faster inventory slots: InvButton looks different (game updated?), so slots are left as the game has them.");
			return false;
		}
	}

	private static SlotState StateOf(InvButton slot)
	{
		if (Slots.TryGetValue(slot, out var value))
		{
			return value;
		}
		value = new SlotState
		{
			Slot = slot,
			Place = slot.transform
		};
		Slots[slot] = value;
		if (Slots.Count > _slotPruneAt)
		{
			PruneSlots();
		}
		return value;
	}

	private static bool SlotUnchanged(SlotState state)
	{
		if (!state.Known)
		{
			return false;
		}
		InvButton slot = state.Slot;
		Item refItem = slot.refItem;
		PlayerCamera main = PlayerCamera.main;
		if ((object)refItem != state.Item || refItem == null || slot.miniHovered || slot.woundView || main == null || main.dragItem != null)
		{
			return false;
		}
		if (refItem.colorSwatch != state.Swatch || (object)refItem.id != state.Id || !SameBar(refItem.condition, state.Condition))
		{
			return false;
		}
		if ((object)state.Look.sprite != state.Sprite)
		{
			return false;
		}
		if ((object)state.Liquid != null && !SameLiquid(state))
		{
			return false;
		}
		if (!PartsAsSet(state))
		{
			return false;
		}
		return !MouseNear(state);
	}

	private static bool PartsAsSet(SlotState state)
	{
		InvButton slot = state.Slot;
		Image itemCond = slot.itemCond;
		Image itemImg = slot.itemImg;
		if (itemCond == null || itemImg == null || itemCond.fillAmount != state.Bar || itemCond.color != state.BarColor || (object)itemImg.sprite != state.Sprite || itemImg.enabled != state.PictureOn)
		{
			return false;
		}
		Image waterFill = slot.waterFill;
		if (waterFill == null)
		{
			return !state.WaterOn;
		}
		if (waterFill.enabled != state.WaterOn)
		{
			return false;
		}
		if (state.WaterOn)
		{
			if (waterFill.fillAmount == state.WaterLevel)
			{
				return waterFill.color == state.WaterColor;
			}
			return false;
		}
		return true;
	}

	private static bool SameBar(float now, float shown)
	{
		if (now == shown)
		{
			return true;
		}
		if (now > 0f && now < 1f && shown > 0f && shown < 1f && now - shown < 0.002f)
		{
			return shown - now < 0.002f;
		}
		return false;
	}

	private static bool SameLiquid(SlotState state)
	{
		WaterContainerItem liquid = state.Liquid;
		if (liquid == null || liquid.hasSprite != state.ShowsLiquid)
		{
			return false;
		}
		if (!state.ShowsLiquid)
		{
			return true;
		}
		List<LiquidStack> stack = liquid.stack;
		if ((object)liquid.fillSprite != state.LiquidSprite || stack == null || stack.Count != state.Liquids)
		{
			return false;
		}
		for (int i = 0; i < state.Liquids; i++)
		{
			if (stack[i].amount != state.LiquidAmounts[i] || (object)stack[i].liquidId != state.LiquidIds[i])
			{
				return false;
			}
		}
		return true;
	}

	private static void RememberSlot(SlotState state)
	{
		InvButton slot = state.Slot;
		Item refItem = slot.refItem;
		PlayerCamera main = PlayerCamera.main;
		if (refItem == null || slot.miniHovered || slot.woundView || main == null || main.dragItem != null || (object)refItem.container != null)
		{
			return;
		}
		if ((object)refItem != state.Item)
		{
			state.Item = null;
			if (!refItem.TryGetComponent<SpriteRenderer>(out state.Look))
			{
				return;
			}
			if (!refItem.TryGetComponent<WaterContainerItem>(out state.Liquid))
			{
				state.Liquid = null;
			}
			state.Image = _slotImage(slot);
			state.Item = refItem;
		}
		if (state.Image == null || !FindReach(state))
		{
			return;
		}
		state.Id = refItem.id;
		state.Condition = refItem.condition;
		state.Swatch = refItem.colorSwatch;
		state.Sprite = slot.itemImg.sprite;
		state.Color = state.Image.color;
		if (slot.itemCond == null)
		{
			return;
		}
		state.Bar = slot.itemCond.fillAmount;
		state.BarColor = slot.itemCond.color;
		state.PictureOn = slot.itemImg.enabled;
		Image waterFill = slot.waterFill;
		state.WaterOn = waterFill != null && waterFill.enabled;
		if (state.WaterOn)
		{
			state.WaterLevel = waterFill.fillAmount;
			state.WaterColor = waterFill.color;
		}
		WaterContainerItem liquid = state.Liquid;
		if ((object)liquid != null)
		{
			state.ShowsLiquid = liquid.hasSprite;
			state.LiquidSprite = liquid.fillSprite;
			List<LiquidStack> stack = liquid.stack;
			if (stack == null)
			{
				return;
			}
			state.Liquids = stack.Count;
			if (state.LiquidIds == null || state.LiquidIds.Length < stack.Count)
			{
				state.LiquidIds = new string[stack.Count + 2];
				state.LiquidAmounts = new float[stack.Count + 2];
			}
			for (int i = 0; i < stack.Count; i++)
			{
				state.LiquidIds[i] = stack[i].liquidId;
				state.LiquidAmounts[i] = stack[i].amount;
			}
		}
		state.Known = true;
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static void SetSlotBar(Image bar, float value)
	{
		if (!On(FasterSlots) || !SameBar(Mathf.Clamp01(value), bar.fillAmount))
		{
			bar.fillAmount = value;
		}
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static (string, string) SlotText(Item item)
	{
		InvButton slot = _slot;
		if (!On(FasterSlots) || slot == null || item == null || !SlotFields())
		{
			return PlayerCamera.ItemHoverDescription(item);
		}
		UITooltip uITooltip = _slotTooltip(slot);
		SlotState slotState = StateOf(slot);
		if (uITooltip == null || string.IsNullOrEmpty(uITooltip.tipName) || (object)slotState.TextItem != item || UnderMouse(slot))
		{
			slotState.TextItem = item;
			return PlayerCamera.ItemHoverDescription(item);
		}
		return (uITooltip.tipName, uITooltip.tipDesc);
	}

	private static Canvas SlotCanvas(InvButton slot, Transform root)
	{
		if (root != _slotRoot || _slotCanvas == null)
		{
			Canvas componentInParent = slot.GetComponentInParent<Canvas>();
			_slotCanvas = ((componentInParent != null) ? componentInParent.rootCanvas : null);
			_slotRoot = root;
		}
		return _slotCanvas;
	}

	private static bool UnderMouse(InvButton slot)
	{
		RectTransform rectTransform = slot.transform as RectTransform;
		if (rectTransform == null)
		{
			return true;
		}
		Canvas canvas = SlotCanvas(slot, rectTransform.root);
		if (canvas == null || !rectTransform.IsChildOf(canvas.transform))
		{
			return true;
		}
		Camera cam = ((canvas.renderMode == RenderMode.ScreenSpaceOverlay) ? null : canvas.worldCamera);
		rectTransform.GetWorldCorners(Corners);
		float num = float.MaxValue;
		float num2 = float.MaxValue;
		float num3 = float.MinValue;
		float num4 = float.MinValue;
		for (int i = 0; i < 4; i++)
		{
			Vector2 vector = RectTransformUtility.WorldToScreenPoint(cam, Corners[i]);
			if (vector.x < num)
			{
				num = vector.x;
			}
			if (vector.x > num3)
			{
				num3 = vector.x;
			}
			if (vector.y < num2)
			{
				num2 = vector.y;
			}
			if (vector.y > num4)
			{
				num4 = vector.y;
			}
		}
		Vector2 vector2 = Input.mousePosition;
		if (vector2.x >= num - 40f && vector2.x <= num3 + 40f && vector2.y >= num2 - 40f)
		{
			return vector2.y <= num4 + 40f;
		}
		return false;
	}

	private static bool FindReach(SlotState state)
	{
		RectTransform rectTransform = state.Place as RectTransform;
		if (rectTransform == null)
		{
			return false;
		}
		Canvas canvas = SlotCanvas(state.Slot, rectTransform.root);
		if (canvas == null || canvas.renderMode != RenderMode.ScreenSpaceOverlay)
		{
			return false;
		}
		rectTransform.GetWorldCorners(Corners);
		Vector2 a = rectTransform.position;
		float num = 0f;
		for (int i = 0; i < 4; i++)
		{
			num = Mathf.Max(num, Vector2.Distance(a, Corners[i]));
		}
		num += 60f;
		state.Reach = num * num;
		state.Layout = _slotLayout;
		return true;
	}

	private static bool MouseNear(SlotState state)
	{
		int frameCount = Time.frameCount;
		if (frameCount != _mouseFrame)
		{
			_mouseFrame = frameCount;
			_mouse = Input.mousePosition;
			GameObject contPopulate = PlayerCamera.main.contPopulate;
			float num = ((contPopulate != null) ? contPopulate.transform.lossyScale.x : 0f);
			if (Mathf.Abs(num - _slotScale) > 0.02f * _slotScale)
			{
				_slotScale = num;
				_slotLayout++;
			}
		}
		if (state.Layout != _slotLayout && !FindReach(state))
		{
			return true;
		}
		Vector3 position = state.Place.position;
		float num2 = position.x - _mouse.x;
		float num3 = position.y - _mouse.y;
		return num2 * num2 + num3 * num3 < state.Reach;
	}

	private static void PruneSlots()
	{
		SlotPrunes++;
		GoneSlots.Clear();
		foreach (KeyValuePair<InvButton, SlotState> slot in Slots)
		{
			if (slot.Key == null)
			{
				GoneSlots.Add(slot.Key);
			}
		}
		for (int i = 0; i < GoneSlots.Count; i++)
		{
			Slots.Remove(GoneSlots[i]);
		}
		GoneSlots.Clear();
		_slotPruneAt = Mathf.Max(512, Slots.Count * 2);
	}

	private static float HoldingWeight(Container container)
	{
		Transform transform = container.transform;
		int childCount = transform.childCount;
		if (childCount == 0)
		{
			return 0f;
		}
		Dictionary<string, ItemInfo> globalItems = Item.GlobalItems;
		if (globalItems != _bagInfos)
		{
			Bags.Clear();
			_bagInfos = globalItems;
		}
		if (!Bags.TryGetValue(container, out var value))
		{
			if (Bags.Count >= 256)
			{
				Bags.Clear();
			}
			value = (Bags[container] = new BagList());
		}
		if (value.Children.Length < childCount)
		{
			int newSize = Mathf.Max(childCount, value.Children.Length * 2);
			Array.Resize(ref value.Children, newSize);
			Array.Resize(ref value.Items, newSize);
			Array.Resize(ref value.Ids, newSize);
			Array.Resize(ref value.Infos, newSize);
		}
		float num = 0f;
		for (int i = 0; i < childCount; i++)
		{
			Transform child = transform.GetChild(i);
			Item item = value.Items[i];
			if ((object)value.Children[i] != child)
			{
				value.Children[i] = child;
				item = (value.Items[i] = (child.TryGetComponent<Item>(out var component) ? component : null));
				value.Ids[i] = null;
			}
			if ((object)item != null)
			{
				if ((object)value.Ids[i] != item.id || value.Infos[i] == null)
				{
					value.Infos[i] = item.Stats;
					value.Ids[i] = item.id;
				}
				ItemInfo itemInfo = value.Infos[i];
				num += (itemInfo.scaleWeightWithCondition ? Mathf.Lerp(0.1f, itemInfo.weight, item.condition) : itemInfo.weight);
			}
		}
		return num;
	}

	private static void PlaceSlots(PlayerCamera pc)
	{
		if (pc == null || pc.contPopulate == null)
		{
			return;
		}
		GameObject gameObject = pc.contPopulate.gameObject;
		if (!On(FasterSlots) || !SlotsOwnCanvas)
		{
			if (_slotsHolder == gameObject)
			{
				TakeSlotsBack();
			}
		}
		else if (!(_slotsHolder == gameObject) && !(gameObject.GetComponent<Canvas>() != null) && !(gameObject.AddComponent<Canvas>() == null))
		{
			gameObject.AddComponent<GraphicRaycaster>();
			_slotsHolder = gameObject;
		}
	}

	private static void TakeSlotsBack()
	{
		if (_slotsHolder != null)
		{
			if (_slotsHolder.TryGetComponent<GraphicRaycaster>(out var component))
			{
				UnityEngine.Object.DestroyImmediate(component);
			}
			if (_slotsHolder.TryGetComponent<Canvas>(out var component2))
			{
				UnityEngine.Object.DestroyImmediate(component2);
			}
		}
		_slotsHolder = null;
	}

	private static void UpdateSlotCanvas()
	{
		SwitchOffSpareSlots();
		bool flag = On(FasterSlots);
		if (flag != _slotCanvasWanted)
		{
			_slotCanvasWanted = flag;
			if (!flag)
			{
				TakeSlotsBack();
			}
			else if (PlayerCamera.main != null && PlayerCamera.main.currentContainer != null)
			{
				PlaceSlots(PlayerCamera.main);
			}
		}
	}

	private static void BindLayerLoading(ConfigFile config)
	{
		FasterLayerLoading = config.Bind("Performance", "FasterLayerLoading", defaultValue: true, "When creating a new layer, all tiles in the world are reloaded 2-3 times. Each block in the chunk is also reloaded. This mod skips the unnecessary work to reduce loading time by about a second.");
		VideoSettings.Toggle(FasterLayerLoading, "Faster layer loading", FasterLayerLoading.Description.Description);
	}

	private static void ForgetAllChunks()
	{
		ForgetChunkNotes();
	}

	private static bool RefreshWorldTiles(WorldGeneration world)
	{
		Tilemap[,] array = _worldChunks(world);
		ushort[,] array2 = _worldBlocks(world);
		TileBase[] tiles = world.tiles;
		if (array == null || array2 == null || tiles == null)
		{
			return false;
		}
		int cHUNKSIZE = WorldGeneration.CHUNKSIZE;
		int hALFCHUNKSIZE = world.HALFCHUNKSIZE;
		int num = cHUNKSIZE * cHUNKSIZE;
		int length = array.GetLength(0);
		int length2 = array.GetLength(1);
		if (cHUNKSIZE <= 0 || cHUNKSIZE % 4 != 0 || world.width != (long)length * (long)cHUNKSIZE || world.height != (long)length2 * (long)cHUNKSIZE || array2.GetLength(0) != world.width || array2.GetLength(1) != world.height || (long)array2.Length * 2L > int.MaxValue)
		{
			return false;
		}
		Tilemap[,] array3 = array;
		int upperBound = array3.GetUpperBound(0);
		int upperBound2 = array3.GetUpperBound(1);
		for (int i = array3.GetLowerBound(0); i <= upperBound; i++)
		{
			for (int j = array3.GetLowerBound(1); j <= upperBound2; j++)
			{
				if ((UnityEngine.Object)(object)array3[i, j] == null)
				{
					return false;
				}
			}
		}
		KnowWorld(world, array, tiles);
		if (_chunkRows == null || _chunkRows.Length != length2 || _chunkRows[0].Tiles.Length != num)
		{
			_chunkRows = new ChunkRow[length2];
			_rowOrder = new int[length2];
			for (int k = 0; k < length2; k++)
			{
				_chunkRows[k] = new ChunkRow
				{
					Tiles = new TileBase[num],
					Blocks = new ulong[num / 4],
					Changed = new int[num]
				};
			}
		}
		BoundsInt bounds = new BoundsInt(-hALFCHUNKSIZE, -hALFCHUNKSIZE, 0, cHUNKSIZE, cHUNKSIZE, 1);
		long num2 = 0L;
		for (int l = 0; l < length; l++)
		{
			for (int m = 0; m < length2; m++)
			{
				ChunkRow chunkRow = _chunkRows[m];
				if (array[l, m].GetTilesBlockNonAlloc(bounds, chunkRow.Tiles) != num)
				{
					return false;
				}
				ReadChunkBlocks(array2, l * cHUNKSIZE, m * cHUNKSIZE, cHUNKSIZE, chunkRow.Blocks);
				chunkRow.Count = CompareChunk(chunkRow.Blocks, chunkRow.Tiles, tiles, cHUNKSIZE, chunkRow.Changed);
				if (chunkRow.Count < 0)
				{
					return false;
				}
				chunkRow.First = ((chunkRow.Count > 0) ? ((chunkRow.Changed[0] & -1073741825) / cHUNKSIZE) : cHUNKSIZE);
				int num3 = m;
				while (num3 > 0 && _chunkRows[_rowOrder[num3 - 1]].First > chunkRow.First)
				{
					_rowOrder[num3] = _rowOrder[num3 - 1];
					num3--;
				}
				_rowOrder[num3] = m;
			}
			for (int n = 0; n < length2; n++)
			{
				int num4 = _rowOrder[n];
				ChunkRow chunkRow2 = _chunkRows[num4];
				Tilemap map = array[l, num4];
				ChunkNote chunkNote = _chunkNotes[l, num4];
				if (chunkNote == null)
				{
					ChunkNote[,] chunkNotes = _chunkNotes;
					int num5 = l;
					ChunkNote chunkNote2 = new ChunkNote
					{
						Blocks = new ulong[num / 4]
					};
					ChunkNote chunkNote3 = chunkNote2;
					chunkNotes[num5, num4] = chunkNote2;
					chunkNote = chunkNote3;
				}
				chunkNote.Map = null;
				if (chunkRow2.Count > 0)
				{
					SetChunkTiles(map, chunkRow2.Blocks, chunkRow2.Changed, chunkRow2.Count, cHUNKSIZE, hALFCHUNKSIZE);
				}
				num2 += chunkRow2.Count;
				ulong[] blocks = chunkNote.Blocks;
				chunkNote.Blocks = chunkRow2.Blocks;
				chunkRow2.Blocks = blocks;
				chunkNote.Map = map;
			}
		}
		WorldRefreshes++;
		WorldTilesSet += num2;
		return true;
	}

	private static IEnumerable<MethodBase> BurstMethods()
	{
		string[] array = new string[2] { "GenerateBlockCircle", "GenerateObjectAtPos" };
		foreach (string name in array)
		{
			MethodInfo methodInfo = AccessTools.Method(typeof(WorldGeneration), name);
			if (methodInfo != null)
			{
				yield return methodInfo;
			}
		}
	}

	private static bool FillFields()
	{
		if (_fillPos != null)
		{
			return true;
		}
		if (_fillFieldsMissing)
		{
			return false;
		}
		try
		{
			_fillPos = AccessTools.StaticFieldRefAccess<List<Vector2Int>>(AccessTools.Field(typeof(FluidManager), "fillPos"));
			_floodFillCount = AccessTools.StaticFieldRefAccess<int>(AccessTools.Field(typeof(FluidManager), "floodFillCount"));
			return true;
		}
		catch (Exception ex)
		{
			_fillPos = null;
			_fillFieldsMissing = true;
			Plugin.Log.LogWarning("Faster layer loading leaves liquids to the game: its fill isn't laid out as it was (game updated?): " + ex.Message);
			return false;
		}
	}

	private static void FillDown(int x, int y)
	{
		if (_fillCount <= _fillMax && x >= 1 && x < _fillWidth && y >= 1 && y < _fillHeight && _fillBlocks[x, y] == 0 && _fillFluid[x, y] == 0)
		{
			ref byte reference = ref _fillMarks[x * _fillHeight + y];
			if (reference != _fillNumber && ++_fillCount <= _fillMax)
			{
				reference = _fillNumber;
				FillCells.Add(new Vector2Int(x, y));
				FillDown(x + 1, y);
				FillDown(x - 1, y);
				FillDown(x, y - 1);
			}
		}
	}

	private static void BindLightDrawing(ConfigFile config)
	{
		FasterLightDrawing = config.Bind("Performance", "FasterLightDrawing", defaultValue: true, "The game draws the lights again for each group of layers on screen, even when two groups get exactly the same lights. This mod draws them once and lets both groups use them.");
		VideoSettings.Toggle(FasterLightDrawing, "Faster light drawing", FasterLightDrawing.Description.Description);
	}

	private static bool LightShareReady()
	{
		if (_lightShareOk.HasValue)
		{
			return _lightShareOk.Value;
		}
		_lightShareOk = false;
		try
		{
			Type type = AccessTools.TypeByName("UnityEngine.Rendering.Universal.LayerBatch");
			Type type2 = AccessTools.TypeByName("UnityEngine.Rendering.Universal.LightStats");
			Type type3 = AccessTools.TypeByName("UnityEngine.Rendering.Universal.Light2DManager");
			Type type4 = AccessTools.TypeByName("UnityEngine.Rendering.Universal.Render2DLightingPass");
			Type type5 = AccessTools.TypeByName("UnityEngine.Rendering.Universal.Renderer2DData");
			Type type6 = AccessTools.TypeByName("UnityEngine.Rendering.Universal.RendererLighting");
			if (type == null || type2 == null || type3 == null || type4 == null || type5 == null || type6 == null)
			{
				throw new MissingMemberException("a part of the 2D renderer");
			}
			FieldInfo fieldInfo = Field(type, "startLayerID");
			FieldInfo fieldInfo2 = Field(type, "lightStats");
			FieldInfo fieldInfo3 = Field(type, "useNormals");
			FieldInfo ids = Field(type, "renderTargetIds");
			FieldInfo made = Field(type, "renderTargetUsed");
			if (!LightCodeAsChecked(type4, type6, type, type3))
			{
				Plugin.Log.LogWarning("Faster light drawing is off: the 2D renderer's code isn't the one it was checked against.");
				return false;
			}
			_groupLayer = GroupGetter<int>(type, new FieldInfo[1] { fieldInfo });
			_groupStyles = GroupGetter<uint>(type, new FieldInfo[2]
			{
				fieldInfo2,
				Field(type2, "blendStylesUsed")
			});
			_groupLitStyles = GroupGetter<uint>(type, new FieldInfo[2]
			{
				fieldInfo2,
				Field(type2, "blendStylesWithLights")
			});
			_groupNormals = GroupGetter<bool>(type, new FieldInfo[1] { fieldInfo3 });
			_groupCopyTargets = GroupTargetsCopier(type, ids, made);
			_globalColor = AccessTools.MethodDelegate<GlobalColorFn>(AccessTools.Method(type3, "GetGlobalColor", new Type[3]
			{
				typeof(int),
				typeof(int),
				typeof(Color).MakeByRefType()
			}));
			_litLayer = AccessTools.MethodDelegate<Func<Light2D, int, bool>>(AccessTools.Method(typeof(Light2D), "IsLitLayer", new Type[1] { typeof(int) }));
			_passData = Field(type4, "m_Renderer2DData");
			_cullResult = AccessTools.Property(type5, "lightCullResult") ?? throw new MissingMemberException(type5.Name, "lightCullResult");
			_ownTargets = Array.CreateInstance(type, 64);
			_lightShareOk = true;
		}
		catch (Exception ex)
		{
			Plugin.Log.LogWarning("Faster light drawing is off: the 2D renderer isn't laid out as it was (game updated?): " + ex.Message);
		}
		return _lightShareOk.Value;
		static FieldInfo Field(Type t, string name)
		{
			return AccessTools.Field(t, name) ?? throw new MissingFieldException(t.Name, name);
		}
	}

	private static bool LightCodeAsChecked(Type pass, Type lighting, Type batch, Type manager)
	{
		MethodInfo m = AccessTools.Method(pass, "DrawLayerBatches");
		MethodInfo m2 = AccessTools.Method(lighting, "RenderLights");
		MethodInfo m3 = AccessTools.Method(lighting, "RenderLightSet");
		MethodInfo m4 = AccessTools.Method(lighting, "ShouldRenderLight");
		if (Calls(m, lighting, "RenderLights") == 1 && Calls(m, batch, "ReleaseRT") == 1 && Calls(m, batch, "GetRTId") == 1 && Calls(m2, batch, "GetRTId") == 1 && Calls(m2, lighting, "RenderLightSet") == 1 && Calls(m2, manager, "GetGlobalColor") == 1 && Calls(m3, lighting, "ShouldRenderLight") == 2 && Calls(m3, lighting, "CanCastShadows") == 1)
		{
			return Calls(m4, typeof(Light2D), "IsLitLayer") == 1;
		}
		return false;
		static int Calls(MethodBase methodBase, Type owner, string name)
		{
			int num = 0;
			if (methodBase == null)
			{
				return -1;
			}
			foreach (KeyValuePair<OpCode, object> item in PatchProcessor.ReadMethodBody(methodBase))
			{
				if ((item.Key == OpCodes.Call || item.Key == OpCodes.Callvirt) && item.Value is MethodBase methodBase2 && methodBase2.DeclaringType == owner && methodBase2.Name == name)
				{
					num++;
				}
			}
			return num;
		}
	}

	private static Func<object, int, T> GroupGetter<T>(Type batch, params FieldInfo[] path)
	{
		DynamicMethod dynamicMethod = new DynamicMethod("ComfortsUnknown_Group_" + path[^1].Name, typeof(T), new Type[2]
		{
			typeof(object),
			typeof(int)
		}, typeof(PerformanceFixes).Module, skipVisibility: true);
		ILGenerator iLGenerator = dynamicMethod.GetILGenerator();
		iLGenerator.Emit(OpCodes.Ldarg_0);
		iLGenerator.Emit(OpCodes.Castclass, batch.MakeArrayType());
		iLGenerator.Emit(OpCodes.Ldarg_1);
		iLGenerator.Emit(OpCodes.Ldelema, batch);
		for (int i = 0; i < path.Length - 1; i++)
		{
			iLGenerator.Emit(OpCodes.Ldflda, path[i]);
		}
		iLGenerator.Emit(OpCodes.Ldfld, path[^1]);
		iLGenerator.Emit(OpCodes.Ret);
		return (Func<object, int, T>)dynamicMethod.CreateDelegate(typeof(Func<object, int, T>));
	}

	private static Action<object, int, object, int> GroupTargetsCopier(Type batch, FieldInfo ids, FieldInfo made)
	{
		DynamicMethod dynamicMethod = new DynamicMethod("ComfortsUnknown_GroupTargets", typeof(void), new Type[4]
		{
			typeof(object),
			typeof(int),
			typeof(object),
			typeof(int)
		}, typeof(PerformanceFixes).Module, skipVisibility: true);
		ILGenerator iLGenerator = dynamicMethod.GetILGenerator();
		FieldInfo[] array = new FieldInfo[2] { ids, made };
		foreach (FieldInfo fieldInfo in array)
		{
			iLGenerator.Emit(OpCodes.Ldarg_2);
			iLGenerator.Emit(OpCodes.Castclass, batch.MakeArrayType());
			iLGenerator.Emit(OpCodes.Ldarg_3);
			iLGenerator.Emit(OpCodes.Ldelema, batch);
			iLGenerator.Emit(OpCodes.Ldflda, fieldInfo);
			iLGenerator.Emit(OpCodes.Ldarg_0);
			iLGenerator.Emit(OpCodes.Castclass, batch.MakeArrayType());
			iLGenerator.Emit(OpCodes.Ldarg_1);
			iLGenerator.Emit(OpCodes.Ldelema, batch);
			iLGenerator.Emit(OpCodes.Ldflda, fieldInfo);
			iLGenerator.Emit(OpCodes.Cpobj, fieldInfo.FieldType);
		}
		iLGenerator.Emit(OpCodes.Ret);
		return (Action<object, int, object, int>)dynamicMethod.CreateDelegate(typeof(Action<object, int, object, int>));
	}

	private static bool SameLights(int a, int b)
	{
		uint num = _groupStyles(_groups, a);
		if (num != _groupStyles(_groups, b) || _groupLitStyles(_groups, a) != _groupLitStyles(_groups, b))
		{
			return false;
		}
		if (_groupNormals(_groups, a) || _groupNormals(_groups, b))
		{
			return false;
		}
		int num2 = _groupLayer(_groups, a);
		int num3 = _groupLayer(_groups, b);
		for (int i = 0; i < 32 && num >> i != 0; i++)
		{
			if ((num & (uint)(1 << i)) != 0)
			{
				bool flag = _globalColor(num2, i, out var color);
				bool flag2 = _globalColor(num3, i, out var color2);
				if (flag != flag2 || color.r != color2.r || color.g != color2.g || color.b != color2.b || color.a != color2.a)
				{
					return false;
				}
			}
		}
		List<Light2D> runLights = _runLights;
		for (int j = 0; j < runLights.Count; j++)
		{
			Light2D light2D = runLights[j];
			if (!(light2D == null) && light2D.lightType != Light2D.LightType.Global && _litLayer(light2D, num2) != _litLayer(light2D, num3))
			{
				return false;
			}
		}
		return true;
	}

	private static void PutBackOwnTargets()
	{
		for (int i = 0; i < 64; i++)
		{
			if (_sharing == 0L)
			{
				break;
			}
			if ((_sharing & (ulong)(1L << i)) != 0L)
			{
				_groupCopyTargets(_ownTargets, i, _groups, _groupsStart + i);
				_sharing &= (ulong)(~(1L << i));
			}
		}
	}

	private static void LightShareFailed(Exception e)
	{
		_lightShareOk = false;
		_runOn = false;
		Plugin.Log.LogError($"Faster light drawing stopped, every group draws its own lights again: {e}");
	}

	private static void UpdateNearItems()
	{
		WorldGeneration world = WorldGeneration.world;
		bool flag = On(FasterItems) && !NoNearItems && !TogetherMod.Active && world != null && world.worldExists && !world.generatingWorld && world.renderChunks != null;
		if (flag && OtherMods.PerFrameHooks(typeof(Item), out var who) == OtherMods.Hooks.Other)
		{
			OtherMods.Tell("Faster item updates", "the items' own update", who);
			flag = false;
		}
		if (!flag)
		{
			LetNearItemsGo();
			return;
		}
		if (_itemUpdate == null)
		{
			_itemUpdate = AccessTools.MethodDelegate<Action<Item>>(AccessTools.DeclaredMethod(typeof(Item), "Update"));
			MethodInfo methodInfo = AccessTools.DeclaredMethod(typeof(LiquidAffect), "FixedUpdate");
			if (methodInfo != null)
			{
				_liquidStep = AccessTools.MethodDelegate<Action<LiquidAffect>>(methodInfo);
			}
		}
		_nearLiquids = _liquidStep != null && OtherMods.PerFrameHooks(typeof(LiquidAffect), out var _) != OtherMods.Hooks.Other;
		bool switched = !FarUpdates.ChunksWatched || _nearSwitches != FarUpdates.ChunkSwitches;
		_nearSwitches = FarUpdates.ChunkSwitches;
		bool flag2 = Time.timeScale > 5f;
		bool flag3 = flag2 != _nearFast;
		_nearFast = flag2;
		for (int num = NearItems.Count - 1; num >= 0; num--)
		{
			NearItem nearItem = NearItems[num];
			Item item = nearItem.Item;
			if (item == null)
			{
				RemoveNearItem(num);
			}
			else if (StillSettled(nearItem, item, world, switched) && (!flag3 || !nearItem.Loose))
			{
				if (nearItem.WearsOut && nearItem.Go.activeInHierarchy)
				{
					item.HandleDecay();
				}
			}
			else
			{
				LetNearItemGo(num);
			}
		}
		NearItemChecks += NearItems.Count;
		FindNearItems(world, flag2);
	}

	private static bool StillSettled(NearItem near, Item item, WorldGeneration world, bool switched)
	{
		float condition = item.condition;
		if (!(condition > 0f) || !(condition <= 1f) || (object)near.Place.parent != near.Parent || (object)item.id != near.Id)
		{
			return false;
		}
		if (near.Picture != null && near.Picture.enabled)
		{
			return false;
		}
		if (!near.Loose && !near.WearsOut)
		{
			return true;
		}
		TilemapRenderer closestChunkRenderer = world.GetClosestChunkRenderer(world.WorldToBlockPos(near.Place.position));
		if ((object)closestChunkRenderer == near.Chunk)
		{
			if (switched)
			{
				if (closestChunkRenderer != null)
				{
					return closestChunkRenderer.enabled;
				}
				return false;
			}
			return true;
		}
		if (closestChunkRenderer == null || !closestChunkRenderer.enabled)
		{
			return false;
		}
		near.Chunk = closestChunkRenderer;
		return true;
	}

	private static void LetNearItemGo(int index)
	{
		NearItem nearItem = NearItems[index];
		RemoveNearItem(index);
		Item item = nearItem.Item;
		if (nearItem.Liquid != null)
		{
			nearItem.Liquid.enabled = true;
		}
		if (!(item == null))
		{
			NearItemReleases++;
			item.enabled = true;
			if (item.isActiveAndEnabled)
			{
				_itemUpdate(item);
			}
		}
	}

	private static void RemoveNearItem(int index)
	{
		int index2 = NearItems.Count - 1;
		NearItems[index] = NearItems[index2];
		NearItems.RemoveAt(index2);
	}

	private static void LetNearItemsGo()
	{
		NewNearItems.Clear();
		for (int num = NearItems.Count - 1; num >= 0; num--)
		{
			LetNearItemGo(num);
		}
	}

	private static void FindNearItems(WorldGeneration world, bool fast)
	{
		int frameCount = Time.frameCount;
		for (int num = NewNearItems.Count - 1; num >= 0; num--)
		{
			if (frameCount - NewNearItems[num].Value >= 2)
			{
				Item key = NewNearItems[num].Key;
				NewNearItems.RemoveAt(num);
				if (key != null && key.isActiveAndEnabled)
				{
					TakeNearItem(key, world, fast);
				}
			}
		}
		List<Item> allItems = Item.allItems;
		for (int i = 0; i < 12; i++)
		{
			if (allItems.Count <= 0)
			{
				break;
			}
			if (_nearCursor >= allItems.Count)
			{
				_nearCursor = 0;
			}
			Item item = allItems[_nearCursor++];
			if (item != null && item.isActiveAndEnabled)
			{
				NewNearItems.Add(new KeyValuePair<Item, int>(item, frameCount));
			}
			if (allItems.Count <= i + 1)
			{
				break;
			}
		}
	}

	private static void TakeNearItem(Item item, WorldGeneration world, bool fast)
	{
		LiquidAffect affect = item.affect;
		Rigidbody2D rb = item.rb;
		ItemInfo itemInfo = ((affect != null && rb != null) ? item.Stats : null);
		if (itemInfo == null || !(item.condition > 0f) || !(item.condition <= 1f))
		{
			return;
		}
		Transform transform = item.transform;
		TilemapRenderer closestChunkRenderer = world.GetClosestChunkRenderer(world.WorldToBlockPos(transform.position));
		if (closestChunkRenderer == null || !closestChunkRenderer.enabled)
		{
			return;
		}
		NearItem nearItem = new NearItem
		{
			Item = item,
			Id = item.id,
			Go = item.gameObject,
			Place = transform,
			Parent = transform.parent,
			Chunk = closestChunkRenderer
		};
		nearItem.Loose = nearItem.Parent == null;
		nearItem.WearsOut = itemInfo.rotSpeed != 0f || (itemInfo.decayInfo & 0x10) != 0;
		if (item.canGetWet)
		{
			nearItem.Picture = item.GetComponent<SpriteRenderer>();
			if (nearItem.Picture != null && nearItem.Picture.enabled)
			{
				return;
			}
		}
		bool simulated = rb.simulated;
		if (!nearItem.Loose || (simulated != fast && affect.enabled))
		{
			item.enabled = false;
			if (_nearLiquids && affect.enabled && (nearItem.Loose || !simulated))
			{
				nearItem.Liquid = affect;
				affect.enabled = false;
			}
			NearItems.Add(nearItem);
		}
	}

	internal static void NearItemsPhysicsStep()
	{
		if (NearItems.Count == 0)
		{
			return;
		}
		FluidManager main = FluidManager.main;
		WorldGeneration world = WorldGeneration.world;
		if (main == null || world == null)
		{
			return;
		}
		for (int i = 0; i < NearItems.Count; i++)
		{
			NearItem nearItem = NearItems[i];
			if (nearItem.Loose && !(nearItem.Liquid == null) && !(nearItem.Item == null) && (nearItem.Liquid.wasWater || main.HasLiquid(world.WorldToBlockPos(nearItem.Place.position))) && nearItem.Go.activeInHierarchy)
			{
				_liquidStep(nearItem.Liquid);
			}
		}
	}

	public override void Bind(ConfigFile config)
	{
		LineOfSight = config.Bind("Performance", "LineOfSight", defaultValue: true, "When unchipped, the game redraws the darkness behind walls every frame. This mod only redraws when you move or something happens, while also doing it more efficiently.");
		VideoSettings.Toggle(LineOfSight, "Faster line of sight", LineOfSight.Description.Description);
		CursorWarmup = config.Bind("Performance", "PrepareCursors", defaultValue: true, "The game prepares your cursor the first time that cursor shows up, which causes stutters. This mod loads the cursors while the layer loads to avoid those stutters.");
		VideoSettings.Toggle(CursorWarmup, "Prepare cursors while loading", CursorWarmup.Description.Description);
		FasterItems = config.Bind("Performance", "FasterItems", defaultValue: true, "Items on the ground and in the bags do a little work every frame. This mod removes the part that repeats the same thing over and over again.");
		VideoSettings.Toggle(FasterItems, "Faster item updates", FasterItems.Description.Description);
		BindBloodChecks(config);
		BindIdleEffects(config);
		BindIdleAnimations(config);
		LessGarbage = config.Bind("Performance", "LessThrowawayData", defaultValue: true, "The game creates small bits of data that it throws away right after. And the game needs to clean them up every so often, which introduces stutter. This mod reuses that data to reduce stutter.");
		VideoSettings.Toggle(LessGarbage, "Less throwaway data", LessGarbage.Description.Description);
		HiddenUi = config.Bind("Performance", "SkipInvisibleHudChanges", defaultValue: true, "The game keeps adjusting invisible HUDs (like notifications or the sleep meter) even though they are no longer visible. This mod skips them.");
		VideoSettings.Toggle(HiddenUi, "Skip invisible HUD changes", HiddenUi.Description.Description);
		FasterSlots = config.Bind("Performance", "FasterInventorySlots", defaultValue: true, "The game rebuilds every item's description in your inventory every frame, but you can only see the description of items your mouse hovers over. This mod only rebuilds the descriptions of items you might actually look at (This is especially impactful when a big backpack with a lot of items is open).");
		VideoSettings.Toggle(FasterSlots, "Faster inventory slots", FasterSlots.Description.Description);
		IdleBuildingsFix = config.Bind("Performance", "IdleBuildings", defaultValue: true, "The game calls every building every frame, and about 90% of them are useless, so those calls are skipped.");
		VideoSettings.Toggle(IdleBuildingsFix, "Skip idle buildings", IdleBuildingsFix.Description.Description);
		FasterCraftingList = config.Bind("Performance", "FasterCraftingList", defaultValue: true, "Every recipe checks your items every time you refresh the crafting list (when you open it, after crafting, type in the search bar), and while the list is open the game checks every recipe's name, number and icon to see what your mouse is over, several times a frame. This mod avoids the unnecessary checks.");
		VideoSettings.Toggle(FasterCraftingList, "Faster crafting list", FasterCraftingList.Description.Description);
		BindBlockChanges(config);
		BindLayerLoading(config);
		BindTerrainNoise(config);
		BindGravityChecks(config);
		BindLightDrawing(config);
		QuietCleanup = config.Bind("Performance", "CleanUpAtQuietMoments", defaultValue: true, "The game cleans up its memory whenever it needs to. This mod does it in quiet moments (pause menu, after a layer loads, and on the main menu) to reduce stutter.");
		VideoSettings.Toggle(QuietCleanup, "Clean up memory at quiet moments", QuietCleanup.Description.Description);
		CompareKey = config.Bind("Performance", "CompareKey", KeyCode.F4, "Turns all fixes and trade-offs on/off. The switch isn't saved, so your settings will be restored after a restart.");
		VideoSettings.Hotkey(CompareKey, "Toggle the performance fixes off/on (to compare)");
		SetUpUpkeep();
	}

	protected override void Update()
	{
		_statsItem = null;
		_stats = null;
		_statsTable = null;
		if (Game.Pressed(CompareKey.Value) && !Game.ConsoleOpen && !Game.IsTyping() && SettingsMenu.instance == null)
		{
			ToggleSuspended();
		}
		StartSightAhead();
		RunParts(_upkeeps);
	}

	protected override void LateUpdate()
	{
		RunParts(_lateUpkeeps);
	}

	private static void RunParts(Upkeep[] parts)
	{
		foreach (Upkeep upkeep in parts)
		{
			if (!upkeep.Stopped)
			{
				try
				{
					upkeep.Step();
				}
				catch (Exception e)
				{
					StopPart(upkeep, e);
				}
			}
		}
	}

	protected override void FixedUpdate()
	{
		if (Stopped(FasterItems))
		{
			return;
		}
		try
		{
			NearItemsPhysicsStep();
		}
		catch (Exception e)
		{
			StopPart(Array.Find(_lateUpkeeps, (Upkeep p) => p.Fix == FasterItems), e);
		}
	}

	private static void SetUpUpkeep()
	{
		_upkeeps = new Upkeep[7]
		{
			new Upkeep
			{
				Fix = IdleBuildingsFix,
				Name = "Skip idle buildings",
				Step = UpdateIdleBuildings,
				PutBack = WakeBuildings
			},
			new Upkeep
			{
				Fix = QuietCleanup,
				Name = "Clean up memory at quiet moments",
				Step = UpdateQuietCleanup
			},
			new Upkeep
			{
				Fix = FasterGravity,
				Name = "Faster gravity crystals",
				Step = UpdateGravityChecks,
				PutBack = StopTracking
			},
			new Upkeep
			{
				Fix = IdleAnimations,
				Name = "Skip idle animations",
				Step = UpdateIdleAnimations,
				PutBack = ForgetAnimators
			},
			new Upkeep
			{
				Fix = FasterCraftingList,
				Name = "Faster crafting list",
				Step = UpdateRecipeParts,
				PutBack = WakeRecipeParts
			},
			new Upkeep
			{
				Fix = FasterSlots,
				Name = "Faster inventory slots",
				Step = UpdateSlotCanvas,
				PutBack = TakeSlotsBack
			},
			new Upkeep
			{
				Fix = FasterTerrain,
				Name = "Faster terrain generation",
				Step = UpdateTerrainNoise,
				PutBack = DropNoiseWork
			}
		};
		_lateUpkeeps = new Upkeep[1]
		{
			new Upkeep
			{
				Fix = FasterItems,
				Name = "Faster item updates",
				Step = UpdateNearItems,
				PutBack = LetNearItemsGo
			}
		};
	}

	private static void StopPart(Upkeep part, Exception e)
	{
		part.Stopped = true;
		(_stopped ?? (_stopped = new List<ConfigEntry<bool>>())).Add(part.Fix);
		Plugin.Log.LogError($"{part.Name} stopped, so that part is back to the game's own: {e}");
		if (part.PutBack == null)
		{
			return;
		}
		try
		{
			part.PutBack();
		}
		catch (Exception arg)
		{
			Plugin.Log.LogError($"{part.Name}: putting things back failed too: {arg}");
		}
	}

	internal static bool Stopped(ConfigEntry<bool> fix)
	{
		if (_stopped != null)
		{
			return _stopped.Contains(fix);
		}
		return false;
	}

	private static void UpdateQuietCleanup()
	{
		bool flag = PauseHandler.paused && Time.timeScale == 0f;
		WorldGeneration world = WorldGeneration.world;
		bool flag2 = world == null || world.generatingWorld || !world.worldExists;
		bool flag3 = PreRunScript.instance != null;
		if (On(QuietCleanup))
		{
			string text;
			if (flag && !_wasPaused && !TogetherMod.SessionRunning)
			{
				text = "the game paused";
			}
			else if (!flag2 && _wasLoading && !flag3)
			{
				text = "a layer loaded";
			}
			else
			{
				text = ((flag3 && !_wasMenu) ? "the main menu" : null);
			}
			if (text != null)
			{
				long totalMemory = GC.GetTotalMemory(forceFullCollection: false);
				Stopwatch stopwatch = Stopwatch.StartNew();
				GC.Collect();
				QuietCleanups++;
				Plugin.Log.LogDebug($"Memory cleaned up as {text}: {(totalMemory - GC.GetTotalMemory(forceFullCollection: false)) / 1024} KB in {stopwatch.ElapsedMilliseconds} ms.");
			}
		}
		_wasPaused = flag;
		_wasLoading = flag2;
		_wasMenu = flag3;
	}

	internal static bool On(ConfigEntry<bool> fix)
	{
		if (fix.Value && !Suspended)
		{
			if (_stopped != null)
			{
				return !_stopped.Contains(fix);
			}
			return true;
		}
		return false;
	}

	internal static void ToggleSuspended()
	{
		Suspended = !Suspended;
		bool flag = CompareKey.Value == KeyCode.None;
		string text = CompareKey.Value.ToString();
		Plugin.Log.LogInfo(Suspended ? ("Comforts Unknown: Performance is OFF: you're playing the original game (press " + (flag ? "the compare key" : text) + " to turn it back on)") : "Comforts Unknown: Performance is ON");
		if (!(PlayerCamera.main == null))
		{
			PlayerCamera.main.DoAlert(Suspended ? Lang.T("{0} is OFF: you're playing the original game (press {1} to turn it back on)", "Comforts Unknown: Performance", flag ? Lang.T("the compare key") : text) : Lang.T("{0} is ON", "Comforts Unknown: Performance"));
		}
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	internal static ItemInfo StatsFor(Item item)
	{
		if (!On(FasterItems))
		{
			return item.Stats;
		}
		Dictionary<string, ItemInfo> globalItems = Item.GlobalItems;
		if ((object)item == _statsItem && (object)item.id == _statsId && globalItems == _statsTable)
		{
			return _stats;
		}
		ItemInfo stats = item.Stats;
		_statsItem = item;
		_statsId = item.id;
		_statsTable = globalItems;
		_stats = stats;
		return stats;
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static void SetSimulated(Rigidbody2D body, bool value)
	{
		if (!On(FasterItems) || body.simulated != value)
		{
			body.simulated = value;
		}
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static void SetEnabled(Behaviour behaviour, bool value)
	{
		if (!On(FasterItems) || behaviour.enabled != value)
		{
			behaviour.enabled = value;
		}
	}

	internal static IEnumerable<CodeInstruction> UseItemShortcuts(IEnumerable<CodeInstruction> instructions, string where)
	{
		MethodInfo method = AccessTools.PropertyGetter(typeof(Item), "Stats");
		MethodInfo method2 = AccessTools.PropertySetter(typeof(Rigidbody2D), "simulated");
		MethodInfo method3 = AccessTools.PropertySetter(typeof(Behaviour), "enabled");
		int num = 0;
		List<CodeInstruction> list = instructions.ToList();
		foreach (CodeInstruction item in list)
		{
			string text;
			if (item.Calls(method))
			{
				text = "StatsFor";
			}
			else if (item.Calls(method2))
			{
				text = "SetSimulated";
			}
			else
			{
				text = (item.Calls(method3) ? "SetEnabled" : null);
			}
			if (text != null)
			{
				item.opcode = OpCodes.Call;
				item.operand = AccessTools.Method(typeof(PerformanceFixes), text);
				num++;
			}
		}
		if (num == 0)
		{
			Plugin.Log.LogWarning("Faster item updates: " + where + " looks different (game updated?), so it's left as it is.");
		}
		return list;
	}

	private static List<RaycastResult> RentResultList()
	{
		int frameCount = Time.frameCount;
		if (frameCount != _listFrame)
		{
			_listFrame = frameCount;
			foreach (List<RaycastResult> item in _listsLastFrame)
			{
				item.Clear();
				_freeLists.Add(item);
			}
			_listsLastFrame.Clear();
			List<List<RaycastResult>> listsLastFrame = _listsLastFrame;
			_listsLastFrame = _listsThisFrame;
			_listsThisFrame = listsLastFrame;
		}
		List<RaycastResult> list;
		if (_freeLists.Count > 0)
		{
			list = _freeLists[_freeLists.Count - 1];
			_freeLists.RemoveAt(_freeLists.Count - 1);
		}
		else
		{
			list = new List<RaycastResult>(16);
		}
		_listsThisFrame.Add(list);
		return list;
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static bool[] DroneFlags(int length)
	{
		if (!On(LessGarbage))
		{
			return new bool[length];
		}
		if (_droneOn == null || _droneOn.Length != length)
		{
			_droneOn = new bool[length];
		}
		else
		{
			Array.Clear(_droneOn, 0, length);
		}
		return _droneOn;
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static float[] DroneLevels(int length)
	{
		if (!On(LessGarbage))
		{
			return new float[length];
		}
		if (_droneLevels == null || _droneLevels.Length != length)
		{
			_droneLevels = new float[length];
		}
		else
		{
			Array.Clear(_droneLevels, 0, length);
		}
		return _droneLevels;
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static float LoudestDrone(IEnumerable<AudioSource> source, Func<AudioSource, float> selector)
	{
		if (!On(LessGarbage) || !(source is List<AudioSource> list) || selector == null || list.Count == 0)
		{
			return source.Max(selector);
		}
		float num = selector(list[0]);
		int i = 1;
		while (float.IsNaN(num))
		{
			if (i >= list.Count)
			{
				return num;
			}
			num = selector(list[i++]);
		}
		for (; i < list.Count; i++)
		{
			float num2 = selector(list[i]);
			if (num2 > num)
			{
				num = num2;
			}
		}
		return num;
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static SettingDropdown UnitsSetting(string name)
	{
		if (On(LessGarbage))
		{
			Settings.EnsureLoaded();
			List<Setting> settings = Settings.settings;
			if (settings != null)
			{
				for (int i = 0; i < settings.Count; i++)
				{
					Setting setting = settings[i];
					if (!(setting.name != name))
					{
						if (!(setting is SettingDropdown result))
						{
							break;
						}
						return result;
					}
				}
			}
		}
		return Settings.Get<SettingDropdown>(name);
	}

	private static string DistanceText(float value, string unit, FormattedText cache)
	{
		int num = BitConverter.SingleToInt32Bits(value);
		int num2 = -1;
		if (value >= 1f && value < 10000f)
		{
			num2 = (int)(value + 0.5f);
			if (Mathf.Abs(value - (float)num2) > 0.49f)
			{
				num2 = -1;
			}
		}
		CultureInfo currentCulture = CultureInfo.CurrentCulture;
		if (cache.Text != null && (num == cache.Bits || (num2 >= 0 && num2 == cache.Whole)) && string.Equals(unit, cache.Unit) && currentCulture == cache.Culture)
		{
			return cache.Text;
		}
		string text = $"{value:0}{unit}";
		cache.Bits = num;
		cache.Whole = num2;
		cache.Unit = unit;
		cache.Culture = currentCulture;
		cache.Text = text;
		return text;
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static float[] FloatArgs(int siteAndLength)
	{
		int num = siteAndLength & 0xFF;
		if (!On(LessGarbage))
		{
			return new float[num];
		}
		int num2 = siteAndLength >> 8;
		float[] array = _floatArgs[num2];
		if (array == null || array.Length != num)
		{
			array = (_floatArgs[num2] = new float[num]);
		}
		return array;
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static string[] NameArgs(int siteAndLength)
	{
		int num = siteAndLength & 0xFF;
		if (!On(LessGarbage))
		{
			return new string[num];
		}
		int num2 = siteAndLength >> 8;
		string[] array = _nameArgs[num2];
		if (array == null || array.Length != num)
		{
			array = (_nameArgs[num2] = new string[num]);
		}
		return array;
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static string NumberText(ref int value)
	{
		int num = value;
		if (!On(LessGarbage) || num < 0 || num >= Numbers.Length)
		{
			return num.ToString();
		}
		return Numbers[num] ?? (Numbers[num] = num.ToString());
	}

	private static string Join(string a, string b, string c, int parts)
	{
		if (!On(LessGarbage))
		{
			if (parts != 2)
			{
				return a + b + c;
			}
			return a + b;
		}
		for (int i = 0; i < JoinedTexts.Length; i++)
		{
			ref Joined reference = ref JoinedTexts[i];
			if (reference.Text != null && reference.Parts == parts && (object)reference.A == a && (object)reference.B == b && (object)reference.C == c)
			{
				return reference.Text;
			}
		}
		string text = ((parts == 2) ? (a + b) : (a + b + c));
		JoinedTexts[_nextJoined] = new Joined
		{
			A = a,
			B = b,
			C = c,
			Parts = parts,
			Text = text
		};
		_nextJoined = (_nextJoined + 1) % JoinedTexts.Length;
		return text;
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static string JoinText(string a, string b)
	{
		return Join(a, b, null, 2);
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static string JoinText3(string a, string b, string c)
	{
		return Join(a, b, c, 3);
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static AnimatorClipInfo[] CurrentClips(Animator animator, int layer)
	{
		if (!On(LessGarbage))
		{
			return animator.GetCurrentAnimatorClipInfo(layer);
		}
		animator.GetCurrentAnimatorClipInfo(layer, ClipList);
		int count = ClipList.Count;
		if (count >= ClipArrays.Length)
		{
			return ClipList.ToArray();
		}
		AnimatorClipInfo[] array = ClipArrays[count] ?? (ClipArrays[count] = new AnimatorClipInfo[count]);
		ClipList.CopyTo(array);
		return array;
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static string ClipName(UnityEngine.Object clip)
	{
		if (!On(LessGarbage) || clip == null)
		{
			return clip.name;
		}
		int instanceID = clip.GetInstanceID();
		if (!ClipNames.TryGetValue(instanceID, out var value))
		{
			value = (ClipNames[instanceID] = clip.name);
		}
		return value;
	}

	private static bool ReadInt(CodeInstruction code, out int value)
	{
		value = 0;
		if (code.opcode == OpCodes.Ldc_I4_0)
		{
			value = 0;
		}
		else if (code.opcode == OpCodes.Ldc_I4_1)
		{
			value = 1;
		}
		else if (code.opcode == OpCodes.Ldc_I4_2)
		{
			value = 2;
		}
		else if (code.opcode == OpCodes.Ldc_I4_3)
		{
			value = 3;
		}
		else if (code.opcode == OpCodes.Ldc_I4_4)
		{
			value = 4;
		}
		else if (code.opcode == OpCodes.Ldc_I4_5)
		{
			value = 5;
		}
		else if (code.opcode == OpCodes.Ldc_I4_6)
		{
			value = 6;
		}
		else if (code.opcode == OpCodes.Ldc_I4_7)
		{
			value = 7;
		}
		else if (code.opcode == OpCodes.Ldc_I4_8)
		{
			value = 8;
		}
		else
		{
			if (!(code.opcode == OpCodes.Ldc_I4_S) && !(code.opcode == OpCodes.Ldc_I4))
			{
				return false;
			}
			value = Convert.ToInt32(code.operand);
		}
		return true;
	}

	private static int ReuseArgumentArrays(List<CodeInstruction> codes)
	{
		int num = 0;
		for (int i = 1; i < codes.Count; i++)
		{
			if (codes[i].opcode != OpCodes.Newarr)
			{
				continue;
			}
			bool flag = object.Equals(codes[i].operand, typeof(float));
			bool flag2 = object.Equals(codes[i].operand, typeof(string));
			if ((!flag && !flag2) || !ReadInt(codes[i - 1], out var value) || value < 1 || value > 255)
			{
				continue;
			}
			OpCode opCode = (flag ? OpCodes.Stelem_R4 : OpCodes.Stelem_Ref);
			int num2 = i + 1;
			bool flag3 = true;
			int num3 = 0;
			while (flag3 && num3 < value)
			{
				if (num2 + 2 >= codes.Count || codes[num2].opcode != OpCodes.Dup || !ReadInt(codes[num2 + 1], out var value2) || value2 != num3)
				{
					flag3 = false;
					break;
				}
				if (flag2)
				{
					flag3 = codes[num2 + 2].opcode == OpCodes.Ldstr && num2 + 3 < codes.Count && codes[num2 + 3].opcode == opCode;
					num2 += 4;
				}
				else
				{
					int j;
					for (j = num2 + 2; j < codes.Count && codes[j].opcode != opCode && codes[j].opcode != OpCodes.Newarr; j++)
					{
					}
					if (j >= codes.Count || codes[j].opcode != opCode)
					{
						flag3 = false;
					}
					num2 = j + 1;
				}
				num3++;
			}
			if (!flag3 || num2 >= codes.Count || !(codes[num2].operand is MethodInfo methodInfo))
			{
				continue;
			}
			bool num4;
			if (!flag)
			{
				if (!(methodInfo.DeclaringType == typeof(LayerMask)))
				{
					continue;
				}
				num4 = methodInfo.Name == "GetMask";
			}
			else
			{
				if (!(methodInfo.DeclaringType == typeof(Mathf)) || (!(methodInfo.Name == "Min") && !(methodInfo.Name == "Max")) || methodInfo.GetParameters().Length != 1)
				{
					continue;
				}
				num4 = methodInfo.GetParameters()[0].ParameterType == typeof(float[]);
			}
			if (num4)
			{
				int num5 = (flag ? _floatSites++ : _nameSites++);
				if (flag && num5 >= _floatArgs.Length)
				{
					Array.Resize(ref _floatArgs, num5 * 2);
				}
				if (flag2 && num5 >= _nameArgs.Length)
				{
					Array.Resize(ref _nameArgs, num5 * 2);
				}
				codes[i - 1].opcode = OpCodes.Ldc_I4;
				codes[i - 1].operand = (num5 << 8) | value;
				codes[i].opcode = OpCodes.Call;
				codes[i].operand = AccessTools.Method(typeof(PerformanceFixes), flag ? "FloatArgs" : "NameArgs");
				num++;
			}
		}
		return num;
	}

	private static int ReuseNumberTexts(List<CodeInstruction> codes)
	{
		MethodInfo method = AccessTools.Method(typeof(int), "ToString", new Type[0]);
		MethodInfo method2 = AccessTools.Method(typeof(string), "Concat", new Type[2]
		{
			typeof(string),
			typeof(string)
		});
		MethodInfo method3 = AccessTools.Method(typeof(string), "Concat", new Type[3]
		{
			typeof(string),
			typeof(string),
			typeof(string)
		});
		int num = 0;
		foreach (CodeInstruction code in codes)
		{
			string text;
			if (code.Calls(method))
			{
				text = "NumberText";
			}
			else if (code.Calls(method2))
			{
				text = "JoinText";
			}
			else
			{
				text = (code.Calls(method3) ? "JoinText3" : null);
			}
			if (text != null)
			{
				code.opcode = OpCodes.Call;
				code.operand = AccessTools.Method(typeof(PerformanceFixes), text);
				num++;
			}
		}
		return num;
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static string FormatText(string format, object value)
	{
		if (!On(LessGarbage) || format == null || !(value is int num) || num < 0 || num >= Numbers.Length)
		{
			return string.Format(format, value);
		}
		if (!FormattedNumbers.TryGetValue(format, out var value2))
		{
			value2 = (FormattedNumbers[format] = new string[Numbers.Length]);
		}
		return value2[num] ?? (value2[num] = string.Format(format, value));
	}

	private static int ReuseClipChecks(List<CodeInstruction> codes)
	{
		MethodInfo method = AccessTools.Method(typeof(Animator), "GetCurrentAnimatorClipInfo", new Type[1] { typeof(int) });
		MethodInfo method2 = AccessTools.PropertyGetter(typeof(AnimatorClipInfo), "clip");
		MethodInfo method3 = AccessTools.PropertyGetter(typeof(UnityEngine.Object), "name");
		int num = 0;
		for (int i = 0; i < codes.Count; i++)
		{
			if (codes[i].Calls(method))
			{
				codes[i].opcode = OpCodes.Call;
				codes[i].operand = AccessTools.Method(typeof(PerformanceFixes), "CurrentClips");
				num++;
			}
			else if (i > 0 && codes[i].Calls(method3) && codes[i - 1].Calls(method2))
			{
				codes[i].opcode = OpCodes.Call;
				codes[i].operand = AccessTools.Method(typeof(PerformanceFixes), "ClipName");
				num++;
			}
		}
		return num;
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	internal static RaycastHit2D[] AllHits(Vector2 origin, Vector2 direction, float distance, int layerMask)
	{
		if (!On(LessGarbage))
		{
			return Physics2D.RaycastAll(origin, direction, distance, layerMask);
		}
		int num;
		while ((num = Physics2D.RaycastNonAlloc(origin, direction, _rayBuffer, distance, layerMask)) >= _rayBuffer.Length)
		{
			_rayBuffer = new RaycastHit2D[_rayBuffer.Length * 2];
		}
		if (num >= _raysByCount.Length)
		{
			Array.Resize(ref _raysByCount, num * 2);
		}
		RaycastHit2D[] array = _raysByCount[num] ?? (_raysByCount[num] = new RaycastHit2D[num]);
		Array.Copy(_rayBuffer, array, num);
		return array;
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	internal static RaycastHit2D[] LineHits(Vector2 start, Vector2 end, int layerMask)
	{
		if (!On(LessGarbage))
		{
			return Physics2D.LinecastAll(start, end, layerMask);
		}
		int num;
		while ((num = Physics2D.LinecastNonAlloc(start, end, _lineBuffer, layerMask)) >= _lineBuffer.Length)
		{
			_lineBuffer = new RaycastHit2D[_lineBuffer.Length * 2];
		}
		if (num >= _linesByCount.Length)
		{
			Array.Resize(ref _linesByCount, num * 2);
		}
		RaycastHit2D[] array = _linesByCount[num] ?? (_linesByCount[num] = new RaycastHit2D[num]);
		Array.Copy(_lineBuffer, array, num);
		return array;
	}

	private static int ReuseLineHits(List<CodeInstruction> codes)
	{
		MethodInfo methodInfo = AccessTools.Method(typeof(Physics2D), "LinecastAll", new Type[3]
		{
			typeof(Vector2),
			typeof(Vector2),
			typeof(int)
		});
		int num = 0;
		foreach (CodeInstruction code in codes)
		{
			if (!(methodInfo == null) && code.Calls(methodInfo))
			{
				code.opcode = OpCodes.Call;
				code.operand = AccessTools.Method(typeof(PerformanceFixes), "LineHits");
				num++;
			}
		}
		return num;
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	internal static Collider2D[] CircleHits(Vector2 point, float radius)
	{
		if (NothingMovesNear(point, radius))
		{
			return NoColliders;
		}
		if (!On(LessGarbage))
		{
			return Physics2D.OverlapCircleAll(point, radius);
		}
		int num;
		while ((num = Physics2D.OverlapCircleNonAlloc(point, radius, _circleBuffer)) >= _circleBuffer.Length)
		{
			_circleBuffer = new Collider2D[_circleBuffer.Length * 2];
		}
		if (num >= _circlesByCount.Length)
		{
			Array.Resize(ref _circlesByCount, num * 2);
		}
		Collider2D[] array = _circlesByCount[num] ?? (_circlesByCount[num] = new Collider2D[num]);
		Array.Copy(_circleBuffer, array, num);
		Array.Clear(_circleBuffer, 0, num);
		return array;
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	internal static void DestroyRing(UnityEngine.Object ring)
	{
		if (On(LessGarbage) && ring is SpriteRenderer spriteRenderer && spriteRenderer != null)
		{
			GameObject gameObject = spriteRenderer.gameObject;
			if (gameObject.transform.childCount == 0 && gameObject.GetComponentCount() == 2)
			{
				UnityEngine.Object.Destroy(gameObject);
				return;
			}
		}
		UnityEngine.Object.Destroy(ring);
	}

	private static int ReuseRayHits(List<CodeInstruction> codes)
	{
		MethodInfo methodInfo = AccessTools.Method(typeof(Physics2D), "RaycastAll", new Type[4]
		{
			typeof(Vector2),
			typeof(Vector2),
			typeof(float),
			typeof(int)
		});
		int num = 0;
		foreach (CodeInstruction code in codes)
		{
			if (!(methodInfo == null) && code.Calls(methodInfo))
			{
				code.opcode = OpCodes.Call;
				code.operand = AccessTools.Method(typeof(PerformanceFixes), "AllHits");
				num++;
			}
		}
		return num;
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static IEnumerator Children(Transform transform)
	{
		if (!On(LessGarbage) || transform == null)
		{
			return transform.GetEnumerator();
		}
		return ChildWalker.Rent(transform);
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static string LimbName(UnityEngine.Object limb)
	{
		if (!On(LessGarbage) || limb == null)
		{
			return limb.name;
		}
		int instanceID = limb.GetInstanceID();
		if (!LimbNames.TryGetValue(instanceID, out var value))
		{
			value = (LimbNames[instanceID] = limb.name);
		}
		return value;
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static void SetColorIfSeen(Graphic graphic, Color color)
	{
		if (!On(HiddenUi) || !(graphic != null) || !(graphic.color.a <= 0f) || !(color.a <= 0f))
		{
			graphic.color = color;
		}
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static void SetFillIfSeen(Image image, float value)
	{
		if (On(HiddenUi) && image != null && image.color.a <= 0f)
		{
			_pendingFillImage = image;
			_pendingFill = value;
		}
		else
		{
			_pendingFillImage = null;
			image.fillAmount = value;
		}
	}

	private static IEnumerable<CodeInstruction> SwapSetter(IEnumerable<CodeInstruction> instructions, MethodInfo setter, string helper, int expected, string where)
	{
		List<CodeInstruction> list = instructions.ToList();
		int num = Enumerable.Count(list, (CodeInstruction c) => c.Calls(setter));
		if (num != expected)
		{
			Plugin.Log.LogWarning("Skip invisible HUD changes: " + where + " looks different (game updated?), so it's left as it is " + $"(found {num} of {expected} places).");
			return list;
		}
		foreach (CodeInstruction item in list)
		{
			if (item.Calls(setter))
			{
				item.opcode = OpCodes.Call;
				item.operand = AccessTools.Method(typeof(PerformanceFixes), helper);
			}
		}
		return list;
	}

	private static BuildingWork WorkOf(BuildingEntity building)
	{
		if (_buildingFieldMissing)
		{
			return BuildingWork.Some;
		}
		try
		{
			if (_buildingBody == null)
			{
				_buildingBody = AccessTools.FieldRefAccess<BuildingEntity, Rigidbody2D>("rb");
			}
			if (_buildingBody(building) == null)
			{
				return BuildingWork.NeverAny;
			}
		}
		catch
		{
			_buildingFieldMissing = true;
			Plugin.Log.LogWarning("Idle buildings: BuildingEntity looks different (game updated?); this fix is off.");
			return BuildingWork.Some;
		}
		if (!building.ignoreBodyOptimize)
		{
			return BuildingWork.Some;
		}
		return BuildingWork.NoneWhileHeld;
	}

	private static bool MaySkip(BuildingWork work)
	{
		return work switch
		{
			BuildingWork.NoneWhileHeld => !TogetherMod.Active, 
			BuildingWork.NeverAny => true, 
			_ => false, 
		};
	}

	private static void TryIdle(BuildingEntity building)
	{
		if (!_buildingsIdle || building == null || !building.enabled)
		{
			return;
		}
		BuildingWork work = WorkOf(building);
		if (!MaySkip(work))
		{
			return;
		}
		OtherMods.Hooks hooks = BuildingHooks(building);
		if (hooks != OtherMods.Hooks.Other)
		{
			if (TogetherMod.Active || hooks == OtherMods.Hooks.FindOnly)
			{
				PendingBuildings.Add((building, Time.frameCount));
			}
			else
			{
				SwitchOff(building, work);
			}
		}
	}

	private static void SwitchOff(BuildingEntity building, BuildingWork work)
	{
		building.enabled = false;
		if (IdleBuildings.Add(building) && work == BuildingWork.NoneWhileHeld)
		{
			HeldBuildings.Add(building);
		}
	}

	private static void LetGo(BuildingEntity building, int heldIndex, bool late)
	{
		if (IdleBuildings.Remove(building))
		{
			if (heldIndex < 0)
			{
				heldIndex = HeldBuildings.IndexOf(building);
			}
			if (heldIndex >= 0)
			{
				HeldBuildings.RemoveAt(heldIndex);
			}
			building.enabled = true;
			if (late)
			{
				HeldBuildingsWokenLate++;
			}
			else
			{
				HeldBuildingsWoken++;
			}
		}
	}

	private static void TakeHold(Component script)
	{
		if (_buildingsIdle && !_buildingFieldMissing && !(script == null))
		{
			BuildingEntity component = script.GetComponent<BuildingEntity>();
			if (!(component == null) && component.ignoreBodyOptimize && WorkOf(component) == BuildingWork.NoneWhileHeld)
			{
				TryIdle(component);
			}
		}
	}

	private static OtherMods.Hooks BuildingHooks(BuildingEntity building)
	{
		OtherMods.Hooks hooks = OtherMods.PerFrameHooks(building.GetType(), out var who);
		if (hooks == OtherMods.Hooks.Other)
		{
			OtherMods.Tell("Skip idle buildings", building.GetType().Name, who);
		}
		return hooks;
	}

	private static void WakeBuildings()
	{
		_buildingsIdle = false;
		PendingBuildings.Clear();
		foreach (BuildingEntity idleBuilding in IdleBuildings)
		{
			if (idleBuilding != null)
			{
				idleBuilding.enabled = true;
			}
		}
		IdleBuildings.Clear();
		HeldBuildings.Clear();
	}

	private static void UpdateIdleBuildings()
	{
		bool flag = On(IdleBuildingsFix) && !_buildingFieldMissing;
		if (flag != _buildingsIdle)
		{
			_buildingsIdle = flag;
			if (flag)
			{
				int frameCount = Time.frameCount;
				BuildingEntity[] array = UnityEngine.Object.FindObjectsOfType<BuildingEntity>();
				foreach (BuildingEntity buildingEntity in array)
				{
					if (buildingEntity.enabled && MaySkip(WorkOf(buildingEntity)) && BuildingHooks(buildingEntity) != OtherMods.Hooks.Other)
					{
						PendingBuildings.Add((buildingEntity, frameCount));
					}
				}
			}
			else
			{
				WakeBuildings();
			}
		}
		if (PendingBuildings.Count > 0)
		{
			int frameCount2 = Time.frameCount;
			for (int num = PendingBuildings.Count - 1; num >= 0; num--)
			{
				var (buildingEntity2, num2) = PendingBuildings[num];
				if (frameCount2 - num2 >= 2)
				{
					PendingBuildings.RemoveAt(num);
					if (_buildingsIdle && !(buildingEntity2 == null) && buildingEntity2.enabled)
					{
						BuildingWork work = WorkOf(buildingEntity2);
						if (MaySkip(work))
						{
							SwitchOff(buildingEntity2, work);
						}
					}
				}
			}
		}
		for (int num3 = Mathf.Min(HeldBuildings.Count, 8); num3 > 0; num3--)
		{
			if (_nextHeldCheck >= HeldBuildings.Count)
			{
				_nextHeldCheck = 0;
			}
			BuildingEntity buildingEntity3 = HeldBuildings[_nextHeldCheck];
			if (buildingEntity3 == null)
			{
				IdleBuildings.Remove(buildingEntity3);
				HeldBuildings.RemoveAt(_nextHeldCheck);
			}
			else if (!buildingEntity3.ignoreBodyOptimize)
			{
				LetGo(buildingEntity3, _nextHeldCheck, late: true);
			}
			else
			{
				_nextHeldCheck++;
			}
		}
		if (IdleBuildings.Count > 0 && Time.unscaledTime >= _nextBuildingPrune)
		{
			_nextBuildingPrune = Time.unscaledTime + 10f;
			IdleBuildings.RemoveWhere((BuildingEntity b) => b == null);
			HeldBuildings.RemoveAll((BuildingEntity b) => b == null);
		}
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static bool NoVariation(WorldGeneration world, ushort block)
	{
		if (!On(LessGarbage))
		{
			return world.GetBlockInfo(block).noVariation;
		}
		if ((object)world != _noVariationWorld)
		{
			_noVariationWorld = world;
			_noVariationKnown = new bool[_noVariationKnown.Length];
		}
		if (block >= _noVariationKnown.Length)
		{
			int newSize = Mathf.Max(64, block + 1);
			Array.Resize(ref _noVariation, newSize);
			Array.Resize(ref _noVariationKnown, newSize);
		}
		if (!_noVariationKnown[block])
		{
			_noVariation[block] = world.GetBlockInfo(block).noVariation;
			_noVariationKnown[block] = true;
		}
		return _noVariation[block];
	}

	private static List<Item> SharedReach()
	{
		if (_reach != null)
		{
			return _reach;
		}
		Body body = ((PlayerCamera.main != null) ? PlayerCamera.main.body : null);
		if (body == null)
		{
			return null;
		}
		List<Item> allItemsThorough = body.GetAllItemsThorough();
		Collider2D[] array = Physics2D.OverlapCircleAll(body.transform.position, 10f, LayerMask.GetMask("Item"));
		for (int i = 0; i < array.Length; i++)
		{
			if (array[i].TryGetComponent<Item>(out var component) && body.DoPickupCheck(component, noAlerts: true))
			{
				allItemsThorough.Add(component);
			}
		}
		_reach = allItemsThorough;
		return allItemsThorough;
	}

	private static string Distort(string str, float amount, string chars)
	{
		for (int i = 0; i < 2; i++)
		{
			if (DistortAmount[i] == amount && (object)DistortChars[i] == chars && string.Equals(DistortIn[i], str, StringComparison.Ordinal))
			{
				return DistortOut[i];
			}
		}
		int length = str.Length;
		if (_distortRolls.Length < length)
		{
			int num = _distortRolls.Length;
			Array.Resize(ref _distortRolls, Math.Max(length, num * 2));
			for (int j = num; j < _distortRolls.Length; j++)
			{
				_distortRolls[j] = (float)new System.Random(j).NextDouble();
			}
		}
		if (!string.Equals(_distortPicksFrom, chars, StringComparison.Ordinal))
		{
			_distortPicksFrom = chars;
			_distortPicks = new char[0];
		}
		if (_distortPicks.Length < length)
		{
			int num2 = _distortPicks.Length;
			Array.Resize(ref _distortPicks, Math.Max(length, num2 * 2));
			for (int k = num2; k < _distortPicks.Length; k++)
			{
				_distortPicks[k] = chars[new System.Random(k + 128).Next(0, chars.Length)];
			}
		}
		char[] array = str.ToCharArray();
		bool flag = false;
		for (int l = 0; l < length; l++)
		{
			bool flag2;
			switch (str[l])
			{
			case '<':
				flag = true;
				flag2 = false;
				break;
			case '>':
				flag = false;
				flag2 = false;
				break;
			default:
				flag2 = !flag;
				break;
			}
			if ((_distortRolls[l] < amount) & flag2)
			{
				array[l] = _distortPicks[l];
			}
		}
		string text = new string(array);
		DistortIn[_distortNext] = str;
		DistortOut[_distortNext] = text;
		DistortAmount[_distortNext] = amount;
		DistortChars[_distortNext] = chars;
		_distortNext ^= 1;
		return text;
	}

	private static bool GridLinecast(ushort[,] blocks, float halfWidth, float halfHeight, long width, long height, Vector2 startWorld, Vector2 endWorld, out Vector2 hitEntryPosition, out float distance)
	{
		hitEntryPosition = Vector2.zero;
		distance = 0f;
		Vector2 normalized = (endWorld - startWorld).normalized;
		Vector2 vector = new Vector2(startWorld.x + halfWidth, startWorld.y + halfHeight);
		int num = Mathf.FloorToInt(vector.x);
		int num2 = Mathf.FloorToInt(vector.y);
		int num3 = ((normalized.x > 0f) ? 1 : (-1));
		int num4 = ((normalized.y > 0f) ? 1 : (-1));
		float num5 = ((normalized.x == 0f) ? float.MaxValue : Mathf.Abs(1f / normalized.x));
		float num6 = ((normalized.y == 0f) ? float.MaxValue : Mathf.Abs(1f / normalized.y));
		float num7 = ((normalized.x > 0f) ? ((Mathf.Floor(vector.x + 1f) - vector.x) * num5) : ((vector.x - Mathf.Floor(vector.x)) * num5));
		float num8 = ((normalized.y > 0f) ? ((Mathf.Floor(vector.y + 1f) - vector.y) * num6) : ((vector.y - Mathf.Floor(vector.y)) * num6));
		float num9 = 0f;
		float num10 = Vector2.Distance(startWorld, endWorld);
		while (num >= 0 && num2 >= 0 && num < width && num2 < height)
		{
			int num11 = blocks[num, num2];
			if (num11 > 0 && num11 != 7)
			{
				bool flag = false;
				if (num + 1 < width)
				{
					int num12 = blocks[num + 1, num2];
					flag = num12 == 0 || num12 == 7;
				}
				if (!flag && num - 1 >= 0)
				{
					int num13 = blocks[num - 1, num2];
					flag = num13 == 0 || num13 == 7;
				}
				if (!flag && num2 + 1 < height)
				{
					int num14 = blocks[num, num2 + 1];
					flag = num14 == 0 || num14 == 7;
				}
				if (!flag && num2 - 1 >= 0)
				{
					int num15 = blocks[num, num2 - 1];
					flag = num15 == 0 || num15 == 7;
				}
				if (!flag)
				{
					Vector2 vector2 = vector + normalized * num9;
					hitEntryPosition = new Vector2(vector2.x - halfWidth, vector2.y - halfHeight);
					distance = Vector2.Distance(startWorld, hitEntryPosition);
					return true;
				}
			}
			if (num7 < num8)
			{
				num9 = num7;
				num7 += num5;
				num += num3;
			}
			else
			{
				num9 = num8;
				num8 += num6;
				num2 += num4;
			}
			if (num9 > num10)
			{
				break;
			}
		}
		return false;
	}

	private static Vector2[] RayDirections(int count)
	{
		if (count == _rayDirectionsFor)
		{
			return _rayDirections;
		}
		float num = count;
		int num2 = 0;
		for (int i = 0; (float)i < num; i++)
		{
			num2++;
		}
		Vector2[] array = new Vector2[num2];
		for (int j = 0; j < num2; j++)
		{
			float f = (float)j / num * MathF.PI * 2f;
			array[j] = new Vector2(Mathf.Cos(f), Mathf.Sin(f));
		}
		_rayDirections = array;
		_rayDirectionsFor = count;
		return array;
	}

	private static bool RayLoopOurs(WorldGeneration world)
	{
		if (_rayLoopChecked && (object)world == _rayLoopCheckedFor)
		{
			return _rayLoopOurs;
		}
		_rayLoopChecked = true;
		_rayLoopCheckedFor = world;
		_rayLoopOurs = true;
		string text = null;
		try
		{
			Patches patchInfo = Harmony.GetPatchInfo(AccessTools.Method(typeof(WorldGeneration), "Linecast"));
			if (patchInfo != null)
			{
				foreach (string owner in patchInfo.Owners)
				{
					if (!owner.StartsWith("comfortsunknown.", StringComparison.Ordinal))
					{
						text = owner;
					}
				}
			}
			Patches patchInfo2 = Harmony.GetPatchInfo(AccessTools.Method(typeof(PlayerCamera), "HandleLineOfSight"));
			if (patchInfo2 != null)
			{
				foreach (Patch transpiler in patchInfo2.Transpilers)
				{
					if (!transpiler.owner.StartsWith("comfortsunknown.", StringComparison.Ordinal))
					{
						text = transpiler.owner;
					}
				}
			}
		}
		catch
		{
			text = "(couldn't tell)";
		}
		if (text == null)
		{
			return true;
		}
		_rayLoopOurs = false;
		if (!_rayLoopTold)
		{
			_rayLoopTold = true;
			Plugin.Log.LogInfo("Faster line of sight: another mod (" + text + ") changes the line of sight's rays, so the game's own loop casts them.");
		}
		return false;
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static List<Vector2> HitPointList()
	{
		if (!On(LineOfSight))
		{
			return new List<Vector2>();
		}
		HitPoints.Clear();
		return HitPoints;
	}

	private static void BuildMask(Mesh mesh, Vector2 playerPos, List<Vector2> hitPoints, float farDistance)
	{
		int count = hitPoints.Count;
		if (_maskCorners.Length < count * 2)
		{
			_maskCorners = new Vector3[count * 2];
		}
		Vector3[] maskCorners = _maskCorners;
		bool flag = _farPointsKnown && hitPoints == HitPoints && FarPoints.Count == count;
		for (int i = 0; i < count; i++)
		{
			Vector2 vector = hitPoints[i];
			maskCorners[i] = (flag ? FarPoints[i] : (vector + (vector - playerPos).normalized * farDistance));
			maskCorners[i + count] = vector;
		}
		int num;
		if ((object)mesh == _maskMesh && _maskPoints == count)
		{
			num = ((mesh.vertexCount == count * 2) ? 1 : 0);
			if (num != 0)
			{
				goto IL_00d2;
			}
		}
		else
		{
			num = 0;
		}
		_maskMesh = null;
		mesh.Clear();
		goto IL_00d2;
		IL_00d2:
		mesh.SetVertices(maskCorners, 0, count * 2);
		if (num == 0)
		{
			if (_maskTriangles.Length != count * 6)
			{
				_maskTriangles = new int[count * 6];
				_maskTexture = new Vector2[count * 2];
				int j = 0;
				int num2 = 0;
				for (; j < count; j++)
				{
					int num3 = (j + 1) % count;
					_maskTriangles[num2++] = j;
					_maskTriangles[num2++] = num3;
					_maskTriangles[num2++] = num3 + count;
					_maskTriangles[num2++] = j;
					_maskTriangles[num2++] = num3 + count;
					_maskTriangles[num2++] = j + count;
					_maskTexture[j] = new Vector2((float)j / (float)count, 1f);
					_maskTexture[j + count] = new Vector2((float)j / (float)count, 0f);
				}
			}
			if (_maskWithTexture == 1)
			{
				mesh.SetUVs(0, _maskTexture);
			}
			mesh.SetTriangles(_maskTriangles, 0);
			_maskMesh = mesh;
			_maskPoints = count;
		}
		else
		{
			mesh.RecalculateBounds();
		}
		mesh.RecalculateNormals();
	}

	private static void CompareMask(Mesh game, Vector2 playerPos, List<Vector2> hitPoints, float farDistance)
	{
		string text;
		try
		{
			List<Vector2> list = new List<Vector2>();
			game.GetUVs(0, list);
			_maskWithTexture = ((list.Count > 0) ? 1 : 0);
			if (_maskCompared == null)
			{
				_maskCompared = new Mesh
				{
					name = "VisionMask (compared)",
					hideFlags = HideFlags.HideAndDontSave
				};
			}
			Mesh maskCompared = _maskCompared;
			BuildMask(maskCompared, playerPos, hitPoints, farDistance);
			_maskMesh = null;
			List<Vector2> list2 = new List<Vector2>();
			maskCompared.GetUVs(0, list2);
			text = MaskDifference(game.vertices, maskCompared.vertices, "corners") ?? MaskDifference(list, list2, "texture positions") ?? (Enumerable.SequenceEqual(game.triangles, maskCompared.triangles) ? null : "triangles") ?? MaskDifference(game.normals, maskCompared.normals, "normals") ?? MaskDifference(new Vector3[2]
			{
				game.bounds.center,
				game.bounds.extents
			}, new Vector3[2]
			{
				maskCompared.bounds.center,
				maskCompared.bounds.extents
			}, "bounds") ?? ((game.subMeshCount == maskCompared.subMeshCount) ? null : "sub-meshes");
		}
		catch (Exception ex)
		{
			text = "the compare failed: " + ex.Message;
		}
		if (text != null)
		{
			_maskDiffers = true;
			_maskMesh = null;
			Plugin.Log.LogWarning("Faster line of sight: the game builds the darkness mesh differently (" + text + "; game updated?), so the game builds it itself.");
		}
	}

	private static string MaskDifference(IList<Vector3> game, IList<Vector3> ours, string what)
	{
		if (game.Count != ours.Count)
		{
			return $"{what}: {ours.Count}, the game's {game.Count}";
		}
		for (int i = 0; i < game.Count; i++)
		{
			if (!SameFloat(game[i].x, ours[i].x) || !SameFloat(game[i].y, ours[i].y) || !SameFloat(game[i].z, ours[i].z))
			{
				return $"{what}: number {i} of {game.Count}";
			}
		}
		return null;
	}

	private static string MaskDifference(IList<Vector2> game, IList<Vector2> ours, string what)
	{
		if (game.Count != ours.Count)
		{
			return $"{what}: {ours.Count}, the game's {game.Count}";
		}
		for (int i = 0; i < game.Count; i++)
		{
			if (!SameFloat(game[i].x, ours[i].x) || !SameFloat(game[i].y, ours[i].y))
			{
				return $"{what}: number {i} of {game.Count}";
			}
		}
		return null;
	}

	private static bool SameFloat(float a, float b)
	{
		return BitConverter.SingleToInt32Bits(a) == BitConverter.SingleToInt32Bits(b);
	}

	private static void AreaChanged(WorldGeneration world, float left, float bottom, float right, float top, MethodBase writer)
	{
		_changePlaced = writer;
		if (_losValid && (object)world == _losWorld)
		{
			float num = Mathf.Max(0f, Mathf.Max(left - _losPosition.x, _losPosition.x - right));
			float num2 = Mathf.Max(0f, Mathf.Max(bottom - _losPosition.y, _losPosition.y - top));
			if (num * num + num2 * num2 > 2916f)
			{
				LosFarChanges++;
				return;
			}
		}
		_blockChanges++;
	}

	private static void BlocksChanged(WorldGeneration world, int x0, int y0, int x1, int y1, MethodBase writer)
	{
		float num = world.halfWidth;
		float num2 = world.halfHeight;
		AreaChanged(world, (float)x0 - num, (float)y0 - num2, (float)(x1 + 1) - num, (float)(y1 + 1) - num2, writer);
	}

	private static bool UpdateWarningArrow(PlayerCamera pc)
	{
		if (_warnMissing)
		{
			return false;
		}
		try
		{
			if (_warnTime == null)
			{
				_warnTime = AccessTools.FieldRefAccess<PlayerCamera, float>("soundCannonWarnTime");
				_warnFrom = AccessTools.FieldRefAccess<PlayerCamera, Vector2>("soundCannonPos");
			}
		}
		catch
		{
			_warnMissing = true;
			return false;
		}
		SpriteRenderer soundCannonWarn = pc.soundCannonWarn;
		if (soundCannonWarn == null)
		{
			return false;
		}
		ref float reference = ref _warnTime(pc);
		reference -= Time.deltaTime;
		if (reference > 0f)
		{
			float num = reference * 0.2f;
			soundCannonWarn.color = Color.Lerp(soundCannonWarn.color, new Color(1f, num, num, 0.3f + (1f - reference * 0.2f) * 0.7f), Time.deltaTime * 8f);
			soundCannonWarn.transform.eulerAngles = new Vector3(0f, 0f, Vector2.SignedAngle(Vector2.down, (_warnFrom(pc) - (Vector2)pc.body.transform.position).normalized));
		}
		else
		{
			soundCannonWarn.color = Color.Lerp(soundCannonWarn.color, Color.clear, Time.deltaTime * 8f);
		}
		return true;
	}

	private static List<Ingredient> LookAtIngredients()
	{
		ForgetIngredients();
		if (MatchingShared(out _ingredientsPicked))
		{
			return null;
		}
		Body body = PlayerCamera.main.body;
		List<Item> allItemsThorough = body.GetAllItemsThorough();
		Collider2D[] array = Physics2D.OverlapCircleAll(body.transform.position, 10f, LayerMask.GetMask("Item"));
		for (int i = 0; i < array.Length; i++)
		{
			if (array[i].TryGetComponent<Item>(out var component) && body.DoPickupCheck(component, noAlerts: true))
			{
				allItemsThorough.Add(component);
			}
		}
		foreach (Item item in allItemsThorough)
		{
			item.TryGetComponent<WaterContainerItem>(out var component2);
			Ingredients.Add(new Ingredient
			{
				Item = item,
				Id = item.id,
				Condition = item.condition,
				Skipped = item.favourited,
				Water = component2,
				Full = (item.TryGetComponent<Container>(out var component3) && component3.itemCount > 0)
			});
		}
		if (_ingredientsPicked)
		{
			Reachable.AddRange(allItemsThorough);
		}
		return Ingredients;
	}

	private static void ForgetIngredients()
	{
		Ingredients.Clear();
		Reachable.Clear();
		UsedUp.Clear();
	}

	private static bool CanMake(Recipe recipe, List<Ingredient> have)
	{
		UsedUp.Clear();
		foreach (RecipeItem item in recipe.items)
		{
			Ingredient ingredient = Match(item, have);
			if (ingredient == null)
			{
				return false;
			}
			if (item.destroyItem && !item.isLiquid && !_ingredientsPicked)
			{
				UsedUp.Add(ingredient.Item);
			}
		}
		if (!_ingredientsPicked)
		{
			return true;
		}
		foreach (RecipeItem item2 in recipe.items)
		{
			Item matchingItem = item2.GetMatchingItem(Reachable, UsedUp);
			if (matchingItem == null)
			{
				return false;
			}
			if (item2.destroyItem && !item2.isLiquid)
			{
				UsedUp.Add(matchingItem);
			}
		}
		return true;
	}

	private static Ingredient Match(RecipeItem need, List<Ingredient> have)
	{
		foreach (Ingredient item in have)
		{
			if (item.Skipped || (!need.isLiquid && item.Id == need.ignoredId))
			{
				continue;
			}
			if (need.isLiquid)
			{
				if (item.Water == null || UsedUp.Contains(item.Item))
				{
					continue;
				}
				if (need.specific)
				{
					if (item.Water.AmountOf(need.specificId) >= need.minimumCondition)
					{
						return item;
					}
					continue;
				}
				foreach (LiquidStack item2 in item.Water.stack)
				{
					Liquids.Registry.TryGetValue(item2.liquidId, out var value);
					if (Item.GetQualityThatMeetsCriteria(need.quality, value.GetScaledQualities(item2.amount)) != null)
					{
						return item;
					}
				}
			}
			else if (!item.Full && (!need.specific || !(item.Id != need.specificId)) && item.Condition >= need.minimumCondition && (!need.noMaxCondition || item.Condition < 0.991f))
			{
				Ingredient ingredient = item;
				ItemInfo itemInfo = ingredient.Stats ?? (ingredient.Stats = item.Item.Stats);
				if ((need.specific || Meets(need.quality, itemInfo.qualities)) && (!itemInfo.destroyAtZeroCondition || item.Condition > 0f) && !UsedUp.Contains(item.Item))
				{
					return item;
				}
			}
		}
		return null;
	}

	private static bool Meets(CraftingQuality wanted, List<CraftingQuality> has)
	{
		if (has == null)
		{
			return false;
		}
		foreach (CraftingQuality ha in has)
		{
			if (ha.id == wanted.id && ha.amount >= wanted.amount)
			{
				return true;
			}
		}
		return false;
	}

	private static bool MatchingShared(out bool picked)
	{
		picked = false;
		(Type, string)[] array = new (Type, string)[3]
		{
			(typeof(Recipe), "GetItemsForRecipe"),
			(typeof(RecipeItem), "GetMatchingItem"),
			(typeof(Item), "GetQualityThatMeetsCriteria")
		};
		for (int i = 0; i < array.Length; i++)
		{
			(Type, string) tuple = array[i];
			Type item = tuple.Item1;
			string item2 = tuple.Item2;
			MethodInfo methodInfo = AccessTools.Method(item, item2);
			if (methodInfo == null)
			{
				return true;
			}
			foreach (string item3 in OtherPatchers(methodInfo))
			{
				if (item3 != "comfortsunknown.qol" || item2 != "GetMatchingItem")
				{
					return true;
				}
				picked = true;
			}
		}
		return false;
	}

	private static IEnumerable<string> OtherPatchers(MethodBase method)
	{
		Patches patchInfo = Harmony.GetPatchInfo(method);
		if (patchInfo != null)
		{
			return patchInfo.Owners.Where((string o) => o != "comfortsunknown.performance" && !o.StartsWith("comfortsunknown.profiler", StringComparison.Ordinal));
		}
		return Enumerable.Empty<string>();
	}

	internal static List<Recipe> MakeableNow()
	{
		List<Ingredient> have = LookAtIngredients();
		List<Recipe> result = ((have == null) ? null : Recipes.recipes.Where((Recipe r) => CanMake(r, have)).ToList());
		ForgetIngredients();
		return result;
	}

	private static bool RecipeListFields()
	{
		if (_recipeListMissing)
		{
			return false;
		}
		if (_recipeCategory != null)
		{
			return true;
		}
		try
		{
			if (_recipeBoxes == null)
			{
				_recipeBoxes = AccessTools.FieldRefAccess<PlayerCamera, List<GameObject>>("recipeObjects");
			}
			_recipeItemFilter = AccessTools.FieldRefAccess<PlayerCamera, Item>("recipeItemFilter");
			_recipeCategory = AccessTools.FieldRefAccess<PlayerCamera, Recipes.RecipeCategory?>("selectedRecipeCategory");
			return true;
		}
		catch (Exception ex)
		{
			_recipeListMissing = true;
			Plugin.Log.LogWarning("Faster crafting list: the game's recipe list looks different (game updated?), so it's made the game's way: " + ex.Message);
			return false;
		}
	}

	private static bool RecipeListShared()
	{
		if (_recipeListShared.HasValue)
		{
			return _recipeListShared.Value;
		}
		List<string> list = (from o in OtherPatchers(AccessTools.Method(typeof(PlayerCamera), "RefreshRecipeList"))
			where !RecipeListMods.Contains(o)
			select o).ToList();
		Type[] nestedTypes = typeof(PlayerCamera).GetNestedTypes(AccessTools.all);
		for (int num = 0; num < nestedTypes.Length; num++)
		{
			MethodInfo[] methods = nestedTypes[num].GetMethods(AccessTools.all | BindingFlags.DeclaredOnly);
			foreach (MethodInfo methodInfo in methods)
			{
				if (!methodInfo.Name.Contains("RefreshRecipeList"))
				{
					continue;
				}
				foreach (string item in OtherPatchers(methodInfo))
				{
					if (item != "comfortsunknown.qol" || !FindRecipePlans())
					{
						list.Add(item);
					}
				}
			}
		}
		_recipeListShared = list.Count > 0;
		if (list.Count > 0)
		{
			Plugin.Log.LogInfo("Faster crafting list: " + string.Join(", ", list.Distinct()) + " also works on the recipe list, so every recipe's box is made at once, as the game does.");
		}
		return list.Count > 0;
	}

	private static bool FindRecipePlans()
	{
		if (_recipePlans != null)
		{
			return true;
		}
		try
		{
			MethodInfo method = AccessTools.Method(AccessTools.TypeByName("ComfortsUnknown.Features.CraftPlanner"), "For", new Type[1] { typeof(Recipe) });
			_recipePlans = (Func<Recipe, object>)Delegate.CreateDelegate(typeof(Func<Recipe, object>), method);
			return true;
		}
		catch (Exception)
		{
			return false;
		}
	}

	private static void RefreshVisibleRecipes(PlayerCamera pc)
	{
		Color color = Color.white;
		Color color2 = new Color(0.3f, 0.3f, 0.3f);
		if (PlayerCamera.clearerRecipes)
		{
			color = new Color(0.5f, 1f, 0.5f);
			color2 = new Color(0.5f, 0f, 0f);
		}
		ref List<GameObject> reference = ref _recipeBoxes(pc);
		if (reference != null)
		{
			foreach (GameObject item in reference)
			{
				UnityEngine.Object.Destroy(item);
			}
		}
		reference = new List<GameObject>();
		ref Item reference2 = ref _recipeItemFilter(pc);
		List<Ingredient> list = LookAtIngredients();
		List<Recipe> visibleRecipes = Recipes.GetVisibleRecipes(reference2);
		Recipes.RecipeCategory? recipeCategory = _recipeCategory(pc);
		string recipeFilter = pc.recipeFilter;
		bool flag = !string.IsNullOrEmpty(recipeFilter) && !reference2;
		bool flag2 = recipeCategory.HasValue && string.IsNullOrEmpty(recipeFilter) && !reference2;
		List<RecipeEntry> list2 = new List<RecipeEntry>(visibleRecipes.Count);
		for (int i = 0; i < visibleRecipes.Count; i++)
		{
			Recipe recipe = visibleRecipes[i];
			if ((!flag2 || recipe.category == recipeCategory.Value) && (!flag || recipe.simpleName.Contains(recipeFilter, StringComparison.OrdinalIgnoreCase)))
			{
				bool flag3 = ((list != null) ? CanMake(recipe, list) : (recipe.GetItemsForRecipe() != null));
				if (!flag3 && _recipePlans != null)
				{
					flag3 = _recipePlans(recipe) != null;
				}
				list2.Add(new RecipeEntry
				{
					Recipe = recipe,
					Can = flag3,
					Order = i,
					Color = (flag3 ? color : color2),
					IntColor = pc.RecipeINTToColor(recipe.INT)
				});
			}
		}
		ForgetIngredients();
		list2.Sort(RecipeOrder);
		_recipeEntries = list2;
		_recipeNamesKnown = false;
		_recipeEntryBoxes = reference;
		_recipeCamera = pc;
		_recipeBoxesLeft = list2.Count;
		if ((object)_recipeScroll != pc.recipeScrollRect)
		{
			_recipeScroll = pc.recipeScrollRect;
			_recipeScroll.onValueChanged.AddListener(RecipeListScrolled);
		}
		pc.recipeListContent.sizeDelta = new Vector2(1f, (float)list2.Count * 64f);
		if (list2.Count > 0)
		{
			MakeRecipeBox(0);
			RectTransform component = reference[0].GetComponent<RectTransform>();
			_boxTop = component.localPosition.y + component.rect.yMax;
			_boxBottom = component.localPosition.y + component.rect.yMin;
			MakeRecipesInView();
		}
		reference2 = null;
		pc.RefreshCurrentlySelectedRecipe();
	}

	private static void LookAtRecipeNames()
	{
		if (_recipeNamesKnown)
		{
			return;
		}
		_recipeNamesKnown = true;
		_canName = (_cannotName = null);
		int num = 0;
		foreach (RecipeEntry recipeEntry in _recipeEntries)
		{
			if (!recipeEntry.Made)
			{
				continue;
			}
			if (num >= _recipeEntryBoxes.Count)
			{
				break;
			}
			GameObject gameObject = _recipeEntryBoxes[num++];
			if (!(gameObject == null) && !(recipeEntry.Can ? _canName : _cannotName).HasValue)
			{
				Color color = gameObject.transform.GetChild(0).GetComponent<TextMeshProUGUI>().color;
				if (recipeEntry.Can)
				{
					_canName = color;
				}
				else
				{
					_cannotName = color;
				}
			}
		}
	}

	private static void MakeRecipeBox(int i)
	{
		RecipeEntry recipeEntry = _recipeEntries[i];
		if (!recipeEntry.Made)
		{
			recipeEntry.Made = true;
			_recipeBoxesLeft--;
			PlayerCamera pc = _recipeCamera;
			Recipe recipe = recipeEntry.Recipe;
			GameObject gameObject = Utils.Create("Special/RecipeBox", pc.recipeListContent);
			gameObject.GetComponent<RectTransform>().anchoredPosition = new Vector2(-9f, -i * 64);
			TextMeshProUGUI component = gameObject.transform.GetChild(0).GetComponent<TextMeshProUGUI>();
			component.text = recipe.fullName;
			component.color = ((!_recipeNamesKnown) ? ((Color?)null) : (recipeEntry.Can ? _canName : _cannotName)) ?? recipeEntry.Color;
			TextMeshProUGUI component2 = gameObject.transform.GetChild(1).GetComponent<TextMeshProUGUI>();
			component2.text = recipe.INT.ToString();
			component2.color = recipeEntry.IntColor;
			(Sprite, Color) resultSprite = recipe.resultSprite;
			Sprite item = resultSprite.Item1;
			Color item2 = resultSprite.Item2;
			Image component3 = gameObject.transform.GetChild(2).GetComponent<Image>();
			component3.sprite = item;
			component3.color = item2;
			component3.GetComponent<RectTransform>().sizeDelta = PlayerCamera.ImageSizeDelta(item.texture, 3f, 42f);
			gameObject.GetComponent<Image>().color = recipeEntry.Color;
			int index = recipe.index;
			gameObject.GetComponent<Button>().onClick.AddListener(() =>
			{
				pc.SelectRecipe(index);
			});
			UITooltip uITooltip = gameObject.AddComponent<UITooltip>();
			uITooltip.skipLocale = true;
			uITooltip.tipName = recipe.simpleName;
			uITooltip.tipDesc = recipe.description;
			_recipeEntryBoxes.Add(gameObject);
			RecipeBoxesMade++;
		}
	}

	private static void RecipeListScrolled(Vector2 at)
	{
		if (_recipeBoxesLeft <= 0)
		{
			return;
		}
		int count = _recipeEntryBoxes.Count;
		try
		{
			LookAtRecipeNames();
			if (_recipeCamera == null || _recipeCamera.recipeListContent == null)
			{
				ForgetRecipeEntries();
			}
			else if (On(FasterCraftingList))
			{
				MakeRecipesInView();
			}
			else
			{
				MakeRecipesLeft();
			}
		}
		catch (Exception e)
		{
			RecipeBoxFailed(e);
		}
		if (_recipeEntryBoxes != null && On(FasterCraftingList))
		{
			for (int i = count; i < _recipeEntryBoxes.Count; i++)
			{
				QuietRecipeBox(_recipeEntryBoxes[i]);
			}
		}
	}

	private static void MakeRecipesInView()
	{
		if (_recipeBoxesLeft <= 0)
		{
			return;
		}
		RectTransform recipeListContent = _recipeCamera.recipeListContent;
		RectTransform rectTransform = ((_recipeScroll.viewport != null) ? _recipeScroll.viewport : ((RectTransform)_recipeScroll.transform));
		Rect rect = rectTransform.rect;
		float y = recipeListContent.InverseTransformPoint(rectTransform.TransformPoint(new Vector3(0f, rect.yMin))).y;
		float y2 = recipeListContent.InverseTransformPoint(rectTransform.TransformPoint(new Vector3(0f, rect.yMax))).y;
		float num = Mathf.Min(y, y2) - 64f;
		float num2 = Mathf.Max(y, y2) + 64f;
		if (float.IsNaN(num) || float.IsInfinity(num) || float.IsNaN(num2) || float.IsInfinity(num2))
		{
			MakeRecipesLeft();
			return;
		}
		int num3 = Mathf.Max(0, Mathf.FloorToInt((_boxBottom - num2) / 64f));
		int num4 = Mathf.Min(_recipeEntries.Count - 1, Mathf.CeilToInt((_boxTop - num) / 64f));
		for (int i = num3; i <= num4; i++)
		{
			MakeRecipeBox(i);
		}
	}

	private static void MakeRecipesLeft()
	{
		if (_recipeEntries != null && _recipeBoxesLeft > 0 && !(_recipeCamera == null) && !(_recipeCamera.recipeListContent == null))
		{
			LookAtRecipeNames();
			for (int i = 0; i < _recipeEntries.Count; i++)
			{
				MakeRecipeBox(i);
			}
		}
	}

	private static void ForgetRecipeEntries()
	{
		_recipeEntries = null;
		_recipeEntryBoxes = null;
		_recipeBoxesLeft = 0;
	}

	private static void RecipeBoxFailed(Exception e)
	{
		if (!_recipeBoxFailed)
		{
			_recipeBoxFailed = true;
			Plugin.Log.LogWarning($"Faster crafting list: a recipe's box couldn't be made: {e}");
		}
	}

	private static void QuietRecipeParts(PlayerCamera pc)
	{
		RecipePartsQuiet.Clear();
		RecipeTextsQuiet.Clear();
		if (!On(FasterCraftingList) || pc == null || _recipeBoxesMissing)
		{
			return;
		}
		if (_recipeBoxes == null)
		{
			try
			{
				_recipeBoxes = AccessTools.FieldRefAccess<PlayerCamera, List<GameObject>>("recipeObjects");
			}
			catch (Exception)
			{
				_recipeBoxesMissing = true;
				Plugin.Log.LogWarning("Faster crafting list: the game's recipe boxes weren't found (game updated?), so the mouse checks are left as they are.");
				return;
			}
		}
		List<GameObject> list = _recipeBoxes(pc);
		if (list == null)
		{
			return;
		}
		foreach (GameObject item in list)
		{
			QuietRecipeBox(item);
		}
	}

	private static void QuietRecipeBox(GameObject box)
	{
		if (box == null || box.GetComponent<Button>() == null)
		{
			return;
		}
		Graphic[] componentsInChildren = box.GetComponentsInChildren<Graphic>(includeInactive: true);
		foreach (Graphic graphic in componentsInChildren)
		{
			if (!(graphic.gameObject == box) && graphic.raycastTarget && graphic.GetComponent<IEventSystemHandler>() == null && !(graphic.GetComponent<UITooltip>() != null) && !(graphic.GetComponent<InvButton>() != null))
			{
				graphic.raycastTarget = false;
				RecipePartsQuiet.Add(graphic);
				if (graphic is TMP_Text)
				{
					RecipeTextsQuiet.Add(graphic.GetInstanceID());
				}
			}
		}
	}

	private static void UpdateRecipeParts()
	{
		bool flag = On(FasterCraftingList);
		if (flag == _recipePartsWanted)
		{
			return;
		}
		if (!flag)
		{
			WakeRecipeParts();
			PlayerCamera main = PlayerCamera.main;
			if (main != null && main.craftingPanel != null && main.craftingPanel.activeSelf)
			{
				MakeRecipesLeft();
			}
			else
			{
				ForgetRecipeEntries();
			}
		}
		else
		{
			_recipePartsWanted = true;
			PlayerCamera main2 = PlayerCamera.main;
			if (main2 != null && main2.craftingPanel != null && main2.craftingPanel.activeSelf)
			{
				QuietRecipeParts(main2);
			}
		}
	}

	private static void WakeRecipeParts()
	{
		_recipePartsWanted = false;
		foreach (Graphic item in RecipePartsQuiet)
		{
			if (item != null)
			{
				item.raycastTarget = true;
			}
		}
		RecipePartsQuiet.Clear();
		RecipeTextsQuiet.Clear();
	}

	private static void StartSightAhead()
	{
		if (SightAlone || !On(LineOfSight) || _gridMissing || _gridBlocks == null || !WorldGeneration.lineOfSightEnabled || Environment.ProcessorCount < 2)
		{
			return;
		}
		WorldGeneration world = WorldGeneration.world;
		PlayerCamera main = PlayerCamera.main;
		Body body = ((main != null) ? main.body : null);
		if (world == null || body == null || !world.worldExists || world.generatingWorld || !RayLoopOurs(world))
		{
			return;
		}
		Vector2 vector = body.transform.position;
		if ((!_losValid || (object)world != _losWorld || !vector.Equals(_losPosition) || PlayerCamera.lineOfSightRes != _losRays || _blockChanges != _losBlockChanges) && !Tradeoffs.SkipLineOfSightThisFrame(_losRedrawnAt))
		{
			ushort[,] array = _gridBlocks(world);
			if (array != null)
			{
				StartRays(world, array, vector);
			}
		}
	}

	private static SightJob StartRays(WorldGeneration world, ushort[,] blocks, Vector2 from)
	{
		Vector2[] array = RayDirections(PlayerCamera.lineOfSightRes);
		SightJob sightJob = _sight;
		if (sightJob != null)
		{
			Volatile.Write(ref sightJob.Next, sightJob.Groups);
		}
		if (sightJob == null || sightJob.Directions != array || !sightJob.AllFinished())
		{
			sightJob = new SightJob(array);
		}
		sightJob.Blocks = blocks;
		sightJob.HalfWidth = world.halfWidth;
		sightJob.HalfHeight = world.halfHeight;
		sightJob.Width = world.width;
		sightJob.Height = world.height;
		sightJob.From = from;
		sightJob.FarDistance = _farDistance;
		sightJob.BlockChanges = _blockChanges;
		sightJob.FarChanges = LosFarChanges;
		sightJob.Frame = Time.frameCount;
		for (int i = 0; i < sightJob.Groups; i++)
		{
			sightJob.Finished[i] = 0;
		}
		Volatile.Write(ref _sight, sightJob);
		Volatile.Write(ref sightJob.Next, 0);
		WakeSightHelper();
		return sightJob;
	}

	private static void WakeSightHelper()
	{
		if (SightAlone)
		{
			return;
		}
		if (_sightWake == null)
		{
			if (_sightThreadFailed)
			{
				return;
			}
			try
			{
				_sightWake = new AutoResetEvent(initialState: false);
				Thread thread = new Thread(SightHelper, 262144);
				thread.IsBackground = true;
				thread.Name = "Line of sight";
				thread.Start();
			}
			catch (Exception ex)
			{
				_sightThreadFailed = true;
				_sightWake = null;
				Plugin.Log.LogInfo("Faster line of sight: no helper thread here, so the game's thread casts every ray: " + ex.Message);
				return;
			}
		}
		_sightWake.Set();
	}

	private static void SightHelper()
	{
		AutoResetEvent sightWake = _sightWake;
		while (true)
		{
			sightWake.WaitOne();
			try
			{
				SightJob sightJob = Volatile.Read(ref _sight);
				if (sightJob != null)
				{
					Interlocked.Add(ref SightHelped, CastGroups(sightJob));
				}
			}
			catch (Exception)
			{
			}
		}
	}

	private static int CastGroups(SightJob job)
	{
		int num = 0;
		while (true)
		{
			int num2 = Interlocked.Increment(ref job.Next) - 1;
			if (num2 < 0 || num2 >= job.Groups)
			{
				break;
			}
			CastGroup(job, num2);
			num++;
		}
		return num;
	}

	private static void CastGroup(SightJob job, int group)
	{
		ushort[,] blocks = job.Blocks;
		Vector2[] directions = job.Directions;
		Vector2 vector = job.From;
		int num = Math.Min(directions.Length, (group + 1) * 32);
		for (int i = group * 32; i < num; i++)
		{
			Vector2 vector2 = vector + directions[i] * 50f;
			if (GridLinecast(blocks, job.HalfWidth, job.HalfHeight, job.Width, job.Height, vector, vector2, out var hitEntryPosition, out var _))
			{
				vector2 = hitEntryPosition;
			}
			job.Points[i] = vector2;
			job.Far[i] = vector2 + (vector2 - vector).normalized * job.FarDistance;
		}
		Volatile.Write(ref job.Finished[group], 1);
	}

	private static SightJob FinishRays(WorldGeneration world, ushort[,] blocks, Vector2 from)
	{
		SightJob sightJob = _sight;
		if (sightJob != null && sightJob.Frame == Time.frameCount && sightJob.From.Equals(from) && sightJob.Blocks == blocks && sightJob.BlockChanges == _blockChanges && sightJob.FarChanges == LosFarChanges && sightJob.FarDistance == _farDistance && sightJob.Directions == RayDirections(PlayerCamera.lineOfSightRes))
		{
			SightAhead++;
		}
		else
		{
			SightAgain++;
			sightJob = StartRays(world, blocks, from);
		}
		CastGroups(sightJob);
		if (sightJob.AllFinished())
		{
			return sightJob;
		}
		for (int i = 0; i < 200; i++)
		{
			Thread.SpinWait(20);
			if (sightJob.AllFinished())
			{
				return sightJob;
			}
		}
		for (int j = 0; j < sightJob.Groups; j++)
		{
			if (Volatile.Read(ref sightJob.Finished[j]) != 0)
			{
				continue;
			}
			int num = Math.Min(sightJob.Directions.Length, (j + 1) * 32);
			for (int k = j * 32; k < num; k++)
			{
				Vector2 vector = from + sightJob.Directions[k] * 50f;
				if (GridLinecast(blocks, sightJob.HalfWidth, sightJob.HalfHeight, sightJob.Width, sightJob.Height, from, vector, out var hitEntryPosition, out var _))
				{
					vector = hitEntryPosition;
				}
				sightJob.Points[k] = vector;
				sightJob.Far[k] = vector + (vector - from).normalized * sightJob.FarDistance;
			}
		}
		return sightJob;
	}

	private static bool InSlotPool(GameObject slot)
	{
		if (slot.TryGetComponent<InvButton>(out var component))
		{
			return SlotPool.Contains(component);
		}
		return false;
	}

	private static void ForgetSlotPool()
	{
		for (int i = _slotsUsed; i < SlotPool.Count; i++)
		{
			if (SlotPool[i] != null)
			{
				UnityEngine.Object.Destroy(SlotPool[i].gameObject);
			}
		}
		SlotPool.Clear();
		SlotShapes.Clear();
		_slotsUsed = 0;
		_slotsLeftOn = false;
		_slotPoolOf = null;
	}

	private static bool OthersOnSlots()
	{
		try
		{
			MethodBase[] slotMethods = SlotMethods;
			foreach (MethodBase methodBase in slotMethods)
			{
				Patches patches = ((methodBase != null) ? Harmony.GetPatchInfo(methodBase) : null);
				if (patches == null)
				{
					continue;
				}
				string text = OtherOwner(patches.Prefixes) ?? OtherOwner(patches.Postfixes) ?? OtherOwner(patches.Transpilers) ?? OtherOwner(patches.Finalizers) ?? OtherOwner(patches.ILManipulators);
				if (text != null)
				{
					if (text != _othersOnSlotsTold)
					{
						_othersOnSlotsTold = text;
						Plugin.Log.LogInfo("Faster inventory slots: another mod (" + text + ") works on an open bag's slots, so the game makes them new each time.");
					}
					return true;
				}
			}
			return false;
		}
		catch
		{
			return true;
		}
	}

	private static string OtherOwner(IEnumerable<Patch> patches)
	{
		if (patches == null)
		{
			return null;
		}
		foreach (Patch patch in patches)
		{
			if (patch != null && patch.owner != null && !patch.owner.StartsWith("comfortsunknown.", StringComparison.Ordinal))
			{
				return patch.owner;
			}
		}
		return null;
	}

	private static bool SlotAsMade(InvButton slot)
	{
		if (SlotShapes.TryGetValue(slot, out var value))
		{
			return value == ShapeOf(slot);
		}
		return false;
	}

	private static int ShapeOf(InvButton slot)
	{
		return slot.gameObject.GetComponentCount() * 4096 + slot.transform.childCount + ((!slot.waterFill) ? 1 : 0);
	}

	private static UnityEngine.Object MakeSlot(UnityEngine.Object model, Transform parent)
	{
		if (!ReusingSlots || _othersOnSlots || !(model is GameObject gameObject) || parent == null)
		{
			return UnityEngine.Object.Instantiate(model, parent);
		}
		if ((object)parent != _slotPoolOf || (object)model != _slotModel)
		{
			ForgetSlotPool();
			_slotPoolOf = parent;
			_slotModel = model;
			RectTransform rectTransform = (RectTransform)gameObject.transform;
			_slotModelSize = rectTransform.sizeDelta;
			_slotModelScale = rectTransform.localScale;
		}
		while (_slotsUsed < SlotPool.Count)
		{
			InvButton invButton = SlotPool[_slotsUsed];
			if (invButton == null || (object)invButton.transform.parent != parent)
			{
				SlotShapes.Remove(invButton);
				SlotPool.RemoveAt(_slotsUsed);
				continue;
			}
			if (!SlotAsMade(invButton))
			{
				invButton.gameObject.SetActive(value: false);
				UnityEngine.Object.Destroy(invButton.gameObject);
				SlotShapes.Remove(invButton);
				SlotPool.RemoveAt(_slotsUsed);
				continue;
			}
			RectTransform rectTransform2 = (RectTransform)invButton.transform;
			rectTransform2.localScale = _slotModelScale;
			rectTransform2.sizeDelta = _slotModelSize;
			invButton.hovered = (invButton.miniHovered = false);
			if (!invButton.gameObject.activeSelf)
			{
				invButton.gameObject.SetActive(value: true);
			}
			_slotsUsed++;
			SlotsReused++;
			return invButton.gameObject;
		}
		UnityEngine.Object obj = UnityEngine.Object.Instantiate(model, parent);
		SlotsMade++;
		if (obj is GameObject gameObject2 && gameObject2.TryGetComponent<InvButton>(out var component))
		{
			SlotPool.Add(component);
			SlotShapes[component] = ShapeOf(component);
			_slotsUsed = SlotPool.Count;
		}
		return obj;
	}

	private static void SwitchOffSpareSlots()
	{
		if (!_slotsLeftOn)
		{
			return;
		}
		_slotsLeftOn = false;
		for (int i = _slotsUsed; i < SlotPool.Count; i++)
		{
			if (SlotPool[i] != null && SlotPool[i].gameObject.activeSelf)
			{
				SlotPool[i].gameObject.SetActive(value: false);
			}
		}
	}

	private static void BindTerrainNoise(ConfigFile config)
	{
		FasterTerrain = config.Bind("Performance", "FasterTerrainGeneration", defaultValue: true, "When creating a new layer, the game works out the terrain one cell at a time on one CPU core. This mod works it out on your other cores at the same time, which reduces loading time by up to 3 seconds. The terrain comes out exactly the same.");
		VideoSettings.Toggle(FasterTerrain, "Faster terrain generation", FasterTerrain.Description.Description);
	}

	internal static FastNoiseLite TerrainNoiseMade(int seed)
	{
		FastNoiseLite fastNoiseLite = new FastNoiseLite(seed);
		if (NoiseMade.Count < 64)
		{
			NoiseMade.Add(fastNoiseLite);
		}
		return fastNoiseLite;
	}

	internal static float TerrainNoiseAt(FastNoiseLite noise, float x, float y)
	{
		try
		{
			if (NoiseMade.Count > 0)
			{
				StartNoiseWork();
			}
			NoiseAhead noiseAhead = _noiseAhead;
			if (noiseAhead != null && noiseAhead.TryGet(noise, x, y, out var value))
			{
				return value;
			}
		}
		catch (Exception arg)
		{
			StopNoiseWork();
			_noiseBroken = true;
			Plugin.Log.LogError($"Faster terrain generation stopped, the game works out its noise itself: {arg}");
		}
		return noise.GetNoise(x, y);
	}

	private static void StartNoiseWork()
	{
		FastNoiseLite[] array = NoiseMade.ToArray();
		NoiseMade.Clear();
		StopNoiseWork();
		if (_noiseBroken || !On(FasterTerrain) || array.Length == 0 || array.Length > 16)
		{
			return;
		}
		int num = Math.Min(Environment.ProcessorCount - 1, 15);
		WorldGeneration world = WorldGeneration.world;
		if (num < 1 || world == null)
		{
			return;
		}
		int width = (int)world.width;
		int height = (int)world.height;
		if (width > 0 && height > 0 && height <= 65536)
		{
			string text = NoiseAhead.SetUp();
			if (text != null)
			{
				_noiseBroken = true;
				Plugin.Log.LogWarning("Faster terrain generation is off: the game's noise isn't laid out as it was (game updated?): " + text);
				return;
			}
			NoiseAhead noiseAhead = new NoiseAhead(array, width, height, num, Math.Max(8, Math.Min(128, 2097152 / height)))
			{
				CheckAll = TerrainCheckAll
			};
			PlanNoise(noiseAhead.Tracks, world.biomeDepth);
			noiseAhead.Start();
			_noiseAhead = noiseAhead;
			_noiseStartedAt = Stopwatch.GetTimestamp();
			TerrainSessions++;
		}
	}

	private static void PlanNoise(NoiseAhead.Track[] tracks, int depth)
	{
		if (depth <= 1 && tracks.Length == 4)
		{
			tracks[0].Kind = NoiseAhead.Kind.CellFrequency;
			tracks[0].Source = 2;
			tracks[0].A = 0.06f;
			tracks[0].B = 0.01f;
		}
		else if ((depth == 4 && tracks.Length == 2) || (depth == 5 && tracks.Length == 4))
		{
			tracks[0].Kind = NoiseAhead.Kind.RowFrequency;
		}
		else if (depth == 8 && tracks.Length == 3)
		{
			tracks[2].YScale = 2.5f;
		}
	}

	private static void UpdateTerrainNoise()
	{
		if (_noiseAhead != null && !On(FasterTerrain))
		{
			StopNoiseWork();
		}
	}

	private static void DropNoiseWork()
	{
		_noiseBroken = true;
		NoiseAhead noiseAhead = _noiseAhead;
		_noiseAhead = null;
		noiseAhead?.Stop();
	}

	private static void StopNoiseWork()
	{
		NoiseAhead noiseAhead = _noiseAhead;
		if (noiseAhead != null)
		{
			noiseAhead.Stop();
			_noiseAhead = null;
			TerrainAsked += noiseAhead.Asked;
			TerrainHanded += noiseAhead.Handed;
			TerrainDiffer += noiseAhead.Differ;
			double num = (double)(Stopwatch.GetTimestamp() - _noiseStartedAt) * 1000.0 / (double)Stopwatch.Frequency;
			TerrainLastSummary = $"{noiseAhead.Handed:N0} of {noiseAhead.Asked:N0} values worked out ahead; {noiseAhead.Summary()}; {num:0} ms from the first ask to the end of the terrain step" + (noiseAhead.CheckAll ? $"; checked here too: {noiseAhead.Differ} different" : "");
			Plugin.Log.LogDebug("Faster terrain generation: " + TerrainLastSummary);
			if (noiseAhead.Failed != null)
			{
				Plugin.Log.LogWarning($"Faster terrain generation: a helper failed (the game worked out the rest itself): {noiseAhead.Failed}");
			}
		}
	}
}
