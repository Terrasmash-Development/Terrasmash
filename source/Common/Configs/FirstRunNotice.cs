// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;

namespace MeleeTerraria.Common.Configs
{
	/// <summary>
	/// One on-screen error when the engine DLL is missing, and one when disc files or converted
	/// assets are missing. Chat is the notice. Nothing is thrown, and neither line is repeated.
	/// </summary>
	public static class FirstRunNotice
	{
		public const string BuildBat = "run Build-MeleeCore.bat (see README)";
		public const string SetupBat = "run Setup-Terrasmash.bat";

		static bool _dll;
		static bool _setup;
		static bool _scanned;

		public static string DllSentence(string path) =>
			"Melee engine DLL is missing at " + path + ". " + BuildBat;

		public static string SetupSentence(string path) =>
			"Terrasmash files are missing at " + path + ". " + SetupBat;

		public static bool IsPublishNotice(string text) =>
			text != null && (text.Contains(BuildBat) || text.Contains(SetupBat));

		public static void ShowDll(string path)
		{
			if (_dll)
				return;
			_dll = true;
			Say(DllSentence(path));
		}

		/// <summary>True the first time the setup notice is shown.</summary>
		public static bool ShowSetup(string path)
		{
			if (_setup)
				return false;
			_setup = true;
			Say(SetupSentence(path ?? ""));
			return true;
		}

		/// <summary>Looks at the data-root folders once. The first one that is missing is the notice.</summary>
		public static void ShowSetupIfMissing()
		{
			if (_scanned || _setup)
				return;
			_scanned = true;
			AssetsConfig cfg = AssetsConfig.Get;
			string[] dirs =
			{
				TerrasmashLocations.Files(cfg?.MeleeFilesDir),
				TerrasmashLocations.Models(cfg?.ModelsDir),
				TerrasmashLocations.Css(cfg?.ConvertedFilesFolder),
				TerrasmashLocations.Hud(cfg?.ConvertedHudFolder),
				TerrasmashLocations.Results(cfg?.ConvertedResultsFolder),
				TerrasmashLocations.Audio(cfg?.AudioRoot),
				TerrasmashLocations.StageSelect(cfg?.StageSelectFolder),
			};
			foreach (string dir in dirs)
			{
				if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
				{
					ShowSetup(dir);
					return;
				}
			}
		}

		static void Say(string sentence)
		{
			try
			{
				ModContent.GetInstance<global::MeleeTerraria.MeleeTerraria>()?.Logger?.Error(sentence);
			}
			catch (Exception)
			{
			}
			if (!Main.dedServ)
				Main.NewText(sentence, new Color(255, 80, 80));
		}
	}
}
