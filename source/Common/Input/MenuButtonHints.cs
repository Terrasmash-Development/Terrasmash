// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Generic;

namespace MeleeTerraria.Common.Input
{
	/// <summary>
	/// On-screen button hints for the menus, named as the PHYSICAL Xbox letters of the active <see cref="ButtonMap"/>.
	/// Melee A selects and Melee B goes back; this class says which Xbox button writes that bit. Keyboard fragments
	/// (ENTER, ESC, Q / E) stay as written. One helper, so a layout change cannot update one screen and leave another lying.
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

		public static string PressStart(in ButtonMap map) => "PRESS " + Start(map);

		public static string ModeMenu(in ButtonMap map)
			=> $"UP / DOWN: CHOOSE   LEFT / RIGHT: CHANGE   {Select(map)} / ENTER: OK   {Back(map)} / ESC: BACK   {Note(map)}";

		public static string CharacterSelect(in ButtonMap map)
			=> $"{Select(map)}: PICK   {JumpX(map)} / {JumpY(map)} (Q / E): COLOR   {Back(map)}: BACK   {Start(map)}: FIGHT   {Note(map)}";

		public static string Stage(in ButtonMap map, bool several)
			=> StageLine(map, several, JumpX(map));

		/// <summary>The stage line, naming <see cref="StageCycle"/> so time of day and the cycle do not share a face.</summary>
		public static string Stage(in ButtonMap map, bool several, bool time)
			=> StageLine(map, several, StageCycle(map, time));

		static string StageLine(in ButtonMap map, bool several, string cycle)
			=> $"{Select(map)}: OK   {cycle}: {(several ? "STAGE / TERRAIN" : "FINAL DESTINATION ON / OFF")}   LT / RT: ZOOM   {Back(map)}: BACK   {Note(map)}";

		/// <summary>Five spaces between PAGE and the Start word, as the old results line had.</summary>
		public static string Results(in ButtonMap map)
			=> $"{Select(map)} / {Back(map)}: PAGE     {Start(map)}: READY   {Note(map)}";

		/// <summary>
		/// The controller's Select, the anchor button: Nintendo minus, otherwise the pad's Back/View key.
		/// Not a face letter. A GameCube pad has no minus; an Xbox pad on that preset still has Back.
		/// </summary>
		public static string AnchorSelect(in ButtonMap map)
		{
			if (map.SameAs(ButtonMap.Nintendo)) return "-"; // g57-hint
			return "BACK";
		}

		public static string Anchor(in ButtonMap map)
			=> $"{Select(map)} / ENTER: OK   {Back(map)} / ESC: NO   G / {AnchorSelect(map)}   {Note(map)}";
	}
}
