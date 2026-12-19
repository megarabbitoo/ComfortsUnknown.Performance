using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading;

namespace ComfortsUnknown.Performance;

internal sealed class NoiseAhead
{
	internal enum Kind
	{
		Fixed,
		RowFrequency,
		CellFrequency
	}

	internal sealed class Track
	{
		public FastNoiseLite Game;

		public FastNoiseLite Settings;

		public Kind Kind;

		public int Source = -1;

		public float A;

		public float B;

		public float YScale = 1f;

		internal float[] Values;

		internal int[] CellFrequencies;

		internal int[] RowFrequencies;

		internal bool[] RowSeen;

		internal int RowsSeen;

		internal int LearnColumn = -1;

		internal int[] Ready;

		internal int[] Writing;

		internal int Next;

		internal volatile bool Wanted;

		internal volatile bool Dropped;

		internal long Hits;

		internal long Misses;

		internal long Early;
	}

	private const int IdleMs = 3000;

	private const int EagerMs = 50;

	internal readonly Track[] Tracks;

	internal readonly int Width;

	internal readonly int Height;

	internal readonly int Ring;

	internal readonly int Helpers;

	internal bool CheckAll;

	internal long Asked;

	internal long Handed;

	internal long Differ;

	internal Exception Failed;

	private volatile bool _cancelled;

	private int _consumed;

	private int _column = -1;

	private Track _last;

	private static Func<FastNoiseLite, FastNoiseLite, bool> _same;

	private static Func<FastNoiseLite, FastNoiseLite, bool> _sameShape;

	private static Func<FastNoiseLite, float> _frequency;

	private static MethodInfo _memberwiseClone;

	private static string _setUpError;

	private static bool _setUp;

	internal static string SetUp()
	{
		if (_setUp)
		{
			return _setUpError;
		}
		_setUp = true;
		try
		{
			FieldInfo field = typeof(FastNoiseLite).GetField("mFrequency", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
			if (field == null || field.FieldType != typeof(float))
			{
				throw new MissingFieldException("FastNoiseLite", "mFrequency");
			}
			_same = Comparer(withFrequency: true);
			_sameShape = Comparer(withFrequency: false);
			if (_same == null || _sameShape == null)
			{
				throw new InvalidOperationException("a setting of a kind it can't compare");
			}
			DynamicMethod dynamicMethod = new DynamicMethod("ComfortsUnknown_NoiseFrequency", typeof(float), new Type[1] { typeof(FastNoiseLite) }, typeof(NoiseAhead).Module, skipVisibility: true);
			ILGenerator iLGenerator = dynamicMethod.GetILGenerator();
			iLGenerator.Emit(OpCodes.Ldarg_0);
			iLGenerator.Emit(OpCodes.Ldfld, field);
			iLGenerator.Emit(OpCodes.Ret);
			_frequency = (Func<FastNoiseLite, float>)dynamicMethod.CreateDelegate(typeof(Func<FastNoiseLite, float>));
			_memberwiseClone = typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic);
			FastNoiseLite fastNoiseLite = new FastNoiseLite(12345);
			fastNoiseLite.SetFractalType(FastNoiseLite.FractalType.FBm);
			FastNoiseLite fastNoiseLite2 = Copy(fastNoiseLite);
			bool num = fastNoiseLite != fastNoiseLite2 && _same(fastNoiseLite, fastNoiseLite2) && _sameShape(fastNoiseLite, fastNoiseLite2);
			fastNoiseLite2.SetFrequency(0.5f);
			bool num2 = num & (!_same(fastNoiseLite, fastNoiseLite2) && _sameShape(fastNoiseLite, fastNoiseLite2) && FrequencyBits(fastNoiseLite2) == BitConverter.SingleToInt32Bits(0.5f));
			fastNoiseLite2.SetFractalOctaves(5);
			if (!(num2 & !_sameShape(fastNoiseLite, fastNoiseLite2) & (BitConverter.SingleToInt32Bits(fastNoiseLite.GetNoise(3f, 7f)) == BitConverter.SingleToInt32Bits(Copy(fastNoiseLite).GetNoise(3f, 7f)))))
			{
				throw new InvalidOperationException("its settings didn't compare as expected");
			}
			_setUpError = null;
		}
		catch (Exception ex)
		{
			_setUpError = ex.Message;
		}
		return _setUpError;
	}

	internal static FastNoiseLite Copy(FastNoiseLite noise)
	{
		return (FastNoiseLite)_memberwiseClone.Invoke(noise, null);
	}

	private static int FrequencyBits(FastNoiseLite noise)
	{
		return BitConverter.SingleToInt32Bits(_frequency(noise));
	}

	private static Func<FastNoiseLite, FastNoiseLite, bool> Comparer(bool withFrequency)
	{
		DynamicMethod dynamicMethod = new DynamicMethod(withFrequency ? "ComfortsUnknown_SameNoise" : "ComfortsUnknown_SameNoiseShape", typeof(bool), new Type[2]
		{
			typeof(FastNoiseLite),
			typeof(FastNoiseLite)
		}, typeof(NoiseAhead).Module, skipVisibility: true);
		ILGenerator iLGenerator = dynamicMethod.GetILGenerator();
		Label label = iLGenerator.DefineLabel();
		FieldInfo[] fields = typeof(FastNoiseLite).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
		foreach (FieldInfo fieldInfo in fields)
		{
			if (!withFrequency && fieldInfo.Name == "mFrequency")
			{
				continue;
			}
			Type type = (fieldInfo.FieldType.IsEnum ? Enum.GetUnderlyingType(fieldInfo.FieldType) : fieldInfo.FieldType);
			if (type == typeof(float) || type == typeof(double))
			{
				OpCode opcode = ((type == typeof(float)) ? OpCodes.Ldind_I4 : OpCodes.Ldind_I8);
				iLGenerator.Emit(OpCodes.Ldarg_0);
				iLGenerator.Emit(OpCodes.Ldflda, fieldInfo);
				iLGenerator.Emit(opcode);
				iLGenerator.Emit(OpCodes.Ldarg_1);
				iLGenerator.Emit(OpCodes.Ldflda, fieldInfo);
				iLGenerator.Emit(opcode);
			}
			else
			{
				if (!type.IsPrimitive && type.IsValueType)
				{
					return null;
				}
				iLGenerator.Emit(OpCodes.Ldarg_0);
				iLGenerator.Emit(OpCodes.Ldfld, fieldInfo);
				iLGenerator.Emit(OpCodes.Ldarg_1);
				iLGenerator.Emit(OpCodes.Ldfld, fieldInfo);
			}
			iLGenerator.Emit(OpCodes.Bne_Un, label);
		}
		iLGenerator.Emit(OpCodes.Ldc_I4_1);
		iLGenerator.Emit(OpCodes.Ret);
		iLGenerator.MarkLabel(label);
		iLGenerator.Emit(OpCodes.Ldc_I4_0);
		iLGenerator.Emit(OpCodes.Ret);
		return (Func<FastNoiseLite, FastNoiseLite, bool>)dynamicMethod.CreateDelegate(typeof(Func<FastNoiseLite, FastNoiseLite, bool>));
	}

	internal NoiseAhead(IList<FastNoiseLite> makers, int width, int height, int helpers, int ring)
	{
		Width = width;
		Height = height;
		Helpers = helpers;
		Ring = ring;
		Tracks = new Track[makers.Count];
		for (int i = 0; i < Tracks.Length; i++)
		{
			Tracks[i] = new Track
			{
				Game = makers[i],
				Settings = Copy(makers[i])
			};
		}
	}

	internal void Start()
	{
		Track[] tracks = Tracks;
		foreach (Track track in tracks)
		{
			if (track.Kind == Kind.CellFrequency && (track.Source < 0 || track.Source >= Tracks.Length || Tracks[track.Source].Kind != Kind.Fixed))
			{
				track.Kind = Kind.Fixed;
			}
			track.Values = new float[Ring * Height];
			track.Ready = new int[Ring];
			track.Writing = new int[Ring];
			for (int j = 0; j < Ring; j++)
			{
				track.Ready[j] = -1;
			}
			if (track.Kind == Kind.CellFrequency)
			{
				track.CellFrequencies = new int[Ring * Height];
			}
			if (track.Kind == Kind.RowFrequency)
			{
				track.RowFrequencies = new int[Height];
				track.RowSeen = new bool[Height];
			}
		}
		for (int k = 0; k < Helpers; k++)
		{
			Thread thread = new Thread(Helper, 262144);
			thread.IsBackground = true;
			thread.Priority = ThreadPriority.BelowNormal;
			thread.Name = "Terrain noise " + (k + 1);
			thread.Start();
		}
	}

	internal void Stop()
	{
		_cancelled = true;
	}

	private Track Find(FastNoiseLite noise)
	{
		Track last = _last;
		if (last != null && last.Game == noise)
		{
			return last;
		}
		Track[] tracks = Tracks;
		for (int i = 0; i < tracks.Length; i++)
		{
			if (tracks[i].Game == noise)
			{
				return _last = tracks[i];
			}
		}
		return null;
	}

	internal bool TryGet(FastNoiseLite noise, float x, float y, out float value)
	{
		value = 0f;
		Track track = Find(noise);
		if (track == null)
		{
			return false;
		}
		Asked++;
		int num = (int)x;
		if ((float)num != x || (uint)num >= (uint)Width)
		{
			return false;
		}
		int num2;
		if (track.YScale == 1f)
		{
			num2 = (int)y;
			if ((float)num2 != y)
			{
				return false;
			}
		}
		else
		{
			num2 = (int)Math.Round(y / track.YScale);
			if ((float)num2 * track.YScale != y)
			{
				return false;
			}
		}
		if ((uint)num2 >= (uint)Height)
		{
			return false;
		}
		if (num != _column)
		{
			if (num < _column)
			{
				return false;
			}
			_column = num;
			Volatile.Write(ref _consumed, num);
			NewColumn(num);
		}
		if (track.Dropped)
		{
			return false;
		}
		if (!track.Wanted)
		{
			FirstAsked(track, noise, num, num2);
			return false;
		}
		int num3 = num % Ring;
		if (Volatile.Read(ref track.Ready[num3]) != num)
		{
			track.Early++;
			return false;
		}
		int num4 = num3 * Height + num2;
		if (!(track.Kind switch
		{
			Kind.Fixed => _same(noise, track.Settings), 
			Kind.RowFrequency => _sameShape(noise, track.Settings) && FrequencyBits(noise) == track.RowFrequencies[num2], 
			_ => _sameShape(noise, track.Settings) && FrequencyBits(noise) == track.CellFrequencies[num4], 
		}))
		{
			if (++track.Misses > 4096 && track.Misses > track.Hits)
			{
				track.Dropped = true;
			}
			return false;
		}
		value = track.Values[num4];
		track.Hits++;
		Handed++;
		if (CheckAll)
		{
			float noise2 = noise.GetNoise(x, y);
			if (BitConverter.SingleToInt32Bits(value) != BitConverter.SingleToInt32Bits(noise2))
			{
				Differ++;
				value = noise2;
			}
		}
		return true;
	}

	private void FirstAsked(Track track, FastNoiseLite noise, int column, int row)
	{
		if (track.Kind != Kind.RowFrequency)
		{
			Volatile.Write(ref track.Next, column);
			track.Wanted = true;
			return;
		}
		if (track.LearnColumn < 0)
		{
			track.LearnColumn = column;
		}
		if (column != track.LearnColumn || !_sameShape(noise, track.Settings))
		{
			track.Dropped = true;
			return;
		}
		if (!track.RowSeen[row])
		{
			track.RowSeen[row] = true;
			track.RowsSeen++;
		}
		track.RowFrequencies[row] = FrequencyBits(noise);
	}

	private void NewColumn(int column)
	{
		Track[] tracks = Tracks;
		foreach (Track track in tracks)
		{
			if (track.Kind == Kind.RowFrequency && !track.Wanted && !track.Dropped && track.LearnColumn >= 0)
			{
				if (track.RowsSeen != Height)
				{
					track.Dropped = true;
					continue;
				}
				Volatile.Write(ref track.Next, column);
				track.Wanted = true;
			}
		}
	}

	internal string Summary()
	{
		List<string> list = new List<string>();
		Track[] tracks = Tracks;
		foreach (Track track in tracks)
		{
			list.Add(string.Format("{0}/{1}/{2}{3}{4}", track.Hits, track.Misses, track.Early, track.Dropped ? " dropped" : "", (track.Wanted || track.Dropped) ? "" : " never asked"));
		}
		return string.Format("{0} helpers, {1} noise makers (handed over/other settings/not ready yet: {2})", Helpers, Tracks.Length, string.Join(", ", list)) + ((Failed != null) ? ("; a helper failed: " + Failed.GetType().Name + ": " + Failed.Message) : "");
	}

	private void Helper()
	{
		try
		{
			Track[] tracks = Tracks;
			FastNoiseLite[] array = new FastNoiseLite[tracks.Length];
			for (int i = 0; i < tracks.Length; i++)
			{
				array[i] = Copy(tracks[i].Settings);
			}
			Stopwatch stopwatch = Stopwatch.StartNew();
			while (!_cancelled)
			{
				int num = Volatile.Read(ref _consumed);
				int num2 = Math.Min(Width, num + Ring);
				int num3 = -1;
				int num4 = int.MaxValue;
				bool flag = false;
				bool flag2 = false;
				bool flag3 = false;
				for (int j = 0; j < tracks.Length; j++)
				{
					Track track = tracks[j];
					if (track.Dropped)
					{
						continue;
					}
					if (!track.Wanted)
					{
						flag3 = true;
						continue;
					}
					flag = true;
					int num5 = Volatile.Read(ref track.Next);
					if (num5 < num)
					{
						Interlocked.CompareExchange(ref track.Next, num, num5);
						num5 = Volatile.Read(ref track.Next);
					}
					if (num5 < Width)
					{
						flag2 = true;
					}
					if (num5 < num2 && num5 < num4)
					{
						num3 = j;
						num4 = num5;
					}
				}
				if (num3 < 0)
				{
					if ((!flag2 && (!flag3 || num >= Width - 1)) || stopwatch.ElapsedMilliseconds > 3000)
					{
						break;
					}
					if (flag || stopwatch.ElapsedMilliseconds > 50)
					{
						Thread.Sleep(1);
					}
					else
					{
						Thread.Yield();
					}
				}
				else
				{
					Track track2 = tracks[num3];
					if (Interlocked.CompareExchange(ref track2.Next, num4 + 1, num4) == num4)
					{
						WorkOut(track2, array[num3], (track2.Source >= 0) ? array[track2.Source] : null, num4);
						stopwatch.Restart();
					}
				}
			}
		}
		catch (Exception failed)
		{
			Failed = failed;
		}
	}

	private void WorkOut(Track track, FastNoiseLite noise, FastNoiseLite source, int column)
	{
		int num = column % Ring;
		int height = Height;
		if (Interlocked.CompareExchange(ref track.Writing[num], 1, 0) != 0)
		{
			return;
		}
		try
		{
			if (column < Volatile.Read(ref _consumed))
			{
				return;
			}
			Volatile.Write(ref track.Ready[num], -1);
			float[] values = track.Values;
			int num2 = num * height;
			float x = column;
			switch (track.Kind)
			{
			case Kind.Fixed:
				if (track.YScale == 1f)
				{
					for (int k = 0; k < height; k++)
					{
						values[num2 + k] = noise.GetNoise(x, k);
					}
				}
				else
				{
					for (int l = 0; l < height; l++)
					{
						values[num2 + l] = noise.GetNoise(x, (float)l * track.YScale);
					}
				}
				break;
			case Kind.RowFrequency:
			{
				int[] rowFrequencies = track.RowFrequencies;
				for (int j = 0; j < height; j++)
				{
					noise.SetFrequency(BitConverter.Int32BitsToSingle(rowFrequencies[j]));
					values[num2 + j] = noise.GetNoise(x, j);
				}
				break;
			}
			default:
			{
				if (source == null)
				{
					return;
				}
				int[] cellFrequencies = track.CellFrequencies;
				for (int i = 0; i < height; i++)
				{
					float num3 = track.A + source.GetNoise(x, i) * track.B;
					noise.SetFrequency(num3);
					cellFrequencies[num2 + i] = BitConverter.SingleToInt32Bits(num3);
					values[num2 + i] = noise.GetNoise(x, i);
				}
				break;
			}
			}
			if (!_cancelled)
			{
				Volatile.Write(ref track.Ready[num], column);
			}
		}
		finally
		{
			Volatile.Write(ref track.Writing[num], 0);
		}
	}
}
