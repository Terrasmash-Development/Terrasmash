// SPDX-License-Identifier: GPL-3.0-or-later
using System.ComponentModel;
using Newtonsoft.Json;
using Terraria.ModLoader;
using Terraria.ModLoader.Config;
using MeleeTerraria.Common.Input;

namespace MeleeTerraria.Common.Configs
{
	/// <summary>
	/// The switch between the native Melee engine, melee_core.dll (docs/ENGINE_BRIDGE.md), ON by default, and the
	/// C# engine. Client-side: the engine only drives the local player in single player.
	///
	/// ON BY DEFAULT since the 3D model became the only fighter renderer (docs/FIGHTERS_3D.md section 7): the 3D view
	/// needs the native engine's pose, and the C# engine has none, so with UseMeleeEngine false the fighter is not drawn
	/// as the 3D fighter: the player is shown as the normal Terraria player and the chat says why, once
	/// (FighterRenderer.ShowsFighter). If the DLL is missing at EngineDllPath, EngineDriver falls back to the C# engine
	/// for that world, with the same result.
	///
	/// With UseMeleeEngine false the only new code that runs is this class (tModLoader builds it), the read of
	/// <see cref="Enabled"/> in the hooks of MeleePlayer and FighterDrawLayer, and the 3D renderer's per-frame check.
	/// Nothing in Common/Engine executes.
	/// </summary>
	public class EngineConfig : ModConfig
	{
		// Keep moved keys when this old page is saved before their destination.
#pragma warning disable CS0169
		[Newtonsoft.Json.JsonExtensionData]
		private System.Collections.Generic.Dictionary<string, Newtonsoft.Json.Linq.JToken> _otherKeys;
#pragma warning restore CS0169

		public override ConfigScope Mode => ConfigScope.ClientSide;

		/// <summary>On by default (the 3D fighters need it). On: MeleePlayer hands movement to EngineDriver.</summary>
		[DefaultValue(true)]
		public bool UseMeleeEngine = true;

		/// <summary>
		/// Where melee_core.dll lives. OUTSIDE the mod on purpose: it is built from a disc that cannot
		/// be published, so it must never be packed into the .tmod. Changing it needs a restart: a
		/// native DLL stays loaded for the life of the process.
		/// </summary>
		[Newtonsoft.Json.JsonIgnore]
		public string EngineDllPath { get => global::MeleeTerraria.Common.Configs.AssetsConfig.Get.EngineDllPath; set => global::MeleeTerraria.Common.Configs.AssetsConfig.Get.EngineDllPath = value; }

		/// <summary>The extracted Melee files the DLL reads (LbRb.dat, PlCo.dat, PlMr*.dat...).</summary>
		[Newtonsoft.Json.JsonIgnore]
		public string MeleeFilesDir { get => global::MeleeTerraria.Common.Configs.AssetsConfig.Get.MeleeFilesDir; set => global::MeleeTerraria.Common.Configs.AssetsConfig.Get.MeleeFilesDir = value; }

		/// <summary>
		/// RETIRED: the 3D model is the only fighter renderer (docs/FIGHTERS_3D.md section 7). Kept so old code and old
		/// saved configs still compile and load; no value changes anything.
		/// </summary>
		public enum RenderModeKind
		{
			/// <summary>Retired: the old sprite sheets no longer exist as a renderer. Treated as Model3D.</summary>
			Sprites,
			/// <summary>The user's own Melee model (.mtbm in ModelsDir) posed by mtb_read_pose. When it cannot be shown, the
			/// player is drawn as the normal Terraria player, with one chat notice saying why.</summary>
			Model3D,
		}

		/// <summary>Empty: ModelsDir is resolved from the player data root at use, not stored here.</summary>
		public const string DefaultModelsDir = "";

		/// <summary>
		/// RETIRED, out of the config menu: [JsonIgnore] hides it (tModLoader lists only serialized members) and a value
		/// saved by an older version ("RenderMode": "Sprites") is simply skipped when the config loads, never an error.
		/// Always Model3D; nothing reads it any more.
		/// </summary>
		[JsonIgnore]
		public RenderModeKind RenderMode = RenderModeKind.Model3D;

		/// <summary>
		/// The converted models (tools/model_convert: &lt;dir&gt;\&lt;Xx&gt;\Pl&lt;Xx&gt;Nr.mtbm, Pl&lt;Xx&gt;_art&lt;i&gt;.mtbm, tex\).
		/// OUTSIDE the mod: they come from the user's disc and are never packed or published.
		/// </summary>
		[Newtonsoft.Json.JsonIgnore]
		public string ModelsDir { get => global::MeleeTerraria.Common.Configs.AssetsConfig.Get.ModelsDir; set => global::MeleeTerraria.Common.Configs.AssetsConfig.Get.ModelsDir = value; }

		/// <summary>Pixel filter: 0 = smooth; N = render at 1/N and scale up by nearest neighbour.</summary>
		[DefaultValue(0)]
		[Range(0, 8)]
		public int PixelScale;

		/// <summary>How the fighter is lit (docs/RENDERER_3D.md, lighting section). Drawing only: the engine never sees it.</summary>
		public enum LightingKind
		{
			/// <summary>Melee's fixed lights (ambient 0.45 + key 0.75 from the upper left): the world never shows.</summary>
			Melee,
			/// <summary>Terraria's light around the fighter: dark in caves, the colour and side of torches.</summary>
			Terraria,
			/// <summary>Terraria's light, never below MinBrightness (the fighter never disappears in the dark).</summary>
			Mixed,
		}

		/// <summary>Mixed by default: the world's light with a minimum brightness.</summary>
		[DefaultValue(LightingKind.Mixed)]
		public LightingKind Lighting;

		/// <summary>Mixed only: the minimum luminance of the light on the fighter (0 = none, 1 = always full).</summary>
		[DefaultValue(0.3f)]
		[Range(0f, 1f)]
		[Increment(0.05f)]
		public float MinBrightness;

		/// <summary>
		/// On by default. The Melee fighter reads the controllers directly (XInput user indices 0..3, or FNA's GetState
		/// with GamePadDeadZone.None when XInput sees none: no dead zone but Melee's own), with the GameCube layout of
		/// Common/Input/GamepadMapping.cs, and while the fighter has the controller Terraria's own gamepad actions are
		/// off (keyboard and mouse still reach Terraria). Off: the old path, Terraria's processed thumbsticks and no
		/// controller buttons unless the Melee keybinds are bound to them in Settings > Controls. Applies to the native
		/// engine's fighter; the C# fallback engine always keeps the old path.
		/// docs/MULTIPLAYER_CAMERA_BLASTZONES.md, "ImplementaciÃƒÆ’Ã‚Â³n (parte 1)".
		/// </summary>
		[DefaultValue(true)]
		public bool DirectControllerInput = true;

		/// <summary>Off by default. On: client.log gets an "[input] pad:" line each time the fighter's pad changes (max 10/s).</summary>
		[DefaultValue(false)]
		public bool LogControllerInput;

		/// <summary>
		/// The preset on <see cref="ControlsConfig"/> (General - Controls). One stored field: this property reads and
		/// writes that page, so the fight, the menus and the hints cannot follow a different choice. Not listed here.
		/// A value saved on this page by an older build is taken once by ControlsConfig. The sticks, the D-pad and the
		/// analog triggers are not part of the preset (GamepadMapping).
		/// </summary>
		[JsonIgnore]
		public ControllerPreset ControllerLayout
		{
			get => ControlsPage.ControllerLayout;
			set => ControlsPage.ControllerLayout = value;
		}

		private ControlsConfig _controlsFallback;
		private ControlsConfig ControlsPage => ModContent.GetInstance<ControlsConfig>() ?? (_controlsFallback ??= new ControlsConfig());

		// Used only when Controller layout (General - Controls) is Custom. Their defaults are the Nintendo layout, so
		// switching to Custom starts from it. Each one names the GameCube button that Xbox button presses (None = nothing).

		[DefaultValue(GameCubeButton.B)]
		public GameCubeButton CustomXboxA = GameCubeButton.B;

		[DefaultValue(GameCubeButton.A)]
		public GameCubeButton CustomXboxB = GameCubeButton.A;

		[DefaultValue(GameCubeButton.Y)]
		public GameCubeButton CustomXboxX = GameCubeButton.Y;

		[DefaultValue(GameCubeButton.X)]
		public GameCubeButton CustomXboxY = GameCubeButton.X;

		[DefaultValue(GameCubeButton.Z)]
		public GameCubeButton CustomLeftBumper = GameCubeButton.Z;

		[DefaultValue(GameCubeButton.Z)]
		public GameCubeButton CustomRightBumper = GameCubeButton.Z;

		/// <summary>LT pressed to the end (95 % of its travel). LT is always the analog L as well.</summary>
		[DefaultValue(GameCubeButton.L)]
		public GameCubeButton CustomLeftTriggerFull = GameCubeButton.L;

		/// <summary>RT pressed to the end (95 % of its travel). RT is always the analog R as well.</summary>
		[DefaultValue(GameCubeButton.R)]
		public GameCubeButton CustomRightTriggerFull = GameCubeButton.R;

		[DefaultValue(GameCubeButton.None)]
		public GameCubeButton CustomLeftStickClick = GameCubeButton.None;

		[DefaultValue(GameCubeButton.None)]
		public GameCubeButton CustomRightStickClick = GameCubeButton.None;

		[DefaultValue(GameCubeButton.None)]
		public GameCubeButton CustomBack = GameCubeButton.None;

		[DefaultValue(GameCubeButton.Start)]
		public GameCubeButton CustomStart = GameCubeButton.Start;

		private AimConfig _aimFallback;
		private AimConfig Aim => ModContent.GetInstance<AimConfig>() ?? (_aimFallback ??= new AimConfig());
		[JsonIgnore] public bool ShowAutoAimMarker { get => Aim.ShowAutoAimMarker; set => Aim.ShowAutoAimMarker = value; }
		[JsonIgnore] public GamepadButtons AutoAimToggleButton { get => Aim.AutoAimToggleButton; set => Aim.AutoAimToggleButton = value; }
		[JsonIgnore] public GamepadButtons AutoAimLeftButton { get => Aim.AutoAimLeftButton; set => Aim.AutoAimLeftButton = value; }
		[JsonIgnore] public GamepadButtons AutoAimRightButton { get => Aim.AutoAimRightButton; set => Aim.AutoAimRightButton = value; }


		/// <summary>The layout in force: the preset, or the Custom options. A method, so the config menu does not list it.</summary>
		public ButtonMap GetButtonMap() => ButtonMap.For(ControllerLayout, new ButtonMap
		{
			XboxA = CustomXboxA, XboxB = CustomXboxB, XboxX = CustomXboxX, XboxY = CustomXboxY,
			LeftBumper = CustomLeftBumper, RightBumper = CustomRightBumper,
			LeftTriggerFull = CustomLeftTriggerFull, RightTriggerFull = CustomRightTriggerFull,
			LeftStickClick = CustomLeftStickClick, RightStickClick = CustomRightStickClick,
			Back = CustomBack, Start = CustomStart,
		});

		/// <summary>
		/// On by default. When a world opens, before the select screen and before the arena's engine start, switch to a
		/// 16:9 resolution (Melee's widescreen: 320/219 wider than the port's native 73:60), and put yours back when you
		/// leave the world. Never saved as your setting (config.json keeps your resolution even if the game saves its
		/// settings meanwhile). A window gets the 16:9 mode of your display list closest to its size; fullscreen is
		/// switched only to the monitor's own size and only if the monitor is 16:9 (FNA stretches the picture over the
		/// monitor, so a 16:9 picture on a 21:9 or 16:10 monitor would be distorted); a borderless or maximized window
		/// is left alone. When nothing is switched, Melee is drawn in a centered 16:9 area of the screen.
		/// Common/Multiplayer/WidescreenSystem.cs, docs/MULTIPLAYER_CAMERA_BLASTZONES.md section 4.
		/// </summary>
		[DefaultValue(true)]
		public bool AutoWidescreen16x9 = true;

		/// <summary>
		/// On by default. One host-world light per live classified projectile, beam or energy ball, and a full-bright
		/// draw of that item's own mesh. Off: those meshes use the same world light as the body, and no projectile light is added.
		/// Each light takes the colour of its own effect (fire orange, laser red, electric blue...: LightHues), and the same switch
		/// covers the lights of a few body attacks (Fire Fox / Fire Bird, Kirby's fire dash, the burst of Pikachu's Thunder).
		/// The brightest channel is the old character-light ceiling times <see cref="ProjectileLightScale"/>. That ceiling and
		/// the hues are proposed values, not measured Melee colours.
		/// </summary>
		[DefaultValue(true)]
		public bool ProjectileLights = true;

		/// <summary>
		/// On by default. Host dust and smoke once when a classified bomb enters its explode motion.
		/// Off: that burst is skipped, including the torch light the dust would have added. Native audio is unchanged.
		/// </summary>
		[DefaultValue(true)]
		public bool BombExplosionDust = true;

		/// <summary>
		/// Off by default. On: also play Terraria's bomb sound when a bomb burst plays.
		/// Native explosion audio still plays. This never replaces voice or the original effect.
		/// </summary>
		[DefaultValue(false)]
		public bool BombVanillaExplosionSound = false;

		/// <summary>
		/// Multiplier on the proposed projectile and effect light: its brightest channel is 0.28 (the old character-light
		/// ceiling) at 1. Proposed starting magnitude, not a measured Melee colour and not a physical constant. 0 turns the
		/// contribution off.
		/// </summary>
		[DefaultValue(1f)]
		[Range(0f, 2f)]
		[Increment(0.05f)]
		public float ProjectileLightScale = 1f;

		/// <summary>The gate every hook checks first.</summary>
		[DefaultValue(3)]
        [Range(2, 100)]
        public int HeartDropDenominator = 3;

        [DefaultValue(true)]
        public bool EnemyElementalProcs = true;

        public static bool Enabled => ModContent.GetInstance<EngineConfig>()?.UseMeleeEngine == true;
	}
}
