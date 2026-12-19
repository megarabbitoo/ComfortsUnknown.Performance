using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace ComfortsUnknown.Performance;

internal static class Crystals
{
	[HarmonyPatch]
	private static class SwapPatch
	{
		internal static MethodBase Target()
		{
			Type type = AccessTools.TypeByName("CrystalShy");
			if (!(type != null))
			{
				return null;
			}
			return AccessTools.DeclaredMethod(type, "Touched");
		}

		private static bool Prepare()
		{
			return Target() != null;
		}

		private static MethodBase TargetMethod()
		{
			return Target();
		}

		private static void Postfix()
		{
			Swaps++;
		}
	}

	internal static int Swaps;

	private static readonly HashSet<string> Movers = new HashSet<string> { "CrystalHealing", "CrystalKinetic", "CrystalUnstable" };

	private static readonly List<Rigidbody2D> Bodies = new List<Rigidbody2D>();

	private static AccessTools.FieldRef<CrystalBehaviour, List<CrystalEffect>> _effects;

	private static bool _effectsMissing;

	private static bool? _swapsWatched;

	internal static bool SwapsWatched
	{
		get
		{
			if (!_swapsWatched.HasValue)
			{
				MethodBase methodBase = SwapPatch.Target();
				_swapsWatched = methodBase != null && (Harmony.GetPatchInfo(methodBase)?.Postfixes.Any((Patch p) => p.PatchMethod.DeclaringType == typeof(SwapPatch)) ?? false);
				if (!_swapsWatched.Value)
				{
					Plugin.Log.LogWarning("The shy crystal's swap isn't where it was (game updated?), so every crystal's place is read every frame.");
				}
			}
			return _swapsWatched.Value;
		}
	}

	internal static bool CanMove(CrystalBehaviour crystal)
	{
		if (crystal == null || _effectsMissing || !SwapsWatched || TogetherMod.Active)
		{
			return true;
		}
		if (crystal.GetComponent<CrystalEnemy>() != null)
		{
			return true;
		}
		crystal.GetComponentsInParent(includeInactive: true, Bodies);
		bool flag = false;
		foreach (Rigidbody2D body in Bodies)
		{
			if (body.bodyType != RigidbodyType2D.Static || body.GetComponent<ChunkScript>() == null)
			{
				flag = true;
			}
		}
		Bodies.Clear();
		if (flag)
		{
			return true;
		}
		try
		{
			if (_effects == null)
			{
				_effects = AccessTools.FieldRefAccess<CrystalBehaviour, List<CrystalEffect>>("effects");
			}
			List<CrystalEffect> list = _effects(crystal);
			if (list == null || list.Count == 0)
			{
				return true;
			}
			foreach (CrystalEffect item in list)
			{
				if (item == null || Movers.Contains(item.GetType().Name))
				{
					return true;
				}
			}
			return false;
		}
		catch (Exception ex)
		{
			_effectsMissing = true;
			Plugin.Log.LogWarning("A crystal's effects can't be read (game updated?), so every crystal's place is read every frame: " + ex.Message);
			return true;
		}
	}
}
