// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.Input
{
	/// <summary>
	/// "Enable keyboard controls for Melee fighter" (<see cref="Configs.ControlsConfig.KeyboardMeleeFighter"/>), off unless
	/// the page says otherwise. Off: the fighter mixes a neutral keyboard pad and only a controller moves it. On: the pad
	/// passed in is mixed as it is today. Character select, menus, chat, inventory and the non-fighter keys are not this.
	/// </summary>
	public static class KeyboardFighter
	{
		/// <summary>The on-screen line when port 1 has no controller and the option is off. Not a chat line.</summary>
		public const string HintText = "Connect a controller or enable keyboard controls in Options > General > Controls";

		/// <summary>
		/// The option last published by the page. Null until then: the fighter reads no keyboard (the shipped default is
		/// off) and the hand line keeps its old wording, so a setup built without the page does not change its text.
		/// </summary>
		public static bool? DrivesFighter { get; private set; }

		/// <summary>The fighter mixes the keyboard pad. False when the page has not been published.</summary>
		public static bool Enabled => DrivesFighter ?? false;

		/// <summary>The hand line names the keyboard on port 0. True until the page is published, then the option.</summary>
		public static bool NamesKeyboard => DrivesFighter ?? true;

		/// <summary>Bumped by <see cref="NoteMatch"/> at each match start. The hint admits itself once per id.</summary>
		public static int MatchId { get; private set; }

		public static void Publish(bool enabled) => DrivesFighter = enabled;

		/// <summary>Drops a published option (the hand line goes back to its old wording).</summary>
		public static void ClearPublished() => DrivesFighter = null;

		public static void NoteMatch() => MatchId++;

		public static void ResetMatches() => MatchId = 0;

		/// <summary>The keyboard pad the fighter mixes. Neutral when <paramref name="enabled"/> is false.</summary>
		public static MeleePad ForFighter(in MeleePad keys, bool enabled) => enabled ? keys : new MeleePad(); // g76-gate

		/// <summary>
		/// Port 0's device in the hand line. The keyboard is named only while <paramref name="namesKeyboard"/> is set.
		/// </summary>
		public static string Port0Device(int padIndex, bool namesKeyboard)
		{
			if (padIndex < 0)
				return namesKeyboard ? "keyboard" : "none";
			return namesKeyboard ? "pad " + padIndex + " + keyboard" : "pad " + padIndex;
		}

		/// <summary>Port 1 has no controller, the keyboard does not drive the fighter, and a fight is on.</summary>
		public static bool ShowHint(bool keyboardDrivesFighter, bool port1HasController, bool fightOn)
			=> fightOn && !keyboardDrivesFighter && !port1HasController;

		/// <summary>
		/// One overlay per match id. The first time the hint is due it is admitted; later frames of that match keep
		/// showing it while it is still due and do not admit it again. A new match id may admit it again.
		/// </summary>
		public struct Latch
		{
			public int Match;
			public int Admissions;
			bool _admitted;

			public bool Step(int matchId, bool due)
			{
				if (matchId != Match)
				{
					Match = matchId;
					_admitted = false;
				}
				if (!due)
					return false;
				if (!_admitted)
				{
					_admitted = true;
					Admissions++;
				}
				return true;
			}
		}
	}
}
