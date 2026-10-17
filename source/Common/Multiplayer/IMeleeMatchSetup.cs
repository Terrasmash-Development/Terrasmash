// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using MeleeTerraria.Common.Input;

namespace MeleeTerraria.Common.Multiplayer
{
	/// <summary>What sits in a Melee port (the CSS's HMN / CPU / NA).</summary>
	public enum PortKind
	{
		Closed,
		Human,
		Cpu,
	}

	/// <summary>One of the four ports, as the select screen, the camera and the blast zones see it.</summary>
	public struct PortBinding
	{
		/// <summary>0..3: the Melee slot and the index in mtb_step_pads.</summary>
		public int Port;

		public PortKind Kind;

		/// <summary>
		/// The controller index, 0..3, when Human (XInput user index on the XInput route, SDL's order on the FNA route);
		/// -1 for Cpu and Closed. Port 0 may be Human with -1: keyboard only.
		/// </summary>
		public int XInputIndex;

		/// <summary>The controller at <see cref="XInputIndex"/> is connected right now.</summary>
		public bool PadConnected;

		/// <summary>The fighter: a CSS CharacterKind (MeleeRoster.Entry.Css, 0..25); -1 = not chosen yet.</summary>
		public int CharKind;

		/// <summary>The costume index, 0 = default.</summary>
		public int Costume;

		/// <summary>1..9 when Cpu; 0 otherwise.</summary>
		public int CpuLevel;

		/// <summary>
		/// True while the setup places this port by itself (it follows controllers that connect and disconnect);
		/// false once the select screen set it (SetPortKind, AssignPad): then it is never moved automatically.
		/// </summary>
		public bool AutoAssigned;

		public override string ToString()
		{
			// A connected index is that pad. Port 0 with none names the keyboard only while the fighter option does.
			string device = XInputIndex >= 0 ? XInputIndex.ToString()
				: Port == 0 ? KeyboardFighter.Port0Device(-1, KeyboardFighter.NamesKeyboard) : "none";
			return $"P{Port + 1} {Kind}" + (Kind == PortKind.Human ? $" pad {device}{(XInputIndex >= 0 && !PadConnected ? " (not connected)" : "")}" : "")
			   + (Kind == PortKind.Cpu ? $" level {CpuLevel}" : "") + (CharKind >= 0 ? $" fighter {CharKind} costume {Costume}" : "");
		}
	}

	/// <summary>
	/// The contract the Melee select screen (docs/CSS_MATCH_START.md), the camera and the blast zones find READY when a
	/// world opens: docs/MULTIPLAYER_CAMERA_BLASTZONES.md 5.3 plus what its verification asked for (N3: fighter,
	/// costume, CPU level, a start request). Published by WidescreenSystem through <see cref="MeleeMatchSetup.Current"/>
	/// and <see cref="MeleeMatchSetup.Published"/>, only after the resolution of section 4.3 is final, and before any
	/// DLL load the arena needs. Game thread only. Nothing here loads the DLL or changes the simulation.
	/// </summary>
	public interface IMeleeMatchSetup
	{
		/// <summary>The backbuffer after the 16:9 step (the size the screen really has).</summary>
		int BackBufferWidth { get; }
		int BackBufferHeight { get; }

		/// <summary>|w/h - 16/9| / (16/9) &lt;= 0.005 (true for 1366x768).</summary>
		bool BackBufferIs16By9 { get; }

		/// <summary>The mtb_set_widescreen_mode argument for a view that FILLS the backbuffer: 1 if 16:9, else 2.</summary>
		int WidescreenMode { get; }

		/// <summary>
		/// The centered 16:9 area to draw Melee in (the CSS render target, the arena view): the whole backbuffer when it
		/// is 16:9, a pillarbox or letterbox otherwise. A view drawn only inside it uses widescreen mode 1.
		/// </summary>
		PixelRect MeleeViewport { get; }

		/// <summary>True when the 16:9 step switched the resolution (it is put back when the world closes).</summary>
		bool ResolutionSwitched { get; }

		/// <summary>The four ports (a copy; change them with the methods below).</summary>
		PortBinding[] Ports { get; }

		/// <summary>
		/// Cpu ports + Human ports whose controller is connected (port 0 always counts: it has the keyboard). The
		/// connection is live, also while the world is paused (verification N2).
		/// </summary>
		int ParticipantCount { get; }

		/// <summary>
		/// A controller has been port 0's in this world: one was connected at world entry, port 0's own index connected
		/// later, the select screen assigned one, or port 0's connected controller was given to another player (the
		/// shared-P1 split). It never goes back to false within a world. While FALSE (a keyboard player who entered without
		/// a controller), a controller other than port 0's own index is a SECOND PLAYER's: it opens its own port in the
		/// world, stays free to join on the select screen, and port 0's fighter never borrows it (verification N1).
		/// Controller 0 stays port 0's own while port 0 holds index 0 (the PC port's keyboard + controller 0).
		/// </summary>
		bool Port0HadController { get; }

		/// <summary>ParticipantCount &gt;= 2: Melee's box, camera and Final Destination (design, "Decisiones").</summary>
		bool ArenaRules { get; }

		/// <summary>
		/// False until the loaded DLL exports mtb_set_slot_cpu (none does yet). While false a Cpu port can be shown but
		/// <see cref="RequestStart"/> refuses it: a neutral pad is not Melee's CPU.
		/// </summary>
		bool CpuSupported { get; }

		/// <summary>
		/// Closed / Human / Cpu, and the port is pinned (never moved automatically again). Human takes a free connected
		/// controller if it had none (port 0: only if it has had one; else controller 0's slot or the keyboard alone).
		/// False on a bad port.
		/// </summary>
		bool SetPortKind(int port, PortKind kind);

		/// <summary>
		/// Moves controller <paramref name="xinputIndex"/> (0..3, or -1 for none) to a Human port; a port that had it gets
		/// this port's old index (a swap). Both ports are pinned. Taking port 0's controller is the shared-P1 split: port 0's
		/// fighter stops reading it (MeleeGamepads.Resolve never returns a controller another port holds). False on a bad
		/// port or index, or a port that is not Human.
		/// </summary>
		bool AssignPad(int port, int xinputIndex);

		/// <summary>The fighter (CSS CharacterKind 0..25, -1 to clear) and costume of a port.</summary>
		bool SetFighter(int port, int charKind, int costume);

		/// <summary>The CPU level, 1..9.</summary>
		bool SetCpuLevel(int port, int level);

		/// <summary>The controller index of a port, or -1 (no allocation; the per-tick reader uses it).</summary>
		int PadOf(int port);

		/// <summary>N10 R3: the kind of a port, Closed out of 0..3 (no allocation, unlike <see cref="Ports"/>; the per-frame
		/// player tags and HUD colours read it).</summary>
		PortKind KindOf(int port);

		/// <summary>
		/// The port's controller this tick as the RAW GameCube pad (the layout of EngineConfig applied, no dead zone),
		/// ready for EnginePad.FromRaw. Neutral for a closed, CPU or unplugged port. Port 0's keyboard is not in it
		/// (MeleeControls.Read mixes it for the local fighter).
		/// </summary>
		MeleePad ReadPad(int port);

		/// <summary>The same controller as an unprocessed sample (sticks -1..1 +Y up, triggers 0..1, buttons).</summary>
		GamepadSample ReadSample(int port);

		/// <summary>While held, Terraria's own gamepad actions stay off even with no fighter active (the select screen).</summary>
		void HoldControllers();

		void ReleaseControllers();

		/// <summary>
		/// The select screen's "start": checks the ports (every Human or Cpu port has a fighter, no Cpu without
		/// <see cref="CpuSupported"/>, at least one participant) and raises <see cref="StartRequested"/> for the match
		/// starter (part 4: it loads the DLL, sends mtb_set_widescreen_mode(WidescreenMode) and, with ArenaRules, the
		/// stage points, the camera and the match). False with the reason when it cannot start.
		/// </summary>
		bool RequestStart(out string why);

		/// <summary>Raised by <see cref="RequestStart"/>. Part 4's match starter subscribes.</summary>
		event Action<IMeleeMatchSetup> StartRequested;
	}
}
