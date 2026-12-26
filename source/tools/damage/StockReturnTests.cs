// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using MeleeTerraria.Common.BossRush;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Modes;

// Boss Rush, Stamina rules: a blast-zone KO takes the engine's one stock and mtb_respawn_percent then refuses the slot, so the
// player lost every life at once (BossRushComeback); and a partner with no life left, who is not created again, never regained
// lives after a skipped round (CpuDummyRules.HumanInRun).
//   (no args)                      synthetic: the two rules and BossRushSystem's wiring
//   engine <dll> <files> [before]  the real engine, headless. "before" comes back the old way (mtb_respawn_percent only): it must fail
static class StockReturnTests
{
	static int _passed, _failed;

	static void Check(string what, bool ok, string detail = "")
	{
		if (ok) _passed++; else _failed++;
		Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {what}{(detail.Length > 0 ? "  [" + detail + "]" : "")}");
	}

	static int Main(string[] args)
	{
		if (args.Length >= 3 && args[0] == "engine")
		{
			if (!Engine.Run(args[1], args[2], args.Length > 3 && args[3] == "before"))
				return 2;
		}
		else
		{
			Comeback();
			InRun();
			Wiring();
		}
		Console.WriteLine(_failed == 0 ? $"TEST PASS: {_passed} checks" : $"TEST FAIL: {_failed} of {_passed + _failed} checks");
		return _failed == 0 ? 0 : 1;
	}

	// ---------------------------------------------------------------- the comeback

	/// <summary>The engine's two rules that matter: a respawn needs a stock, a replaced slot gets the creation's stock.</summary>
	sealed class Fake : BossRushComeback.IEngine
	{
		public bool Readable = true, Stamina;
		public int Stocks, Kind = 14, ReplaceRc;
		public string Calls = "";

		public bool TryRead(int slot, out bool stamina, out int stocks, out int charKind)
		{
			stamina = Stamina; stocks = Stocks; charKind = Kind;
			return Readable;
		}

		public int Replace(int slot, int charKind, float x, float y, float facing)
		{
			Calls += $"replace({slot},{charKind},{x},{y},{facing});";
			if (ReplaceRc >= 0) Stocks = 1;
			return ReplaceRc;
		}

		public int Respawn(int slot, float x, float y, float facing)
		{
			Calls += $"respawn({slot},{x},{y},{facing});";
			return Stocks > 0 ? 0 : MeleeCore.E_STATE;
		}
	}

	static void Comeback()
	{
		var e = new Fake { Stamina = true, Stocks = 0 };
		for (int cycle = 1; cycle <= 2; cycle++)
		{
			e.Calls = "";
			int rc = BossRushComeback.Respawn(e, 2, 3f, 45f, -1f);
			Check($"stamina, blast-zone KO, cycle {cycle}: a new fighter of the same kind, then the respawn at the same place",
				rc == 0 && e.Calls == "replace(2,14,3,45,-1);respawn(2,3,45,-1);", $"{rc} {e.Calls}");
			e.Stocks = 0;
		}
		e = new Fake { Stamina = true, Stocks = 1 };
		Check("stamina, KO at 0 HP (the stock is still there): the respawn alone",
			BossRushComeback.Respawn(e, 0, 0f, 45f, 1f) == 0 && e.Calls == "respawn(0,0,45,1);", e.Calls);
		e = new Fake { Stamina = false, Stocks = 0 };
		Check("stock rules, no stock left: never replaced, the engine's refusal comes back",
			BossRushComeback.Respawn(e, 1, 0f, 45f, 1f) == MeleeCore.E_STATE && e.Calls == "respawn(1,0,45,1);", e.Calls);
		e = new Fake { Stamina = false, Stocks = 3 };
		Check("stock rules with stocks: the respawn alone",
			BossRushComeback.Respawn(e, 1, 0f, 45f, 1f) == 0 && e.Calls == "respawn(1,0,45,1);", e.Calls);
		e = new Fake { Stamina = true, Stocks = 0, ReplaceRc = MeleeCore.E_STATE };
		Check("a DLL without mtb_replace_slot (or a refusal): the code comes back and nothing else is called",
			BossRushComeback.Respawn(e, 0, 0f, 45f, 1f) == MeleeCore.E_STATE && !e.Calls.Contains("respawn"), e.Calls);
		e = new Fake { Readable = false, Stamina = true, Stocks = 0 };
		BossRushComeback.Respawn(e, 0, 0f, 45f, 1f);
		Check("an unreadable slot: the engine's respawn answers", e.Calls == "respawn(0,0,45,1);", e.Calls);
	}

	// ---------------------------------------------------------------- who regains lives

	static void InRun()
	{
		var cpu = new[] { false, false, true, false };
		var kinds = new[] { 8, 2, 20, -1 };   // P1, P2, a CPU on port 3, port 4 closed
		bool In(int slot, bool live = false) => CpuDummyRules.HumanInRun(slot, live, cpu, kinds, false);
		Check("P2 of the plan with no fighter (no life left, round skipped) is still in the run", In(1));
		int lives = In(1) ? BossRushLives.AfterBossDefeated(0, 3, -1) : 0;
		Check("Regain All gives that P2 the stock back and it revives", lives == 3 && BossRushLives.RegainRevives(0, lives), $"{lives} lives");
		lives = In(1) ? BossRushLives.AfterBossDefeated(0, 3, 1) : 0;
		Check("Regain 1 gives that P2 one life", lives == 1, $"{lives} lives");
		Check("P1 is in the run", In(0));
		Check("a CPU port is not", !In(2));
		Check("a closed port is not", !In(3));
		Check("a human the session holds is, whatever the plan says", In(3, live: true));
		Check("out of range is not", !In(-1) && !In(4, live: true));
		Check("no plan: P1 and the live humans only",
			CpuDummyRules.HumanInRun(0, false, null, null, false) && !CpuDummyRules.HumanInRun(1, false, null, null, false)
			&& CpuDummyRules.HumanInRun(1, true, null, null, false));
		Check("a Terrarian P1 (no fighter kind): P2 keeps its slot",
			CpuDummyRules.HumanInRun(1, false, new bool[4], new[] { -1, 2, -1, -1 }, true));
		Check("the local player on port 2 takes slot 0: slot 1 is nobody",
			!CpuDummyRules.HumanInRun(1, false, new bool[4], new[] { -1, 2, -1, -1 }, false));
	}

	// ---------------------------------------------------------------- the wiring

	static void Wiring()
	{
		using Stream st = Assembly.GetExecutingAssembly().GetManifestResourceStream("BossRushSystem.cs");
		string src = new StreamReader(st).ReadToEnd();
		Check("BossRushSystem brings a fighter back through BossRushComeback", src.Contains("BossRushComeback.Respawn(slot, ux, uy, facing)")
			&& !src.Contains("MeleeModesNative.RespawnPercent("));
		Check("BossRushSystem asks CpuDummyRules who is in the run", src.Contains("CpuDummyRules.HumanInRun(slot, s != null && s.IsHuman(slot),"));
		Check("RegainLives and the new round use that rule", Regex.Matches(src, @"HumanInRun\(s, slot\)").Count >= 3);
	}

	// ---------------------------------------------------------------- the real engine

	static class Engine
	{
		static MeleeModesNative.MtbStagePoint[] _points;
		static string _files;
		static bool _before;
		static int _n, _kind;
		static readonly MtbPad[] Pads = new MtbPad[MeleeCore.MaxSlots];

		static int Comeback(int slot, float x, float y) => _before
			? MeleeModesNative.RespawnPercent(slot, x, y, 1f)
			: BossRushComeback.Respawn(slot, x, y, 1f);

		static bool Create(int n, int kind, MeleeModesNative.MtbMatch m, MeleeModesNative.MtbSlotCarry? carry0 = null)
		{
			_n = n;
			_kind = kind;
			MeleeCore.OpenCalls();
			int rc = MeleeCore.Reset();
			rc = rc < 0 ? rc : MeleeCore.Handshake(MeleeCore.Version);
			rc = rc < 0 ? rc : MeleeCore.Init(_files);
			rc = rc < 0 ? rc : MeleeCore.LoadCollision(new[] { -85f, 0f, 85f, 0f }, 2, new[] { 0, 1, -1, -1, -1, -1, 1, 0 }, 1);
			for (int i = 0; i < n; i++)
				rc = rc < 0 ? rc : MeleeCore.SetSlot(i, kind, i == 0 ? -60f : 40f, 5f, i == 0 ? 1f : -1f);
			rc = rc < 0 ? rc : MeleeModesNative.SetStagePoints(_points, _points.Length);
			rc = rc < 0 ? rc : MeleeModesNative.SetMatch(ref m);
			if (carry0 is MeleeModesNative.MtbSlotCarry c)
				rc = rc < 0 ? rc : MeleeModesNative.SetSlotCarry(0, ref c);
			rc = rc < 0 ? rc : MeleeCore.CreateFighters();
			if (rc < 0)
			{
				Console.WriteLine($"create: {MeleeCore.Describe(rc)} {MeleeCore.LastError()}");
				return false;
			}
			Array.Clear(Pads);
			Step(200);
			return true;
		}

		static void Step(int frames, float stickX = 0f, float stickY = 0f)
		{
			for (int f = 0; f < frames; f++)
			{
				Pads[0] = new MtbPad { StickX = stickX, StickY = stickY };
				int rc = MeleeCore.StepPads(Pads, _n);
				if (rc < 0)
					throw new InvalidOperationException($"step: {MeleeCore.Describe(rc)} {MeleeCore.LastError()}");
			}
		}

		static MeleeModesNative.MtbSlotMatch Match(int slot)
		{
			MeleeModesNative.ReadSlotMatch(slot, out var m);
			return m;
		}

		static MtbFighterState State(int slot)
		{
			MeleeCore.ReadStateSlot(slot, out var s);
			return s;
		}

		static string Show(int slot)
		{
			var m = Match(slot);
			var s = State(slot);
			return $"slot {slot} stocks {m.StocksLeft} {MeleeModesNative.DescribeState(m.PlayerState)} hp {m.HpLeft}/{m.HpMax} {s.Percent:0.#}% at ({s.PosX:0.#},{s.PosY:0.#})";
		}

		/// <summary>Walks slot 0 off the left edge until the blast zone takes it, then the host's 3 s.</summary>
		static bool Fall()
		{
			for (int f = 0; f < 1500; f++)
			{
				Step(1, -1f);
				if (Match(0).PlayerState != MeleeModesNative.StateAlive)
				{
					Step(180);
					return true;
				}
			}
			return false;
		}

		/// <summary>Off the respawn platform, on the ground: walks and jumps.</summary>
		static void Playable(string tag)
		{
			Step(60);
			Step(10, 0f, -1f);
			Step(120);
			float x0 = State(0).PosX, y0 = State(0).PosY;
			Step(30, 1f);
			float x1 = State(0).PosX;
			Step(30);
			float ground = State(0).PosY;
			Step(12, 0f, 1f);
			float y1 = State(0).PosY;
			Step(120);
			var m = Match(0);
			Check($"{tag}: alive, one stock, full HP, walks and jumps",
				m.PlayerState == MeleeModesNative.StateAlive && m.StocksLeft == 1 && m.FlagsB2 == 1 && m.HpLeft == m.HpMax && m.HpMax == 150
				&& x1 > x0 + 3f && y1 > ground + 3f,
				$"{Show(0)}; walk {x0:0.#}->{x1:0.#}, jump {ground:0.#}->{y1:0.#}, y {y0:0.#}");
		}

		static void Hit(int slot, float damage)
		{
			var v = State(slot);
			var h = new MtbIncomingHit
			{
				VictimSlot = slot, Damage = damage, KbAngle = 80, KbGrowth = 0, BaseKb = 20, HurtHeight = 1,
				SrcX = v.PosX + 10f * v.Facing, SrcY = v.PosY + 5f, ApplyFrame = v.Frame,
			};
			int rc = HitBridgeNative.ApplyHit(ref h);
			if (rc < 0)
				throw new InvalidOperationException("hit: " + MeleeCore.Describe(rc));
		}

		static void Stamina(int players, int kind)
		{
			string who = $"stamina, {players} player(s), fighter {kind}";
			if (!Create(players, kind, MeleeModesNative.Stamina(0, MeleeModesNative.EndHold)))
			{
				Check(who + ": created", false);
				return;
			}
			if (players > 1)
			{
				Hit(1, 30f);
				Step(240);
			}
			for (int cycle = 1; cycle <= 3; cycle++)
			{
				string tag = $"{who}, fall {cycle}";
				if (!Fall())
				{
					Check(tag + ": leaves by the blast zone", false, Show(0));
					return;
				}
				var down = Match(0);
				Check(tag + ": the blast zone took the stock", down.StocksLeft == 0, Show(0));
				var other = players > 1 ? Match(1) : default;
				var at = players > 1 ? State(1) : default;
				int rc = Comeback(0, 0f, 40f);
				Check(tag + ": comes back", rc >= 0, MeleeCore.Describe(rc));
				if (players > 1)
				{
					var now = Match(1);
					var pos = State(1);
					Check(tag + ": the other player is not touched", now.HpLeft == other.HpLeft && now.HpLeft < 150 && pos.PosX == at.PosX && pos.PosY == at.PosY,
						$"hp {other.HpLeft}->{now.HpLeft}, x {at.PosX:0.#}->{pos.PosX:0.#}");
				}
				Playable(tag);
			}
			// a KO at 0 HP after a comeback: the stock stays, the old respawn path
			Hit(0, 500f);
			Step(240);
			var ko = Match(0);
			Check(who + ": a later KO at 0 HP still ends the life and keeps the stock", ko.StaminaDead == 1 && ko.StocksLeft == 1, Show(0));
			Check(who + ": and comes back", Comeback(0, 0f, 40f) >= 0);
			Playable(who + ", after the 0 HP KO");
		}

		/// <summary>A creation that kept a life (a new round, a resync): the comeback must not bring back its damage.</summary>
		static void Carried()
		{
			var hurt = new MeleeModesNative.MtbSlotCarry
			{
				Size = MeleeModesNative.SlotCarrySize, Stocks = 1, State = MeleeModesNative.StateAlive, Percent = 100f, SubPercent = -1f, SubState = -1,
			};
			if (!Create(1, 8, MeleeModesNative.Stamina(0, MeleeModesNative.EndHold), hurt))
			{
				Check("carried life: created", false);
				return;
			}
			Check("carried life: 50 HP left at the start", Match(0).HpLeft == 50, Show(0));
			Check("carried life: falls and comes back", Fall() && Comeback(0, 0f, 40f) >= 0, Show(0));
			Playable("carried life, after the comeback");
			// a re-creation between the blast zone and the respawn: the slot is down with a stock again
			var down = new MeleeModesNative.MtbSlotCarry
			{
				Size = MeleeModesNative.SlotCarrySize, Stocks = 0, State = MeleeModesNative.StateEliminated, SubPercent = -1f, SubState = -1,
			};
			if (!Create(1, 8, MeleeModesNative.Stamina(0, MeleeModesNative.EndHold), down))
			{
				Check("re-created while down: created", false);
				return;
			}
			Check("re-created while down: not alive until the host's respawn", Match(0).PlayerState != MeleeModesNative.StateAlive, Show(0));
			Check("re-created while down: comes back", Comeback(0, 0f, 40f) >= 0, Show(0));
			Playable("re-created while down");
		}

		static void Stocks()
		{
			if (!Create(1, 8, MeleeModesNative.Smash(2, 0)))
			{
				Check("stock rules: created", false);
				return;
			}
			Check("stock rules: the slot does not read as stamina", Match(0).FlagsB2 == 0, Show(0));
			Check("stock rules: first fall", Fall(), Show(0));
			Step(240);
			Check("stock rules: Melee's own platform brings the fighter back with one stock less", Match(0).StocksLeft == 1 && Match(0).PlayerState != MeleeModesNative.StateEliminated, Show(0));
			Step(10, 0f, -1f);
			Step(120);
			Check("stock rules: second fall", Fall(), Show(0));
			int rc = Comeback(0, 0f, 40f);
			Step(60);
			Check("stock rules: out of stocks stays out (no new fighter, no new stock)",
				rc < 0 && Match(0).StocksLeft == 0 && Match(0).PlayerState == MeleeModesNative.StateEliminated, $"{MeleeCore.Describe(rc)} {Show(0)}");
		}

		public static bool Run(string dll, string files, bool before)
		{
			_files = files;
			_before = before;
			if (!MeleeCore.TryLoad(dll, out string why) || MeleeCore.Handshake(MeleeCore.Version) < 0 || MeleeCore.Init(files) < 0
				|| !MeleeModesNative.TryBind() || !HitBridgeNative.TryBind())
			{
				Console.WriteLine("TEST FAIL: engine not ready: " + (why ?? MeleeModesNative.Why ?? HitBridgeNative.Why));
				return false;
			}
			_points = StageFile.ReadPoints(Path.Combine(files, StageFile.FinalDestinationFile), out why);
			if (_points == null)
			{
				Console.WriteLine("TEST FAIL: points: " + why);
				return false;
			}
			Stamina(1, 8);
			Stamina(2, 8);
			Stamina(1, 14);   // Ice Climbers: the second fighter goes and comes with the slot
			Stamina(2, 19);   // Sheik: a slot with a transformation
			Carried();
			Stocks();
			return true;
		}
	}
}

namespace MeleeTerraria.Common.UI.Css
{
	// FightMusic.cs reads this constant and this suite does not compile CssMenu.cs (as in CpuAiTests).
	public sealed class ModeMenuSession
	{
		public const int MaxVisibleRows = 4;
	}
}
