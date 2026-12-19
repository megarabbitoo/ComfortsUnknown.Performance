using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.Audio;

namespace ComfortsUnknown.Performance;

internal sealed class FarSounds : Feature
{
	private sealed class Clock
	{
		public AudioMixerGroup Group;

		public AudioSource Source;

		public int At;

		public bool Running;

		public double Played;

		public double Rate = 1.0;

		public double RateFrom;

		public double RateSince = -1.0;
	}

	private sealed class Tracked
	{
		public AudioSource Source;

		public Transform Transform;

		public bool Moves;

		public Vector3 At;

		public float Range;

		public bool Fits = true;

		public float PlayingSince = -3f;

		public bool Paused;

		public Clock Clock;

		public double PlayedAtPause;

		public AudioClip Clip;

		public int PausedAt;
	}

	internal static ConfigEntry<bool> Enabled;

	private const float ResumeMargin = 1f;

	private const float PauseMargin = 3f;

	private const float LeastPlaying = 3f;

	private const int ClockRate = 48000;

	private const int ClockLength = 192000;

	private const int MostLostClocks = 5;

	private const float ForgetLostClock = 300f;

	private static readonly List<Tracked> All = new List<Tracked>();

	private static readonly HashSet<AudioSource> Known = new HashSet<AudioSource>();

	private static readonly List<Clock> Clocks = new List<Clock>();

	private static AudioClip _clockClip;

	private static AudioMixer _mixer;

	private static AudioListener _listener;

	private static double _lastDsp = -1.0;

	private static int _next;

	private static int _nextSearch;

	private static int _lostClocks;

	private static int _swapsSeen;

	private static float _lostAt;

	private static bool _wasLoading = true;

	private static bool _broken;

	internal static int Paused;

	internal static int Watched;

	internal static long Pauses;

	internal static long Resumes;

	internal static long SwitchedOff;

	internal static long NotAsLeft;

	internal static int ReadEveryFrame()
	{
		int num = 0;
		foreach (Tracked item in All)
		{
			if (item.Moves)
			{
				num++;
			}
		}
		return num;
	}

	internal static int KeptPlacesOff()
	{
		int num = 0;
		foreach (Tracked item in All)
		{
			if (!item.Moves && item.Source != null && item.Transform.position != item.At)
			{
				num++;
			}
		}
		return num;
	}

	public override void Bind(ConfigFile config)
	{
		Enabled = config.Bind("Performance", "PauseFarSounds", defaultValue: true, "The mod pauses sounds that are out of reach of the player (like drop capsules' hum, the wind holes in Gravel Lands and the crystals' sounds deeper down).");
		VideoSettings.Toggle(Enabled, "Pause far-away sounds", Enabled.Description.Description);
	}

	protected override void LateUpdate()
	{
		if (_broken)
		{
			return;
		}
		try
		{
			WorldGeneration world = WorldGeneration.world;
			int num;
			if (!(world == null) && !world.generatingWorld)
			{
				num = ((!world.worldExists) ? 1 : 0);
				if (num == 0)
				{
					goto IL_003c;
				}
			}
			else
			{
				num = 1;
			}
			if (!_wasLoading)
			{
				ResumeAll(forget: true);
			}
			goto IL_003c;
			IL_003c:
			if (num == 0 && _wasLoading)
			{
				Find();
			}
			_wasLoading = (byte)num != 0;
			if (num != 0)
			{
				return;
			}
			if (!Enabled.Value || PerformanceFixes.Suspended)
			{
				if (Paused > 0 || Clocks.Count > 0)
				{
					ResumeAll(forget: false);
				}
				return;
			}
			Step();
			if (_lostClocks > 0 && Time.unscaledTime - _lostAt > 300f)
			{
				_lostClocks = 0;
			}
			if (_lostClocks >= 5)
			{
				Fail(new InvalidOperationException("its clock keeps stopping"));
			}
		}
		catch (Exception e)
		{
			Fail(e);
		}
	}

	protected override void ApplicationPause(bool paused)
	{
		if (_broken || !paused)
		{
			return;
		}
		try
		{
			if (Paused > 0 || Clocks.Count > 0)
			{
				ResumeAll(forget: false);
			}
		}
		catch (Exception e)
		{
			Fail(e);
		}
	}

	private static void Fail(Exception e)
	{
		_broken = true;
		Plugin.Log.LogError($"Pause far-away sounds: {e}");
		try
		{
			ResumeAll(forget: true);
		}
		catch (Exception)
		{
		}
		Plugin.Log.LogError("Pause far-away sounds stopped working, so every sound is playing as the game has it.");
	}

	private static void Find()
	{
		AudioSource[] array = UnityEngine.Object.FindObjectsOfType<AudioSource>();
		foreach (AudioSource audioSource in array)
		{
			if (audioSource == null || Known.Contains(audioSource))
			{
				continue;
			}
			string name = audioSource.gameObject.name;
			CrystalBehaviour component = audioSource.GetComponent<CrystalBehaviour>();
			bool flag = component != null;
			if ((!flag && !name.StartsWith("wallholes", StringComparison.Ordinal) && !name.StartsWith("dropcapsule", StringComparison.Ordinal)) || !audioSource.playOnAwake || !audioSource.loop || !Fits(audioSource))
			{
				continue;
			}
			Known.Add(audioSource);
			if (_mixer == null && audioSource.outputAudioMixerGroup != null)
			{
				_mixer = audioSource.outputAudioMixerGroup.audioMixer;
			}
			bool moves = (flag ? Crystals.CanMove(component) : (audioSource.GetComponentInParent<Rigidbody>() != null));
			Rigidbody2D[] componentsInParent = audioSource.GetComponentsInParent<Rigidbody2D>();
			foreach (Rigidbody2D rigidbody2D in componentsInParent)
			{
				if (rigidbody2D.bodyType != RigidbodyType2D.Static || rigidbody2D.GetComponent<ChunkScript>() == null)
				{
					moves = true;
				}
			}
			All.Add(new Tracked
			{
				Source = audioSource,
				Transform = audioSource.transform,
				Moves = moves,
				At = audioSource.transform.position,
				Range = audioSource.maxDistance
			});
		}
		Watched = All.Count;
	}

	private static bool Fits(AudioSource s)
	{
		if (s.spatialBlend == 1f && s.rolloffMode == AudioRolloffMode.Linear && s.maxDistance > s.minDistance && s.dopplerLevel == 0f)
		{
			return !s.ignoreListenerPause;
		}
		return false;
	}

	private static bool AtNormalSpeed()
	{
		if (_mixer != null && _mixer.GetFloat("GlobalPitch", out var value))
		{
			return Math.Abs(value - 1f) < 0.0001f;
		}
		return Time.timeScale == 1f;
	}

	private static void Step()
	{
		TickClocks();
		if (!AtNormalSpeed())
		{
			if (Paused > 0 || Clocks.Count > 0)
			{
				ResumeAll(forget: false);
			}
			return;
		}
		if (_listener == null || !_listener.isActiveAndEnabled)
		{
			_listener = null;
			if (Time.frameCount < _nextSearch)
			{
				return;
			}
			_nextSearch = Time.frameCount + 30;
			_listener = UnityEngine.Object.FindObjectOfType<AudioListener>();
			if (_listener == null)
			{
				return;
			}
		}
		Vector3 position = _listener.transform.position;
		float unscaledTime = Time.unscaledTime;
		if (Crystals.Swaps != _swapsSeen)
		{
			_swapsSeen = Crystals.Swaps;
			foreach (Tracked item in All)
			{
				if (!item.Moves && item.Source != null)
				{
					item.At = item.Transform.position;
				}
			}
		}
		LookAgain();
		for (int num = All.Count - 1; num >= 0; num--)
		{
			Tracked tracked = All[num];
			AudioSource source = tracked.Source;
			if (source == null)
			{
				if (tracked.Paused)
				{
					Paused--;
				}
				Known.Remove(source);
				All.RemoveAt(num);
			}
			else if (tracked.Fits)
			{
				Vector3 vector = (tracked.Moves ? tracked.Transform.position : tracked.At);
				float num2 = vector.x - position.x;
				float num3 = vector.y - position.y;
				float num4 = vector.z - position.z;
				float num5 = num2 * num2 + num3 * num3 + num4 * num4;
				if (tracked.Paused)
				{
					float num6 = tracked.Range + 1f;
					if (num5 <= num6 * num6)
					{
						Resume(tracked);
					}
				}
				else
				{
					float num7 = tracked.Range + 3f;
					if (num5 > num7 * num7 && unscaledTime - tracked.PlayingSince >= 3f && source.isPlaying && source.loop && source.clip != null)
					{
						Clock clock = ClockFor(source.outputAudioMixerGroup);
						if (clock.Running)
						{
							Pause(tracked, clock);
						}
					}
				}
			}
		}
	}

	private static void LookAgain()
	{
		if (All.Count == 0)
		{
			return;
		}
		if (_next >= All.Count)
		{
			_next = 0;
		}
		Tracked tracked = All[_next++];
		AudioSource source = tracked.Source;
		if (source == null)
		{
			return;
		}
		if (!tracked.Moves)
		{
			Vector3 position = tracked.Transform.position;
			if (position != tracked.At)
			{
				tracked.Moves = true;
				tracked.At = position;
			}
		}
		tracked.Range = source.maxDistance;
		tracked.Fits = Fits(source);
		if (tracked.Paused)
		{
			if (!source.isActiveAndEnabled)
			{
				SwitchedOff++;
				Release(tracked);
			}
			else if (source.isPlaying)
			{
				NotAsLeft++;
				Release(tracked);
			}
			else if (!tracked.Fits)
			{
				Resume(tracked);
			}
		}
	}

	private static void Pause(Tracked t, Clock clock)
	{
		AudioSource source = t.Source;
		t.Clock = clock;
		t.PlayedAtPause = clock.Played;
		t.Clip = source.clip;
		t.PausedAt = source.timeSamples;
		source.Pause();
		t.Paused = true;
		Paused++;
		Pauses++;
	}

	private static bool AsLeft(Tracked t)
	{
		AudioSource source = t.Source;
		int samples = t.Clip.samples;
		if (!source.isActiveAndEnabled || source.isPlaying || source.clip != t.Clip || samples <= 0)
		{
			return false;
		}
		long num = ((long)source.timeSamples - (long)t.PausedAt) % samples;
		if (num < 0)
		{
			num += samples;
		}
		return num <= t.Clip.frequency / 2;
	}

	private static void Resume(Tracked t)
	{
		AudioSource source = t.Source;
		if (AsLeft(t))
		{
			double num = t.Clip.samples;
			double num2 = ((double)t.PausedAt + (t.Clock.Played - t.PlayedAtPause) * (double)source.pitch * (double)t.Clip.frequency) % num;
			if (num2 < 0.0)
			{
				num2 += num;
			}
			source.timeSamples = Math.Min((int)num2, t.Clip.samples - 1);
			source.UnPause();
			t.PlayingSince = Time.unscaledTime;
			Resumes++;
		}
		else if (!source.isActiveAndEnabled)
		{
			SwitchedOff++;
		}
		else
		{
			NotAsLeft++;
		}
		Release(t);
	}

	private static void Release(Tracked t)
	{
		if (t.Paused)
		{
			t.Paused = false;
			t.Clip = null;
			t.Clock = null;
			Paused--;
		}
	}

	private static void ResumeAll(bool forget)
	{
		TickClocks();
		int num = 0;
		Exception ex = null;
		foreach (Tracked item in All)
		{
			if (!item.Paused)
			{
				continue;
			}
			try
			{
				if (item.Source != null)
				{
					Resume(item);
				}
			}
			catch (Exception ex2)
			{
				num++;
				if (ex == null)
				{
					ex = ex2;
				}
			}
			finally
			{
				Release(item);
			}
		}
		Paused = 0;
		if (num > 0)
		{
			Plugin.Log.LogWarning($"Pause far-away sounds: {num} sound(s) couldn't be resumed: {ex}");
		}
		DropClocks();
		if (forget)
		{
			All.Clear();
			Known.Clear();
			Watched = 0;
			_listener = null;
			_mixer = null;
		}
	}

	private static Clock ClockFor(AudioMixerGroup group)
	{
		foreach (Clock clock2 in Clocks)
		{
			if (clock2.Group == group)
			{
				return clock2;
			}
		}
		if (_clockClip == null)
		{
			_clockClip = AudioClip.Create("ComfortsUnknown far sounds clock", 192000, 1, 48000, stream: false);
			_clockClip.hideFlags = HideFlags.HideAndDontSave;
		}
		AudioSource audioSource = new GameObject("ComfortsUnknown far sounds clock")
		{
			hideFlags = HideFlags.HideAndDontSave
		}.AddComponent<AudioSource>();
		audioSource.playOnAwake = false;
		audioSource.clip = _clockClip;
		audioSource.loop = true;
		audioSource.volume = 0f;
		audioSource.priority = 256;
		audioSource.spatialBlend = 0f;
		audioSource.dopplerLevel = 0f;
		audioSource.outputAudioMixerGroup = group;
		audioSource.Play();
		Clock clock = new Clock
		{
			Group = group,
			Source = audioSource,
			At = audioSource.timeSamples
		};
		Clocks.Add(clock);
		return clock;
	}

	private static void TickClocks()
	{
		double dspTime = AudioSettings.dspTime;
		double num = ((_lastDsp < 0.0) ? 0.0 : Math.Max(0.0, dspTime - _lastDsp));
		_lastDsp = dspTime;
		for (int num2 = Clocks.Count - 1; num2 >= 0; num2--)
		{
			Clock clock = Clocks[num2];
			if (clock.Source == null || !clock.Source.isPlaying)
			{
				LostClock(clock);
				Clocks.RemoveAt(num2);
			}
			else
			{
				int timeSamples = clock.Source.timeSamples;
				long num3 = (long)timeSamples - (long)clock.At;
				double num4 = num * clock.Rate * 48000.0;
				num3 += 192000 * (long)Math.Round((num4 - (double)num3) / 192000.0);
				clock.At = timeSamples;
				if (!clock.Running)
				{
					if (num3 > 0)
					{
						clock.Running = true;
					}
				}
				else
				{
					clock.Played += (double)num3 / 48000.0;
					if (clock.RateSince < 0.0)
					{
						clock.RateFrom = clock.Played;
						clock.RateSince = dspTime;
					}
					else if (dspTime - clock.RateSince >= 0.5)
					{
						clock.Rate = (clock.Played - clock.RateFrom) / (dspTime - clock.RateSince);
						clock.RateFrom = clock.Played;
						clock.RateSince = dspTime;
					}
				}
			}
		}
	}

	private static void LostClock(Clock c)
	{
		foreach (Tracked item in All)
		{
			if (item.Paused && item.Clock == c && item.Source != null)
			{
				Resume(item);
			}
		}
		if (c.Source != null)
		{
			UnityEngine.Object.Destroy(c.Source.gameObject);
		}
		_lostClocks++;
		_lostAt = Time.unscaledTime;
		Plugin.Log.LogWarning($"Pause far-away sounds: its clock stopped ({_lostClocks} times now); its sounds were carried on.");
	}

	private static void DropClocks()
	{
		foreach (Clock clock in Clocks)
		{
			if (clock.Source != null)
			{
				UnityEngine.Object.Destroy(clock.Source.gameObject);
			}
		}
		Clocks.Clear();
		_lastDsp = -1.0;
	}
}
