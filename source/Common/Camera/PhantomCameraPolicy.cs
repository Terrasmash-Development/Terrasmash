// SPDX-License-Identifier: GPL-3.0-or-later
namespace MeleeTerraria.Common.Camera
{
	/// <summary>
	/// agent:ans-camera (URGENT fix; review R1 finding 1, FIX_ANS_CAMERA_R3.md point 1). The user's hard rule: "los luchadores fantasma no
	/// deberían de mover la cámara bajo ninguna circunstancia". Only MTB v2.48 or later keeps the phantom victim of the enemy grabs,
	/// swallows and buries out of EVERY camera path of the engine: the follow mean (mtb_cam.c mtbcam_point skips it), the stage
	/// camera's subjects (its box inactive and force_inactive, mtb_grab.c park_now) and the on / off-screen bits (mtb_core.c). An older
	/// engine can frame it in any of them: the follow camera of several fighters, AND the arena / anchor camera (whose solver frames
	/// every active subject box when a state or scale change activates it). So with an engine before v2.48 no phantom is ever created,
	/// whatever the camera does: one fighter or four, exploring or with the anchor, any mode. The enemy grabs, swallows and buries then
	/// whiff (NpcGrab.EnsurePhantom; one client.log line per loaded engine). The round-2 rule (refuse only while the follow camera
	/// averaged several fighters) left the anchor's camera open on v2.47.
	/// THIS FILE IS TERRARIA-FREE (the synthetic tests run it).
	/// </summary>
	public static class PhantomCameraPolicy
	{
		/// <summary>The MTB minor (MtbAbiV2.reserved0) from which the engine keeps the phantom out of its camera.</summary>
		public const uint SafeMinor = 48;

		/// <summary>The camera situation when a phantom would be created. Only the engine's version decides; the rest is listed so the
		/// tests can show that no camera situation (anchor, follow, number of fighters, mode) lets an older engine create one.</summary>
		public struct Situation
		{
			/// <summary>mtb_abi_v2 answered (an engine that cannot say its version is treated as old).</summary>
			public bool AbiRead;
			/// <summary>MtbAbiV2.reserved0: the loaded engine's MTB minor (47 = v2.47, 48 = v2.48...).</summary>
			public uint EngineMinor;
			/// <summary>The arena anchor is placed (the stage camera of the original modes, Boss Rush, key G).</summary>
			public bool Anchored;
			/// <summary>The follow camera averages several fighters (mtb_set_camera_follow slot -1).</summary>
			public bool FollowMean;
			/// <summary>Fighters of the creation (1..4).</summary>
			public int Fighters;
		}

		/// <summary>True when a phantom victim may be created: the engine is MTB v2.48 or later. Nothing else of the situation matters.</summary>
		public static bool MayCreatePhantom(in Situation s) => s.AbiRead && s.EngineMinor >= SafeMinor;
	}
}
