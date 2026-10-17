// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Text;

namespace MeleeTerraria.Common.Configs
{
	/// <summary>
	/// Player data root and asset paths. Terraria-free so tools/paths can compile it alone.
	/// A non-empty configured value always wins. Empty means the folder under the data root.
	/// The root is the first line of Terrasmash.root.txt next to the save path, or
	/// Path.Combine(savePath, "Terrasmash") when that pointer is missing, empty, or not a real folder.
	/// </summary>
	public static class TerrasmashPaths
	{
		public const string RootFileName = "Terrasmash.root.txt";
		public const string DefaultFolderName = "Terrasmash";

		public static string DefaultRoot(string savePath) =>
			Path.Combine(savePath ?? "", DefaultFolderName);

		public static string DataRoot(string savePath, out string note) =>
			DataRoot(savePath, out note, Directory.Exists);

		/// <summary>
		/// <paramref name="note"/> is null when the pointer is missing (the normal case) or names a folder
		/// that exists. It is one sentence when the pointer cannot be read, is not an absolute path, or
		/// names a folder that does not exist.
		/// </summary>
		public static string DataRoot(string savePath, out string note, Func<string, bool> directoryExists)
		{
			note = null;
			string fallback = DefaultRoot(savePath);
			if (string.IsNullOrWhiteSpace(savePath))
			{
				note = "Terrasmash data root: save path is empty. Using " + fallback + ".";
				return fallback;
			}
			string pointer = Path.Combine(savePath, RootFileName);
			string text;
			try
			{
				if (!File.Exists(pointer))
					return fallback;
				text = File.ReadAllText(pointer, Encoding.UTF8);
			}
			catch (Exception ex)
			{
				note = "Terrasmash data root: could not read " + pointer + " (" + ex.GetType().Name + "). Using " + fallback + ".";
				return fallback;
			}
			string line = FirstLine(text);
			if (line.Length == 0)
			{
				note = "Terrasmash data root: " + pointer + " is empty. Using " + fallback + ".";
				return fallback;
			}
			if (!IsAbsolutePath(line))
			{
				note = "Terrasmash data root: " + pointer + " is not an absolute path (" + line + "). Using " + fallback + ".";
				return fallback;
			}
			bool exists;
			try { exists = directoryExists == null || directoryExists(line); }
			catch (Exception ex)
			{
				note = "Terrasmash data root: could not check " + line + " (" + ex.GetType().Name + "). Using " + fallback + ".";
				return fallback;
			}
			if (!exists)
			{
				note = "Terrasmash data root: " + line + " does not exist. Using " + fallback + ".";
				return fallback;
			}
			return line;
		}

		public static string Resolve(string configured, string automatic)
		{
			if (!string.IsNullOrWhiteSpace(configured))
				return configured; // g79-explicit
			return automatic ?? "";
		}

		/// <summary>Returns <paramref name="note"/> the first time it is non-null, then null.</summary>
		public static string NoteOnce(string note, ref bool logged)
		{
			if (note == null || logged)
				return null;
			logged = true;
			return note;
		}

		public static string Under(string root, params string[] parts)
		{
			string path = root ?? "";
			if (parts == null)
				return path;
			foreach (string part in parts)
			{
				if (!string.IsNullOrEmpty(part))
					path = Path.Combine(path, part);
			}
			return path;
		}

		static string FirstLine(string text)
		{
			if (string.IsNullOrEmpty(text))
				return "";
			if (text[0] == '\uFEFF')
				text = text.Substring(1);
			int n = text.IndexOfAny(new[] { '\r', '\n' });
			string line = n < 0 ? text : text.Substring(0, n);
			return line.Trim();
		}

		static bool IsAbsolutePath(string path)
		{
			if (string.IsNullOrWhiteSpace(path))
				return false;
			foreach (char c in Path.GetInvalidPathChars())
			{
				if (path.IndexOf(c) >= 0)
					return false;
			}
			try
			{
				if (!Path.IsPathRooted(path))
					return false;
				string root = Path.GetPathRoot(path);
				if (string.IsNullOrEmpty(root) || root == "\\" || root == "/")
					return false;
				// "C:relative" is rooted but not absolute.
				if (root.Length == 2 && root[1] == ':')
					return false;
				return true;
			}
			catch (ArgumentException)
			{
				return false;
			}
		}
	}
}
