// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using MeleeTerraria.Common.Modes;
using MeleeTerraria.Common.Terrasmash;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Terraria;
using Terraria.ID;
using Terraria.IO;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;

// A world saved in the middle of a match and a game that closes before the next save (fix-1225-cc). The real MatchEnvironmentSystem.cs
// and TerrasmashWorld.cs: the file keeps the real clock, so the load does not end an eclipse or a blood moon; and whoever
// enters first keeps their own bed.
static class Program { static int Main() => WorldSaveTests.Run(); }

static class WorldSaveTests
{
	static int _passed, _failed;
	public static string LastLog;

	static void Check(string what, bool ok, string detail = "")
	{
		if (ok) _passed++; else _failed++;
		Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {what}{(detail.Length > 0 ? "  [" + detail + "]" : "")}");
	}

	public static int Run()
	{
		foreach (TerrasmashMode mode in new[] { TerrasmashMode.Stock, TerrasmashMode.Time, TerrasmashMode.Stamina, TerrasmashMode.BossRush })
			Clock(mode);
		ClockEdges();
		Beds();
		InstalledGame();
		Console.WriteLine(_failed == 0 ? $"TEST PASS: {_passed} checks" : $"TEST FAIL: {_failed} of {_passed + _failed} checks");
		return _failed == 0 ? 0 : 1;
	}

	// ---------------------------------------------------------------- the game

	/// <summary>What a save leaves on disk: the .wld's clock and events, and the .twld's data of each system.</summary>
	sealed class Disk { public (double Time, bool Day, int Moon, bool Blood, bool Eclipse) Header; public Dictionary<Type, TagCompound> Mod = new(); }

	/// <summary>One process with the mod loaded: the hooks in tModLoader's order.</summary>
	sealed class Game
	{
		readonly List<ModSystem> _systems = new() { new MatchEnvironmentSystem(), new FinalDestinationWorld() };

		public Game() { foreach (var s in _systems) s.Load(); }

		/// <summary>The process is gone: no hook of the world runs; the next process starts with the mod's statics clean.</summary>
		public void Kill() { MeleeModes.AnchorActive = false; foreach (var s in _systems) s.Unload(); Main.gameMenu = true; }

		public Disk Autosave()
		{
			var d = new Disk { Header = WorldFile.Save() };
			foreach (var s in _systems)
			{
				var tag = new TagCompound();
				s.SaveWorldData(tag);
				if (tag.Count > 0) d.Mod[s.GetType()] = tag;
			}
			return d;
		}

		/// <summary>LoadWorld on its thread, gameMenu = false, perhaps a world tick (Main.Update runs DoUpdate before the queued actions), then FinishPlayWorld.</summary>
		public void Enter(Disk d, Player p, bool tickBeforeFinish = false, bool onArena = false)
		{
			WorldFile.LoadHeader(d.Header);
			foreach (var s in _systems) s.OnWorldLoad();
			foreach (var s in _systems) if (d.Mod.TryGetValue(s.GetType(), out var tag)) s.LoadWorldData(tag);
			foreach (var s in _systems) s.PostWorldLoad();
			Main.gameMenu = false;
			Main.player[0] = p;
			if (tickBeforeFinish) Tick();
			p.Spawn();
			if (onArena) p.StandOn(Ax, Ay);
			new ArenaSpawnPlayer { Player = p }.OnEnterWorld();
			WorldFile.SetOngoingToTemps();
		}

		public void Tick()
		{
			foreach (var s in _systems) s.PreUpdateTime();
			Main.UpdateTime();
			// BossRushSystem.PostUpdateTime (NightRules)
			if (TerrasmashSystem.Mode == TerrasmashMode.BossRush && MatchEnvironmentSystem.PauseWorld) { Main.dayTime = false; Main.time = StageTimeOfDay.Midnight; }
		}

		/// <param name="invited">A Steam invitation accepted: Main.OpenPlayerSelect calls WorldGen.SaveAndQuit without SystemLoader.PreSaveAndQuit.</param>
		public Disk SaveAndQuit(bool invited = false)
		{
			if (!invited)
				foreach (var s in _systems) s.PreSaveAndQuit();
			WorldFile.CacheSaveTime();
			Disk d = Autosave();
			foreach (var s in _systems) s.OnWorldUnload();
			Main.gameMenu = true;
			return d;
		}
	}

	static void StartMatch(TerrasmashMode mode, bool day)
	{
		TerrasmashSystem.Mode = mode;
		TerrasmashSystem.Plan = new TerrasmashMatchPlan { Mode = mode, StageDay = day, StageTimeSet = StageTimeOfDay.Offers(mode) };
		MeleeModes.SetAnchor(true);
	}

	static Disk World(double time, bool day, bool blood = false, bool eclipse = false) => new() { Header = (time, day, 3, blood, eclipse) };

	static string Now() => $"{Main.time} {(Main.dayTime ? "day" : "night")}{(Main.eclipse ? " eclipse" : "")}{(Main.bloodMoon ? " blood moon" : "")}";

	// ---------------------------------------------------------------- the clock

	static void Clock(TerrasmashMode mode)
	{
		bool rush = mode == TerrasmashMode.BossRush;   // always midnight: only an eclipse is at risk
		foreach (bool eclipse in rush ? new[] { true } : new[] { true, false })
			foreach (bool early in new[] { false, true })
			{
				string what = $"{mode}, {(eclipse ? "eclipse, match at night" : "blood moon, match by day")}{(early ? ", a tick before FinishPlayWorld" : "")}";
				Main.tile = new Tilemap();
				var g = new Game();
				g.Enter(World(12345, eclipse, !eclipse, eclipse), new Player());
				StartMatch(mode, !eclipse);
				g.Tick(); g.Tick();
				bool forced = Main.dayTime != eclipse;
				Disk d = g.Autosave();
				string live = Now();
				g.Tick();
				Check($"{what}: the save leaves the match's clock on screen", forced && live == Now(), live);
				g.Kill();
				g = new Game();
				g.Enter(d, new Player(), early);
				TerrasmashSystem.Mode = TerrasmashMode.Terrasmash;
				g.Tick();
				Check($"{what}: closed after the autosave, the next load goes on from the real clock and the event is still on",
					Main.time == 12346 && Main.dayTime == eclipse && Main.eclipse == eclipse && Main.bloodMoon == !eclipse && Main.moonPhase == 3, Now());
				g.Kill();
			}
	}

	static void ClockEdges()
	{
		Main.tile = new Tilemap();
		var g = new Game();
		g.Enter(World(12345, true, eclipse: true), new Player());
		StartMatch(TerrasmashMode.Stock, false);
		g.Tick();
		Disk d = g.SaveAndQuit();
		Check("Save and Exit in the match: the file has the real clock and the eclipse", d.Header == (12345, true, 3, false, true), d.Header.ToString());
		MeleeModes.AnchorActive = false;
		g.Enter(World(500, false, blood: true), new Player());
		g.Tick();
		Check("another world opened afterwards keeps its own clock", Main.time == 501 && !Main.dayTime && Main.bloodMoon, Now());
		d = g.SaveAndQuit(invited: true);
		Check("a Steam invitation accepted without a match: the file has the live clock", d.Header == (501, false, 3, true, false), d.Header.ToString());
		foreach (var mode in new[] { TerrasmashMode.Stock, TerrasmashMode.BossRush })
		{
			g.Enter(World(12345, true, eclipse: true), new Player());
			StartMatch(mode, false);
			g.Tick();
			bool night = !Main.dayTime;
			d = g.SaveAndQuit(invited: true);
			Check($"a Steam invitation accepted in the match ({mode}): the file has the real clock and the eclipse", night && d.Header == (12345, true, 3, false, true), d.Header.ToString());
			MeleeModes.AnchorActive = false;
			g.Enter(d, new Player());
			g.Tick();
			Check($"and back in that world the eclipse goes on ({mode})", Main.time == 12346 && Main.dayTime && Main.eclipse, Now());
			g.SaveAndQuit();
		}
		TerrasmashSystem.Mode = TerrasmashMode.Terrasmash;
		g.Enter(World(500, false, blood: true), new Player());
		g.Tick();
		d = g.Autosave();
		Check("a save without a match writes the live clock", d.Header.Time == 501 && !d.Header.Day, d.Header.ToString());

		StartMatch(TerrasmashMode.Time, true);
		g.Tick();
		foreach (bool begins in new[] { false, true })
			foreach (bool first in new[] { true, false })
			{
				// the match must be in the other state before the save
				MeleeModes.AnchorActive = !begins;
				g.Tick();
				double real = MatchEnvironmentSystem.PauseWorld ? MatchEnvironmentSystem.World.Saved.Time : Main.time;
				Action change = () => { MeleeModes.AnchorActive = begins; g.Tick(); };
				if (first) WorldFile.BeforeCopy = change; else WorldFile.AfterCopy = change;
				d = g.Autosave();
				Check($"the match {(begins ? "begins" : "ends")} just {(first ? "before" : "after")} a save copies the clock: the file has the real one",
					MatchEnvironmentSystem.PauseWorld == begins && Math.Abs(d.Header.Time - real) <= 1 && !d.Header.Day && d.Header.Blood, d.Header.ToString());
			}
		g.Kill();
	}

	// ---------------------------------------------------------------- the beds

	const int Ax = 600, Ay = 200, BedA = 250, BedB = 950, BedY = 330;

	static void PlaceBed(int x) { Tile t = Main.tile[x, BedY - 1]; t.HasTile = true; t.TileType = TileID.Beds; }

	static int ArenaTiles()
	{
		int n = 0;
		for (int x = 0; x < Main.maxTilesX; x++)
			for (int y = 0; y < Main.maxTilesY; y++)
				if (Main.tile[x, y].HasTile && Main.tile[x, y].TileType >= 900) n++;
		return n;
	}

	static void Beds()
	{
		// who enters: A (was playing) or B, with a bed or without; first alone, then the other one after a new save
		foreach (var (aBed, first, firstBed) in new[] { (true, "B", true), (true, "B", false), (false, "B", true), (true, "A", true), (false, "A", false) })
			foreach (bool onArena in new[] { false, true })
			{
				string what = $"A {(aBed ? "with a bed" : "without a bed")} played; {first} enters first{(first == "A" ? "" : firstBed ? ", with a bed" : ", without a bed")}{(onArena ? ", standing on the arena" : "")}";
				Main.tile = new Tilemap();
				PlaceBed(BedA);
				PlaceBed(BedB);
				var a = new Player { Name = "A", File = aBed ? (BedA, BedY) : null };
				var g = new Game();
				g.Enter(World(1000, true), a);
				bool built = FinalDestinationWorld.Place(Ax, Ay, FinalDestinationShape.BigBattlefield(), out string why);
				int tiles = ArenaTiles();
				Disk d = g.Autosave();
				g.Kill();

				Player p = first == "A" ? a : new Player { Name = "B", File = firstBed ? (BedB, BedY) : null };
				(int X, int Y)? own = p.File;
				int home = own?.X ?? Main.spawnTileX;
				p.ChangeSpawnCalls = 0;
				g = new Game();
				g.Enter(d, p, onArena: onArena);
				Check($"{what}: the arena is gone, the bed is still their own", built && tiles > 0 && ArenaTiles() == 0 && p.File == own && p.ChangeSpawnCalls == 0,
					$"{why}{tiles} tiles, bed {own} -> {p.File}");
				Check($"{what}: they are at their own spawn, and the next respawn is there too", p.FeetX == home && Respawn(p) == home, $"feet {p.FeetX}, home {home}");
				d = g.SaveAndQuit();
				Check($"{what}: the world saved again has no arena record", !d.Mod.ContainsKey(typeof(FinalDestinationWorld)));
				Player other = first == "A" ? new Player { Name = "B", File = (BedB, BedY) } : a;
				own = other.File;
				g.Enter(d, other);
				Check($"{what}: {other.Name} enters later and keeps their own", other.File == own && Respawn(other) == (own?.X ?? Main.spawnTileX), $"{own} -> {other.File}");
				g.Kill();
			}

		// the same session: the match ends with the player on the arena
		Main.tile = new Tilemap();
		PlaceBed(BedA);
		var s = new Player { Name = "A", File = (BedA, BedY) };
		var game = new Game();
		game.Enter(World(1000, true), s);
		FinalDestinationWorld.Place(Ax, Ay, FinalDestinationShape.BigBattlefield(), out _);
		s.StandOn(Ax, Ay);
		MeleeModes.SetAnchor(false);
		Check("no crash: the match ends and the player goes back to their bed", ArenaTiles() == 0 && s.FeetX == BedA && s.File == (BedA, BedY), $"feet {s.FeetX}");
		game.Kill();
	}

	static int Respawn(Player p) { p.Spawn(); return p.FeetX; }

	// ---------------------------------------------------------------- the facts the stubs copy, read from the installed tModLoader

	static void InstalledGame()
	{
		string tml = typeof(WorldSaveTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().First(a => a.Key == "TML").Value;
		using var m = ModuleDefinition.ReadModule(Path.Combine(tml, "tModLoader.dll"));
		TypeDefinition file = m.GetType("Terraria.IO.WorldFile");
		List<Instruction> Il(TypeDefinition t, string name) => t.Methods.Single(x => x.Name == name && x.HasBody).Body.Instructions.ToList();
		int Call(List<Instruction> il, string name) => il.FindIndex(i => i.Operand is MethodReference r && r.Name == name);
		bool Copies(List<Instruction> il, string from, string to) => il.Any(i => i.OpCode == OpCodes.Ldsfld && ((FieldReference)i.Operand).Name == from
			&& i.Next.OpCode == OpCodes.Stsfld && ((FieldReference)i.Next.Operand).Name == to);
		bool Reads(List<Instruction> il, string field) => il.Any(i => i.OpCode == OpCodes.Ldsfld && ((FieldReference)i.Operand).Name == field);
		string Type(string field) => file.Fields.FirstOrDefault(f => f.Name == field && f.IsStatic && !f.IsInitOnly)?.FieldType.FullName;
		Check("tModLoader: WorldFile._tempTime is a double and _tempDayTime a bool, both writable", Type("_tempTime") == "System.Double" && Type("_tempDayTime") == "System.Boolean");
		var copy = Il(file, "SetTempToOngoing");
		Check("tModLoader: a save copies Main's clock to those temps (SetTempToOngoing)", Copies(copy, "time", "_tempTime") && Copies(copy, "dayTime", "_tempDayTime"));
		var save = Il(file, "InternalSaveWorld");
		Check("tModLoader: before it writes the file, and the header is written from the temps",
			Call(save, "SetTempToOngoing") >= 0 && Call(save, "SetTempToOngoing") < Call(save, "SaveWorld_Version2")
			&& Reads(Il(file, "SaveWorldHeader"), "_tempTime") && Reads(Il(file, "SaveWorldHeader"), "_tempDayTime"));
		bool FromCache(List<Instruction> il, string from, string to) => il.Any(i => i.OpCode == OpCodes.Ldsflda && ((FieldReference)i.Operand).Name == from
			&& i.Next.Next.OpCode == OpCodes.Stsfld && ((FieldReference)i.Next.Next.Operand).Name == to);
		var cached = Il(file, "SetTempToCache");
		var quit = Il(m.GetType("Terraria.WorldGen"), "SaveAndQuitCallBack");
		Check("tModLoader: the save on the way out takes the clock put aside before it (CacheSaveTime, SetTempToCache), and the world unloads after it",
			FromCache(cached, "_cachedTime", "_tempTime") && FromCache(cached, "_cachedDayTime", "_tempDayTime") && Call(save, "SetTempToCache") >= 0
			&& Call(save, "SetTempToCache") < Call(save, "SaveWorld_Version2") && Call(quit, "CacheSaveTime") >= 0
			&& Call(quit, "CacheSaveTime") < Call(quit, "SaveWorld") && Call(quit, "SaveWorld") < Call(quit, "OnWorldUnload"));
		var select = Il(m.GetType("Terraria.Main"), "OpenPlayerSelect");
		Check("tModLoader: an accepted invitation saves and quits without PreSaveAndQuit", Call(select, "SaveAndQuit") >= 0 && Call(select, "PreSaveAndQuit") < 0);
		var back = Il(file, "SetOngoingToTemps");
		var finish = Il(m.GetType("Terraria.WorldGen"), "FinishPlayWorld");
		Check("tModLoader: entering the world writes the temps over Main's clock, after Player.Spawn (so after PostWorldLoad and OnEnterWorld)",
			Copies(back, "_tempTime", "time") && Copies(back, "_tempDayTime", "dayTime") && Call(finish, "Spawn") >= 0 && Call(finish, "Spawn") < Call(finish, "SetOngoingToTemps"));
	}
}
