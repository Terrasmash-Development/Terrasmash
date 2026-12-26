// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.Reflection;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Physics;

// Bug review 2026-10-22, finding 3, against the REAL melee_core.dll: the files folder reaches the DLL as an ANSI string, so an accented folder
// goes in as its 8.3 short name, or as ANSI bytes when the volume has no short names. The folders are junctions (made here, in the temp
// folder) to the user's extracted files, so nothing is copied and nothing outside the temp folder is written.
// Run: dotnet run --project source/tools/damage/nonascii.csproj -- <melee_core.dll> <extracted files folder>
// Loads the headless DLL only; it does not launch Terraria, tModLoader or Dolphin.
static class NonAsciiProbe
{
	static int checks, failed;

	static void Check(bool ok, string name, string detail = null)
	{
		checks++;
		if (!ok)
		{
			failed++;
			Console.WriteLine("FAIL " + name + (detail == null ? "" : " (" + detail + ")"));
		}
		else
			Console.WriteLine("ok   " + name + (detail == null ? "" : " (" + detail + ")"));
	}

	static int Main(string[] a)
	{
		if (!MeleeCore.TryLoad(a[0], out string why))
			throw new Exception(why);
		MeleeCore.SetVerbose(0);
		string files = a[1];
		string tmp = Path.Combine(Path.GetTempPath(), "nonascii-" + Guid.NewGuid().ToString("N").Substring(0, 8));
		try
		{
			// the baseline: the plain folder
			Check(Fighter(files, "plain", out string how), "plain ASCII folder starts the engine and creates a fighter", how);

			// an accented folder: Init decides (here: the short name; on a volume without them, the ANSI bytes)
			string accent = Junction(tmp, "Jos\u00e9", files);
			Check(Fighter(accent, "accented", out how), "accented folder starts the engine and creates a fighter", how);

			// the ANSI branch for real, as if the volume had no 8.3 names: the code page bytes go to mtb_init
			NativePath.Prepared ansi = NativePath.Prepare(accent, MeleeCore.MaxPathBytes, s => null, NativePath.Win.AnsiBytes, Directory.Exists);
			Check(ansi.Via == NativePath.Via.Ansi, "the ANSI form exists for an accented folder", ansi.Via.ToString());
			if (ansi.Via == NativePath.Via.Ansi)
				Check(FighterBytes(ansi.Bytes, "ansi", out how), "accented folder as ANSI bytes starts the engine and creates a fighter", how);

			// a name no Western code page holds: the short name, or a refusal that tells the player what to do
			string kana = Junction(tmp, "\u65e5\u672c\u8a9e", files);
			MeleeCore.Reset();
			MeleeCore.Handshake(2);
			int rc = MeleeCore.Init(kana);
			if (rc >= 0)
				Check(MeleeCore.InitPath.Via == NativePath.Via.ShortName, "Japanese folder name: started through its short name", MeleeCore.InitPath.Text);
			else
				Check(MeleeCore.InitPath.Refused && MeleeCore.InitPath.Notice == NativePath.GiveUpReason, "Japanese folder name: refused with the sentence that says what to do", MeleeCore.InitPath.Notice);

			// nothing there: not an accent problem
			MeleeCore.Reset();
			MeleeCore.Handshake(2);
			rc = MeleeCore.Init(Path.Combine(tmp, "Jos\u00e9", "nowhere"));
			Check(rc == MeleeCore.E_ARG && MeleeCore.InitPath.Refused && MeleeCore.InitPath.Notice.Contains("does not exist"), "a missing accented folder is reported as missing", rc.ToString());
		}
		finally
		{
			Cleanup(tmp);
		}
		Console.WriteLine($"NONASCII TEST {checks - failed}/{checks}, failures {failed}");
		return failed == 0 ? 0 : 1;
	}

	/// <summary>Removes the junctions first (a junction is removed itself, never the folder it points to: the user's files stay), then the folders.</summary>
	static void Cleanup(string tmp)
	{
		if (!Directory.Exists(tmp))
			return;
		foreach (string parent in Directory.GetDirectories(tmp))
		{
			foreach (string link in Directory.GetDirectories(parent))
			{
				try { Directory.Delete(link, false); }   // non-recursive: on a junction this only removes the junction
				catch (Exception e) { Console.WriteLine("note: could not remove " + link + ": " + e.Message); }
			}
			try { Directory.Delete(parent, false); }
			catch (Exception e) { Console.WriteLine("note: could not remove " + parent + ": " + e.Message); }
		}
		try { Directory.Delete(tmp, false); }
		catch (Exception e) { Console.WriteLine("note: could not remove " + tmp + ": " + e.Message); }
	}

	/// <summary>A junction <c>tmp\name\files</c> to the real files folder (a junction needs no elevation).</summary>
	static string Junction(string tmp, string name, string target)
	{
		string parent = Path.Combine(tmp, name);
		Directory.CreateDirectory(parent);
		string link = Path.Combine(parent, "files");
		var psi = new ProcessStartInfo("cmd.exe", "/c mklink /J \"" + link + "\" \"" + target + "\"") { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
		using (Process p = Process.Start(psi))
		{
			p.StandardOutput.ReadToEnd();
			p.WaitForExit();
		}
		if (!Directory.Exists(link))
			throw new Exception("could not make the junction " + link);
		return link;
	}

	static bool Fighter(string folder, string label, out string how)
	{
		MeleeCore.Reset();
		if (MeleeCore.Handshake(2) < 0) { how = "handshake"; return false; }
		int rc = MeleeCore.Init(folder);
		how = $"{label}: Init rc {rc}, via {MeleeCore.InitPath.Via}" + (MeleeCore.InitPath.Via == NativePath.Via.Plain ? "" : " " + MeleeCore.InitPath.Text);
		return rc >= 0 && Create(ref how);
	}

	/// <summary>Hands the DLL the exact bytes (mtb_init's delegate), the way MeleeCore.Init would for the ANSI form.</summary>
	static bool FighterBytes(byte[] bytes, string label, out string how)
	{
		MeleeCore.Reset();
		if (MeleeCore.Handshake(2) < 0) { how = "handshake"; return false; }
		Delegate init = (Delegate)typeof(MeleeCore).GetField("_init", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
		int rc = (int)init.DynamicInvoke((object)bytes);
		how = $"{label}: mtb_init rc {rc}, {bytes.Length - 1} bytes";
		return rc >= 0 && Create(ref how);
	}

	/// <summary>The fighter's files (PlCo, PlMr, ...) are read through the folder mtb_init was given: create one and step 30 frames.</summary>
	static bool Create(ref string how)
	{
		var cells = new TileCell[100, 30];
		for (int x = 0; x < 100; x++)
			for (int y = 24; y < 30; y++)
				cells[x, y] = TileCell.Solid;
		var mesh = TileCollision.Build(cells, 1000, 300, (1000 + 50) * 16, (300 + 24) * 16, out _);
		if (MeleeCore.LoadCollision(mesh) < 0 || MeleeCore.SetSlot(0, 6, 0, 20, 1) < 0 || MeleeCore.CreateFighters() < 0)
		{
			how += "; creation failed: " + MeleeCore.LastError();
			return false;
		}
		var pads = new MtbPad[1];
		for (int f = 0; f < 30; f++)
			MeleeCore.StepPads(pads, 1);
		bool exists = MeleeCore.ReadState(out MtbFighterState state) >= 0 && state.Exists != 0;
		how += exists ? "; fighter exists after 30 steps" : "; no fighter";
		return exists;
	}
}
