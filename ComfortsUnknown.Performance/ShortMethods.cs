using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;

namespace ComfortsUnknown.Performance;

internal static class ShortMethods
{
	private const int ShortCode = 20;

	private const int Deepest = 10;

	private static readonly Module Game = typeof(PlayerCamera).Module;

	private static Harmony _harmony;

	private static HashSet<int> _before = new HashSet<int>();

	private static HashSet<int> _known;

	internal static int MadeAgain;

	internal static void BeforeOurs(Harmony harmony)
	{
		Guarded(() =>
		{
			_harmony = harmony;
			_before = Tokens(Patched());
		});
	}

	internal static void AfterOurs()
	{
		Guarded(() =>
		{
			List<MethodBase> list = Patched();
			_known = Tokens(list);
			if (_before.Count != 0)
			{
				IEnumerable<MethodBase> methods = list.Where((MethodBase m) => !_before.Contains(m.MetadataToken) && m.Name != "SetBlock" && IsShort(m));
				MakeAgain(list.Where((MethodBase m) => _before.Contains(m.MetadataToken)), Tokens(methods));
			}
		});
	}

	internal static void AfterOthers()
	{
		Guarded(() =>
		{
			if (_known != null)
			{
				List<MethodBase> list = Patched();
				List<MethodBase> list2 = list.Where((MethodBase m) => !_known.Contains(m.MetadataToken)).ToList();
				if (list2.Count != 0)
				{
					_known = Tokens(list);
					MakeAgain(list.Where((MethodBase m) => Harmony.GetPatchInfo(m).Owners.Contains("comfortsunknown.performance")), Tokens(list2.Where(IsShort)));
				}
			}
		});
	}

	private static void Guarded(Action look)
	{
		try
		{
			look();
		}
		catch (Exception ex)
		{
			Plugin.Log.LogWarning("Couldn't check that patches on short methods are run: " + ex.Message);
		}
	}

	private static List<MethodBase> Patched()
	{
		return (from m in Harmony.GetAllPatchedMethods()
			where m != null && m.Module == Game
			select m).ToList();
	}

	private static HashSet<int> Tokens(IEnumerable<MethodBase> methods)
	{
		return new HashSet<int>(methods.Select((MethodBase m) => m.MetadataToken));
	}

	private static bool IsShort(MethodBase m)
	{
		MethodBody methodBody = m.GetMethodBody();
		if (methodBody == null || methodBody.ExceptionHandlingClauses.Count > 0)
		{
			return false;
		}
		if (methodBody.GetILAsByteArray().Length >= 20)
		{
			return (m.GetMethodImplementationFlags() & MethodImplAttributes.AggressiveInlining) != 0;
		}
		return true;
	}

	private static void MakeAgain(IEnumerable<MethodBase> methods, HashSet<int> wanted)
	{
		if (wanted.Count == 0)
		{
			return;
		}
		Dictionary<int, bool> looked = new Dictionary<int, bool>();
		List<string> list = new List<string>();
		foreach (MethodBase item in methods.ToList())
		{
			if (Calls(item, wanted, looked, 10))
			{
				string text = item.DeclaringType?.Name + "." + item.Name;
				try
				{
					_harmony.Patch(item);
					list.Add(text);
				}
				catch (Exception ex)
				{
					Plugin.Log.LogInfo(text + " couldn't be made again, so it stays as it is: " + ex.Message);
				}
			}
		}
		if (list.Count != 0)
		{
			MadeAgain += list.Count;
			Plugin.Log.LogInfo("Patched methods made again, so that they run the patches on the short methods they call: " + string.Join(", ", list) + ".");
		}
	}

	private static bool Calls(MethodBase m, HashSet<int> wanted, Dictionary<int, bool> looked, int deeper)
	{
		byte[] array = m.GetMethodBody()?.GetILAsByteArray();
		if (array == null)
		{
			return false;
		}
		for (int i = 0; i + 4 < array.Length; i++)
		{
			if ((array[i] != 40 && array[i] != 111 && array[i] != 115) || array[i + 4] != 6)
			{
				continue;
			}
			int num = BitConverter.ToInt32(array, i + 1);
			if (wanted.Contains(num))
			{
				return true;
			}
			if (!_known.Contains(num) && deeper != 0)
			{
				if (!looked.TryGetValue(num, out var value))
				{
					looked[num] = false;
					MethodBase methodBase = Find(num);
					value = (looked[num] = (object)methodBase != null && IsShort(methodBase) && Calls(methodBase, wanted, looked, deeper - 1));
				}
				if (value)
				{
					return true;
				}
			}
		}
		return false;
	}

	private static MethodBase Find(int token)
	{
		try
		{
			return Game.ResolveMethod(token);
		}
		catch (ArgumentException)
		{
			return null;
		}
	}
}
