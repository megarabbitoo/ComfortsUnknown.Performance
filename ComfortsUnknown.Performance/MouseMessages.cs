using System;
using System.Linq;
using System.Reflection;
using System.Threading;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace ComfortsUnknown.Performance;

internal sealed class MouseMessages : Feature
{
	[HarmonyPatch]
	private static class MessagesPatch
	{
		private static bool Prepare()
		{
			return Target() != null;
		}

		private static MethodBase TargetMethod()
		{
			return Target();
		}

		private static MethodBase Target()
		{
			return AccessTools.DeclaredMethod(AccessTools.TypeByName("UnityEngine.SendMouseEvents"), "DoSendMouseEvents");
		}

		private static bool Prefix()
		{
			if (!Skip)
			{
				return true;
			}
			Skipped++;
			return false;
		}
	}

	private static volatile bool _nobodyListens;

	private static volatile int _asked;

	private static bool _started;

	internal static int Skipped;

	internal static bool NotNow;

	private static bool Skip
	{
		get
		{
			if (_nobodyListens && !NotNow && FarUpdates.Enabled.Value)
			{
				return !PerformanceFixes.Suspended;
			}
			return false;
		}
	}

	public override void Bind(ConfigFile config)
	{
	}

	protected override void Update()
	{
		if (_started)
		{
			return;
		}
		_started = true;
		AppDomain.CurrentDomain.AssemblyLoad += (object _, AssemblyLoadEventArgs loaded) =>
		{
			if (!IsPart(loaded.LoadedAssembly))
			{
				Look();
			}
		};
		Look();
	}

	private static void Look()
	{
		_nobodyListens = false;
		int asked = Interlocked.Increment(ref _asked);
		ThreadPool.QueueUserWorkItem((object _) =>
		{
			string text = null;
			try
			{
				text = Listener();
			}
			catch (Exception ex)
			{
				text = "not known (" + ex.GetType().Name + ")";
			}
			if (asked == _asked)
			{
				_nobodyListens = text == null;
				if (text != null)
				{
					Plugin.Log.LogInfo("Skip idle updates: the engine's mouse messages go on, as a script may use them: " + text + ".");
				}
			}
		});
	}

	private static bool IsPart(Assembly assembly)
	{
		if (assembly == null || assembly.IsDynamic)
		{
			return true;
		}
		string name = assembly.GetName().Name;
		if (!(name == "mscorlib") && !(name == "netstandard") && !(name == "0Harmony") && !(name == "BepInEx") && !(assembly == typeof(Plugin).Assembly))
		{
			return new string[8] { "UnityEngine", "Unity.", "System", "Mono.", "MonoMod.", "BepInEx.", "0Harmony", "HarmonyX" }.Any((string start) => name.StartsWith(start, StringComparison.Ordinal));
		}
		return true;
	}

	private static string Listener()
	{
		Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
		foreach (Assembly assembly in assemblies)
		{
			if (IsPart(assembly))
			{
				continue;
			}
			Type[] typesFromAssembly = AccessTools.GetTypesFromAssembly(assembly);
			foreach (Type type in typesFromAssembly)
			{
				if (!typeof(MonoBehaviour).IsAssignableFrom(type))
				{
					continue;
				}
				MethodInfo[] methods = type.GetMethods(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
				foreach (MethodInfo methodInfo in methods)
				{
					if (methodInfo.Name.StartsWith("OnMouse", StringComparison.Ordinal))
					{
						return assembly.GetName().Name + ", " + type.Name + "." + methodInfo.Name;
					}
				}
			}
		}
		return null;
	}
}
