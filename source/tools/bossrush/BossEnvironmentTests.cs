// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using MeleeTerraria.Common.BossRush;
using EnvWorld = MeleeTerraria.Common.BossRush.BossEnvironment.EnvWorld;

// Round 2 of br-worms-loot (G15): the environment lies of the bosses (BossEnvironment). Pure: the table's models are the decompiled conditions
// (ans-grab out_NPC_all.txt, and Calamity 2.2.2's classes read from the user's .tmod copy) as arithmetic over a model world; the scope is the
// very Enter / Exit / Run the host calls from BossRushSystem.AiInOwnedContext's try/finally, over a model world. Evidence level: synthetic test.
// Sol review of round 2 (integration 1022): the decisions about the hour (the Eye, the Twins, the Destroyer, Skeletron, Prime and the Empress are
// judged on a world by day, and their day AI is run inside the lie), the strict call (no AI in the real world while a save holds the statics) and
// the list of the bosses the lie covers.
static class BossEnvironmentTests
{
	static Action<string, bool, string> _c;

	static void Check(string what, bool ok, string detail = "") => _c(what, ok, detail);

	public static void Run(Action<string, bool, string> check)
	{
		_c = check;
		Console.WriteLine("== 27. br-worms-loot round 2 (G15): the boss environment lies, one case per boss ==");
		PerBoss();
		Lookup();
		Scope();
		Hold();
		FinallyOrder();
		Pure();
		DayAi();
		TimeAskScope();
		Strict();
		Coverage();
	}

	/// <summary>The sky arena the user fights in: night, nothing around, the player at px (49496, 5072) in a 6400 x 1800 world with the surface at row 493.</summary>
	static EnvWorld Sky() => new();

	/// <summary>An arena under the surface (a cave): the Duke's and Old Duke's "under the surface" clause.</summary>
	static EnvWorld Under() => new() { PlayerY = 9400f, BossY = 9300f };

	static string Id(BossEnvironment.Row r) => r.ModName != null ? r.ClassName : r.BossId;

	static EnvironmentLie With(EnvironmentLie l, string without)
		=> new(without == "zones" ? ArenaZones.None : l.Zones, without == "surface" ? SurfaceLie.None : l.Surface, without == "narrow" ? 0 : l.NarrowBandPx, without != "day" && l.ClearDayMode, without != "empress" && l.EmpressNight, without != "decisions" && l.NightDecisions);

	static IEnumerable<string> Components(EnvironmentLie l)
	{
		if (l.Zones != ArenaZones.None) yield return "zones";
		if (l.Surface != SurfaceLie.None) yield return "surface";
		if (l.NarrowBandPx > 0) yield return "narrow";
		if (l.ClearDayMode) yield return "day";
		if (l.EmpressNight) yield return "empress";
		if (l.NightDecisions) yield return "decisions";
	}

	static void PerBoss()
	{
		var table = new System.Text.StringBuilder();
		table.AppendLine("Environment table (the AI's condition on the sky arena at night: before -> after the lie):");
		foreach (BossEnvironment.Row r in BossEnvironment.Rows)
		{
			if (!r.Done || r.Enraged == null)
			{
				table.AppendLine($"  {r.Name,-40} NOT DONE: {r.Note}");
				continue;
			}
			var pieces = Components(r.Lie).ToList();
			if (pieces.Count == 1 && pieces[0] == "decisions")
			{
				DayCase(r, table);   // the lie of the Eye, the Twins and the Destroyer is only the decisions about the hour: nothing to judge on a night arena
				continue;
			}
			bool deep = r.Lie.Surface == SurfaceLie.Deep;
			EnvWorld w0 = deep ? Under() : Sky();
			if (r.BossId is "skeletron" or "skeletron-prime") w0.Ai1 = 2f;      // a day tick before the night was written left it in the dawn mode
			if (r.BossId == "empress-of-light") w0.Ai3 = 2f;                    // she began enraged
			bool before = r.Enraged(w0);
			EnvWorld w1 = w0.Lied(r.Lie);
			bool after = r.Enraged(w1);
			table.AppendLine($"  {r.Name,-40} {(r.Leaves ? "leaves / does not fight" : "enraged")}: {before} -> {after}   [{r.Lie}]{(r.Note != null ? "   note: " + r.Note : "")}");
			var controls = new List<string>();
			foreach (string comp in Components(r.Lie).Where(c => c != r.Unread && c != "decisions"))
			{
				// the Eater under Calamity needs BOTH zones; a lie without one component must bring the condition back (the negative control of each piece)
				EnvWorld wc = w0.Lied(With(r.Lie, comp));
				if (!r.Enraged(wc)) controls.Add(comp);
			}
			Check($"{r.Name}: the sky arena at night {(r.Leaves ? "makes it leave or not fight" : "enrages it")} ({before}), the lie takes that away ({after}), and each piece it reads is needed (without: {string.Join(", ", Components(r.Lie).Where(c => c != r.Unread && c != "decisions"))} -> condition back)",
				before && !after && controls.Count == 0, controls.Count == 0 ? "" : "not needed or not working: " + string.Join(",", controls));
			if (r.Lie.NightDecisions)
				DayCase(r, table);
		}
		Console.Write(table.ToString());

		// pieces of the table that a single check expresses better
		BossEnvironment.Row eater = BossEnvironment.Rows.First(r => r.BossId == "eater-of-worlds");
		EnvWorld sky = Sky();
		Check("Eater of Worlds: Corruption alone (the vanilla answer) still leaves Calamity's AI refusing (it asks for BOTH zones, EaterOfWorldsAI :610); both together do not",
			eater.Enraged(sky.Lied(new EnvironmentLie(ArenaZones.Corrupt))) && !eater.Enraged(sky.Lied(eater.Lie)));
		BossEnvironment.Row golemCal = BossEnvironment.Rows.First(r => r.Name.StartsWith("Golem with Calamity", StringComparison.Ordinal));
		Check("Golem with Calamity's GolemAI: NOT DONE, documented: its enrage needs a Lihzahrd wall on the tile under the player (the world's tile would have to be written during the AI call, and the autosave thread could save it); the lie leaves it enraged and says so",
			!golemCal.Done && golemCal.Note != null && golemCal.Note.Contains("NOT DONE") && golemCal.Enraged(sky.Lied(golemCal.Lie)));
		var notDone = BossEnvironment.Rows.Where(r => !r.Done).Select(r => Id(r)).OrderBy(x => x).ToArray();
		Check("the conditions that are not flags the host can write are listed as not done, each with its reason: " + string.Join(", ", notDone),
			notDone.SequenceEqual(new[] { "AquaticScourgeHead", "BrimstoneElemental", "PrimordialWyrmHead", "Providence", "Yharon", "golem" }.OrderBy(x => x)) && BossEnvironment.Rows.Where(r => !r.Done).All(r => !string.IsNullOrEmpty(r.Note)));

		// the Empress in a Remix world: above the surface she is enraged and, at night, leaves; the lie makes her the night form
		var remix = new EnvWorld { Remix = true, EmpressRageMode = true, Ai3 = 3f, BossY = 5000f };
		BossEnvironment.Row empress = BossEnvironment.Rows.First(r => r.BossId == "empress-of-light");
		EnvWorld remixLied = remix.Lied(empress.Lie);
		Check("Empress of Light in a Remix world (enraged above the surface; empressRageMode stuck on; ai[3] = 3, phase 2 enraged): the lie sets ai[3] to 1 (phase 2 stays, the rage bit goes), rage mode off and worldSurface 0 for her AI",
			empress.Enraged(remix) && !empress.Enraged(remixLied) && remixLied.Ai3 == 1f && !remixLied.EmpressRageMode && remixLied.WorldSurface == 0.0);
		// Round 3 (review finding 9): the controls take the pieces of her Remix lie apart, ONE at a time, and each one alone must leave her enraged
		EnvWorld bitOnly = remix.Clone();                       // only the ai[3] bit: no rage static, no surface (what the AI-field edit alone does)
		BossEnvironment.Prepare(in empress.Lie, ref bitOnly.Ai1, ref bitOnly.Ai3);
		EnvWorld noSurface = remix.Clone();                     // the bit and the rage static, but the real surface left in place
		BossEnvironment.Prepare(in empress.Lie, ref noSurface.Ai1, ref noSurface.Ai3);
		noSurface.EmpressRageMode = false;
		EnvWorld noRageStatic = remix.Clone();                  // the bit and the surface at 0, but empressRageMode left stuck on
		BossEnvironment.Prepare(in empress.Lie, ref noRageStatic.Ai1, ref noRageStatic.Ai3);
		noRageStatic.WorldSurface = 0.0;
		Check("Empress in Remix, control 1 of 3: only the ai[3] bit (rage static still on, surface real) -> still enraged (the bit alone is not the lie)", bitOnly.Ai3 == 1f && empress.Enraged(bitOnly));
		Check("Empress in Remix, control 2 of 3: the bit and the rage static off, but the real worldSurface (boss above row 493) -> still enraged: 'Y < worldSurface * 16' is why the surface half exists", noSurface.Ai3 == 1f && !noSurface.EmpressRageMode && noSurface.WorldSurface == 493.0 && empress.Enraged(noSurface));
		Check("Empress in Remix, control 3 of 3: the bit and the surface at 0, but empressRageMode stuck on -> still enraged (the static is why the rage half exists)", noRageStatic.Ai3 == 1f && noRageStatic.WorldSurface == 0.0 && noRageStatic.EmpressRageMode && empress.Enraged(noRageStatic));
		Check("Empress in a Remix world, all three halves together are what makes her calm; and Enter itself puts back the real surface, rage static and bit's world on Exit",
			!empress.Enraged(remixLied) && remixLied.Ai3 == 1f && !remixLied.EmpressRageMode && remixLied.WorldSurface == 0.0);
		var restoreW = remix.Clone();
		BossEnvironment.Run(restoreW, in empress.Lie, () => { });
		Check("after her AI call the Remix statics are the real ones again (worldSurface 493, empressRageMode as it was)", restoreW.WorldSurface == 493.0 && restoreW.EmpressRageMode && restoreW.Held == 0);
	}

	static bool Same(EnvironmentLie a, EnvironmentLie b) => a.Zones == b.Zones && a.Surface == b.Surface && a.NarrowBandPx == b.NarrowBandPx && a.ClearDayMode == b.ClearDayMode && a.EmpressNight == b.EmpressNight && a.NightDecisions == b.NightDecisions;

	/// <summary>
	/// Sol review of round 2, finding 1: a boss that reads the HOUR is judged on a world by day, fresh (nothing cleared beforehand): the day
	/// enrages it or sends it away, the lie makes its AI be told it is night, and without that half of the lie the day is read again.
	/// </summary>
	static void DayCase(BossEnvironment.Row r, System.Text.StringBuilder table)
	{
		var d0 = new EnvWorld { Night = false };
		bool before = r.Enraged(d0);
		EnvWorld d1 = d0.Lied(r.Lie);
		bool after = r.Enraged(d1);
		EnvWorld back = d0.Lied(With(r.Lie, "decisions"));
		table.AppendLine($"  {r.Name,-40} by day {(r.Leaves ? "leaves / does not fight" : "enraged")}: {before} -> {after}   (without the decisions: {r.Enraged(back)})");
		Check($"{r.Name}: by day it {(r.Leaves ? "leaves or does not fight" : "is enraged")} ({before}), with the lie its AI is told it is night ({after}), and without the decisions half of the lie the day is read again ({r.Enraged(back)})",
			before && !after && r.Enraged(back));
	}

	static void Lookup()
	{
		var bad = new List<string>();
		foreach (BossEnvironment.Row r in BossEnvironment.Rows.Where(r => r.Done && r.ModName == null))
			foreach (int t in r.Types)
				if (!Same(BossEnvironment.ForVanilla(t), r.Lie)) bad.Add($"{r.Name}/{t}");
		foreach (BossEnvironment.Row r in BossEnvironment.Rows.Where(r => r.Done && r.ModName != null))
			if (!Same(BossEnvironment.ForMod(r.ModName, r.ClassName), r.Lie)) bad.Add($"{r.ClassName}");
		Check("every vanilla type and Calamity class of the table gets exactly its lie", bad.Count == 0, string.Join(",", bad));
		var inTable = BossEnvironment.Rows.Where(r => r.Done && r.ModName == null).SelectMany(r => r.Types).ToHashSet();
		var others = BossRushRoster.Default.SelectMany(s => s.Cores.Concat(s.Parts).Concat(s.Minions)).Distinct().Where(t => !inTable.Contains(t)).ToList();
		Check($"the other {others.Count} NPC types of the roster (King Slime, Deerclops, Queen Slime, the Cultist, Moon Lord, Skeletron's hands, Prime's limbs, the probes, every other minion) get no lie at all", others.All(t => BossEnvironment.ForVanilla(t).IsNone));
		Check("the hour's lie covers the Eye and its servants, both Twins, every segment of the Destroyer, Skeletron, Prime and the Empress",
			new[] { 4, 5, 125, 126, 134, 135, 136, 35, 127, 636 }.All(t => BossEnvironment.ForVanilla(t).NightDecisions) && new[] { 36, 128, 139, 50 }.All(t => !BossEnvironment.ForVanilla(t).NightDecisions));
		Check("a class of another mod with the same name, the unfixed Calamity classes (Crabulon, the not-done rows) and nulls get no lie",
			BossEnvironment.ForMod("OtherMod", "HiveMind").IsNone && BossEnvironment.ForMod("CalamityMod", "Crabulon").IsNone && BossEnvironment.ForMod("CalamityMod", "AquaticScourgeHead").IsNone && BossEnvironment.ForMod("CalamityMod", "Providence").IsNone
			&& BossEnvironment.ForMod(null, "HiveMind").IsNone && BossEnvironment.ForMod("CalamityMod", null).IsNone);
		Check("a default lie is none; the table's lies are not none", new EnvironmentLie().IsNone && BossEnvironment.Rows.Where(r => r.Done).All(r => !r.Lie.IsNone));
	}

	/// <summary>A world whose WorldSurface refuses to be written back (a throw inside the restore): the rest must still be restored and the hold released.</summary>
	sealed class ThrowingWorld : IEnvironmentWorld
	{
		public readonly EnvWorld Inner = new();
		public bool ThrowOnSurfaceSet;
		public ArenaZones Zones { get => Inner.Zones; set => Inner.Zones = value; }
		public double WorldSurface { get => Inner.WorldSurface; set { if (ThrowOnSurfaceSet && value != 0.0 && value != Inner.TilesY) throw new InvalidOperationException("restore refused"); Inner.WorldSurface = value; } }
		public int TilesX { get => Inner.TilesX; set => Inner.TilesX = value; }
		public int TilesY => Inner.TilesY;
		public bool Remix => Inner.Remix;
		public bool EmpressRageMode { get => Inner.EmpressRageMode; set => Inner.EmpressRageMode = value; }
		public float PlayerX => Inner.PlayerX;
		public bool NightDecisions { get => Inner.NightDecisions; set => Inner.NightDecisions = value; }
		public bool TryHoldGlobals() => Inner.TryHoldGlobals();
		public void ReleaseGlobals() => Inner.ReleaseGlobals();
	}

	/// <summary>The model world with the host's TimeAsk behind its NightDecisions, as LiveEnvironment has it: what the detours of Main.IsItDay and NPC.ShouldEmpressBeEnraged read.</summary>
	sealed class TimeWorld : IEnvironmentWorld
	{
		public readonly EnvWorld Inner = new();
		public ArenaZones Zones { get => Inner.Zones; set => Inner.Zones = value; }
		public double WorldSurface { get => Inner.WorldSurface; set => Inner.WorldSurface = value; }
		public int TilesX { get => Inner.TilesX; set => Inner.TilesX = value; }
		public int TilesY => Inner.TilesY;
		public bool Remix => Inner.Remix;
		public bool EmpressRageMode { get => Inner.EmpressRageMode; set => Inner.EmpressRageMode = value; }
		public float PlayerX => Inner.PlayerX;
		public bool NightDecisions { get => TimeAsk.Shown; set => TimeAsk.Shown = value; }
		public bool TryHoldGlobals() => Inner.TryHoldGlobals();
		public void ReleaseGlobals() => Inner.ReleaseGlobals();
	}

	static void Scope()
	{
		var lies = BossEnvironment.Rows.Where(r => r.Done).Select(r => r.Lie).ToList();
		int leaked = 0, duringWrong = 0;
		foreach (EnvironmentLie lie in lies)
		{
			var w = new EnvWorld { Zones = ArenaZones.Snow | ArenaZones.Corrupt, EmpressRageMode = true, Remix = true };   // a real snow + corruption zone, a stuck rage mode, a Remix world: all must come back
			EnvWorld before = w.Clone();
			ArenaZones during = ArenaZones.None;
			double ws = -1; int tx = -1;
			bool threw = false;
			try
			{
				BossEnvironment.Run(w, in lie, () => { during = w.Zones; ws = w.WorldSurface; tx = w.TilesX; throw new InvalidOperationException("the AI threw"); });
			}
			catch (InvalidOperationException)
			{
				threw = true;
			}
			if (!threw || !w.SameState(before)) leaked++;
			if (during != (before.Zones | lie.Zones)) duringWrong++;
		}
		Check($"for each of the table's {lies.Count} lies, an exception inside the AI call leaves the zones, worldSurface, maxTilesX, the Empress's rage mode and the hold exactly as they were (nothing survives the finally)", leaked == 0, leaked + " leaked");
		Check("during the call the zones are the real ones plus the lie's (a real snow / corruption zone is kept, not cleared)", duringWrong == 0, duringWrong + " wrong");

		// what the AI sees during the call, for the statics
		var duke = BossEnvironment.ForVanilla(BossRushRoster.DukeFishron);
		var dw = new EnvWorld();
		double dws = -1; int dtx = -1;
		BossEnvironment.Run(dw, in duke, () => { dws = dw.WorldSurface; dtx = dw.TilesX; });
		Check($"Duke Fishron: during its AI the world is as deep as it gets (worldSurface {dws} = the last row, 1799 of 1800) and maxTilesX is {dtx} (the target's X + 6400 px, in tiles); after it, 493 and 6400",
			dws == 1799.0 && dtx == 3493 && dw.WorldSurface == 493.0 && dw.TilesX == 6400);

		// nesting: Plantera's lie around the Eater's, each restoring its own part
		var outer = BossEnvironment.ForVanilla(BossRushRoster.Plantera);
		var inner = BossEnvironment.ForVanilla(BossRushRoster.EaterofWorldsHead);
		var nw = new EnvWorld { Zones = ArenaZones.Snow };
		ArenaZones inInner = 0, inOuter = 0; double wsInner = -1;
		BossEnvironment.Run(nw, in outer, () =>
		{
			inOuter = nw.Zones;
			BossEnvironment.Run(nw, in inner, () => { inInner = nw.Zones; wsInner = nw.WorldSurface; });
			if (nw.Zones != inOuter || nw.WorldSurface != 0.0) inInner = ArenaZones.None;   // the inner exit must give back the OUTER lie, not the real world
		});
		Check("nested AI calls (a boss whose AI runs another's): the inner exit gives back the outer lie and the outer exit the real world",
			inOuter == (ArenaZones.Snow | ArenaZones.Jungle) && inInner == (ArenaZones.Snow | ArenaZones.Jungle | ArenaZones.Corrupt | ArenaZones.Crimson) && wsInner == 0.0 && nw.Zones == ArenaZones.Snow && nw.WorldSurface == 493.0 && nw.Held == 0);

		// a save is running: the statics are not touched, the zones (not in the world file) still are
		var sw = new EnvWorld { Saving = true };
		ArenaZones sz = 0; double sws = -1; int stx = -1;
		var dukeLie = BossEnvironment.ForVanilla(BossRushRoster.DukeFishron);
		BossEnvironment.Run(sw, in dukeLie, () => { sws = sw.WorldSurface; stx = sw.TilesX; });
		var plantera = BossEnvironment.ForVanilla(BossRushRoster.Plantera);
		BossEnvironment.Run(sw, in plantera, () => { sz = sw.Zones; sws = sw.WorldSurface; });
		Check("while the world is being saved the statics (worldSurface, maxTilesX) are never touched (the save thread writes them); the zone flags still are; nothing is left held",
			stx == 6400 && sws == 493.0 && sz == ArenaZones.Jungle && sw.Held == 0 && sw.WorldSurface == 493.0 && sw.TilesX == 6400);

		// a throw while restoring one piece: the others are restored and the hold is released
		var tw = new ThrowingWorld();
		var both = new EnvironmentLie(ArenaZones.Jungle, SurfaceLie.Zero, 0, false, false);
		bool rethrown = false;
		try
		{
			BossEnvironment.Run(tw, in both, () => { tw.ThrowOnSurfaceSet = true; });
		}
		catch (InvalidOperationException) { rethrown = true; }
		Check("if restoring the surface throws, the zones are still restored and the hold released (nested finally); the throw is not swallowed", rethrown && tw.Inner.Zones == ArenaZones.None && tw.Inner.Held == 0);

		// outside the Boss Rush / for any other NPC: the default lie does nothing and asks for nothing
		var nothing = new EnvWorld { Zones = ArenaZones.Snow };
		EnvWorld nothingBefore = nothing.Clone();
		var none = default(EnvironmentLie);
		BossEnvironment.Run(nothing, in none, () => { });
		Check("the default lie (every other NPC, and everything outside a run: the host never enters it) changes nothing and never takes the hold", nothing.SameState(nothingBefore) && nothing.HoldCalls == 0);
	}

	/// <summary>
	/// Round 3 (review finding 2): the autosave thread's handshake. The invariant: the save callback NEVER runs while a lie holds the statics; when
	/// the wait runs out with a lie still in place, there is no save at all (the game saves again at the next autosave).
	/// </summary>
	static void Hold()
	{
		// a lie that never ends: no save, the flag is lowered, the next lie is accepted
		var h = new StaticsHold();
		bool entered = h.TryEnter();
		int saves = 0;
		bool ran = h.RunSave(() => saves++, 60);
		bool accepts = h.TryEnter();
		Check("a lie still in place when the wait runs out: NO save (false, the save callback never ran), the save flag is lowered and the next lie is accepted again",
			entered && !ran && saves == 0 && !h.Saving && accepts && h.Lies == 2);
		h.Exit(); h.Exit();

		// no lie: the save runs, once, and the flag is lowered
		var h2 = new StaticsHold();
		int saves2 = 0; bool during2 = false;
		bool ran2 = h2.RunSave(() => { saves2++; during2 = h2.Saving; }, 60);
		Check("no lie in flight: the save runs once, with the flag up while it runs, down afterwards", ran2 && saves2 == 1 && during2 && !h2.Saving);

		// a lie that ends inside the wait: the save runs after it, with no lie in place
		var h3 = new StaticsHold();
		h3.TryEnter();
		var releaser = new System.Threading.Thread(() => { System.Threading.Thread.Sleep(80); h3.Exit(); });
		releaser.Start();
		int liesDuringSave = -1;
		bool ran3 = h3.RunSave(() => liesDuringSave = h3.Lies, 5000);
		releaser.Join();
		Check("a lie that ends inside the wait: the save runs after it, with no lie in place (lies during the save: " + liesDuringSave + ")", ran3 && liesDuringSave == 0);

		// a lie that wants the statics during a save is refused
		var h4 = new StaticsHold();
		bool refused = false;
		h4.RunSave(() => { refused = !h4.TryEnter(); }, 100);
		Check("a lie that wants the statics while a save runs is refused (and counted), it does not wait and does not change anything", refused && h4.Refused == 1 && h4.Lies == 0 && !h4.Saving);

		// the flag is lowered even when the save throws
		var h5 = new StaticsHold();
		bool threw = false;
		try { h5.RunSave(() => throw new InvalidOperationException("disk full"), 60); } catch (InvalidOperationException) { threw = true; }
		Check("a save that throws leaves the flag lowered and the throw is not swallowed", threw && !h5.Saving && h5.TryEnter());

		// stress: four threads lying in a loop, one thread saving; the statics are a shared number the lie sets and puts back
		int badWithHold = StressSave(useHold: true, out int savesDone, out int refusedTotal);
		Check($"stress: 4 threads lying in a loop against {savesDone} saves: the save callback saw a lie in place {badWithHold} times (must be 0); {refusedTotal} lies were refused while saves ran", badWithHold == 0 && savesDone > 0);
		int badNaive = StressSave(useHold: false, out int naiveSaves, out _);
		Check($"control: the same stress with a save that does not use the hold sees a lie in place ({badNaive} of {naiveSaves} saves): the stress is able to catch it", badNaive > 0);
	}

	static int StressSave(bool useHold, out int savesDone, out int refusedTotal)
	{
		var hold = new StaticsHold();
		int stop = 0, bad = 0, saves = 0;
		int[] shared = { 0 };   // the "worldSurface": 0 while real, 1 while a lie is in place
		var workers = new System.Threading.Thread[4];
		for (int i = 0; i < workers.Length; i++)
		{
			workers[i] = new System.Threading.Thread(() =>
			{
				var spin = new System.Threading.SpinWait();
				while (System.Threading.Volatile.Read(ref stop) == 0)
				{
					if (hold.TryEnter())
					{
						System.Threading.Volatile.Write(ref shared[0], 1);
						for (int k = 0; k < 40; k++) spin.SpinOnce(-1);
						System.Threading.Volatile.Write(ref shared[0], 0);
						hold.Exit();
					}
					else System.Threading.Thread.Yield();
				}
			});
			workers[i].IsBackground = true;
			workers[i].Start();
		}
		var clock = System.Diagnostics.Stopwatch.StartNew();
		int target = useHold ? 300 : 100000;
		while (saves < target && clock.ElapsedMilliseconds < (useHold ? 20000 : 3000))
		{
			Action save = () =>
			{
				saves++;
				if (System.Threading.Volatile.Read(ref shared[0]) != 0) bad++;
			};
			if (useHold) hold.RunSave(save, 5000);
			else save();
			if (!useHold && bad > 0) break;
			System.Threading.Thread.Yield();
		}
		System.Threading.Volatile.Write(ref stop, 1);
		foreach (var w in workers) w.Join();
		savesDone = saves;
		refusedTotal = hold.Refused;
		return bad;
	}

	/// <summary>
	/// Round 3 (review finding 7): the order of the host's finally blocks. The environment is put back by <c>BossEnvironment.Run</c>'s own
	/// finally, INSIDE the reader context's finally, so by the time the reader context is left the world is the real one - on the normal path and
	/// when the AI throws. (The rounds 1-2 shape put the environment back OUTSIDE it, after the reader context.)
	/// </summary>
	static void FinallyOrder()
	{
		var lie = BossEnvironment.ForVanilla(BossRushRoster.Plantera);
		foreach (bool throws in new[] { false, true })
		{
			var w = new EnvWorld { Zones = ArenaZones.Snow };
			EnvWorld before = w.Clone();
			EnvWorld atReaderExit = null;
			try
			{
				try
				{
					BossEnvironment.Run(w, in lie, () => { if (throws) throw new InvalidOperationException("the AI threw"); });
				}
				finally
				{
					atReaderExit = w.Clone();   // OwnedBossAi.Exit(previous) runs here in AiInOwnedContext
				}
			}
			catch (InvalidOperationException) { }
			Check($"finally order (the AI {(throws ? "throws" : "returns")}): when the reader context is left the world is already the real one (zones {atReaderExit.Zones}, surface {atReaderExit.WorldSurface}, hold {atReaderExit.Held})", atReaderExit.SameState(before));
		}
		// control: the rounds 1-2 shape (the environment entered OUTSIDE and put back AFTER the reader context's exit) - the reader context is left under the lie
		var w2 = new EnvWorld { Zones = ArenaZones.Snow };
		EnvWorld seen = null;
		var saved = default(EnvironmentSaved);
		try
		{
			BossEnvironment.Enter(w2, in lie, ref saved);
			try { throw new InvalidOperationException("the AI threw"); }
			catch (InvalidOperationException) { }
			finally { seen = w2.Clone(); }      // reader context's exit, under the lie
		}
		finally
		{
			BossEnvironment.Exit(w2, ref saved);
		}
		Check("control: with the environment restored AFTER the reader context's exit (the rounds 1-2 shape) the reader context is left while the lie is still in place, which is the order the review found", !seen.SameState(new EnvWorld { Zones = ArenaZones.Snow }) && seen.Zones != ArenaZones.Snow);
		// a throw while restoring does not skip the next piece or the reader context's finally
		var tw = new ThrowingWorld();
		var both = new EnvironmentLie(ArenaZones.Jungle, SurfaceLie.Zero, 0, false, false);
		bool readerExitRan = false;
		try
		{
			try { BossEnvironment.Run(tw, in both, () => { tw.ThrowOnSurfaceSet = true; }); }
			finally { readerExitRan = true; }
		}
		catch (InvalidOperationException) { }
		Check("a throw while restoring the surface still runs the reader context's finally afterwards, and the zones are back by then", readerExitRan && tw.Inner.Zones == ArenaZones.None && tw.Inner.Held == 0);
	}

	/// <summary>
	/// Sol review of round 2, finding 1: the DAY AI itself, run inside the lie. Each model is the first branch of the AI that reads the hour, as the
	/// decompile writes it (the rows give the lines), asking the world through the same question the host's detours answer. Fields cleared before
	/// the AI are not enough: the AI reads the hour again in the same call and sets the mode back, so every model is also run WITHOUT the lie.
	/// </summary>
	static void DayAi()
	{
		var models = new Dictionary<string, Action<EnvWorld>>
		{
			// :20552-20555 / :26562-26565: if (IsItDay() && ai[1] != 3 && ai[1] != 2) ai[1] = 2
			["skeletron"] = w => { if (w.AsksDay() && w.Ai1 != 3f && w.Ai1 != 2f) w.Ai1 = 2f; },
			["skeletron-prime"] = w => { if (w.AsksDay() && w.Ai1 != 3f && w.Ai1 != 2f) w.Ai1 = 2f; },
			// :46142-46146, :46171-46180: flag4 = ShouldEmpressBeEnraged(); if (life == lifeMax && flag4 && !genuinelyEnraged) ai[3] += 2; if (flag4) every damage = 9999
			["empress-of-light"] = w => { bool flag4 = w.AsksEmpressEnraged(); if (flag4 && !(w.Ai3 == 2f || w.Ai3 == 3f)) w.Ai3 += 2f; w.Damage = flag4 ? 9999 : 40; },
			// :18734, :25326, :25971, :51510, :52612: if (IsItDay()) { velocity.Y -= ...; EncourageDespawn(10); return; }
			["eye-of-cthulhu"] = w => { if (w.AsksDay()) w.Left = true; },
			["the-twins"] = w => { if (w.AsksDay()) w.Left = true; },
			["the-destroyer"] = w => { if (w.AsksDay()) w.Left = true; },
		};
		int ran = 0;
		var bad = new List<string>();
		foreach (BossEnvironment.Row r in BossEnvironment.Rows.Where(x => x.Done && x.Lie.NightDecisions))
		{
			if (!models.TryGetValue(r.BossId, out Action<EnvWorld> ai)) { bad.Add(r.BossId + " has no model"); continue; }
			var inside = new EnvWorld { Night = false };
			BossEnvironment.Prepare(in r.Lie, ref inside.Ai1, ref inside.Ai3);
			BossEnvironment.Run(inside, in r.Lie, () => ai(inside));
			var without = new EnvWorld { Night = false };
			ai(without);
			bool calm = inside.Ai1 == 0f && inside.Ai3 == 0f && !inside.Left && inside.Damage != 9999;
			bool wakes = without.Ai1 == 2f || without.Ai3 == 2f || without.Left || without.Damage == 9999;
			if (!calm || !wakes) bad.Add($"{r.BossId}: inside calm {calm}, without the lie it wakes {wakes}");
			ran++;
		}
		Check($"the day AI of the {ran} covered bosses that read the hour, run on a world by day: inside the lie nothing wakes (no dawn mode, no rage bit, no 9999, nobody leaves); without it each one does",
			ran == 6 && bad.Count == 0, string.Join("; ", bad));

		// the Empress in a Remix world (IsItDay is always no there; her rage is a static and her height): the question is answered the same
		BossEnvironment.Row empress = BossEnvironment.Rows.First(r => r.BossId == "empress-of-light");
		var remix = new EnvWorld { Night = false, Remix = true, EmpressRageMode = true, BossY = 5000f };
		var remixControl = remix.Clone();
		models["empress-of-light"](remixControl);
		BossEnvironment.Run(remix, in empress.Lie, () => models["empress-of-light"](remix));
		Check("the Empress in a Remix world (rage static on, above the surface): enraged without the lie, calm inside it, and the rage static is back afterwards",
			remixControl.Damage == 9999 && remix.Damage == 40 && remix.Ai3 == 0f && remix.EmpressRageMode);

		// the hour is the only thing the decisions touch: the clock and the statics of the world are the real ones inside the call
		var live = new EnvWorld { Night = false };
		bool nightFlagIntact = false; double surface = -1;
		BossEnvironment.Run(live, in BossEnvironment.Rows.First(r => r.BossId == "skeletron").Lie, () => { nightFlagIntact = !live.Night; surface = live.WorldSurface; });
		Check("the world's clock is never written: inside Skeletron's lie it is still day by the clock and the surface is the real one (only the AI's question is answered)", nightFlagIntact && surface == 493.0 && !live.Night);
	}

	/// <summary>The host's flag (TimeAsk) follows the scope exactly: set inside the AI call, back after it, back when the AI throws, nested calls restore their own.</summary>
	static void TimeAskScope()
	{
		Check("outside a lie TimeAsk answers the real hour", TimeAsk.IsItDay(true) && !TimeAsk.IsItDay(false) && !TimeAsk.Shown);
		var skeletron = BossEnvironment.ForVanilla(35);
		var quiet = BossEnvironment.ForVanilla(BossRushRoster.KingSlime);
		var w = new TimeWorld();
		bool insideDay = true, afterShown = true, quietInside = false;
		BossEnvironment.Run(w, in skeletron, () =>
		{
			insideDay = TimeAsk.IsItDay(true);
			BossEnvironment.Run(w, in quiet, () => quietInside = TimeAsk.Shown);   // a nested AI of a boss with no lie runs inside the outer call: it stays asked for the night (the outer AI is still running)
		});
		afterShown = TimeAsk.Shown;
		Check("inside a covered boss's AI call the hour is asked for the night, and after it the real hour is back", !insideDay && quietInside && !afterShown && TimeAsk.IsItDay(true));
		bool thrown = false;
		try { BossEnvironment.Run(w, in skeletron, () => throw new InvalidOperationException("the AI threw")); }
		catch (InvalidOperationException) { thrown = true; }
		Check("when the AI throws the real hour is back (the finally)", thrown && !TimeAsk.Shown && TimeAsk.IsItDay(true));
		var inner = BossEnvironment.ForVanilla(636);
		bool innerBack = false;
		BossEnvironment.Run(w, in skeletron, () =>
		{
			BossEnvironment.Run(w, in inner, () => { });
			innerBack = TimeAsk.Shown;   // the inner exit gives back the OUTER lie, not the real hour
		});
		Check("nested covered calls: the inner exit gives back the outer lie, the outer exit the real hour", innerBack && !TimeAsk.Shown);
	}

	/// <summary>
	/// Sol review of round 2 and the coordinator's decision: the AI of a spawned boss never sees the real world. When the lie needs the statics and a
	/// save holds them, RunExact does not run the AI that tick (a Boss Rush run keeps Run: its boss is shown the real world for that second).
	/// </summary>
	static void Strict()
	{
		var plantera = BossEnvironment.ForVanilla(BossRushRoster.Plantera);
		var saving = new EnvWorld { Saving = true, Zones = ArenaZones.Snow };
		EnvWorld before = saving.Clone();
		int ran = 0;
		bool result = BossEnvironment.RunExact(saving, in plantera, () => ran++);
		Check("a world save holds the statics: Plantera's AI is NOT run (false), the zones are given back and nothing is left held", !result && ran == 0 && saving.SameState(before) && saving.Held == 0);
		var free = new EnvWorld { Zones = ArenaZones.Snow };
		bool zonesInside = false; double surfaceInside = -1;
		bool result2 = BossEnvironment.RunExact(free, in plantera, () => { ran++; zonesInside = (free.Zones & ArenaZones.Jungle) != 0; surfaceInside = free.WorldSurface; });
		Check("no save: the AI runs inside the whole lie (the jungle, a surface that is not above her) and everything is put back", result2 && ran == 1 && zonesInside && surfaceInside == 0.0 && free.WorldSurface == 493.0 && free.Zones == ArenaZones.Snow && free.Held == 0);
		var skeletron = BossEnvironment.ForVanilla(35);
		var savingToo = new EnvWorld { Saving = true };
		bool result3 = BossEnvironment.RunExact(savingToo, in skeletron, () => ran++);
		Check("a lie that needs no static (the hour's decisions) is never held back by a save: Skeletron's AI runs", result3 && ran == 2 && !savingToo.NightDecisions);
		var empress = BossEnvironment.ForVanilla(636);
		var remixSaving = new EnvWorld { Saving = true, Remix = true };
		Check("... except where the lie also writes statics (the Empress in Remix): held back", !BossEnvironment.RunExact(remixSaving, in empress, () => ran++) && ran == 2);
		var throwing = new EnvWorld();
		bool thrown = false;
		try { BossEnvironment.RunExact(throwing, in plantera, () => throw new InvalidOperationException("the AI threw")); }
		catch (InvalidOperationException) { thrown = true; }
		Check("an AI that throws inside the strict call still gives everything back", thrown && throwing.SameState(new EnvWorld()));
		var none = default(EnvironmentLie);
		Check("the default lie runs the AI and asks for nothing", BossEnvironment.RunExact(new EnvWorld(), in none, () => ran++) && ran == 3);

		// the tripwire the host logs once
		var skelLie = BossEnvironment.ForVanilla(35);
		var primeLie = BossEnvironment.ForVanilla(127);
		var empLie = BossEnvironment.ForVanilla(636);
		var eyeLie = BossEnvironment.ForVanilla(4);
		Check("the tripwire: a covered boss that ends its AI call in the dawn mode (Skeletron, Prime: ai[1] == 2) or with the Empress's rage bit (ai[3] 2 or 3) means the decisions did not take",
			BossEnvironment.HourLeaked(in skelLie, 35, 2f, 0f) && BossEnvironment.HourLeaked(in primeLie, 127, 2f, 0f) && BossEnvironment.HourLeaked(in empLie, 636, 0f, 2f) && BossEnvironment.HourLeaked(in empLie, 636, 0f, 3f));
		Check("... and says nothing for a calm boss, a boss without the lie, or a field that is not its mode (Skeletron's ai[3], the Empress's ai[1], the Eye)",
			!BossEnvironment.HourLeaked(in skelLie, 35, 0f, 3f) && !BossEnvironment.HourLeaked(in skelLie, 35, 1f, 0f) && !BossEnvironment.HourLeaked(in empLie, 636, 2f, 1f) && !BossEnvironment.HourLeaked(in empLie, 636, 0f, 1f)
			&& !BossEnvironment.HourLeaked(in eyeLie, 4, 2f, 2f) && !BossEnvironment.HourLeaked(default(EnvironmentLie), 35, 2f, 0f));

		// what the lie cannot hide is said
		Check("Plantera in the Underworld (below maxTilesY - 200) and Duke Fishron in the top 800 px are enraged whatever the option says; the summon names them",
			BossEnvironment.Uncovered(BossRushRoster.Plantera, (1800 - 200) * 16f + 16f, 1800) != null && BossEnvironment.Uncovered(BossRushRoster.DukeFishron, 700f, 1800) != null
			&& BossEnvironment.Uncovered(BossRushRoster.PlanterasHook, 40000f, 1800) != null);
		Check("... and nothing is said elsewhere: Plantera above the Underworld, the Duke at 800 px or lower, any other boss",
			BossEnvironment.Uncovered(BossRushRoster.Plantera, 5000f, 1800) == null && BossEnvironment.Uncovered(BossRushRoster.DukeFishron, 800f, 1800) == null && BossEnvironment.Uncovered(BossRushRoster.Golem, 40000f, 1800) == null
			&& BossEnvironment.Uncovered(BossRushRoster.SkeletronHead, 100f, 1800) == null);
	}

	/// <summary>The bosses the lie covers, by id, pinned: the Cheats tooltip names exactly these (PauseMenuTests' glue check reads the tooltip).</summary>
	static void Coverage()
	{
		Check("the vanilla bosses covered, in the table's order: " + string.Join(", ", BossEnvironment.CoveredVanillaIds()),
			BossEnvironment.CoveredVanillaIds().SequenceEqual(new[] { "plantera", "queen-bee", "golem", "duke-fishron", "empress-of-light", "skeletron", "skeletron-prime", "eye-of-cthulhu", "the-twins", "the-destroyer", "brain-of-cthulhu", "eater-of-worlds" }));
		Check("the Calamity bosses covered: " + string.Join(", ", BossEnvironment.CoveredModClasses()),
			BossEnvironment.CoveredModClasses().SequenceEqual(new[] { "DesertScourgeHead", "HiveMind", "PerforatorHive", "PlaguebringerGoliath", "Dragonfolly", "Polterghast", "CeaselessVoid", "OldDuke", "Anahita", "Leviathan" }));
		Check("the rows NOT done (their enrage stays): " + string.Join(", ", BossEnvironment.NotCoveredIds()),
			BossEnvironment.NotCoveredIds().SequenceEqual(new[] { "golem", "AquaticScourgeHead", "BrimstoneElemental", "PrimordialWyrmHead", "Providence", "Yharon" }));
	}

	static void Pure()
	{
		Check("NarrowedTilesX: 6400 wide, target at 49496 px, band 6400 -> 3493 tiles, and the Duke's third clause is then false; target near the left edge (5000 px) or within the band of the right edge (99000 px) -> unchanged; band 0 -> unchanged; a tiny world -> unchanged",
			BossEnvironment.NarrowedTilesX(6400, 49496f, 6400) == 3493 && !(49496f > 6400f && 49496f < 3493 * 16f - 6400f) && BossEnvironment.NarrowedTilesX(6400, 5000f, 6400) == 6400 && BossEnvironment.NarrowedTilesX(6400, 99000f, 6400) == 6400
			&& BossEnvironment.NarrowedTilesX(6400, 49496f, 0) == 6400 && BossEnvironment.NarrowedTilesX(300, 20000f, 6400) == 300 && BossEnvironment.NarrowedTilesX(6400, 49496f, 8000) == 3593);
		Check("Empress ai[3]: 2 -> 0 and 3 -> 1 (the rage bit goes, phase 2 stays); 0, 1 and anything else are left; she is never sent back to phase 1 by assigning 0",
			BossEnvironment.EmpressNightAi3(2f) == 0f && BossEnvironment.EmpressNightAi3(3f) == 1f && BossEnvironment.EmpressNightAi3(0f) == 0f && BossEnvironment.EmpressNightAi3(1f) == 1f && BossEnvironment.EmpressNightAi3(7f) == 7f);
		Check("Skeletron / Prime ai[1]: 2 (the dawn mode) -> 0; 0, 1 and 3 (the leave state ClearStickyLeave owns) are left",
			BossEnvironment.DayModeAi1(2f) == 0f && BossEnvironment.DayModeAi1(0f) == 0f && BossEnvironment.DayModeAi1(1f) == 1f && BossEnvironment.DayModeAi1(3f) == 3f);
		float a1 = 2f, a3 = 3f;
		var skel = BossEnvironment.ForVanilla(35);
		var emp = BossEnvironment.ForVanilla(636);
		bool c1 = BossEnvironment.Prepare(in skel, ref a1, ref a3);
		bool c2 = BossEnvironment.Prepare(in emp, ref a1, ref a3);
		float b1 = 3f, b3 = 3f;
		bool c3 = BossEnvironment.Prepare(in skel, ref b1, ref b3);
		Check("Prepare edits only the field of its own lie (Skeletron's lie leaves ai[3], the Empress's leaves ai[1]) and reports a change only when there was one", c1 && c2 && a1 == 0f && a3 == 1f && !c3 && b1 == 3f && b3 == 3f);
		var emptyW = new EnvWorld();
		var skelLie = BossEnvironment.ForVanilla(35);
		BossEnvironment.Run(emptyW, in skelLie, () => { });
		Check("lies that touch no static (zones, the day mode) never take the hold: a Skeletron AI call asks the world for nothing", emptyW.HoldCalls == 0);
		var surfaceLie = BossEnvironment.ForVanilla(BossRushRoster.QueenBee);
		BossEnvironment.Run(emptyW, in surfaceLie, () => { });
		Check("lies that touch a static (the surface) take the hold exactly once per call and release it", emptyW.HoldCalls == 1 && emptyW.Held == 0);
	}
}
