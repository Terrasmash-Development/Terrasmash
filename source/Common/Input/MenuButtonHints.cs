// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Generic;
using MeleeTerraria.Common.UI.Prompts;

namespace MeleeTerraria.Common.Input
{
	/// <summary>
	/// On-screen button hints for the menus, named as the PHYSICAL Xbox letters of the active <see cref="ButtonMap"/>.
	/// Melee A selects and Melee B goes back; this class says which Xbox button writes that bit. Keyboard fragments
	/// (ENTER, ESC, Q / E) stay as written. One helper, so a layout change cannot update one screen and leave another lying.
	/// menu-ab: every line also comes for one device (<see cref="PromptDevice"/>): Pad names only the controller's buttons, as the MENU map has them (accept
	/// is the button printed A, back the one printed B), Keyboard only the keyboard's and the mouse's. <see cref="PromptStyle.Device"/> says which one the
	/// screens ask for; Both (the default, the tests') is the old combined wording.
	/// </summary>
	public static class MenuButtonHints
	{
		public const string NintendoNote = "Using Nintendo layout";
		public const string XboxNote = "Using Xbox layout";
		public const string GameCubeNote = "Using GameCube layout";
		public const string CustomNote = "Using custom layout";

		/// <summary>
		/// Nintendo and GameCube are the two presets. Face buttons that match an Xbox pad (A, B, X, Y on those letters)
		/// are "Xbox"; anything else is custom. GameCube is not called Xbox: on that preset back is X, not B.
		/// </summary>
		public static string Note(in ButtonMap map)
		{
			if (map.MenuFace != 0) return "";   // menu-ab: the menus follow the controller's printed letters, whatever the layout option says: nothing to note
			if (map.SameAs(ButtonMap.Nintendo)) return NintendoNote;
			if (map.SameAs(ButtonMap.GameCube)) return GameCubeNote;
			if (map.XboxA == GameCubeButton.A && map.XboxB == GameCubeButton.B
			    && map.XboxX == GameCubeButton.X && map.XboxY == GameCubeButton.Y)
				return XboxNote;
			return CustomNote;
		}

		/// <summary>The first Xbox face letter that writes <paramref name="gc"/>, or the GameCube name when none does. None is empty.</summary>
		public static string Face(in ButtonMap map, GameCubeButton gc)
		{
			if (gc == GameCubeButton.None)
				return "";
			if (map.XboxA == gc) return "A";
			if (map.XboxB == gc) return "B";
			if (map.XboxX == gc) return "X";
			if (map.XboxY == gc) return "Y";
			return gc.ToString();
		}

		/// <summary>Physical letter of Melee A (select / attack).</summary>
		public static string Select(in ButtonMap map) => Face(map, GameCubeButton.A);

		/// <summary>Physical letter of Melee B (back / special).</summary>
		public static string Back(in ButtonMap map) => Face(map, GameCubeButton.B);

		/// <summary>Physical letter of Melee X (color next, stage toggle).</summary>
		public static string JumpX(in ButtonMap map) => Face(map, GameCubeButton.X);

		/// <summary>Physical letter of Melee Y (color previous).</summary>
		public static string JumpY(in ButtonMap map) => Face(map, GameCubeButton.Y);

		/// <summary>The first physical button that writes <paramref name="gc"/>, or None. Faces win over shoulders, in A, B, X, Y order.</summary>
		public static GamepadButtons ButtonOf(in ButtonMap map, GameCubeButton gc)
		{
			if (gc == GameCubeButton.None)
				return GamepadButtons.None;
			if (map.XboxA == gc) return GamepadButtons.A;
			if (map.XboxB == gc) return GamepadButtons.B;
			if (map.XboxX == gc) return GamepadButtons.X;
			if (map.XboxY == gc) return GamepadButtons.Y;
			if (map.LeftBumper == gc) return GamepadButtons.LeftShoulder;
			if (map.RightBumper == gc) return GamepadButtons.RightShoulder;
			if (map.Back == gc) return GamepadButtons.Back;
			if (map.Start == gc) return GamepadButtons.Start;
			return GamepadButtons.None;
		}

		/// <summary>
		/// Physical button of the stage cycle. Time of day owns physical X in every layout, so when that same X is
		/// Melee's X (the Xbox preset) the cycle takes the first face this screen does not already read. Nintendo
		/// stays on Y and GameCube stays on B. With time of day off, the cycle is Melee X's own button.
		/// </summary>
		public static GamepadButtons StageCycleButton(in ButtonMap map, bool time)
		{
			GamepadButtons natural = ButtonOf(map, GameCubeButton.X);
			if (!time || natural != GamepadButtons.X)
				return natural;
			if (FreeCycle(map, GamepadButtons.Y)) return GamepadButtons.Y;
			if (FreeCycle(map, GamepadButtons.B)) return GamepadButtons.B;
			if (FreeCycle(map, GamepadButtons.A)) return GamepadButtons.A;
			if (FreeCycle(map, GamepadButtons.RightShoulder)) return GamepadButtons.RightShoulder;
			if (FreeCycle(map, GamepadButtons.LeftShoulder)) return GamepadButtons.LeftShoulder;
			if (FreeCycle(map, GamepadButtons.Back)) return GamepadButtons.Back;
			return GamepadButtons.None;
		}

		/// <summary>Physical letter of <see cref="StageCycleButton"/>. The keyboard cycle stays F, outside this letter.</summary>
		public static string StageCycle(in ButtonMap map, bool time)
		{
			string letter = Letter(StageCycleButton(map, time));
			return letter.Length > 0 ? letter : JumpX(map);
		}

		static string Letter(GamepadButtons b) => b switch
		{
			GamepadButtons.A => "A",
			GamepadButtons.B => "B",
			GamepadButtons.X => "X",
			GamepadButtons.Y => "Y",
			GamepadButtons.LeftShoulder => "LB",
			GamepadButtons.RightShoulder => "RB",
			GamepadButtons.Back => "VIEW",
			GamepadButtons.Start => "START",
			_ => "",
		};

		/// <summary>Y, Z, Start and an unmapped button are free. Confirm, Back, Melee X and the trigger clicks are not.</summary>
		static bool FreeCycle(in ButtonMap map, GamepadButtons b)
		{
			GameCubeButton w = b switch
			{
				GamepadButtons.A => map.XboxA,
				GamepadButtons.B => map.XboxB,
				GamepadButtons.X => map.XboxX,
				GamepadButtons.Y => map.XboxY,
				GamepadButtons.LeftShoulder => map.LeftBumper,
				GamepadButtons.RightShoulder => map.RightBumper,
				GamepadButtons.Back => map.Back,
				GamepadButtons.Start => map.Start,
				_ => GameCubeButton.A,
			};
			return w is GameCubeButton.None or GameCubeButton.Y or GameCubeButton.Z or GameCubeButton.Start;
		}

		/// <summary>Physical controls that write Z (grab / hold to join). Nintendo: both bumpers. GameCube: RB. Else Z.</summary>
		public static string Grab(in ButtonMap map)
		{
			var names = new List<string>();
			void Add(string name, GameCubeButton written)
			{
				if (written == GameCubeButton.Z && !names.Contains(name))
					names.Add(name);
			}
			Add("LB", map.LeftBumper);
			Add("RB", map.RightBumper);
			Add("LT", map.LeftTriggerFull);
			Add("RT", map.RightTriggerFull);
			return names.Count == 0 ? "Z" : string.Join(" / ", names);
		}

		/// <summary>A face letter when a face button writes Start, otherwise the word START (both presets).</summary>
		public static string Start(in ButtonMap map)
		{
			string letter = Face(map, GameCubeButton.Start);
			return letter is "A" or "B" or "X" or "Y" ? letter : "START";
		}

		/// <summary>The line and, when the map has one, its layout note three spaces after (a menu map has none).</summary>
		static string WithNote(string line, in ButtonMap map)
		{
			string note = Note(map);
			return note.Length == 0 ? line : line + "   " + note;
		}

		/// <summary>What the line says for the accept button: the printed-A letter of the map, or ENTER for the keyboard.</summary>
		public static string AcceptWord(in ButtonMap map) => AcceptWord(map, PromptStyle.Device);

		public static string AcceptWord(in ButtonMap map, PromptDevice device) => device == PromptDevice.Keyboard ? "ENTER" : Select(map);

		/// <summary>What the line says for the back button: the printed-B letter of the map, or ESC for the keyboard.</summary>
		public static string BackWord(in ButtonMap map) => BackWord(map, PromptStyle.Device);

		public static string BackWord(in ButtonMap map, PromptDevice device) => device == PromptDevice.Keyboard ? "ESC" : Back(map);

		public static string PressStart(in ButtonMap map) => PressStart(map, PromptStyle.Device);

		public static string PressStart(in ButtonMap map, PromptDevice device) => device == PromptDevice.Keyboard ? "PRESS ENTER" : "PRESS " + Start(map);

		public static string ModeMenu(in ButtonMap map) => ModeMenu(map, PromptStyle.Device);

		public static string ModeMenu(in ButtonMap map, PromptDevice device) => device switch
		{
			PromptDevice.Keyboard => "UP / DOWN: CHOOSE   LEFT / RIGHT: CHANGE   ENTER: OK   ESC: BACK",
			PromptDevice.Pad => WithNote($"UP / DOWN: CHOOSE   LEFT / RIGHT: CHANGE   {Select(map)}: OK   {Back(map)}: BACK", map),
			_ => WithNote($"UP / DOWN: CHOOSE   LEFT / RIGHT: CHANGE   {Select(map)} / ENTER: OK   {Back(map)} / ESC: BACK", map),
		};

		public static string CharacterSelect(in ButtonMap map) => CharacterSelect(map, PromptStyle.Device);

		public static string CharacterSelect(in ButtonMap map, PromptDevice device) => device switch
		{
			PromptDevice.Keyboard => "X: PICK   Q / E: COLOR   Z: BACK   ENTER: FIGHT",
			PromptDevice.Pad => WithNote($"{Select(map)}: PICK   {JumpX(map)} / {JumpY(map)}: COLOR   {Back(map)}: BACK   {Start(map)}: FIGHT", map),
			_ => WithNote($"{Select(map)}: PICK   {JumpX(map)} / {JumpY(map)} (Q / E): COLOR   {Back(map)}: BACK   {Start(map)}: FIGHT", map),
		};

		public static string Stage(in ButtonMap map, bool several)
			=> StageLine(map, several, JumpX(map), PromptStyle.Device);

		/// <summary>The stage line, naming <see cref="StageCycle"/> so time of day and the cycle do not share a face.</summary>
		public static string Stage(in ButtonMap map, bool several, bool time)
			=> StageLine(map, several, StageCycle(map, time), PromptStyle.Device);

		public static string Stage(in ButtonMap map, bool several, bool time, PromptDevice device)
			=> StageLine(map, several, StageCycle(map, time), device);

		/// <summary>The words of the stage line's zoom clause for a device (StageSelectSession puts the time of day and the extra zoom fragments around it).</summary>
		public static string ZoomClause(PromptDevice device) => device == PromptDevice.Keyboard ? "WHEEL: ZOOM" : "LT / RT: ZOOM";

		static string StageLine(in ButtonMap map, bool several, string cycle, PromptDevice device)
		{
			string what = several ? "STAGE / TERRAIN" : "FINAL DESTINATION ON / OFF";
			return device switch
			{
				PromptDevice.Keyboard => $"ENTER: OK   F: {what}   {ZoomClause(device)}   Z: BACK",
				PromptDevice.Pad => WithNote($"{Select(map)}: OK   {cycle}: {what}   {ZoomClause(device)}   {Back(map)}: BACK", map),
				_ => WithNote($"{Select(map)}: OK   {cycle}: {what}   {ZoomClause(device)}   {Back(map)}: BACK", map),
			};
		}

		/// <summary>Five spaces between PAGE and the Start word, as the old results line had.</summary>
		public static string Results(in ButtonMap map) => Results(map, PromptStyle.Device);

		public static string Results(in ButtonMap map, PromptDevice device) => device switch
		{
			PromptDevice.Keyboard => "X / Z: PAGE     ENTER: READY",
			PromptDevice.Pad => WithNote($"{Select(map)} / {Back(map)}: PAGE     {Start(map)}: READY", map),
			_ => WithNote($"{Select(map)} / {Back(map)}: PAGE     {Start(map)}: READY", map),
		};

		/// <summary>
		/// The controller's Select, the anchor button: Nintendo minus, otherwise the pad's Back/View key.
		/// Not a face letter. A GameCube pad has no minus; an Xbox pad on that preset still has Back.
		/// </summary>
		public static string AnchorSelect(in ButtonMap map)
		{
			if (map.SameAs(ButtonMap.Nintendo)) return "-"; // g57-hint
			return "BACK";
		}

		public static string Anchor(in ButtonMap map) => Anchor(map, PromptStyle.Device);

		public static string Anchor(in ButtonMap map, PromptDevice device) => device switch
		{
			PromptDevice.Keyboard => "ENTER: OK   ESC: NO",
			PromptDevice.Pad => WithNote($"{Select(map)}: OK   {Back(map)}: NO", map),
			_ => WithNote($"{Select(map)} / ENTER: OK   {Back(map)} / ESC: NO   G / {AnchorSelect(map)}", map),
		};

		/// <summary>The Terrasmash pause menu's controls line; <paramref name="main"/> is the first page (no LEFT / RIGHT: its rows are not values).</summary>
		public static string PauseMenu(in ButtonMap map, bool main) => PauseMenu(map, main, PromptStyle.Device);

		public static string PauseMenu(in ButtonMap map, bool main, PromptDevice device)
		{
			string change = main ? "" : "LEFT / RIGHT: CHANGE   ";
			return device switch
			{
				PromptDevice.Keyboard => $"UP / DOWN: CHOOSE   {change}ENTER: OK   Z: BACK   G / ESC: CLOSE",
				PromptDevice.Pad => $"UP / DOWN: CHOOSE   {change}{Select(map)}: OK   {Back(map)}: BACK   {AnchorSelect(map)}: CLOSE",
				_ => $"UP / DOWN: CHOOSE   {change}{Select(map)} / ENTER: OK   {Back(map)}: BACK   {AnchorSelect(map)} / G / ESC: CLOSE",
			};
		}
	}
}
