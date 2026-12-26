// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Terraria;
using Terraria.ModLoader;
using MeleeTerraria.Common.Debug;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.Multiplayer;
using MeleeTerraria.Common.Terrasmash;

namespace MeleeTerraria.Common.Engine
{
	/// <summary>
	/// agent:fable-p2 (local multiplayer, docs/INTEGRATION_2.md "Dos jugadores locales"): the controllers of the plan's P2-P4, one
	/// per engine slot 1..3 that is a local HUMAN (SlotSpec.Human, CpuDummies.ForCreation), read every tick into
	/// <see cref="EngineSession.OtherPads"/> with the same rules as the local fighter's pad (MeleeControls.Read): the layout of
	/// EngineConfig through the published match setup's ReadPad (raw GameCube pad), Start never reaches the engine (any
	/// controller's Start is Terraria's pause menu, GamepadCapture.ForwardStart), neutral during Melee's "Ready" when the engine
	/// has no start lock (CssMatchStart.InputLocked), neutral behind another window (LabSystem.AcceptsRealInput), neutral while the
	/// lab script drives the simulation, then EnginePad.FromRaw (HSD_PadClamp / ADConvert / Scale). The engine's own input rules
	/// (Fighter_procInput: dead zones, the Z synthesis, the smash timers) run in the DLL for every slot alike.
	///
	/// Which controller: the published match setup's PadOf(port) while that port is Human there (it follows a controller that
	/// comes back on another index, MeleeMatchSetup.Refresh), else the index the select screen recorded in the plan at Start
	/// (TerrasmashMatchPlan.PadOf). A controller the local fighter holds is never read here (the setup never gives one controller
	/// to two ports; the plan's index is checked against port 0's controller too).
	///
	/// terrarian-p1 round 7: next to the Terrarian (slot 0 taken out) every human partner reads instead the DEVICE linked to his port at
	/// the Start (<see cref="Links"/>), wherever it is now and nothing when it is gone, never an index kept from another reader.
	/// </summary>
	public static class LocalPads
	{
		/// <summary>The controller index that drove each slot in the last Feed (-1 = none); logged once per change.</summary>
		private static readonly int[] _lastIndex = { -1, -1, -1, -1 };

		/// <summary>The controller index of each engine slot 1..3 in the last Feed, -1 for none.</summary>
		public static int ControllerOfSlot(int slot) => slot > 0 && slot < _lastIndex.Length ? _lastIndex[slot] : -1;

		/// <summary>Before every EngineSession.Step: the pads of the human slots 1..3 (neutral for every other slot).</summary>
		public static void Feed(EngineSession s)
		{
			if (s == null)
				return;
			TerrasmashMatchPlan plan = TerrasmashSystem.Plan;
			IMeleeMatchSetup setup = MeleeMatchSetup.Current;
			bool live = !LabScript.Driving && !UI.Css.CssMatchStart.InputLocked && LabSystem.AcceptsRealInput && MeleeControls.ControllersDirect;
			ButtonMap map = live ? MeleeControls.CurrentButtonMap() : ButtonMap.Default;
			if (live)
				MeleeGamepads.Poll(Main.GameUpdateCount);   // cached per tick: the same samples MeleeControls read for slot 0
			PadReleaseMask.StepAll(); // pp-all
			// terrarian-p1: the controller slot 0's player holds now. A fighter: the one it read this tick. Slot 0 taken out for the Terrarian:
			// his linked device (the one Terraria reads, GamepadCapture), never the last controller the fighter read before it left, never one
			// lent to port 0 since (Astra review 4, R4-1).
			// A held P1 (slot 0 out for a moment) is still the fighter: the partners never get the controller he was playing with.
			int local = TerrarianPads.Slot0Pad(s.LocalDetached && !s.LocalHeld, MeleeControls.LastControllerIndex, TerrarianPad(setup, plan));
			// Round 7 (Astra review 6, R6-1): next to the Terrarian every human partner reads the DEVICE linked to his port at the Start, at
			// whatever index it is now (a switch of reader moves it), and nothing when it is gone; never an index kept from another reader.
			bool byDevice = s.LocalDetached && TerrarianMatch(plan);
			byDevice &= !s.LocalHeld;   // held: the partners keep reading what they read while P1 was in the match
			for (int slot = 1; slot < MeleeCore.MaxSlots; slot++)
			{
				s.OtherPads[slot] = default;
				int index = -1;
				if (s.IsHuman(slot))
				{
					int port = CpuDummies.PortOfSlot(slot);
					index = byDevice ? Links.ReadIndex(port, MeleeGamepads.Devices) // tp1-partner-device
						: TerrarianPads.PartnerPad(PadOfPort(port, setup, plan), local);   // never two readers of one controller (hook 10): slot 0's player keeps it
				}
				if (index != _lastIndex[slot])
				{
					_lastIndex[slot] = index;
					if (s.IsHuman(slot))
						ModContent.GetInstance<MeleeTerraria>()?.Logger.Info($"[input] engine slot {slot} (P{CpuDummies.PortOfSlot(slot) + 1}) reads controller {(index < 0 ? "none" : index.ToString())}");
				}
				if (!live || index < 0 || !MeleeGamepads.IsConnected(index))
					continue;
				// traps-switches: this human's left face button toggles a mechanism in reach of THIS fighter, before the layout maps it.
				GamepadSample sample = PadReleaseMask.Filter(index, MeleeGamepads.Get(index)); // pp-p2
				GamepadButtons left = Mechanisms.MechanismSystem.LeftButtonOf(index);
				Mechanisms.PressSources.Result press = Mechanisms.MechanismSystem.Decide(slot, sample.Held(left), false, Mechanisms.MechanismSystem.DeviceKey(index, map), index); // ma-local-decide
				if (press.SuppressPad)
					sample = MechanismButtons.Without(sample, left); // ma-local
				MeleePad raw = GamepadMapping.ToMeleePad(sample, map);
				raw.Buttons &= ~PadButton.Start;   // Start is the pause menu's (GamepadCapture.ForwardStart), as for slot 0
				s.OtherPads[slot] = EnginePad.FromRaw(raw);
			}
			Common.Combat.AutoAimSystem.Prepare(s);
		}

		/// <summary>The controller index of a plan port: the published setup's while it is Human there, else the plan's record.</summary>
		public static int PadOfPort(int port, IMeleeMatchSetup setup, TerrasmashMatchPlan plan)
		{
			if (port < 0 || port >= TerrasmashMatchPlan.PortCount)
				return -1;
			if (setup != null)
			{
				PortBinding[] ports = setup.Ports;
				if (port < ports.Length && ports[port].Kind == PortKind.Human)
					return setup.PadOf(port);
			}
			int k = plan != null ? plan.PadOf[port] : -1;
			return k >= 0 && k < MeleeGamepads.MaxPads ? k : -1;
		}

		/// <summary>
		/// terrarian-p1 round 7: each human player's DEVICE while P1 plays the Terrarian next to partners (PadLinks): linked at the Start
		/// (CssSystem.StartTerrarian, MeleeGamepads.ConfirmableDevice), kept while it is the same device, linked again by the player's own
		/// LB + RB hold when he is the only one without (<see cref="StepTerrarianPad"/>).
		/// </summary>
		public static readonly PadLinks Links = new();

		/// <summary>The plan the Y panel turned P1's fighter into the Terrarian in (<see cref="LinkPanelTerrarian"/>); null: none.</summary>
		private static TerrasmashMatchPlan _panelPlan;

		/// <summary>
		/// A match whose P1 is the Terrarian, its human players reading their linked devices: the plan says so (the character screen's Start),
		/// or the Y panel made him the Terrarian in it.
		/// </summary>
		public static bool TerrarianMatch(TerrasmashMatchPlan plan) => plan != null && (plan.Port0IsTerrarian || ReferenceEquals(plan, _panelPlan)); // tp1-panel-match

		/// <summary>
		/// S20-H1: the Y panel turns P1's fighter into the Terrarian next to partners, in the middle of a match. The published plan stays
		/// the one the screen started (publishing another would reset the clocks and the lives' record and close its CPU ports); only the
		/// controllers are linked, as the character screen's Start links them (PadStartLinks: the device each player used,
		/// MeleeGamepads.ConfirmableDevice, PadLinks.Confirm), from the ones they play with now: P1 the one his fighter read, none on the
		/// keyboard.
		/// </summary>
		public static void LinkPanelTerrarian(IMeleeMatchSetup setup, TerrasmashMatchPlan plan)
		{
			if (plan == null)
				return;
			var cpu = new bool[TerrasmashMatchPlan.PortCount];
			for (int p = 0; p < cpu.Length; p++)
				cpu[p] = plan.Kinds[p] == PortKind.Cpu;
			int local = CpuDummyRules.LocalPort(cpu, plan.CharKinds, plan.Port0IsTerrarian);
			var devices = new long[TerrasmashMatchPlan.PortCount];
			var indices = new[] { -1, -1, -1, -1 };
			var plays = new bool[TerrasmashMatchPlan.PortCount];
			var withController = new bool[TerrasmashMatchPlan.PortCount];
			for (int p = 0; p < TerrasmashMatchPlan.PortCount; p++)
			{
				// Links' port 0 is the Terrarian; the local fighter's own port is him, never a partner.
				plays[p] = p == 0 || (p != local && plan.Kinds[p] == PortKind.Human && plan.CharKinds[p] >= 0); // tp1-panel-local
				if (!plays[p])
					continue;
				indices[p] = p == 0 ? MeleeMatchSetup.ResolveLocalPad(setup, MeleeControls.PreferredControllerIndex) : PadOfPort(p, setup, plan);
				// A partner whose controller is gone right now started with one: he may link it again with LB + RB.
				withController[p] = indices[p] >= 0 || (p > 0 && plan.PadOf[p] >= 0); // tp1-panel-gone
				devices[p] = MeleeGamepads.ConfirmableDevice(indices[p]);
			}
			Links.Confirm(devices, indices, plays, withController);
			_panelPlan = plan;
		}

		/// <summary>
		/// terrarian-p1: the controller the Terrarian plays with next to partners: the index of his linked device now, -1 when he has none
		/// (or none was linked: P1 on the keyboard). The partners never read it.
		/// </summary>
		public static int TerrarianPad(IMeleeMatchSetup setup, TerrasmashMatchPlan plan)
			=> TerrarianMatch(plan) ? Links.IndexOf(0, MeleeGamepads.Devices) : -1;

		private static readonly GamepadButtons[] _held = new GamepadButtons[MeleeGamepads.MaxPads];

		/// <summary>
		/// GamepadCapture, once per tick while the filter is on: the links step (a player's LB + RB link, the end of a linking hold), and
		/// the controller Terraria shows the Terrarian this tick (-1: none). <paramref name="change"/> and <paramref name="port"/> are for
		/// the notice.
		/// </summary>
		public static int StepTerrarianPad(IMeleeMatchSetup setup, TerrasmashMatchPlan plan, out PadLinks.Change change, out int port)
		{
			change = PadLinks.Change.None;
			port = -1;
			if (!TerrarianMatch(plan))
				return -1;
			for (int i = 0; i < _held.Length; i++)
				_held[i] = PadLinks.HeldOn(MeleeGamepads.Get(i), MeleeGamepads.IdentityOf(i).IsGameCube);
			change = Links.Step(MeleeGamepads.Devices, _held, out port);
			return Links.ReadIndex(0, MeleeGamepads.Devices);
		}

		/// <summary>The controllers the plan's partners read (P2-P4 humans with a fighter), as bits: their linked devices next to the Terrarian.</summary>
		public static int PartnerPadMask(IMeleeMatchSetup setup, TerrasmashMatchPlan plan)
		{
			int mask = 0;
			for (int port = 1; plan != null && port < TerrasmashMatchPlan.PortCount; port++)
			{
				if (plan.Kinds[port] != PortKind.Human || plan.CharKinds[port] < 0)
					continue;
				int pad = TerrarianMatch(plan) ? Links.IndexOf(port, MeleeGamepads.Devices) : PadOfPort(port, setup, plan);
				if (pad >= 0 && pad < MeleeGamepads.MaxPads)
					mask |= 1 << pad;
			}
			return mask;
		}

		/// <summary>A new world forgets the last indices (the log says them again).</summary>
		public static void Reset() => Array.Fill(_lastIndex, -1);
	}
}
