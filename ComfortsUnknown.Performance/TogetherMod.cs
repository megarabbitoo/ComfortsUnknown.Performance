using System;
using System.Linq;
using System.Reflection;
using BepInEx;
using BepInEx.Bootstrap;
using HarmonyLib;

namespace ComfortsUnknown.Performance;

internal static class TogetherMod
{
	internal const string Id = "CasualtiesMP";

	internal static bool? TestActive;

	internal static bool? TestRunning;

	internal static bool? TestServer;

	private static bool? _active;

	private static Func<bool> _running;

	private static Func<bool> _server;

	private static bool _looked;

	internal static bool Active
	{
		get
		{
			if (TestActive.HasValue)
			{
				return TestActive.Value;
			}
			if (_active.HasValue)
			{
				return _active.Value;
			}
			bool flag = LookActive();
			_active = flag;
			return flag;
		}
	}

	internal static bool SessionRunning
	{
		get
		{
			if (TestRunning.HasValue)
			{
				return TestRunning.Value;
			}
			if (!Active)
			{
				return false;
			}
			Look();
			if (_running == null)
			{
				return true;
			}
			try
			{
				return _running();
			}
			catch
			{
				return true;
			}
		}
	}

	internal static bool IsClient
	{
		get
		{
			if (!SessionRunning)
			{
				return false;
			}
			if (TestServer.HasValue)
			{
				return !TestServer.Value;
			}
			Look();
			if (_server == null)
			{
				return true;
			}
			try
			{
				return !_server();
			}
			catch
			{
				return true;
			}
		}
	}

	private static bool LookActive()
	{
		Assembly assembly = Code();
		if (assembly == null)
		{
			return false;
		}
		try
		{
			return Harmony.GetAllPatchedMethods().Any((MethodBase m) => Owns(Harmony.GetPatchInfo(m), assembly));
		}
		catch
		{
			return true;
		}
	}

	private static Assembly Code()
	{
		try
		{
			if (Chainloader.PluginInfos.TryGetValue("CasualtiesMP", out var value) && value?.Instance != null)
			{
				return value.Instance.GetType().Assembly;
			}
			return AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault((Assembly a) => a.GetName().Name == "CasualtiesMP");
		}
		catch
		{
			return null;
		}
	}

	private static bool Owns(Patches info, Assembly assembly)
	{
		if (info == null)
		{
			return false;
		}
		if (info.Owners.Contains("CasualtiesMP"))
		{
			return true;
		}
		return info.Prefixes.Concat(info.Postfixes).Concat(info.Transpilers).Concat(info.Finalizers)
			.Any((Patch p) => p.PatchMethod?.DeclaringType?.Assembly == assembly);
	}

	private static string Version()
	{
		try
		{
			PluginInfo value;
			return Chainloader.PluginInfos.TryGetValue("CasualtiesMP", out value) ? value.Metadata.Version.ToString() : "?";
		}
		catch
		{
			return "?";
		}
	}

	private static void Look()
	{
		if (_looked)
		{
			return;
		}
		_looked = true;
		try
		{
			Type type = AccessTools.TypeByName("Together.Net");
			if (type != null)
			{
				MethodInfo methodInfo = AccessTools.PropertyGetter(type, "IsRunning");
				MethodInfo methodInfo2 = AccessTools.PropertyGetter(type, "IsServer");
				if (methodInfo != null && methodInfo.IsStatic && methodInfo.ReturnType == typeof(bool))
				{
					_running = AccessTools.MethodDelegate<Func<bool>>(methodInfo);
				}
				if (methodInfo2 != null && methodInfo2.IsStatic && methodInfo2.ReturnType == typeof(bool))
				{
					_server = AccessTools.MethodDelegate<Func<bool>>(methodInfo2);
				}
			}
		}
		catch
		{
			_running = (_server = null);
		}
		if (_running == null || _server == null)
		{
			Plugin.Log.LogWarning("Casualties: Together " + Version() + " is laid out differently from the versions this mod knows, so this mod treats every run as a co-op session (the options that step aside for co-op do so in solo too).");
		}
	}
}
