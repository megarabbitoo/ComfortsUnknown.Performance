using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ComfortsUnknown.Performance;

internal static class Lang
{
	private static readonly string ModName = typeof(Lang).Assembly.GetName().Name;

	private static string _language;

	private static Dictionary<string, string> _table;

	internal static HashSet<string> Asked = null;

	internal static HashSet<string> Untranslated = null;

	internal static string Language => _language;

	internal static int Count
	{
		get
		{
			if (_table == null)
			{
				return 0;
			}
			return _table.Count;
		}
	}

	internal static ICollection<string> Translated
	{
		get
		{
			if (_table == null)
			{
				return Array.Empty<string>();
			}
			return _table.Keys;
		}
	}

	internal static string ListSeparator => T("{0}, {1}", string.Empty, string.Empty);

	internal static string T(string english)
	{
		if (english == null)
		{
			return null;
		}
		if (!string.Equals(Locale.currentLangName, _language, StringComparison.Ordinal))
		{
			Pick();
		}
		if (Asked != null)
		{
			Asked.Add(english);
		}
		if (_table == null)
		{
			return english;
		}
		if (_table.TryGetValue(english, out var value))
		{
			return value;
		}
		if (Untranslated != null)
		{
			Untranslated.Add(english);
		}
		return english;
	}

	internal static string T(string english, params object[] args)
	{
		string text = T(english);
		if ((object)text != english)
		{
			try
			{
				return string.Format(text, args);
			}
			catch (FormatException)
			{
			}
		}
		return string.Format(english, args);
	}

	private static void Pick()
	{
		string text = (_language = Locale.currentLangName);
		_table = null;
		if (string.IsNullOrEmpty(text))
		{
			return;
		}
		try
		{
			Dictionary<string, string> dictionary = new Dictionary<string, string>(StringComparer.Ordinal);
			string text2 = ReadBuiltIn(text, dictionary);
			int count = dictionary.Count;
			string text3 = ReadFile(text, dictionary);
			if (dictionary.Count != 0)
			{
				_table = dictionary;
				Plugin.Log.LogInfo(string.Format("Texts in {0}: {1} built in{2}", text, count, (text2 != null && !text2.Equals(text, StringComparison.OrdinalIgnoreCase)) ? (" (" + text2 + ")") : "") + ((text3 != null) ? $", {Path.GetFileName(text3)} read on top ({dictionary.Count} in all)" : "") + ".");
			}
		}
		catch (Exception ex)
		{
			Plugin.Log.LogWarning("Couldn't read the mod's " + text + " texts, so they stay in English: " + ex.Message);
		}
	}

	private static string ReadBuiltIn(string language, Dictionary<string, string> table)
	{
		string text = ModName + ".Lang.";
		string text2 = ((language.IndexOf('-') > 0) ? language.Substring(0, language.IndexOf('-') + 1) : null);
		string text3 = null;
		string[] manifestResourceNames = typeof(Lang).Assembly.GetManifestResourceNames();
		foreach (string text4 in manifestResourceNames)
		{
			if (text4.StartsWith(text, StringComparison.Ordinal) && text4.EndsWith(".txt", StringComparison.Ordinal))
			{
				string text5 = text4.Substring(text.Length, text4.Length - text.Length - 4);
				if (text5.Equals(language, StringComparison.OrdinalIgnoreCase))
				{
					text3 = text4;
					break;
				}
				if (text3 == null && text2 != null && text5.StartsWith(text2, StringComparison.OrdinalIgnoreCase))
				{
					text3 = text4;
				}
			}
		}
		if (text3 == null)
		{
			return null;
		}
		using (Stream stream = typeof(Lang).Assembly.GetManifestResourceStream(text3))
		{
			using StreamReader reader = new StreamReader(stream, Encoding.UTF8);
			Read(reader, table);
		}
		return text3.Substring(text.Length, text3.Length - text.Length - 4);
	}

	private static string ReadFile(string language, Dictionary<string, string> table)
	{
		string directoryName = Path.GetDirectoryName(typeof(Lang).Assembly.Location);
		if (string.IsNullOrEmpty(directoryName))
		{
			return null;
		}
		string text = Path.Combine(directoryName, ModName + "." + language + ".txt");
		if (!File.Exists(text))
		{
			return null;
		}
		using StreamReader reader = new StreamReader(text, Encoding.UTF8);
		Read(reader, table);
		return text;
	}

	private static void Read(TextReader reader, Dictionary<string, string> table)
	{
		string text = null;
		string text2;
		while ((text2 = reader.ReadLine()) != null)
		{
			text2 = text2.Trim().TrimStart('\ufeff');
			if (text2.Length == 0 || text2[0] == '#')
			{
				continue;
			}
			if (text2[0] != '=')
			{
				text = Unescape(text2);
				continue;
			}
			string text3 = Unescape(text2.Substring(1).Trim());
			if (text != null && text3.Length > 0)
			{
				table[text] = text3;
			}
			text = null;
		}
	}

	private static string Unescape(string text)
	{
		if (text.IndexOf('\\') < 0)
		{
			return text;
		}
		StringBuilder stringBuilder = new StringBuilder(text.Length);
		for (int i = 0; i < text.Length; i++)
		{
			char c = text[i];
			if (c == '\\' && i + 1 < text.Length)
			{
				switch (text[i + 1])
				{
				case 'n':
					stringBuilder.Append('\n');
					i++;
					continue;
				case '\\':
					stringBuilder.Append('\\');
					i++;
					continue;
				}
			}
			stringBuilder.Append(c);
		}
		return stringBuilder.ToString();
	}
}
