// SPDX-License-Identifier: GPL-3.0-or-later
using Microsoft.Xna.Framework;

namespace MeleeTerraria.Common.Rendering
{
	/// <summary>Copy item kinds identify the hat archive and its hat_dynamics slot. These are not x48_items indices.</summary>
	public static class KirbyCopyArticles
	{
		// Copies keep their own geometry, but may share hash-named textures with the copied fighter.
		public static string TexturePath(string modelPath, string relativePath)
		{
			string dir = System.IO.Path.GetDirectoryName(modelPath);
			string path = System.IO.Path.Combine(dir, relativePath);
			if (System.IO.File.Exists(path)) return path;
			string name = System.IO.Path.GetFileNameWithoutExtension(modelPath);
			for (int kind = 130; kind <= 157; kind++)
				if (name == ModelName(kind))
				{
					string parent = System.IO.Path.GetDirectoryName(dir);
					if (parent == null) return path;
					string shared = System.IO.Path.Combine(parent, name.Substring(6, 2), relativePath);
					return System.IO.File.Exists(shared) ? shared : path;
				}
			return path;
		}

		public static string ModelName(int kind) => kind switch
		{
			130 => "PlKbCpMr_art0", 131 => "PlKbCpDr_art0", 132 => "PlKbCpLg_art0",
			133 => "PlKbCpPp_art0", 134 => "PlKbCpPe_art0",
			136 => "PlKbCpFx_art0", 137 => "PlKbCpFc_art3",
			138 => "PlKbCpFx_art1", 139 => "PlKbCpFc_art4",
			140 => "PlKbCpLk_art0", 141 => "PlKbCpCl_art0",
			142 => "PlKbCpLk_art1", 143 => "PlKbCpCl_art1",
			144 => "PlKbCpMt_art3", 145 => "PlKbCpNs_art0", 146 => "PlKbCpNs_art1",
			148 => "PlKbCpPk_art1", 150 => "PlKbCpPc_art1", 151 => "PlKbCpSs_art0",
			152 => "PlKbCpSk_art0", 153 => "PlKbCpSk_art1",
			155 => "PlKbCpGw_art5", 156 => "PlKbCpGw_art6", 157 => "PlKbCpYs_art5",
			_ => null
		};
		// These items have a NULL model joint on disc; the existing effects pass draws their effects.
		public static bool EffectOnly(int kind) => kind == 135 || kind == 147 || kind == 149 || kind == 154;

		/// <summary>Kirby's copy of Mr. Game &amp; Watch draws the Chef's pan (155) and sausages (156) black, like G&amp;W's own. Melee:
		/// it_8027CE64 asks ftLib_GetGameWatchColor, which for Kirby is ftKb_Init_800EEB00: the word at data +4 of PlKbCpGw.dat,
		/// 0x000000FF big-endian = GXColor {0, 0, 0, 255}, and it_80278574 stores it as the diffuse of every DObj of the article
		/// (the same word colours Kirby's body, ftKb_SpecialN_800F1420). melee_core.dll's port of 800EEB00 writes that word as a
		/// host-order pointer-sized integer (DP of a 32-bit value), so the draw state it publishes carries the bytes reversed,
		/// {255, 0, 0, 0} = red. The colour is one constant of that file (not per costume): the renderer uses it instead.</summary>
		public static bool MeleeDiffuse(int kind, out Vector3 rgb)
		{
			rgb = Vector3.Zero;
			return kind == 155 || kind == 156;
		}
	}
}
