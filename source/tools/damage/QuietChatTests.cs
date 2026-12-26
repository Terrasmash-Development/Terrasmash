// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

// g70-quiet-gameplay-chat: every Main.NewText under Common is an error or a refusal the player cannot see otherwise
// (engine give-up, a missing file, the arena cannot be built, Boss Rush stopped, a respawn the engine refused).
// KOs, respawns, aim toggles, round banners and the lab-finished line are not among them.
// Run: dotnet run --project source/tools/damage/quietchat.csproj -- <Common-dir>
// run_private.py passes that directory. "control" splices a gameplay chat line back; that run must fail. "control-debug" splices an unlabelled chat
// line into a personal debug tool and "control-debug-elsewhere" a "(debug)" line into a non-debug file; both must fail too.
internal static class Program
{
	private static int _failed;

	private static void Fail(string message)
	{
		_failed++;
		Console.WriteLine("FAIL " + message);
	}

	// Required chat call sites. The needle is a substring of the call's first code line.
	private static readonly (string File, string Needle)[] Required =
	{
		("Debug/LabScript.cs", "Main.NewText(\"Melee lab: \""),
		("DrawLayers/FighterDrawLayer.cs", "Main.NewText(\"MeleeTerraria: missing sheet \""),
		("Rendering/FighterRenderer.cs", "Main.NewText(msg, new Color(255, 190, 120))"),
		("Modes/MeleeModes.cs", "Main.NewText(msg, new Color(255, 200, 120))"),
		("Modes/MatchEnvironmentSystem.cs", "Main.NewText(\"The world is paused for a Smash match:"),
		("Terrasmash/StageSelectSystem.cs", "Main.NewText(\"The arena cannot go here:"),
		("Terrasmash/StageSelectSystem.cs", "Main.NewText(title + \" could not be built here:"),
		("Players/MeleePlayer.Selection.cs", "Terraria.Main.NewText(why, TerrarianVisit.NoticeColor)"),   // graves-1225: no fighter here (multiplayer, or no engine)
		("UI/Css/CssSystem.cs", "else Main.NewText(notice);"),   // the Terrarian's Stock could not start and the character select could not open
		("Terrasmash/AnchorFlowSystem.cs", "Main.NewText(\"The Terrasmash Main Menu cannot open now:"),
		("UI/Css/FightMusicSystem.cs", "Main.NewText(\"Fight music: \""),
		("Terrasmash/TerrasmashMatch.cs", "Main.NewText(notice, new Color(255, 120, 90))"),
		("BossRush/BossRushSystem.cs", "Main.NewText(text, new Color(255, 200, 120))"),
		("Configs/CheatSession.cs", "Main.NewText(text, new Color(255, 200, 120))"),
		// the public build's one setup error (engine DLL or converted files missing): the player cannot see it otherwise
		("Configs/FirstRunNotice.cs", "Main.NewText(sentence, new Color(255, 80, 80))"),
	};

	// The neighbouring stage-boss-warning task removes this one refusal. It is allowed while it is still here, and
	// the suite still passes after that call goes, so the two edits merge.
	private static readonly (string File, string Needle)[] Optional =
	{
		("Terrasmash/StageSelectSystem.cs", "Main.NewText(refusal,"),
	};

	// Personal debug tools. Their chat lines answer the user's own debug key press (F5 blast zones, F6 swordsman) or
	// confirm a debug-only action (the automatic map reveal), and each one says so: "(debug)" or "Debug:" in the text, or the DoneChat constant
	// whose text carries it. They are not gameplay chatter and they are not in Required: a build without the personal tools still passes. These
	// tools came into the tree with the 2026-10-22 batch merges, after the g70 allow list was written (diagnosed 2026-10-23: a stale list, not a
	// regression). An unlabelled chat call in these files is still refused, and a "(debug)" label does not excuse a call anywhere else.
	private static readonly string[] DebugFiles =
	{
		"Debug/TeaserDebug.cs",
		"Debug/MapRevealDebug.cs",
	};

	private static bool DebugLabelled(string statement)
		=> statement.Contains("(debug)") || statement.Contains("\"Debug: ") || statement.Contains("MapRevealRules.DoneChat");

	private static readonly string[] Forbidden =
	{
		"Fighter:",
		"Arena anchor placed",
		"Arena anchor removed",
		"SUDDEN DEATH!",
		"only Popo is drawn",
		"The new rules apply at the next fighter creation",
		"cpuNotice",
		"own controller",
		"KO at ",
		"Nana is KO",
		"stock(s) left",
		"Out of HP",
		"respawn platform with full HP",
		"Auto Aim Assist Mode:",
		"Melee lab script finished",
		"is down!",
		"went down",
		"is out of lives",
	};

	private static int Main(string[] args)
	{
		if (args.Length < 1 || !Directory.Exists(args[0]))
		{
			Console.WriteLine("TEST FAIL");
			return 1;
		}
		bool control = args.Length > 1 && args[1] == "control";
		// "control-debug": an unlabelled chat line in a personal debug file; "control-debug-elsewhere": a "(debug)"-labelled line outside them. Both must fail.
		bool controlDebug = args.Length > 1 && args[1] == "control-debug";
		bool controlDebugElsewhere = args.Length > 1 && args[1] == "control-debug-elsewhere";
		int debugAllowed = 0;
		string common = args[0];
		var calls = new List<Call>();
		bool quiet = false;
		foreach (string path in Directory.EnumerateFiles(common, "*.cs", SearchOption.AllDirectories))
		{
			string rel = Path.GetRelativePath(common, path).Replace('\\', '/');
			if (rel.Contains("/obj/") || rel.Contains("/bin/"))
				continue;
			string text = File.ReadAllText(path);
			if (CommentFree(text).Contains("chat: true"))
				Fail(rel + " passes chat: true");
			Require(rel, text);
			if (control && rel == "UI/CharacterSelectState.cs")
				text += "\nMain.NewText($\"Fighter: {entry.Display}{note}\", Color.LightGreen);\n";
			if (control && rel == "Modes/ModesSystem.cs")
				text += "\nMain.NewText($\"KO at {MeleeModes.Threshold}%! Back on the respawn platform at 0%.\", new Color(255, 120, 90));\n";
			if (controlDebug && rel == "Debug/TeaserDebug.cs")
				text += "\nMain.NewText(\"Blast zones toggled\", Color.White);\n";
			if (controlDebugElsewhere && rel == "Modes/ModesSystem.cs")
				text += "\nMain.NewText(\"KO count reset (debug)\", Color.White);\n";
			if (control && rel == "BossRush/BossRushSystem.cs")
				text += "\nSay(\"P9 is down! 1 life left.\");\n";
			if (rel == "BossRush/BossRushSystem.cs")
				CheckSays(text);
			if (rel == "Modes/QuietVanillaChat.cs")
				quiet = true;
			calls.AddRange(Scan(rel, text));
		}
		if (!quiet)
			Fail("missing Modes/QuietVanillaChat.cs");
		MatchAllow(calls, ref debugAllowed);
		foreach (Call call in calls)
		{
			foreach (string bad in Forbidden)
			{
				if (call.Statement.Contains(bad))
					Fail("start line still reaches the chat: " + call.File + ":" + call.Line + " contains " + bad);
			}
		}
		Console.WriteLine(_failed == 0 ? "TEST PASS " + calls.Count + " chat calls (" + debugAllowed + " from the personal debug tools)" : "TEST FAIL");
		return _failed == 0 ? 0 : 1;
	}

	private static void Require(string rel, string text)
	{
		void Need(string needle)
		{
			if (!text.Contains(needle))
				Fail(rel + " lost: " + needle);
		}
		void Ban(string needle)
		{
			if (text.Contains(needle))
				Fail(rel + " still has: " + needle);
		}
		switch (rel)
		{
			case "UI/CharacterSelectState.cs":
				Need("[select] fighter picked:");
				Need("[select] fighter picked: The Terrarian");
				Ban("Main.NewText(");
				break;
			case "UI/Css/CssSystem.cs":
				Need("HandOverNotice");
				break;
			case "UI/Results/ResultsSystem.cs":
				Need("Sudden Death:");
				Ban("Main.NewText(");
				Ban("SUDDEN DEATH!");
				break;
			case "Engine/EngineDriver.cs":
				Need("[engine] fighter created");
				Ban("Main.NewText(");
				break;
			case "Rendering/FighterRenderer.cs":
				Need("Melee fighter unavailable (");
				Ban("only Popo is drawn");
				break;
			case "Players/MeleePlayer.cs":
				Need("[ko] ");
				Ban("Main.NewText(");
				break;
			case "Combat/AutoAimSystem.cs":
				Need("[autoaim] ");
				Ban("Main.NewText(");
				break;
			case "Debug/LabScript.cs":
				Need("[lab] melee_trace.done:");
				Ban("Melee lab script finished");
				break;
			case "Modes/QuietVanillaChat.cs":
				Need("On_Main.NewText_string_byte_byte_byte");
				Need("On_ChatHelper.BroadcastChatMessage");
				Need("!mp.TerrarianSelected");
				Need("r == 225 && g == 25 && b == 25");
				Need("r == 175 && g == 75 && b == 255");
				Need("r == 175 && g == 55 && b == 255");
				Need("r == 50 && g == 255 && b == 130");
				Need("r == 255 && g == 0 && b == 0");
				Ban("Main.NewText(");
				break;
			case "Modes/MeleeModes.cs":
				Need("Percent KO is not available with this engine build: playing stamina (HP).");
				Need("Arena anchor unavailable: ");
				break;
			case "Engine/TeamMatchSetup.cs":
				Need("Team Battle is unavailable with this engine build; playing free-for-all.");
				break;
			case "Modes/ModesSystem.cs":
				Need("[modes] Arena anchor placed:");
				Need("[modes] The new rules apply at the next fighter creation");
				Need("[modes] KO at ");
				Need("[modes] Nana KO at ");
				Need("[modes] KO: out of HP (stamina).");
				Ban("Main.NewText(");
				break;
			case "BossRush/BossRushSystem.cs":
				Need("Say($\"Boss Rush: press {skipKey} to skip the current round.\", chat: false);");
				Need("Say($\"Lives back: +{_regain} (up to {_stock}).\", chat: false);");
				Need("Say(c.Text, chat: false);");
				Need("Say($\"P{LocalPort() + 1} went down to a Terraria hit! {LivesText(0)}\", chat: false);");
				Need("Say($\"P{port + 1} is down! {LivesText(slot)}, back in {RespawnDelayTicks / 60} s.\", chat: false);");
				Need("Say($\"P{port + 1} is down! {LivesText(slot)}.\", chat: false);");
				Need("Say($\"P{port + 1} is out of lives!\", chat: false);");
				Need("Say($\"P{port + 1} cannot come back: out.\");");
				Need("Say(\"This round is already ending.\");");
				Need("if (chat && !Main.dedServ && !string.IsNullOrEmpty(text))");
				break;
			case "Debug/MapRevealRules.cs":
				Need("public const string DoneChat = \"Map revealed (debug)\";");
				break;
			case "Terrasmash/TerrasmashMatch.cs":
				Need("notice.StartsWith(\"BOSS RUSH STOPPED\"");
				Need("[terrasmash] KO: back on the respawn platform with full HP");
				Ban("KO! Back on the respawn platform");
				break;
		}
	}

	// A Say( that does not pass chat: false reaches the chat, except the two failures that still should.
	private static void CheckSays(string text)
	{
		foreach (string raw in CommentFree(text).Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
		{
			string line = raw.Trim();
			if (!line.Contains("Say(") || line.StartsWith("private static void Say(", StringComparison.Ordinal))
				continue;
			if (line.Contains("chat: false"))
				continue;
			if (line.Contains("cannot come back: out.") || line.Contains("This round is already ending."))
				continue;
			Fail("Boss Rush Say reaches the chat: " + line);
		}
	}

	private static void MatchAllow(List<Call> calls, ref int debugAllowed)
	{
		var slots = new List<Slot>();
		foreach (var item in Required)
			slots.Add(new Slot(item.File, item.Needle, true));
		foreach (var item in Optional)
			slots.Add(new Slot(item.File, item.Needle, false));
		foreach (Call call in calls)
		{
			int hit = -1;
			for (int i = 0; i < slots.Count; i++)
			{
				if (slots[i].Used || call.File != slots[i].File || !call.First.Contains(slots[i].Needle))
					continue;
				hit = i;
				break;
			}
			if (hit < 0 && Array.IndexOf(DebugFiles, call.File) >= 0 && DebugLabelled(call.Statement))
				debugAllowed++;
			else if (hit < 0)
				Fail("chat call not allowed: " + call.File + ":" + call.Line + " " + call.First);
			else
				slots[hit].Used = true;
		}
		foreach (Slot slot in slots)
		{
			if (slot.Required && !slot.Used)
				Fail("missing allowed chat call: " + slot.File + " " + slot.Needle);
		}
	}

	private sealed class Slot
	{
		public readonly string File, Needle;
		public readonly bool Required;
		public bool Used;
		public Slot(string file, string needle, bool required) { File = file; Needle = needle; Required = required; }
	}

	private sealed class Call
	{
		public string File, First, Statement;
		public int Line;
	}

	private static List<Call> Scan(string file, string text)
	{
		var calls = new List<Call>();
		string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
		bool block = false;
		bool inCall = false;
		int depth = 0;
		int start = 0;
		string first = null;
		var statement = new StringBuilder();
		for (int i = 0; i < lines.Length; i++)
		{
			string code = CodeOf(lines[i], ref block);
			if (!inCall)
			{
				int at = code.IndexOf("Main.NewText(", StringComparison.Ordinal);
				if (at < 0)
					continue;
				inCall = true;
				depth = 0;
				start = i + 1;
				first = code.Trim();
				statement.Clear();
				code = code.Substring(at + "Main.NewText".Length);
			}
			statement.Append(code);
			statement.Append('\n');
			depth += ParenDelta(code);
			if (depth <= 0)
			{
				calls.Add(new Call { File = file, Line = start, First = first, Statement = statement.ToString() });
				inCall = false;
			}
		}
		if (inCall)
			Fail("unclosed Main.NewText in " + file + ":" + start);
		return calls;
	}

	private static string CommentFree(string text)
	{
		string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
		bool block = false;
		var sb = new StringBuilder();
		foreach (string line in lines)
		{
			sb.Append(CodeOf(line, ref block));
			sb.Append('\n');
		}
		return sb.ToString();
	}

	private static string CodeOf(string line, ref bool block)
	{
		var sb = new StringBuilder();
		for (int i = 0; i < line.Length; i++)
		{
			if (block)
			{
				if (i + 1 < line.Length && line[i] == '*' && line[i + 1] == '/')
				{
					block = false;
					i++;
				}
				continue;
			}
			if (i + 1 < line.Length && line[i] == '/' && line[i + 1] == '*')
			{
				block = true;
				i++;
				continue;
			}
			if (i + 1 < line.Length && line[i] == '/' && line[i + 1] == '/')
				break;
			char c = line[i];
			if (c == '"')
			{
				sb.Append(c);
				for (i++; i < line.Length; i++)
				{
					sb.Append(line[i]);
					if (line[i] == '\\' && i + 1 < line.Length)
					{
						sb.Append(line[++i]);
						continue;
					}
					if (line[i] == '"')
						break;
				}
				continue;
			}
			sb.Append(c);
		}
		return sb.ToString();
	}

	private static int ParenDelta(string code)
	{
		int depth = 0;
		for (int i = 0; i < code.Length; i++)
		{
			char c = code[i];
			if (c == '"')
			{
				for (i++; i < code.Length; i++)
				{
					if (code[i] == '\\')
					{
						i++;
						continue;
					}
					if (code[i] == '"')
						break;
				}
				continue;
			}
			if (c == '(')
				depth++;
			else if (c == ')')
				depth--;
		}
		return depth;
	}
}
