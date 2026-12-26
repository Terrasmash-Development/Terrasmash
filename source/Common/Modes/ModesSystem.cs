// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameInput;
using Terraria.ModLoader;
using Terraria.UI;
using MeleeTerraria.Common.Configs;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.Multiplayer;
using MeleeTerraria.Common.Players;
using MeleeTerraria.Common.Terrasmash;

namespace MeleeTerraria.Common.Modes
{
	/// <summary>
	/// The damage modes' Terraria side (docs/DAMAGE_MODES.md, "Implementacion" and "Intento 2"): the PlaceArenaAnchor keybind (G,
	/// rebindable), the read of the engine's match numbers after every step (EngineDriver.AfterStep, a public event: no edit of
	/// the driver), the link with the character select screen, and the 16:9 view with black bars: while an arena anchor is placed,
	/// and while Terrasmash's shared camera is on (g52) on any window that is not already that frame.
	///
	/// The select screen (Common/UI/Css, another piece) is linked BY NAME (SelectScreenLink), on purpose: this piece must keep
	/// compiling and working when the screen is not in the build. When it is: its event FighterRecreateRequested (hook 9 of
	/// docs/CSS_MATCH_START.md: every Start is a new match) calls <see cref="MeleeModes.RequestRecreate"/>, and its flag
	/// ScreenOpen keeps key G quiet while the screen is up.
	/// </summary>
	public class ModesSystem : ModSystem
	{
		/// <summary>The twelfth Melee key (docs/DAMAGE_MODES.md section 10). Default G: free in Terraria's desktop defaults.</summary>
		public static ModKeybind PlaceArenaAnchor;
		public const Keys DefaultAnchorKey = Keys.G;
		/// <summary>The keybind's name (Settings > Controls lists it as "Place arena anchor").</summary>
		public const string PlaceArenaAnchorName = "PlaceArenaAnchor";

		/// <summary>
		/// The dedicated Fast anchor key (Settings > Controls, "Fast anchor"). Always places or removes the arena, whatever
		/// Main menu button behavior says, and whatever "Enable keyboard controls for Melee fighter" says. Insert is free:
		/// not a Terraria desktop default in the keydefaults list, not one of this mod's keys, not a fighter key.
		/// </summary>
		public static ModKeybind FastAnchor;
		public const Keys DefaultFastAnchorKey = Keys.Insert;
		public const string FastAnchorName = "FastAnchor";

		/// <summary>True while the character select screen is up (including the frames after Start or BACK while its buttons are
		/// still held). False when the screen is not in this build.</summary>
		public static bool SelectScreenOpen => SelectScreenLink.IsOpen;

		/// <summary>True once the select screen's event reaches <see cref="MeleeModes.RequestRecreate"/> (hook 9 is wired).</summary>
		public static bool SelectScreenLinked => SelectScreenLink.Linked;

		public override void Load()
		{
			PlaceArenaAnchor = KeybindLoader.RegisterKeybind(Mod, PlaceArenaAnchorName, DefaultAnchorKey);
			FastAnchor = KeybindLoader.RegisterKeybind(Mod, FastAnchorName, DefaultFastAnchorKey);
			MeleeModes.Log = m => Mod.Logger.Info(m);
			EngineDriver.AfterStep += MeleeModes.OnAfterStep;
			Mod.Logger.Info("[modes] " + SelectScreenLink.Link(typeof(ModesSystem).Assembly, why =>
			{
				Mod.Logger.Info("[modes] the select screen asked for a new match: " + why);
				MeleeModes.RequestRecreate();
			}));
		}

		public override void Unload()
		{
			EngineDriver.AfterStep -= MeleeModes.OnAfterStep;
			SelectScreenLink.Unlink();
			MeleeModes.Log = _ => { };
			PlaceArenaAnchor = null;
			FastAnchor = null;
		}

		public override void OnWorldLoad() => MeleeModes.ResetForWorld();

		public override void OnWorldUnload() => MeleeModes.ResetForWorld();

		/// <summary>The bars go UNDER every interface layer (index 0): the HUD and the menus stay visible on top of them.</summary>
		public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
		{
			layers.Insert(0, new LegacyGameInterfaceLayer("MeleeTerraria: Arena 16:9 bars", DrawBars, InterfaceScaleType.None));
			if (Main.dedServ || string.IsNullOrEmpty(Engine.EngineDriver.ScreenNotice))
				return;
			int index = layers.FindIndex(l => l.Name == "Vanilla: Mouse Text");
			var notice = new LegacyGameInterfaceLayer("MeleeTerraria: Engine notice", DrawEngineNotice, InterfaceScaleType.UI);
			if (index >= 0)
				layers.Insert(index, notice);
			else
				layers.Add(notice);
		}

		/// <summary>The re-entry failure, on the screen (not the chat). The batch is the one the interface layer already began.</summary>
		private static bool DrawEngineNotice()
		{
			string text = Engine.EngineDriver.ScreenNotice;
			if (string.IsNullOrEmpty(text))
				return true;
			try
			{
				Utils.DrawBorderString(Main.spriteBatch, text, new Vector2(Main.screenWidth / 2f, 96f), Color.White, 1f, 0.5f, 0f);
			}
			catch (Exception) { }
			return true;
		}

		/// <summary>
		/// The game area the engine's camera is made for: the viewport contract's content rectangle (agent:g6-camera-viewport: 16:9 by
		/// default or 4:3, CameraConfig.Aspect; the same one the camera, the HUD and the magnifier use). Everything outside it is black
		/// while Melee's camera owns the view.
		/// </summary>
		public static PixelRect Viewport()
			=> global::MeleeTerraria.Common.Camera.MeleeCameraSystem.ContentRectFor(Main.screenWidth, Main.screenHeight);

		/// <summary>True when the bars are drawn this frame. The anchor and the camera-limit flag ask for the margin only when
		/// no contract is published, the contract's camera owns the view, or the screen size differs from that contract's back
		/// buffer (WidescreenSystem can leave those apart for a few ticks). Terrasmash's shared frame and its crop still ask while
		/// the camera frame is inactive (g52). Main.hideUI is not a condition: these bars are the picture, not the HUD (the HUD
		/// layers check hideUI themselves). A 16:9 window leaves no margin (R22's 4:3 screen fills only when that aspect is the
		/// one being played).</summary>
		public static bool BarsWanted()
		{
			if (Main.gameMenu || !EngineConfig.Enabled)
				return false;
			var contract = global::MeleeTerraria.Common.Camera.ViewportContract.Current;
			bool published = global::MeleeTerraria.Common.Camera.ViewportContract.Published;
			int w = Main.screenWidth, h = Main.screenHeight;
			PixelRect screen = global::MeleeTerraria.Common.Camera.MeleeCameraSystem.ContentRectFor(w, h);
			return global::MeleeTerraria.Common.Camera.ViewportMath.BarsWanted(
				published, contract.Bars, contract.Active, contract.BackBufferWidth, contract.BackBufferHeight,
				MeleeModes.AnchorActive, global::MeleeTerraria.Common.Camera.CameraLimitSystem.Active,
				global::MeleeTerraria.Common.Camera.MeleeCameraSystem.TerrasmashSharedFrame, contract.CropToContent,
				w, h, screen);
		}

		private static bool DrawBars()
		{
			if (!BarsWanted())
				return true;
			PixelRect v = Viewport();
			int w = Main.screenWidth, h = Main.screenHeight;
			Texture2D px = Terraria.GameContent.TextureAssets.MagicPixel.Value;
			Fill(px, 0, 0, w, v.Y);                                // letterbox: top
			Fill(px, 0, v.Y + v.Height, w, h - (v.Y + v.Height));  //            bottom
			Fill(px, 0, v.Y, v.X, v.Height);                       // pillarbox:  left
			Fill(px, v.X + v.Width, v.Y, w - (v.X + v.Width), v.Height); //       right
			return true;
		}

		private static void Fill(Texture2D px, int x, int y, int w, int h)
		{
			if (w > 0 && h > 0)
				Main.spriteBatch.Draw(px, new Rectangle(x, y, w, h), Color.Black);
		}
	}

	/// <summary>How the PlaceArenaAnchor keybind stands in the keyboard profile, as far as this session has seen it.</summary>
	public enum AnchorKeyState
	{
		/// <summary>The profile gives the keybind at least one key: its press is ModKeybind.JustPressed, nothing else.</summary>
		Assigned,
		/// <summary>The keybind HAD a key earlier in this session and now has none: the user removed it on purpose. G does nothing.</summary>
		Removed,
		/// <summary>No key, and none was seen in this session (the state the user's profile is found in: tModLoader gives a new
		/// keybind no key in an existing profile, and does not save an unbound key, so a key removed in an earlier session looks
		/// the same). The default key G is read straight from the keyboard unless ModesConfig.AnchorKeyFallback is off.</summary>
		NeverAssigned,
	}

	/// <summary>
	/// Key G, the Fast anchor key, the controller's Select, and what the host does with the engine's verdicts. They do nothing
	/// in a menu, on the character or stage select, on results, or while a question is open, or while Terraria owns the player
	/// (death, mount, rope, bed, hook), and Select never goes into the Melee pad (Back is unmapped). G and a Select tap follow
	/// Main menu button behavior (the default opens the Terrasmash pause menu, Terrasmash.PauseMenuSystem; Main menu asks first,
	/// R13, Terrasmash.AnchorFlowSystem). The Fast anchor key and holding Select place or remove at once. One frame toggles once.
	/// With Pause menu, a Select tap on the controller of a local human P2-P4 opens the pause menu for that port (only that
	/// controller drives it). A KO is the engine's; the host only reacts to what mtb_read_slot_match says.
	/// </summary>
	public class ModesPlayer : ModPlayer
	{
		private bool _gWasDown, _fastWasDown, _fallbackLogged, _removedLogged, _fastFallbackLogged, _fastRemovedLogged, _koSaid, _matchOverPending, _pendingSaid;
		private Terrasmash.SelectHold _selectHold;
		/// <summary>The Select of the local humans P2-P4, by engine slot (pause-menu: a tap opens the pause menu for that port).</summary>
		private readonly Terrasmash.SelectHold[] _otherSelect = new Terrasmash.SelectHold[4];

		public override void ProcessTriggers(TriggersSet triggersSet)
		{
			if (Player.whoAmI != Main.myPlayer)
				return;
			// Edges update even when the press is then ignored, so a held button cannot leak out of a menu.
			bool g = PlaceArenaAnchorPressed();
			bool dedicated = FastAnchorPressed();
			Terrasmash.SelectEdge select = ReadSelect();
			var option = ControlsConfig.Get?.MainMenuButton ?? MainMenuButtonDefaults.Default;
			Terrasmash.AnchorDecision decision = Terrasmash.AnchorChord.Resolve(option, g, dedicated, select);
			int otherPort = -1, otherPad = -1;
			bool otherTap = ReadOtherSelects(option == MainMenuButtonBehavior.PauseMenu, ref otherPort, ref otherPad);
			if (!decision.Fast && !decision.Menu && !decision.Pause && !otherTap)
				return;
			var mp = Player.GetModPlayer<MeleePlayer>();
			if (Terrasmash.AnchorFlowSystem.BlocksAnchorButton() || mp.HostOwnsMovement || !mp.MeleeModeActive || !EngineConfig.Enabled)
				return;
			Vector2 feet = new(Player.position.X + Player.width * 0.5f, Player.position.Y + Player.height);
			bool toggled = false;
			void Fast()
			{
				Act(feet, forceFast: true, ref toggled);
			}
			void Menu()
			{
				Act(feet, forceFast: false, ref toggled);
			}
			void Pause()
			{
				// G is the keyboard's (P1); a Select tap is P1's controller. When the pause menu cannot open (not single player, Ready /
				// GO), the button keeps Main menu's old answer (which places or removes at once when the screens cannot open either).
				int pad = select == Terrasmash.SelectEdge.Tap ? LocalPad() : -1;
				if (!Terrasmash.PauseMenuSystem.Open(0, pad, keyboard: true, g ? "key G" : "Select tap"))
					Act(feet, forceFast: false, ref toggled);
			}
			Terrasmash.AnchorChord.Apply(decision, Fast, Menu, Pause);
			if (otherTap && !decision.Pause && !Terrasmash.PauseMenuSystem.Busy)
				Terrasmash.PauseMenuSystem.Open(otherPort, otherPad, keyboard: false, $"P{otherPort + 1} Select tap");
		}

		/// <summary>The pause menu's "Fast anchor": the Fast anchor key's path (place at the feet, or remove the anchor placed).</summary>
		internal static void FastAnchorFromPauseMenu(Player p)
		{
			if (p == null || !p.active || p.dead)
				return;
			var self = p.GetModPlayer<ModesPlayer>();
			Vector2 feet = new(p.position.X + p.width * 0.5f, p.position.Y + p.height);
			bool toggled = false;
			self.Act(feet, forceFast: true, ref toggled);
		}

		/// <summary>The local fighter's controller (port 0), -1 for keyboard only.</summary>
		private static int LocalPad() => MeleeMatchSetup.ResolveLocalPad(MeleeMatchSetup.Current, MeleeControls.PreferredControllerIndex);

		/// <summary>
		/// pause-menu: a Select tap on the controller of a local human P2-P4 (the controller LocalPads reads for that engine slot; never
		/// P1's). Holding it does nothing (the anchor hold stays P1's). <paramref name="pauseMenu"/> false (another option): nothing,
		/// as before (another port's Select is a second player's). Edges update every frame, so a held button cannot leak in later.
		/// </summary>
		private bool ReadOtherSelects(bool pauseMenu, ref int port, ref int pad)
		{
			Engine.EngineSession s = Engine.EngineDriver.Session;
			bool usable = pauseMenu && s != null && Main.hasFocus && !Main.drawingPlayerChat && !Main.editSign && !Main.editChest && !Main.blockInput;
			int local = usable ? LocalPad() : -1;
			bool tapped = false;
			for (int slot = 1; slot < _otherSelect.Length; slot++)
			{
				if (!usable)
				{
					_otherSelect[slot].Cancel();
					continue;
				}
				int k = s.IsHuman(slot) ? Engine.LocalPads.ControllerOfSlot(slot) : -1;
				bool down = k >= 0 && k != local && MeleeGamepads.IsConnected(k) && MeleeGamepads.Get(k).Unmapped().Held(GamepadButtons.Back);
				if (_otherSelect[slot].Step(down) == Terrasmash.SelectEdge.Tap && !tapped)
				{
					int p = Engine.CpuDummies.PortOfSlot(slot);
					if (p > 0)
					{
						tapped = true;
						port = p;
						pad = k;
					}
				}
			}
			return tapped;
		}

		/// <summary>The same path as key G. A second place/remove in this frame is dropped (G and the dedicated key together toggle once).</summary>
		private void Act(Vector2 feet, bool forceFast, ref bool toggled)
		{
			Terrasmash.KeyGAction action = Terrasmash.AnchorFlowSystem.OnKeyG(Player, feet, forceFast);
			if (action != Terrasmash.KeyGAction.PlaceAnchorNow && action != Terrasmash.KeyGAction.RemoveAnchorNow)
				return;
			if (toggled)
				return;
			// G, Insert, Select held and the pause menu's Fast anchor share this call. The creation stays on these feet.
			bool on = MeleeModes.ToggleAnchor(feet);
			toggled = true;
			string select = AnchorSelectName();
			Mod.Logger.Info(on
				? $"[modes] Arena anchor placed: Smash rules (stocks, blast zones) centred on this spot. Press G, Fast anchor, or {select} again to remove it."
				: "[modes] Arena anchor removed: back to stamina (HP).");
		}

		/// <summary>The layout's name for the controller's Select (Nintendo minus, otherwise BACK).</summary>
		private static string AnchorSelectName()
		{
			ButtonMap map = ModContent.GetInstance<EngineConfig>()?.GetButtonMap() ?? ButtonMap.Default;
			return MenuButtonHints.AnchorSelect(map);
		}

		/// <summary>
		/// Select on the local fighter's pad only (port 0, the pad MeleeControls reads). Another port is a second player.
		/// Keyboard-only port 0 has no Select; G and the Fast anchor key still work. Read from the controller's own buttons: the Melee map
		/// leaves Back as None, and a saved mapping has none. Holding it for half a second places the anchor; a shorter press follows the option.
		/// A lost window or a text box cancels the gesture, so it is not a tap.
		/// </summary>
		private Terrasmash.SelectEdge ReadSelect()
		{
			if (!Main.hasFocus || Main.drawingPlayerChat || Main.editSign || Main.editChest || Main.blockInput)
			{
				_selectHold.Cancel();
				return Terrasmash.SelectEdge.None;
			}
			MeleeGamepads.Poll(Main.GameUpdateCount);
			int local = MeleeMatchSetup.ResolveLocalPad(MeleeMatchSetup.Current, MeleeControls.PreferredControllerIndex);
			bool down = AnchorSelect.Counts(local, local) && MeleeGamepads.IsConnected(local)
			            && MeleeGamepads.Get(local).Unmapped().Held(GamepadButtons.Back);
			return _selectHold.Step(down);
		}

		private static bool _keyWasAssigned, _fastWasAssigned;

		/// <summary>
		/// Where the keybind stands in the keyboard profile. Positive evidence only: "removed" is a key that was there earlier in
		/// this session and is gone now. Nothing is inferred from the profile's table: tModLoader does not save an unbound key
		/// (the user's own input profiles.json has no entry for Throw, nor for any MeleeTerraria key), so after a restart a
		/// removed key and a never-assigned one cannot be told apart. ModesConfig.AnchorKeyFallback is the lasting switch for that.
		/// Each keybind keeps its own "seen" flag: G being assigned must not look like the Fast anchor key was removed.
		/// </summary>
		public static AnchorKeyState KeyState(ModKeybind k) => KeySeen(k, ref _keyWasAssigned);

		private static AnchorKeyState KeySeen(ModKeybind k, ref bool wasAssigned)
		{
			try
			{
				List<string> assigned = k.GetAssignedKeys(InputMode.Keyboard);
				if (assigned != null && assigned.Count > 0)
				{
					wasAssigned = true;
					return AnchorKeyState.Assigned;
				}
				return wasAssigned ? AnchorKeyState.Removed : AnchorKeyState.NeverAssigned;
			}
			catch (Exception)
			{
				// Cannot tell: trust the keybind alone (a removed key must never come back by itself).
				return AnchorKeyState.Assigned;
			}
		}

		/// <summary>The keybind's press edge; with no key in the keyboard profile (and the fallback option on), its default key G read
		/// straight from the keyboard. A key the user removed in this session is not read.</summary>
		private bool PlaceArenaAnchorPressed()
		{
			ModKeybind k = ModesSystem.PlaceArenaAnchor;
			if (k == null)
				return false;
			if (k.JustPressed)
				return true;
			AnchorKeyState state = KeyState(k);
			if (state == AnchorKeyState.Removed)
			{
				if (!_removedLogged)
				{
					_removedLogged = true;
					Mod.Logger.Info("[modes] keybind PlaceArenaAnchor has no key (removed in Settings > Controls): G does nothing");
				}
				_gWasDown = false;
				return false;
			}
			if (state == AnchorKeyState.Assigned || ModContent.GetInstance<ModesConfig>()?.AnchorKeyFallback == false)
				return false;
			if (!_fallbackLogged)
			{
				_fallbackLogged = true;
				Mod.Logger.Info($"[modes] keybind PlaceArenaAnchor has no key in the keyboard profile; using its default key " +
				                $"{ModesSystem.DefaultAnchorKey} (set it in Settings > Controls to change it, or turn off the option in Mod Config > Damage Modes)");
			}
			bool down = Main.hasFocus && !Main.drawingPlayerChat && !Main.editSign && !Main.editChest && !Main.blockInput
			            && Main.keyState.IsKeyDown(ModesSystem.DefaultAnchorKey);
			bool edge = down && !_gWasDown;
			_gWasDown = down;
			return edge;
		}

		/// <summary>The Fast anchor key's press edge. Same fallback as G, on Insert, and it is not a fighter key.</summary>
		private bool FastAnchorPressed()
		{
			ModKeybind k = ModesSystem.FastAnchor;
			if (k == null)
				return false;
			if (k.JustPressed)
				return true;
			AnchorKeyState state = KeySeen(k, ref _fastWasAssigned);
			if (state == AnchorKeyState.Removed)
			{
				if (!_fastRemovedLogged)
				{
					_fastRemovedLogged = true;
					Mod.Logger.Info("[modes] keybind FastAnchor has no key (removed in Settings > Controls): the Fast anchor key does nothing");
				}
				_fastWasDown = false;
				return false;
			}
			if (state == AnchorKeyState.Assigned || ModContent.GetInstance<ModesConfig>()?.AnchorKeyFallback == false)
				return false;
			if (!_fastFallbackLogged)
			{
				_fastFallbackLogged = true;
				Mod.Logger.Info($"[modes] keybind FastAnchor has no key in the keyboard profile; using its default key " +
				                $"{ModesSystem.DefaultFastAnchorKey} (set it in Settings > Controls to change it, or turn off the option in Mod Config > Damage Modes)");
			}
			bool down = Main.hasFocus && !Main.drawingPlayerChat && !Main.editSign && !Main.editChest && !Main.blockInput
			            && Main.keyState.IsKeyDown(ModesSystem.DefaultFastAnchorKey);
			bool edge = down && !_fastWasDown;
			_fastWasDown = down;
			return edge;
		}

		/// <summary>A new Terraria life is a new Melee life: the next creation does not give the dead life back.</summary>
		public override void OnRespawn()
		{
			if (Player.whoAmI == Main.myPlayer)
				MeleeModes.NoteNewLife();
		}

		public override void PostUpdate()
		{
			if (Player.whoAmI != Main.myPlayer)
				return;
			if (MeleeModes.JustPercentKO)
				Mod.Logger.Info($"[modes] KO at {MeleeModes.Threshold}%: back on the respawn platform at 0%");
			if (MeleeModes.JustSubKO)
				Mod.Logger.Info($"[modes] Nana KO at {MeleeModes.Threshold}%: back on the respawn platform at 0%");
			// The anchor waits for a fighter creation that the engine driver makes (hook H2 of the doc). If none came, log it
			// once (client.log). The chat stays quiet.
			if (MeleeModes.RecreatePendingTicks > 90 && !_pendingSaid)
			{
				_pendingSaid = true;
				Mod.Logger.Info("[modes] The new rules apply at the next fighter creation (pick a fighter with " + global::MeleeTerraria.Common.Systems.CharacterSelectSystem.DefaultToggleKey + ").");
			}
			if (MeleeModes.RecreatePendingTicks == 0)
				_pendingSaid = false;
			if (MeleeModes.JustEliminated && !_koSaid)
			{
				_koSaid = true;
				if (MeleeModes.AnchorActive)
				{
					// An arena match is over: the last stock gone (Smash), or Melee's STAMINA on the anchor KO'd (one life:
					// HP at 0 or a blast zone). Play-test round M2/M3: the match ends (Common/Terrasmash MatchOver: back to
					// the spawn point, Final Destination and the anchor go, Terrasmash again). Never Terraria's death:
					// KillMe drops coins / items and deletes a hardcore character.
					// agent:fable-p2 (local multiplayer): with another local human still in, Melee's FFA goes on without the
					// eliminated player; CpuDummySystem's referee ends it when one fighter is left.
					// g16: in the boss rush the director referees (lives, the 3 s respawn, the defeat): never a match end from here.
					_matchOverPending = Terrasmash.TerrasmashSystem.Mode != Terrasmash.TerrasmashMode.Terrasmash
						&& Terrasmash.TerrasmashSystem.Plan?.Teams != true && !Engine.CpuDummySystem.HumansFighting
						&& Terrasmash.TerrasmashSystem.Mode != Terrasmash.TerrasmashMode.BossRush;
				}
				else if (MeleeModes.Slot0.FlagsB2 != 0)
				{
					// Stamina at 0: the engine's collapse; no refill, no respawn, no select panel (section 3).
					// Terrasmash (Common/Terrasmash) answers this KO with its own instant respawn and its own notice.
					if (!Terrasmash.TerrasmashSystem.HandlesStaminaKO)
						Mod.Logger.Info("[modes] KO: out of HP (stamina). Press G or " + AnchorSelectName() + " for an arena match.");
				}
			}
			if (!MeleeModes.JustEliminated && MeleeModes.HasSlot0 && MeleeModes.Slot0.PlayerState != MeleeModesNative.StateEliminated)
				_koSaid = false;
			if (_matchOverPending && !Player.dead)
			{
				_matchOverPending = false;
				bool hp = MeleeModes.Slot0.FlagsB2 != 0;
				Terrasmash.TerrasmashSystem.MatchOver(Player, hp ? "GAME! Out of HP." : "GAME! No stocks left.",
					hp ? "the stamina KO ended the match" : "no stocks left");
			}
		}
	}
}
