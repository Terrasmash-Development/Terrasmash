// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Diagnostics;
using MeleeTerraria.Common.Debug.Autotest;

namespace MeleeTerraria.Common.Engine
{
	/// <summary>A second fighter (slot 1) created together with slot 0. Lab only today (LabScript).</summary>
	public sealed class RivalSpec
	{
		public int CharKind = EngineSession.MarioCharKind;
		/// <summary>Melee units, same origin as slot 0.</summary>
		public float X, Y;
		/// <summary>+1, -1, or 0 for the game's rule.</summary>
		public float Facing = -1f;
	}

	/// <summary>
	/// A fighter in slot 1..3 created together with slot 0 and fed a NEUTRAL pad every step (mtb_step_pads with one pad: the
	/// other slots get the neutral pad): a CPU dummy of the original modes (docs/TERRASMASH_MODES.md, "CPU de entrenamiento";
	/// CpuDummies.cs), or the lab rival in slot 1. The engine treats it as a Melee player on its own port (mtb.h mtb_set_slot:
	/// "slot i is a human on pad port i"): hits, knockback, hitstun, KOs, stocks and the respawn are the game's.
	/// </summary>
	public sealed class SlotSpec
	{
		/// <summary>1..3 (the Melee port the engine gives it: mtb_step_pads index and pad port).</summary>
		public int Slot;
		public int CharKind = EngineSession.MarioCharKind;
		/// <summary>Melee units, same origin as slot 0.</summary>
		public float X, Y;
		/// <summary>+1, -1, or 0 for the game's rule.</summary>
		public float Facing;
		/// <summary>True for a CPU dummy (the plan of an original mode), false for the lab rival.</summary>
		public bool Dummy;
		/// <summary>0 for a neutral dummy; 1..9 for native Melee AI.</summary>
		public int CpuLevel;
		/// <summary>
		/// agent:fable-p2 (local multiplayer): true for a HUMAN player of the plan (P2-P4 on this PC), driven by its own controller
		/// through <see cref="EngineSession.OtherPads"/>. Never together with <see cref="Dummy"/>.
		/// </summary>
		public bool Human;
		/// <summary>The Melee port (0..3) of a plan's fighter (Dummy or Human), -1 for the lab rival.</summary>
		public int Port = -1;

		public override string ToString() => $"slot {Slot} kind {CharKind} at ({X:0.##}, {Y:0.##}) u facing {Facing:+0;-0;0}{(Dummy ? " (CPU dummy)" : Human ? $" (human P{Port + 1})" : "")}";
	}

	/// <summary>
	/// The fighters in melee_core.dll (MTB v2: slot 0 = the player, optional slots 1..3 = CPU dummies or the lab rival), with the
	/// lifecycle of ENGINE_API.md and the failure policy of CONTRACT.md ("Frontera C <-> C#", "Paso
	/// sincrono", gotcha 1). Terraria-free. Fatal start/step failures end in Ready = false plus FailReason;
	/// rejected atomic collision reloads retain the valid prior session. Nothing here throws on an engine error.
	///
	/// v2 (MARIO_COMPLETE.md, part B):
	///  - mtb_handshake(2) before every mtb_init; a DLL that is not v2 is refused in Start.
	///  - Slots: both fighters are configured (mtb_set_slot) and created together (mtb_create_fighters);
	///    the rival gets a neutral pad (mtb_step_pads with 1 pad).
	///  - Items: after every step the item list is copied (count with cap 0, then read).
	///  - Collision reloads no longer spend arena (record/replay in osalloc.c), so there is no reload
	///    budget by default. The optional atomic reload retains all native state on an exhausted arena (-3).
	/// </summary>
	public sealed class EngineSession
	{
		/// <summary>CharacterKind of Mario: the ckind ENGINE_API's and the verifier's runs create.</summary>
		public const int MarioCharKind = 8;

		/// <summary>v1 needed 900 (the arena gave out at 992 reloads). v2 reloads are free: 0 = no budget.</summary>
		public const int DefaultReloadBudget = 0;

		/// <summary>
		/// g72: a step over <see cref="StepWatch.LateMs"/> (8 ms) is late and is logged. The engine stops only
		/// for a stuck step (more than <see cref="StepWatch.StuckFrames"/> frames) or a sustained overload
		/// (<see cref="StepWatch"/>). A step of 4-8 ms fits a 16.67 ms frame.
		/// </summary>
		public const double StepBudgetMs = StepWatch.LateMs, FrameMs = StepWatch.FrameMs;

		/// <summary>Gotcha 1: a second non-finite step within this many frames disables the engine.</summary>
		public const int NonFiniteWindowFrames = 180;

		/// <summary>Items copied per frame. More than this are cut (and counted in ItemsCut).</summary>
		public const int MaxItems = 64;

		public bool LocalDetached { get; internal set; }
		/// <summary>Slot 0 is out only while Terraria holds P1's body (EngineDriver.HoldLocal).</summary>
		public bool LocalHeld { get; internal set; }
		internal bool LocalHandOverSeen;
		public int CharKind = MarioCharKind;
		public int ReloadBudget = DefaultReloadBudget;

		/// <summary>The arena the DLL reserves at 0x80000000 (ENGINE_API.md, A11).</summary>
		public const long ArenaBytes = 96L * 1024 * 1024;

		/// <summary>Recover before arena_used + 2 x the last load's cost passes ArenaBytes (v1 safety net; inert in v2).</summary>
		public bool PredictArena = true;

		public uint LastLoadCost;
		public Action<string> Log = _ => { };

		public bool Ready { get; private set; }

		/// <summary>
		/// terrarian-p1: a <see cref="Spawn"/> can run: the session is live, or it started once (its files folder is known) and a spawn
		/// initialises the DLL again. False for a session whose start failed.
		/// </summary>
		public bool CanSpawn => Ready || _filesDir != null;
		public bool HasFighter { get; private set; }
		public string FailReason { get; private set; }

		/// <summary>
		/// Set when the DLL could not start because it cannot be handed the files folder (an accented path with no 8.3 name nor ANSI form,
		/// <see cref="NativePath"/>): one short sentence for the chat. Null otherwise.
		/// </summary>
		public string PathNotice { get; private set; }
		private bool _pathNoted;
		public MtbAbi Abi { get; private set; }
		public MtbAbiV2 AbiV2 { get; private set; }
		/// <summary>
		/// The collision the engine holds. It lives in a <see cref="MeshSlot"/>: EVERY assignment (spawn, reload, recovery, restore) writes the
		/// "[engine] mesh installed" event the lab analyser needs, with the frame (<see cref="Frame"/>), independently of the human log's cadence.
		/// </summary>
		public CollisionMesh Mesh { get => Slot.Mesh; private set => Slot.Mesh = value; }

		/// <summary>The game's update counter (EngineDriver sets Main.GameUpdateCount); 0 outside the game.</summary>
		public Func<uint> Frame = () => 0;

		private MeshSlot _slot;
		private MeshSlot Slot => _slot ??= new MeshSlot(() => Log, () => Frame());

		/// <summary>The last FINITE state of slot 0.</summary>
		public MtbFighterState State;

		/// <summary>Slot 1, when a rival was created with the fighter.</summary>
		public bool HasRival { get; private set; }
		public MtbFighterState RivalState;
		public RivalSpec Rival { get; private set; }

		/// <summary>
		/// Slots 1..3 (CPU dummies, or the lab rival in slot 1; see <see cref="SlotSpec"/>), indexed by the engine slot ([0] unused).
		/// <see cref="HasOther"/> is true while the slot's fighter exists; <see cref="OtherStates"/> holds its last FINITE state.
		/// Slot 1 is also <see cref="HasRival"/> / <see cref="RivalState"/>, so the lab and the drawing of slot 1 keep working.
		/// </summary>
		public readonly MtbFighterState[] OtherStates = new MtbFighterState[MeleeCore.MaxSlots];
		private readonly SlotSpec[] _others = new SlotSpec[MeleeCore.MaxSlots];
		private readonly bool[] _otherLive = new bool[MeleeCore.MaxSlots];

		/// <summary>True while slot 1..3 has a fighter that was created with slot 0 (a CPU dummy or the lab rival).</summary>
		public bool HasOther(int slot) => slot > 0 && slot < MeleeCore.MaxSlots && _otherLive[slot];

		/// <summary>How slot 1..3 was created (null when it was not).</summary>
		public SlotSpec OtherSpec(int slot) => slot > 0 && slot < MeleeCore.MaxSlots ? _others[slot] : null;

		/// <summary>True when slot 1..3 is a CPU dummy that exists.</summary>
		public bool IsDummy(int slot) => HasOther(slot) && _others[slot] != null && _others[slot].Dummy;

		/// <summary>agent:fable-p2: true when slot 1..3 is a local HUMAN player of the plan (P2-P4) that exists.</summary>
		public bool IsHuman(int slot) => HasOther(slot) && _others[slot] != null && _others[slot].Human;

		/// <summary>True when slot 1..3 is a participant of the match plan (a CPU dummy or a local human), not the lab rival.</summary>
		public bool IsPlanned(int slot) => IsDummy(slot) || IsHuman(slot);

		/// <summary>
		/// agent:fable-p2: the processed pad (EnginePad.FromRaw) of each HUMAN slot 1..3 for the next <see cref="Step"/>, written by
		/// the driver (LocalPads.Feed) every tick; [0] unused. A slot that is not a human player always gets the neutral pad.
		/// </summary>
		public readonly MtbPad[] OtherPads = new MtbPad[MeleeCore.MaxSlots];

		/// <summary>
		/// How far in front of its spawn point the game put slot 1..3's fighter at its creation, in units along its facing
		/// (fighter.c Fighter_UnkInitReset_80067C98: cur_pos.x = spawn.x + facing * ftCommon_800804EC, fp->x40 * scale: 5 for Ice
		/// Climbers' Popo, 0 for most). A re-creation that must keep the place asks for the last x minus facing * this.
		/// </summary>
		public float OtherSpawnShift(int slot)
		{
			int k = slot > 0 && slot < MeleeCore.MaxSlots && _others[slot] != null ? _others[slot].CharKind : -1;
			return k >= 0 && k < _shiftByKind.Length && float.IsFinite(_shiftByKind[k]) ? _shiftByKind[k] : 0f;
		}
		// Learned per CharacterKind at a creation that put the fighter where it was asked (a carried KO or respawn puts it elsewhere).
		private readonly float[] _shiftByKind = { float.NaN, float.NaN, float.NaN, float.NaN, float.NaN, float.NaN, float.NaN, float.NaN, float.NaN,
			float.NaN, float.NaN, float.NaN, float.NaN, float.NaN, float.NaN, float.NaN, float.NaN, float.NaN, float.NaN, float.NaN, float.NaN,
			float.NaN, float.NaN, float.NaN, float.NaN, float.NaN };

		/// <summary>Fighters in the engine besides slot 0.</summary>
		public int OtherCount
		{
			get
			{
				int n = 0;
				for (int i = 1; i < MeleeCore.MaxSlots; i++)
					n += _otherLive[i] ? 1 : 0;
				return n;
			}
		}

		/// <summary>The items after the last step: Items[0..ItemCount).</summary>
		public readonly MtbItemState[] Items = new MtbItemState[MaxItems];
		public int ItemCount, MaxItemsSeen, ItemsCut;

		/// <summary>The pad sent to slot 0 in the last step (the shield bubble reads its trigger).</summary>
		public MtbPad LastPad;

		public int CollisionLoads, LoadsSinceInit, ArenaRecoveries, Spawns, Steps, LateSteps, NonFiniteSteps;

		/// <summary>
		/// v2.7 (docs/COLLISION_MELEE.md "Implementacion"): load with mtb_load_collision_ex (one CollJoint per solid, so a
		/// wall of another solid occludes a ledge grab) when the DLL has it and the mesh has joints; otherwise
		/// mtb_load_collision with the same arrays (one joint). LastLoadWasEx says which one ran.
		/// </summary>
		public bool UseCollisionEx = true;
		public bool LastLoadWasEx { get; private set; }

		/// <summary>Reloads skipped because the new mesh's arrays were identical (same hash) to the installed ones.</summary>
		public int SkippedReloads;

		/// <summary>Spawns moved up because the spawn point was inside a solid of the mesh (see CollisionMesh.LiftOutOfSolid).</summary>
		public int SpawnsLifted;

		/// <summary>Clearance above the surface for a lifted spawn: EngineDriver's SpawnLiftUnits (1 u).</summary>
		public const float SpawnClearanceUnits = 1f;
		public double LastStepMs, MaxStepMs;

		/// <summary>Lab autotest (D15). Timestamps collision reload and creation only while a run is armed, and only when <see cref="TileCollision.LabArmed"/>.</summary>
		public static bool PhaseArmed;
		static long _phaseUpdateTicks, _phaseCreateTicks;

		/// <summary>Adds creation time measured outside this type (Kirby preload, the renderer's FighterCreating).</summary>
		public static void AddCreateTicks(long ticks)
		{
			if (!TileCollision.LabArmed) // at-p3-inert-addcreate
				return;
			if (PhaseArmed && ticks > 0)
				_phaseCreateTicks += ticks;
		}

		public static double TakePhaseUpdate()
		{
			long t = _phaseUpdateTicks;
			_phaseUpdateTicks = 0;
			return t * 1000.0 / Stopwatch.Frequency;
		}

		public static double TakePhaseCreate()
		{
			long t = _phaseCreateTicks;
			_phaseCreateTicks = 0;
			return t * 1000.0 / Stopwatch.Frequency;
		}

		public const int WarmupSteps = 10;

		/// <summary>Steps completed since the last spawn, from 1. The first <see cref="WarmupSteps"/> are not judged.</summary>
		public int StepsSinceSpawn => _stepsSinceSpawn;

		private string _filesDir;
		private readonly StepWatch _watch = new StepWatch();
		private int _stepsSinceSpawn;
		private int _lastNonFiniteStep = int.MinValue;
		// agent:fable-p2: one pad per slot (mtb_step_pads(pads, MTB_MAX_SLOTS)); a non-human slot's entry stays the neutral pad,
		// which is what the DLL used for the slots beyond npads (mtb_core.c: `static const MtbPad neutral`, all zero).
		private readonly MtbPad[] _pads = new MtbPad[MeleeCore.MaxSlots];

		/// <summary>
		/// Melee VS's "Ready" (docs/ENGINE_READY_INPUT.md): N > 0 asks the NEXT <see cref="Spawn"/> to create the fighters with
		/// their input off until its step N (mtb_set_start_lock, v2.16 DLLs); that Spawn consumes it. The host asks again for
		/// each re-creation during Ready. 0 = the input is on at the creation (the old path).
		/// </summary>
		public int StartLockFrames;

		/// <summary>The last Spawn armed the start lock; a new countdown discards the previous match's armed flag.</summary>
		public bool StartLockArmed { get; private set; }

		/// <summary>A new countdown must not trust the previous match's expired start lock.</summary>
		public void DisarmStartLock() => StartLockArmed = false;

		public bool Start(string dllPath, string filesDir)
		{
			Ready = false;
			HasFighter = false;
			if (!MeleeCore.TryLoad(dllPath, out string why))
				return Fail(why);
			why = MeleeCore.CheckLayout();
			if (why != null)
				return Fail("layout C# distinto de ENGINE_API.md: " + why);
			int rc = MeleeCore.Abi(out MtbAbi abi);
			if (rc < 0)
				return Fail("mtb_abi: " + MeleeCore.Describe(rc));
			why = MeleeCore.CheckAbi(abi);
			if (why != null)
				return Fail("ABI rechazada, no se toca nada: " + why);
			Abi = abi;
			rc = MeleeCore.AbiV2(out MtbAbiV2 abi2);
			if (rc < 0)
				return Fail("mtb_abi_v2: " + MeleeCore.Describe(rc));
			why = MeleeCore.CheckAbiV2(abi2);
			if (why != null)
				return Fail("ABI v2 rechazada, no se toca nada: " + why);
			AbiV2 = abi2;
			_filesDir = filesDir;
			return InitFresh();
		}

		/// <summary>reset + handshake(2) + init. The reset first because the DLL outlives a mod reload.
		/// Live calls stay closed until init succeeds, so a half-started session cannot be stepped.</summary>
		private bool InitFresh()
		{
			Ready = false;
			HasFighter = LocalDetached = LocalHandOverSeen = LocalHeld = false;
			ForgetOthers();
			MeleeCore.CloseCalls();
			int rc = MeleeCore.Reset();
			if (rc < 0)
				return Fail("mtb_reset: " + MeleeCore.Describe(rc));
			rc = MeleeCore.Handshake(MeleeCore.Version);
			if (rc < 0)
				return FailRc("mtb_handshake(2)", rc);
			PathNotice = null;
			rc = MeleeCore.Init(_filesDir);
			if (rc < 0)
			{
				// A folder the DLL cannot be handed (an accented path with no short name): say so, not only MTB_E_ARG.
				NativePath.Prepared path = MeleeCore.InitPath;
				if (path.Refused)
				{
					PathNotice = path.Notice;
					return Fail("mtb_init: " + path.Problem);
				}
				return FailRc("mtb_init", rc);
			}
			if (!_pathNoted && (MeleeCore.InitPath.Via == NativePath.Via.ShortName || MeleeCore.InitPath.Via == NativePath.Via.Ansi))
			{
				_pathNoted = true;
				Log($"[motor] the files folder has non-ASCII characters; the DLL gets its {(MeleeCore.InitPath.Via == NativePath.Via.ShortName ? "8.3 short name" : "ANSI form")}: {MeleeCore.InitPath.Text}");
			}
			LoadsSinceInit = 0;
			MeleeCore.OpenCalls();
			MeleeCore.SetVerbose(0);   // g72c: a live call, so only once calls are open (a closed session must not enter the DLL)
			Ready = true;
			return true;
		}

		/// <summary>
		/// New fighter (plus the optional CPU dummies / lab rival in slots 1..3) on new collision. Fighters are created per init, so a
		/// second spawn re-inits first. <paramref name="others"/>: slots 1..3 fed a neutral pad (docs/TERRASMASH_MODES.md, "CPU de
		/// entrenamiento"); the lab <paramref name="rival"/> takes slot 1 only when no dummy does. They go through the same creation
		/// as slot 0 (mtb_set_slot before the start lock, the rules and mtb_create_fighters), so the "Ready" lock, the match rules and
		/// the carried life of a re-creation (MatchLife) apply to them too. A slot the DLL refuses is skipped (logged), never the session.
		/// </summary>
		public bool Spawn(CollisionMesh mesh, float x, float y, float facing, RivalSpec rival = null, SlotSpec[] others = null, bool keepPoint = false)
		{
			if (TileCollision.LabArmed) // at-p3-inert-spawn
				return SpawnTimed(mesh, x, y, facing, rival, others, keepPoint);
			return SpawnCore(mesh, x, y, facing, rival, others, keepPoint); // at-p3-inert-spawn-plain
		}

		/// <summary>The same creation as <see cref="SpawnCore"/>, with the lab creation timer around it.</summary>
		bool SpawnTimed(CollisionMesh mesh, float x, float y, float facing, RivalSpec rival, SlotSpec[] others, bool keepPoint)
		{
			long phaseT0 = PhaseArmed ? Stopwatch.GetTimestamp() : 0;
			long phaseUpd0 = _phaseUpdateTicks;
			try
			{
				return SpawnCore(mesh, x, y, facing, rival, others, keepPoint);
			}
			finally
			{
				if (phaseT0 != 0)
				{
					long create = (Stopwatch.GetTimestamp() - phaseT0) - (_phaseUpdateTicks - phaseUpd0);
					if (create > 0)
						_phaseCreateTicks += create;
				}
			}
		}

		bool SpawnCore(CollisionMesh mesh, float x, float y, float facing, RivalSpec rival, SlotSpec[] others, bool keepPoint)
		{
			if (!Ready && _filesDir == null)
				return false;
			if (!Ready || HasFighter || LoadsSinceInit > 0)
				if (!InitFresh())
					return false;
			int rc = LoadMesh(mesh);
			if (rc < 0)
				return FailRc(LastLoadWasEx ? "mtb_load_collision_ex" : "mtb_load_collision", rc);
			CollisionLoads++;
			LoadsSinceInit++;
			Slot.Forget();   // a fresh engine: the first mesh is always written
			Mesh = mesh;
			// v2.7: a spawn point inside a solid of the mesh (Terraria's feet on a slope or a half block that an older
			// converter made a full block) is lifted onto that solid. A safety: the game itself put such a fighter on top
			// of the block in the verifier's 9 depths (VERIFY_collision_impl section 5), so this is not proven to be the
			// cause of the resync loop. An in-place anchor creation (keepPoint) is already standing on its floor:
			// lifting it would move a position that was valid.
			if (!keepPoint && mesh != null && mesh.LiftOutOfSolid(ref x, ref y, SpawnClearanceUnits))
			{
				SpawnsLifted++;
				Log($"[engine] spawn point inside a solid of the collision: lifted to ({x}, {y}) u");
			}
			// Slots 1..3: the CPU dummies, then the lab rival in slot 1 if no dummy has it.
			var want = new SlotSpec[MeleeCore.MaxSlots];
			if (others != null)
				foreach (SlotSpec o in others)
				{
					if (o == null)
						continue;
					if (o.Slot <= 0 || o.Slot >= MeleeCore.MaxSlots || want[o.Slot] != null)
						Log($"[engine] extra fighter ignored ({o}): slot taken or out of 1..{MeleeCore.MaxSlots - 1}");
					else
						want[o.Slot] = o;
				}
			if (rival != null)
			{
				if (want[1] == null)
					want[1] = new SlotSpec { Slot = 1, CharKind = rival.CharKind, X = rival.X, Y = rival.Y, Facing = rival.Facing, Dummy = false, CpuLevel = AutotestDirector.RivalLevel };   // at-p3-director-rival: 0 (a neutral dummy, as always) unless a lab autotest duel asks for a level-9 rival
				else
				{
					Log("[engine] the lab rival is not created: slot 1 is a CPU dummy");
					rival = null;
				}
			}
			for (int i = 1; i < MeleeCore.MaxSlots; i++)
			{
				SlotSpec o = want[i];
				float ox = o?.X ?? 0f, oy = o?.Y ?? 0f;
				if (o != null && mesh != null && mesh.LiftOutOfSolid(ref ox, ref oy, SpawnClearanceUnits))
				{
					want[i] = new SlotSpec { Slot = i, CharKind = o.CharKind, X = ox, Y = oy, Facing = o.Facing, Dummy = o.Dummy, Human = o.Human, Port = o.Port, CpuLevel = o.CpuLevel };
					SpawnsLifted++;
				}
			}
			if (rival != null)
				rival = new RivalSpec { CharKind = want[1].CharKind, X = want[1].X, Y = want[1].Y, Facing = want[1].Facing };
			// ExactFeet (keepPoint): the creation adds facing * shift (Popo: 5 u). Ask behind that, so the position
			// read after creation is the feet the caller asked for. A normal spawn sends x unchanged.
			float learnedShift = CharKind >= 0 && CharKind < _shiftByKind.Length ? _shiftByKind[CharKind] : float.NaN;
			float sendX = SpawnShift.RequestX(keepPoint, x, facing, SpawnShift.Units(CharKind, learnedShift));
			rc = MeleeCore.SetSlot(0, CharKind, sendX, y, facing);
			if (rc < 0)
				return FailRc("mtb_set_slot(0)", rc);
			int level = AutotestDirector.Slot0Level; // at-p3-director-slot0
			if (level > 0)
			{
				if (!CpuNative.Available)
					Log("[engine] mtb_set_slot_cpu is not in this DLL: slot 0 stays a human");
				else
				{
					int cpuRc = CpuNative.Set(0, level);
					if (cpuRc < 0)
						Log($"[engine] mtb_set_slot_cpu(0) refused ({MeleeCore.Describe(cpuRc)}): slot 0 stays a human");
				}
			}
			for (int i = 1; i < MeleeCore.MaxSlots; i++)
			{
				if (want[i] == null)
					continue;
				rc = MeleeCore.SetSlot(i, want[i].CharKind, want[i].X, want[i].Y, want[i].Facing);
				if (rc >= 0 && want[i].CpuLevel > 0)
				{
					if (!CpuNative.Available)
					{
						Log($"[engine] mtb_set_slot_cpu is not in this DLL: slot {i} stays a neutral dummy");
						want[i].CpuLevel = 0;
					}
					else
					{
						rc = CpuNative.Set(i, want[i].CpuLevel);
						if (rc < 0)
							return FailRc("mtb_set_slot_cpu", rc);
					}
				}
				if (rc < 0)
				{
					Log($"[engine] mtb_set_slot({i}) refused ({MeleeCore.Describe(rc)}): {want[i]} is not created");
					MeleeCore.SetSlot(i, -1, 0f, 0f, 0f);
					want[i] = null;
					if (i == 1)
						rival = null;
				}
			}
			// docs/ENGINE_READY_INPUT.md: the "Ready" lock, after mtb_init (InitFresh) and before the creation. Never fails the session.
			StartLockArmed = false;
			if (StartLockFrames > 0)
			{
				if (MeleeCore.HasStartLock)
				{
					int lockRc = MeleeCore.SetStartLock(StartLockFrames);
					StartLockArmed = lockRc == 0;
					if (!StartLockArmed)
						Log($"[engine] mtb_set_start_lock({StartLockFrames}): {MeleeCore.Describe(lockRc)}; input on at the creation");
				}
				StartLockFrames = 0;
			}
			rc = global::MeleeTerraria.Common.Modes.MeleeModes.BeforeCreateFighters(mesh);
			// docs/RENDER_BUGS.md "Implementacion": Final Destination's camera block, which turns Melee's match camera on (after the
			// damage modes' hook: it needs to know whether the arena's points were sent). Never fails the session.
			global::MeleeTerraria.Common.Camera.MeleeCameraSystem.BeforeCreateFighters();
			rc = MeleeCore.CreateFighters();
			if (rc < 0)
				return FailRc("mtb_create_fighters", rc);
			rc = MeleeCore.ReadStateSlot(0, out MtbFighterState s);
			if (rc < 0 || s.Exists == 0)
				return FailRc("mtb_read_state_slot(0) tras crear", rc < 0 ? rc : MeleeCore.E_NO_FIGHTER);
			State = s;
			HasFighter = true;
			// The position read back. ExactFeet should be the feet that were asked for. A miss is logged here;
			// the driver still follows the position the engine actually has.
			if (keepPoint && !SpawnShift.OnFeet(s.PosX, x))
				Log($"[engine] in-place creation read x {s.PosX:0.##} u, the feet asked for {x:0.##} u");
			float slot0Shift = (s.PosX - sendX) * SpawnShift.Sign(s.Facing);
			if (CharKind >= 0 && CharKind < _shiftByKind.Length && float.IsFinite(slot0Shift) && MathF.Abs(slot0Shift) < 20f && MathF.Abs(s.PosY - y) < 20f)
				_shiftByKind[CharKind] = slot0Shift;
			Rival = rival;
			HasRival = false;
			for (int i = 1; i < MeleeCore.MaxSlots; i++)
			{
				_others[i] = want[i];
				_otherLive[i] = false;
				if (want[i] != null && MeleeCore.ReadStateSlot(i, out MtbFighterState r) >= 0 && r.Exists != 0)
				{
					OtherStates[i] = r;
					_otherLive[i] = true;
					float shift = (r.PosX - want[i].X) * (r.Facing < 0f ? -1f : 1f);
					int k = want[i].CharKind;
					if (k >= 0 && k < _shiftByKind.Length && float.IsFinite(shift) && MathF.Abs(shift) < 20f && MathF.Abs(r.PosY - want[i].Y) < 20f)
						_shiftByKind[k] = shift;
				}
				else if (want[i] != null)
					Log($"[engine] {want[i]} was configured but has no fighter after the creation");
			}
			HasRival = _otherLive[1];
			if (HasRival)
				RivalState = OtherStates[1];
			ItemCount = 0;
			Spawns++;
			Common.Terrasmash.InfiniteAirJumps.Sync(this);
			_watch.Reset();
			_stepsSinceSpawn = 0;
			return true;
		}

		/// <summary>MTB_E_CAMERA (-17, MTB v2.4): the step ran and its fighters are finite; only the match camera is unusable.</summary>
		public const int E_CAMERA = -17;

		/// <summary>Steps that returned MTB_E_CAMERA: kept, not a failure (docs/RENDER_BUGS.md "Arreglo (ronda tras la verificacion)").</summary>
		public int CameraLostSteps;

		/// <summary>One 60 Hz frame. Returns the step's code (MTB_E_CAMERA counts as OK); State holds the last finite state.</summary>
		public int Step(in MtbPad pad) => Step(pad, null);

		internal int Step(in MtbPad pad, MtbPad[] duelPads)
		{
			if (!Ready || !HasFighter)
				return MeleeCore.E_STATE;
			_pads[0] = pad;
			LastPad = pad;
			// agent:fable-p2: a local human in slot 1..3 reads its own pad (OtherPads, LocalPads.Feed); a CPU dummy and the lab
			// rival keep the neutral pad, exactly what the DLL gave the slots beyond npads before.
			for (int i = 1; i < MeleeCore.MaxSlots; i++)
				_pads[i] = IsHuman(i) ? OtherPads[i] : duelPads != null && IsDummy(i) ? duelPads[i] : default;
			MeleeHealingNative.SetExternalAudio(true);
            Common.Combat.LocalParticipantSystem.PrepareWorldStep(this);
            Common.Camera.NativeBossCameraSystem.BeforeNativeStep(this);
            long t0 = Stopwatch.GetTimestamp();
			Common.Terrasmash.InfiniteAirJumps.Sync(this);
			int rc = MeleeCore.StepPads(_pads, MeleeCore.MaxSlots);
			LastStepMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
			MaxStepMs = Math.Max(MaxStepMs, LastStepMs);
			Steps++;

			if (rc == MeleeCore.E_NONFINITE)
			{
				NonFiniteSteps++;
				bool again = Steps - _lastNonFiniteStep <= NonFiniteWindowFrames;
				_lastNonFiniteStep = Steps;
				if (again)
					Fail("dos pasos no finitos en menos de " + NonFiniteWindowFrames + " frames");
				return rc;
			}
			if (rc == MeleeCore.E_ARG)
				return rc;   // the pad was refused and nothing advanced (A35-A38): the engine is fine
			if (rc == E_CAMERA)
			{
				// docs/RENDER_BUGS.md "Arreglo (ronda tras la verificacion)", P2-1: not an engine failure. mtb_step_pads returns it only
				// after a COMPLETE step (procs, hit bridge, camera follow, visibility, draw effects) whose fighters are finite (it
				// checks NO_FIGHTER and NONFINITE first) and nobody was marked off screen. The step is kept (state, items, budget
				// below) and returns OK; the camera keeps its last view (MeleeCameraSystem, CameraRig.Hold).
				CameraLostSteps++;
				if (CameraLostSteps <= 3 || (CameraLostSteps & (CameraLostSteps - 1)) == 0)
					Log($"[engine] mtb_step_pads returned MTB_E_CAMERA (-17), {CameraLostSteps} so far: the step is kept, the camera keeps its last view");
			}
			else if (rc < 0)
			{
				FailRc("mtb_step_pads", rc);
				return rc;
			}

			rc = MeleeCore.ReadStateSlot(0, out MtbFighterState s);
			if (rc < 0)
			{
				FailRc("mtb_read_state_slot(0)", rc);
				return rc;
			}
			if (s.Exists == 0 && !LocalDetached)
			{
				Fail("el luchador ya no existe (MTB_E_NO_FIGHTER)");
				return MeleeCore.E_NO_FIGHTER;
			}
			if (float.IsFinite(s.PosX) && float.IsFinite(s.PosY))
				State = s;

			for (int i = 1; i < MeleeCore.MaxSlots; i++)
			{
				if (!_otherLive[i])
					continue;
				// Slots 1..3 are not the player: losing one (its entity gone) only stops drawing it. A KO, the respawn platform
				// and an elimination keep the entity (the game's Sleep / Rebirth), so those are drawn and read as Melee has them.
				if (MeleeCore.ReadStateSlot(i, out MtbFighterState r) >= 0 && r.Exists != 0)
				{
					if (float.IsFinite(r.PosX) && float.IsFinite(r.PosY))
					{
						OtherStates[i] = r;
						// An empty P1 need not carry a frame number. The bridge schedules
						// incoming hits against the same step as the live fighters.
						if (LocalDetached && duelPads != null) State.Frame = r.Frame;
					}
				}
				else
				{
					_otherLive[i] = false;
					Log($"[engine] slot {i} ({_others[i]}) no longer exists; it is not drawn any more");
				}
			}
			HasRival = _otherLive[1];
			if (HasRival)
				RivalState = OtherStates[1];

			ReadItems();

			_stepsSinceSpawn++;
			bool stop = _watch.Observe(LastStepMs, _stepsSinceSpawn, WarmupSteps, out bool late);
			if (late)
				LateSteps++;
			if (stop)
			{
				if (LastStepMs > StepWatch.StuckMs)
					Fail($"paso atascado: {LastStepMs:F2} ms (más de {StepWatch.StuckFrames} frames)");
				else
					Fail($"sobrecarga sostenida: {_watch.OverFrameInWindow} de {StepWatch.WindowFrames} pasos pasaron de un frame ({LastStepMs:F2} ms)");
			}
			else if (late && (LateSteps <= 3 || (LateSteps & (LateSteps - 1)) == 0))
				Log($"[engine] step late: {LastStepMs:F2} ms ({LateSteps} late, {_watch.LateInARow} in a row); the engine keeps running");
			return MeleeCore.OK;
		}

		/// <summary>Count first (consumes nothing), then copy up to MaxItems. Never fails the session.</summary>
		private void ReadItems()
		{
			int n = MeleeCore.ReadItems(null, 0);
			if (n <= 0)
			{
				ItemCount = 0;
				return;
			}
			int got = MeleeCore.ReadItems(Items, MaxItems);
			if (got < 0)
			{
				ItemCount = 0;
				return;
			}
			if (got > MaxItems)
				ItemsCut++;
			ItemCount = Math.Min(got, MaxItems);
			MaxItemsSeen = Math.Max(MaxItemsSeen, ItemCount);
		}

		/// <summary>
		/// v2.7 attempt 2, for a host that restores a snapshot of the DLL (rollback, multiplayer): <paramref name="mesh"/>
		/// is the mesh that was installed when the snapshot was taken, so <see cref="Mesh"/> describes the DLL again and the
		/// hash check of <see cref="ReloadCollision"/> compares against what the DLL really holds. Without this call a reload
		/// of the pre-restore mesh would be skipped as "identical" while the DLL holds the older collision.
		/// </summary>
		public void NoteCollisionRestored(CollisionMesh mesh)
		{
			Mesh = mesh;
		}

		/// <summary>Replaces the collision under live fighters.</summary>
		public bool ReloadCollision(CollisionMesh mesh)
		{
			if (!Ready || !HasFighter)
				return false;
			// v2.7: the same arrays (same hash, same origin) are already installed: nothing to do, no renumbering.
			if (mesh != null && Mesh != null && mesh.Hash != 0 && mesh.Hash == Mesh.Hash)
			{
				SkippedReloads++;
				Mesh = mesh;
				return true;
			}
			if (ReloadBudget > 0 && LoadsSinceInit >= ReloadBudget)
				return Recover(mesh, $"presupuesto de recargas agotado ({LoadsSinceInit}/{ReloadBudget})");
			MeleeCore.ReadState(out MtbFighterState before);
			if (PredictArena && LastLoadCost > 0 && (long)before.ArenaUsed + 2L * LastLoadCost > ArenaBytes)
				return Recover(mesh, $"presupuesto de arena: {before.ArenaUsed} B usados + 2 x {LastLoadCost} B > {ArenaBytes} B");
			int rc = LoadMesh(mesh);
			string call = LastLoadWasEx ? "mtb_load_collision_ex" : "mtb_load_collision";
			if (rc == MeleeCore.E_ARENA || rc == MeleeCore.E_PANIC || rc == MeleeCore.E_FAULTED)
				return Recover(mesh, $"{call} {MeleeCore.Describe(rc)}: {MeleeCore.LastError()}");
			if (rc < 0)
				return FailRc(call, rc);
			if (MeleeCore.ReadState(out MtbFighterState after) >= 0 && after.ArenaUsed > before.ArenaUsed)
				LastLoadCost = after.ArenaUsed - before.ArenaUsed;
			else
				LastLoadCost = 0;
			CollisionLoads++;
			LoadsSinceInit++;
			Mesh = mesh;
			return true;
		}

		/// <summary>Uses atomic collision replacement for live fighters when the DLL supports it.</summary>
		private int LoadMesh(CollisionMesh mesh)
		{
			if (!TileCollision.LabArmed) // at-p3-inert-load
				return LoadMeshPlain(mesh);
			long t0 = PhaseArmed ? Stopwatch.GetTimestamp() : 0;
			try
			{
				return LoadMeshPlain(mesh);
			}
			finally
			{
				if (t0 != 0)
					_phaseUpdateTicks += Stopwatch.GetTimestamp() - t0;
			}
		}

		int LoadMeshPlain(CollisionMesh mesh)
		{
			LastLoadWasEx = UseCollisionEx && mesh != null && mesh.JointCount > 0 && MeleeCoreCollision.HasLoadEx;
			if (HasFighter && MeleeCoreCollision.HasPreservingReload)
				return MeleeCoreCollision.ReloadPreserving(mesh, LastLoadWasEx);
			return LastLoadWasEx ? MeleeCoreCollision.LoadCollisionEx(mesh) : MeleeCore.LoadCollision(mesh);
		}

		/// <summary>Reload collision atomically; ownership and complete native slot state survive.</summary>
		private bool Recover(CollisionMesh mesh, string why)
		{
			ArenaRecoveries++;
			Log($"[engine] collision recovery {ArenaRecoveries}: {why}");
			if (!MeleeCoreCollision.HasPreservingReload)
			{
				Log("[engine] collision recovery requires mtb_reload_collision; current collision retained");
				return false;
			}
			LastLoadWasEx = UseCollisionEx && mesh != null && mesh.JointCount > 0 && MeleeCoreCollision.HasLoadEx;
			int rc;
			if (TileCollision.LabArmed) // at-p3-inert-recover
			{
				long t0 = PhaseArmed ? Stopwatch.GetTimestamp() : 0;
				rc = MeleeCoreCollision.ReloadPreserving(mesh, LastLoadWasEx);
				if (t0 != 0)
					_phaseUpdateTicks += Stopwatch.GetTimestamp() - t0;
			}
			else
				rc = MeleeCoreCollision.ReloadPreserving(mesh, LastLoadWasEx); // at-p3-inert-recover-plain
			if (rc < 0)
			{
				Log($"[engine] collision recovery refused: {MeleeCore.Describe(rc)}; current collision retained");
				return false;
			}
			Mesh = mesh;
			LastLoadCost = 0;
			LoadsSinceInit = 1;
			CollisionLoads++;
			return true;
		}

		private void ForgetOthers()
		{
			HasRival = false;
			Array.Clear(_otherLive, 0, _otherLive.Length);
		}

		/// <summary>
		/// terrarian-p1 (Astra review 3, H3): what the C# side knows of the fighters this session holds: slot 0's fighter and last state,
		/// each slot 1..3's spec, live flag and last state, the collision (its origin) and whether slot 0 was taken out. A Terrarian start
		/// keeps it before it tries a creation (which re-initialises the DLL); when that creation fails, <see cref="RestoreSlots"/> puts it
		/// back so the creation that rebuilds the match that was up puts every fighter back where it was (CpuDummies.ForCreation's
		/// "where it was" reads these) and MatchLife gives each its life.
		/// </summary>
		public sealed class SlotsMirror
		{
			internal readonly SlotSpec[] Others = new SlotSpec[MeleeCore.MaxSlots];
			internal readonly bool[] Live = new bool[MeleeCore.MaxSlots];
			internal readonly MtbFighterState[] States = new MtbFighterState[MeleeCore.MaxSlots];
			internal MtbFighterState State;
			internal CollisionMesh Mesh;
			internal int CharKind;
			internal bool Detached, HandOverSeen;

			/// <summary>Slot 0's fighter kind when it was saved (the stand-in's while slot 0 was out).</summary>
			public int Slot0Kind => CharKind;

			/// <summary>Slot 0 was taken out (the Terrarian next to partners).</summary>
			public bool Slot0Detached => Detached;
		}

		/// <summary>The C# side of the fighters held now (null when there are none).</summary>
		public SlotsMirror SaveSlots()
		{
			if (!HasFighter)
				return null;
			var m = new SlotsMirror { State = State, Mesh = Mesh, CharKind = CharKind, Detached = LocalDetached, HandOverSeen = LocalHandOverSeen };
			Array.Copy(_others, m.Others, MeleeCore.MaxSlots);
			Array.Copy(_otherLive, m.Live, MeleeCore.MaxSlots);
			Array.Copy(OtherStates, m.States, MeleeCore.MaxSlots);
			return m;
		}

		/// <summary>
		/// Puts a <see cref="SaveSlots"/> back on the C# side only (the DLL is not touched; <see cref="Ready"/> and <see cref="HasFighter"/>
		/// stay as they are), right before the creation that rebuilds those fighters reads it.
		/// </summary>
		public void RestoreSlots(SlotsMirror m)
		{
			if (m == null)
				return;
			State = m.State;
			Mesh = m.Mesh;
			CharKind = m.CharKind;
			LocalDetached = m.Detached;
			LocalHandOverSeen = m.HandOverSeen;
			LocalHeld = false;
			Array.Copy(m.Others, _others, MeleeCore.MaxSlots);
			Array.Copy(m.Live, _otherLive, MeleeCore.MaxSlots);
			Array.Copy(m.States, OtherStates, MeleeCore.MaxSlots);
			HasRival = _otherLive[1];
			if (HasRival)
				RivalState = OtherStates[1];
		}

		/// <summary>Leaves the DLL as freshly loaded (world exit). Never frees the DLL. Live calls stay closed until the next init.</summary>
		public void Shutdown()
		{
			MeleeCore.CloseCalls();
			if (MeleeCore.IsLoaded)
				MeleeCore.Reset();
			Ready = false;
			HasFighter = LocalDetached = LocalHeld = false;
			ForgetOthers();
			ItemCount = 0;
		}

		private bool FailRc(string call, int rc)
			=> Fail($"{call}: {MeleeCore.Describe(rc)}; mtb_last_error: \"{MeleeCore.LastError()}\"");

		private bool Fail(string why)
		{
			FailReason = why;
			Ready = false;
			HasFighter = false;
			ForgetOthers();
			ItemCount = 0;
			MeleeCore.CloseCalls();
			Log("[motor] desactivado: " + why);
			return false;
		}
	}
}
