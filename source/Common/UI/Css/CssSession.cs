// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Fighters;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.Multiplayer;
using MeleeTerraria.Common.Terrasmash;

namespace MeleeTerraria.Common.UI.Css
{
	// The match's mode is a TerrasmashMode (Common/Terrasmash/TerrasmashModes.cs, docs/TERRASMASH_MODES.md): TERRASMASH
	// (the default, one player per PC) and Melee's STOCK, TIME and STAMINA, which ask for the arena on the map after
	// Start. It is picked BEFORE this screen, in the mode menu (CssMenu.cs), as Melee picks VS. Mode > Melee / Special
	// Melee; here the mode box shows it, and A on the box toggles team battle, as in Melee (agent:melee-ui).

	public enum CssEventKind
	{
		/// <summary>A sound by id (lbAudioAx_800237A8 style): Id, plus Arg when the screen passes a 4th argument.</summary>
		Sound,
		/// <summary>One of the four menu sounds: Id 0 back, 1 forward, 2 move, 3 error (lbAudioAx_80024030).</summary>
		MenuSound,
		/// <summary>The mode voice of the stop just reached (Id), or none (Id -1).</summary>
		ModeVoice,
		/// <summary>A token landed on a cell (Port = the token's port, Id = the cell).</summary>
		TokenPlaced,
		/// <summary>A port's kind changed (Port, Id = (int)PortKind).</summary>
		KindChanged,
		/// <summary>The rules changed (Id = (int)TerrasmashMode).</summary>
		RulesChanged,
		/// <summary>Start was accepted (Port = who pressed it).</summary>
		Start,
		/// <summary>Leave the screen without starting.</summary>
		Back,
		/// <summary>
		/// A controller becomes the player of an NA door (Port = the door, Id = the controller index): a free controller
		/// that pressed A or Start, or the controller sharing port 0 with a keyboard in use that pressed START on that
		/// door's tab. The screen calls IMeleeMatchSetup.SetPortKind / AssignPad.
		/// </summary>
		PadJoin,
		/// <summary>A door's costume changed (Port, Id = the costume).</summary>
		CostumeChanged,
		/// <summary>Team battle was switched on (Id 1) or off (Id 0) with A on the mode box.</summary>
		TeamsChanged,
	}

	public readonly struct CssEvent
	{
		public readonly CssEventKind Kind;
		public readonly int Port, Id, Arg;

		public CssEvent(CssEventKind kind, int port, int id, int arg = 0)
		{
			Kind = kind;
			Port = port;
			Id = id;
			Arg = arg;
		}

		public override string ToString() => $"{Kind} port {Port + 1} id 0x{Id:X} arg 0x{Arg:X}";
	}

	/// <summary>One port's input for one frame: the raw GameCube pad already mixed (controller + keyboard for port 0).</summary>
	public struct CssPadFrame
	{
		/// <summary>Something drives this port this frame (its controller is connected, or port 0's keyboard).</summary>
		public bool Present;

		/// <summary>Raw stick, -80..80 per axis (GamepadMapping's (int)(axis * 80), keys at full tilt).</summary>
		public int StickX, StickY;

		/// <summary>GameCube buttons held now (the layout of EngineConfig already applied: A confirms, B goes back).</summary>
		public PadButton Held;

		/// <summary>The part of <see cref="Held"/> that comes from the controller (not the keyboard or the mouse).</summary>
		public PadButton PadHeld;

		/// <summary>
		/// The controller's own stick, before the keyboard's keys are mixed into <see cref="StickX"/> / <see cref="StickY"/> (port 0). With
		/// <see cref="PadHeld"/> it is what a duplicate of the same controller would repeat (<see cref="CssSession.Mirrored"/>).
		/// </summary>
		public int PadStickX, PadStickY;

		/// <summary>
		/// Port 0 only: a controller drives it TOGETHER with a keyboard or mouse used in the last seconds (maybe two people).
		/// Then that controller HOLDING Z on an NA door's tab for <see cref="CssSession.SplitHoldFrames"/> frames takes that
		/// door as its own player (<see cref="CssEventKind.PadJoin"/>). An explicit gesture on purpose: A on a tab always
		/// cycles it (HMN -> CPU -> NA) and Start always means Start, whoever presses them (verification B2, N-3).
		/// </summary>
		public bool Shared;

		/// <summary>Port 0 only: the mouse moved this frame; the fingertip goes to (PointerX, PointerY), CSS units.</summary>
		public bool PointerMoved;

		public float PointerX, PointerY;
	}

	/// <summary>One of the four doors: its hand (if human), its token, and what it chose.</summary>
	public sealed class CssPort
	{
		public int Index;
		public PortKind Kind;

		/// <summary>The controller index driving it (-1: none; port 0 then has the keyboard only).</summary>
		public int PadIndex = -1;

		public bool PadConnected;

		/// <summary>The last controller that was behind this door (-1: none yet); a different one resets <see cref="Used"/> (<see cref="CssSession.SetHand"/>).</summary>
		public int LastPad = -1;

		// ---- the hand (humans only)
		public float CursorX, CursorY;

		/// <summary>The port whose token this hand carries, or -1 (an empty hand).</summary>
		public int Carrying = -1;

		public PadButton PrevHeld, PrevPadHeld;

		/// <summary>B was released at least once since the screen opened (holding B from before does not leave).</summary>
		public bool BReleased;

		public int BHeldFrames;

		/// <summary>Port 0, shared controller: frames Z has been held on the NA tab of <see cref="SplitDoor"/>.</summary>
		public int SplitHoldFrames;

		public int SplitDoor = -1;

		// ---- the token (every non-closed port has one)
		/// <summary>The cell under the token (placed, or hovered while carried); -1 = no fighter.</summary>
		public int Cell = -1;

		public bool TokenPlaced;
		public float TokenX, TokenY;

		/// <summary>The hand carrying this port's token, or -1.</summary>
		public int CarriedBy = -1;

		/// <summary>Frames left of the little bounce after a token lands (the screen's anim_timer 0xC).</summary>
		public int LandTimer;

		/// <summary>1..9 for a CPU; selected per port and carried in the match plan.</summary>
		public int CpuLevel = 1; // Melee mncharsel.c:5398-5402 promotes the default 0 to 1.

		/// <summary>The CPU door whose level slider this hand is holding, or -1 (Melee's cursor x6 = door + 4).</summary>
		public int CpuSlider = -1;

		/// <summary>
		/// The mouse or the keyboard's A is holding the slider, so letting go of A drops it. A controller grab stays until
		/// the next A (mncharsel.c:2421-2428), because the stick slides on its own.
		/// </summary>
		public bool CpuSliderMouse;

		/// <summary>The costume the door WEARS (CssCostume index, 0 = the default): <see cref="OwnCostume"/>, or in team battle its
		/// team's colour (mncharsel.c 1625-1660: is_teams ? gm_80169264 / 801692BC / 80169290 : costume). The plan, the panel and
		/// the match use this one.</summary>
		public int Costume;

		/// <summary>Melee's doors[].costume: what X / Y pick and what the door wears outside team battle. Team battle never
		/// writes it (mncharsel.c 2985-3026), so turning teams off gives it back (only a duplicate restarts from 0).</summary>
		public int OwnCostume;

		/// <summary>Melee's sel_icon_prev: the cell <see cref="OwnCostume"/> was picked for, -1 = none (0x19). A token reaching
		/// another fighter (hovered while carried, or placed) restarts at the first costume nobody else has (mnCharSel_8025DB34);
		/// a carried token off the portraits clears it, so coming back restarts too.</summary>
		public int CostumeCell = -1;

		/// <summary>The door's team in team battle: 0 red, 1 blue, 2 green. MOD: P1 red, P2 blue, P3 green, P4 red to start (Melee
		/// starts every door in team 0; this port retains its existing initial assignment and changes it with each door's team button).</summary>
		public int Team;

		/// <summary>Something drove this port in the last frame (its controller, or port 0's keyboard).</summary>
		public bool Present;

		public bool IsHuman => Kind == PortKind.Human;

		/// <summary>
		/// The hand belongs to the CONTROLLER, not to the door's kind (Melee hides a hand only when its pad is gone): port 0
		/// always has one (the keyboard), the others while their controller is connected.
		/// </summary>
		public bool HasHand => Index == 0 || PadConnected;

		/// <summary>fix-1225-t: this door has no hand, but the controller of its slot on the Controllers screen is here: the tab can open it as HMN (the host sets it).</summary>
		public bool PadWaiting;

		/// <summary>
		/// Someone has used this door in this screen: its hand pressed a button or moved (<see cref="CssSession.Step"/>) with an input
		/// that no other pad repeats, the door was joined with a press or the Z split, a hand set it to HMN with the tab, or it already
		/// held a fighter when the screen opened (it played the last Start). A controller that is merely connected and untouched (a
		/// spare pad), or one that only repeats another pad's input (a Steam Input duplicate of the real pad), never sets it. A different
		/// controller behind the door clears it. Port 0 does not need it: its player is the one at the machine.
		/// </summary>
		public bool Used;

		/// <summary>The door's player is in the screen: its hand is there and, from P2 on, has been used. Only such a door can hold the start back.</summary>
		public bool Joined => HasHand && (Index == 0 || Used);

		/// <summary>
		/// A participant: an open door whose token rests on a cell. terrarian-p1: the Terrarian counts (a chosen human with no Melee
		/// fighter: <see cref="IsTerrarian"/>), so Ready, the P1 guard and the plan treat him as a pick like any other.
		/// </summary>
		public bool HasFighter => Kind != PortKind.Closed && Cell >= 0 && TokenPlaced;

		/// <summary>terrarian-p1: this door's pick is the Terrarian (only P1's can be: TerrarianPick).</summary>
		public bool IsTerrarian => HasFighter && TerrarianPick.IsCell(Cell);

		/// <summary>The hand's fingertip (what the eye aims with), from the measured offsets of the screen's hit boxes.</summary>
		public (float X, float Y) Fingertip => (CursorX + CssSession.FingertipDx, CursorY + CssSession.FingertipDy);
	}

	/// <summary>
	/// The select screen's rules, as a pure state machine (no drawing, no Terraria): hands, tokens, the HMN / CPU / NA tab,
	/// the mode stop, BACK, the "ready to fight" predicate and Start. It implements what docs/CSS_MATCH_START.md sections
	/// 1.4-1.7 and 3.2 describe of Melee's screen, with this mod's own decisions marked "MOD:".
	///
	/// Per frame, per human port: the stick moves the hand (0.0002 * (r^2 - 200) a frame, clamped to x -35..26,
	/// y -22..25); a carried token hangs at hand + (2.7, -2.0) and hovering a portrait shows that fighter in the panel;
	/// A drops it there (or, on a bottom corner with all 25 unlocked, on a random one); carrying it below y 0.2 puts it
	/// back in the panel (no fighter); with an empty hand A picks up a token under the hand, toggles a tab (HMN -> CPU ->
	/// NA -> HMN, and a port without a controller skips HMN), cycles the mode, or presses BACK; B recalls your placed
	/// token; B held 30 frames leaves. "Ready to fight" shows when no hand carries a token and enough doors have a fighter;
	/// then Start starts (the keyboard's Enter, and a click on the banner, are Start then); Start without it buzzes.
	///
	/// MOD decisions: one participant is enough to start (Melee's VS needs two; here the world is the opponent, and a
	/// lone human is the normal case); a HUMAN door whose player is here (its hand is on the screen and has been used: a
	/// connected controller nobody touches does not count) must have a fighter before Start works (set an unwanted door to NA),
	/// and with several humans P1 must be one of them (see <see cref="Ready"/>); a CPU participant never keeps the banner off: while
	/// CpuAiGate.VersusAi is false it sits the match out (the rules line says so when it is switched on, and the match
	/// starts without it); a new CPU starts on its
	/// switcher's fighter; with an empty hand, A on a free portrait moves your own token straight there;
	/// the mouse moves port 0's hand. A Versus CPU with mtb_set_slot_cpu has Melee's level bar (1..9): A on a notch sets
	/// it, A on the knob grabs it and the stick slides until the next A (the mouse holds A and drags), B or right click
	/// lowers it by one. It does not wrap. Terrasmash, Boss Rush and a DLL without the export keep the dummy notice.
	///
	/// MODES (docs/TERRASMASH_MODES.md): the mode is picked before this screen, in the mode menu (CssMenu: TERRASMASH,
	/// Melee = STOCK / TIME by Custom Rules, Special Melee = STAMINA); the mode box shows it and A on the box toggles team
	/// battle. TERRASMASH is one player per PC: P2-P4 are closed while it is picked (their tabs refuse with the one-player
	/// notice, free controllers cannot join, the shared-P1 split is off). The TERRARIA GUY cell (when it exists) can be
	/// picked by a human P1 in TERRASMASH or PvP Stock (TerrarianPick). Costumes: X / Y cycle the fighter's colours (CssCostume, Melee's
	/// rules). The whole state is plain data (CssStart.PlanOf gives it as a TerrasmashMatchPlan), the ONLINE hook.
	/// </summary>
	public sealed class CssSession
	{
		public const int PortCount = 4;

		/// <summary>How long a notice (the one-player rule, the TERRARIA GUY rule) stays on the rules line.</summary>
		public const int NoticeFrames = 180;

		/// <summary>MOD: Melee's VS needs 2 doors with a fighter; here 1 (see the class summary).</summary>
		public const int MinParticipants = 1;

		/// <summary>
		/// Where the glove's fingertip is relative to the hand point. Read from css_geometry.json when the converter
		/// measured it. Missing means (0, 0): the mouse still clicks the cursor point, and a carried token is not shifted.
		/// </summary>
		public static float FingertipDx => CssGeometry.FingertipDx;
		public static float FingertipDy => CssGeometry.FingertipDy;

		/// <summary>A token is picked up when the fingertip is this close to its centre.</summary>
		public const float PickRadius = 2.6f;

		/// <summary>The screen's anim_timer after a token lands.</summary>
		public const int LandFrames = 0xC;

		public readonly CssPort[] Ports = new CssPort[PortCount];
		public readonly List<CssEvent> Events = new();

		public CssCell[] Cells = CssGrid.Cells;
		public TerrasmashMode Rules = TerrasmashModes.Default;

		/// <summary>The options the rules line shows (ModesConfig: stocks, time limit, stamina HP); the host sets them.</summary>
		public bool FriendlyFireOption;
		public int StocksOption = 4, TimeLimitOption = 0, StaminaHpOption = TerrasmashModes.StaminaHpDefault;

		/// <summary>True while the picked mode lets P2-P4 open.</summary>
		public bool MultiplayerAllowed => TerrasmashModes.AllowsMultiplayer(Rules);

		/// <summary>
		/// False when "Direct Controller Input" is off (the host sets it when the screen opens). With it off the local fighter reads Terraria's own
		/// gamepad input, which takes the first connected controller whatever door it was given here (PlayerInput.GamePadInput), so a controller
		/// that joined as P2-P4 could also drive P1; and P2-P4 have no input path at all. Then no door but P1's becomes a player: the controllers
		/// cannot join, NA does not cycle to HMN, and the rules line says <see cref="DirectInputNotice"/>. CPU and NA doors are not affected.
		/// </summary>
		public bool HumanPads = true;

		/// <summary>True while P2-P4 can open as players: the picked mode allows them and the controllers are read directly.</summary>
		public bool HumansMayJoin => MultiplayerAllowed && HumanPads;

		public const string DirectInputNotice = "Turn on Direct Controller Input for local multiplayer";

		/// <summary>The rules line when a controller asks to join and no door can take it (English, visible).</summary>
		public const string NoDoorNotice = "No free door: set a P2-P4 door to NA to join";

		/// <summary>The rules line when Steam's second entry of a player's controller asks to join (English, visible).</summary>
		public static string CopyNotice(int port) => $"That controller already plays as P{port + 1} (Steam Input shows it twice)";

		/// <summary>The rules line when the hand of a door set to NA presses A on nothing (English, visible).</summary>
		public static string ClosedDoorNotice(int port) => $"P{port + 1} is NA: confirm on its tab to play";

		/// <summary>
		/// Team battle (Melee's is_teams, toggled with A on the mode box in the modes for several players): every door wears its
		/// team's costume and X / Y of a free hand do nothing (try_costume_change needs is_teams == 0); each door keeps its own
		/// costume underneath. The plan carries the flag, teams and costumes to the optional native teams export.
		/// </summary>
		public bool Teams { get; private set; }

		/// <summary>A notice for the rules line (English), and the frames it has left.</summary>
		public string Notice { get; private set; }

		public int NoticeLeft { get; private set; }

		/// <summary>What ports 1..3 were when the screen opened (restored when a multiplayer mode is picked again).</summary>
		private readonly PortKind[] _openKinds = new PortKind[PortCount];

		/// <summary>True when the loaded engine exports mtb_set_slot_cpu (IMeleeMatchSetup.CpuSupported).</summary>
		public bool CpuSupported;

		/// <summary>
		/// cpu-focus phase A: the Experimental option "CPUs vs enemies" as it stood when the screen opened (the host sets it, like
		/// <see cref="HumanPads"/>). Off (the default): Terrasmash offers Human and Closed only, as before.
		/// </summary>
		public bool TerrasmashCpus;
		public bool TerrarianPvp;
		/// <summary>Saves the option on or off and answers what it is now.</summary>
		public Func<bool, bool> SavePvp;
		public bool HitBridgeOff;
		public string DuelNotice => (OfferPvp || Ports[0].IsTerrarian) && HitBridgeOff
			? "Enable Hit Bridge in settings for PvP"
			: OfferPvp && Notice != PvpFailure ? PvpHint : null;
		/// <summary>
		/// The line the marquee shows instead of the rules: why Start is refused, then a passing notice, then the PvP offer. The offer
		/// stands in for the plain "this mode refuses the Terrarian" notice, because it says what to press.
		/// </summary>
		public string Marquee => TerrarianPvp && HitBridgeOff ? DuelNotice ?? BlockedReason ?? Notice
			: BlockedReason ?? (Notice == TerrarianPick.ModeReason ? DuelNotice : null) ?? Notice ?? DuelNotice;
		private const string PvpFailure = "CHECK HIT BRIDGE AND PvP SETTINGS";
		public bool OfferPvp => !TerrarianPvp && (Ports[0].IsTerrarian ||
			(Rules == TerrasmashMode.Stock && Notice == TerrarianPick.ModeReason));
		public const string PvpHint = "PvP OFF - X or click here to enable";

		private bool TryEnablePvp(CssPort hand, bool shortcut)
		{
			if (hand.Index != 0 || hand.Carrying > 0) return false;
			// The same X takes it back in Terrasmash (Stock needs it on for the Terrarian to stay).
			if (shortcut && DuelCpu && Rules == TerrasmashMode.Terrasmash)
			{
				TerrarianPvp = SavePvp?.Invoke(false) != false;
				if (!TerrarianPvp) Say("Terrarian PvP OFF");
				return true;
			}
			if (!OfferPvp) return false;
			if (!shortcut && (Math.Abs(hand.CursorX - CssGeometry.RulesCenterX) > 15.5f
				|| Math.Abs(hand.CursorY - CssGeometry.RulesCenterY) > 1.4f)) return false;
			TerrarianPvp = SavePvp?.Invoke(true) == true;
			Say(!TerrarianPvp ? PvpFailure : DuelCpu && Rules == TerrasmashMode.Terrasmash ? "Terrarian PvP ON - X turns it off" : "Terrarian PvP ON");
			return true;
		}

		/// <summary>Terrasmash offers CPU doors now: the option was on when the screen opened and the engine exports the CPU AI. The plan copies this.</summary>
		public bool DuelCpu => TerrarianPvp && Ports[0].IsTerrarian;
		public bool TerrasmashCpusOpen => (TerrasmashCpus && CpuSupported) || DuelCpu;

		/// <summary>This CPU port will get Melee's Versus brain in the picked mode (the level bar is live, no "dummy" notice).</summary>
		public bool CpuHasBrain => DuelCpu || CpuAiGate.PortAi(Rules, CpuSupported, TerrasmashCpus); // cpu-focus-brain

		/// <summary>Why Start is refused while a CPU shares a Terrasmash plan with the Terrarian on P1 (English, visible).</summary>
		public const string TerrarianWithCpuReason = "PvP OFF - X or click here to enable";

		/// <summary>The rules line when the option is on in Terrasmash but this engine has no CPU AI, so the door steps to NA and not to CPU (English, visible).</summary>
		public const string CpuNeedsEngineNotice = "CPU NEEDS THE MELEE CPU AI: THIS ENGINE HAS NONE";

		/// <summary>
		/// The rules line when a CPU is added in Terrasmash with the Experimental option on (English, visible). Teams stay an explicit choice in
		/// this phase: without them the CPU's Versus brain fights P1 as well as the enemies, so the screen says how to avoid it.
		/// </summary>
		public const string TerrasmashCpuHint = "Experimental: CPUs may also attack you (use teams to avoid it)";

		/// <summary>One controller's state in one frame, for the mirror test: its buttons and its own stick.</summary>
		private struct PadState
		{
			public bool Valid;
			public PadButton Held;
			public int X, Y;

			public bool Neutral => Held == PadButton.None && X == 0 && Y == 0;

			public bool Same(in PadState o) => Held == o.Held && X == o.X && Y == o.Y;
		}

		/// <summary>
		/// A duplicate controller (Steam Input makes a second XInput pad that repeats the real one) shows what another pad showed a frame
		/// or two before. A state is a mirror if some OTHER pad had exactly that state this frame or in the one before it or the one
		/// before that.
		/// </summary>
		private const int MirrorWindow = 3; // css-start-mirror-window

		/// <summary>Each port's last <see cref="MirrorWindow"/> controller states, newest first: [port * MirrorWindow + age].</summary>
		private readonly PadState[] _pads = new PadState[PortCount * MirrorWindow];

		/// <summary>
		/// True when the pad of <paramref name="port"/> shows, this frame, something another pad shows or showed in the last two frames:
		/// the same buttons and the same stick, not at rest. Such a pad is a duplicate of the other one, not a second player, so its
		/// activity does not make its door used. Two real players are never identical for long (analog sticks), and a second real pad that
		/// moves on its own differs at once. Both ends of a matching pair are ignored (neither is known to be the real one); the real pad
		/// of a pair is port 0 or already a player in the usual case, and it never needed <see cref="CssPort.Used"/> to count.
		/// </summary>
		private bool Mirrored(int port)
		{
			PadState me = _pads[port * MirrorWindow];
			if (!me.Valid || me.Neutral)
				return false;
			for (int q = 0; q < PortCount; q++)
			{
				if (q == port)
					continue;
				for (int age = 0; age < MirrorWindow; age++)
				{
					PadState other = _pads[q * MirrorWindow + age];
					if (other.Valid && other.Same(me)) // css-start-mirror
						return true;
				}
			}
			return false;
		}

		/// <summary>
		/// The controller behind a port this frame (-1: none), from the host. A DIFFERENT controller behind a door from P2 on than the last
		/// one clears <see cref="CssPort.Used"/>: the player who used the door is not the one holding this pad. The same one coming back
		/// after a gap keeps it.
		/// </summary>
		public void SetHand(int port, int padIndex)
		{
			CssPort p = Ports[port];
			if (padIndex >= 0)
			{
				if (port > 0 && p.LastPad >= 0 && p.LastPad != padIndex)
					p.Used = false; // css-start-pad
				p.LastPad = padIndex;
			}
			p.PadIndex = padIndex;
			p.PadConnected = padIndex >= 0;
		}

		/// <summary>
		/// What the rules line says when a port becomes a CPU that will be a dummy (CpuAiGate.VersusAi is false:
		/// Boss Rush, or no mtb_set_slot_cpu). Terrasmash offers CPU only with the Experimental option (<see cref="TerrasmashCpusOpen"/>).
		/// English, visible. The CPU stays on the screen and in the plan, Start works, and the match creates it as a DUMMY
		/// of its fighter (agent:cpu-dummy, docs/TERRASMASH_MODES.md "CPU de entrenamiento": a real engine fighter on a
		/// neutral pad that takes hits, KOs and respawns; Common/Engine/CpuDummies.cs). Arena modes with the export use
		/// Melee's CPU instead of this line.
		/// </summary>
		public const string CpuSitsOutNotice = "CPU (DUMMY UNTIL THE MELEE AI ARRIVES)";

		/// <summary>Why "ready" stays off when only CPUs have fighters and the engine has no CPU AI (English, visible).</summary>
		public const string CpuOnlyReason = "CPUS ARE DUMMIES FOR NOW: PICK A FIGHTER FOR A HUMAN PLAYER TO START";

		/// <summary>Why "ready" stays off while a HUMAN door whose player is here (<see cref="CssPort.Joined"/>) has no fighter: that player would be left out of the match (English, visible).</summary>
		public static string PickFighterReason(int port) => $"P{port + 1}: PICK A FIGHTER OR SET THE DOOR TO NA";

		/// <summary>
		/// Why "ready" stays off when P1 is a CPU or NA but another human plays: the engine's local fighter (slot 0) reads port 0's
		/// keyboard and controller only (MeleeControls.ReadController), so the human promoted to slot 0 (CpuDummyRules.LocalPort) would be
		/// driven by P1's input and its own controller would do nothing (English, visible).
		/// </summary>
		public const string FirstPlayerReason = "P1 MUST BE HMN WITH A FIGHTER TO START";

		/// <summary>The random corner works only with all 25 unlocked (always, in this mod).</summary>
		public bool AllUnlocked = true;

		/// <summary>Random source for the random corner: n -> 0..n-1. Tests replace it.</summary>
		public Func<int, int> Random = n => System.Random.Shared.Next(n);

		public int Frame { get; private set; }

		/// <summary>Frames the "ready to fight" banner has been up (0 when hidden).</summary>
		public int ReadyFrames { get; private set; }

		public bool Finished { get; private set; }

		/// <summary>Set when <see cref="Finished"/>: true = Start, false = Back.</summary>
		public bool Started { get; private set; }

		/// <summary>The port whose Start (or A) was accepted.</summary>
		public int StartedBy { get; private set; } = -1;

		/// <summary>The held pad of each port at the frame Start was accepted (the Sheik rule reads A from it).</summary>
		public readonly PadButton[] HeldAtStart = new PadButton[PortCount];

		/// <summary>What each port holds in the frame being stepped, the ports after the one that presses Start included.</summary>
		private readonly PadButton[] _heldNow = new PadButton[PortCount];

		/// <summary>Why the banner is off although doors have fighters (for the rules line), or null.</summary>
		public string BlockedReason { get; private set; }

		/// <summary>Free controllers that could join as a player with A or Start; set by the host.</summary>
		public int JoinablePads;

		/// <summary>The controller sharing port 0 with a keyboard in use could take an NA door by holding Z; set by the host.</summary>
		public bool SharedJoinable;

		/// <summary>How long the shared controller holds Z on an NA tab to become that door's player (half a second).</summary>
		public const int SplitHoldFrames = 30;

		public CssSession()
		{
			for (int i = 0; i < PortCount; i++)
				Ports[i] = new CssPort { Index = i, CursorX = CssGeometry.CursorStartX(i), CursorY = CssGeometry.CursorStartY };
		}

		/// <summary>
		/// Sets up a port when the screen opens: its kind and controller (IMeleeMatchSetup.Ports), and the fighter it had
		/// (a cell, or -1). Every hand starts empty over its panel; a door with a fighter has its token on it, one without
		/// has it at home, and the hand takes it as soon as it rises over the portraits.
		/// </summary>
		public void InitPort(int port, PortKind kind, int padIndex, bool padConnected, int cell, int costume = 0)
		{
			CssPort p = Ports[port];
			p.Team = port % 3;
			p.OwnCostume = cell >= 0 && kind != PortKind.Closed ? CssCostume.Clamp(CellCharKind(cell), costume) : 0;
			p.Costume = p.OwnCostume;
			p.CostumeCell = kind == PortKind.Closed ? -1 : cell;
			_openKinds[port] = kind;
			p.Kind = kind;
			p.PadIndex = padIndex;
			p.PadConnected = padConnected;
			p.LastPad = padIndex;
			p.CursorX = CssGeometry.CursorStartX(port);
			p.CursorY = CssGeometry.CursorStartY;
			p.Carrying = -1;
			p.CarriedBy = -1;
			p.CpuSlider = -1;
			p.CpuSliderMouse = false;
			p.Cell = kind == PortKind.Closed ? -1 : cell;
			p.TokenPlaced = p.Cell >= 0;
			// A human that holds a fighter as the screen opens played the last Start (the way back from the stage select): a mode that then
			// refuses the fighter must not leave it out silently, so the door counts as used even if its player touches nothing.
			p.Used = kind == PortKind.Human && p.TokenPlaced; // css-start-resume
			p.BReleased = false;
			p.BHeldFrames = 0;
			p.PrevHeld = PadButton.None;
			if (p.TokenPlaced && CssGrid.TryGet(Cells, p.Cell, out CssCell at))
				(p.TokenX, p.TokenY) = at.TokenRest;
		}

		/// <summary>The mode stop's voice, as the screen plays it when that stop is shown (docs/CSS_MATCH_START.md 1.6, 3.2).</summary>
		public static int VoiceOf(TerrasmashMode rules) => TerrasmashModes.VoiceOf(rules);

		/// <summary>The opening voice (call once when the screen appears), and the port rule of the opening mode.</summary>
		public void Open()
		{
			Events.Add(new CssEvent(CssEventKind.ModeVoice, 0, VoiceOf(Rules)));
			ApplyPortRule(0);
			// boss-hits-debuffs-team (user 2026-10-15: "que sea por defecto que sea en equipo"): a Boss Rush screen opens in team battle with
			// every door on the same team (red: all the fighters against the bosses). A on the mode box and the team buttons still change it;
			// back from the stage select the plan's own teams are kept (RestoreFromPlan). Every other mode opens as before.
			if (Rules == TerrasmashMode.BossRush && !_restored && TeamsAllowed)
			{
				Teams = true;
				foreach (CssPort p in Ports)
				{
					p.Team = BossRushTeam;
					Wear(p);
				}
			}
		}

		/// <summary>The team every door of a Boss Rush screen opens on (0 = red).</summary>
		public const int BossRushTeam = 0;

		/// <summary>True once <see cref="RestoreFromPlan"/> gave the screen a Start's teams back.</summary>
		private bool _restored;

		/// <summary>Shows a notice on the rules line for <see cref="NoticeFrames"/> frames.</summary>
		public void Say(string notice)
		{
			Notice = notice;
			NoticeLeft = NoticeFrames;
		}

		/// <summary>
		/// The port rule of the picked mode: Terrasmash closes P2-P4 (their tokens go home, whoever carried them lets go;
		/// the hands stay with their controllers); a multiplayer mode gives P2-P4 back what they were when the screen
		/// opened. Terrasmash also closes every CPU port, including one carried from Stock, Time or Stamina, and remembers
		/// that close so a later mode does not put the CPU back. Every change is a KindChanged event, so the host keeps
		/// the setup in step.
		/// </summary>
		private void ApplyPortRule(int byPort)
		{
			bool refusedPads = false;
			for (int d = 0; d < PortCount; d++)
			{
				CssPort door = Ports[d];
				PortKind want = d > 0 && !MultiplayerAllowed ? PortKind.Closed : d > 0 ? _openKinds[d] : door.Kind;
				// Direct Controller Input off: a controller cannot be P2-P4 (see HumanPads); a CPU or an NA door is left as it is.
				bool noPads = d > 0 && want == PortKind.Human && !HumanPads;
				if (noPads)
					want = PortKind.Closed;
				if (!TerrasmashModes.AllowsCpuSelect(Rules, TerrasmashCpusOpen) && (want == PortKind.Cpu || door.Kind == PortKind.Cpu))
				{
					want = PortKind.Closed;
					_openKinds[d] = PortKind.Closed;
				}
				if (door.Kind == want)
					continue;
				if (noPads)
					refusedPads = true;
				if (door.CarriedBy >= 0)
				{
					Ports[door.CarriedBy].Carrying = -1;
					door.CarriedBy = -1;
				}
				if (door.Carrying >= 0)
				{
					Ports[door.Carrying].CarriedBy = -1;
					door.Carrying = -1;
				}
				door.Kind = want;
				ClearFighter(door);
				if (want == PortKind.Human)
				{
					door.CursorX = CssGeometry.CursorStartX(d);
					door.CursorY = CssGeometry.CursorStartY;
					door.BReleased = false;
				}
				Events.Add(new CssEvent(CssEventKind.KindChanged, d, (int)want));
			}
			if (refusedPads)
				Say(DirectInputNotice);
			// A Terrarian token the owner or the mode does not allow goes home (P2-P4 and CPUs included).
			foreach (CssPort p in Ports)
				if (p.Kind != PortKind.Closed && p.TokenPlaced && !TerrarianPick.MayLand(p.Index, p.Kind, p.Cell, Rules, TerrarianPvp))
				{
					ClearFighter(p);
					Say(TerrarianPick.RefuseReason(p.Index, p.Kind, Rules));
				}
			if (!TerrasmashModes.AllowsCpuSelect(Rules, TerrasmashCpusOpen) && Notice == CpuSitsOutNotice)
			{
				Notice = null;
				NoticeLeft = 0;
			}
		}

		/// <summary>The door's token goes home with no fighter: sel_icon 0x19, so the costume restarts at 0 and the next fighter
		/// it reaches is a new one for the costume rule (8025DB34).</summary>
		private void ClearFighter(CssPort door)
		{
			door.Cell = -1;
			door.TokenPlaced = false;
			door.CostumeCell = -1;
			door.OwnCostume = 0;
			Wear(door);
		}

		// ---------------------------------------------------------------- the predicate

		/// <summary>Doors that would play: not closed, with a fighter.</summary>
		public int ParticipantCount
		{
			get
			{
				int n = 0;
				foreach (CssPort p in Ports)
					if (p.HasFighter)
						n++;
				return n;
			}
		}

		/// <summary>
		/// "Ready to fight": no hand carries a token and enough doors have a fighter. A CPU never blocks it: without CPU
		/// slots in the engine it sits the match out (<see cref="CpuSitsOutNotice"/>; the starter is told by the plan). Only
		/// then, a match needs a HUMAN with a fighter (a CPU alone would leave nobody to create), and:
		///  - every HUMAN door whose player is here (<see cref="CssPort.Joined"/>: P1 always; P2-P4 while their controller is
		///    connected AND has been used in this screen: a press, a move of the hand, a join, or the door set to HMN) has a fighter.
		///    Melee gives no "Ready" while a human has not chosen; here that player would be left out in silence (CssStart.PlanOf leaves
		///    the door without a fighter, and no slot is created for it). A Human door without a hand never joined, and one whose pad
		///    is connected but untouched (a spare or phantom pad) is not a player: neither blocks, and neither is in the match, as
		///    before. An NA door and a CPU do not block either;
		///  - P1 is that human (<see cref="FirstPlayerReason"/>). With P1 as CPU or NA the creation promotes the first human with a
		///    fighter to the local slot (CpuDummyRules.LocalPort), which reads port 0's input only. A P1 that is Human with a hand
		///    and no fighter is already refused by the rule above.
		/// The reason is shown on the rules line (<see cref="BlockedReason"/>) and Start buzzes.
		/// </summary>
		public bool Ready
		{
			get
			{
				BlockedReason = null;
				foreach (CssPort p in Ports)
					if (p.HasHand && p.Present && p.Joined && p.Carrying >= 0) // tp1-mirror-ready
						return false;
				if (Ports[0].IsTerrarian && Rules == TerrasmashMode.Stock && (!TerrarianPvp || ParticipantCount < 2))
				{
					BlockedReason = !TerrarianPvp ? PvpHint : "Pick a rival on P2-P4";
					return false;
				}
				if (ParticipantCount < MinParticipants)
					return false;
				if (Teams && TerrasmashModes.HasMatchEnd(Rules) && TerrasmashModes.TeamsCanWin(Rules))
				{
					// Melee's VS modes require opponents; TERRASMASH allows a cooperative world party, and so does the BOSS RUSH (task
					// boss-hits-debuffs-team, user 2026-10-15: "Boss rush no deja dar listo en equipo"): every fighter against the bosses.
					int firstTeam = -1;
					bool opponents = false;
					foreach (CssPort p in Ports)
						if (p.HasFighter)
						{
							if (firstTeam < 0) firstTeam = p.Team;
							else if (p.Team != firstTeam) opponents = true;
						}
					if (!opponents)
					{
						BlockedReason = "Choose at least two different teams.";
						return false;
					}
				}
				// The NPC-only option still needs a native fighter on P1 when PvP is off.
				if (!TerrarianPvp && Rules == TerrasmashMode.Terrasmash && TerrasmashCpusOpen && Ports[0].Kind == PortKind.Human && Ports[0].HasFighter && TerrarianPick.IsCell(Ports[0].Cell)) // cpu-focus-terrarian
					foreach (CssPort c in Ports)
						if (c.Index > 0 && c.Kind == PortKind.Cpu && c.HasFighter)
						{
							BlockedReason = TerrarianWithCpuReason;
							return false;
						}
				{ // The host still requires a local human, even when native CPU AI is available.
					foreach (CssPort p in Ports)
						if (p.HasFighter && p.Kind != PortKind.Cpu)
						{
							// A human plays: nobody else who is here may be left out, and the local slot must be port 0's.
							foreach (CssPort h in Ports)
								if (h.Kind == PortKind.Human && h.Joined && !h.HasFighter) // css-start-human
								{
									BlockedReason = PickFighterReason(h.Index);
									return false;
								}
							if (Ports[0].Kind != PortKind.Human || !Ports[0].HasFighter) // css-start-p1
							{
								BlockedReason = FirstPlayerReason;
								return false;
							}
							return true;
						}
					BlockedReason = CpuSupported ? "PICK A FIGHTER FOR A HUMAN PLAYER TO START" : CpuOnlyReason;
					return false;
				}
			}
		}

		/// <summary>
		/// True for a door whose controller must do nothing: P2-P4 while the mode is one player per PC (Terrasmash) and the
		/// door is closed. Its hand is not drawn and reads no buttons (a friend's controller left on the desk can neither
		/// start P1's match nor change the mode); what it holds is still tracked, so a button held across a mode change is
		/// not a fresh press.
		/// </summary>
		public bool Muted(CssPort p) => p.Index > 0 && p.Kind == PortKind.Closed && !MultiplayerAllowed;

		// ---------------------------------------------------------------- one frame

		public void Step(CssPadFrame[] input)
		{
			if (Finished)
				return;
			Frame++;
			Events.Clear();
			if (NoticeLeft > 0 && --NoticeLeft == 0)
				Notice = null;

			// Every hand's controller state, newest first: the mirror test compares a pad with the others over the last few frames.
			for (int i = 0; i < PortCount; i++)
			{
				for (int age = MirrorWindow - 1; age > 0; age--)
					_pads[i * MirrorWindow + age] = _pads[i * MirrorWindow + age - 1];
				CssPadFrame g = i < input.Length ? input[i] : default;
				_pads[i * MirrorWindow] = g.Present && Ports[i].HasHand
					? new PadState { Valid = true, Held = g.PadHeld, X = g.PadStickX, Y = g.PadStickY } // css-start-mirror-pad
					: default;
				_heldNow[i] = g.Present && Ports[i].HasHand && !Muted(Ports[i]) ? g.Held : PadButton.None;
			}

			for (int i = 0; i < PortCount; i++)
			{
				CssPort p = Ports[i];
				if (p.LandTimer > 0)
					p.LandTimer--;
				if (!p.HasHand)
					continue;
				CssPadFrame f = i < input.Length ? input[i] : default;
				if (Muted(p))
				{
					p.Present = false;
					p.PrevHeld = f.Present ? f.Held : PadButton.None;
					p.PrevPadHeld = f.Present ? f.PadHeld : PadButton.None;
					continue;
				}
				p.Present = f.Present;
				if (!f.Present)
				{
					p.PrevHeld = PadButton.None;
					p.CpuSlider = -1;
					p.CpuSliderMouse = false;
					continue;
				}
				PadButton pressed = f.Held & ~p.PrevHeld;
				PadButton padPressed = f.PadHeld & ~p.PrevPadHeld;
				p.PrevHeld = f.Held;
				p.PrevPadHeld = f.PadHeld;
				StepHand(p, f, pressed, padPressed);
				if (Finished)
					return;
			}

			foreach (CssPort p in Ports)
				if (p.CarriedBy >= 0)
				{
					CssPort hand = Ports[p.CarriedBy];
					p.TokenX = hand.CursorX + CssGeometry.HeldTokenDx;
					p.TokenY = hand.CursorY + CssGeometry.HeldTokenDy;
				}

			ReadyFrames = Ready ? ReadyFrames + 1 : 0;
		}

		private void StepHand(CssPort p, in CssPadFrame f, PadButton pressed, PadButton padPressed)
		{
			// Motion: the stick, or the mouse (port 0) which puts the fingertip where it points.
			if (f.PointerMoved)
			{
				p.CursorX = CssGeometry.ClampCursorX(f.PointerX - FingertipDx);
				p.CursorY = CssGeometry.ClampCursorY(f.PointerY - FingertipDy);
			}
			var (dx, dy) = CssGeometry.CursorDelta(f.StickX, f.StickY);
			p.CursorX = CssGeometry.ClampCursorX(p.CursorX + dx);
			p.CursorY = CssGeometry.ClampCursorY(p.CursorY + dy);
			// A press or a move of the hand means someone is behind this controller (Ready: an untouched pad is not a player), unless the
			// pad only repeats another one (Mirrored). Buttons held when the screen opened or when the hand appeared are primed
			// (PrimeHeld), so they are not presses.
			if (!p.Used && (pressed != PadButton.None || dx != 0f || dy != 0f || f.PointerMoved) && !Mirrored(p.Index)) // css-start-used
				p.Used = true;
			// terrarian-p1 (Astra review 1, the mirror finding; the idle / mirror pad rules of css-start-ready): a P2-P4 hand nobody has used
			// is not a player, so it does nothing but move. A duplicate pad repeating P1's A over a portrait used to place ITS OWN door's
			// token there (an empty hand's A on a portrait), and that door then joined the match as a partner driven by the duplicate: a
			// second fighter copying P1 (or the Terrarian's own pad). Its auto pick-up of its own token, its B, X / Y and Start go the same
			// way. A real player's first touch makes the door used in this very frame (above), so it acts at once.
			if (p.Index > 0 && !p.Used) // tp1-mirror
				return;

			// B held: leave after 30 frames, once B has been released since the screen opened.
			if ((f.Held & PadButton.B) != 0)
			{
				if (p.BReleased && ++p.BHeldFrames > CssGeometry.BackHoldFrames)
				{
					Leave(p.Index);
					return;
				}
			}
			else
			{
				p.BReleased = true;
				p.BHeldFrames = 0;
			}

			// A free hand over the portraits holds its own door's token while that token has no fighter (the screen hands
			// the token to the cursor; below y 0.2 it goes home again).
			if (p.Carrying < 0 && p.Kind != PortKind.Closed && !p.TokenPlaced && p.CarriedBy < 0
			    && p.CursorY >= CssGeometry.TokenReturnY)
				Carry(p, p);

			// X / Y with an empty hand: the next / previous costume of the fighter the hand's own token rests on (try_costume_change:
			// the own token placed, never in team battle), skipping what other open doors already have. With a token in the
			// hand, StepCarrying recolours THAT token (the carry path).
			if ((pressed & PadButton.X) != 0 && TryEnablePvp(p, true)) return;
			if (p.Carrying < 0 && p.HasFighter && !Teams && (pressed & (PadButton.X | PadButton.Y)) != 0)
				ChangeCostume(p, (pressed & PadButton.X) != 0 ? 1 : -1);

			if (p.Carrying >= 0)
				StepCarrying(p, pressed);
			else
				StepEmpty(p, pressed);

			if (Finished)
				return;
			// MOD: the controller sharing P1 with a keyboard or mouse in use takes an NA door by HOLDING Z on that door's
			// tab for half a second. Nothing else on the screen uses Z, and holding it is deliberate (verification N-3: a
			// Start there used to split instead of starting).
			int splitDoor = -1;
			if (f.Shared && MultiplayerAllowed && p.Index == 0 && p.Carrying < 0 && p.PadIndex >= 0 && (f.PadHeld & PadButton.Z) != 0)
				for (int d = 1; d < PortCount; d++)
					if (Ports[d].Kind == PortKind.Closed && CssGeometry.KindTabHit[d].Contains(p.CursorX, p.CursorY))
					{
						splitDoor = d;
						break;
					}
			if (splitDoor < 0)
			{
				p.SplitHoldFrames = 0;
				p.SplitDoor = -1;
			}
			else
			{
				if (splitDoor != p.SplitDoor)
				{
					p.SplitDoor = splitDoor;
					p.SplitHoldFrames = 0;
				}
				if (++p.SplitHoldFrames >= SplitHoldFrames)
				{
					p.SplitHoldFrames = 0;
					p.SplitDoor = -1;
					JoinDoor(Ports[splitDoor], p.PadIndex, f.PadHeld);
					return;
				}
			}
			// Start always means Start: with "ready to fight" it begins the match, wherever the hand is.
			if ((pressed & PadButton.Start) != 0)
				TryStart(p.Index);
		}

		/// <summary>
		/// What a port's controller already holds when the screen opens (or when it becomes a hand): those buttons count as
		/// held, not as presses, so a Start or Enter still down from before cannot start or pick anything.
		/// </summary>
		public void PrimeHeld(int port, PadButton held, PadButton padHeld)
		{
			Ports[port].PrevHeld = held;
			Ports[port].PrevPadHeld = padHeld;
			if ((held & PadButton.B) != 0)
				Ports[port].BReleased = false;
		}

		private void StepCarrying(CssPort hand, PadButton pressed)
		{
			CssPort token = Ports[hand.Carrying];
			float tx = hand.CursorX + CssGeometry.HeldTokenDx, ty = hand.CursorY + CssGeometry.HeldTokenDy;
			token.TokenX = tx;
			token.TokenY = ty;

			// Below the portraits: the token goes back to its panel (no fighter), the hand empties. The token is nobody's any
			// more (Release clears both sides: verification §P, the "ghost" token READY used to ignore); with sel_icon 0x19 the
			// screen's 8025DB34 restarts the costume at 0 and forgets the fighter it was picked for.
			if (hand.CursorY < CssGeometry.TokenReturnY)
			{
				Release(hand);
				ClearFighter(token);
				Events.Add(new CssEvent(CssEventKind.Sound, hand.Index, 0xB8));
				return;
			}

			// Hovering a portrait is the screen's sel_icon: that fighter shows in the panel and, when it is another fighter than
			// the costume was picked for, the costume restarts at the first free one (8025DB34). Off the portraits, sel_icon_prev
			// goes to 0x19 (mncharsel.c 2770-2790).
			if ((pressed & PadButton.A) != 0 && TryEnablePvp(hand, false)) return;
			int hover = CssGrid.HitTest(Cells, tx, ty);
			if (hover >= 0 && !TerrarianPick.MayLand(token.Index, token.Kind, hover, Rules, TerrarianPvp))
			{
				// The cursor may cross the cell. The token keeps its previous fighter; confirm is what refuses.
				Say(TerrarianPick.RefuseReason(token.Index, token.Kind, Rules));
			}
			else if (hover >= 0)
				Hover(token, hover);
			else
				token.CostumeCell = -1;

			if ((pressed & PadButton.A) == 0)
			{
				// mncharsel.c 2790-2800 (cancel_or_costume): X / Y over a portrait change the CARRIED door's costume, a CPU's too.
				if (hover >= 0 && (pressed & (PadButton.X | PadButton.Y)) != 0)
					ChangeCostume(token, (pressed & PadButton.X) != 0 ? 1 : -1);
				return;
			}
			if (AllUnlocked && CssGrid.OnRandomCorner(tx, ty))
			{
				Place(hand, token, Random(Cells.Length), randomCorner: true); // tp1-random
				return;
			}
			if (hover >= 0)
				Place(hand, token, hover);
		}

		private void StepEmpty(CssPort hand, PadButton pressed)
		{
			NoteTerrarianPass(hand, hand.Index, hand.Kind);
			bool a = (pressed & PadButton.A) != 0;
			bool b = (pressed & PadButton.B) != 0;
			// Melee's grabbed CPU slider (mncharsel.c updateGrabbedSlider): the fingertip's x is the knob until A lets go.
			if (hand.CpuSlider >= 0)
			{
				SlideCpuLevel(hand, a, b);
				return;
			}
			// B / right click on the bar lowers one notch (the 1P down button's direction). It does not wrap, and it does
			// not recall the token: the bar is what the fingertip is on.
			if (b && TryLowerCpuLevel(hand))
				return;
			if (b && hand.Cell >= 0 && hand.TokenPlaced && hand.CarriedBy < 0)
			{
				// B recalls your placed token to the hand.
				hand.TokenPlaced = false;
				Carry(hand, hand);
				Events.Add(new CssEvent(CssEventKind.Sound, hand.Index, 0xB7));
				return;
			}
			if (!a)
				return;

			float x = hand.CursorX, y = hand.CursorY;
			if (CssGeometry.OnBack(x, y))
			{
				Leave(hand.Index);
				return;
			}
			if (CssGeometry.OnModeName(x, y))
			{
				ToggleTeams(hand.Index);
				return;
			}
			if (TryEnablePvp(hand, false)) return;
			if (TrySetOrGrabCpuLevel(hand))
				return;
			if (Teams)
				for (int d = 0; d < PortCount; d++)
					if (Ports[d].Kind != PortKind.Closed && CssGeometry.TeamButtonHit[d].Contains(x, y))
					{
						Ports[d].Team = (Ports[d].Team + 1) % 3;
						Wear(Ports[d]);
						hand.CursorY = -3.4f;
						Events.Add(new CssEvent(CssEventKind.MenuSound, hand.Index, 2));
						return;
					}
			for (int d = 0; d < PortCount; d++)
				if (CssGeometry.KindTabHit[d].Contains(x, y))
				{
					CycleKind(hand, Ports[d]);
					return;
				}

			// A token under the fingertip: a CPU's first (they may sit on yours), then yours (humans move their own).
			var (fx, fy) = hand.Fingertip;
			for (int pass = 0; pass < 2; pass++)
			foreach (CssPort t in Ports)
			{
				if (t.Kind == PortKind.Closed || !t.TokenPlaced || t.CarriedBy >= 0)
					continue;
				if (pass == 0 ? t.Kind != PortKind.Cpu || t == hand : t != hand)
					continue;
				float ddx = t.TokenX - fx, ddy = t.TokenY - fy;
				if (ddx * ddx + ddy * ddy <= PickRadius * PickRadius)
				{
					t.TokenPlaced = false;
					Carry(hand, t);
					Events.Add(new CssEvent(CssEventKind.Sound, hand.Index, 0xB7));
					return;
				}
			}

			// MOD: A on a portrait with an empty hand moves your own token straight there (an open door only).
			float px = x + CssGeometry.HeldTokenDx, py = y + CssGeometry.HeldTokenDy;
			int cell = hand.Kind == PortKind.Closed ? -1 : CssGrid.HitTest(Cells, px, py);
			if (cell >= 0)
			{
				Place(hand, hand, cell);
				return;
			}
			if (hand.Kind != PortKind.Closed && AllUnlocked && CssGrid.OnRandomCorner(px, py))
				Place(hand, hand, Random(Cells.Length), randomCorner: true); // tp1-random
			else if (hand.Kind == PortKind.Closed && hand.Index > 0 && HumansMayJoin)
				Say(ClosedDoorNotice(hand.Index)); // closed-door-says
		}

		/// <summary>
		/// The bar is live only while this CPU will get Melee's Versus brain. The CSS itself opens in single player
		/// (CssSystem.Open); Start copies this port's level into the plan, and that plan is what the local engine reads.
		/// </summary>
		private bool CpuLevelSelectable(int port)
			=> Ports[port].Kind == PortKind.Cpu && CpuHasBrain;

		private void CommitCpuLevel(CssPort door, int level, int handPort)
		{
			int next = CssGeometry.ClampCpuLevel(level);
			if (next == door.CpuLevel)
				return;
			door.CpuLevel = CssGeometry.ClampCpuLevel(level);
			Events.Add(new CssEvent(CssEventKind.MenuSound, handPort, 2));
		}

		private void SlideCpuLevel(CssPort hand, bool a, bool b)
		{
			int d = hand.CpuSlider;
			if ((uint)d >= PortCount || !CpuLevelSelectable(d))
			{
				hand.CpuSlider = -1;
				hand.CpuSliderMouse = false;
				return;
			}
			CssPort door = Ports[d];
			CommitCpuLevel(door, CssGeometry.CpuLevelFromBarX(d, hand.Fingertip.X), hand.Index);
			if (b)
				CommitCpuLevel(door, CssGeometry.StepCpuLevel(door.CpuLevel, -1), hand.Index);
			bool release = b || (hand.CpuSliderMouse ? (hand.PrevHeld & PadButton.A) == 0 : a);
			if (!release)
				return;
			bool mouse = hand.CpuSliderMouse;
			hand.CpuSlider = -1;
			hand.CpuSliderMouse = false;
			// Melee plays 0xB7 when A lets go of the knob. A mouse release is the end of the drag; the move sound already
			// marked each notch it crossed.
			if (!mouse)
				Events.Add(new CssEvent(CssEventKind.Sound, hand.Index, 0xB7));
		}

		/// <summary>B on a notch or the knob: one step down, clamped at 1. True when the press was on a bar, even at the floor.</summary>
		private bool TryLowerCpuLevel(CssPort hand)
		{
			var (x, y) = hand.Fingertip;
			for (int d = 0; d < PortCount; d++)
			{
				if (!CpuLevelSelectable(d))
					continue;
				if (CssGeometry.CpuLevelNotchAt(d, x, y) == 0 && !CssGeometry.CpuLevelHandleHit(d, Ports[d].CpuLevel, x, y))
					continue;
				CommitCpuLevel(Ports[d], CssGeometry.StepCpuLevel(Ports[d].CpuLevel, -1), hand.Index);
				return true;
			}
			return false;
		}

		/// <summary>
		/// A on another notch sets that level. A on the knob grabs it (mncharsel.c:3178-3188, sound 0xB7). The mouse also
		/// grabs when it sets a notch, so holding the button and moving keeps sliding; letting go drops it.
		/// </summary>
		private bool TrySetOrGrabCpuLevel(CssPort hand)
		{
			bool mouse = (hand.PrevHeld & PadButton.A) != 0 && (hand.PrevPadHeld & PadButton.A) == 0;
			var (x, y) = hand.Fingertip;
			for (int d = 0; d < PortCount; d++)
			{
				if (!CpuLevelSelectable(d))
					continue;
				int notch = CssGeometry.CpuLevelNotchAt(d, x, y);
				bool knob = CssGeometry.CpuLevelHandleHit(d, Ports[d].CpuLevel, x, y);
				if (notch == 0 && !knob)
					continue;
				bool other = notch != 0 && notch != Ports[d].CpuLevel;
				if (other)
					CommitCpuLevel(Ports[d], notch, hand.Index);
				// The mouse drags from the press (a notch sets, then the hold slides). A controller tap on another
				// notch only sets it; A on the knob grabs until the next A.
				if (mouse || !other)
				{
					hand.CpuSlider = d;
					hand.CpuSliderMouse = mouse;
					if (!mouse)
						Events.Add(new CssEvent(CssEventKind.Sound, hand.Index, 0xB7));
				}
				return true;
			}
			return false;
		}

		private void Carry(CssPort hand, CssPort token)
		{
			hand.CpuSlider = -1;
			hand.CpuSliderMouse = false;
			hand.Carrying = token.Index;
			token.CarriedBy = hand.Index;
			token.TokenX = hand.CursorX + CssGeometry.HeldTokenDx;
			token.TokenY = hand.CursorY + CssGeometry.HeldTokenDy;
		}

		/// <summary>The hand lets go of the token it carries: both links go (the token's CarriedBy too).</summary>
		private void Release(CssPort hand)
		{
			if (hand.Carrying < 0)
				return;
			CssPort token = Ports[hand.Carrying];
			if (token.CarriedBy == hand.Index)
				token.CarriedBy = -1;
			hand.Carrying = -1;
		}

		/// <summary>An empty hand crossing the Terrarian cell says why, and does not change the token.</summary>
		private void NoteTerrarianPass(CssPort hand, int tokenPort, PortKind tokenKind)
		{
			if (hand.Kind == PortKind.Closed)
				return;
			float tx = hand.CursorX + CssGeometry.HeldTokenDx, ty = hand.CursorY + CssGeometry.HeldTokenDy;
			if (!CssGrid.Terrarian.Hit.Contains(tx, ty) || TerrarianPick.MayLand(tokenPort, tokenKind, TerrarianPick.CellIndex, Rules, TerrarianPvp))
				return;
			Say(TerrarianPick.RefuseReason(tokenPort, tokenKind, Rules));
		}


		private void Place(CssPort hand, CssPort token, int cell, bool randomCorner = false)
		{
			if (!TerrarianPick.MayLand(token.Index, token.Kind, cell, Rules, TerrarianPvp)) // tp1-owner
			{
				// The token stays where it was: no place, no bounce, no other fighter.
				Say(TerrarianPick.RefuseReason(token.Index, token.Kind, Rules));
				Events.Add(new CssEvent(CssEventKind.MenuSound, hand.Index, 3));
				return;
			}
			if (!CssGrid.TryGet(Cells, cell, out CssCell at))
				return;
			if (token.CarriedBy >= 0)
			{
				// Whoever carried it lets go.
				Ports[token.CarriedBy].Carrying = -1;
				token.CarriedBy = -1;
			}
			hand.Carrying = -1;
			// The random corner (mncharsel.c 2680-2697): a random costume nobody else has, which survives only when the random
			// fighter is the one the costume was picked for (8025DB34 then restarts any other at the first free one).
			if (randomCorner && cell == token.CostumeCell)
				token.OwnCostume = RandomFreeCostume(token, cell);
			token.TokenPlaced = true;
			(token.TokenX, token.TokenY) = at.TokenRest;
			token.LandTimer = LandFrames;
			// A different fighter than the costume was picked for: the first costume nobody else has (8025DB34); the same
			// fighter keeps it. In team battle the door wears its team's colour over it.
			Hover(token, cell);
			// The announcer calls the name: the cell's sound with the 4th argument sel + 0x8A. The Terrarian has none.
			if (at.NameSfx != 0)
				Events.Add(new CssEvent(CssEventKind.Sound, token.Index, at.NameSfx, cell + 0x8A));
			Events.Add(new CssEvent(CssEventKind.TokenPlaced, token.Index, cell));
		}

		/// <summary>HMN -> CPU -> NA -> HMN; a port with no controller (port 0 always has the keyboard) goes NA -> CPU.
		/// Terrasmash (<paramref name="cpuAllowed"/> false) is HMN -> NA -> HMN, a carried CPU steps to NA, and a port
		/// that cannot be human stays NA.</summary>
		public static PortKind NextKind(PortKind k, bool canBeHuman, bool cpuAllowed = true)
		{
			if (!cpuAllowed)
			{
				if (k == PortKind.Closed)
					return canBeHuman ? PortKind.Human : PortKind.Closed;
				return PortKind.Closed;
			}
			return k switch
			{
				PortKind.Human => PortKind.Cpu,
				PortKind.Cpu => PortKind.Closed,
				_ => canBeHuman ? PortKind.Human : PortKind.Cpu,
			};
		}

		private void CycleKind(CssPort hand, CssPort door)
		{
			if (door.Index > 0 && !MultiplayerAllowed)
			{
				// Terrasmash is one player per PC: the tab buzzes and the rules line says why.
				Say(TerrasmashModes.OnePlayerNotice);
				Events.Add(new CssEvent(CssEventKind.MenuSound, hand.Index, 3));
				return;
			}
			bool canBeHuman = door.Index == 0 || ((door.PadConnected || door.PadWaiting) && HumanPads); // tab-slot-pad
			PortKind old = door.Kind;
			if (door.Index > 0 && door.PadConnected && !HumanPads && old == PortKind.Closed)
				Say(DirectInputNotice);   // a controller is here for this door but cannot play: the rules line says why
			PortKind next = NextKind(old, canBeHuman, TerrasmashModes.AllowsCpuSelect(Rules, TerrasmashCpusOpen));
			// Whatever the door's token was doing, it stops.
			if (door.CarriedBy >= 0)
			{
				Ports[door.CarriedBy].Carrying = -1;
				door.CarriedBy = -1;
			}
			if (door.Carrying >= 0)
			{
				Ports[door.Carrying].CarriedBy = -1;
				door.Carrying = -1;
			}
			door.Kind = next;
			if (next == PortKind.Closed)
			{
				ClearFighter(door);
				Events.Add(new CssEvent(CssEventKind.Sound, hand.Index, 0xBA));
				if (old == PortKind.Human && Rules == TerrasmashMode.Terrasmash && TerrasmashCpus && !CpuSupported)
					Say(CpuNeedsEngineNotice); // cpu-focus-engine-notice
			}
			else
			{
				if (old == PortKind.Closed)
					Events.Add(new CssEvent(CssEventKind.Sound, hand.Index, 0xB9));
				else
					Events.Add(new CssEvent(CssEventKind.MenuSound, hand.Index, 2));
				if (next == PortKind.Cpu && TerrarianPick.IsCell(door.Cell))
					ClearFighter(door);   // P1 becoming a CPU gives the Terrarian token back; it is not a CPU fighter
				if (next == PortKind.Human)
				{
					door.Used = true;   // css-start-cycle: a hand set the door to HMN
					door.CursorX = CssGeometry.CursorStartX(door.Index);
					door.CursorY = CssGeometry.CursorStartY;
					door.BReleased = false;
					if (!door.TokenPlaced && door.HasHand && door.Carrying < 0)
						Carry(door, door);
				}
				else if (!door.TokenPlaced)
				{
					// A new CPU starts on the fighter of the hand that switched it on (Mario if it has none). Never the Terrarian.
					int cell = hand.Cell >= 0 && !TerrarianPick.IsCell(hand.Cell) ? hand.Cell : 1;
					if ((uint)cell >= (uint)Cells.Length)
						cell = 1;
					door.Cell = cell;
					door.TokenPlaced = true;
					(door.TokenX, door.TokenY) = Cells[cell].TokenRest;
					door.CostumeCell = cell;
					door.OwnCostume = FirstFreeCostume(door, cell);
					Wear(door);
				}
				if (next == PortKind.Cpu && !CpuHasBrain)
					Say(CpuSitsOutNotice);
				else if (next == PortKind.Cpu && Rules == TerrasmashMode.Terrasmash && TerrasmashCpusOpen)
					Say(DuelCpu ? "Terrarian PvP - CPU level 1 to 9" : TerrasmashCpuHint); // cpu-focus-team-hint
			}
			Events.Add(new CssEvent(CssEventKind.KindChanged, door.Index, (int)next));
		}

		/// <summary>
		/// A controller becomes the player of <paramref name="door"/> (an NA door opens as HMN with that controller): the
		/// shared-P1 gesture, or a free controller pressing A / Start (the host calls this). The hand starts over its panel.
		/// <paramref name="heldNow"/> is what that controller holds now: it counts as held, so the press that joined
		/// (A or Start) does not also pick or start on the next frame. <paramref name="byPlayer"/> is false for a controller that
		/// joined only by being plugged in: the door opens, but nobody has used it yet (<see cref="CssPort.Used"/>).
		/// </summary>
		public void JoinDoor(CssPort door, int padIndex, PadButton heldNow = PadButton.A, bool byPlayer = true)
		{
			if (!MultiplayerAllowed || door.Index == 0)
			{
				Say(TerrasmashModes.OnePlayerNotice);
				Events.Add(new CssEvent(CssEventKind.MenuSound, door.Index, 3));
				return;
			}
			if (!HumanPads)
			{
				Say(DirectInputNotice);
				Events.Add(new CssEvent(CssEventKind.MenuSound, door.Index, 3));
				return;
			}
			door.Kind = PortKind.Human;
			door.PadIndex = padIndex;
			door.PadConnected = true;
			door.LastPad = padIndex; // css-start-join-pad
			if (byPlayer) door.Used = true; // css-start-join
			door.CursorX = CssGeometry.CursorStartX(door.Index);
			door.CursorY = CssGeometry.CursorStartY;
			Release(door);
			door.BReleased = false;
			door.PrevHeld = heldNow;
			door.PrevPadHeld = heldNow;
			Events.Add(new CssEvent(CssEventKind.Sound, door.Index, 0xB9));
			Events.Add(new CssEvent(CssEventKind.PadJoin, door.Index, padIndex));
			Events.Add(new CssEvent(CssEventKind.KindChanged, door.Index, (int)PortKind.Human));
		}

		/// <summary>The door a free controller joins: its own (1..3) if that door is NA, else the lowest NA door; -1 = none.</summary>
		public int DoorForFreePad(int padIndex)
		{
			if (!MultiplayerAllowed)
				return -1;
			if (padIndex >= 1 && padIndex < PortCount && Ports[padIndex].Kind == PortKind.Closed)
				return padIndex;
			for (int d = 1; d < PortCount; d++)
				if (Ports[d].Kind == PortKind.Closed)
					return d;
			return -1;
		}

		/// <summary>True when A on the mode box toggles team battle: Melee offers it in its VS match types only (mncharsel.c
		/// 2975-2990); TERRASMASH also uses the engine's teams without an arena match end.</summary>
		public bool TeamsAllowed => MultiplayerAllowed && (TerrasmashModes.HasMatchEnd(Rules) || Rules == TerrasmashMode.Terrasmash);

		/// <summary>
		/// A on the mode box: team battle on / off (mncharsel.c 2985-3026: is_teams = (is_teams + 1) and 1, sfxMove). Turning it
		/// on writes no costume (the doors wear their team's colour over their own); turning it off gives every door its own
		/// costume back, and only a door that now duplicates another (same fighter, same costume) restarts from 0 to the first
		/// free one, in door order (isDuplicateCostumeCached / isDuplicateCostumeWith).
		/// </summary>
		public void ToggleTeams(int port)
		{
			if (!TeamsAllowed)
				return;
			SetTeams(!Teams, port);
		}

		private void SetTeams(bool enabled, int port)
		{
			Teams = enabled;
			BlockedReason = null;
			Events.Add(new CssEvent(CssEventKind.MenuSound, port, 2));
			Events.Add(new CssEvent(CssEventKind.TeamsChanged, port, Teams ? 1 : 0));
			if (!Teams)
				for (int k = 0; k < PortCount; k++)
					if (IsDuplicateOwn(Ports[k]))
					{
						Ports[k].OwnCostume = 0;
						for (int guard = 0; guard < CssCostume.MaxCostumes && IsDuplicateOwn(Ports[k]); guard++)
							Ports[k].OwnCostume++;
					}
			foreach (CssPort p in Ports)
				Wear(p);
		}

		/// <summary>
		/// Back from the stage select (docs/TERRASMASH_MODES.md B3, verification B.1): team battle, the teams and every door's own
		/// costume as the plan of that Start had them (CssHost.Open calls this after InitPort with the plan's cells). A door that
		/// would duplicate another restarts at the first free costume (pickUniqueCostume), as Melee never shows two. A screen opened
		/// without a plan keeps the costumes InitPort gave and only settles the duplicates.
		/// </summary>
		public void RestoreFromPlan(TerrasmashMatchPlan plan)
		{
			if (plan == null)
			{
				SettleCostumes(); // h4-settle
				return;
			}
			_restored = true;
			Teams = plan.Teams && TeamsAllowed;
			FriendlyFireOption = plan.FriendlyFire;
			for (int i = 0; i < PortCount; i++)
			{
				CssPort p = Ports[i];
				p.Team = Math.Clamp(plan.TeamOf[i], 0, 2);
				p.CpuLevel = CssGeometry.ClampCpuLevel(plan.CpuLevels[i]);
				if (p.Kind != PortKind.Closed && p.Cell >= 0)
				{
					p.OwnCostume = CssCostume.Clamp(CellCharKind(p.Cell), plan.OwnCostumes[i]);
					p.CostumeCell = p.Cell;
				}
			}
			SettleCostumes();
		}

		private void SettleCostumes()
		{
			for (int i = 0; i < PortCount; i++)
				if (IsDuplicateOwn(Ports[i]))
					Ports[i].OwnCostume = FirstFreeCostume(Ports[i], Ports[i].Cell);
			foreach (CssPort p in Ports)
				Wear(p);
		}

		// ---------------------------------------------------------------- costumes (CssCostume: the game's rules)

		/// <summary>Melee's CharacterKind of a cell (the costume table's index), -1 for none.</summary>
		public int CellCharKind(int cell) => cell < 0 || cell >= Cells.Length ? -1 : MeleeRoster.ByName(Cells[cell].Roster).Css;

		/// <summary>
		/// What isDuplicateCostume reads of every door: its sel_icon (the cell under its token, placed OR carried: Melee updates
		/// sel_icon while a token hovers a portrait, so a token in a hand counts; verification B.3), its own costume, and
		/// p_kind != NA.
		/// </summary>
		private void CostumeState(out int[] cells, out int[] costumes, out bool[] open)
		{
			cells = new int[PortCount];
			costumes = new int[PortCount];
			open = new bool[PortCount];
			for (int i = 0; i < PortCount; i++)
			{
				cells[i] = Ports[i].Cell;
				costumes[i] = Ports[i].OwnCostume;
				open[i] = Ports[i].Kind != PortKind.Closed && Ports[i].Cell >= 0;
			}
		}

		/// <summary>Another open door has this door's fighter (its cell) with this door's own costume.</summary>
		private bool IsDuplicateOwn(CssPort door)
		{
			if (door.Kind == PortKind.Closed || door.Cell < 0)
				return false;
			CostumeState(out int[] cells, out int[] costumes, out bool[] open);
			return CssCostume.IsDuplicate(door.Index, door.Cell, door.OwnCostume, cells, costumes, open);
		}

		/// <summary>pickUniqueCostume: the first costume from 0 no other open door has on this fighter.</summary>
		private int FirstFreeCostume(CssPort door, int cell)
		{
			CostumeState(out int[] cells, out int[] costumes, out bool[] open);
			return CssCostume.FirstFree(door.Index, cell, CellCharKind(cell), cells, costumes, open);
		}

		/// <summary>The random corner's costume: HSD_Randi(ncolors) until nobody else has it (mncharsel.c 2680-2697).</summary>
		private int RandomFreeCostume(CssPort door, int cell)
		{
			CostumeState(out int[] cells, out int[] costumes, out bool[] open);
			int n = CssCostume.Count(CellCharKind(cell));
			for (int tries = 0; n > 0 && tries < 64; tries++)
			{
				int c = Random(n);
				if (c >= 0 && c < n && !CssCostume.IsDuplicate(door.Index, cell, c, cells, costumes, open))
					return c;
			}
			return CssCostume.FirstFree(door.Index, cell, CellCharKind(cell), cells, costumes, open);
		}

		/// <summary>
		/// mnCharSel_8025DB34's duplicate check: the door's token is on (or over) <paramref name="cell"/>; when that is another
		/// fighter than its own costume was picked for, the costume restarts at the first one nobody else has.
		/// </summary>
		private void Hover(CssPort token, int cell)
		{
			token.Cell = cell;
			if (cell != token.CostumeCell)
			{
				token.CostumeCell = cell;
				token.OwnCostume = FirstFreeCostume(token, cell);
			}
			Wear(token);
		}

		/// <summary>The costume the door wears: its team's colour in team battle, else its own.</summary>
		private void Wear(CssPort p)
		{
			p.Costume = Teams && p.Kind != PortKind.Closed && p.Cell >= 0 ? CssCostume.TeamCostume(CellCharKind(p.Cell), p.Team) : p.OwnCostume;
		}

		/// <summary>
		/// mnCharSel_CostumeChange (mncharsel.c 2251-2285): X the next costume, Y the previous one, wrapping and skipping any
		/// another open door has on the same fighter; needs a fighter under the token and one picked for (sel_icon and
		/// sel_icon_prev below 0x19). It changes the door's OWN costume (from the carry path even in team battle, as Melee).
		/// </summary>
		private void ChangeCostume(CssPort p, int direction)
		{
			if (p.Cell < 0 || p.CostumeCell < 0)
				return;
			CostumeState(out int[] cells, out int[] costumes, out bool[] open);
			int next = CssCostume.Change(p.Index, p.Cell, CellCharKind(p.Cell), p.OwnCostume, direction, cells, costumes, open);
			if (next == p.OwnCostume)
				return;
			p.OwnCostume = next;
			p.CostumeCell = p.Cell;
			Wear(p);
			Events.Add(new CssEvent(CssEventKind.MenuSound, p.Index, 2));
			Events.Add(new CssEvent(CssEventKind.CostumeChanged, p.Index, p.Costume));
		}

		/// <summary>Sets the mode directly (a host-shared screen, the lab); the same port rule applies.</summary>
		public void SetRules(TerrasmashMode mode, int port = 0)
		{
			if (mode == Rules)
			{
				if (Teams && !TeamsAllowed) SetTeams(false, port);
				return;
			}
			Rules = mode;
			Events.Add(new CssEvent(CssEventKind.RulesChanged, port, (int)Rules));
			Events.Add(new CssEvent(CssEventKind.ModeVoice, port, VoiceOf(Rules)));
			ApplyPortRule(port);
			// Unsupported modes must restore free-for-all costumes and publish the effective team state.
			if (Teams && !TeamsAllowed) SetTeams(false, port);
		}

		/// <summary>
		/// Start accepted: <see cref="HeldAtStart"/> keeps every port's held buttons of this frame, for the Sheik rule (a
		/// human on Zelda's cell holding A becomes Sheik).
		/// </summary>
		private void TryStart(int port)
		{
			if (!Ready)
			{
				Events.Add(new CssEvent(CssEventKind.MenuSound, port, 3));
				return;
			}
			Finished = true;
			Started = true;
			StartedBy = port;
			for (int i = 0; i < PortCount; i++)
				HeldAtStart[i] = _heldNow[i]; // h6-held
			// sfxForward, and 0x147 with four door slots (the screen's CF5 == 4, the VS case).
			Events.Add(new CssEvent(CssEventKind.MenuSound, port, 1));
			Events.Add(new CssEvent(CssEventKind.Sound, port, 0x147));
			Events.Add(new CssEvent(CssEventKind.Start, port, 0));
		}

		/// <summary>Leave the screen without starting (BACK, B held, Escape).</summary>
		public void Leave(int port)
		{
			if (Finished)
				return;
			Finished = true;
			Started = false;
			Events.Add(new CssEvent(CssEventKind.MenuSound, port, 0));
			Events.Add(new CssEvent(CssEventKind.Back, port, 0));
		}
	}
}
