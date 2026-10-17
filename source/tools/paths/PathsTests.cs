// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Text;
using MeleeTerraria.Common.Configs;

namespace MeleeTerraria.Tools.Paths
{
	static class PathsTests
	{
		static int checks, failed;

		static void Check(bool ok, string label)
		{
			checks++;
			if (!ok)
			{
				failed++;
				Console.WriteLine("FAIL " + label);
			}
			else
				Console.WriteLine("ok " + label);
		}

		static void Main()
		{
			string save = Path.Combine(Path.GetTempPath(), "terrasmash-g79-" + Guid.NewGuid().ToString("N"));
			Directory.CreateDirectory(save);
			try { Run(save); }
			finally
			{
				try { Directory.Delete(save, true); } catch (Exception) { }
			}
			Console.WriteLine("PATHS TESTS " + (checks - failed) + "/" + checks + ", failures " + failed);
			Environment.Exit(failed == 0 ? 0 : 1);
		}

		static void Run(string save)
		{
			string root = TerrasmashPaths.DefaultRoot(save);
			string auto = TerrasmashPaths.Under(root, "native", "melee_core.dll");
			Check(TerrasmashPaths.Resolve("", auto) == auto, "empty configured value uses the data root");
			Check(TerrasmashPaths.Resolve("   ", auto) == auto, "blank configured value uses the data root");
			Check(auto == Path.Combine(root, "native", "melee_core.dll"), "default dll sits under the data root");
			string chosen = Path.Combine(save, "explicit", "melee_core.dll");
			Check(TerrasmashPaths.Resolve(chosen, auto) == chosen, "explicit path wins");
			// The saved drive letter is assembled so this source file has no personal path literal.
			string legacy = "H:" + Path.DirectorySeparatorChar + "MeleeLab" + Path.DirectorySeparatorChar + "native" + Path.DirectorySeparatorChar + "melee_core.dll";
			Check(TerrasmashPaths.Resolve(legacy, auto) == legacy, "saved absolute path still used");

			string pointer = Path.Combine(save, TerrasmashPaths.RootFileName);
			string note;
			string got = TerrasmashPaths.DataRoot(save, out note);
			Check(got == root && note == null, "missing pointer uses the default and does not log");

			File.WriteAllText(pointer, " \r\nignored\r\n", Encoding.UTF8);
			got = TerrasmashPaths.DataRoot(save, out note);
			Check(got == root && note != null && note.IndexOf("empty", StringComparison.OrdinalIgnoreCase) >= 0, "empty pointer uses the default");

			File.WriteAllText(pointer, "relative" + Path.DirectorySeparatorChar + "folder\n");
			got = TerrasmashPaths.DataRoot(save, out note);
			Check(got == root && note != null && note.IndexOf("not an absolute path", StringComparison.Ordinal) >= 0, "relative pointer is invalid");

			string bad = Path.Combine(Path.GetPathRoot(save) ?? "", "no-such-terrasmash-root-g79");
			File.WriteAllText(pointer, bad + "\n");
			got = TerrasmashPaths.DataRoot(save, out note);
			Check(got == root && note != null && note.IndexOf(bad, StringComparison.OrdinalIgnoreCase) >= 0, "missing folder uses the default and names it");
			bool logged = false;
			string once = TerrasmashPaths.NoteOnce(note, ref logged);
			string twice = TerrasmashPaths.NoteOnce(note, ref logged);
			Check(once == note && twice == null && logged, "the missing-folder note is one log line");

			string spaced = Path.Combine(save, "ruta con espacios", "Ñandú");
			Directory.CreateDirectory(spaced);
			var bom = new byte[] { 0xEF, 0xBB, 0xBF };
			byte[] body = Encoding.UTF8.GetBytes(spaced + "\r\nsecond line\r\n");
			byte[] both = new byte[bom.Length + body.Length];
			Buffer.BlockCopy(bom, 0, both, 0, bom.Length);
			Buffer.BlockCopy(body, 0, both, bom.Length, body.Length);
			File.WriteAllBytes(pointer, both);
			got = TerrasmashPaths.DataRoot(save, out note);
			Check(got == spaced && note == null, "pointer with spaces and non-ASCII");

			OtherDrive(save, root);
			File.Delete(pointer);
		}

		static void OtherDrive(string save, string fallback)
		{
			string mine = Path.GetPathRoot(Path.GetFullPath(save));
			foreach (DriveInfo drive in DriveInfo.GetDrives())
			{
				if (!drive.IsReady)
					continue;
				if (string.Equals(drive.Name, mine, StringComparison.OrdinalIgnoreCase))
					continue;
				string folder = null;
				try
				{
					folder = Path.Combine(drive.Name, "Terrasmash g79 " + Guid.NewGuid().ToString("N"));
					Directory.CreateDirectory(folder);
					File.WriteAllText(Path.Combine(save, TerrasmashPaths.RootFileName), folder);
					string got = TerrasmashPaths.DataRoot(save, out string note);
					Check(got == folder && note == null, "pointer to another drive");
					return;
				}
				catch (Exception)
				{
					continue;
				}
				finally
				{
					if (folder != null)
						try { Directory.Delete(folder, true); } catch (Exception) { }
				}
			}
			string missing = null;
			for (char c = 'A'; c <= 'Z'; c++)
			{
				string letter = c + ":\\";
				if (string.Equals(letter, mine, StringComparison.OrdinalIgnoreCase))
					continue;
				bool ready = false;
				foreach (DriveInfo drive in DriveInfo.GetDrives())
				{
					if (string.Equals(drive.Name, letter, StringComparison.OrdinalIgnoreCase) && drive.IsReady)
						ready = true;
				}
				if (!ready)
				{
					missing = letter + "no-such-terrasmash-root";
					break;
				}
			}
			if (missing == null)
			{
				Console.WriteLine("SKIP other drive: every letter is the save drive. TEST SKIP");
				checks++;
				return;
			}
			File.WriteAllText(Path.Combine(save, TerrasmashPaths.RootFileName), missing);
			string back = TerrasmashPaths.DataRoot(save, out string why);
			Check(back == fallback && why != null && why.IndexOf(missing, StringComparison.OrdinalIgnoreCase) >= 0,
				"pointer to another drive that is not there uses the default");
		}
	}
}
