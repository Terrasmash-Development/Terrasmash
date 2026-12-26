// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text;
using MeleeTerraria.Common.Engine;

// Bug review 2026-10-22 (REVISION_OPUS_BUGS, verified by VERIFICACION_KIMI_BUGS). Suite bugfix1022-new (run_private.py).
//  Finding 3: a data folder with accents reaches melee_core.dll as an ANSI C string. NativePath.Prepare decides what the DLL gets:
//    plain ASCII as it is, else the 8.3 short name, else the ANSI bytes when every character survives the round trip, else a refusal
//    that says what to do. Every branch is driven here with fake Windows calls, then once with the real ones on a real accented folder.
// Run: dotnet run --project source/tools/damage/bugfix1022.csproj. Nothing here loads melee_core.dll nor runs the game (the real DLL is
// NonAsciiProbe.cs, job nonascii-native).
static class Bugfix1022Tests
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
	}

	const string Accented = "D:\\Users\\Jos\u00e9\\Documents\\My Games\\Terraria\\tModLoader\\Terrasmash\\files";
	const string ShortForm = "D:\\Users\\JOS~1\\DOCUME~1\\MYGAME~1\\Terraria\\TMODLO~1\\TERRAS~1\\files";

	static int Main()
	{
		Plain();
		AccentedRules();
		Refusals();
		Hostile();
		RealWindows();
		Passthrough();
		Console.WriteLine($"BUGFIX1022 TEST {checks - failed}/{checks}, failures {failed}");
		return failed == 0 ? 0 : 1;
	}

	static byte[] Z(string s) => Encoding.ASCII.GetBytes(s + "\0");

	static bool Same(byte[] a, byte[] b)
	{
		if (a == null || b == null || a.Length != b.Length)
			return false;
		for (int i = 0; i < a.Length; i++)
			if (a[i] != b[i])
				return false;
		return true;
	}

	// ---------------------------------------------------------------- an ASCII path is never touched

	static void Plain()
	{
		int calls = 0;
		NativePath.Prepared p = NativePath.Prepare("C:\\Terrasmash\\files", 1023,
			s => { calls++; return null; }, s => { calls++; return null; }, s => { calls++; return true; });
		Check(p.Via == NativePath.Via.Plain && !p.Refused, "an ASCII path goes in plain");
		Check(Same(p.Bytes, Z("C:\\Terrasmash\\files")), "plain: the bytes are the path and one NUL");
		Check(p.Text == "C:\\Terrasmash\\files" && p.Problem == null && p.Notice == null, "plain: no problem, no notice");
		Check(calls == 0, "plain: no Windows call is made for an ASCII path", calls.ToString());
		Check(NativePath.IsAscii("C:\\x") && NativePath.IsAscii("") && NativePath.IsAscii(null), "IsAscii accepts ASCII, empty and null");
		Check(!NativePath.IsAscii("Jos\u00e9") && !NativePath.IsAscii("\u0080") && NativePath.IsAscii("\u007f"), "IsAscii stops at 127");
		// the old limit, the same on both ends: a path of 1023 bytes fits, 1024 does not
		string s1023 = "C:\\" + new string('a', 1020), s1024 = s1023 + "a";
		Check(NativePath.Prepare(s1023, 1023, null, null, null).Via == NativePath.Via.Plain, "1023 bytes fit");
		NativePath.Prepared tooLong = NativePath.Prepare(s1024, 1023, null, null, null);
		Check(tooLong.Refused && tooLong.Notice != null && tooLong.Notice.Contains("too long") && tooLong.Bytes == null, "1024 bytes are refused as too long");
		Check(NativePath.Prepare("C:\\" + new string('a', 800), 800, null, null, null).Refused, "the audio limit (800) refuses a longer path");
		NativePath.Prepared audio = NativePath.Prepare("C:\\" + new string('a', 797), 800, null, null, null);
		Check(audio.Via == NativePath.Via.Plain, "the audio limit (800) takes 800 bytes");
		foreach (string empty in new[] { null, "" })
		{
			NativePath.Prepared e = NativePath.Prepare(empty, 1023);
			Check(e.Refused && e.Bytes == null && e.Problem != null, "an empty path is refused");
		}
	}

	// ---------------------------------------------------------------- the accented path, branch by branch

	static void AccentedRules()
	{
		int shorts = 0, ansis = 0;
		Func<string, bool> there = s => true;
		Func<string, string> shortOk = s => { shorts++; return ShortForm; };
		Func<string, byte[]> ansiOk = s => { ansis++; return Encoding.Latin1.GetBytes(s); };

		// 1. the short name wins, and the ANSI form is not even asked for
		NativePath.Prepared p = NativePath.Prepare(Accented, 1023, shortOk, ansiOk, there);
		Check(p.Via == NativePath.Via.ShortName && !p.Refused, "an accented path goes in as its 8.3 short name");
		Check(Same(p.Bytes, Z(ShortForm)) && p.Text == ShortForm, "short name: the DLL gets the short form, ASCII, NUL terminated");
		Check(ansis == 0 && shorts == 1, "short name: the ANSI form is not asked for", $"short {shorts}, ansi {ansis}");

		// 2. no short name (8.3 off on the volume): the ANSI form, only because it round-trips
		shorts = ansis = 0;
		p = NativePath.Prepare(Accented, 1023, s => { shorts++; return null; }, ansiOk, there);
		Check(p.Via == NativePath.Via.Ansi && !p.Refused, "no short name: the ANSI form of the path");
		Check(Same(p.Bytes, ZAnsi(Accented)) && p.Text == Accented, "ANSI: the code page bytes and one NUL");
		Check(p.Bytes != null && Array.IndexOf(p.Bytes, (byte)0xE9) >= 0 && Array.IndexOf(p.Bytes, (byte)'?') < 0, "ANSI: the accent crosses as one byte, not '?'");

		// 3. an empty answer counts as no answer
		p = NativePath.Prepare(Accented, 1023, s => "", ansiOk, there);
		Check(p.Via == NativePath.Via.Ansi, "an empty short name is no short name");

		// 4. a partly shortened path that still has a non-ASCII part is not used as it is
		p = NativePath.Prepare(Accented, 1023, s => "D:\\Users\\Jos\u00e9\\DOCUME~1", ansiOk, there);
		Check(p.Via == NativePath.Via.Ansi, "a short name that is still non-ASCII falls to the ANSI form");

		// 5. a short name that does not fit the DLL's limit is refused, not cut
		NativePath.Prepared tooLong = NativePath.Prepare(Accented, 20, shortOk, ansiOk, there);
		Check(tooLong.Refused && tooLong.Notice != null && tooLong.Notice.Contains("too long"), "a short name over the limit is refused as too long");

		// 6. the bytes are a fresh array each time (the DLL keeps no pointer, but nothing shares the buffer)
		NativePath.Prepared a = NativePath.Prepare(Accented, 1023, shortOk, ansiOk, there);
		NativePath.Prepared b = NativePath.Prepare(Accented, 1023, shortOk, ansiOk, there);
		Check(a.Bytes != null && !ReferenceEquals(a.Bytes, b.Bytes) && Same(a.Bytes, b.Bytes), "each call builds its own bytes");

		// 7. exactly one NUL, at the end, in every form
		foreach (NativePath.Prepared q in new[] { NativePath.Prepare("C:\\x", 99, null, null, null), NativePath.Prepare(Accented, 1023, shortOk, ansiOk, there),
			NativePath.Prepare(Accented, 1023, s => null, ansiOk, there) })
			Check(q.Bytes != null && q.Bytes[q.Bytes.Length - 1] == 0 && Array.IndexOf(q.Bytes, (byte)0) == q.Bytes.Length - 1, "one NUL, at the end");
	}

	static byte[] ZAnsi(string s)
	{
		byte[] raw = Encoding.Latin1.GetBytes(s);
		byte[] z = new byte[raw.Length + 1];
		Buffer.BlockCopy(raw, 0, z, 0, raw.Length);
		return z;
	}

	// ---------------------------------------------------------------- nothing works: say what to do

	static void Refusals()
	{
		int shorts = 0;
		NativePath.Prepared p = NativePath.Prepare(Accented, 1023, s => { shorts++; return null; }, s => null, s => true);
		Check(p.Refused && p.Bytes == null && p.Text == null && p.Via == NativePath.Via.Refused, "no short name and no ANSI form: refused");
		Check(p.Notice == NativePath.GiveUpReason, "the refusal's notice is the give-up sentence the chat shows");
		Check(NativePath.GiveUpReason.Contains("accents") && NativePath.GiveUpReason.Contains("C:\\Terrasmash"), "the give-up sentence names accents and a plain path to move to");
		Check(p.Problem != null && p.Problem.Contains(Accented) && p.Problem.Contains("-ChangeRoot") && p.Problem.Contains("8.3"), "the log line names the folder, the cause and Setup's -ChangeRoot");
		Check(shorts == 1, "the short name was tried before giving up");

		// a folder that is not there is reported as missing, not as an accent problem (no short name exists for a missing folder)
		int asked = 0;
		NativePath.Prepared missing = NativePath.Prepare(Accented, 1023, s => { asked++; return ShortForm; }, s => { asked++; return new byte[] { 1 }; }, s => false);
		Check(missing.Refused && missing.Notice != null && missing.Notice.Contains("does not exist") && !missing.Notice.Contains("accents"), "a missing accented folder is reported as missing");
		Check(asked == 0, "a missing folder asks nothing else", asked.ToString());
	}

	// ---------------------------------------------------------------- the Windows calls misbehave

	static void Hostile()
	{
		Func<string, byte[]> none = s => null;
		NativePath.Prepared p = NativePath.Prepare(Accented, 1023, s => throw new InvalidOperationException("boom"), none, s => true);
		Check(p.Refused && p.Notice == NativePath.GiveUpReason, "a short-name call that throws is no answer, not a crash");
		p = NativePath.Prepare(Accented, 1023, s => ShortForm, s => throw new DllNotFoundException(), s => true);
		Check(p.Via == NativePath.Via.ShortName, "an ANSI call that throws is not even reached when the short name worked");
		p = NativePath.Prepare(Accented, 1023, s => null, s => throw new InvalidOperationException("boom"), s => true);
		Check(p.Refused, "an ANSI call that throws is no answer");
		p = NativePath.Prepare(Accented, 1023, s => null, s => new byte[0], s => true);
		Check(p.Refused, "an empty ANSI answer is no answer");
		p = NativePath.Prepare(Accented, 1023, null, null, null);
		Check(p.Refused && p.Notice != null && p.Notice.Contains("does not exist"), "no Windows calls at all (a folder check that cannot be asked): refused, not a crash");
		p = NativePath.Prepare(Accented, 1023, null, null, s => throw new IOException("x"));
		Check(p.Refused, "a folder check that throws refuses");
	}

	// ---------------------------------------------------------------- the real Windows calls, on a real accented folder

	static void RealWindows()
	{
		string baseDir = Path.Combine(Path.GetTempPath(), "bugfix1022-" + Guid.NewGuid().ToString("N").Substring(0, 8));
		string accent = Path.Combine(baseDir, "Jos\u00e9", "files");
		string kana = Path.Combine(baseDir, "\u65e5\u672c\u8a9e", "files");
		try
		{
			Directory.CreateDirectory(accent);
			Directory.CreateDirectory(kana);
			File.WriteAllText(Path.Combine(accent, "LbRb.dat"), "x");
			File.WriteAllText(Path.Combine(kana, "LbRb.dat"), "x");

			NativePath.Prepared p = NativePath.Prepare(accent, 1023);
			Console.WriteLine($"note: accented folder: {p.Via}" + (p.Refused ? " (" + p.Notice + ")" : ": " + p.Text));
			Check(!p.Refused || NativePath.Win.ShortName(accent) == null, "real: an accented folder is not refused while Windows has a name for it");
			if (p.Via == NativePath.Via.ShortName)
			{
				Check(NativePath.IsAscii(p.Text) && File.Exists(Path.Combine(p.Text, "LbRb.dat")), "real: the short name is ASCII and opens the same folder");
				Check(Same(p.Bytes, Z(p.Text)), "real: the DLL gets those ASCII bytes");
			}
			else if (p.Via == NativePath.Via.Ansi)
			{
				Check(Same(p.Bytes, ZAnsiReal(accent)), "real: the ANSI bytes are the system code page ones");
			}

			// a name no code page of a Western Windows holds: the short name, or a refusal that says so; never a mangled path
			NativePath.Prepared k = NativePath.Prepare(kana, 1023);
			Console.WriteLine($"note: Japanese folder name: {k.Via}" + (k.Refused ? " (" + k.Notice + ")" : ": " + k.Text));
			if (k.Via == NativePath.Via.ShortName)
				Check(NativePath.IsAscii(k.Text) && File.Exists(Path.Combine(k.Text, "LbRb.dat")), "real: the short name of a Japanese folder is ASCII and opens it");
			else if (k.Via == NativePath.Via.Ansi)
				Check(Same(k.Bytes, ZAnsiReal(kana)), "real: a code page that holds the name gives its bytes");
			else
				Check(k.Refused && k.Notice == NativePath.GiveUpReason, "real: neither a short name nor a code page: the refusal that says what to do");

			// the ANSI branch for real, as on a volume with 8.3 names switched off (the short-name call is faked away)
			NativePath.Prepared a = NativePath.Prepare(accent, 1023, s => null, NativePath.Win.AnsiBytes, Directory.Exists);
			Console.WriteLine($"note: accented folder without 8.3: {a.Via}" + (a.Refused ? " (" + a.Notice + ")" : ""));
			Check(a.Via == NativePath.Via.Ansi ? Same(a.Bytes, ZAnsiReal(accent)) && a.Text == accent : a.Refused && a.Notice == NativePath.GiveUpReason,
				"real: without a short name the accented folder goes as its ANSI bytes, or is refused with the sentence that says what to do");
			NativePath.Prepared ka = NativePath.Prepare(kana, 1023, s => null, NativePath.Win.AnsiBytes, Directory.Exists);
			Console.WriteLine($"note: Japanese folder without 8.3: {ka.Via}" + (ka.Refused ? " (" + ka.Notice + ")" : ""));
			Check(ka.Via == NativePath.Via.Ansi ? Same(ka.Bytes, ZAnsiReal(kana)) : ka.Refused && ka.Notice == NativePath.GiveUpReason,
				"real: without a short name a Japanese folder goes as its code page bytes, or is refused (never mangled)");

			// a folder that does not exist
			NativePath.Prepared gone = NativePath.Prepare(Path.Combine(baseDir, "Jos\u00e9", "nope"), 1023);
			Check(gone.Refused && gone.Notice != null && gone.Notice.Contains("does not exist"), "real: a missing accented folder is reported as missing");

			// the two Windows calls on their own
			string sn = NativePath.Win.ShortName(accent);
			Check(sn == null || (NativePath.IsAscii(sn) && Directory.Exists(sn)), "real: ShortName answers null or an ASCII path that exists", sn);
			byte[] ab = NativePath.Win.AnsiBytes("Jos\u00e9");
			Check(ab == null || ab.Length >= 4, "real: AnsiBytes answers null or the bytes of the name");
			Check(NativePath.Win.ShortName(Path.Combine(baseDir, "does", "not", "exist")) == null, "real: no short name for a folder that is not there");
		}
		finally
		{
			try { Directory.Delete(baseDir, true); } catch (Exception) { }
		}
	}

	static byte[] ZAnsiReal(string s)
	{
		byte[] raw = NativePath.Win.AnsiBytes(s);
		if (raw == null)
			return null;
		byte[] z = new byte[raw.Length + 1];
		Buffer.BlockCopy(raw, 0, z, 0, raw.Length);
		return z;
	}

	// ---------------------------------------------------------------- MeleeCore without a DLL

	static void Passthrough()
	{
		Check(!MeleeCore.IsLoaded, "no DLL loaded in this run");
		int rc = MeleeCore.Init(Accented);
		Check(rc == MeleeCore.E_STATE && !MeleeCore.InitPath.Refused, "Init without a DLL is E_STATE and leaves no stale refusal");
	}
}
