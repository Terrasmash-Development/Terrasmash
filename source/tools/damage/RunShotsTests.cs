// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Reflection;
using MeleeTerraria.Common.BossRush;

// A Boss Rush that is lost, or left from the pause menu, takes its bosses' projectiles with it and no other (BossRushShots).
static class RunShotsTests
{
	static int _passed, _failed;

	static void Check(string what, bool ok, string detail = "")
	{
		if (ok) _passed++; else _failed++;
		Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {what}{(detail.Length > 0 ? "  [" + detail + "]" : "")}");
	}

	static int Main()
	{
		Marks();
		Wiring();
		Console.WriteLine(_failed == 0 ? $"TEST PASS: {_passed} checks" : $"TEST FAIL: {_failed} of {_passed + _failed} checks");
		return _failed == 0 ? 0 : 1;
	}

	static void Marks()
	{
		var s = new BossRushShots(8);
		s.Note(0, running: true, insideOwnedAi: false, ownedParent: true, parentShot: -1, otherOrigin: false);
		s.Note(1, running: true, insideOwnedAi: true, ownedParent: false, parentShot: -1, otherOrigin: false);
		s.Note(2, running: true, insideOwnedAi: false, ownedParent: false, parentShot: 0, otherOrigin: false);
		s.Note(3, running: true, insideOwnedAi: false, ownedParent: false, parentShot: 2, otherOrigin: false);
		s.Note(4, running: true, insideOwnedAi: false, ownedParent: false, parentShot: -1, otherOrigin: false);
		s.Note(5, running: true, insideOwnedAi: false, ownedParent: false, parentShot: 4, otherOrigin: false);
		Check("a boss's shot goes", s.Goes(0, true, false));
		Check("a shot made inside the boss's AI without a source goes", s.Goes(1, true, false));
		Check("a shot of a boss's shot goes, and its own shots", s.Goes(2, true, false) && s.Goes(3, true, false));
		Check("a trap's or another enemy's shot stays, and its own shots", !s.Goes(4, true, false) && !s.Goes(5, true, false));
		Check("a reflected (friendly) one stays the fighter's", !s.Goes(0, true, true));
		Check("an inactive one is left alone", !s.Goes(0, false, false));
		s.Note(0, true, false, false, -1, false);
		Check("a reused index does not keep the mark", !s.Goes(0, true, false));
		s.Note(2, true, false, false, 2, false);
		Check("a shot that takes its own parent's index is still the run's", s.Goes(2, true, false));
		s.Note(6, running: false, insideOwnedAi: true, ownedParent: true, parentShot: 1, otherOrigin: false);
		Check("no run: nothing is marked", !s.Goes(6, true, false));
		s.Note(-1, true, true, true, -1, false); s.Note(8, true, true, true, 99, false);
		Check("indexes out of range are ignored", !s.Goes(-1, true, false) && !s.Goes(8, true, false));
		s.Note(7, running: true, insideOwnedAi: true, ownedParent: false, parentShot: -1, otherOrigin: true);
		Check("made inside the boss's AI, but its source is another enemy or a trap: stays", !s.Goes(7, true, false));
		s.Note(7, running: true, insideOwnedAi: true, ownedParent: false, parentShot: 4, otherOrigin: true);
		Check("made inside the boss's AI out of another one's shot: stays", !s.Goes(7, true, false));
		s.Note(7, running: true, insideOwnedAi: true, ownedParent: true, parentShot: -1, otherOrigin: true);
		Check("another NPC of the run is the source: goes", s.Goes(7, true, false));
		s.Note(7, running: true, insideOwnedAi: true, ownedParent: false, parentShot: 1, otherOrigin: true);
		Check("a shot of the run is the source: goes", s.Goes(7, true, false));
		s.Clear();
		Check("cleared", !s.Goes(1, true, false) && !s.Goes(3, true, false));
	}

	static void Wiring()
	{
		using Stream st = Assembly.GetExecutingAssembly().GetManifestResourceStream("BossRushSystem.cs");
		string src = new StreamReader(st).ReadToEnd().Replace("\r\n", "\n");
		int a = src.IndexOf("private static void RunEnded(string why)", StringComparison.Ordinal);
		int clear = src.IndexOf("ClearRunShots();", Math.Max(0, a), StringComparison.Ordinal), left = src.IndexOf("if (outcome == RunOutcome.Cancelled)", Math.Max(0, a), StringComparison.Ordinal);
		Check("the end of the run removes them, a run left from the pause menu included", a > 0 && clear > a && clear < left);
		int skip = src.IndexOf("private static void StageLeftWithoutWin(string how)", StringComparison.Ordinal);
		Check("the last round skipped takes only the run's; every hostile one goes when another round follows",
			skip > 0 && src.IndexOf("Director.NewRoundComing ? ClearHostileProjectiles() : ClearRunShots();", skip, StringComparison.Ordinal) is int c && c > skip && c < a);
		Check("every spawn is noted", src.Contains("override void OnSpawn(Projectile projectile, IEntitySource source) => BossRushSystem.NoteProjectile(projectile, source);"));
	}
}
