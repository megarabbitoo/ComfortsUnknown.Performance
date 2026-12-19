using System;
using BepInEx.Configuration;
using UnityEngine;

namespace ComfortsUnknown.Performance;

internal abstract class Feature
{
	private const int MaxErrors = 20;

	private readonly Action _update;

	private readonly Action _lateUpdate;

	private readonly Action _fixedUpdate;

	private int _errors;

	internal long Ticks;

	protected Feature()
	{
		_update = Update;
		_lateUpdate = LateUpdate;
		_fixedUpdate = FixedUpdate;
	}

	internal static int Paced(int count)
	{
		float num = Time.unscaledDeltaTime * 60f;
		if (!(num < 1f))
		{
			return count;
		}
		return Mathf.Max(1, Mathf.CeilToInt((float)count * num));
	}

	public abstract void Bind(ConfigFile config);

	protected virtual void Update()
	{
	}

	protected virtual void LateUpdate()
	{
	}

	protected virtual void FixedUpdate()
	{
	}

	protected virtual void ApplicationPause(bool paused)
	{
	}

	internal void RunUpdate()
	{
		Guard(_update);
	}

	internal void RunLateUpdate()
	{
		Guard(_lateUpdate);
	}

	internal void RunFixedUpdate()
	{
		Guard(_fixedUpdate);
	}

	internal void RunApplicationPause(bool paused)
	{
		if (_errors >= 20)
		{
			return;
		}
		try
		{
			ApplicationPause(paused);
		}
		catch (Exception e)
		{
			Failed(e);
		}
	}

	private void Guard(Action action)
	{
		if (_errors >= 20)
		{
			return;
		}
		try
		{
			action();
		}
		catch (Exception e)
		{
			Failed(e);
		}
	}

	private void Failed(Exception e)
	{
		_errors++;
		if (_errors <= 3)
		{
			Plugin.Log.LogError($"{GetType().Name}: {e}");
		}
		if (_errors == 20)
		{
			Plugin.Log.LogError(GetType().Name + " kept failing, so its per-frame code is now off.");
		}
	}
}
