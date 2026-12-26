// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.GameInput;
using Terraria.ModLoader;
using MeleeTerraria.Common.Configs;
using MeleeTerraria.Common.Debug;
using MeleeTerraria.Common.Debug.Autotest;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Multiplayer;
using MeleeTerraria.Common.Terrasmash;

namespace MeleeTerraria.Common.Input
{
	/// <summary>
	/// The local fighter's RAW GameCube pad for this tick: the controller plus the keyboard, mixed like the PC port mixes
	/// its keyboard into port 0. EngineDriver turns it into the processed pad with EnginePad.FromRaw (stage A) and the
	/// DLL's Fighter_procInput does stage B; the C# engine feeds it to MeleeInputState instead.
	///
	/// THE CONTROLLER (docs/HUD_CONTROLS.md 2.4-2.5, docs/MULTIPLAYER_CAMERA_BLASTZONES.md 5.1-5.2). Read directly,
	/// once per tick, by <see cref="MeleeGamepads"/>: XInput user indices 0..3 (FNA's GetState with
	/// GamePadDeadZone.None if XInput sees nothing), with NO dead zone from FNA or Terraria, and mapped by
	/// <see cref="GamepadMapping"/> with the layout chosen in EngineConfig (default: Nintendo/Switch positions, Xbox B =
	/// A, Xbox A = B, Y/X = X/Y jumps, LB/RB = Z, LT/RT = analog L/R plus the click at the end; left stick = stick,
	/// right stick = C-stick, D-pad, Start). While the fighter has the controller, <see cref="GamepadCapture"/> keeps
	/// Terraria's own gamepad actions (QuickMount on A, grapple on B, inventory on Y...) off; keyboard and mouse still
	/// reach Terraria.
	///
	/// Why the controller did nothing before (diagnosed 2026-10-09): every Melee button came only from ModKeybinds, and
	/// the user's input profile has no Melee binding in its Gamepad mode (nor in its keyboard mode: tModLoader applies a
	/// keybind's default only when the profile is reset), while Terraria's own gamepad bindings stayed live: A =
	/// QuickMount, B = Grapple, Y = Inventory, RT = use item, LT = jump, Start = full map. The stick reached the fighter
	/// through PlayerInput.GamepadThumbstickLeft, with FNA's 7849/32768 dead zone on top of Melee's.
	///
	/// THE KEYBOARD. Melee's keybinds (X = A, Z = B, Space = jump, LeftControl = shield, Tab = Z, LeftShift = tilt,
	/// IJKL = C-stick); a keybind with no key in the keyboard profile falls back to its default key, read straight from
	/// the keyboard (logged once). The stick comes from Terraria's own Left/Right/Up/Down triggers of THIS tick (the
	/// player's control flags are still last tick's when PreUpdate runs). A key is all or nothing, so the keyboard
	/// always dashes and smashes; the tilt key halves it (an extra of the mod: the PC port's keyboard.c has no tilt).
	/// <see cref="Configs.ControlsConfig.KeyboardMeleeFighter"/> (off by default) drops that pad: only the controller
	/// is merged. Character select and the non-fighter keys do not read this switch.
	/// </summary>
	public static class MeleeControls
	{
		public static ModKeybind Attack;      // A
		public static ModKeybind Special;     // B
		public static ModKeybind Jump;        // X / Y
		public static ModKeybind Shield;      // L / R
		public static ModKeybind Grab;        // Z
		public static ModKeybind Tilt;        // the analog substitute
		public static ModKeybind CUp, CDown, CLeft, CRight;   // C-stick

		/// <summary>Stick magnitude the tilt modifier produces, between walk and smash.</summary>
		public const float TiltMagnitude = 0.5f;

		/// <summary>
		/// The controller index port 0's fighter prefers before the multiplayer setup is published (the setup's own port
		/// 0 controller wins afterwards). If it is not connected, a free one drives the fighter, never one another port
		/// holds (<see cref="MeleeMatchSetup.ResolveLocalPad"/>, <see cref="MeleeGamepads.Resolve"/>).
		/// </summary>
		public static int PreferredControllerIndex = 0;

		/// <summary>The controller index that drove the fighter in the last read, or -1.</summary>
		public static int LastControllerIndex { get; private set; } = -1;

		/// <summary>The local fighter is gone. The last read must not keep that controller reserved for a guest.</summary>
		public static void ReleaseController() => LastControllerIndex = -1;

		private static readonly HashSet<ModKeybind> _fallbackLogged = new();

		/// <summary>Each keybind's name and default key (ModKeybind.DefaultBinding is not public in tModLoader 2026.08).</summary>
		private static readonly Dictionary<ModKeybind, (string Name, Keys Key)> _defaults = new();

		private static ModKeybind Reg(Mod mod, string name, Keys key)
		{
			ModKeybind k = KeybindLoader.RegisterKeybind(mod, name, key);
			_defaults[k] = (name, key);
			return k;
		}

		private static MeleePad _lastLoggedPad;
		private static uint _logWindowTick;
		private static int _logLinesInWindow;

		public static void Register(Mod mod)
		{
			Attack = Reg(mod, "MeleeAttack", Keys.X);
			Special = Reg(mod, "MeleeSpecial", Keys.Z);
			Jump = Reg(mod, "MeleeJump", Keys.Space);
			Shield = Reg(mod, "MeleeShield", Keys.LeftControl);
			Grab = Reg(mod, "MeleeGrab", Keys.Tab);
			Tilt = Reg(mod, "MeleeTilt", Keys.LeftShift);
			CUp = Reg(mod, "MeleeCStickUp", Keys.I);
			CDown = Reg(mod, "MeleeCStickDown", Keys.K);
			CLeft = Reg(mod, "MeleeCStickLeft", Keys.J);
			CRight = Reg(mod, "MeleeCStickRight", Keys.L);
			MeleeGamepads.Log = m => mod.Logger.Info(m);
			// Like Terraria's own GamePadInput: no controller input while the game window has no focus (H5).
			MeleeGamepads.Focused = () => Main.hasFocus;
		}

		public static void Unregister()
		{
			Attack = Special = Jump = Shield = Grab = Tilt = null;
			CUp = CDown = CLeft = CRight = null;
			MeleeGamepads.Log = null;
			MeleeGamepads.Focused = null;
			_fallbackLogged.Clear();
			_defaults.Clear();
		}

		/// <summary>Builds this frame's pad.</summary>
		public static MeleePad Read(Player player)
		{
			var pad = new MeleePad();

			// The lab script drives the simulation directly and never touches a key.
			//
			// This has to be the pad tools/melee_trace.py hands real Melee for the same
			// beat, field for field, or the comparison measures the inputs instead of the
			// game. The table is docs/ORACLE_INPUTS.md, and tools/gen_script.py refuses to
			// generate the beats if a LabScript field it emits is not read here.
			if (LabScript.Driving)
			{
				// libmelee (fix_analog_inputs, its default) lands -1..1 on round(v * 80),
				// which is exactly Quantise; gen_script checks every value in beats.json.
				pad.StickX = MeleePad.Quantise(LabScript.StickX);
				pad.StickY = MeleePad.Quantise(LabScript.StickY);
				pad.CStickX = MeleePad.Quantise(LabScript.CStickX);
				pad.CStickY = MeleePad.Quantise(LabScript.CStickY);
				if (LabScript.Attack) pad.Buttons |= PadButton.A;
				if (LabScript.Special) pad.Buttons |= PadButton.B;
				if (LabScript.Jump) pad.Buttons |= PadButton.X;
				// Z alone. MeleeInputState synthesises shoulder + A + the 0.35 analog from
				// it, the same way Fighter_procInput does with the Z libmelee presses.
				if (LabScript.Grab) pad.Buttons |= PadButton.Z;
				// The shoulder as libmelee's press_shoulder sends it: the ANALOG travel to
				// the end, digital click released. MeleeInputState reaches the same LR bit
				// and full trigger from the analog alone, so this changes nothing the mod
				// reads today -- but it is the pad Melee gets.
				if (LabScript.Shield) pad.TriggerL = MeleePad.TriggerMax;
				// No smash input to force. Neither game has one: a smash is the stick
				// leaving a centred stick past a threshold within a window, and the
				// timers in MeleeInputState see that from the stick itself.
				return pad;
			}

			// LAB ONLY (MELEE_AUTOTEST): the autotest director drives slot 0 (a drill's raw GameCube pad, or the neutral pad
			// while it holds the fighter still). The lab script above keeps the pad when both drives are on. False in a normal game.
			if (AutotestDirector.Driving) // at-p3-director-pad
				return AutotestDirector.Pad;

			// Integration (wave 1, docs/CSS_MATCH_START.md hook 1): a neutral pad during "Ready" (fn_8016B7F8).
			// The stage select owns this controller too: the fighter's pad is the neutral pad while that screen is open.
			if (UI.Css.CssMatchStart.InputLocked)
				return pad;
			if (StageFighterPad.Blocked(StageSelectSystem.IsOpen))
				return StageFighterPad.ForEngine(true, pad);

			// Behind another window the keyboard belongs to whatever is in front.
			if (!LabSystem.AcceptsRealInput)
				return pad;

			ControlsConfig keyboardCfg = ModContent.GetInstance<ControlsConfig>();
			if (keyboardCfg != null)
				KeyboardFighter.Publish(keyboardCfg.KeyboardMeleeFighter);
			// Off: a neutral keyboard pad. On: the pad ReadKeyboard just built, mixed as before.
			MeleePad keys = KeyboardFighter.ForFighter(ReadKeyboard(), KeyboardFighter.Enabled);
			MeleePad controller;
			if (ControllersDirect)
				controller = ReadController(ref keys);
			else
			{
				// The old rule: a live thumbstick wins over the movement keys outright (Terraria's Left/Right/Up/Down
				// also carry that same thumbstick here, so a per-axis merge would turn it digital).
				controller = ReadLegacyThumbsticks();
				if (controller.StickX != 0 || controller.StickY != 0)
					keys.StickX = keys.StickY = 0;
				// traps-switches: no controller buttons on this path; the keyboard's jump key is its own press.
				Mechanisms.PressSources.Result keysOnly = Mechanisms.MechanismSystem.Decide(0, false, keys.Held(PadButton.X), -1, -1);
				if (keysOnly.SuppressKey)
					keys.Buttons &= ~PadButton.X;
			}
			pad = GamepadMapping.Merge(controller, keys);
			// Start never reaches the engine: the controller's Start is Terraria's pause menu (SmashPauseMenu, through
			// GamepadCapture.ForwardStart), and the DLL has no pause scene (Start does nothing in it: padtest E28).
			// With several ports (multiplayer part 4) it stays so: any controller's Start opens the same pause menu,
			// which in single-player Terraria pauses every port at once, like Melee's pause.
			pad.Buttons &= ~PadButton.Start;
			LogPad(pad);
			return pad;
		}

		/// <summary>
		/// The option "Direct Controller Input" (on by default, <see cref="EngineConfig.DirectControllerInput"/>), for the
		/// native engine's fighter. The C# fallback engine (Use Melee Engine off, or the engine gave up in this world)
		/// keeps its old path untouched: Terraria's thumbsticks, which its movement code also reads directly.
		/// </summary>
		public static bool ControllersDirect
			=> DirectNow && EngineConfig.Enabled && !EngineDriver.GaveUp;

		/// <summary>
		/// The option as the match in progress reads it: a plan with local humans on P2-P4 keeps the value it began with, so turning the
		/// option off in the middle of the match leaves their controllers working (TerrasmashMatchPlan.DirectInputNow); otherwise it is live.
		/// </summary>
		private static bool DirectNow => TerrasmashSystem.Plan?.DirectInputNow(DirectOption) ?? DirectOption;

		/// <summary>
		/// The option itself, on its own. With it off the local fighter (P1) reads Terraria's own gamepad input, which takes the FIRST connected
		/// controller whatever the select screen gave it (PlayerInput.GamePadInput asks GamePad.GetState for index 0..3 and stops at the first one
		/// that is connected), so a second player's controller could drive P1 as well: the select screen lets P2-P4 join only with the option on.
		/// </summary>
		public static bool DirectOption => ModContent.GetInstance<EngineConfig>()?.DirectControllerInput ?? true;

		/// <summary>
		/// Port 0's controller, raw GameCube. Neutral when none is connected. traps-switches: the left face button and the keyboard's jump
		/// key (the only key that writes X) are separate presses. Each is taken out of its own source while that source's press belongs to a
		/// mechanism (MechanismSystem.Decide), on the controller sample, before the layout maps it.
		/// </summary>
		private static MeleePad ReadController(ref MeleePad keys)
		{
			MeleeGamepads.Poll(Main.GameUpdateCount);
			// The published ports decide (port 0's controller, never one another Human port holds while it is
			// connected); before publishing, the preferred index or the lowest connected one. The same function the
			// synthetic test drives (MeleeMatchSetup.ResolveLocalPad).
			int index = MeleeMatchSetup.ResolveLocalPad(MeleeMatchSetup.Current, PreferredControllerIndex);
			LastControllerIndex = index;
			// The keyboard's jump and the pad's left button are separate presses: holding one does not block or consume the other.
			bool keyJump = keys.Held(PadButton.X);
			if (index < 0)
			{
				Mechanisms.PressSources.Result keyOnly = Mechanisms.MechanismSystem.Decide(0, false, keyJump, -1, -1);
				if (keyOnly.SuppressKey)
					keys.Buttons &= ~PadButton.X; // ma-sup-key
				return new MeleePad();
			}
			ButtonMap map = CurrentButtonMap();
			GamepadSample sample = PadReleaseMask.Filter(index, MeleeGamepads.Get(index)); // pp-p1
			GamepadButtons left = Mechanisms.MechanismSystem.LeftButtonOf(index);
			Mechanisms.PressSources.Result press = Mechanisms.MechanismSystem.Decide(0, sample.Held(left), keyJump, Mechanisms.MechanismSystem.DeviceKey(index, map), index); // ma-decide
			if (press.SuppressPad)
				sample = MechanismButtons.Without(sample, left); // ma-sup-pad
			if (press.SuppressKey)
				keys.Buttons &= ~PadButton.X;
			return GamepadMapping.ToMeleePad(sample, map);
		}

		/// <summary>The keyboard key the jump keybind uses now (its first key in the keyboard profile, else its default), for prompts.</summary>
		public static string JumpKeyName()
		{
			try
			{
				List<string> assigned = Jump?.GetAssignedKeys(InputMode.Keyboard);
				if (assigned != null && assigned.Count > 0)
					return assigned[0].ToUpperInvariant();
			}
			catch (Exception)
			{
			}
			return Jump != null && _defaults.TryGetValue(Jump, out var d) ? d.Key.ToString().ToUpperInvariant() : "SPACE";
		}

		private static bool _layoutLogged;
		private static ButtonMap _loggedMap;
		private static ControllerPreset _loggedPreset;

		/// <summary>The layout in force (EngineConfig "Controller Layout"); logged once per change, allocation-free otherwise.</summary>
		public static ButtonMap CurrentButtonMap()
		{
			var cfg = ModContent.GetInstance<EngineConfig>();
			ButtonMap map = cfg?.GetButtonMap() ?? ButtonMap.Default;
			ControllerPreset preset = cfg?.ControllerLayout ?? ControllerPreset.NintendoSwitch;
			if (!_layoutLogged || preset != _loggedPreset || !map.SameAs(_loggedMap))
			{
				_layoutLogged = true;
				_loggedMap = map;
				_loggedPreset = preset;
				ModContent.GetInstance<MeleeTerraria>()?.Logger.Info(
					$"[input] controller layout {preset}: {map}; fixed: left stick = stick, right stick = C-stick, D-pad, LT/RT = analog L/R");
			}
			return map;
		}

		/// <summary>
		/// "Direct Controller Input" off: the old path, Terraria's processed thumbsticks only (FNA's dead zone included,
		/// no buttons: bind the Melee keybinds to controller buttons in Terraria's controls menu for that).
		/// </summary>
		private static MeleePad ReadLegacyThumbsticks()
		{
			LastControllerIndex = -1;
			var pad = new MeleePad();
			Vector2 stick = PlayerInput.GamepadThumbstickLeft;
			if (stick.LengthSquared() > 0.0001f)
			{
				pad.StickX = MeleePad.Quantise(stick.X);
				pad.StickY = MeleePad.Quantise(-stick.Y);     // Terraria's +Y is down
			}
			Vector2 c = PlayerInput.GamepadThumbstickRight;
			if (c.LengthSquared() > 0.0001f)
			{
				pad.CStickX = MeleePad.Quantise(c.X);
				pad.CStickY = MeleePad.Quantise(-c.Y);
			}
			return pad;
		}

		/// <summary>The keyboard's raw pad. Neutral while the keyboard is typing (chat, a sign, a chest name).</summary>
		private static MeleePad ReadKeyboard()
		{
			var pad = new MeleePad();
			if (Main.drawingPlayerChat || Main.editSign || Main.editChest || Main.blockInput)
				return pad;

			// Terraria's own movement triggers of this tick, keyboard only: a trigger whose latest input came from a
			// controller (when the capture is off) is the thumbstick Terraria already read, not a key. TerrariaLockout
			// leaves these four untouched; the Player's control* fields it clears are never read here.
			TriggersSet t = PlayerInput.Triggers.Current;
			float x = (KeyHeld(t, "Right") ? 1f : 0f) - (KeyHeld(t, "Left") ? 1f : 0f);
			float y = (KeyHeld(t, "Up") ? 1f : 0f) - (KeyHeld(t, "Down") ? 1f : 0f);

			// The tilt modifier: a key cannot be pressed halfway, so this is the halfway.
			if (Down(Tilt))
			{
				x *= TiltMagnitude;
				y *= TiltMagnitude;
			}
			pad.StickX = MeleePad.Quantise(x);
			pad.StickY = MeleePad.Quantise(y);

			float cx = (Down(CRight) ? 1f : 0f) - (Down(CLeft) ? 1f : 0f);
			float cy = (Down(CUp) ? 1f : 0f) - (Down(CDown) ? 1f : 0f);
			pad.CStickX = MeleePad.Quantise(cx);
			pad.CStickY = MeleePad.Quantise(cy);

			if (Down(Attack)) pad.Buttons |= PadButton.A;
			if (Down(Special)) pad.Buttons |= PadButton.B;
			if (Down(Jump)) pad.Buttons |= PadButton.X;
			if (Down(Grab)) pad.Buttons |= PadButton.Z;
			if (Down(Shield))
			{
				// A key is all or nothing, so a keyboard shield is a hard shield. Light
				// shield needs an analog trigger and is simply not reachable here; the
				// substitute is listed in PARITY.md.
				pad.Buttons |= PadButton.L;
				pad.TriggerL = MeleePad.TriggerMax;
			}
			return pad;
		}

		private static bool KeyHeld(TriggersSet t, string trigger)
		{
			if (t?.KeyStatus == null || !t.KeyStatus.TryGetValue(trigger, out bool held) || !held)
				return false;
			return !(t.LatestInputMode.TryGetValue(trigger, out InputMode m) && (m == InputMode.XBoxGamepad || m == InputMode.XBoxGamepadUI));
		}

		/// <summary>
		/// The keybind is held: through Terraria's triggers when the keyboard profile binds it, else (no key bound, the
		/// state the user's profile was found in) through its default key, read straight from the keyboard.
		/// </summary>
		private static bool Down(ModKeybind k)
		{
			if (k == null)
				return false;
			if (k.Current)
				return true;
			List<string> assigned;
			try
			{
				assigned = k.GetAssignedKeys(InputMode.Keyboard);
			}
			catch (Exception)
			{
				return false;
			}
			if (assigned != null && assigned.Count > 0)
				return false;
			if (!_defaults.TryGetValue(k, out var d))
				return false;
			Keys key = d.Key;
			if (_fallbackLogged.Add(k))
				ModContent.GetInstance<MeleeTerraria>()?.Logger.Info(
					$"[input] keybind {d.Name} has no key in the keyboard profile; using its default key {key} " +
					"(set it in Settings > Controls to change it)");
			return Main.keyState.IsKeyDown(key);
		}

		/// <summary>
		/// "Log Controller Input" on: one client.log line each time the pad changes (a button, a stick past 8 units, a
		/// trigger past 14), at most 10 lines a second. For the user's controller test; off by default.
		/// </summary>
		private static void LogPad(in MeleePad pad)
		{
			var cfg = ModContent.GetInstance<EngineConfig>();
			if (cfg == null || !cfg.LogControllerInput)
				return;
			MeleePad o = _lastLoggedPad;
			bool changed = pad.Buttons != o.Buttons
			               || Math.Abs(pad.StickX - o.StickX) >= 8 || Math.Abs(pad.StickY - o.StickY) >= 8
			               || Math.Abs(pad.CStickX - o.CStickX) >= 8 || Math.Abs(pad.CStickY - o.CStickY) >= 8
			               || Math.Abs(pad.TriggerL - o.TriggerL) >= 14 || Math.Abs(pad.TriggerR - o.TriggerR) >= 14;
			if (!changed)
				return;
			uint now = Main.GameUpdateCount;
			if (now - _logWindowTick >= 60)
			{
				_logWindowTick = now;
				_logLinesInWindow = 0;
			}
			if (_logLinesInWindow >= 10)
				return;
			_logLinesInWindow++;
			_lastLoggedPad = pad;
			ModContent.GetInstance<MeleeTerraria>()?.Logger.Info(
				$"[input] pad: {Describe(pad)} | controller {(LastControllerIndex < 0 ? "none" : LastControllerIndex.ToString())} " +
				$"via {MeleeGamepads.Describe(MeleeGamepads.Route)}");
		}

		/// <summary>The raw pad in one line, for the log: buttons, stick, C-stick, triggers.</summary>
		public static string Describe(in MeleePad p)
		{
			string b = p.Buttons == PadButton.None ? "-" : p.Buttons.ToString().Replace(", ", "+");
			return $"buttons {b} stick ({p.StickX},{p.StickY}) c ({p.CStickX},{p.CStickY}) L {p.TriggerL} R {p.TriggerR}";
		}

		/// <summary>A human-readable summary, for the in-game help and for the journal.</summary>
		public static string Describe() =>
			$"Controller ({CurrentButtonMap()}; left stick = stick, right stick = C-stick, D-pad, LT/RT = analog L/R)  |  " +
			"Keyboard: X = A, Z = B, Space = jump, LeftControl = shield, Tab = Z, LeftShift = tilt, IJKL = C-stick";
	}
}
