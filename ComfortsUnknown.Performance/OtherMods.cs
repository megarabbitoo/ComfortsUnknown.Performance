using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace ComfortsUnknown.Performance;

internal static class OtherMods
{
	internal enum Hooks
	{
		None,
		FindOnly,
		Other
	}

	internal const string Ours = "comfortsunknown.";

	private static readonly HashSet<string> FindOnly = new HashSet<string> { "com.local.cpuoptilite" };

	private static readonly HashSet<string> Together = new HashSet<string> { "CasualtiesMP", "com.local.krokv5.optimization" };

	private static readonly string[] PerFrame = new string[3] { "Update", "LateUpdate", "FixedUpdate" };

	private static readonly HashSet<string> Harmless = new HashSet<string> { "net.cucorelib|CUCoreLib.Patches.BuildingEntityBodyTypePatch.AvoidRedundantBodyTypeWrites" };

	private static readonly Dictionary<Type, KeyValuePair<Hooks, string>> Seen = new Dictionary<Type, KeyValuePair<Hooks, string>>();

	private static readonly HashSet<string> Told = new HashSet<string>();

	private static WorldGeneration _seenFor;

	private static int _seenDepth = -1;

	private static bool OnlyHarmless(Patches info, string owner)
	{
		int num = 0;
		ReadOnlyCollection<Patch>[] array = new ReadOnlyCollection<Patch>[5] { info.Prefixes, info.Postfixes, info.Transpilers, info.Finalizers, info.ILManipulators };
		foreach (ReadOnlyCollection<Patch> readOnlyCollection in array)
		{
			if (readOnlyCollection == null)
			{
				continue;
			}
			foreach (Patch item in readOnlyCollection)
			{
				if (!(item.owner != owner))
				{
					MethodInfo patchMethod = item.PatchMethod;
					if (patchMethod == null || !Harmless.Contains(owner + "|" + patchMethod.DeclaringType?.FullName + "." + patchMethod.Name))
					{
						return false;
					}
					num++;
				}
			}
		}
		return num > 0;
	}

	internal static Hooks PerFrameHooks(Type type, out string who)
	{
		WorldGeneration world = WorldGeneration.world;
		int num = ((world != null) ? world.biomeDepth : (-1));
		if ((object)world != _seenFor || num != _seenDepth)
		{
			Seen.Clear();
			_seenFor = world;
			_seenDepth = num;
		}
		if (!Seen.TryGetValue(type, out var value))
		{
			value = (Seen[type] = LookUp(type));
		}
		who = value.Value;
		return value.Key;
	}

	internal static void Tell(string fix, string what, string who)
	{
		if (Told.Add(fix + "|" + what))
		{
			Plugin.Log.LogInfo(fix + ": " + what + " left to the game, since another mod (" + who + ") runs code in its per-frame update.");
		}
	}

	private static KeyValuePair<Hooks, string> LookUp(Type type)
	{
		Hooks hooks = Hooks.None;
		List<string> list = new List<string>();
		try
		{
			string[] perFrame = PerFrame;
			foreach (string name in perFrame)
			{
				MethodInfo methodInfo = Message(type, name);
				Patches patches = ((methodInfo != null) ? Harmony.GetPatchInfo(methodInfo) : null);
				if (patches == null)
				{
					continue;
				}
				foreach (string owner in patches.Owners)
				{
					if (owner.StartsWith("comfortsunknown.", StringComparison.Ordinal) || Together.Contains(owner) || OnlyHarmless(patches, owner))
					{
						continue;
					}
					if (FindOnly.Contains(owner))
					{
						if (hooks == Hooks.None)
						{
							hooks = Hooks.FindOnly;
						}
						continue;
					}
					hooks = Hooks.Other;
					if (!list.Contains(owner))
					{
						list.Add(owner);
					}
				}
			}
		}
		catch
		{
			return new KeyValuePair<Hooks, string>(Hooks.None, null);
		}
		return new KeyValuePair<Hooks, string>(hooks, (list.Count > 0) ? string.Join(", ", list) : null);
	}

	private static MethodInfo Message(Type type, string name)
	{
		Type type2 = type;
		while (type2 != null && type2 != typeof(MonoBehaviour) && type2 != typeof(Behaviour))
		{
			MethodInfo method = type2.GetMethod(name, BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
			if (method != null)
			{
				return method;
			}
			type2 = type2.BaseType;
		}
		return null;
	}
}
