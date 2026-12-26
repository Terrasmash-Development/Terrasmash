// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.UI.Prompts
{
	/// <summary>
	/// The on-screen size of a prompt drawn in an InterfaceScaleType.Game layer (the mechanism line over a lever).
	/// That layer's batch is Main.GameViewMatrix.ZoomMatrix: the camera zoom about the screen centre, with the sub-pixel
	/// shift applied in world pixels before that zoom. A scale passed to DrawBorder is multiplied by the zoom, so the fixed
	/// 0.85 the line asks for grows with Melee's camera. Dividing by the zoom cancels that factor. Multiplying by
	/// Main.UIScale matches Terraria's mouse text, which is drawn in a UI layer (its matrix applies the UI scale and
	/// not the camera zoom) at about one 1080p HUD line.
	/// The anchor stays in the Game layer. The same matrix that places the world places the line, including while the
	/// zoom eases during a match and including the sub-pixel shift, and ViewportClipSystem already scissors Game layers
	/// to the game area. Moving the draw to a UI layer would convert the world point by hand. PlayerInput.SetZoom_UI
	/// has already rewritten Main.screenWidth to the backbuffer divided by the UI scale, so a conversion that uses that
	/// width as the zoom centre drifts by (zoom - 1) * screenWidth * (1 - 1/UIScale) / 2 pixels as the camera zooms.
	/// THIS FILE IS TERRARIA-FREE (the worldprompt suite compiles it).
	/// </summary>
	public static class WorldPromptScale
	{
		/// <summary>
		/// The DrawBorder scale the mechanism line asks for: the size it has always used, a little under Terraria's
		/// mouse text (scale 1 in a UI layer). A line with pictures still grows by PromptText.Boost inside the drawer.
		/// The icon is not rounded here: PromptText.IconHeight takes this same zoom, rounds to whole tiles in on-screen
		/// pixels, and divides back, so the batch does not leave it taller than a screen-space line of that size.
		/// </summary>
		public const float Nominal = 0.85f;

		/// <summary>
		/// The scale to pass to DrawBorder from a Game-scale layer so the on-screen size is
		/// <paramref name="nominal"/> times <paramref name="uiScale"/> at every <paramref name="zoom"/>
		/// (the batch multiplies the returned scale by the zoom). A zoom or a UI scale that is not a positive finite
		/// number is treated as 1: a zero zoom would otherwise explode the line.
		/// </summary>
		public static float GameLayer(float nominal, float zoom, float uiScale)
		{
			float z = zoom > 1e-4f && float.IsFinite(zoom) ? zoom : 1f; // wps-zoom
			float u = uiScale > 1e-4f && float.IsFinite(uiScale) ? uiScale : 1f; // wps-ui
			return nominal * u / z; // wps-comp
		}
	}
}
