// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;

namespace MeleeTerraria.Common.BossRush
{
	/// <summary>What a boss AI is shown instead of the sky arena's real surroundings.</summary>
	public enum SurfaceLie : byte
	{
		None = 0,
		/// <summary>Main.worldSurface = 0: "the target is above the surface" (Y &lt; worldSurface * 16) is false everywhere.</summary>
		Zero = 1,
		/// <summary>Main.worldSurface = the world's last row (tilesY - 1, so a tile index (int)worldSurface stays inside the world): "the target is under the surface" (Y &gt; worldSurface * 16) is false for every row but the last.</summary>
		Deep = 2,
	}

	/// <summary>
	/// One boss's environment lie (round 2 of br-worms-loot, G15; the research is research\grok\g15-boss-environment\REPORT.md, every claim
	/// re-read in the decompile): the player zone flags to set, what Main.worldSurface reads, a narrower Main.maxTilesX for the ocean
	/// clause, the Empress's rage bit and the day mode of Skeletron and Prime. It lives only inside the boss's own AI call
	/// (<see cref="BossEnvironment.Enter"/> / <see cref="BossEnvironment.Exit"/>, called from BossRushSystem.AiInOwnedContext's try/finally).
	/// </summary>
	public readonly struct EnvironmentLie
	{
		public readonly ArenaZones Zones;
		public readonly SurfaceLie Surface;
		/// <summary>0 = off. Otherwise the px band of the "ocean" clause (X &gt; band &amp;&amp; X &lt; maxTilesX * 16 - band): Main.maxTilesX is narrowed so it is false for the target.</summary>
		public readonly int NarrowBandPx;
		/// <summary>Skeletron / Skeletron Prime: ai[1] == 2 (the dawn mode: 1000 damage, 9999 defense) goes back to 0 before the AI runs.</summary>
		public readonly bool ClearDayMode;
		/// <summary>Empress of Light: fought as at night: ai[3] 2 -> 0 and 3 -> 1; in a Remix world also NPC.empressRageMode = false and worldSurface = 0.</summary>
		public readonly bool EmpressNight;
		/// <summary>
		/// Sol review of round 2, finding 1: while this boss's own AI runs, the questions "is it day?" (Main.IsItDay: Skeletron's and Skeletron
		/// Prime's dawn mode, the flight by day of the Eye of Cthulhu and its servants, the Twins and the Destroyer) and "should the Empress be
		/// enraged?" (NPC.ShouldEmpressBeEnraged: her 9999 damage by day) are answered for the night (<see cref="TimeAsk"/>). Clearing the AI's
		/// fields beforehand is not enough: the AI reads the real hour again in the same call and puts the mode back. Nothing of the world is
		/// written (the clock and the statics are the real ones), so there is nothing to hold and nothing a save could catch.
		/// </summary>
		public readonly bool NightDecisions;

		public EnvironmentLie(ArenaZones zones = ArenaZones.None, SurfaceLie surface = SurfaceLie.None, int narrowBandPx = 0, bool clearDayMode = false, bool empressNight = false, bool nightDecisions = false)
		{
			Zones = zones; Surface = surface; NarrowBandPx = narrowBandPx; ClearDayMode = clearDayMode; EmpressNight = empressNight; NightDecisions = nightDecisions;
		}

		public bool IsNone => Zones == ArenaZones.None && Surface == SurfaceLie.None && NarrowBandPx == 0 && !ClearDayMode && !EmpressNight && !NightDecisions;

		/// <summary>Needs a static of the world (Main.worldSurface, Main.maxTilesX, NPC.empressRageMode): those are shared with the autosave thread.</summary>
		public bool NeedsGlobals(bool remix) => Surface != SurfaceLie.None || NarrowBandPx > 0 || (EmpressNight && remix);

		public override string ToString() => $"zones {Zones}, surface {Surface}, narrow {NarrowBandPx}, day mode cleared {ClearDayMode}, empress night {EmpressNight}, night decisions {NightDecisions}";
	}

	/// <summary>
	/// The host's two answers about the hour while a covered boss's own AI runs (Terraria-free; the detours of Main.IsItDay and
	/// NPC.ShouldEmpressBeEnraged are in BossRush/BossHere). Set by <see cref="BossEnvironment.Enter"/> through the world's NightDecisions and put
	/// back by <see cref="BossEnvironment.Exit"/>; thread-static, so a draw on another thread never sees it.
	/// </summary>
	public static class TimeAsk
	{
		[ThreadStatic] private static bool _night;

		/// <summary>The AI that runs now is asked for the night.</summary>
		public static bool Shown { get => _night; set => _night = value; }

		/// <summary>Main.IsItDay() as the covered boss's AI is told: no while <see cref="Shown"/>, else the real answer.</summary>
		public static bool IsItDay(bool real) => !_night && real;
	}

	/// <summary>The world as the lie sees it: the target's zone flags, the three statics, the Empress's rage static, and the hold on the statics (see <see cref="TryHoldGlobals"/>).</summary>
	public interface IEnvironmentWorld
	{
		/// <summary>The zone flags the lies use (Corrupt, Crimson, Jungle, Temple, Desert, Dungeon) of the AI's target.</summary>
		ArenaZones Zones { get; set; }
		double WorldSurface { get; set; }
		int TilesX { get; set; }
		int TilesY { get; }
		bool Remix { get; }
		bool EmpressRageMode { get; set; }
		/// <summary>The target's position.X, px (the ocean clause reads it).</summary>
		float PlayerX { get; }
		/// <summary>
		/// The statics are read by the autosave thread (WorldFile.SaveWorld_Version2 loops to Main.maxTilesX and writes Main.worldSurface;
		/// a lie caught in the file would truncate or damage the saved world). False while a save runs: the statics are then left alone
		/// (the boss is then shown the real world for that second). A true answer must be paired with <see cref="ReleaseGlobals"/>.
		/// </summary>
		bool TryHoldGlobals();
		void ReleaseGlobals();
		/// <summary>The decisions about the hour are answered for the night (<see cref="TimeAsk.Shown"/>). Not a static of the world.</summary>
		bool NightDecisions { get; set; }
	}

	/// <summary>
	/// Round 3 (review finding 2): the handshake between a lie of the world's statics (the game thread, microseconds inside one NPC's AI) and a
	/// world save (a thread pool thread). Either the save sees the lie's counter above zero and waits for it, or the lie sees the save's flag and
	/// does not happen; both sides use full fences. <see cref="RunSave"/> NEVER runs the save while a lie is in place: after the wait it gives up
	/// (returns false) instead of saving anyway, so the world file can never carry a lied Main.worldSurface or Main.maxTilesX.
	/// </summary>
	public sealed class StaticsHold
	{
		private int _lies, _saving;
		public int Refused { get; private set; }
		public int Lies => System.Threading.Volatile.Read(ref _lies);
		public bool Saving => System.Threading.Volatile.Read(ref _saving) != 0;

		/// <summary>A lie wants the statics: false while a save runs (the lie then does not happen). A true answer must be paired with <see cref="Exit"/>.</summary>
		public bool TryEnter()
		{
			System.Threading.Interlocked.Increment(ref _lies);
			if (System.Threading.Interlocked.CompareExchange(ref _saving, 0, 0) != 0)
			{
				System.Threading.Interlocked.Decrement(ref _lies);
				Refused++;
				return false;
			}
			return true;
		}

		public void Exit() => System.Threading.Interlocked.Decrement(ref _lies);

		/// <summary>
		/// Raises the save flag, waits up to <paramref name="maxWaitMs"/> for the lie in flight, and only then calls <paramref name="save"/> (true).
		/// A lie that is still in place after the wait (a stuck holder, the lie's own thread saving) means NO save now (false): never a save under a lie.
		/// The flag is lowered in a finally. While the save runs every new lie is refused.
		/// </summary>
		public bool RunSave(Action save, int maxWaitMs)
		{
			System.Threading.Interlocked.Exchange(ref _saving, 1);
			try
			{
				var clock = System.Diagnostics.Stopwatch.StartNew();
				var wait = new System.Threading.SpinWait();
				while (System.Threading.Interlocked.CompareExchange(ref _lies, 0, 0) != 0)
				{
					if (clock.ElapsedMilliseconds >= maxWaitMs)
						return false;
					wait.SpinOnce();
				}
				save();
				return true;
			}
			finally
			{
				System.Threading.Interlocked.Exchange(ref _saving, 0);
			}
		}
	}

	/// <summary>What <see cref="BossEnvironment.Enter"/> changed, so <see cref="BossEnvironment.Exit"/> puts back exactly that.</summary>
	public struct EnvironmentSaved
	{
		public bool ZonesApplied, GlobalsHeld, SurfaceApplied, TilesXApplied, RageApplied, DecisionsApplied;
		/// <summary>The lie needs the world's statics and the hold was refused (a save is running): it is NOT complete (<see cref="BossEnvironment.RunExact"/> does not run the AI then).</summary>
		public bool GlobalsRefused;
		public bool Decisions;
		public ArenaZones Zones;
		public double Surface;
		public int TilesX;
		public bool Rage;
	}

	/// <summary>
	/// The Boss Rush's environment lies and the per-boss table (ONE row per condition, vanilla and Calamity). Terraria-free: the host's
	/// adapter implements <see cref="IEnvironmentWorld"/>, the tests use <see cref="EnvWorld"/>.
	/// </summary>
	public static class BossEnvironment
	{
		/// <summary>The Duke Fishron / Anahita / Leviathan ocean clause: 6400 px from a world edge (AI_069 :50353); Old Duke: 8000.</summary>
		public const int OceanBandPx = 6400, OldDukeBandPx = 8000;

		/// <summary>The Empress's mode bit (ai[3]): 0 phase 1 calm, 1 phase 2 calm, 2 phase 1 enraged, 3 phase 2 enraged (:45357-45372). Night = the calm one; never assign 0 (that would send phase 2 back to phase 1).</summary>
		public static float EmpressNightAi3(float ai3) => ai3 == 2f ? 0f : ai3 == 3f ? 1f : ai3;

		/// <summary>Skeletron / Prime: ai[1] == 2 is the day mode (1000 damage, 9999 defense, :20808, :26748); 0 and 1 are the fight, 3 is the leave state ClearStickyLeave owns.</summary>
		public static float DayModeAi1(float ai1) => ai1 == 2f ? 0f : ai1;

		/// <summary>
		/// The narrowed Main.maxTilesX for the ocean clause: the clause is (X &gt; band &amp;&amp; X &lt; tilesX * 16 - band), false when
		/// tilesX * 16 - band &lt;= X, so tilesX = floor((X + band) / 16). Unchanged when the clause is already false (X &lt;= band, or the target is
		/// within band of the right edge), and never below 200 tiles. Everything left of the target's X + band stays inside the narrowed width,
		/// so tile reads around the arena are the real ones.
		/// </summary>
		public static int NarrowedTilesX(int tilesX, float playerX, int bandPx)
		{
			if (bandPx <= 0 || playerX <= bandPx || tilesX * 16f - bandPx <= playerX)
				return tilesX;
			return Math.Max(200, Math.Min(tilesX, (int)Math.Floor((playerX + bandPx) / 16f)));
		}

		/// <summary>The AI-field edits of a lie (persistent on purpose: they undo a mode the AI entered, they are not restored). Returns true when something changed.</summary>
		public static bool Prepare(in EnvironmentLie lie, ref float ai1, ref float ai3)
		{
			bool changed = false;
			if (lie.ClearDayMode)
			{
				float a = DayModeAi1(ai1);
				changed |= a != ai1;
				ai1 = a;
			}
			if (lie.EmpressNight)
			{
				float a = EmpressNightAi3(ai3);
				changed |= a != ai3;
				ai3 = a;
			}
			return changed;
		}

		/// <summary>Applies the lie to the world, recording in <paramref name="saved"/> each piece the moment it is applied (so a throw in between still restores what was).</summary>
		public static void Enter(IEnvironmentWorld w, in EnvironmentLie lie, ref EnvironmentSaved saved)
		{
			if (lie.NightDecisions)
			{
				saved.DecisionsApplied = true;
				saved.Decisions = w.NightDecisions;
				w.NightDecisions = true;
			}
			if (lie.Zones != ArenaZones.None)
			{
				saved.ZonesApplied = true;
				saved.Zones = w.Zones;
				w.Zones = saved.Zones | lie.Zones;
			}
			if (!lie.NeedsGlobals(w.Remix))
				return;
			if (!w.TryHoldGlobals())
			{
				saved.GlobalsRefused = true;
				return;
			}
			saved.GlobalsHeld = true;
			bool surface = lie.Surface != SurfaceLie.None || (lie.EmpressNight && w.Remix);
			if (surface)
			{
				saved.SurfaceApplied = true;
				saved.Surface = w.WorldSurface;
				w.WorldSurface = lie.Surface == SurfaceLie.Deep ? Math.Max(0, w.TilesY - 1) : 0.0;
			}
			if (lie.NarrowBandPx > 0)
			{
				int n = NarrowedTilesX(w.TilesX, w.PlayerX, lie.NarrowBandPx);
				if (n != w.TilesX)
				{
					saved.TilesXApplied = true;
					saved.TilesX = w.TilesX;
					w.TilesX = n;
				}
			}
			if (lie.EmpressNight && w.Remix)
			{
				saved.RageApplied = true;
				saved.Rage = w.EmpressRageMode;
				w.EmpressRageMode = false;
			}
		}

		/// <summary>Puts back what <see cref="Enter"/> changed. Every piece is attempted even if one throws; the hold is always released.</summary>
		public static void Exit(IEnvironmentWorld w, ref EnvironmentSaved saved)
		{
			try
			{
				ExitStatics(w, ref saved);
			}
			finally
			{
				if (saved.DecisionsApplied) { saved.DecisionsApplied = false; w.NightDecisions = saved.Decisions; }
			}
		}

		private static void ExitStatics(IEnvironmentWorld w, ref EnvironmentSaved saved)
		{
			try
			{
				if (saved.RageApplied) { saved.RageApplied = false; w.EmpressRageMode = saved.Rage; }
			}
			finally
			{
				try
				{
					if (saved.TilesXApplied) { saved.TilesXApplied = false; w.TilesX = saved.TilesX; }
				}
				finally
				{
					try
					{
						if (saved.SurfaceApplied) { saved.SurfaceApplied = false; w.WorldSurface = saved.Surface; }
					}
					finally
					{
						try
						{
							if (saved.ZonesApplied) { saved.ZonesApplied = false; w.Zones = saved.Zones; }
						}
						finally
						{
							if (saved.GlobalsHeld) { saved.GlobalsHeld = false; w.ReleaseGlobals(); }
						}
					}
				}
			}
		}

		/// <summary>The whole call, as the host's detour makes it (the tests use this): enter, run the AI, put everything back in a finally.</summary>
		public static void Run(IEnvironmentWorld w, in EnvironmentLie lie, Action ai)
		{
			var saved = default(EnvironmentSaved);
			try
			{
				Enter(w, in lie, ref saved);
				ai?.Invoke();
			}
			finally
			{
				Exit(w, ref saved);
			}
		}

		/// <summary>
		/// <see cref="Run"/> for a boss that must NEVER see the real world (the pause menu's spawns, Sol review of round 2, finding 1): when the
		/// lie needs the world's statics and a world save is running (the hold is refused, so the lie cannot be completed), the AI is NOT run
		/// this tick and false is returned; the boss simply coasts until the save is over. Otherwise the AI runs inside the whole lie and true is
		/// returned. Everything is put back in the finally either way. (A Boss Rush run keeps <see cref="Run"/>: its boss is shown the real world
		/// for that second, which is documented there.)
		/// </summary>
		public static bool RunExact(IEnvironmentWorld w, in EnvironmentLie lie, Action ai)
		{
			var saved = default(EnvironmentSaved);
			try
			{
				Enter(w, in lie, ref saved);
				if (saved.GlobalsRefused)
					return false;
				ai?.Invoke();
				return true;
			}
			finally
			{
				Exit(w, ref saved);
			}
		}

		// ---------------------------------------------------------------- the model world (tests) and the table

		/// <summary>A world the tests (and the table's models) read: the sky arena by default (night, nothing around, 6400 x 1800, surface at row 493).</summary>
		public sealed class EnvWorld : IEnvironmentWorld
		{
			public ArenaZones Zones { get; set; }
			public double WorldSurface { get; set; } = 493;
			public int TilesX { get; set; } = 6400;
			public int TilesY { get; set; } = 1800;
			public bool Remix { get; set; }
			public bool EmpressRageMode { get; set; }
			public float PlayerX { get; set; } = 49496f;
			public float PlayerY = 5072f, BossY = 5000f;
			public bool Night = true;
			public float Ai1, Ai3;
			/// <summary>The decisions about the hour are answered for the night (the host's TimeAsk).</summary>
			public bool NightDecisions { get; set; }
			/// <summary>What the models of the day branches write (the Eye, the Twins and the Destroyer flying away; the Empress's contact damage).</summary>
			public bool Left;
			public int Damage;

			/// <summary>What Main.IsItDay() answers to the AI: day by the clock, never in a Remix world, and no while the lie is in place.</summary>
			public bool AsksDay() => !Night && !Remix && !NightDecisions;

			/// <summary>What NPC.ShouldEmpressBeEnraged() answers (:45507-45534): the day outside Remix, rage mode or Y above the surface in Remix; no while the lie is in place.</summary>
			public bool AsksEmpressEnraged() => !NightDecisions && (Remix ? EmpressRageMode || BossY < WorldSurface * 16.0 : !Night);
			/// <summary>A save is running: the statics are not held.</summary>
			public bool Saving;
			public int Held, HoldCalls;
			public bool TryHoldGlobals() { HoldCalls++; if (Saving) return false; Held++; return true; }
			public void ReleaseGlobals() { Held--; }

			public EnvWorld Clone() => (EnvWorld)MemberwiseClone();

			/// <summary>The same state, including the statics and the zones (what a restore must reproduce).</summary>
			public bool SameState(EnvWorld o) => Zones == o.Zones && WorldSurface == o.WorldSurface && TilesX == o.TilesX && EmpressRageMode == o.EmpressRageMode && Held == o.Held && NightDecisions == o.NightDecisions;

			/// <summary>What the AI sees with the lie applied (the AI-field edits included).</summary>
			public EnvWorld Lied(in EnvironmentLie lie)
			{
				EnvWorld c = Clone();
				var saved = default(EnvironmentSaved);
				Enter(c, in lie, ref saved);
				Prepare(in lie, ref c.Ai1, ref c.Ai3);
				return c;
			}
		}

		/// <summary>One condition of one boss: the decompiled arithmetic (<see cref="Enraged"/>), the lie that answers it and where it was read.</summary>
		public sealed class Row
		{
			public string BossId, Name, Source, Before, Note;
			/// <summary>Vanilla NPC types the lie applies to (every part that reads the condition); or the Calamity class names with <see cref="ModName"/>.</summary>
			public int[] Types = Array.Empty<int>();
			public string ModName, ClassName;
			public EnvironmentLie Lie;
			/// <summary>False = not done (with <see cref="Note"/> saying why); the model still shows the condition.</summary>
			public bool Done = true;
			/// <summary>True when the condition is a flight / refusal to fight rather than a stronger form.</summary>
			public bool Leaves;
			/// <summary>A piece of the (shared) lie this condition does not read ("zones", "surface"...), so its negative control skips it.</summary>
			public string Unread;
			/// <summary>The condition is the hour of the day (the decisions piece): it is judged on a world by day, with the Eye, the Twins and the Destroyer's flight too.</summary>
			public bool Hour;
			public Func<EnvWorld, bool> Enraged;
		}

		private const string Vanilla = "ans-grab out_NPC_all.txt", Cal = "CalamityMod 2.2.2 (the user's .tmod, decompiled read-only)";

		private static Row V(string id, string name, int[] types, EnvironmentLie lie, string source, string before, Func<EnvWorld, bool> enraged, bool leaves = false, bool done = true, string note = null, string unread = null, bool hour = false)
			=> new() { BossId = id, Name = name, Types = types, Lie = lie, Source = source, Before = before, Enraged = enraged, Leaves = leaves, Done = done, Note = note, Unread = unread, Hour = hour };

		private static Row M(string cls, string name, EnvironmentLie lie, string source, string before, Func<EnvWorld, bool> enraged, bool leaves = false, bool done = true, string note = null)
			=> new() { BossId = "mod:CalamityMod/" + cls, Name = name, ModName = "CalamityMod", ClassName = cls, Lie = lie, Source = source, Before = before, Enraged = enraged, Leaves = leaves, Done = done, Note = note };

		private static bool Above(EnvWorld w, float y) => y < w.WorldSurface * 16.0;
		private static bool Below(EnvWorld w, float y) => y > w.WorldSurface * 16.0;
		private static bool Has(EnvWorld w, ArenaZones z) => (w.Zones & z) != 0;

		/// <summary>The table: every vanilla boss whose AI reads the surroundings, and the Calamity bosses of the roster whose condition is a vanilla zone flag, the surface or the ocean clause.</summary>
		public static readonly IReadOnlyList<Row> Rows = new[]
		{
			V("plantera", "Plantera", new[] { 262, 263 }, new EnvironmentLie(ArenaZones.Jungle, SurfaceLie.Zero), Vanilla + " :30820-30825 (flag39: speed +8, defense and damage x2, a longer leash)",
				"outside the jungle or above the surface: ENRAGED the whole fight", w => !Has(w, ArenaZones.Jungle) || Above(w, w.PlayerY) || w.PlayerY > (w.TilesY - 200) * 16f,
				note: "an arena in the Underworld (Y under tilesY - 200) stays enraged: Main.UnderworldLayer is a computed property (maxTilesY - 200) and cannot be written"),
			V("plantera", "Plantera with Calamity's PlanteraAI", new[] { 262, 263 }, new EnvironmentLie(ArenaZones.Jungle, SurfaceLie.Zero), Cal + " NPCs.VanillaNPCAIOverrides.Bosses.PlanteraAI (worldSurface at :64, :824, :880; no ZoneJungle)",
				"above the surface: enraged AND she heals every second (the surface heal); under the Underworld line: enraged", w => Above(w, w.PlayerY) || w.PlayerY > (w.TilesY - 200) * 16f, unread: "zones"),
			V("queen-bee", "Queen Bee", new[] { 222 }, new EnvironmentLie(ArenaZones.Jungle, SurfaceLie.Zero), Vanilla + " :29171-29182 (num631 +1 above the surface, +1 outside the jungle: more attacks, faster charges, earlier stingers)",
				"outside the jungle and above the surface: aggression score 2 (x1/x2 on a dozen numbers)", w => (w.BossY / 16f < w.WorldSurface ? 1 : 0) + (Has(w, ArenaZones.Jungle) ? 0 : 1) > 0),
			V("queen-bee", "Queen Bee with Calamity's QueenBeeAI", new[] { 222 }, new EnvironmentLie(ArenaZones.Jungle, SurfaceLie.Zero), Cal + " NPCs.VanillaNPCAIOverrides.Bosses.QueenBeeAI (:264-275: a hive wall turns it off, the surface and the jungle add 1 each)",
				"outside the jungle and above the surface: enrage scale 2", w => (w.BossY / 16f < w.WorldSurface) || !Has(w, ArenaZones.Jungle)),
			V("golem", "Golem (body, head, fists, free head)", new[] { 245, 246, 247, 248, 249 }, new EnvironmentLie(ArenaZones.Jungle | ArenaZones.Temple, SurfaceLie.Zero), Vanilla + " :12912 (body), :12560 (fists), :30156 (head), :30387 (free head): balance x2",
				"outside the temple and the jungle, or above the surface: enraged (x1.5 horizontal speed, faster fists)", w => (!Has(w, ArenaZones.Temple) && !Has(w, ArenaZones.Jungle)) || w.PlayerY < w.WorldSurface * 16.0),
			V("golem", "Golem with Calamity's GolemAI", new[] { 245, 246, 247, 248, 249 }, new EnvironmentLie(ArenaZones.Jungle | ArenaZones.Temple, SurfaceLie.Zero), Cal + " NPCs.VanillaNPCAIOverrides.Bosses.GolemAI (:131-136, :513-518, :924-929, :1367-1372: under the surface it asks for a Lihzahrd wall (87) at the target's centre tile; above it, enrage stays)",
				"enraged whatever the zone flags say unless the target's centre tile has a Lihzahrd wall", w => true, done: false,
				note: "NOT DONE with Calamity: its enrage needs WallType 87 on the tile under the player's centre. Framing.GetTileSafely hands out the real tile, so the only way is to write that wall into the world for the AI call; the world is saved by a thread pool thread while the game runs (client.log 22:05:04 'Saving world data'), so a flipped wall could be written into the saved world. Documented instead (vanilla Golem is fixed)"),
			V("duke-fishron", "Duke Fishron", new[] { 370 }, new EnvironmentLie(ArenaZones.None, SurfaceLie.Deep, OceanBandPx), Vanilla + " :50353 (flag6: damage and defense x2, faster)",
				"calm only with Y >= 800 px, Y <= worldSurface * 16 and X within 6400 px of a world edge: a mid-map arena is ENRAGED by the third clause", w => w.PlayerY < 800f || Below(w, w.PlayerY) || (w.PlayerX > 6400f && w.PlayerX < w.TilesX * 16f - 6400f),
				note: "Y < 800 px (the arena in the top 50 tiles of the world, the space layer) stays enraged: position.Y is the target's and is not touched"),
			V("duke-fishron", "Duke Fishron with Calamity's DukeFishronAI", new[] { 370 }, new EnvironmentLie(ArenaZones.None, SurfaceLie.Deep, OceanBandPx), Cal + " NPCs.VanillaNPCAIOverrides.Bosses.DukeFishronAI (:613, the same three clauses)",
				"enraged (the same clause)", w => w.PlayerY < 800f || Below(w, w.PlayerY) || (w.PlayerX > 6400f && w.PlayerX < w.TilesX * 16f - 6400f)),
			V("empress-of-light", "Empress of Light", new[] { 636 }, new EnvironmentLie(empressNight: true, nightDecisions: true), Vanilla + " :45507-45534 (ShouldEmpressBeEnraged = Main.dayTime; Remix: empressRageMode or Y < worldSurface * 16), :46142-46146 (flag4 = ShouldEmpressBeEnraged(); ai[3] += 2), :46171-46180 (9999 damage), :47135-47138; the AI reads no other hour but when already enraged (:46410-46423)",
				"the day form: 9999 contact and projectile damage, expert patterns; a form that began enraged leaves at night", w => (w.Ai3 == 2f || w.Ai3 == 3f) || w.AsksEmpressEnraged(),
				note: "the AI asks NPC.ShouldEmpressBeEnraged() at the top of every tick (flag4): the lie answers no for her own AI call, so the day can never set the rage bit again; the ai[3] cleaning only matters if she began enraged (a run's earlier tick)",
				unread: "decisions", hour: true),
			V("skeletron", "Skeletron", new[] { 35 }, new EnvironmentLie(clearDayMode: true, nightDecisions: true), Vanilla + " :20552-20555 (Main.IsItDay() -> ai[1] = 2: damage 1000, defense 9999, :20808)",
				"the dawn mode stays for good once set", w => w.Ai1 == 2f || w.AsksDay(), unread: "decisions", hour: true),
			V("skeletron-prime", "Skeletron Prime", new[] { 127 }, new EnvironmentLie(clearDayMode: true, nightDecisions: true), Vanilla + " :26562-26565 (Main.IsItDay() -> ai[1] = 2: damage 1000, defense 9999, :26748)",
				"the dawn mode stays for good once set", w => w.Ai1 == 2f || w.AsksDay(), unread: "decisions", hour: true),
			V("eye-of-cthulhu", "Eye of Cthulhu (and its servants)", new[] { 4, 5 }, new EnvironmentLie(nightDecisions: true), Vanilla + " :18734-18739 (aiStyle 4: Main.IsItDay() -> velocity.Y -= 0.04, EncourageDespawn(10), return), :52612-52616 (aiStyle 5, the servants of Cthulhu: the same flight by day)",
				"by day it flies away and despawns, its servants too", w => w.AsksDay(), leaves: true, hour: true),
			V("the-twins", "The Twins", new[] { 125, 126 }, new EnvironmentLie(nightDecisions: true), Vanilla + " :25326-25331 (aiStyle 30, Retinazer) and :25971-25976 (aiStyle 31, Spazmatism): Main.IsItDay() -> velocity.Y -= 0.04, EncourageDespawn(10), return",
				"by day both eyes fly away and despawn", w => w.AsksDay(), leaves: true, hour: true),
			V("the-destroyer", "The Destroyer (every segment)", new[] { 134, 135, 136 }, new EnvironmentLie(nightDecisions: true), Vanilla + " :51510-51520 (AI_037_Destroyer, run by every segment: Main.IsItDay() -> velocity.Y += 1, no attack, EncourageDespawn(10))",
				"by day it dives away and despawns", w => w.AsksDay(), leaves: true, hour: true),
			V("brain-of-cthulhu", "Brain of Cthulhu", new[] { 266 }, new EnvironmentLie(ArenaZones.Crimson, SurfaceLie.Zero), Vanilla + " :31720-31730 (dive), Calamity BrainOfCthulhuAI :593, :663, :1342, :3491 (onSurface: slower creepers, faster scythe)",
				"outside the Crimson it dives and leaves; with Calamity, above the surface it is also stronger", w => !Has(w, ArenaZones.Crimson) || Above(w, w.PlayerY), leaves: true),
			V("eater-of-worlds", "Eater of Worlds", new[] { 13, 14, 15 }, new EnvironmentLie(ArenaZones.Corrupt | ArenaZones.Crimson), Vanilla + " :53935-53979; Calamity EaterOfWorldsAI :610 (needs BOTH zones)",
				"outside the Corruption (vanilla) / without both zones (Calamity): runs straight down and removes itself", w => !(Has(w, ArenaZones.Corrupt) && Has(w, ArenaZones.Crimson)), leaves: true),
			// Calamity's own bosses of the roster
			M("DesertScourgeHead", "Desert Scourge", new EnvironmentLie(ArenaZones.Desert), Cal + " DesertScourgeHead :392 (timer 300, at 0: enrage scale +2, faster, direct chase)",
				"outside the desert its timer runs out: enraged", w => !Has(w, ArenaZones.Desert)),
			M("HiveMind", "Hive Mind", new EnvironmentLie(ArenaZones.Corrupt), Cal + " HiveMind :827-831, :1223-1227 (no ZoneCorrupt: timeLeft 60, it drops and the AI returns: it does not fight)",
				"outside the Corruption it does not fight", w => !Has(w, ArenaZones.Corrupt), leaves: true),
			M("PerforatorHive", "Perforator Hive", new EnvironmentLie(ArenaZones.Crimson), Cal + " PerforatorHive :341-345 (no ZoneCrimson: it falls with timeLeft 60 and the AI returns)",
				"outside the Crimson it does not fight", w => !Has(w, ArenaZones.Crimson), leaves: true),
			M("PlaguebringerGoliath", "Plaguebringer Goliath", new EnvironmentLie(ArenaZones.Jungle), Cal + " PlaguebringerGoliath :471 (timer 300, at 0: enraged)",
				"outside the jungle its timer runs out: enraged", w => !Has(w, ArenaZones.Jungle)),
			M("Dragonfolly", "Dragonfolly", new EnvironmentLie(ArenaZones.Jungle), Cal + " Dragonfolly :516 (localAI[1] up to 300: enraged)",
				"outside the jungle: enraged", w => !Has(w, ArenaZones.Jungle)),
			M("Polterghast", "Polterghast", new EnvironmentLie(ArenaZones.Dungeon), Cal + " Polterghast :594 (outside the dungeon and above the surface: despawnTimer 900 counts down, at 0 it leaves)",
				"in the sky arena it leaves after 15 s", w => !Has(w, ArenaZones.Dungeon) && Above(w, w.PlayerY), leaves: true),
			M("CeaselessVoid", "Ceaseless Void", new EnvironmentLie(surface: SurfaceLie.Zero), Cal + " CeaselessVoid :340-344 (player above the surface: timeLeft 60, it drifts up and the AI returns)",
				"above the surface it does not fight", w => Above(w, w.PlayerY), leaves: true),
			M("OldDuke", "Old Duke", new EnvironmentLie(ArenaZones.None, SurfaceLie.Deep, OldDukeBandPx), Cal + " OldDuke :1098 (Y < 300, under the surface, or X outside 8000 px of an edge: timer, at 0 enraged)",
				"enraged by the third clause in a mid-map arena", w => w.PlayerY < 300f || Below(w, w.PlayerY) || (w.PlayerX > 8000f && w.PlayerX < w.TilesX * 16f - 8000f),
				note: "Y < 300 px (the top 18 tiles) stays enraged"),
			M("Anahita", "Anahita", new EnvironmentLie(ArenaZones.None, SurfaceLie.Deep, OceanBandPx), Cal + " Anahita :384 (the Duke's clause: timer, at 0 enrage scale +2)",
				"enraged by the third clause in a mid-map arena", w => w.PlayerY < 800f || Below(w, w.PlayerY) || (w.PlayerX > 6400f && w.PlayerX < w.TilesX * 16f - 6400f)),
			M("Leviathan", "Leviathan", new EnvironmentLie(ArenaZones.None, SurfaceLie.Deep, OceanBandPx), Cal + " Leviathan :355 (the same clause)",
				"enraged by the third clause in a mid-map arena", w => w.PlayerY < 800f || Below(w, w.PlayerY) || (w.PlayerX > 6400f && w.PlayerX < w.TilesX * 16f - 6400f)),
			// not done: the condition is not a flag the host can write
			M("AquaticScourgeHead", "Aquatic Scourge", default, Cal + " AquaticScourgeHead :318 (player.Calamity().ZoneSulphur)",
				"outside the Sulphurous Sea it enrages", null, done: false, note: "NOT DONE: ZoneSulphur is read-only (Player.InModBiome<SulphurousSeaBiome>()), not a flag; and the catalog does not list this boss (its boss flag is set in its AI)"),
			M("BrimstoneElemental", "Brimstone Elemental", default, Cal + " BrimstoneElemental :450-468 (ZoneUnderworldHeight and Calamity().ZoneCalamity = InModBiome<BrimstoneCragsBiome>)",
				"outside the Brimstone Crags it enrages / leaves", null, done: false, note: "NOT DONE: a mod biome membership (InModBiome), not a writable flag; the Underworld half would need Main.UnderworldLayer, a computed property"),
			M("PrimordialWyrmHead", "Primordial Wyrm", default, Cal + " PrimordialWyrmHead :652 (Calamity().ZoneAbyssLayer4)",
				"outside the deepest abyss layer it behaves as 'not at home'", null, done: false, note: "NOT DONE: a mod biome zone of Calamity's player (ModPlayer), not a vanilla flag"),
			M("Providence", "Providence", default, Cal + " Providence :968-969 (ZoneHallow / ZoneUnderworldHeight read once, when biomeType is 0; hasBeenGivenFullPower)",
				"her biome is taken once at her first AI tick", null, done: false, note: "NOT DONE: read once at the first tick; whether she is the 'full power' form depends on hasBeenGivenFullPower, which nothing in her file sets (research [unknown]); the arena outside Hallow and the Underworld leaves her in the normal form"),
			M("Yharon", "Yharon", default, Cal + " Yharon :361-381 (a safeBox of +-3500 px around the player built on his first AI tick)",
				"he is enraged only by leaving that box", null, done: false, note: "NOT NEEDED: a still arena is 'home' (the box is built over the player); leaving it is the fight's own enrage"),
		};

		/// <summary>
		/// The enrages of the table that the lie cannot hide because they read the target's own position or a computed line (the Rows' notes):
		/// Plantera under the Underworld's line (Main.UnderworldLayer is a computed property, maxTilesY - 200, and cannot be written) and Duke
		/// Fishron in the top 800 px of the world (his clause reads the target's position.Y). Returns the words for the player ("is ...", after the
		/// boss's name) or null. <paramref name="playerTopY"/> is the target's position.Y, as the AI reads it.
		/// </summary>
		public static string Uncovered(int npcType, float playerTopY, int tilesY)
		{
			if ((npcType == 262 || npcType == 263) && playerTopY > (tilesY - 200) * 16f)
				return "is enraged in the Underworld whatever this option says (Terraria's own rule; it cannot be hidden)";
			if (npcType == 370 && playerTopY < 800f)
				return "is enraged this high in the world, in the top 50 tiles, whatever this option says (Terraria's own rule; it cannot be hidden)";
			return null;
		}

		/// <summary>
		/// A tripwire for the host (nothing here could be run in the game): after a covered boss's AI call under the lie, the mode the lie exists to
		/// prevent is set anyway (Skeletron's / Skeletron Prime's dawn mode, ai[1] == 2; the Empress's rage bit, ai[3] 2 or 3). That means the AI did not
		/// get the answer of the decisions (for example the JIT inlined Main.IsItDay into the AI), and the host says so once in client.log.
		/// </summary>
		public static bool HourLeaked(in EnvironmentLie lie, int npcType, float ai1, float ai3)
			=> lie.NightDecisions && (((npcType == 35 || npcType == 127) && ai1 == 2f) || (npcType == 636 && (ai3 == 2f || ai3 == 3f)));

		/// <summary>The vanilla bosses the table covers (their ids), in table order, once each: what the Cheats tooltip must name.</summary>
		public static IReadOnlyList<string> CoveredVanillaIds()
		{
			var ids = new List<string>();
			foreach (Row r in Rows)
				if (r.Done && r.ModName == null && !ids.Contains(r.BossId))
					ids.Add(r.BossId);
			return ids;
		}

		/// <summary>The Calamity classes the table covers, once each.</summary>
		public static IReadOnlyList<string> CoveredModClasses()
		{
			var ids = new List<string>();
			foreach (Row r in Rows)
				if (r.Done && r.ModName != null && !ids.Contains(r.ClassName))
					ids.Add(r.ClassName);
			return ids;
		}

		/// <summary>The rows that are NOT done (ids, once each): the vanilla boss ids and Calamity classes whose enrage the lie leaves alone, for the tooltip to say so.</summary>
		public static IReadOnlyList<string> NotCoveredIds()
		{
			var ids = new List<string>();
			foreach (Row r in Rows)
			{
				string id = r.ModName != null ? r.ClassName : r.BossId;
				if (!r.Done && !ids.Contains(id))
					ids.Add(id);
			}
			return ids;
		}

		private static Dictionary<int, EnvironmentLie> _vanilla;
		private static Dictionary<string, EnvironmentLie> _mod;

		/// <summary>The lie of a vanilla NPC type (the zone / surface / ocean lies of every done row for it, merged); none for any other type.</summary>
		public static EnvironmentLie ForVanilla(int npcType)
		{
			if (_vanilla == null)
			{
				var d = new Dictionary<int, EnvironmentLie>();
				foreach (Row r in Rows)
				{
					if (!r.Done || r.Types == null)
						continue;
					foreach (int t in r.Types)
						d[t] = d.TryGetValue(t, out EnvironmentLie old) ? Merge(old, r.Lie) : r.Lie;
				}
				_vanilla = d;
			}
			return _vanilla.TryGetValue(npcType, out EnvironmentLie lie) ? lie : default;
		}

		/// <summary>The lie of a modded class (only the rows with a mod name).</summary>
		public static EnvironmentLie ForMod(string mod, string cls)
		{
			if (_mod == null)
			{
				var d = new Dictionary<string, EnvironmentLie>();
				foreach (Row r in Rows)
					if (r.Done && r.ModName != null)
						d[r.ModName + "/" + r.ClassName] = r.Lie;
				_mod = d;
			}
			return mod != null && cls != null && _mod.TryGetValue(mod + "/" + cls, out EnvironmentLie lie) ? lie : default;
		}

		private static EnvironmentLie Merge(EnvironmentLie a, EnvironmentLie b)
			=> new(a.Zones | b.Zones, a.Surface != SurfaceLie.None ? a.Surface : b.Surface, Math.Max(a.NarrowBandPx, b.NarrowBandPx), a.ClearDayMode || b.ClearDayMode, a.EmpressNight || b.EmpressNight, a.NightDecisions || b.NightDecisions);
	}
}
