// SPDX-License-Identifier: GPL-3.0-or-later
using System.ComponentModel;
using Terraria.ModLoader.Config;

namespace MeleeTerraria.Common.Camera
{
	/// <summary>
	/// The camera options (docs/RENDER_BUGS.md, "Implementacion"). Client-side: the camera is the local player's view.
	/// Labels and tooltips: Localization/en-US_Mods.MeleeTerraria.Configs.CameraConfig.hjson (English, shown to the player).
	/// </summary>
	public class CameraConfig : ModConfig
	{
		public override ConfigScope Mode => ConfigScope.ClientSide;

		/// <summary>The zoom while exploring without an arena anchor. With the anchor the camera is always Melee's.</summary>
		public enum ExplorationCameraKind
		{
			/// <summary>Melee's camera with Melee's zoom (the default, the user's decision D-user-camera-default).</summary>
			Melee = 0,
			/// <summary>Melee's camera position and smoothing, Terraria's own zoom (zoomed out).</summary>
			Terraria = 1,
		}

		/// <summary>On (default): the screen follows Melee's camera from the engine. Off: it follows the engine's feet, Terraria's zoom.</summary>
		[DefaultValue(true)]
		public bool UseMeleeCamera = true;

		/// <summary>Optional native Terraria boss subjects in the Melee combat camera; exploration is excluded.</summary>
		[DefaultValue(false)]
		public bool UseNativeBossCamera = false;

		[DefaultValue(ExplorationCameraKind.Melee)]
		public ExplorationCameraKind ExplorationCamera;

		/// <summary>On (default): the world moves by fractions of a pixel with the camera, so the fighter never jitters against it.</summary>
		[DefaultValue(true)]
		public bool SmoothScrolling = true;

		/// <summary>
		/// agent:g6-camera-viewport (R02 / R22, decision D01): the aspect of the game area. 16:9 (default) or the new 4:3.
		/// agent:ans-camera (row 22): a 4:3 backbuffer plays 4:3 whatever this says (ViewportMath.EffectiveAspect); the option decides
		/// every other screen. Round 2 (answer 118): Boss Rush always plays 16:9, whatever this says and on any screen. The key and its
		/// values are unchanged.
		/// </summary>
		[DefaultValue(ViewportAspect.Widescreen16x9)]
		public ViewportAspect Aspect = ViewportAspect.Widescreen16x9;

		/// <summary>
		/// agent:g6-camera-viewport (U10): with the arena anchor (key G, the original modes) an active Terraria boss is one of the
		/// camera's subjects, whatever "Native boss camera" says. Exploring without the anchor nothing changes.
		/// </summary>
		[DefaultValue(true)]
		public bool FollowBossWithAnchor = true;

		/// <summary>
		/// agent:g6-camera-viewport (N13): in Terrasmash with two or more human players, a player who keeps leaving the picture once
		/// the camera is at its limit is shown in the magnifier and KO'd as if by a blast zone (CameraLimitArbiter).
		/// </summary>
		[DefaultValue(true)]
		public bool CameraLimitKO = true;
	}
}
