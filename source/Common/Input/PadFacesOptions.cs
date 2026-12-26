// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.Input
{
	/// <summary>
	/// The options of General - Controls that decide how a Nintendo or GameCube controller's buttons are read (ControlsConfig publishes
	/// them; PadFaces reads them). Dependency-free, so the config suite compiles it as-is.
	/// </summary>
	public static class PadFacesOptions
	{
		/// <summary>Nintendo and GameCube controllers keep their own letters (default on). Off: one layout for every controller, as before.</summary>
		public static bool OwnLetters { get; private set; } = true;

		/// <summary>Steam Input's "Use Nintendo Button Layout" is on (Steam's default): a Nintendo controller through Steam arrives by its letters.</summary>
		public static bool SteamNintendoLayout { get; private set; } = true;

		/// <summary>FNA_GAMEPAD_IGNORE_PHYSICAL_LAYOUT=1: FNA (SDL) then delivers Nintendo and GameCube controllers by their letters. Tests set it.</summary>
		public static bool FnaLabels
		{
			get => _fnaLabels;
			set
			{
				if (value == _fnaLabels)
					return;
				_fnaLabels = value;
				Version++;
			}
		}

		private static bool _fnaLabels = Environment.GetEnvironmentVariable("FNA_GAMEPAD_IGNORE_PHYSICAL_LAYOUT") == "1";

		/// <summary>Bumped by every change, so each controller's profile is worked out again.</summary>
		public static int Version { get; private set; }

		public static void Publish(bool ownLetters, bool steamNintendoLayout)
		{
			if (ownLetters == OwnLetters && steamNintendoLayout == SteamNintendoLayout)
				return;
			OwnLetters = ownLetters;
			SteamNintendoLayout = steamNintendoLayout;
			Version++;
		}
	}
}
