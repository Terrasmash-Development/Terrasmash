// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;
using Terraria.UI;
using MeleeTerraria.Common.Camera;
using MeleeTerraria.Common.Combat;
using MeleeTerraria.Common.Configs;
using MeleeTerraria.Common.Debug;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.UI.Prompts;

namespace MeleeTerraria.Common.Mechanisms
{
	/// <summary>
	/// traps-switches (DISENO_SOL_TRAMPAS_INTERRUPTORES_20261023.md): Melee fighters and Terraria's wiring, in every mode where the engine moves
	/// fighters over Terraria's tiles (free Terrasmash and the anchor modes on that terrain alike: the collision is always built from the tiles).
	///
	/// LEVERS, SWITCHES, TIMERS, DETONATORS. Every local human P1-P4 presses the LEFT face button of their own controller (Xbox X, PlayStation
	/// Square, Switch Y; Y on a GameCube pad; P1's keyboard jump key) to toggle the one mechanism <see cref="MechanismGeometry.Find"/> picks around
	/// THAT fighter's feet. The decision is taken on the controller sample, before GamepadMapping.ToMeleePad (MeleeControls for P1, LocalPads for
	/// P2-P4), so the layout and the other jump button are untouched; <see cref="MechanismPressRule"/> says when a press belongs to a mechanism.
	/// The toggle is Terraria's own clicked-switch branch (Player.TileInteractionsUse): Wiring.HitSwitch, then message 59 (MessageID.HitSwitch) so
	/// a server and the other clients run it too. TerrariaLockout's general block of Terraria's tile interaction stays; wired teleporters keep
	/// their lockout. CPUs never press. One decision per port per tick; the engine never re-simulates a Terraria tick, so a press is applied once.
	///
	/// PRESSURE PLATES. P1's own Collision.SwitchTiles call gets the fighter's previous body as oldPosition (<see cref="PlateRules.SubstituteOld"/>);
	/// P2-P4 (human or CPU) get one Collision.SwitchTiles call per live body with their own history, objType 1, and their weighted plates through
	/// PressurePlateHelper's own occupancy table (reserved occupant ids, single player only). Nothing is added to Main.player. Nana (the Ice
	/// Climbers' sub-fighter) steps with her own body, history and occupant; the press stays the leader's, once. P2-P4 keep their plates when P1
	/// is the Terrarian.
	///
	/// THE PROMPT. One line over each mechanism some human can toggle now, naming only a source that can actually toggle (no Space while the
	/// keyboard fighter is off). Pictures use the atlas; Button icons Off prints Y / Square / X for the device, and the keyboard's real key.
	/// The line is a Game-scale layer so it stays on the mechanism (the world's zoom matrix, sub-pixel shift included). WorldPromptScale
	/// divides that zoom out and applies the UI scale, so the line stays a HUD size while the camera zooms during a match.
	///
	/// ROUND 2. UpdateUI closes the previous frame: a slot whose Decide did not run (CSS, stage select, the start lock, the pause, any earlier
	/// return) arms a release barrier, and a press already consumed stays consumed. The keyboard and the left button are separate presses. A pad
	/// that leaves or returns bumps a connection generation inside the device key, so the same index still has to be released.
	/// </summary>
	public sealed class MechanismSystem : ModSystem
	{
		private const int Slots = FighterStepHistory.Slots;

		private static readonly PressSources _press = new();
		private static readonly SkipWatch _watch = new();
		private static readonly PadConnection _pads = new();
		private static readonly MechanismTarget[] _targets = new MechanismTarget[Slots];
		private static readonly uint[] _decidedTick = { uint.MaxValue, uint.MaxValue, uint.MaxValue, uint.MaxValue };
		private static readonly PressSources.Result[] _filter = new PressSources.Result[Slots];
		private static readonly int[] _deviceKey = { int.MinValue, int.MinValue, int.MinValue, int.MinValue };
		private static readonly int[] _promptIndex = { -1, -1, -1, -1 };
		private static readonly FighterStepHistory _steps = new();
		private static readonly FighterStepHistory _partnerSteps = new();
		private static readonly bool[] _weightedHeld = new bool[Slots];
		private static readonly bool[] _partnerWeighted = new bool[Slots];
		private static readonly TileGrid _grid = new();
		private static readonly PlateGrid _plates = new();
		private static readonly Occupancy _occupancy = new();
		private static EngineSession _platesSession;

		private static LocalizedText _activate, _onOff, _port;

		/// <summary>Toggles applied since the mod loaded (log and lab).</summary>
		public static int Toggles, PlateCalls;

		public static bool Enabled => ModContent.GetInstance<ControlsConfig>()?.FighterSwitches ?? true;

		public override void Load()
		{
			_activate = Mod.GetLocalization("Mechanisms.Activate", () => "Activate");
			_onOff = Mod.GetLocalization("Mechanisms.OnOff", () => "On/Off");
			_port = Mod.GetLocalization("Mechanisms.Port", () => "P{0}");
			On_Collision.SwitchTiles_Entity_Vector2_int_int_Vector2_int += SwitchTilesDetour;
		}

		public override void Unload()
		{
			ResetAll();
			_activate = _onOff = _port = null;
		}

		public override void OnWorldLoad() => ResetAll();

		public override void OnWorldUnload() => ResetAll();

		private static void ResetAll()
		{
			_press.Reset();
			_watch.Reset();
			_pads.Reset();
			for (int i = 0; i < Slots; i++)
			{
				_targets[i] = default;
				_decidedTick[i] = uint.MaxValue;
				_filter[i] = default;
				_deviceKey[i] = int.MinValue;
				_promptIndex[i] = -1;
				_weightedHeld[i] = false;
				_partnerWeighted[i] = false;
			}
			_steps.ForgetAll();
			_partnerSteps.ForgetAll();
			_platesSession = null;
			Array.Fill(_guids, null);
		}

		// ================================================================ the press

		/// <summary>The physical left face button of controller <paramref name="index"/>, by the family the device says it is.</summary>
		public static GamepadButtons LeftButtonOf(int index) => MechanismButtons.Physical(DeviceFamily(index));

		/// <summary>
		/// What identifies "the same controller with the same meaning of its left button": index, family, the map's X and Y, and the connection
		/// generation. A pad that leaves and returns on the same index still changes the key, so the next press has to be a new one.
		/// </summary>
		public static int DeviceKey(int index, in ButtonMap map)
		{
			ObservePads();
			return DeviceIdentity.Pack(index, (int)DeviceFamily(index), (int)map.XboxX, (int)map.XboxY, _pads.Generation(index));
		}

		/// <summary>
		/// One port this tick (slot 0 = P1, 1..3 = the local humans). The pad's left button and, on slot 0, the keyboard's jump are separate
		/// presses: each is taken out of its own source only while that source's press belongs to a mechanism. A new press with a mechanism in
		/// reach toggles it once, even when both sources edge together. Asked again in the same tick, it answers the same.
		/// </summary>
		public static PressSources.Result Decide(int slot, bool padHeld, bool keyHeld, int deviceKey, int controllerIndex)
		{
			if ((uint)slot >= Slots)
				return default;
			_watch.SawDecide(slot);
			uint now = Main.GameUpdateCount;
			if (_decidedTick[slot] == now)
				return _filter[slot];
			_decidedTick[slot] = now;
			_promptIndex[slot] = controllerIndex;
			bool deviceChanged = false;
			if (deviceKey != _deviceKey[slot])
			{
				deviceChanged = _deviceKey[slot] != int.MinValue;
				_deviceKey[slot] = deviceKey;
			}
			bool blocked = Blocked(slot, out Vector2 feet);
			MechanismTarget t = blocked || float.IsNaN(feet.X) ? default : MechanismGeometry.Find(_grid, feet.X, feet.Y);
			_targets[slot] = t;
			PressSources.Result v = _press.Step(slot, padHeld, slot == 0 ? keyHeld : false, t.Valid, blocked, deviceChanged);
			if (v.Activate)
				Activate(slot, in t); // one toggle for the port; Nana never presses
			_filter[slot] = v;
			return v;
		}

		/// <summary>
		/// The start of a frame, including pause, CSS, stage select and the start lock (UpdateUI runs before the player update and while
		/// those screens skip it). A slot that did not Decide since the previous close was skipped: only a new press after a release can toggle.
		/// </summary>
		public override void UpdateUI(GameTime gameTime)
		{
			if (Main.dedServ)
				return;
			_watch.CloseFrame(_press); // ma-close
			ObservePads();
		}

		/// <summary>Menus, the pause, the select screens, no focus, the lab, a fighter without a body (KO, respawn): no press, no prompt.</summary>
		private static bool UiBlocked()
			=> !Enabled || Main.gameMenu || Main.gamePaused || Main.ingameOptionsWindow || Main.inFancyUI || Main.playerInventory
			   || Main.drawingPlayerChat || Main.editSign || Main.editChest || Main.blockInput || !Main.hasFocus || !MeleeGamepads.LastPollFocused
			   || LabScript.Driving || !LabSystem.AcceptsRealInput || MeleeCursorSystem.Active
			   || UI.Css.CssSystem.IsOpen || UI.Css.CssMatchStart.InputLocked || Systems.CharacterSelectSystem.IsOpen
			   || Terrasmash.StageSelectSystem.IsOpen || Terrasmash.PauseMenuSystem.IsOpen || UI.Results.ResultsSystem.Active;

		private static bool Blocked(int slot, out Vector2 feet)
		{
			feet = new Vector2(float.NaN, float.NaN);
			Player p = Main.LocalPlayer;
			EngineSession s = EngineDriver.Session;
			// Active is P1's fighter. CompanionsOnly is the session still stepping P2-P4 after P1 became the Terrarian.
			bool p1Fighter = p != null && EngineDriver.Active(p);
			bool companions = EngineDriver.CompanionsOnly;
			bool sessionReady = s?.Mesh != null && (p1Fighter || companions);
			if (slot == 0)
			{
				bool bodyless = s == null || p == null || p.dead || DummyBody.Bodyless(in s.State);
				if (PortGate.PressBlocked(0, UiBlocked(), sessionReady, p1Fighter, true, bodyless))
					return true;
				feet = EngineDriver.TargetFeet;
				return float.IsNaN(feet.X);
			}
			bool human = s != null && s.IsHuman(slot);
			bool slotBodyless = s == null || DummyBody.Bodyless(in s.OtherStates[slot]);
			if (PortGate.PressBlocked(slot, UiBlocked(), sessionReady, p1Fighter, human, slotBodyless)) // ma-port
				return true;   // CPUs never press; a human being respawned does not either. P1's fighter is not consulted.
			feet = FeetOf(s, slot);
			return float.IsNaN(feet.X);
		}

		private static Vector2 FeetOf(EngineSession s, int slot)
		{
			ref MtbFighterState st = ref slot == 0 ? ref s.State : ref s.OtherStates[slot];
			return new Vector2(TileCollision.UnitsToPxX(st.PosX, s.Mesh.OriginPxX), TileCollision.UnitsToPxY(st.PosY, s.Mesh.OriginPxY));
		}

		private static int PortOf(int slot) => slot == 0 ? 0 : CpuDummies.PortOfSlot(slot);

		/// <summary>Terraria's clicked-switch branch for the four kinds (Player.TileInteractionsUse :214 and :1273): HitSwitch, then message 59.</summary>
		private static void Activate(int slot, in MechanismTarget t)
		{
			if (!t.Valid || !WorldGen.InWorld(t.X, t.Y))
				return;
			Tile tile = Main.tile[t.X, t.Y];
			if (!tile.HasTile || tile.TileType != MechanismGeometry.TypeOf(t.Kind) || !MechanismGeometry.Available(t.Kind, tile.TileFrameX))
				return;
			Wiring.HitSwitch(t.X, t.Y);
			NetMessage.SendData(MessageID.HitSwitch, -1, -1, null, t.X, t.Y);
			Toggles++;
			ModContent.GetInstance<MeleeTerraria>()?.Logger.Info($"[mechanism] P{PortOf(slot) + 1} toggled {t} (tick {Main.GameUpdateCount})");
		}

		// ================================================================ the controller's family

		private static readonly string[] _guids = new string[MeleeGamepads.MaxPads];

		/// <summary>The family the controller itself says (its identity, else its GUID, on the FNA route; XInput is Xbox). Never the Button icons option.</summary>
		public static PromptFamily DeviceFamily(int index)
		{
			if (index < 0 || index >= MeleeGamepads.MaxPads || !MeleeGamepads.IsConnected(index))
				return PromptFamily.Xbox;
			if (MeleeGamepads.RouteOf(index) == GamepadRoute.XInput)   // each controller has its own API (dual reader)
				return PromptFamily.Xbox;
			return PromptDeviceFamilies.Of(MeleeGamepads.IdentityOf(index), GuidOf(index));
		}

		/// <summary>
		/// Samples every pad's connection. A bit that drops or returns, or a new non-empty id on the same bit, bumps that index's generation
		/// (<see cref="PadConnection"/>). The GUID is read on the FNA route every sample, so a swap the connected mask never showed still counts.
		/// </summary>
		private static void ObservePads()
		{
			int mask = MeleeGamepads.ConnectedMask;
			for (int i = 0; i < MeleeGamepads.MaxPads; i++)
			{
				bool on = (mask & (1 << i)) != 0;
				string id = null;
				if (on)
				{
					id = MeleeGamepads.RouteOf(i) == GamepadRoute.Fna ? ReadGuid(i) : "xinput";
					_guids[i] = id;
				}
				_pads.Observe(i, on, id);
			}
		}

		private static string GuidOf(int index)
		{
			if ((uint)index >= MeleeGamepads.MaxPads)
				return "";
			if (_guids[index] == null)
				_guids[index] = ReadGuid(index);
			return _guids[index];
		}

		private static string ReadGuid(int index)
		{
			try
			{
				return GamePad.GetGUIDEXT((PlayerIndex)MeleeGamepads.FnaIndexOf(index)) ?? "";   // an extra is SDL's own device: FNA's index is index - 4
			}
			catch (Exception)
			{
				return "";
			}
		}

		// ================================================================ pressure plates

		/// <summary>Player.Update's own plate call for P1: the fighter's previous body instead of the oldPosition Terraria just set to position.</summary>
		private static bool SwitchTilesDetour(On_Collision.orig_SwitchTiles_Entity_Vector2_int_int_Vector2_int orig, Entity entity, Vector2 position,
			int width, int height, Vector2 oldPosition, int objType)
		{
			if (entity is Player p && PlateRules.SubstituteOld(HostMovementGate.Gated(p), p.whoAmI == Main.myPlayer, objType))
			{
				if (_steps.Advance(0, position.X, position.Y, EngineDriver.Session?.Spawns ?? 0, out float ox, out float oy))
					oldPosition = new Vector2(ox, oy);
			}
			return orig(entity, position, width, height, oldPosition, objType);
		}

		/// <summary>
		/// After every player updated (the engine stepped inside P1's update, or the companions stepped while P1 is the Terrarian): each live
		/// body's plates, and Nana's own body when that slot has her. P1's main body stays on the detour above.
		/// </summary>
		public override void PostUpdatePlayers()
		{
			EngineSession s = EngineDriver.Session;
			Player p = Main.LocalPlayer;
			bool p1Fighter = p != null && EngineDriver.Active(p);
			bool companions = EngineDriver.CompanionsOnly;
			if (!PortGate.PlatesLive(s?.Mesh != null && p != null, p1Fighter, companions))
			{
				if (_platesSession != null)
					ForgetSlots(0);
				_platesSession = null;
				return;
			}
			if (!ReferenceEquals(s, _platesSession))
			{
				ForgetSlots(0);
				_platesSession = s;
			}
			if (!p1Fighter)
				Forget(0);
			else
			{
				if (DummyBody.Bodyless(in s.State))
					ForgetMain(0);
				StepPartner(s, 0);
			}
			for (int slot = 1; slot < Slots; slot++)
			{
				bool planned = s.IsPlanned(slot);
				// The leader's body and Nana's are separate. A leader without a body, or a slot that is not in the match, drops only
				// his plates. Nana is still stepped from her own state.
				if (!PlateRules.RunsForSlot(slot, planned, planned && DummyBody.Bodyless(in s.OtherStates[slot])))
					ForgetMain(slot);
				else
				{
					Vector2 feet = FeetOf(s, slot);
					StepBody(s, _steps, slot, feet.X, feet.Y, PlateRoster.MainOccupant(slot), _weightedHeld);
				}
				StepPartner(s, slot); // ma-partner
			}
		}

		/// <summary>One body, main or partner, onto the plates. A teleport or a new life releases the weighted plates it held before it lands.</summary>
		private static void StepBody(EngineSession s, FighterStepHistory history, int slot, float feetX, float feetY, int occupant, bool[] held)
		{
			FighterStepHistory.BodyFromFeet(feetX, feetY, out float x, out float y);
			bool hadHistory = history.Has(slot);
			bool haveOld = history.Advance(slot, x, y, s.Spawns, out float ox, out float oy);
			if (!haveOld && hadHistory)
				LeaveWeighted(held, slot, occupant);
			Collision.SwitchTiles(null, new Vector2(x, y), MechanismGeometry.BodyWidth, MechanismGeometry.BodyHeight, new Vector2(ox, oy), PlateRules.ObjTypePlayer);
			PlateCalls++;
			if (Main.netMode == NetmodeID.SinglePlayer && _occupancy.Bound)
			{
				_occupancy.Occupant = occupant;
				PlateRules.WeightedTransitions(_plates, _occupancy, x, y, ox, oy, haveOld, MechanismGeometry.BodyWidth, MechanismGeometry.BodyHeight);
				held[slot] = true;
			}
		}

		/// <summary>Nana's feet when this slot's partner is awake. Her press is not separate: the leader's Decide is the only one.</summary>
		private static void StepPartner(EngineSession s, int slot)
		{
			if (!PartnerFeet(s, slot, out float feetX, out float feetY))
			{
				ForgetPartner(slot);
				return;
			}
			StepBody(s, _partnerSteps, slot, feetX, feetY, PlateRoster.PartnerOccupant(slot), _partnerWeighted);
		}

		private static bool PartnerFeet(EngineSession s, int slot, out float feetX, out float feetY)
		{
			feetX = feetY = 0f;
			if (s?.Mesh == null)
				return false;
			if (slot == 0)
			{
				if (!s.HasFighter || s.LocalDetached)
					return false;
			}
			else if (!s.HasOther(slot))
				return false;
			if (NativeNana.ReadStateSub(slot, NativeNana.SubPartner, out MtbFighterState st) < 0)
				return false;
			if (!PlateRoster.PartnerBody(st.Exists, st.ActionState, st.PosX, st.PosY))
				return false;
			feetX = TileCollision.UnitsToPxX(st.PosX, s.Mesh.OriginPxX);
			feetY = TileCollision.UnitsToPxY(st.PosY, s.Mesh.OriginPxY);
			return true;
		}

		private static void ForgetSlots(int from)
		{
			for (int slot = from; slot < Slots; slot++)
				Forget(slot);
		}

		private static void Forget(int slot)
		{
			ForgetMain(slot);
			ForgetPartner(slot);
		}

		private static void ForgetMain(int slot)
		{
			_steps.Forget(slot);
			LeaveWeighted(_weightedHeld, slot, PlateRoster.MainOccupant(slot));
		}

		private static void ForgetPartner(int slot)
		{
			_partnerSteps.Forget(slot);
			LeaveWeighted(_partnerWeighted, slot, PlateRoster.PartnerOccupant(slot));
		}

		private static void LeaveWeighted(bool[] held, int slot, int occupant)
		{
			if ((uint)slot >= held.Length || !held[slot])
				return;
			held[slot] = false;
			if (Main.netMode == NetmodeID.SinglePlayer)
				PressurePlateHelper.ResetPlayer(occupant);
		}

		private sealed class Occupancy : IPlateOccupancy
		{
			private static readonly Action<Point, int> _into = Bind("MoveInto"), _away = Bind("MoveAwayFrom");
			public int Occupant;

			public bool Bound => _into != null && _away != null;

			private static Action<Point, int> Bind(string name)
			{
				try
				{
					MethodInfo m = typeof(PressurePlateHelper).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static, null, new[] { typeof(Point), typeof(int) }, null);
					return m == null ? null : (Action<Point, int>)Delegate.CreateDelegate(typeof(Action<Point, int>), m);
				}
				catch (Exception)
				{
					return null;
				}
			}

			public void Enter(int x, int y) => _into(new Point(x, y), Occupant);

			public void Leave(int x, int y) => _away(new Point(x, y), Occupant);
		}

		private sealed class PlateGrid : IPlateGrid
		{
			public bool IsWeightedPlate(int x, int y)
			{
				if (!WorldGen.InWorld(x, y))
					return false;
				Tile t = Main.tile[x, y];
				return t.HasTile && t.TileType < TileID.Sets.PressurePlate.Length && TileID.Sets.PressurePlate[t.TileType] == -3;
			}
		}

		private sealed class TileGrid : IMechanismGrid
		{
			public MechanismTile Read(int x, int y)
			{
				if (!WorldGen.InWorld(x, y))
					return default;
				Tile t = Main.tile[x, y];
				var m = new MechanismTile { InWorld = true, Active = t.HasTile };
				if (!m.Active)
					return m;
				m.Type = t.TileType;
				m.FrameX = t.TileFrameX;
				m.FrameY = t.TileFrameY;
				m.Blocks = !t.IsActuated && Main.tileSolid[t.TileType] && !Main.tileSolidTop[t.TileType];
				return m;
			}
		}

		// ================================================================ the prompt

		public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
		{
			int at = layers.FindIndex(l => l.Name == "Vanilla: Mouse Text");
			var layer = new LegacyGameInterfaceLayer("MeleeTerraria: Mechanism prompt", DrawPrompts, InterfaceScaleType.Game);
			if (at < 0)
				layers.Add(layer);
			else
				layers.Insert(at, layer);
		}

		private static bool DrawPrompts()
		{
			if (UiBlocked() || Main.dedServ)
				return true;
			uint now = Main.GameUpdateCount;
			for (int slot = 0; slot < Slots; slot++)
			{
				if (!Live(slot, now))
					continue;
				MechanismTarget t = _targets[slot];
				// One prompt per mechanism: the nearest human draws it (ties: the lower slot); the port is named when another reaches it too.
				bool owner = true, shared = false;
				for (int o = 0; o < Slots; o++)
				{
					if (o == slot || !Live(o, now) || !_targets[o].SameObject(in t))
						continue;
					shared = true;
					if (_targets[o].DistSq < t.DistSq || (_targets[o].DistSq == t.DistSq && o < slot))
						owner = false;
				}
				if (owner)
					DrawOne(slot, in t, shared);
			}
			return true;
		}

		private static bool Live(int slot, uint now) => _targets[slot].Valid && (now - _decidedTick[slot]) <= 1u && !_press.AnyConsuming(slot);

		private static void DrawOne(int slot, in MechanismTarget t, bool shared)
		{
			int index = _promptIndex[slot];
			bool pad = index >= 0 && MeleeGamepads.IsConnected(index);
			bool keyboard = slot == 0 && KeyboardFighter.Enabled;
			PromptFamily device = DeviceFamily(index);
			ButtonIconChoice choice = ModContent.GetInstance<ControlsConfig>()?.ButtonIcons ?? ButtonIconChoice.Auto;
			bool iconsOn = choice != ButtonIconChoice.Off;
			string action = (t.Kind == MechanismKind.Timer ? _onOff : _activate)?.Value ?? "Activate";
			MechanismPrompt.Choice line = MechanismPrompt.Format(keyboard, keyboard ? MeleeControls.JumpKeyName() : null, pad, device, iconsOn, action);
			if (!line.Show)
				return;
			string text = line.Text;
			if (shared)
				text = string.Format(_port?.Value ?? "P{0}", PortOf(slot) + 1) + "  " + text;
			var pos = new Vector2(t.X * 16 + t.W * 8, t.Y * 16 - 6) - Main.screenPosition;
			// This human's own controller family for the picture. Off, or a keyboard-only line, stays words (Y / Square / X, the real key).
			PromptStyle.Touch();
			PromptFamily before = PromptStyle.Family;
			if (!line.Pictures)
				PromptStyle.Family = PromptFamily.None;
			else if (before != PromptFamily.None)
			{
				bool xinput = MeleeGamepads.RouteOf(index) == GamepadRoute.XInput;
				PromptStyle.Family = PromptDeviceFamilies.Choose(choice, true, xinput, MeleeGamepads.IdentityOf(index), xinput ? null : GuidOf(index));
			}
			try
			{
				// Zoom.X: Melee's camera writes the same zoom on both axes. The batch multiplies the scale by it, so GameLayer
				// divides it out. The same zoom is passed so the icon is rounded in on-screen pixels and divided back.
				float zoom = Main.GameViewMatrix.Zoom.X;
				float scale = WorldPromptScale.GameLayer(WorldPromptScale.Nominal, zoom, Main.UIScale);
				InputPrompts.DrawBorder(Main.spriteBatch, text, pos, Color.White, scale, 0.5f, 1f, zoom: zoom);
			}
			finally
			{
				PromptStyle.Family = before;
			}
		}
	}
}
