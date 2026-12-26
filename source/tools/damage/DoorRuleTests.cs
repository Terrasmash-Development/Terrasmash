// SPDX-License-Identifier: GPL-3.0-or-later
// doorrule: the fighter's ordinary door (WorldInteractSystem.TryOpenDoor). The real rule (Common/Combat/DoorOpenRule.cs) over a door that
// accepts only one swing, only the other, both or none; and the host's text: it opens through the rule.
using System;
using System.Collections.Generic;
using System.IO;
using MeleeTerraria.Common.Combat;

static class Program
{
	static int total, failed;
	static void Check(bool ok, string name) { total++; if (!ok) { failed++; Console.WriteLine("FAIL " + name); } }

	static int Main(string[] args)
	{
		foreach (int walk in new[] { 1, -1 })
		{
			foreach ((bool ahead, bool back) in new[] { (true, false), (false, true), (true, true), (false, false) })
			{
				var tried = new List<int>();
				bool opened = DoorOpenRule.Open(walk, swing => { tried.Add(swing); return swing == walk ? ahead : swing == -walk && back; });
				string door = $"walking {(walk > 0 ? "right" : "left")}, swing ahead {(ahead ? "free" : "blocked")}, back {(back ? "free" : "blocked")}";
				Check(opened == (ahead || back), door + ": opens whenever one side is free");
				Check(tried.Count > 0 && tried[0] == walk, door + ": away from the walker first");
				Check(string.Join(",", tried) == (ahead ? $"{walk}" : $"{walk},{-walk}"), door + ": the other way only when the first one is refused: " + string.Join(",", tried));
			}
		}
		// the job passes Common; a mutant job runs the rule alone (run_private.py gives controls no parameters)
		if (args.Length > 0)
			Check(File.ReadAllText(Path.Combine(args[0], "Combat", "WorldInteractSystem.cs"))
					.Contains("opened = DoorOpenRule.Open(direction, swing => WorldGen.OpenDoor(x, y, swing));"),
				"WorldInteractSystem: an ordinary door opens through the rule, the swing it asks for passed on to OpenDoor");
		Console.WriteLine($"DOORRULE TESTS {total - failed}/{total}, failures {failed}");
		return failed == 0 ? 0 : 1;
	}
}
