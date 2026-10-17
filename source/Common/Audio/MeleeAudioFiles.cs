// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace MeleeTerraria.Common.Audio
{
	/// <summary>
	/// Checks the user's extracted sound files before melee_core.dll reads them (integration, wave 1;
	/// docs/VERIFY_sounds_impl.md section 8, R1 and R2). The DLL's own load trusts the files: a .ssm that is not a sound
	/// bank made it poll its reads up to its cap (about 5 s, with Terraria frozen, then MTB_E_AUDIO), and an empty or
	/// truncated smash2.sem gave MTB_OK with every sound refused or read as zeros (silence, no message).
	/// This reads only what the game reads first (layout: tools/sound_extract/ssm.py): the .ssm header, its entry stream
	/// and its sample data must fit in the file; the five .sem tables and every script offset must fit in the file.
	/// Only headers are read for the banks (their sample data is checked against the file's length), so the first check
	/// costs a few milliseconds; results are cached per file (path, size, write time) for the later sessions.
	/// Terraria-free.
	/// </summary>
	public static class MeleeAudioFiles
	{
		/// <summary>ARAM (aurora_aram_base): a bank's sample data larger than this cannot be a Melee bank.</summary>
		public const long MaxAram = 16L << 20;

		private static readonly Dictionary<string, (long Len, DateTime Time, string Why)> Cache = new(StringComparer.OrdinalIgnoreCase);
		private static readonly object CheckLock = new(), TaskLock = new();
		private static Task<string> _task;
		private static string _taskRoot;

		/// <summary>
		/// The game thread's entry: starts <see cref="Check"/> on a worker the first time (reading 55 headers can take a
		/// few hundred ms on a cold disk, which must not freeze a frame) and returns false until it has finished; then
		/// true with its verdict in <paramref name="why"/> (null = the files are fine). The next session asks again, and
		/// the cache answers at once unless a file changed.
		/// </summary>
		public static bool TryVerdict(string audioRoot, out string why)
		{
			lock (TaskLock)
			{
				if (_task == null || !string.Equals(_taskRoot, audioRoot, StringComparison.OrdinalIgnoreCase))
				{
					_taskRoot = audioRoot;
					string root = audioRoot;
					_task = Task.Run(() => Check(root));
				}
				if (!_task.IsCompleted)
				{
					why = null;
					return false;
				}
				why = _task.Result;
				_task = null;
				return true;
			}
		}

		/// <summary>
		/// Null when &lt;audioRoot&gt;/audio/us has a valid smash2.sem and every .ssm there is a valid bank; else a short
		/// English reason naming the file. A missing folder or file is left to the DLL (MTB_E_FILES says so itself).
		/// </summary>
		public static string Check(string audioRoot)
		{
			lock (CheckLock)
			try
			{
				if (string.IsNullOrWhiteSpace(audioRoot))
					return null;
				string dir = Path.Combine(audioRoot, "audio", "us");
				if (!Directory.Exists(dir))
					return null;
				string sem = Path.Combine(dir, "smash2.sem");
				if (File.Exists(sem))
				{
					string why = Cached(sem, p => CheckSem(File.ReadAllBytes(p)));
					if (why != null)
						return why;
				}
				foreach (string f in Directory.EnumerateFiles(dir, "*.ssm").OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
				{
					string why = Cached(f, CheckSsmFile);
					if (why != null)
						return why;
				}
				return null;
			}
			catch (Exception e)
			{
				return "the sound files could not be checked (" + e.GetType().Name + ": " + e.Message + ")";
			}
		}

		private static string Cached(string path, Func<string, string> check)
		{
			var fi = new FileInfo(path);
			if (Cache.TryGetValue(path, out var c) && c.Len == fi.Length && c.Time == fi.LastWriteTimeUtc)
				return c.Why;
			string why = check(path);
			why = why == null ? null : Path.GetFileName(path) + ": " + why;
			Cache[path] = (fi.Length, fi.LastWriteTimeUtc, why);
			return why;
		}

		private static uint Be32(byte[] b, long o) => (uint)(b[o] << 24 | b[o + 1] << 16 | b[o + 2] << 8 | b[o + 3]);

		/// <summary>Reads a bank's header and entry stream only (the sample data is checked against the length).</summary>
		private static string CheckSsmFile(string path)
		{
			using var fs = File.OpenRead(path);
			long len = fs.Length;
			var head = new byte[Math.Min(len, 0x10)];
			fs.ReadExactly(head);
			if (len < 0x10)
				return CheckSsm(head, len);
			long want = Math.Min(len, 0x10 + (long)Be32(head, 0));
			if (want > 64L << 20)
				return CheckSsm(head, len);
			var b = new byte[want];
			Array.Copy(head, b, 0x10);
			fs.ReadExactly(b, 0x10, (int)(want - 0x10));
			return CheckSsm(b, len);
		}

		/// <summary>A sound bank (synth.c HSD_SynthSFXHeaderLoadCallback / SampleLoadCallback): null if it can be one.
		/// <paramref name="b"/> holds at least the header and the entry stream; <paramref name="fileLength"/> is the file's.</summary>
		public static string CheckSsm(byte[] b, long fileLength)
		{
			if (b.Length < 0x10 || fileLength < 0x10)
				return "too short for a sound bank (empty or truncated)";
			long hsize = Be32(b, 0), dsize = Be32(b, 4), count = Be32(b, 8);
			long end = 0x10 + hsize;
			if (end > fileLength || end > b.Length)
				return $"not a sound bank: its entry stream ({hsize} bytes) runs past the end of the file";
			long dataAt = (end + 31) & ~31L;
			if (dsize > MaxAram || dataAt + dsize > fileLength)
				return $"not a sound bank: its sample data ({dsize} bytes at {dataAt}) runs past the end of the file";
			if (count > hsize / 8)
				return $"not a sound bank: {count} entries cannot fit in {hsize} bytes";
			long o = 0x10;
			for (long i = 0; i < count; i++)
			{
				if (o + 8 > end)
					return $"not a sound bank: entry {i} runs past the entry stream";
				uint nv = Be32(b, o);
				if (nv != 1 && nv != 2)
					return $"not a sound bank: entry {i} has {nv} voices";
				if (o + 8 + nv * 0x40 > end)
					return $"not a sound bank: entry {i} runs past the entry stream";
				for (uint k = 0; k < nv; k++)
				{
					long v = o + 8 + k * 0x40;
					// loopAddress, endAddress, currentAddress: nibbles from the start of the sample data
					if (Be32(b, v + 8) / 2 >= dsize || Be32(b, v + 12) / 2 >= dsize)
						return $"not a sound bank: entry {i} plays samples outside its data";
				}
				o += 8 + nv * 0x40;
			}
			return null;
		}

		/// <summary>The sound scripts (axdriver.c AXDriver_8038DA70: five counted tables of big-endian words; the fourth is
		/// the file offset of each script): null if every table and script fits in the file.</summary>
		public static string CheckSem(byte[] b)
		{
			if (b.Length < 20)
				return "too short for the sound scripts (empty or truncated)";
			long o = 0;
			long[] counts = new long[5];
			long scriptsAt = 0, banksAt = 0;
			for (int t = 0; t < 5; t++)
			{
				if (o + 4 > b.Length)
					return $"truncated: table {t + 1} of 5 is missing";
				long n = Be32(b, o);
				o += 4;
				if (n > (b.Length - o) / 4)
					return $"truncated: table {t + 1} of 5 ({n} words) runs past the end of the file";
				if (t == 2) banksAt = o;
				if (t == 3) scriptsAt = o;
				counts[t] = n;
				o += 4 * n;
			}
			if (counts[3] == 0)
				return "no sound scripts";
			for (long k = 0; k < counts[3]; k++)
			{
				long off = Be32(b, scriptsAt + 4 * k);
				if (off < o || off + 4 > b.Length)
					return $"truncated: script {k} starts at {off}, past the end of the file ({b.Length} bytes)";
			}
			for (long k = 0; k < counts[2]; k++)
				if (Be32(b, banksAt + 4 * k) > counts[3])
					return $"not the sound scripts: bank {k} starts past the last script";
			return null;
		}
	}
}
