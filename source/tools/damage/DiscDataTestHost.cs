// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;

// Test-only stand-ins for what Common/Configs/DiscData.cs asks of the game: where the converted files are, and the
// "files are missing" notice. Nothing here comes from a disc.
//   TERRASMASH_TEST_DATA  optional: a player's own converted data root (the folder that holds css/, hud/, sss/,
//                         results/). Suites that compare against a real conversion run only when it is set.
//   unset                 the loaders read a folder that does not exist, so the mod takes its own no-data fallbacks.
namespace MeleeTerraria.Common.Configs
{
	public static class TestData
	{
		public const string Variable = "TERRASMASH_TEST_DATA";

		/// <summary>The local converted data root, or null when the variable is unset or names no folder.</summary>
		public static string Root
		{
			get
			{
				string v = Environment.GetEnvironmentVariable(Variable);
				return !string.IsNullOrWhiteSpace(v) && Directory.Exists(v) ? v : null;
			}
		}

		public static bool Real => Root != null;

		public static string Folder(string bucket) =>
			Path.Combine(Root ?? Path.Combine(AppContext.BaseDirectory, "no-converted-data"), bucket);
	}

	public sealed class AssetsConfig
	{
		public static AssetsConfig Get => null;
		public string ConvertedFilesFolder, ConvertedHudFolder, ConvertedResultsFolder, StageSelectFolder, MeleeFilesDir;
	}

	public static class TerrasmashLocations
	{
		public static string Css(string configured) => TestData.Folder("css");
		public static string Hud(string configured) => TestData.Folder("hud");
		public static string Results(string configured) => TestData.Folder("results");
		public static string StageSelect(string configured) => TestData.Folder("sss");
		public static string Files(string configured) => TestData.Folder("files");
	}

	public static class FirstRunNotice
	{
		public static bool ShowSetup(string path) => true;
	}
}
