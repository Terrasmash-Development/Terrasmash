// SPDX-License-Identifier: GPL-3.0-or-later
namespace MeleeTerraria.Common.UI.Hud
{
	/// <summary>
	/// Terraria's boss life bar sits at the bottom centre of the screen, where Melee's percent panels are. While a bar is drawn,
	/// the panels are raised just above it (HudPainter.PanelLift); with no bar they stay where Melee puts them. The bar reports
	/// itself every frame it draws (BossBarHud), in the interface layer before the HUD's.
	/// </summary>
	public static class BossBarClearance
	{
		/// <summary>BigProgressBarHelper.DrawFancyBar: a 456 x 22 bar centred on BossBarDrawParams.BarCenter, inside a frame picture
		/// that starts 24 px above the bar's top edge: 35 px above its centre, in UI units.</summary>
		public const float FrameAboveCenter = 35f;
		/// <summary>UI units left clear between a panel and that frame.</summary>
		public const float Gap = 4f;

		/// <summary>Terraria's invasion progress bar, bottom right (Main.DrawInvasionProgress: its title box is centred 120 left of
		/// and 80 above the corner, its progress box 40 above): the UI units it takes from the corner.</summary>
		public const float InvasionWidth = 240f, InvasionHeight = 102f;

		private static float _clearTopPx = float.PositiveInfinity;   // no bar
		private static float _invasionLeftPx = float.PositiveInfinity, _invasionTopPx = float.PositiveInfinity;

		/// <summary>The invasion bar was drawn on a screen of this size (UI units).</summary>
		public static void NoteInvasion(float screenWidth, float screenHeight, float uiScale)
		{
			_invasionLeftPx = (screenWidth - InvasionWidth) * uiScale;
			_invasionTopPx = (screenHeight - InvasionHeight - Gap) * uiScale;
		}

		/// <summary>The invasion bar's left edge and top row in screen pixels (infinity: none), then forgotten.</summary>
		public static (float Left, float Top) TakeInvasion()
		{
			var corner = (_invasionLeftPx, _invasionTopPx);
			_invasionLeftPx = _invasionTopPx = float.PositiveInfinity;
			return corner;
		}

		/// <summary>A boss bar was drawn centred at <paramref name="barCenterY"/> (UI units) with the UI scale <paramref name="uiScale"/>.</summary>
		public static void Note(float barCenterY, float uiScale)
		{
			float top = (barCenterY - FrameAboveCenter - Gap) * uiScale;
			if (top < _clearTopPx)
				_clearTopPx = top;
		}

		public static void Reset()
		{
			ForgetBar();
			TakeInvasion();
		}

		private static void ForgetBar() => _clearTopPx = float.PositiveInfinity;

		/// <summary>The screen pixel row the panels must end above (infinity: no bar), for the frame being drawn; then forgotten.</summary>
		public static float Take()
		{
			float top = _clearTopPx;
			ForgetBar();
			return top;
		}
	}
}
