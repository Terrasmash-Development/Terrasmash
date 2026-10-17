// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.Debug
{
	/// <summary>
	/// The lab save folders (docs/HARNESS.md, "Varios laboratorios"). Every lab switch of the mod needs
	/// MELEE_LAB=1 AND one of these as the save folder, so a player's game never turns them on.
	/// MELEE_LAB_ROOT is the lab folder (unset for players): lab 1 is that folder plus \tmlsave, and lab N
	/// is that folder plus \labs\N\tmlsave (N = 2..999, no leading zeros). Nothing else matches.
	/// An empty root matches nothing: string.StartsWith("") would otherwise be true for every path.
	/// Terraria-free.
	/// </summary>
	public static class LabPaths
	{
		private const string Leaf = @"\tmlsave";

		/// <summary>MELEE_LAB_ROOT with trailing separators removed, or empty when the variable is unset.</summary>
		public static string LabRoot
		{
			get
			{
				string v = Environment.GetEnvironmentVariable("MELEE_LAB_ROOT");
				return string.IsNullOrWhiteSpace(v) ? "" : v.TrimEnd('\\', '/');
			}
		}

		public static string Lab1SaveDir => LabRoot.Length == 0 ? "" : LabRoot + @"\tmlsave";
		public static string LabsRoot => LabRoot.Length == 0 ? "" : LabRoot + @"\labs\";

		/// <summary>True for lab 1's or lab N's save folder (a full path; a trailing separator is ignored).</summary>
		public static bool IsLabSaveDir(string fullPath)
		{
			if (LabRoot.Length == 0 || string.IsNullOrEmpty(fullPath))
				return false;
			string p = fullPath.TrimEnd('\\', '/');
			if (string.Equals(p, Lab1SaveDir, StringComparison.OrdinalIgnoreCase))
				return true;
			if (!p.StartsWith(LabsRoot, StringComparison.OrdinalIgnoreCase) || !p.EndsWith(Leaf, StringComparison.OrdinalIgnoreCase))
				return false;
			int len = p.Length - LabsRoot.Length - Leaf.Length;
			if (len < 1 || len > 3)
				return false;
			string id = p.Substring(LabsRoot.Length, len);
			if (id[0] < '1' || id[0] > '9')
				return false;
			foreach (char c in id)
				if (c < '0' || c > '9')
					return false;
			return id != "1";
		}
	}
}
