using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace ComfortsUnknown.Performance;

internal sealed class Tradeoffs : Feature
{
	[HarmonyPatch(typeof(BleedParticle), "Update")]
	private static class StainPatch
	{
		private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
		{
			List<CodeInstruction> list = instructions.ToList();
			MethodInfo operand = AccessTools.Method(typeof(Tradeoffs), "MakeStain");
			int num = Enumerable.Count(list, IsStainMade);
			if (num != 2)
			{
				Plugin.Log.LogWarning("Blood stain limit: BleedParticle.Update looks different (game updated?), so it's left as it is " + $"(found {num} of 2 places).");
				return list;
			}
			foreach (CodeInstruction item in list)
			{
				if (IsStainMade(item))
				{
					item.opcode = OpCodes.Call;
					item.operand = operand;
				}
			}
			return list;
		}

		private static bool IsStainMade(CodeInstruction code)
		{
			if (!(code.operand is MethodInfo methodInfo) || methodInfo.Name != "Instantiate" || methodInfo.DeclaringType != typeof(UnityEngine.Object))
			{
				return false;
			}
			if (!methodInfo.IsGenericMethod || methodInfo.GetGenericArguments()[0] != typeof(GameObject))
			{
				return false;
			}
			ParameterInfo[] parameters = methodInfo.GetParameters();
			if (parameters.Length == 3 && parameters[1].ParameterType == typeof(Vector3))
			{
				return parameters[2].ParameterType == typeof(Quaternion);
			}
			return false;
		}
	}

	internal static ConfigEntry<string> LineOfSightEvery;

	internal static ConfigEntry<string> StainLimit;

	internal static ConfigEntry<string> PhysicsQuality;

	internal static ConfigEntry<bool> CoopMovementRate;

	private static readonly string[] EveryChoices = new string[4] { "1", "2", "3", "4" };

	private static readonly string[] LimitChoices = new string[5] { "Unlimited", "200", "100", "50", "25" };

	private static readonly string[] QualityChoices = new string[3] { "Game", "Medium", "Low" };

	private const int GameVelocity = 8;

	private const int GamePosition = 3;

	private static int _setVelocity = 8;

	private static int _setPosition = 3;

	private static bool _physicsLeft;

	private static bool _physicsStopped;

	private static readonly List<GameObject> Stains = new List<GameObject>();

	internal static string PhysicsNow => string.Format("{0}/{1} (the game's own {2}/{3}{4})", Physics2D.velocityIterations, Physics2D.positionIterations, 8, 3, _physicsLeft ? ", left to another mod" : "");

	internal static int StainsKept => Enumerable.Count(Stains, (GameObject s) => s != null);

	public override void Bind(ConfigFile config)
	{
		LineOfSightEvery = config.Bind("TradeOffs", "LineOfSightEvery", "1", new ConfigDescription("Only for unchipped. As mentioned in Faster line of sight, the mod only redraws the darkness behind walls when you are moving, or something happens. Line of sight redraw redraws that darkness less often while you move. This can cause the dark edges to lag a little (more noticeable in low FPS or when you move fast). Values: 1 = every frame (Original), 2, 3 or 4.", new AcceptableValueList<string>(EveryChoices)));
		VideoSettings.Choice(LineOfSightEvery, "Trade-off: line of sight redraw", "Only for unchipped. As mentioned in Faster line of sight, the mod only redraws the darkness behind walls when you are moving, or something happens. Line of sight redraw redraws that darkness less often while you move. This can cause the dark edges to lag a little (more noticeable in low FPS or when you move fast).", EveryChoices, (string v) => (!(v == "1")) ? Lang.T("Every {0} frames", v) : Lang.T("Every frame (Original)"));
		StainLimit = config.Bind("TradeOffs", "BloodStainLimit", "Unlimited", new ConfigDescription("Blood stains disappear after 2 minutes in the original game. This mod makes the oldest ones disappear early once there are too many stains (only helps when a lot of blood stains are present). Values: Unlimited (Original), 200, 100, 50 or 25.", new AcceptableValueList<string>(LimitChoices)));
		VideoSettings.Choice(StainLimit, "Trade-off: blood stain limit", "Blood stains disappear after 2 minutes in the original game. This mod makes the oldest ones disappear early once there are too many stains (only helps when a lot of blood stains are present).", LimitChoices, (string v) => (!(v == "Unlimited")) ? Lang.T("{0} at most", v) : Lang.T("Unlimited (Original)"));
		PhysicsQuality = config.Bind("TradeOffs", "PhysicsQuality", "Game", new ConfigDescription("How precisely the game handles physics. Expect ragdolls, limbs, and items to look weird and jitter (Not recommended since the gain is small and impacts gameplay, unless your computer is really struggling). If another mod sets the physics too (like Performance Unknown), this one leaves it to that mod. Values: Game (Original), Medium or Low.", new AcceptableValueList<string>(QualityChoices)));
		VideoSettings.Choice(PhysicsQuality, "Trade-off: physics precision", "How precisely the game handles physics. Expect ragdolls, limbs, and items to look weird and jitter (Not recommended since the gain is small and impacts gameplay, unless your computer is really struggling). If another mod sets the physics too (like Performance Unknown), this one leaves it to that mod.", QualityChoices, (string v) => Lang.T((v == "Game") ? "Original" : v));
		CoopMovementRate = config.Bind("TradeOffs", "CoopMovementRate", defaultValue: false, "Casualties: Together (5.5.0 and 5.5.4) sends your movement every single frame. This mod decreases this rate for less network traffic and less work for the host. May cause the host to see you move slightly less smoothly (Works best when every player turns it on, the host too).");
		VideoSettings.Toggle(CoopMovementRate, "Trade-off: co-op movement at Together's rate", CoopMovementRate.Description.Description);
		VideoSettings.EnableWhen(CoopMovementRate, () => TogetherFixes.Applies);
	}

	protected override void Update()
	{
		if (_physicsStopped)
		{
			return;
		}
		try
		{
			ApplyPhysics();
		}
		catch (Exception arg)
		{
			_physicsStopped = true;
			Plugin.Log.LogError($"Physics precision stopped, so the physics passes are back to the game's own: {arg}");
			try
			{
				if (!_physicsLeft && Physics2D.velocityIterations == _setVelocity)
				{
					Physics2D.velocityIterations = 8;
				}
				if (!_physicsLeft && Physics2D.positionIterations == _setPosition)
				{
					Physics2D.positionIterations = 3;
				}
			}
			catch (Exception arg2)
			{
				Plugin.Log.LogError($"Physics precision: putting the passes back failed too: {arg2}");
			}
		}
	}

	internal static bool SkipLineOfSightThisFrame(int lastRedrawn)
	{
		if (PerformanceFixes.Suspended || LineOfSightEvery == null)
		{
			return false;
		}
		int num = ((!int.TryParse(LineOfSightEvery.Value, out var result)) ? 1 : Mathf.Clamp(result, 1, 4));
		if (num > 1)
		{
			return Time.frameCount - lastRedrawn < num;
		}
		return false;
	}

	private static void ApplyPhysics()
	{
		if (_physicsLeft)
		{
			return;
		}
		int velocityIterations = Physics2D.velocityIterations;
		int positionIterations = Physics2D.positionIterations;
		if (velocityIterations != _setVelocity || positionIterations != _setPosition)
		{
			_physicsLeft = true;
			Plugin.Log.LogInfo($"Physics precision: the physics passes are {velocityIterations}/{positionIterations}, set by something else " + "(another mod's own physics option?), so this option leaves them to it.");
			return;
		}
		string text = (PerformanceFixes.Suspended ? "Game" : PhysicsQuality.Value);
		int num = 8;
		int num2 = 3;
		if (text == "Medium")
		{
			num = Mathf.Max(1, Mathf.RoundToInt(6f));
			num2 = Mathf.Max(1, Mathf.RoundToInt(2.01f));
		}
		else if (text == "Low")
		{
			num = Mathf.Max(1, 4);
			num2 = Mathf.Max(1, 1);
		}
		if (velocityIterations != num)
		{
			Physics2D.velocityIterations = num;
		}
		if (positionIterations != num2)
		{
			Physics2D.positionIterations = num2;
		}
		_setVelocity = num;
		_setPosition = num2;
	}

	private static int Limit()
	{
		if (!PerformanceFixes.Suspended && StainLimit != null && int.TryParse(StainLimit.Value, out var result))
		{
			return result;
		}
		return 0;
	}

	internal static GameObject MakeStain(GameObject original, Vector3 position, Quaternion rotation)
	{
		GameObject gameObject = UnityEngine.Object.Instantiate(original, position, rotation);
		int num = Limit();
		if (num <= 0)
		{
			return gameObject;
		}
		Stains.Add(gameObject);
		if (Stains.Count > num)
		{
			Stains.RemoveAll((GameObject s) => s == null);
			while (Stains.Count > num)
			{
				GameObject gameObject2 = Stains[0];
				Stains.RemoveAt(0);
				if (gameObject2 != null)
				{
					UnityEngine.Object.Destroy(gameObject2);
				}
			}
		}
		return gameObject;
	}
}
