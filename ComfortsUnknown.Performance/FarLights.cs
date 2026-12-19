using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace ComfortsUnknown.Performance;

internal sealed class FarLights : Feature
{
	private sealed class Tracked
	{
		public Light2D Light;

		public Transform Transform;

		public int Index;

		public bool Off;

		public bool Never;

		public Vector2 Center;

		public Vector2 Offset;

		public float Radius;

		public float FarSince = -1f;

		public int OffAt = -1;

		public bool Still;
	}

	private struct Reach(Vector2 center, float reach)
	{
		public float MinX = center.x - reach;

		public float MaxX = center.x + reach;

		public float MinY = center.y - reach;

		public float MaxY = center.y + reach;
	}

	[HarmonyPatch(typeof(Light2D), "OnEnable")]
	private static class LightOnPatch
	{
		private static void Postfix(Light2D __instance)
		{
			Noticed(__instance, on: true);
		}
	}

	[HarmonyPatch(typeof(Light2D), "OnDisable")]
	private static class LightOffPatch
	{
		private static void Postfix(Light2D __instance)
		{
			Noticed(__instance, on: false);
		}
	}

	internal static ConfigEntry<bool> Enabled;

	private const float WakeMargin = 4f;

	private const float SleepMargin = 8f;

	private const float SleepDelay = 1f;

	private const int ChecksPerFrame = 64;

	private static Reach[] _offReach = new Reach[256];

	private static Tracked[] _offLight = new Tracked[256];

	private static int _offCount;

	private static float _offLeftMaxX = float.NegativeInfinity;

	private static float _offRightMinX = float.PositiveInfinity;

	private static float _offBelowMaxY = float.NegativeInfinity;

	private static float _offAboveMinY = float.PositiveInfinity;

	private static float _viewLeft;

	private static float _viewRight;

	private static float _viewBottom;

	private static float _viewTop;

	private static readonly List<Tracked> All = new List<Tracked>();

	private static readonly Dictionary<Light2D, Tracked> ByLight = new Dictionary<Light2D, Tracked>();

	private static bool _switching;

	private static int _cursor;

	private static int _swapsSeen;

	private static bool _broken;

	internal static int SwitchedOff;

	internal static int Known;

	private static Func<Light2D, BoundingSphere> _sphere;

	private static void SetReach(int at, Vector2 center, float radius)
	{
		Reach reach = new Reach(center, radius + 4f);
		_offReach[at] = reach;
		float num = _viewLeft - reach.MaxX;
		float num2 = reach.MinX - _viewRight;
		float num3 = _viewBottom - reach.MaxY;
		float num4 = reach.MinY - _viewTop;
		if (num >= num2 && num >= num3 && num >= num4)
		{
			if (reach.MaxX > _offLeftMaxX)
			{
				_offLeftMaxX = reach.MaxX;
			}
		}
		else if (num2 >= num3 && num2 >= num4)
		{
			if (reach.MinX < _offRightMinX)
			{
				_offRightMinX = reach.MinX;
			}
		}
		else if (num3 >= num4)
		{
			if (reach.MaxY > _offBelowMaxY)
			{
				_offBelowMaxY = reach.MaxY;
			}
		}
		else if (reach.MinY < _offAboveMinY)
		{
			_offAboveMinY = reach.MinY;
		}
	}

	private static void AddOff(Tracked t)
	{
		if (_offCount == _offReach.Length)
		{
			Array.Resize(ref _offReach, _offCount * 2);
			Array.Resize(ref _offLight, _offCount * 2);
		}
		t.OffAt = _offCount;
		SetReach(_offCount, t.Center, t.Radius);
		_offLight[_offCount] = t;
		_offCount++;
	}

	private static void RemoveOff(Tracked t)
	{
		int offAt = t.OffAt;
		t.OffAt = -1;
		if (offAt >= 0 && offAt < _offCount && _offLight[offAt] == t)
		{
			int num = --_offCount;
			_offReach[offAt] = _offReach[num];
			_offLight[offAt] = _offLight[num];
			_offLight[offAt].OffAt = offAt;
			_offLight[num] = null;
		}
	}

	internal static int StillOff()
	{
		int num = 0;
		for (int i = 0; i < _offCount; i++)
		{
			if (_offLight[i].Still)
			{
				num++;
			}
		}
		return num;
	}

	internal static int KeptPlacesOff()
	{
		int num = 0;
		for (int i = 0; i < _offCount; i++)
		{
			Tracked tracked = _offLight[i];
			if (tracked.Still && !(tracked.Light == null) && (Vector2)tracked.Transform.position + tracked.Offset != tracked.Center)
			{
				num++;
			}
		}
		return num;
	}

	public override void Bind(ConfigFile config)
	{
		Enabled = config.Bind("Performance", "FarLights", defaultValue: true, "The mod switches off light sources that can't reach the screen.");
		VideoSettings.Toggle(Enabled, "Skip far-away lights", Enabled.Description.Description);
	}

	protected override void LateUpdate()
	{
		if (_broken)
		{
			return;
		}
		try
		{
			Camera main = Camera.main;
			if (!Enabled.Value || PerformanceFixes.Suspended || main == null || !main.orthographic)
			{
				if (SwitchedOff > 0)
				{
					WakeAll();
				}
			}
			else
			{
				Step(main);
			}
		}
		catch (Exception arg)
		{
			_broken = true;
			Plugin.Log.LogError($"Skip far-away lights stopped, all lights are back on: {arg}");
			try
			{
				WakeAll();
			}
			catch
			{
			}
		}
	}

	private static void Step(Camera cam)
	{
		Vector2 vector = cam.transform.position;
		float orthographicSize = cam.orthographicSize;
		float num = orthographicSize * cam.aspect;
		float unscaledTime = Time.unscaledTime;
		float num2 = vector.x - num;
		float num3 = vector.x + num;
		float num4 = vector.y - orthographicSize;
		float num5 = vector.y + orthographicSize;
		_viewLeft = num2;
		_viewRight = num3;
		_viewBottom = num4;
		_viewTop = num5;
		if (Crystals.Swaps != _swapsSeen)
		{
			_swapsSeen = Crystals.Swaps;
			for (int i = 0; i < _offCount; i++)
			{
				Tracked tracked = _offLight[i];
				if (tracked.Still && !(tracked.Light == null))
				{
					tracked.Center = (Vector2)tracked.Transform.position + tracked.Offset;
					SetReach(i, tracked.Center, tracked.Radius);
				}
			}
		}
		if (!(_offLeftMaxX < num2) || !(_offRightMinX > num3) || !(_offBelowMaxY < num4) || !(_offAboveMinY > num5))
		{
			float num6 = float.NegativeInfinity;
			float num7 = float.PositiveInfinity;
			float num8 = float.NegativeInfinity;
			float num9 = float.PositiveInfinity;
			Reach[] offReach = _offReach;
			for (int num10 = _offCount - 1; num10 >= 0; num10--)
			{
				ref Reach reference = ref offReach[num10];
				if (reference.MaxX >= num2 && reference.MinX <= num3 && reference.MaxY >= num4 && reference.MinY <= num5)
				{
					Wake(_offLight[num10]);
				}
				else
				{
					float num11 = num2 - reference.MaxX;
					float num12 = reference.MinX - num3;
					float num13 = num4 - reference.MaxY;
					float num14 = reference.MinY - num5;
					if (num11 >= num12 && num11 >= num13 && num11 >= num14)
					{
						if (reference.MaxX > num6)
						{
							num6 = reference.MaxX;
						}
					}
					else if (num12 >= num13 && num12 >= num14)
					{
						if (reference.MinX < num7)
						{
							num7 = reference.MinX;
						}
					}
					else if (num13 >= num14)
					{
						if (reference.MaxY > num8)
						{
							num8 = reference.MaxY;
						}
					}
					else if (reference.MinY < num9)
					{
						num9 = reference.MinY;
					}
				}
			}
			_offLeftMaxX = num6;
			_offRightMinX = num7;
			_offBelowMaxY = num8;
			_offAboveMinY = num9;
		}
		int num15 = Feature.Paced(64);
		while (num15 > 0 && All.Count > 0)
		{
			if (_cursor >= All.Count)
			{
				_cursor = 0;
			}
			Tracked tracked2 = All[_cursor];
			if (tracked2.Light == null)
			{
				Forget(tracked2);
			}
			else
			{
				_cursor++;
				if (!tracked2.Never)
				{
					if (tracked2.Off)
					{
						if (!tracked2.Still)
						{
							Vector2 center = (Vector2)tracked2.Transform.position + tracked2.Offset;
							bool num16 = center.x != tracked2.Center.x || center.y != tracked2.Center.y;
							tracked2.Center = center;
							if (num16 && tracked2.OffAt >= 0)
							{
								SetReach(tracked2.OffAt, center, tracked2.Radius);
							}
						}
					}
					else
					{
						BoundingSphere sphere = SphereOf(tracked2.Light);
						float num17 = sphere.radius + 8f;
						if (Mathf.Abs(sphere.position.x - vector.x) <= num + num17 && Mathf.Abs(sphere.position.y - vector.y) <= orthographicSize + num17)
						{
							tracked2.FarSince = -1f;
						}
						else if (tracked2.FarSince < 0f)
						{
							tracked2.FarSince = unscaledTime;
						}
						else if (unscaledTime - tracked2.FarSince >= 1f)
						{
							Sleep(tracked2, sphere);
						}
					}
				}
			}
			num15--;
		}
	}

	private static void Sleep(Tracked t, BoundingSphere sphere)
	{
		t.Center = sphere.position;
		t.Offset = (Vector2)sphere.position - (Vector2)t.Transform.position;
		t.Radius = sphere.radius;
		t.Still = IsStillCrystalLight(t.Light);
		_switching = true;
		try
		{
			t.Light.enabled = false;
		}
		finally
		{
			_switching = false;
		}
		t.Off = true;
		t.FarSince = -1f;
		SwitchedOff++;
		AddOff(t);
	}

	private static void Wake(Tracked t)
	{
		RemoveOff(t);
		t.Off = false;
		t.FarSince = -1f;
		SwitchedOff--;
		if (t.Light == null)
		{
			Forget(t);
			return;
		}
		_switching = true;
		try
		{
			t.Light.enabled = true;
		}
		finally
		{
			_switching = false;
		}
	}

	private static void WakeAll()
	{
		for (int num = All.Count - 1; num >= 0; num--)
		{
			if (All[num].Off)
			{
				Wake(All[num]);
			}
		}
		SwitchedOff = 0;
	}

	private static void Noticed(Light2D light, bool on)
	{
		if (_switching || light == null)
		{
			return;
		}
		Tracked value2;
		if (on)
		{
			if (ByLight.TryGetValue(light, out var value))
			{
				if (value.Off)
				{
					RemoveOff(value);
					value.Off = false;
					SwitchedOff--;
				}
				value.FarSince = -1f;
			}
			else
			{
				Tracked tracked = new Tracked
				{
					Light = light,
					Transform = light.transform,
					Index = All.Count,
					Never = NeverOff(light)
				};
				All.Add(tracked);
				ByLight[light] = tracked;
				Known = All.Count;
			}
		}
		else if (ByLight.TryGetValue(light, out value2))
		{
			Forget(value2);
		}
	}

	private static void Forget(Tracked t)
	{
		if (t.Off)
		{
			RemoveOff(t);
			t.Off = false;
			SwitchedOff--;
		}
		if ((object)t.Light != null)
		{
			ByLight.Remove(t.Light);
		}
		int num = All.Count - 1;
		if (t.Index >= 0 && t.Index <= num && All[t.Index] == t)
		{
			All[t.Index] = All[num];
			All[t.Index].Index = t.Index;
			All.RemoveAt(num);
		}
		t.Index = -1;
		Known = All.Count;
	}

	private static bool NeverOff(Light2D light)
	{
		if (light.lightType == Light2D.LightType.Global)
		{
			return true;
		}
		if (light.GetComponentInParent<LightItem>() != null)
		{
			return true;
		}
		if (light.GetComponent<WWMRLight>() != null)
		{
			return true;
		}
		if (light.GetComponentInParent<Body>() != null)
		{
			return true;
		}
		if (light.GetComponentInParent<CrystalEnemy>() != null)
		{
			return true;
		}
		return false;
	}

	private static bool IsStillCrystalLight(Light2D light)
	{
		CrystalBehaviour component = light.GetComponent<CrystalBehaviour>();
		if (component != null && component.light == light)
		{
			return !Crystals.CanMove(component);
		}
		return false;
	}

	private static BoundingSphere SphereOf(Light2D light)
	{
		if (_sphere == null)
		{
			MethodInfo methodInfo = AccessTools.PropertyGetter(typeof(Light2D), "boundingSphere");
			if (methodInfo == null)
			{
				throw new MissingMethodException("Light2D.boundingSphere");
			}
			_sphere = (Func<Light2D, BoundingSphere>)Delegate.CreateDelegate(typeof(Func<Light2D, BoundingSphere>), methodInfo);
		}
		return _sphere(light);
	}
}
