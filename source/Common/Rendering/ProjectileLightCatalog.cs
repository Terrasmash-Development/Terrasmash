// SPDX-License-Identifier: GPL-3.0-or-later
namespace MeleeTerraria.Common.Rendering
{
	/// <summary>
	/// What the host may add for one live article. Simulation, combat and native audio stay in melee_core.dll.
	/// Rows exist only where the item producer sets that motion id. Unknown kinds and unknown motion ids are None:
	/// a flying bomb is not a beam, and an unconfirmed fire is left alone.
	/// </summary>
	public enum ProjectileVisualRole
	{
		None = 0,
		/// <summary>Emissive mesh plus one world light. The mesh keeps its author albedo.</summary>
		Emissive = 1,
		/// <summary>One world light and no emissive mesh: the article has no model joint, or its mesh keeps the body's lighting (Pikachu's Thunder Jolt).</summary>
		WorldLightOnly = 2,
		/// <summary>Bomb dust once. The joint hides, so there is no emissive mesh and no extra world light.</summary>
		BombHidden = 3,
		/// <summary>Bomb dust once. The joint stays, so the mesh is emissive, and torch dust supplies the world light.</summary>
		BombVisible = 4,
	}

	/// <summary>A light colour. In <see cref="LightHues"/> and <see cref="ProjectileVisual.Light"/> the brightest channel is 1.</summary>
	public readonly struct LightColor
	{
		public LightColor(float r, float g, float b)
		{
			R = r;
			G = g;
			B = b;
		}

		public float R { get; }
		public float G { get; }
		public float B { get; }
	}

	/// <summary>
	/// The hue of each kind of host light (brightest channel 1; <see cref="ProjectileLightCatalog.PeakMagnitude"/> and
	/// ProjectileLightScale give the magnitude). Taken from the effect's own art in the user's converted models
	/// (the data-root models folder, read-only; the source of each value is named next to it) wherever those hold the colour.
	/// FireOrange and ElectricYellow are therefore one named colour each for every fire and every electric effect, not one
	/// measurement per effect. A hue is a proposed colour for a light, not a measured Melee colour.
	/// </summary>
	public static class LightHues
	{
		/// <summary>
		/// Fire: mean of the fire art, normalised. Kirby's fire dash flame textures (249,168,72) and (248,142,16)
		/// (EfKbData m3), Fox's Fire Fox flame vertex colour (255,113,0) (EfFxData m4), Mario's fireball glow (255,76,0)
		/// (PlMr_art0 mesh 1). Bowser's flame is a particle generator (EfKpData) whose prim/env colours are not read here:
		/// it takes this named colour, not a measured one.
		/// </summary>
		public static readonly LightColor FireOrange = new(1.00f, 0.50f, 0.09f);

		/// <summary>
		/// Fox's and Falco's lasers: the glow layers are vertex colour (255,0,0) at alpha 0.2/0.4/0.7 around a white core
		/// (PlFx_art0 and PlFc_art0: the two files hold the same colours, so one hue). A small share of the core is kept
		/// so the light is not a pure red channel.
		/// </summary>
		public static readonly LightColor LaserRed = new(1.00f, 0.20f, 0.20f);

		/// <summary>Luigi's fireball is green, not Mario's orange: texture mean (88,215,105) and glow diffuse (0,255,0) (PlLg_art0).</summary>
		public static readonly LightColor LuigiGreen = new(0.41f, 1.00f, 0.49f);

		/// <summary>
		/// Pikachu's and Pichu's electricity: light yellow. The grey crack textures of the bolt and the jolt carry no hue of their
		/// own; the user, after seeing the Thunder in game, asked for light yellow instead of the earlier cyan-white
		/// (146,234,255 of an EfPkData effect, m1).
		/// </summary>
		public static readonly LightColor ElectricYellow = new(1.00f, 0.95f, 0.60f);

		/// <summary>Samus's charge shot: the blue-violet spikes, texture mean (158,153,255) (PlSs_art1 mesh 2).</summary>
		public static readonly LightColor ChargeViolet = new(0.62f, 0.60f, 1.00f);

		/// <summary>Mewtwo's Shadow Ball: the blue-violet ring texture, mean (55,34,181) (PlMt_art1 meshes 1 and 2).</summary>
		public static readonly LightColor ShadowViolet = new(0.30f, 0.19f, 1.00f);
	}

	/// <summary>Host visual for one (kind, motion id) pair.</summary>
	public readonly struct ProjectileVisual
	{
		public ProjectileVisual(ProjectileVisualRole role, bool preserveAuthorAlbedo, LightColor light = default, float lightOffsetY = 0f)
		{
			Role = role;
			PreserveAuthorAlbedo = preserveAuthorAlbedo;
			Light = light;
			LightOffsetY = lightOffsetY;
		}

		public ProjectileVisualRole Role { get; }
		/// <summary>The emissive pass multiplies UnlitTint. It does not replace the material colour.</summary>
		public bool PreserveAuthorAlbedo { get; }
		/// <summary>The hue of the world light (<see cref="WorldLight"/> only), brightest channel 1. Black for roles without one.</summary>
		public LightColor Light { get; }
		/// <summary>Melee units added to the article's Y for the world light (Y up, so negative is down). 0 puts the light on the article's origin.</summary>
		public float LightOffsetY { get; }
		public bool DrawEmissiveMesh => Role == ProjectileVisualRole.Emissive || Role == ProjectileVisualRole.BombVisible;
		public bool WorldLight => Role == ProjectileVisualRole.Emissive || Role == ProjectileVisualRole.WorldLightOnly;
		public bool BombDust => Role == ProjectileVisualRole.BombHidden || Role == ProjectileVisualRole.BombVisible;

		public static ProjectileVisual None => default;
	}

	/// <summary>
	/// Host classifier over MtbItemState.Kind and MtbItemState.Msid.
	/// Kind numbers are the ItemKind ordinals in it/forward.h (counted, not the hex comments).
	/// Motion ids are the ones the producer passes to Item_80268E5C / Item_ClearFlagsAndEnterState.
	/// </summary>
	public static class ProjectileLightCatalog
	{
		public const int BombHei = 6;
		public const int Mine = 19;
		public const int MarioFire = 48;
		public const int FoxLaser = 54;
		public const int FalcoLaser = 55;
		public const int LinkBomb = 58;
		public const int YoungLinkBomb = 59;
		public const int PikachuThunder = 81;
		public const int PichuThunder = 82;
		public const int PikachuJoltGround = 89;
		public const int PikachuJoltAir = 90;
		public const int PichuJoltGround = 91;
		public const int PichuJoltAir = 92;
		public const int SamusBomb = 93;
		public const int SamusCharge = 94;
		public const int KoopaFlame = 100;
		public const int LuigiFire = 105;
		public const int ShadowBall = 112;
		public const int KirbyMarioFire = 130;
		public const int KirbyLuigiFire = 132;
		public const int KirbyFoxLaser = 136;
		public const int KirbyFalcoLaser = 137;
		public const int KirbyShadowBall = 144;
		public const int KirbyPikachuJoltGround = 147;
		public const int KirbyPikachuJoltAir = 148;
		public const int KirbyPichuJoltGround = 149;
		public const int KirbyPichuJoltAir = 150;
		public const int KirbySamusCharge = 151;
		public const int KirbyKoopaFlame = 154;

		/// <summary>
		/// Starting magnitude for a projectile world light. The three numbers are the existing character light, a warm grey that
		/// every projectile light used before each one took its own hue. An implementation choice for this slice: not a measured
		/// Melee colour and not a user-approved physical constant. Bomb bursts do not use this (torch dust lights those).
		/// </summary>
		public const float ProposedRed = 0.28f;
		public const float ProposedGreen = 0.26f;
		public const float ProposedBlue = 0.23f;

		/// <summary>
		/// The brightest channel of a projectile or effect world light: the old grey's own ceiling (ProposedRed). A hue
		/// (brightest channel 1) times this times ProjectileLightScale is the light, so no channel is brighter than before.
		/// </summary>
		public const float PeakMagnitude = ProposedRed;

		/// <summary>
		/// The Thunder article hangs from its origin: the model of PlPk_art0 / PlPc_art0 is a quad 20 wide whose Y runs from -40 to 0,
		/// so a falling segment (motion 1, unscaled) is centred 20 units below the origin.
		/// </summary>
		public const float ThunderBodyCentreY = -20f;

		/// <summary>
		/// Where a Thunder segment strikes: 38 units below the origin (itpikachuthunderAttributes.x8, 38 in PlPk.dat and PlPc.dat). The
		/// head's explosion (efSync 0x40C in it_80272AC4) and the hit on Pikachu (it_802B1FE8) both use this offset, and every segment that
		/// reaches motion 2 stops at the same strike point.
		/// </summary>
		public const float ThunderStrikeY = -38f;

		public static ProjectileVisual Classify(int kind, int msid)
		{
			switch (kind)
			{
				// Explode motion hides the joint. Flight motion ids are intentionally None.
				case BombHei: return msid == 11 ? HiddenBomb() : ProjectileVisual.None;
				case Mine: return msid == 6 ? HiddenBomb() : ProjectileVisual.None;
				case LinkBomb:
				case YoungLinkBomb: return msid == 5 ? HiddenBomb() : ProjectileVisual.None;
				// Samus bomb enters motion 3 without hiding the joint.
				case SamusBomb: return msid == 3 ? VisibleBomb() : ProjectileVisual.None;
				// itmariofireball / itluigifireball: motion 0. Kirby copies call the same spawn.
				case MarioFire:
				case KirbyMarioFire: return msid == 0 ? Emissive(LightHues.FireOrange) : ProjectileVisual.None;
				case LuigiFire:
				case KirbyLuigiFire: return msid == 0 ? Emissive(LightHues.LuigiGreen) : ProjectileVisual.None;
				// itkoopaflame: Item_ClearFlagsAndEnterState(..., 0). Kirby 154 has a null model joint. The fire itself is a
				// particle generator (efSync 1243+gfx / 1189+gfx), so the light is the only host trace of it.
				case KoopaFlame: return msid == 0 ? Emissive(LightHues.FireOrange) : ProjectileVisual.None;
				case KirbyKoopaFlame: return msid == 0 ? LightOnly(LightHues.FireOrange) : ProjectileVisual.None;
				// itfoxlaser motions 0 and 1. The live kind is the dat attribute the blaster stores
				// (x1C_FOX_BLASTER_SHOT_ITKIND / Kirby specialn_*_blaster_projectile_id), not a C enum at the call.
				// Blaster guns 138/139 and Arwing/Great Fox lasers are not these kinds.
				case FoxLaser:
				case FalcoLaser:
				case KirbyFoxLaser:
				case KirbyFalcoLaser: return msid == 0 || msid == 1 ? Emissive(LightHues.LaserRed) : ProjectileVisual.None;
				// itpikachuthunder (Thunder, down-B): motion 0 waits hidden (it_8026BB44) for its delay, 1 is the falling head and
				// 2 the stretching bolt (it_8026BB20 shows it). Pichu runs the same code; Kirby has no copy of it. The Thunder is
				// Emissive like Mewtwo's Shadow Ball (bright in the dark, author albedo kept), its light centred on the segment
				// while it falls and on the strike point (the explosion's) once it stopped.
				case PikachuThunder:
				case PichuThunder:
					return msid == 1 ? Emissive(LightHues.ElectricYellow, ThunderBodyCentreY)
						: msid == 2 ? Emissive(LightHues.ElectricYellow, ThunderStrikeY)
						: ProjectileVisual.None;
				// itpikachutjoltground (the thrown Thunder Jolt, effect only): motion 0 is the flight, motion 1 waits hidden while
				// its child lives. itpikachutjoltair (the jolt on the ground): motion 0. Pichu and the Kirby copies run the same
				// code. WorldLightOnly: the jolt meshes are drawn as before.
				case PikachuJoltGround:
				case PichuJoltGround:
				case KirbyPikachuJoltGround:
				case KirbyPichuJoltGround:
				case PikachuJoltAir:
				case PichuJoltAir:
				case KirbyPikachuJoltAir:
				case KirbyPichuJoltAir: return msid == 0 ? LightOnly(LightHues.ElectricYellow) : ProjectileVisual.None;
				// itsamuschargeshot: held motion 0, flight xDEC+1 with xDEC in 0..7 so motions 1..8.
				case SamusCharge:
				case KirbySamusCharge: return msid >= 0 && msid <= 8 ? Emissive(LightHues.ChargeViolet) : ProjectileVisual.None;
				// itmewtwoshadowball: held 9, flight 0 and charge+1, explode charge+10 (motions 10..17) hides the joint.
				// Explode is not a Terraria bomb: no dust and no extra world light. Albedo stays the author's purple.
				case ShadowBall:
				case KirbyShadowBall: return msid >= 0 && msid <= 9 ? Emissive(LightHues.ShadowViolet) : ProjectileVisual.None;
				default: return ProjectileVisual.None;
			}
		}

		static ProjectileVisual Emissive(LightColor light, float lightOffsetY = 0f) => new ProjectileVisual(ProjectileVisualRole.Emissive, preserveAuthorAlbedo: true, light, lightOffsetY);
		static ProjectileVisual LightOnly(LightColor light) => new ProjectileVisual(ProjectileVisualRole.WorldLightOnly, preserveAuthorAlbedo: true, light);
		static ProjectileVisual HiddenBomb() => new ProjectileVisual(ProjectileVisualRole.BombHidden, preserveAuthorAlbedo: true);
		static ProjectileVisual VisibleBomb() => new ProjectileVisual(ProjectileVisualRole.BombVisible, preserveAuthorAlbedo: true);
	}
}
