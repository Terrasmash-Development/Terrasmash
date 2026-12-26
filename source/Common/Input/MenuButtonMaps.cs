// SPDX-License-Identifier: GPL-3.0-or-later
using MeleeTerraria.Common.UI.Prompts;

namespace MeleeTerraria.Common.Input
{
	/// <summary>
	/// The map the MENUS read (menu-ab, the user's rule): in every menu the mod draws, accept is the button PRINTED A on the controller in hand and back the one
	/// PRINTED B, whatever "Controller layout" says (Xbox A is the bottom button, Switch A the right one, PlayStation's cross the bottom one and its circle the
	/// right one). The fight keeps the layout of the option exactly as it was: this map is only ever handed to the menus' readers and hints, never to the engine.
	/// The faces come from the controller's family; the bumpers, triggers, Start and the sticks' clicks stay the layout's.
	/// </summary>
	public static class MenuButtonMaps
	{
		/// <summary>The faces of one family, by physical Xbox position: what Melee bit each position writes in a menu.</summary>
		public static void Faces(PromptFamily family, out GameCubeButton xboxA, out GameCubeButton xboxB, out GameCubeButton xboxX, out GameCubeButton xboxY)
		{
			switch (family)
			{
				case PromptFamily.Switch:
					// the printed letters sit where the Xbox ones are swapped: bottom = printed B, right = printed A, left = printed Y, top = printed X
					xboxA = GameCubeButton.B;
					xboxB = GameCubeButton.A;
					xboxX = GameCubeButton.Y;
					xboxY = GameCubeButton.X;
					break;
				case PromptFamily.GameCube:
					// as the GameCube layout has them, by position on a GameCube pad: bottom = A (the big green one), left = B (the red one), right = X, top = Y
					xboxA = GameCubeButton.A;
					xboxB = GameCubeButton.X;
					xboxX = GameCubeButton.B;
					xboxY = GameCubeButton.Y;
					break;
				default:
					// Xbox, and PlayStation (cross = bottom = accept, circle = right = back, square = left = X, triangle = top = Y)
					xboxA = GameCubeButton.A;
					xboxB = GameCubeButton.B;
					xboxX = GameCubeButton.X;
					xboxY = GameCubeButton.Y;
					break;
			}
		}

		/// <summary>The gameplay map with its four faces replaced by the family's printed letters. A family of None reads as Xbox. The input map is not changed.</summary>
		public static ButtonMap ForMenus(in ButtonMap gameplay, PromptFamily family)
		{
			ButtonMap m = gameplay;
			PromptFamily f = family == PromptFamily.None ? PromptFamily.Xbox : family;
			Faces(f, out m.XboxA, out m.XboxB, out m.XboxX, out m.XboxY);
			m.MenuFace = (byte)f;
			return m;
		}

		/// <summary>The physical Xbox position of the button printed A on this family (what accepts in a menu).</summary>
		public static GamepadButtons AcceptButton(PromptFamily family) => family == PromptFamily.Switch ? GamepadButtons.B : GamepadButtons.A;

		/// <summary>The physical Xbox position of the button printed B on this family (what goes back in a menu): the GameCube pad's B is the left one.</summary>
		public static GamepadButtons BackButton(PromptFamily family)
			=> family == PromptFamily.Switch ? GamepadButtons.A : family == PromptFamily.GameCube ? GamepadButtons.X : GamepadButtons.B;
	}
}
