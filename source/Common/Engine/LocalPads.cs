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
			int local = MeleeControls.LastControllerIndex;
			for (int slot = 1; slot < MeleeCore.MaxSlots; slot++)
			{
				s.OtherPads[slot] = default;
				int index = -1;
				if (s.IsHuman(slot))
				{
					int port = CpuDummies.PortOfSlot(slot);
					index = PadOfPort(port, setup, plan);
					if (index == local)
						index = -1;   // never two readers of one controller (hook 10): the local fighter keeps it
				}
				if (index != _lastIndex[slot])
				{
					_lastIndex[slot] = index;
					if (s.IsHuman(slot))
						ModContent.GetInstance<MeleeTerraria>()?.Logger.Info($"[input] engine slot {slot} (P{CpuDummies.PortOfSlot(slot) + 1}) reads controller {(index < 0 ? "none" : index.ToString())}");
				}
				if (!live || index < 0 || !MeleeGamepads.IsConnected(index))
					continue;
				MeleePad raw = GamepadMapping.ToMeleePad(MeleeGamepads.Get(index), map);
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

		/// <summary>A new world forgets the last indices (the log says them again).</summary>
		public static void Reset() => Array.Fill(_lastIndex, -1);
	}
}
