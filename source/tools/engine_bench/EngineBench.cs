// SPDX-License-Identifier: GPL-3.0-or-later
// agent:engine-tml-bridge -- headless bench for step 5 of docs/ENGINE_PLAN.md.
// Runs the MOD'S OWN Common/Engine files (linked by engine_bench.csproj) against melee_core.dll:
//   1. TileCollision tests (pure, no DLL);
//   2. EnginePad (A8) tests (pure);
//   3. the action_state -> sheet table, checked against the decomp's enum dump if given;
//   4. Mario's shorthop + fullhop through EngineSession / MeleeCore on a TileCollision floor,
//      compared bit for bit with the .slp truth and with the verifier's DLL run;
//   5. a simulated mod reload, the arena budget (reactive -6 and proactive) and the step cost.
// Usage:
//   dotnet run -c Release -- [--dll P] [--files D] [--verify DIR] [--out DIR] [--decomp-enum FILE]
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Fighters;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.Physics;

static class EngineBench
{
	static int Passes, Fails;

	static void Check(string id, bool ok, string what)
	{
		if (ok) Passes++; else Fails++;
		Console.WriteLine($"{(ok ? "PASS" : "FAIL")} | {id} | {what}");
	}

	static void Say(string s) => Console.WriteLine(s);

	static string Arg(string[] a, string name, string def)
	{
		int i = Array.IndexOf(a, name);
		return i >= 0 && i + 1 < a.Length ? a[i + 1] : def;
	}

	static string Hx(float f) => BitConverter.SingleToUInt32Bits(f).ToString("X8");

	static int Main(string[] args)
	{
		string dll = Arg(args, "--dll", Environment.GetEnvironmentVariable("MELEE_DLL") ?? MeleeCore.DefaultDllPath);
		string files = Arg(args, "--files", Environment.GetEnvironmentVariable("TERRASMASH_FILES") ?? MeleeCore.DefaultFilesDir);
		string verify = Arg(args, "--verify", Environment.GetEnvironmentVariable("MELEE_VERIFY") ?? "");
		string outDir = Arg(args, "--out", "out");
		string decompEnum = Arg(args, "--decomp-enum", null);
		Directory.CreateDirectory(outDir);
		Say($"[bench] {RuntimeInformation.FrameworkDescription} {RuntimeInformation.ProcessArchitecture} pid {Environment.ProcessId}");
		Say($"[bench] dll {dll} | files {files} | verify {verify} | out {Path.GetFullPath(outDir)}");

		TestCollision();
		TestPad();
		TestActionClips(decompEnum);
		if (File.Exists(dll))
			TestEngine(dll, files, verify, outDir);
		else
			Say("SKIP | E00 | no DLL at " + (string.IsNullOrWhiteSpace(dll) ? "(unset)" : dll) + ". TEST SKIP");

		Say($"[bench] {Passes} PASS, {Fails} FAIL");
		return Fails == 0 ? 0 : 1;
	}

	// ======================================================================== 1. TileCollision

	/// <summary>rows[j] is tile row j, top to bottom: '#' solid, '=' platform, anything else empty.</summary>
	static TileCell[,] Grid(params string[] rows)
	{
		int h = rows.Length, w = rows[0].Length;
		var g = new TileCell[w, h];
		for (int j = 0; j < h; j++)
		for (int i = 0; i < w; i++)
			g[i, j] = rows[j][i] == '#' ? TileCell.Solid : rows[j][i] == '=' ? TileCell.Platform : TileCell.Empty;
		return g;
	}

	static (float nx, float ny) Normal(CollisionMesh m, int l)
	{
		float x0 = m.X(m.V0(l)), y0 = m.Y(m.V0(l)), x1 = m.X(m.V1(l)), y1 = m.Y(m.V1(l));
		return (-(y1 - y0), x1 - x0);   // mplib.c
	}

	/// <summary>Exactly what TileCollision computes for a pixel offset from the origin.</summary>
	static float U(int px) => px / MeleeUnits.ToPixels;

	static string Lines(CollisionMesh m)
	{
		if (m == null) return "(null)";
		var sb = new StringBuilder();
		for (int l = 0; l < m.LineCount; l++)
			sb.Append($"[{l}: k{m.Kind(l)} f0x{m.Flags(l):X} ({m.X(m.V0(l)):0.###},{m.Y(m.V0(l)):0.###})->({m.X(m.V1(l)):0.###},{m.Y(m.V1(l)):0.###}) p{m.Prev0(l)} n{m.Next0(l)}] ");
		return sb.ToString();
	}

	static CollisionMesh Build(TileCell[,] g, int tx, int ty, int oxTiles, int oyTiles)
	{
		var m = TileCollision.Build(g, tx, ty, (tx + oxTiles) * 16, (ty + oyTiles) * 16, out string why);
		if (m == null) Say("  build failed: " + why);
		return m;
	}

	static void TestCollision()
	{
		Say("== 1. TileCollision");
		const float T = 16f / MeleeUnits.ToPixels;   // one tile in Melee units

		// T1: flat floor -> exactly one floor line, left -> right, on y = +0.0 (origin on its top edge)
		var m = Build(Grid("..........", "..........", "..........", "##########", "##########"), 100, 50, 5, 3);
		Check("T1", m != null && m.LineCount == 1 && m.Floors == 1 && m.Flags(0) == TileCollision.KindFloor
			&& m.X(m.V0(0)) < m.X(m.V1(0)) && Hx(m.Y(m.V0(0))) == "00000000" && Hx(m.Y(m.V1(0))) == "00000000"
			&& m.X(m.V0(0)) == U(-80) && m.X(m.V1(0)) == U(80) && m.Prev0(0) == -1 && m.Next0(0) == -1
			&& Normal(m, 0).ny > 0 && Normal(m, 0).nx == 0,
			"suelo plano -> 1 linea de suelo (flags 1), izq->der, y = +0.0 exacto, x = +-5 tiles, normal +Y: " + Lines(m));

		// T2 (v2.7): a platform in the air -> its deck (0x101 / lo 0x100) and a 0.05 u stub at each free end (0x301 / lo 0x300),
		// one joint, no walls or ceiling
		m = Build(Grid("..........", "...====...", ".........."), 0, 0, 0, 2);
		bool t2 = m != null && m.LineCount == 3 && m.Platforms == 3 && m.Floors == 0 && m.JointCount == 1 && m.Ledges == 2;
		if (t2)
		{
			int deck = Enumerable.Range(0, 3).First(l => (m.Flags(l) & TileCollision.FlagLedge) == 0);
			t2 = m.Flags(deck) == 0x101 && m.LoFlags(deck) == 0x100 && m.Y(m.V0(deck)) == U(16)
				&& Enumerable.Range(0, 3).Where(l => l != deck).All(l => m.Flags(l) == 0x301 && m.LoFlags(l) == 0x300)
				&& Enumerable.Range(0, 3).Min(l => m.X(m.V0(l))) == U(48) && Enumerable.Range(0, 3).Max(l => m.X(m.V1(l))) == U(112);
		}
		Check("T2", t2, "plataforma -> cubierta 0x101 + 2 cabos 0x301 (campo 7 = 0x100 / 0x300), sin paredes ni techo: " + Lines(m));

		// T3: a vertical wall -> one wall. Right face of a solid = RightWall (normal +X), left face = LeftWall.
		m = Build(Grid("####......", "####......", "####......"), 0, 0, 0, 3);
		Check("T3a", m != null && m.LineCount == 1 && m.RightWalls == 1 && m.Kind(0) == TileCollision.KindRightWall
			&& m.X(m.V0(0)) == U(64) && m.Y(m.V0(0)) > m.Y(m.V1(0)) && Normal(m, 0).nx > 0,
			"pared vertical (cara derecha del solido) -> 1 RightWall, arriba->abajo, normal +X: " + Lines(m));
		m = Build(Grid("......####", "......####", "......####"), 0, 0, 0, 3);
		Check("T3b", m != null && m.LineCount == 1 && m.LeftWalls == 1 && m.Kind(0) == TileCollision.KindLeftWall
			&& m.Y(m.V0(0)) < m.Y(m.V1(0)) && Normal(m, 0).nx < 0,
			"pared vertical (cara izquierda) -> 1 LeftWall, abajo->arriba, normal -X: " + Lines(m));

		// T4: a step -> floor, wall, floor, linked in that order; Y flips (higher in Terraria = larger y in Melee)
		m = Build(Grid("..........", ".....#####", ".....#####", "##########", "##########"), 0, 0, 0, 3);
		bool t4 = m != null && m.LineCount == 4 && m.Floors == 3 && m.LeftWalls == 1 && m.RightWalls == 0 && m.Ceilings == 0 && m.Ledges == 1;
		if (t4)
		{
			int wall = Enumerable.Range(0, 4).First(l => m.Kind(l) == TileCollision.KindLeftWall);
			int lo = Enumerable.Range(0, 4).First(l => m.Kind(l) == TileCollision.KindFloor && m.Y(m.V0(l)) == 0f);
			int stub = Enumerable.Range(0, 4).First(l => (m.Flags(l) & TileCollision.FlagLedge) != 0);
			int hi = Enumerable.Range(0, 4).First(l => l != lo && l != stub && m.Kind(l) == TileCollision.KindFloor);
			t4 = m.Next0(lo) == wall && m.Prev0(wall) == lo && m.Next0(wall) == -1 && m.Prev0(stub) == -1 && m.Next0(stub) == hi
			     && m.Prev0(hi) == stub && m.Prev0(lo) == -1 && m.Next0(hi) == -1
			     && m.Y(m.V0(stub)) == U(32) && m.X(m.V0(stub)) == U(80) && m.X(m.V1(lo)) == U(80) && m.LoFlags(stub) == TileCollision.FlagLedge;
		}
		Check("T4", t4, "escalon de 2 tiles -> suelo, pared, cabo de borde 0x200, suelo alto; pared.next0 = -1 (enlace exterior del borde cortado): " + Lines(m));

		// T5: a floating block -> a closed clockwise loop of 4, every normal pointing out of the block
		m = Build(Grid("..........", "..####....", "..####....", ".........."), 0, 0, 0, 0);
		bool t5 = m != null && m.LineCount == 6 && m.Floors == 3 && m.Ceilings == 1 && m.RightWalls == 1 && m.LeftWalls == 1 && m.Ledges == 2;
		if (t5)
		{
			float cx = 4 * T, cy = -2 * T;   // block centre in Melee units
			int left = Enumerable.Range(0, 6).First(l => (m.Flags(l) & TileCollision.FlagLedge) != 0 && m.Prev0(l) == -1);
			int rwall = Enumerable.Range(0, 6).First(l => m.Kind(l) == TileCollision.KindRightWall);
			int Walk(int from) { int at = from, steps = 0; while (at >= 0 && steps < 10) { at = m.Next0(at); steps++; } return steps; }
			t5 = Walk(left) == 3 && Walk(rwall) == 3 && m.Prev0(rwall) == -1;   // stub, deck, stub | right wall, ceiling, left wall
			for (int l = 0; l < 6; l++)
			{
				var (nx, ny) = Normal(m, l);
				float mx = (m.X(m.V0(l)) + m.X(m.V1(l))) / 2 - cx, my = (m.Y(m.V0(l)) + m.Y(m.V1(l))) / 2 - cy;
				t5 &= nx * mx + ny * my > 0 && (m.Next0(l) < 0 || m.Prev0(m.Next0(l)) == l);
			}
		}
		Check("T5", t5, "bloque flotante -> cubierta + 2 cabos 0x200, pared dcha, techo, pared izq; normales hacia fuera; enlaces simetricos salvo los exteriores de los bordes (-1): " + Lines(m));

		// T6: collinear merge over 200 tiles, and two solids touching at a corner keep separate loops
		var wide = new string[3];
		wide[0] = new string('.', 200); wide[1] = new string('#', 200); wide[2] = new string('#', 200);
		m = Build(Grid(wide), 0, 0, 0, 1);
		Check("T6a", m != null && m.LineCount == 1, "200 tiles colineales -> 1 sola linea");
		m = Build(Grid("......", "..#...", "...#..", "......"), 0, 0, 0, 0);
		bool t6 = m != null && m.LineCount == 11 && m.JointCount == 2 && m.Ledges == 3;
		if (t6)
			for (int l = 0; l < m.LineCount; l++)
				t6 &= (m.Next0(l) < 0 || (m.LineJoint[m.Next0(l)] == m.LineJoint[l] && m.Prev0(m.Next0(l)) == l));
		Check("T6b", t6, "dos solidos que se tocan en diagonal -> dos joints; sus contornos no se cruzan en el vertice compartido (cada enlace dentro de su joint); 3 bordes (el del solido de arriba a la derecha no: el de abajo ocupa su hueco): " + Lines(m));

		// T7: a platform meeting a solid's corner at the same height: the floor walks onto the platform
		m = Build(Grid("........", "####====", "####...."), 0, 0, 0, 1);
		bool t7 = m != null && m.Floors == 1 && m.Platforms == 1 && m.RightWalls == 1;
		if (t7)
		{
			int fl = Enumerable.Range(0, m.LineCount).First(l => m.Flags(l) == TileCollision.KindFloor);
			int pl = Enumerable.Range(0, m.LineCount).First(l => (m.Flags(l) & TileCollision.FlagPlatform) != 0);
			t7 = m.Next0(fl) == pl && m.Prev0(pl) == fl;
		}
		Check("T7", t7, "suelo solido seguido de plataforma a la misma altura: suelo.next0 = plataforma: " + Lines(m));

		// T8: over the engine's limits -> null with the reason, never a truncated mesh
		var cb = new TileCell[70, 70];
		for (int i = 0; i < 70; i++) for (int j = 0; j < 70; j++) cb[i, j] = (i + j) % 2 == 0 ? TileCell.Solid : TileCell.Empty;
		var big = TileCollision.Build(cb, 0, 0, 0, 0, out string why8);
		Check("T8", big == null && why8 != null && why8.Contains("limit"), "tablero 70x70 -> null y motivo: " + why8);

		// T9: the unit functions round-trip and the origin row is +0.0f, not -0.0f
		Check("T9", Hx(TileCollision.PxToUnitsY(800, 800)) == "00000000" && TileCollision.PxToUnitsY(800 - 35, 800) == 10f
			&& TileCollision.UnitsToPxY(10f, 800) == 765f && TileCollision.PxToUnitsX(835, 800) == 10f,
			"unidades: 3.5 px/u, Y invertida, fila del origen = +0.0f");
	}

	// ======================================================================== 2. EnginePad (A8)

	static void TestPad()
	{
		Say("== 2. EnginePad (A8: controller.c)");
		MtbPad P(int sx, int sy, PadButton b = PadButton.None, int tl = 0, int cx = 0, int cy = 0)
			=> EnginePad.FromRaw(new MeleePad { StickX = sx, StickY = sy, Buttons = b, TriggerL = tl, CStickX = cx, CStickY = cy });

		var n = P(0, 0);
		Check("P1", n.Buttons == 0 && n.StickX == 0 && n.StickY == 0 && n.TriggerL == 0 && n.Reserved == 0, "neutro -> todo 0");
		Check("P2", P(0, 0, PadButton.X).Buttons == 0x400, "X -> 0x400 (HSD_PAD_X), igual que el pre-frame del .slp");
		var r = P(80, 0);
		Check("P3", r.StickX == 1f && r.Buttons == EnginePad.StickRight, $"stick (80,0) -> 1.0 y bit 0x80000 (ADConvert): {Hx(r.StickX)} 0x{r.Buttons:X}");
		var d = P(80, 80);
		Check("P4", d.StickX == 56 / 80f && d.StickY == 56 / 80f && d.Buttons == EnginePad.StickUp,
			$"diagonal de teclado (80,80) -> recorte radial a (56,56) = 0.7, bit 'arriba' (pi/4 en float > pi/4 en double): 0x{d.Buttons:X}");
		var s = P(20, 0);
		Check("P5", s.StickX == 0.25f && s.Buttons == 0, "stick 20 -> 0.25 y sin bit de direccion (adc_th 30)");
		var tlt = P(-40, 0);
		Check("P6", tlt.StickX == -0.5f && tlt.Buttons == EnginePad.StickLeft, "modificador tilt (-40,0) -> -0.5 y bit izquierda");
		var tr = P(0, 0, PadButton.L, 140);
		Check("P7", tr.TriggerL == 1f && tr.Buttons == 0x40 && P(0, 0, PadButton.None, 200).TriggerL == 1f,
			"gatillo 140 -> 1.0 con L digital; 200 se recorta a 140");
		Check("P8", P(0, 0, PadButton.Z).Buttons == 0x10 && P(0, 0, PadButton.LR).Buttons == 0,
			"Z cruza sola (A + 0.35 los sintetiza Fighter_procInput) y el bit LR no se envia");
		var c = P(0, 0, PadButton.None, 0, 0, -80);
		Check("P9", c.CStickY == -1f && c.Buttons == EnginePad.CDown, "C-stick abajo -> -1.0 y bit 0x200000");
	}

	// ======================================================================== 3. action -> sheet

	static void TestActionClips(string decompEnum)
	{
		Say("== 3. action_state -> hoja");
		Check("A1", EngineActionClips.MotionNames.Length == 351, $"{EngineActionClips.MotionNames.Length} nombres (341 comunes + 10 de Mario)");
		if (decompEnum != null && File.Exists(decompEnum))
		{
			var names = new List<string>();
			foreach (string line in File.ReadLines(decompEnum))
			{
				var mm = Regex.Match(line, @"ftCo_MS_(\w+)");
				if (mm.Success && mm.Groups[1].Value != "None" && mm.Groups[1].Value != "Count") names.Add(mm.Groups[1].Value);
			}
			int diff = 0; string first = null;
			for (int i = 0; i < Math.Max(names.Count, EngineActionClips.CommonCount); i++)
			{
				string a = i < names.Count ? names[i] : "<falta>", b = i < EngineActionClips.CommonCount ? EngineActionClips.MotionNames[i] : "<falta>";
				if (a != b) { diff++; first ??= $"{i}: decomp {a} / tabla {b}"; }
			}
			Check("A2", names.Count == 341 && diff == 0, $"la tabla 0..340 coincide con el enum del decomp ({names.Count} nombres, {diff} distintos{(first != null ? ", primero " + first : "")})");
		}
		else
			Say("INFO | A2 | sin --decomp-enum: no se re-lee el enum del decomp");

		if (MarioClips.All == null || MarioClips.All.Count == 0)
		{
			Say("SKIP | A3 | generated Mario clips are absent. TEST SKIP");
			return;
		}
		Func<string, bool> has = MarioClips.All.ContainsKey;
		string C(int a, bool air = false) => EngineActionClips.ClipFor(a, air, has).Clip;
		Check("A3", C(14) == "Wait1" && C(24) == "Squat" && C(25) == "JumpF" && C(42) == "Landing" && C(29) == "Fall"
			&& C(343) == "SpecialN" && C(344, true) == "SpecialN" && C(322, true) == "Fall" && C(322) == "Wait1" && C(212) == "Catch",
			"14->Wait1, 24 KneeBend->Squat, 25->JumpF, 42->Landing, 343 SpecialN, 344 SpecialAirN->SpecialN, 322 Entry->Fall/Wait1");
		int direct = 0, subst = 0, none = 0;
		for (int a = 0; a < EngineActionClips.MotionNames.Length; a++)
		{
			var (clip, sub) = EngineActionClips.ClipFor(a, false, has);
			if (clip == null) none++; else if (sub) subst++; else direct++;
		}
		Say($"INFO | A4 | estados con hoja propia {direct}, por sustitucion o reserva {subst}, sin hoja {none}; hojas de Mario {MarioClips.All.Count}");
	}

	// ======================================================================== 4-5. the engine

	sealed class Row { public Dictionary<string, string> F = new(); }

	static List<Dictionary<string, string>> Csv(string path)
	{
		var rows = new List<Dictionary<string, string>>();
		string[] head = null;
		foreach (string line in File.ReadLines(path))
		{
			var c = line.Split(',');
			if (head == null) { head = c; continue; }
			var d = new Dictionary<string, string>();
			for (int i = 0; i < head.Length && i < c.Length; i++) d[head[i]] = c[i];
			rows.Add(d);
		}
		return rows;
	}

	static readonly string[] Fields = { "action_state", "action_frame", "facing", "pos_x", "pos_y", "self_vel_x", "self_vel_y",
		"kb_vel_x", "kb_vel_y", "ground_vel", "airborne", "jumps_left", "percent", "hitlag", "shield", "fighter_kind" };

	static Dictionary<string, string> Fmt(in MtbFighterState s) => new()
	{
		["action_state"] = s.ActionState.ToString(), ["action_frame"] = Hx(s.ActionFrame), ["facing"] = Hx(s.Facing),
		["pos_x"] = Hx(s.PosX), ["pos_y"] = Hx(s.PosY), ["self_vel_x"] = Hx(s.SelfVelX), ["self_vel_y"] = Hx(s.SelfVelY),
		["kb_vel_x"] = Hx(s.KbVelX), ["kb_vel_y"] = Hx(s.KbVelY), ["ground_vel"] = Hx(s.GroundVel),
		["airborne"] = s.Airborne.ToString(), ["jumps_left"] = (s.MaxJumps - s.JumpsUsed).ToString(),
		["percent"] = Hx(s.Percent), ["hitlag"] = Hx(s.HitlagFrames), ["shield"] = Hx(s.ShieldHealth),
		["fighter_kind"] = s.FighterKind.ToString(), ["floor_line"] = s.FloorLine.ToString(), ["arena_used"] = s.ArenaUsed.ToString(),
	};

	// The verifier's out CSV keeps jumps_used/max_jumps; derive jumps_left the same way.
	static string Ref(Dictionary<string, string> r, string f) => f switch
	{
		"jumps_left" when r.ContainsKey("max_jumps") => (int.Parse(r["max_jumps"]) - int.Parse(r["jumps_used"])).ToString(),
		_ => r.TryGetValue(f, out string v) ? v : "?",
	};

	/// <summary>The floor of the test: tiles whose top edge is exactly Melee y = 0 (see ENGINE_BRIDGE.md).</summary>
	static CollisionMesh JumpFloor(bool closedBlock)
	{
		// 40 x 30 tiles in the world at (1000, 300); 24 empty rows, then the floor. The origin is the
		// corner at column 20 (x = 0 in the middle) on the floor's top edge (y = 0).
		var rows = new string[30];
		for (int j = 0; j < 30; j++)
		{
			bool floorRow = closedBlock ? j >= 24 && j <= 26 : j >= 24;
			rows[j] = !floorRow ? new string('.', 40) : closedBlock ? "." + new string('#', 38) + "." : new string('#', 40);
		}
		return TileCollision.Build(Grid(rows), 1000, 300, (1000 + 20) * 16, (300 + 24) * 16, out _);
	}

	static List<(int frame, MeleePad raw, Dictionary<string, string> pre)> Inputs(string inputsCsv)
	{
		var list = new List<(int, MeleePad, Dictionary<string, string>)>();
		foreach (var r in Csv(inputsCsv))
		{
			// The RAW pad as a GameCube pad would give it: the physical buttons of the pre-frame, sticks and
			// triggers 0 in this whole segment (segment.json max_input). EnginePad must turn it into the
			// processed pre-frame, which is checked below.
			var raw = new MeleePad { Buttons = (PadButton)uint.Parse(r["phys_buttons"], NumberStyles.HexNumber) };
			list.Add((int.Parse(r["slp_frame"]), raw, r));
		}
		return list;
	}

	/// <summary>create at the verifier's spawn, 240 idle frames, then the 181 input frames. Returns the rows (k = -1 first).</summary>
	static List<Dictionary<string, string>> Replay(EngineSession es, CollisionMesh mesh, List<(int frame, MeleePad raw, Dictionary<string, string> pre)> inputs,
		List<double> stepMs, out int padMatches, out int rcBad)
	{
		padMatches = 0; rcBad = 0;
		var rows = new List<Dictionary<string, string>>();
		float sx = BitConverter.UInt32BitsToSingle(0xC1A0765E);   // x of the .slp (VERIFY_engine_api.md 5b)
		if (!es.Spawn(mesh, sx, 20f, -1f)) { Say("  spawn failed: " + es.FailReason); return rows; }
		for (int i = 0; i < 240; i++) if (es.Step(default) != 0) rcBad++;
		rows.Add(Fmt(es.State));
		foreach (var (frame, raw, pre) in inputs)
		{
			MtbPad pad = EnginePad.FromRaw(raw);
			bool same = pad.Buttons.ToString("X8") == pre["buttons"] && Hx(pad.StickX) == pre["stick_x"] && Hx(pad.StickY) == pre["stick_y"]
				&& Hx(pad.CStickX) == pre["cstick_x"] && Hx(pad.CStickY) == pre["cstick_y"] && Hx(pad.TriggerL) == pre["trig_l"] && Hx(pad.TriggerR) == pre["trig_r"];
			if (same) padMatches++;
			if (es.Step(pad) != 0) rcBad++;
			stepMs?.Add(es.LastStepMs);
			var d = Fmt(es.State);
			d["slp_frame"] = frame.ToString();
			rows.Add(d);
		}
		return rows;
	}

	static void Compare(string id, string label, List<Dictionary<string, string>> rows, Func<int, Dictionary<string, string>> truthAt, bool withFloor)
	{
		var fields = withFloor ? Fields.Append("floor_line").ToArray() : Fields;
		var win = new (string name, int a, int b)[] { ("shorthop", 659, 744), ("fullhop", 745, 839), ("todo", 659, 839) };
		var sb = new StringBuilder();
		bool allOk = true;
		foreach (var (name, a, b) in win)
		{
			int n = 0, all = 0; var per = fields.ToDictionary(f => f, f => 0); string firstBad = null;
			foreach (var r in rows.Skip(1))
			{
				int f = int.Parse(r["slp_frame"]);
				if (f < a || f > b) continue;
				var t = truthAt(f);
				if (t == null) continue;
				n++;
				bool ok = true;
				foreach (string fld in fields)
				{
					bool e = r[fld] == Ref(t, fld);
					if (e) per[fld]++; else { ok = false; firstBad ??= $"f{f} {fld} motor {r[fld]} verdad {Ref(t, fld)}"; }
				}
				if (ok) all++;
			}
			allOk &= n == b - a + 1 && all == n;
			sb.Append($"{name} {all}/{n} (campo minimo {per.Values.Min()}/{n}){(firstBad != null ? " primer fallo " + firstBad : "")}; ");
		}
		Check(id, allOk, $"{label}: {fields.Length} campos como bits float32: {sb}");
	}

	static void TestEngine(string dll, string files, string verify, string outDir)
	{
		Say("== 4. saltos de Mario a traves del binding C# y una colision de TileCollision");
		string truthCsv = Path.Combine(verify, "slp_out", "truth_seg.csv");
		string inputsCsv = Path.Combine(verify, "slp_out", "inputs_seg.csv");
		string refCsv = Path.Combine(verify, "runs", "out_orig.csv");
		if (!File.Exists(truthCsv) || !File.Exists(inputsCsv)) { Check("E00", false, "faltan truth_seg.csv / inputs_seg.csv del verificador"); return; }
		var truth = Csv(truthCsv).ToDictionary(r => int.Parse(r["slp_frame"]));
		var refRows = File.Exists(refCsv) ? Csv(refCsv).Where(r => r["k"] != "-1").ToDictionary(r => int.Parse(r["slp_frame"])) : null;
		var inputs = Inputs(inputsCsv);

		var log = new List<string>();
		var es = new EngineSession { Log = log.Add };
		bool started = es.Start(dll, files);
		Check("E01", started, started ? $"Start: DLL {MeleeCore.LoadedPath}, layout 32/32/112 comprobado campo a campo, ABI MTB v{es.Abi.Version} magic 0x{es.Abi.Magic:X8}, limites {es.Abi.MaxVerts}/{es.Abi.MaxLines}" : "Start fallo: " + es.FailReason);
		if (!started) return;

		var results = new Dictionary<string, List<Dictionary<string, string>>>();
		var stepMs = new List<double>();
		foreach (bool closed in new[] { false, true })
		{
			string tag = closed ? "B" : "A";
			var mesh = JumpFloor(closed);
			Say($"  variante {tag}: {mesh.Summary()}");
			Say($"    lineas: {Lines(mesh)}");
			var rows = Replay(es, mesh, inputs, closed ? null : stepMs, out int padOk, out int rcBad);
			results[tag] = rows;
			File.WriteAllLines(Path.Combine(outDir, $"jumps_{tag}.csv"),
				new[] { "slp_frame," + string.Join(",", Fields) + ",floor_line,arena_used" }.Concat(rows.Skip(1).Select(r => r["slp_frame"] + "," + string.Join(",", Fields.Select(f => r[f])) + "," + r["floor_line"] + "," + r["arena_used"])));
			Check($"E1{tag}", rows.Count == 182 && rcBad == 0 && padOk == 181,
				$"variante {tag}: 240 frames en reposo + 181 de entrada, rc != 0: {rcBad}; pad de EnginePad == pre-frame procesado del .slp en {padOk}/181");
			var pre = rows[0]; var t658 = truth[658];
			var preDiff = Fields.Where(f => pre[f] != t658[f]).Select(f => $"{f} ({pre[f]} vs {t658[f]})").ToList();
			Say($"INFO | E2{tag} | estado antes de la primera entrada contra el post-frame 658: iguales {Fields.Length - preDiff.Count}/{Fields.Length}; distintos: {(preDiff.Count == 0 ? "ninguno" : string.Join("; ", preDiff))}");
			Compare($"E3{tag}", $"variante {tag} contra el .slp (truth_seg.csv)", rows, f => truth.TryGetValue(f, out var t) ? t : null, false);
			if (refRows != null)
				Compare($"E4{tag}", $"variante {tag} contra la ejecucion del verificador (runs/out_orig.csv)", rows, f => refRows.TryGetValue(f, out var t) ? t : null, !closed);
			string apexS = rows.Skip(1).Where(r => int.Parse(r["slp_frame"]) <= 744).Max(r => BitConverter.UInt32BitsToSingle(uint.Parse(r["pos_y"], NumberStyles.HexNumber))).ToString("R", CultureInfo.InvariantCulture);
			string apexF = rows.Skip(1).Where(r => int.Parse(r["slp_frame"]) >= 745).Max(r => BitConverter.UInt32BitsToSingle(uint.Parse(r["pos_y"], NumberStyles.HexNumber))).ToString("R", CultureInfo.InvariantCulture);
			Say($"INFO | E5{tag} | apices: shorthop {apexS}, fullhop {apexF}; arena tras la carga {rows.Last()["arena_used"]} B; floor_line {rows.Last()["floor_line"]}");
		}

		Say("== 5. recarga de mod simulada, arena y coste");
		// A tModLoader mod reload drops the managed side and keeps the DLL loaded and initialized.
		MeleeCore.ForgetHandleLikeAModReload();
		var es2 = new EngineSession { Log = log.Add };
		bool st2 = es2.Start(dll, files);
		var rowsR = st2 ? Replay(es2, JumpFloor(true), inputs, null, out _, out int rcR) : null;
		bool sameR = rowsR != null && rowsR.Count == results["B"].Count
			&& rowsR.Zip(results["B"]).All(p => Fields.All(f => p.First[f] == p.Second[f]) && p.First["floor_line"] == p.Second["floor_line"]);
		Check("R1", st2 && sameR, $"recarga de mod simulada (handle olvidado, DLL cargada e iniciada con luchador): Start hace reset + init y la variante B sale identica fila a fila ({rowsR?.Count ?? 0} filas)");

		// R2 (v2.7): 3000 reloads alternating two different meshes (different chains of floors and ceilings): v2 replays the
		// three mpLib tables and v2.7 the island blocks too, so the reloads spend no arena and nothing recovers.
		var meshA = JumpFloor(true);
		var meshB2 = JumpFloor(false);
		var es3 = new EngineSession { Log = log.Add };
		es3.Start(dll, files);
		es3.Spawn(meshA, 0f, 20f, 1f);
		for (int i = 0; i < 240; i++) es3.Step(default);
		long spent = 0;
		int reloads = 0;
		for (; reloads < 3000 && es3.Ready; reloads++)
		{
			MeleeCore.ReadState(out MtbFighterState b0);
			es3.ReloadCollision(reloads % 2 == 0 ? meshB2 : meshA);
			MeleeCore.ReadState(out MtbFighterState b1);
			if (reloads >= 2) spent += b1.ArenaUsed - b0.ArenaUsed;
		}
		int wait = -1;
		for (int i = 0; i < 400 && es3.Ready; i++) { es3.Step(default); if (wait < 0 && es3.State.ActionState == 14 && es3.State.Airborne == 0) wait = i; }
		Check("R2", es3.Ready && es3.ArenaRecoveries == 0 && spent == 0 && reloads == 3000 && wait >= 0,
			$"3000 recargas alternando dos mallas: arena gastada tras las 2 primeras {spent} B, recuperaciones {es3.ArenaRecoveries}, cargas {es3.CollisionLoads}; Wait en el suelo {wait} frames despues");
		es3.Shutdown();

		// R3 (v2.7): reloading the same arrays is skipped by the hash (no DLL call, nothing renumbered).
		var es4 = new EngineSession { Log = log.Add };
		es4.Start(dll, files);
		es4.Spawn(meshA, 0f, 20f, 1f);
		for (int i = 0; i < 240; i++) es4.Step(default);
		int loads4 = es4.CollisionLoads;
		for (int i = 0; i < 950 && es4.Ready; i++) es4.ReloadCollision(JumpFloor(true));
		Check("R3", es4.Ready && es4.CollisionLoads == loads4 && es4.SkippedReloads == 950 && es4.ArenaRecoveries == 0,
			$"950 recargas de la misma malla: omitidas por el hash {es4.SkippedReloads}, cargas {es4.CollisionLoads}");
		es4.Shutdown();

		// R4 (v2.7): a big window near the limits (many separate blocks -> many joints), 1000 reloads: no arena, no recovery.
		var bigRows = new string[60];
		for (int j = 0; j < 60; j++)
			bigRows[j] = j >= 56 ? new string('#', 40) : j < 38 && j % 4 == 0 ? string.Concat(Enumerable.Repeat("##..", 10)) : new string('.', 40);
		var bigMesh = TileCollision.Build(Grid(bigRows), 2000, 100, (2000 + 20) * 16, (100 + 56) * 16, out string whyBig);
		var bigMesh2 = bigMesh == null ? null : TileCollision.Build(Grid(bigRows.Select((r, j) => j == 0 ? new string('.', 40) : r).ToArray()), 2000, 100, (2000 + 20) * 16, (100 + 56) * 16, out _);
		var es5 = new EngineSession { Log = log.Add };
		es5.Start(dll, files);
		bool sp5 = bigMesh != null && es5.Spawn(bigMesh, 0f, 20f, 1f);
		for (int i = 0; i < 60 && sp5; i++) es5.Step(default);
		uint a5 = es5.State.ArenaUsed;
		int n5 = 0;
		for (; n5 < 1000 && es5.Ready && sp5; n5++) es5.ReloadCollision(n5 % 2 == 0 ? bigMesh2 : bigMesh);
		MeleeCore.ReadState(out MtbFighterState e5);
		Check("R4", sp5 && es5.Ready && es5.ArenaRecoveries == 0 && es5.HasFighter && e5.ArenaUsed - a5 < 64 * 1024,
			$"malla grande ({bigMesh?.Summary() ?? whyBig}): 1000 recargas alternando con otra; arena tras crear {a5} B, al final {e5.ArenaUsed} B (pasos incluidos); recuperaciones {es5.ArenaRecoveries}");
		es5.Shutdown();

		// R5/R6 (v2.7 attempt 2, VERIFY_collision_impl 4.1): a fighter on the ground loses its floor in a reload while another
		// fighter is on the ground too. Attempt 1 left floor.index = -1 and the push between fighters (ftcommon.c 757-777)
		// crashed in mpLineGetNext. Two Mario, then the Ice Climbers (Popo + Nana) with a Mario rival.
		foreach (var (id, ck0) in new[] { ("R5", 8), ("R6", 14) })
		{
			string[] Bridge(bool hole)
			{
				var rows = new string[30];
				for (int j = 0; j < 30; j++)
					rows[j] = j == 24 || j == 25 ? string.Concat(Enumerable.Range(0, 40).Select(i => hole && i >= 10 && i <= 19 ? '.' : '#'))
					        : j >= 28 ? new string('#', 40) : new string('.', 40);
				return rows;
			}
			var whole = TileCollision.Build(Grid(Bridge(false)), 1000, 300, (1000 + 20) * 16, (300 + 24) * 16, out _);
			var holed = TileCollision.Build(Grid(Bridge(true)), 1000, 300, (1000 + 20) * 16, (300 + 24) * 16, out _);
			var es6 = new EngineSession { Log = log.Add, CharKind = ck0 };
			es6.Start(dll, files);
			bool sp6 = es6.Spawn(whole, -16f / MeleeUnits.ToPixels * 5.5f, 1f, 1f, new RivalSpec { X = 16f / MeleeUnits.ToPixels * 8.5f, Y = 1f, Facing = -1f });
			for (int i = 0; i < 150 && sp6; i++) es6.Step(default);
			bool bothDown = es6.State.Airborne == 0 && es6.HasRival && es6.RivalState.Airborne == 0;
			bool reload = sp6 && es6.ReloadCollision(holed);
			int bad = 0, air = -1;
			for (int i = 0; i < 150 && reload && es6.Ready; i++)
			{
				if (es6.Step(default) < 0) { bad++; break; }
				if (air < 0 && es6.State.Airborne != 0) air = i;
			}
			Check(id, sp6 && bothDown && reload && bad == 0 && es6.Ready && air >= 0 && air <= 2 && es6.State.Airborne == 0 && es6.State.PosY < -10f && es6.RivalState.Airborne == 0,
				$"{(ck0 == 14 ? "Ice Climbers" : "Mario")} y un rival Mario en tierra; se rompe el suelo bajo la ranura 0: {(bad == 0 ? "sin crash" : "CRASH")} ({bad} pasos fallidos, motor {(es6.Ready ? "vivo" : "parado: " + es6.FailReason)}), en el aire desde el frame {air}, aterriza abajo en y {es6.State.PosY:R}; el rival sigue en pie");
			es6.Shutdown();
		}

		var sorted = stepMs.OrderBy(x => x).ToList();
		if (sorted.Count > 0)
			Say($"INFO | C1 | mtb_step via EngineSession ({sorted.Count} pasos de la variante A, el primero incluye el JIT del stub): media {sorted.Average() * 1000:F1} us, mediana {sorted[sorted.Count / 2] * 1000:F1} us, p99 {sorted[(int)(sorted.Count * 0.99)] * 1000:F1} us, max {sorted.Last() * 1000:F1} us; pasos tarde (> {EngineSession.StepBudgetMs} ms): {es.LateSteps}");
		foreach (string l in log) Say("  log: " + l);
	}
}
