// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;

namespace MeleeTerraria.Common.UI.Css
{
	/// <summary>
	/// g71: loudness of the user's Smash songs, so a stage or fight song plays at the menu song's level.
	/// The measure is the RMS of the decoded 16-bit PCM (one pass, no loop, at most <see cref="WindowSeconds"/> seconds).
	/// It is not K-weighted. The work runs on a background thread; the game thread only reads a cached number and
	/// steps the gain. Unload cancels that thread between chunks and joins it.
	/// Gain = clamp(reference / song, <see cref="MinGain"/>, 1): attenuation only, so a quieter song
	/// is never turned up. The menu songs (menu01.hps, menu3.hps, or the configured menu file) and the victory
	/// fanfares (ff_*.hps) stay at 1. While a reading is not ready, playback holds the previous gain, or 1 when
	/// this session has never measured that file, then fades to the measured gain. A missing or unreadable file
	/// stays at 1 and is logged once. Readings are kept for the session and in a small text file under the tModLoader
	/// save folder (<c>Main.SavePath\Terrasmash\song-loudness.txt</c>, outside the mod), keyed by path, size and last
	/// write time. A corrupt cache file is ignored and rewritten. The menu song and every fight song the disc has are
	/// queued when the mod loads, one at a time, on a low-priority thread. General - Volume is not part of this type.
	/// </summary>
	public static class SongLoudness
	{
		public const string DefaultMenuFile = "menu01.hps";
		public const string AlternateMenuFile = "menu3.hps";
		public const float MinGain = 0.05f;
		public const float UnmeasuredGain = 1f;
		public const float FadePerFrame = 0.02f;
		public const int WindowSeconds = 180;

		public readonly struct Reading
		{
			public readonly double Rms;
			public readonly long Samples;
			public readonly string Error;

			public Reading(double rms, long samples, string error)
			{
				Rms = rms;
				Samples = samples;
				Error = error;
			}

			public bool Ok => Error == null;
			public static Reading Fail(string error) => new Reading(0d, 0L, error ?? "unreadable");
		}

		/// <summary>RMS of interleaved PCM, each sample divided by 32768. Empty or null is 0.</summary>
		public static double Rms(short[] pcm)
		{
			if (pcm == null || pcm.Length == 0)
				return 0d;
			double sum = 0d;
			for (int i = 0; i < pcm.Length; i++)
			{
				double s = pcm[i] / 32768d;
				sum += s * s;
			}
			return Math.Sqrt(sum / pcm.Length);
		}

		/// <summary>
		/// Attenuation toward the reference. A non-positive, NaN or infinite reading stays at 1 (nothing to match).
		/// A song quieter than the reference stays at 1. A song louder than the floor allows is held at <paramref name="minGain"/>.
		/// </summary>
		public static float Gain(double reference, double song, float minGain)
		{
			if (!(reference > 0d) || !(song > 0d) || double.IsNaN(reference) || double.IsNaN(song)
			    || double.IsInfinity(reference) || double.IsInfinity(song))
				return 1f;
			float g = (float)(reference / song);
			if (g < minGain) g = minGain; // g71-floor
			if (g > 1f) g = 1f; // g71-attenuate
			return g;
		}

		/// <summary>The fight slider (already times Terraria's music volume) times the loudness gain. CssMusic still applies General - Volume and the fade.</summary>
		public static float WithSlider(float slider, float loudness) => slider * loudness; // g71-hook

		/// <summary>1 for the menu and the fanfares; otherwise <see cref="Gain"/>.</summary>
		public static float Apply(string path, string configuredMenuFile, double reference, double song)
		{
			if (!Attenuates(path, configuredMenuFile))
				return 1f;
			return Gain(reference, song, MinGain);
		}

		public static bool Attenuates(string path, string configuredMenuFile)
		{
			string name = NameOf(path);
			if (name.Length == 0)
				return false;
			if (IsMenu(name, configuredMenuFile) || IsFanfare(name)) return false; // g71-unity
			return true;
		}

		public static bool IsFanfare(string path) => NameOf(path).StartsWith("ff_", StringComparison.OrdinalIgnoreCase);

		public static bool IsMenu(string path, string configuredMenuFile)
		{
			string name = NameOf(path);
			if (name.Length == 0)
				return false;
			if (name.Equals(DefaultMenuFile, StringComparison.OrdinalIgnoreCase))
				return true;
			if (name.Equals(AlternateMenuFile, StringComparison.OrdinalIgnoreCase))
				return true;
			string configured = NameOf(configuredMenuFile);
			return configured.Length > 0 && name.Equals(configured, StringComparison.OrdinalIgnoreCase);
		}

		/// <summary>
		/// The file the menu would open: the configured name, or menu01.hps when that name is blank, in the converted
		/// folder first and then Melee Files Dir. Null when neither copy exists (the caller keeps gain 1).
		/// </summary>
		public static string ReferencePath(string configuredMenuFile, string convertedFolder, string meleeFilesDir)
		{
			string file = string.IsNullOrWhiteSpace(configuredMenuFile) ? DefaultMenuFile : NameOf(configuredMenuFile); // g71-ref
			if (file.Length == 0)
				file = DefaultMenuFile;
			string fromConverted = CombineExists(convertedFolder, file);
			if (fromConverted != null)
				return fromConverted;
			return CombineExists(meleeFilesDir, file);
		}

		/// <summary>
		/// Decodes one pass on the calling thread. The game thread must not call this; <see cref="SongLoudnessSession"/> does it on a worker.
		/// The decoder is a new <see cref="HpsStream"/> (its PCM lives on that instance) and <paramref name="data"/> is this call's own bytes,
		/// so a measure does not share a buffer with the live player. <paramref name="stillGoing"/> false ends the pass before
		/// the decoder is built and between decode chunks (unload).
		/// </summary>
		public static Reading Measure(byte[] data, Func<bool> stillGoing = null)
		{
			if (data == null)
				return Reading.Fail("no data");
			try
			{
				if (stillGoing != null && !stillGoing())
					return Reading.Fail("cancelled");
				var hps = new HpsStream(data);
				int channels = hps.Channels;
				long cap = (long)hps.SampleRate * WindowSeconds;
				if (cap < 1)
					cap = 1;
				var buf = new short[2048 * channels];
				double sum = 0d;
				long frames = 0;
				while (frames < cap)
				{
					if (stillGoing != null && !stillGoing())
						return Reading.Fail("cancelled");
					int want = (int)Math.Min(2048L, cap - frames);
					int n = hps.Read(buf, 0, want, loop: false);
					if (n <= 0)
						break;
					int samples = n * channels;
					for (int i = 0; i < samples; i++)
					{
						double s = buf[i] / 32768d;
						sum += s * s;
					}
					frames += n;
				}
				if (frames <= 0)
					return Reading.Fail("no samples");
				double rms = Math.Sqrt(sum / (frames * (double)channels));
				if (!(rms > 0d) || double.IsNaN(rms) || double.IsInfinity(rms))
					return Reading.Fail("silent");
				return new Reading(rms, frames * channels, null);
			}
			catch (Exception e)
			{
				return Reading.Fail(e.GetType().Name + ": " + e.Message);
			}
		}

		/// <summary><paramref name="savePath"/> is <c>Main.SavePath</c>. The file is SavePath\Terrasmash\song-loudness.txt. Null when the folder is blank. Never throws.</summary>
		public static string CacheFile(string savePath)
		{
			try
			{
				if (string.IsNullOrWhiteSpace(savePath))
					return null;
				return Path.Combine(savePath, "Terrasmash", "song-loudness.txt");
			}
			catch (Exception)
			{
				return null;
			}
		}

		public static string Key(string path)
		{
			if (string.IsNullOrWhiteSpace(path))
				return "";
			try { return Path.GetFullPath(path); }
			catch (Exception) { return path.Trim(); }
		}

		public static string NameOf(string path)
		{
			if (string.IsNullOrWhiteSpace(path))
				return "";
			try { return Path.GetFileName(path.Trim()) ?? ""; }
			catch (Exception) { return ""; }
		}

		public static bool TryStat(string path, out long length, out long ticks)
		{
			length = 0;
			ticks = 0;
			try
			{
				var info = new FileInfo(path);
				if (!info.Exists)
					return false;
				length = info.Length;
				ticks = info.LastWriteTimeUtc.Ticks;
				return true;
			}
			catch (Exception)
			{
				return false;
			}
		}

		private static string CombineExists(string folder, string file)
		{
			if (string.IsNullOrWhiteSpace(folder) || string.IsNullOrWhiteSpace(file))
				return null;
			try
			{
				string path = Path.Combine(folder, file);
				return File.Exists(path) ? path : null;
			}
			catch (Exception)
			{
				return null;
			}
		}
	}

	/// <summary>Session and on-disk readings. The disk file is optional: a missing or unreadable cache is empty, and the caller logs once.</summary>
	public sealed class SongLoudnessCache
	{
		private readonly struct Entry
		{
			public readonly string Key;
			public readonly long Length, Ticks, Samples;
			public readonly double Rms;

			public Entry(string key, long length, long ticks, double rms, long samples)
			{
				Key = key;
				Length = length;
				Ticks = ticks;
				Rms = rms;
				Samples = samples;
			}
		}

		private readonly Dictionary<string, Entry> _map = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);

		public bool TryGet(string path, long length, long ticks, out double rms)
		{
			rms = 0d;
			string key = SongLoudness.Key(path);
			Entry e;
			if (!_map.TryGetValue(key, out e))
				return false;
			if (e.Length == length && e.Ticks == ticks && e.Rms > 0d) // g71-cache
			{
				rms = e.Rms;
				return true;
			}
			return false;
		}

		public void Put(string path, long length, long ticks, double rms, long samples)
		{
			if (!(rms > 0d) || string.IsNullOrWhiteSpace(path))
				return;
			string key = SongLoudness.Key(path);
			_map[key] = new Entry(key, length, ticks, rms, samples);
		}

		/// <summary>Null when the file is missing or every line was usable. A bad line is skipped. Never throws.</summary>
		public string Load(string file)
		{
			try
			{
				if (string.IsNullOrWhiteSpace(file) || !File.Exists(file))
					return null;
				int bad = 0;
				foreach (string raw in File.ReadAllLines(file))
				{
					if (string.IsNullOrWhiteSpace(raw))
						continue;
					Entry e;
					if (!TryParse(raw, out e))
					{
						bad++;
						continue;
					}
					_map[e.Key] = e;
				}
				if (bad > 0)
				{
					// Drop the bad lines. Readings that parsed stay; a file with none is rewritten empty.
					string rewrite = Write(file, CopyLines()); // g71b-corrupt
					return rewrite == null ? "ignored " + bad + " bad line(s)" : "ignored " + bad + " bad line(s); " + rewrite;
				}
				return null;
			}
			catch (Exception e)
			{
				return e.GetType().Name;
			}
		}

		/// <summary>Null on success. Never throws.</summary>
		public string Save(string file) => Write(file, CopyLines());

		public string[] CopyLines()
		{
			var lines = new string[_map.Count];
			int i = 0;
			foreach (Entry e in _map.Values)
				lines[i++] = Line(e);
			return lines;
		}

		/// <summary>Null on success. Never throws. The caller copies the lines under its lock and writes outside it.</summary>
		public static string Write(string file, string[] lines)
		{
			try
			{
				if (string.IsNullOrWhiteSpace(file))
					return "no cache path";
				string dir = Path.GetDirectoryName(file);
				if (!string.IsNullOrEmpty(dir))
					Directory.CreateDirectory(dir);
				File.WriteAllLines(file, lines ?? Array.Empty<string>());
				return null;
			}
			catch (Exception e)
			{
				return e.GetType().Name;
			}
		}

		private static string Line(Entry e)
		{
			return string.Join("\t", "v1", e.Length.ToString(CultureInfo.InvariantCulture), e.Ticks.ToString(CultureInfo.InvariantCulture),
				e.Rms.ToString("G17", CultureInfo.InvariantCulture), e.Samples.ToString(CultureInfo.InvariantCulture), e.Key);
		}

		private static bool TryParse(string line, out Entry e)
		{
			e = new Entry(null, 0, 0, 0, 0);
			string[] p = line.Split('\t', 6);
			if (p.Length < 6 || p[0] != "v1")
				return false;
			long length, ticks, samples;
			double rms;
			if (!long.TryParse(p[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out length))
				return false;
			if (!long.TryParse(p[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out ticks))
				return false;
			if (!double.TryParse(p[3], NumberStyles.Float, CultureInfo.InvariantCulture, out rms) || !(rms > 0d))
				return false;
			if (!long.TryParse(p[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out samples))
				return false;
			if (string.IsNullOrWhiteSpace(p[5]))
				return false;
			e = new Entry(SongLoudness.Key(p[5]), length, ticks, rms, samples);
			return true;
		}
	}

	/// <summary>
	/// One session of readings. <see cref="Request"/> and <see cref="Premeasure"/> return at once. One low-priority
	/// background thread decodes a single song at a time. <see cref="FadeFrame"/> is what the fight song multiplies,
	/// once per frame, on the game thread. <see cref="Stop"/> drops the queue, cancels the pass and joins the worker.
	/// </summary>
	public sealed class SongLoudnessSession
	{
		public static readonly SongLoudnessSession Shared = new SongLoudnessSession();

		/// <summary>The measure thread runs below the game. Tests read this; the worker applies it.</summary>
		public const ThreadPriority WorkerPriority = ThreadPriority.BelowNormal; // g71b-priority

		/// <summary>Name of the measure thread. Unload joins it; the next premeasure starts a new thread with this name.</summary>
		public const string WorkerName = "song-loudness";

		/// <summary>Unload waits at most this long for the measure thread to leave the mod's stack.</summary>
		public const int WorkerJoinTimeoutMs = 2000;

		/// <summary>Tests set this false and drain the queue with <see cref="MeasureNext"/>. The game leaves it true.</summary>
		public bool BackgroundWorkers = true;

		/// <summary>Null in the game. A test may stall the worker between file and decode chunks. The epoch is checked after it returns.</summary>
		public Action WaitBetweenChunks;

		// Workers still inside Work. Each removes itself before returning, so a finished join leaves this empty.
		private static readonly List<Thread> _named = new List<Thread>();
		private static readonly object _namedGate = new object();

		private readonly SongLoudnessCache _cache = new SongLoudnessCache();
		private readonly Dictionary<string, double> _memory = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
		private readonly Dictionary<string, float> _applied = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
		private readonly HashSet<string> _diskMiss = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		private readonly HashSet<string> _queued = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		private readonly HashSet<string> _failed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		private readonly HashSet<string> _logged = new HashSet<string>(StringComparer.Ordinal);
		private readonly HashSet<string> _announced = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		private readonly Queue<string> _soon = new Queue<string>();
		private readonly Queue<string> _later = new Queue<string>();
		private readonly Queue<string> _logs = new Queue<string>();
		private readonly object _gate = new object();
		private Action<string> _log;
		private string _cacheFile, _referencePath;
		private int _epoch;
		private Thread _worker;
		private bool _running, _cacheLoaded;

		public void Use(string cacheFile, Action<string> log)
		{
			bool load;
			lock (_gate)
			{
				_log = log;
				// A blank folder (SavePath not ready yet) does not stick: the next call can still name the file.
				load = !_cacheLoaded && !string.IsNullOrWhiteSpace(cacheFile);
				if (load)
				{
					_cacheLoaded = true;
					_cacheFile = cacheFile;
				}
			}
			if (!load || string.IsNullOrWhiteSpace(cacheFile))
				return;
			string err = _cache.Load(cacheFile);
			if (err != null)
				LogOnce("cache-load", "song loudness: cache " + err);
		}

		/// <summary>
		/// Unload: forget the log, drop every queued song, cancel the worker and join it.
		/// The wait is bounded (<see cref="WorkerJoinTimeoutMs"/>). Does not throw.
		/// After it returns this session does not point at that thread, so the next <see cref="Premeasure"/> starts a new one.
		/// </summary>
		public void Stop()
		{
			Thread worker = null;
			try
			{
				lock (_gate)
				{
					_log = null;
					WaitBetweenChunks = null;
					_epoch++;
					_soon.Clear(); _later.Clear(); _queued.Clear(); // g71b-cancel
					worker = _worker;
				}
				JoinWorker(worker); // g71c-join
			}
			catch (Exception) { }
		}

		/// <summary>Wait until <paramref name="worker"/> leaves the mod. On timeout, drop it so a reload can start another.</summary>
		private void JoinWorker(Thread worker)
		{
			if (worker == null || worker == Thread.CurrentThread)
				return;
			bool left = false;
			try { left = worker.Join(WorkerJoinTimeoutMs); }
			catch (Exception) { left = false; }
			if (left)
				return;
			lock (_gate)
			{
				if (_worker == worker)
				{
					_worker = null;
					_running = false;
				}
			}
		}

		/// <summary>Queues the reference and the fight song. Does not decode on this thread.</summary>
		public void Arm(string songPath, string referencePath)
		{
			if (!string.IsNullOrWhiteSpace(referencePath))
			{
				lock (_gate)
					_referencePath = referencePath;
				Request(referencePath);
			}
			Request(songPath);
		}

		public void Request(string path)
		{
			try { Enqueue(path, true); }
			catch (Exception e) { LogOnce("request", "song loudness: " + e.GetType().Name); }
		}

		/// <summary>
		/// Queues every path and returns. Does not decode. <paramref name="worker"/> starts the background thread
		/// (the game passes true). Songs already queued stay where they are; a later <see cref="Request"/> jumps ahead.
		/// </summary>
		public void Premeasure(IEnumerable<string> paths, bool worker)
		{
			try
			{
				if (paths != null)
					foreach (string path in paths)
						Enqueue(path, false); // g71b-queue
				if (worker && BackgroundWorkers)
					lock (_gate)
						if (_soon.Count > 0 || _later.Count > 0)
							EnsureWorker();
			}
			catch (Exception e)
			{
				LogOnce("premeasure", "song loudness: " + e.GetType().Name);
			}
		}

		/// <summary>Songs waiting, including one that was moved ahead of the backlog.</summary>
		public int Pending { get { lock (_gate) return _soon.Count + _later.Count; } }

		/// <summary>True once this session has stored a reading. Does not touch the disk.</summary>
		public bool HasReading(string path)
		{
			if (string.IsNullOrWhiteSpace(path))
				return false;
			lock (_gate)
				return _memory.ContainsKey(SongLoudness.Key(path));
		}

		/// <summary>Measures the next queued song on this thread. Tests drain the queue with <see cref="BackgroundWorkers"/> false.</summary>
		public bool MeasureNext()
		{
			string path;
			int epoch;
			try
			{
				lock (_gate)
				{
					path = NextPath();
					if (path == null)
						return false;
					epoch = _epoch;
				}
				MeasurePath(path, epoch);
				return true;
			}
			catch (Exception e)
			{
				LogOnce("next", "song loudness: " + e.GetType().Name);
				return false;
			}
		}

		/// <summary>Synchronous measure for tests. Never throws.</summary>
		public void Consider(string path)
		{
			try
			{
				int epoch;
				lock (_gate)
					epoch = _epoch;
				MeasurePath(path ?? "", epoch);
			}
			catch (Exception e) { Fail(path ?? "", e.GetType().Name); }
		}

		public void Adopt(string path, double rms)
		{
			if (string.IsNullOrWhiteSpace(path) || !(rms > 0d))
				return;
			lock (_gate)
			{
				string key = SongLoudness.Key(path);
				_memory[key] = rms;
				_diskMiss.Remove(key);
				_failed.Remove(key);
			}
		}

		public void Reference(string path)
		{
			lock (_gate)
				_referencePath = path;
		}

		public void ClearReadings()
		{
			lock (_gate)
			{
				_memory.Clear();
				_diskMiss.Clear();
			}
		}

		public void LogOnce(string key, string line)
		{
			bool first;
			lock (_gate)
				first = _logged.Add(key ?? "");
			if (first)
				EnqueueLog(line);
		}

		public void Flush()
		{
			while (true)
			{
				string line;
				Action<string> log;
				lock (_gate)
				{
					if (_logs.Count == 0)
						return;
					line = _logs.Dequeue();
					log = _log;
				}
				try { if (log != null) log(line); }
				catch (Exception) { }
			}
		}

		/// <summary>The gain to multiply this frame. Starts at the previous (or 1) and steps toward the measurement.</summary>
		public float FadeFrame(string songPath, string configuredMenuFile)
		{
			try
			{
				Flush();
				float target = Target(songPath, configuredMenuFile);
				if (target < 0f) target = 0f;
				if (target > 1f) target = 1f;
				string key = SongLoudness.Key(songPath);
				lock (_gate)
				{
					float cur;
					if (!_applied.TryGetValue(key, out cur))
					{
						_applied[key] = target;
						return target;
					}
					if (cur < target)
						cur = Math.Min(target, cur + SongLoudness.FadePerFrame);
					else if (cur > target) cur = Math.Max(target, cur - SongLoudness.FadePerFrame); // g71-fade
					_applied[key] = cur;
					return cur;
				}
			}
			catch (Exception e)
			{
				LogOnce("fade", "song loudness: " + e.GetType().Name + "; gain 1");
				return 1f;
			}
		}

		private float Target(string songPath, string configuredMenuFile)
		{
			if (!SongLoudness.Attenuates(songPath, configuredMenuFile))
				return 1f;
			string reference;
			lock (_gate)
				reference = _referencePath;
			double referenceRms, songRms;
			if (string.IsNullOrEmpty(reference) || !TryMemory(reference, out referenceRms) || !TryMemory(songPath, out songRms))
				return Held(songPath);
			float gain = SongLoudness.Gain(referenceRms, songRms, SongLoudness.MinGain);
			Announce(songPath, gain);
			return gain;
		}

		private float Held(string songPath)
		{
			lock (_gate)
			{
				float prev;
				if (_applied.TryGetValue(SongLoudness.Key(songPath), out prev))
					return prev;
			}
			return SongLoudness.UnmeasuredGain;
		}

		private void Announce(string songPath, float gain)
		{
			string key = SongLoudness.Key(songPath);
			bool first;
			lock (_gate)
				first = _announced.Add(key);
			if (!first)
				return;
			EnqueueLog(string.Format(CultureInfo.InvariantCulture, "song loudness: {0} x{1:0.00} to match the menu", SongLoudness.NameOf(songPath), gain));
		}

		private bool TryMemory(string path, out double rms)
		{
			rms = 0d;
			string key = SongLoudness.Key(path);
			lock (_gate)
			{
				if (_memory.TryGetValue(key, out rms))
					return rms > 0d;
				if (_diskMiss.Contains(key))
					return false;
			}
			long length, ticks;
			if (!SongLoudness.TryStat(path, out length, out ticks))
			{
				lock (_gate)
					_diskMiss.Add(key);
				return false;
			}
			lock (_gate)
			{
				if (_memory.TryGetValue(key, out rms))
					return rms > 0d;
				if (_cache.TryGet(key, length, ticks, out rms))
				{
					_memory[key] = rms;
					return true;
				}
				_diskMiss.Add(key);
				return false;
			}
		}

		private bool Enqueue(string path, bool soon)
		{
			if (string.IsNullOrWhiteSpace(path))
				return false;
			string key = SongLoudness.Key(path);
			lock (_gate)
			{
				if (_failed.Contains(key) || _memory.ContainsKey(key))
					return false;
				bool added = _queued.Add(key);
				if (!added)
				{
					if (!soon)
						return false;
					_soon.Enqueue(path);
				}
				else if (soon)
					_soon.Enqueue(path);
				else
					_later.Enqueue(path);
				if (soon && BackgroundWorkers)
					EnsureWorker();
				return added;
			}
		}

		/// <summary>Caller holds <see cref="_gate"/>.</summary>
		private void EnsureWorker()
		{
			if (_running)
				return;
			_running = true;
			int epoch = _epoch;
			var thread = new Thread(() => Work(epoch));
			thread.IsBackground = true;
			thread.Name = WorkerName;
			try { thread.Priority = WorkerPriority; }
			catch (Exception) { }
			_worker = thread;
			try { thread.Start(); }
			catch (Exception)
			{
				_worker = null;
				_running = false;
				throw;
			}
			Track(thread);
		}

		/// <summary>Caller holds <see cref="_gate"/>. A song that is about to play is ahead of the backlog. A second copy of a finished song is dropped.</summary>
		private string NextPath()
		{
			while (_soon.Count > 0 || _later.Count > 0)
			{
				string path = _soon.Count > 0 ? _soon.Dequeue() : _later.Dequeue();
				string key = SongLoudness.Key(path);
				if (_memory.ContainsKey(key) || _failed.Contains(key))
				{
					_queued.Remove(key);
					continue;
				}
				return path;
			}
			return null;
		}

		private void Work(int epoch)
		{
			try
			{
				while (true)
				{
					string path;
					lock (_gate)
					{
						if (epoch != _epoch)
							return;
						path = NextPath();
						if (path == null)
						{
							_running = false;
							return;
						}
					}
					MeasurePath(path, epoch);
				}
			}
			catch (Exception e)
			{
				if (Alive(epoch))
					LogOnce("worker", "song loudness: " + e.GetType().Name);
			}
			finally
			{
				Thread self = Thread.CurrentThread;
				lock (_gate)
				{
					// Drop the slot only while it is still this thread, so a worker started on the way out keeps its own.
					if (_worker == self)
					{
						_worker = null;
						_running = false;
					}
				}
				Untrack(self);
			}
		}

		private bool Alive(int epoch)
		{
			lock (_gate)
				return epoch == _epoch;
		}

		/// <summary>Chunk boundary. A test hook runs first; then the epoch. False means do not decode and do not publish.</summary>
		private bool StillGoing(int epoch)
		{
			Action wait;
			lock (_gate)
				wait = WaitBetweenChunks;
			if (wait != null)
				wait();
			return Alive(epoch);
		}

		private static void Track(Thread thread)
		{
			if (thread == null)
				return;
			lock (_namedGate)
				_named.Add(thread);
		}

		private static void Untrack(Thread thread)
		{
			lock (_namedGate)
				_named.Remove(thread);
		}

		/// <summary>Measure threads still named <paramref name="name"/>. Zero once <see cref="Stop"/> has joined the worker.</summary>
		public static int LiveNamed(string name)
		{
			if (string.IsNullOrEmpty(name))
				return 0;
			lock (_namedGate)
			{
				int n = 0;
				for (int i = _named.Count - 1; i >= 0; i--)
				{
					Thread thread = _named[i];
					if (thread == null || !thread.IsAlive)
					{
						_named.RemoveAt(i);
						continue;
					}
					if (thread.Name == name)
						n++;
				}
				return n;
			}
		}

		/// <summary>
		/// Reads the .hps in chunks. Each chunk rechecks the epoch. Cancel closes the handle and returns null,
		/// so the caller does not build an <see cref="HpsStream"/>.
		/// </summary>
		private byte[] ReadFile(string path, int epoch)
		{
			const int Chunk = 65536;
			using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, Chunk, FileOptions.SequentialScan))
			{
				if (!StillGoing(epoch))
					return null;
				long length = stream.Length;
				if (length > int.MaxValue)
					throw new IOException("song too large");
				var data = new byte[(int)length];
				int offset = 0;
				while (offset < data.Length)
				{
					if (!StillGoing(epoch))
						return null;
					int want = data.Length - offset;
					if (want > Chunk)
						want = Chunk;
					int n = stream.Read(data, offset, want);
					if (n <= 0)
						throw new EndOfStreamException();
					offset += n;
				}
				if (!StillGoing(epoch))
					return null;
				return data;
			}
		}

		private void Release(string path)
		{
			lock (_gate)
				_queued.Remove(SongLoudness.Key(path ?? ""));
		}

		private void MeasurePath(string path, int epoch)
		{
			try
			{
				if (!Alive(epoch))
				{
					Release(path);
					return;
				}
				double have;
				if (TryMemory(path, out have))
				{
					Release(path);
					return;
				}
				long length, ticks;
				if (!SongLoudness.TryStat(path, out length, out ticks))
				{
					if (Alive(epoch))
						Fail(path, "missing");
					else
						Release(path);
					return;
				}
				byte[] data = ReadFile(path, epoch);
				if (data == null || !Alive(epoch))
				{
					Release(path);
					return;
				}
				SongLoudness.Reading reading = SongLoudness.Measure(data, () => StillGoing(epoch));
				if (!Alive(epoch) || (reading.Error != null && reading.Error == "cancelled"))
				{
					Release(path);
					return;
				}
				if (!reading.Ok)
				{
					Fail(path, reading.Error ?? "unreadable");
					return;
				}
				Publish(path, reading.Rms, length, ticks, reading.Samples, epoch);
			}
			catch (Exception e)
			{
				if (Alive(epoch))
					Fail(path, e.GetType().Name);
				else
					Release(path);
			}
		}

		private void Publish(string path, double rms, long length, long ticks, long samples, int epoch)
		{
			string file;
			string[] lines = null;
			lock (_gate)
			{
				if (epoch != _epoch)
					return;
				string key = SongLoudness.Key(path);
				_memory[key] = rms;
				_diskMiss.Remove(key);
				_failed.Remove(key);
				_queued.Remove(key);
				_cache.Put(path, length, ticks, rms, samples);
				file = _cacheFile;
				if (!string.IsNullOrWhiteSpace(file))
					lines = _cache.CopyLines();
			}
			if (lines == null || !Alive(epoch))
				return;
			string err = SongLoudnessCache.Write(file, lines);
			if (err != null && Alive(epoch))
				LogOnce("cache-write", "song loudness: cache " + err);
		}

		private void Fail(string path, string why)
		{
			string key = SongLoudness.Key(path);
			bool first;
			lock (_gate)
			{
				_queued.Remove(key);
				_memory.Remove(key);
				_failed.Add(key);
				first = _logged.Add("file:" + key);
			}
			if (first)
				EnqueueLog("song loudness: " + path + " (" + why + "); gain 1");
		}

		private void EnqueueLog(string line)
		{
			if (string.IsNullOrEmpty(line))
				return;
			lock (_gate)
				_logs.Enqueue(line);
		}
	}
}
