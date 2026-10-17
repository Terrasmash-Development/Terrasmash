// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO;
using Terraria;
using Terraria.ModLoader;

namespace MeleeTerraria.Common.Configs
{
	/// <summary>
	/// Resolves asset paths at the moment they are used. Config fields stay the stored string
	/// (empty means automatic) so a later change of Terrasmash.root.txt is not baked into the JSON.
	/// </summary>
	public static class TerrasmashLocations
	{
		static bool _logged;

		public static string DataRoot()
		{
			string root = TerrasmashPaths.DataRoot(Main.SavePath, out string note);
			string line = TerrasmashPaths.NoteOnce(note, ref _logged);
			if (line != null)
				ModContent.GetInstance<global::MeleeTerraria.MeleeTerraria>()?.Logger?.Warn(line);
			return root;
		}

		public static string EngineDll(string configured) =>
			TerrasmashPaths.Resolve(configured, TerrasmashPaths.Under(DataRoot(), "native", "melee_core.dll"));

		public static string Files(string configured) =>
			TerrasmashPaths.Resolve(configured, TerrasmashPaths.Under(DataRoot(), "files"));

		public static string Models(string configured) =>
			TerrasmashPaths.Resolve(configured, TerrasmashPaths.Under(DataRoot(), "models"));

		public static string Css(string configured) =>
			TerrasmashPaths.Resolve(configured, TerrasmashPaths.Under(DataRoot(), "css"));

		public static string Hud(string configured) =>
			TerrasmashPaths.Resolve(configured, TerrasmashPaths.Under(DataRoot(), "hud"));

		public static string Results(string configured) =>
			TerrasmashPaths.Resolve(configured, TerrasmashPaths.Under(DataRoot(), "results"));

		public static string Audio(string configured) =>
			TerrasmashPaths.Resolve(configured, TerrasmashPaths.Under(DataRoot(), "audio_us"));

		public static string StageSelect(string configured) =>
			TerrasmashPaths.Resolve(configured, TerrasmashPaths.Under(DataRoot(), "sss"));
	}
}
