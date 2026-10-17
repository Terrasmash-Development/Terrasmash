// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using MeleeTerraria.Common.UI.Css;

class SongLoudnessTests
{
	static int Main()
	{
		int failed = 0, checks = 0;
		void Check(bool ok, string label)
		{
			checks++;
			if (!ok)
			{
				failed++;
				Console.WriteLine("FAIL " + label);
			}
		}

		string root = Path.Combine(Path.GetTempPath(), "song-loudness-" + Guid.NewGuid().ToString("N"));
		try
		{
			Directory.CreateDirectory(root);
			GainMath(Check);
			Roles(Check);
			Reference(Check, root);
			Cache(Check, root);
			Measure(Check);
			Session(Check, root);
			string save = Path.Combine(root, "save");
			string cachePath = SongLoudness.CacheFile(save);
			Check(cachePath != null && cachePath.IndexOf("Terrasmash", StringComparison.OrdinalIgnoreCase) >= 0, "cache sits under Terrasmash");
			Check(cachePath != null && cachePath.EndsWith("song-loudness.txt", StringComparison.OrdinalIgnoreCase), "cache file name");
			Check(string.Equals(cachePath, Path.Combine(save, "Terrasmash", "song-loudness.txt"), StringComparison.OrdinalIgnoreCase), "cache is the tModLoader save folder");
			Check(SongLoudness.CacheFile(null) == null && SongLoudness.CacheFile("  ") == null, "cache needs a save folder");
			bool cacheThrew = false;
			try { SongLoudness.CacheFile("\0"); }
			catch (Exception) { cacheThrew = true; }
			Check(!cacheThrew, "cache path does not throw");
			Check(SongLoudness.WindowSeconds >= 60, "the measure window is long");
			Check(SongLoudnessSession.WorkerPriority < ThreadPriority.Normal, "premeasure is low priority");
		}
		finally
		{
			try { if (Directory.Exists(root)) Directory.Delete(root, true); }
			catch (Exception) { }
		}

		Console.WriteLine("SONG LOUDNESS TESTS: " + (checks - failed) + "/" + checks);
		return failed == 0 ? 0 : 1;
	}

	static void GainMath(Action<bool, string> Check)
	{
		var half = new short[] { 16384, 16384, 16384, 16384 };
		Check(Math.Abs(SongLoudness.Rms(half) - 0.5d) < 1e-9, "half-scale rms");
		Check(SongLoudness.Rms(null) == 0d, "null pcm");
		Check(SongLoudness.Rms(new short[0]) == 0d, "empty pcm");
		Check(SongLoudness.Gain(0.3d, 0.3d, SongLoudness.MinGain) == 1f, "equal loudness");
		Check(Math.Abs(SongLoudness.Gain(1d, 4d, SongLoudness.MinGain) - 0.25f) < 1e-6f, "four times louder");
		Check(SongLoudness.Gain(2d, 1d, SongLoudness.MinGain) == 1f, "no boost");
		Check(SongLoudness.Gain(0.001d, 1d, SongLoudness.MinGain) == SongLoudness.MinGain, "floor");
		Check(SongLoudness.Gain(0d, 1d, SongLoudness.MinGain) == 1f, "silent reference");
		Check(SongLoudness.Gain(1d, 0d, SongLoudness.MinGain) == 1f, "silent song");
		Check(SongLoudness.Gain(double.NaN, 1d, SongLoudness.MinGain) == 1f, "nan reference");
		Check(SongLoudness.Gain(1d, double.PositiveInfinity, SongLoudness.MinGain) == 1f, "infinite song");
		Check(SongLoudness.Gain(-1d, 1d, SongLoudness.MinGain) == 1f, "negative reading");
		Check(Math.Abs(SongLoudness.WithSlider(0.8f, 0.5f) - 0.4f) < 1e-6f, "slider times loudness");
		Check(Math.Abs(SongLoudness.WithSlider(0.8f, 1f) - 0.8f) < 1e-6f, "loudness 1 keeps the slider");
		Check(SongLoudness.WithSlider(0.8f, 0.5f) <= 0.8f + 1e-6f, "never louder than the slider");
		float played = SongLoudness.WithSlider(0.8f, 0.5f) * 0.25f;
		Check(Math.Abs(played - 0.1f) < 1e-6f, "global volume still multiplies");
		Check(SongLoudness.Apply("sp_end.hps", "menu01.hps", 0.8d, 0.2d) == 1f, "a quieter stage song stays at 1");
		Check(Math.Abs(SongLoudness.Apply("sp_end.hps", "menu01.hps", 1d, 4d) - 0.25f) < 1e-6f, "final destination attenuated");
		Check(SongLoudness.Apply(@"C:\disc\menu01.hps", "menu01.hps", 0.2d, 1d) == 1f, "menu gain stays 1");
		Check(SongLoudness.Apply("ff_mario.hps", "menu01.hps", 0.2d, 1d) == 1f, "fanfare gain stays 1");
	}

	static void Roles(Action<bool, string> Check)
	{
		Check(!SongLoudness.Attenuates("menu01.hps", "menu01.hps"), "menu01 is not attenuated");
		Check(!SongLoudness.Attenuates("MENU3.HPS", "menu01.hps"), "menu3 is not attenuated");
		Check(!SongLoudness.Attenuates("ff_mario.hps", "menu01.hps"), "ff_mario is a fanfare");
		Check(!SongLoudness.Attenuates("FF_Link.hps", "menu01.hps"), "fanfare prefix ignores case");
		Check(SongLoudness.Attenuates("sp_end.hps", "menu01.hps"), "final destination is a stage song");
		Check(SongLoudness.Attenuates("castle.hps", "menu01.hps"), "castle is a stage song");
		Check(SongLoudness.Attenuates("bossrush-extra.hps", "menu01.hps"), "an unknown fight file is attenuated");
		Check(!SongLoudness.Attenuates("custom_menu.hps", "custom_menu.hps"), "the configured menu file stays at 1");
		Check(SongLoudness.Attenuates("sp_end.hps", "custom_menu.hps"), "a stage song still attenuates against a custom menu");
		Check(!SongLoudness.Attenuates("", "menu01.hps"), "empty name");
		Check(!SongLoudness.Attenuates(null, "menu01.hps"), "null name");
	}

	static void Reference(Action<bool, string> Check, string root)
	{
		string converted = Path.Combine(root, "converted");
		string disc = Path.Combine(root, "disc");
		Directory.CreateDirectory(converted);
		Directory.CreateDirectory(disc);
		File.WriteAllBytes(Path.Combine(converted, "other.hps"), new byte[] { 1 });
		File.WriteAllBytes(Path.Combine(disc, "menu01.hps"), new byte[] { 1 });
		File.WriteAllBytes(Path.Combine(disc, "other.hps"), new byte[] { 1 });

		string picked = SongLoudness.ReferencePath("other.hps", converted, disc);
		Check(string.Equals(picked, Path.Combine(converted, "other.hps"), StringComparison.OrdinalIgnoreCase), "converted folder wins");
		string fallback = SongLoudness.ReferencePath("menu01.hps", converted, disc);
		Check(string.Equals(fallback, Path.Combine(disc, "menu01.hps"), StringComparison.OrdinalIgnoreCase), "melee files dir is the fallback");
		string blank = SongLoudness.ReferencePath("  ", converted, disc);
		Check(string.Equals(blank, Path.Combine(disc, "menu01.hps"), StringComparison.OrdinalIgnoreCase), "blank config is menu01");
		string missing = SongLoudness.ReferencePath("nope.hps", converted, disc);
		Check(missing == null, "a missing configured song is not swapped for menu01");
		bool threw = false;
		try { Check(SongLoudness.ReferencePath(null, null, null) == null, "no folders"); }
		catch (Exception) { threw = true; }
		Check(!threw, "reference choice does not throw");
	}

	static void Cache(Action<bool, string> Check, string root)
	{
		string path = Path.Combine(root, "sp_end.hps");
		var cache = new SongLoudnessCache();
		cache.Put(path, 10, 99, 0.2d, 5);
		double rms;
		Check(cache.TryGet(path, 10, 99, out rms) && Math.Abs(rms - 0.2d) < 1e-12, "cache hit");
		Check(!cache.TryGet(path, 11, 99, out rms), "a different length misses");
		Check(!cache.TryGet(path, 10, 100, out rms), "a different write time misses");

		string file = Path.Combine(root, "song-loudness.txt");
		Check(cache.Save(file) == null, "cache save");
		string body = File.ReadAllText(file);
		File.WriteAllText(file, "this is not a reading\n" + body);
		var loaded = new SongLoudnessCache();
		string loadErr = loaded.Load(file);
		Check(loadErr != null && loadErr.IndexOf("ignored", StringComparison.Ordinal) >= 0, "a bad line is reported");
		Check(loaded.TryGet(path, 10, 99, out rms) && Math.Abs(rms - 0.2d) < 1e-12, "the good line is kept");
		Check(File.ReadAllText(file).IndexOf("this is not a reading", StringComparison.Ordinal) < 0, "a corrupt line is rewritten out");
		string corrupt = Path.Combine(root, "corrupt-cache.txt");
		File.WriteAllText(corrupt, "@@@not-a-cache@@@");
		var ignored = new SongLoudnessCache();
		string corruptErr = ignored.Load(corrupt);
		Check(corruptErr != null && corruptErr.IndexOf("ignored", StringComparison.Ordinal) >= 0, "a corrupt cache is ignored");
		Check(!ignored.TryGet(path, 10, 99, out rms), "a corrupt cache gives no reading");
		Check(File.ReadAllText(corrupt).IndexOf("@@@", StringComparison.Ordinal) < 0, "a corrupt cache is rewritten");
		Check(new SongLoudnessCache().Load(corrupt) == null, "the rewritten cache loads");
		Check(new SongLoudnessCache().Load(Path.Combine(root, "absent-cache.txt")) == null, "a missing cache is empty");
		bool threw = false;
		try { new SongLoudnessCache().Load("\0"); }
		catch (Exception) { threw = true; }
		Check(!threw, "an unreadable cache does not throw");
	}

	static void Measure(Action<bool, string> Check)
	{
		byte[] quiet = Tone(0);
		byte[] loud = Tone(1);
		var quietStream = new HpsStream(quiet);
		var pcm = new short[32];
		int n = quietStream.Read(pcm, 0, 32, false);
		Check(n == 14, "one frame is 14 samples");
		Check(pcm[0] == 7 && pcm[13] == 7, "scale 1 decodes nibble 7 to 7");
		var loudStream = new HpsStream(loud);
		var loudPcm = new short[32];
		int n2 = loudStream.Read(loudPcm, 0, 32, false);
		Check(n2 == 14 && loudPcm[0] == 14, "scale 2 decodes nibble 7 to 14");

		SongLoudness.Reading rq = SongLoudness.Measure(quiet);
		SongLoudness.Reading rl = SongLoudness.Measure(loud);
		Check(rq.Ok && rl.Ok, "both tones measure");
		Check(rq.Samples == 14 && rl.Samples == 14, "measured sample count");
		Check(Math.Abs(rq.Rms - (7d / 32768d)) < 1e-12, "quiet rms");
		Check(Math.Abs(rl.Rms - (14d / 32768d)) < 1e-12, "loud rms");
		Check(Math.Abs(SongLoudness.Gain(rq.Rms, rl.Rms, SongLoudness.MinGain) - 0.5f) < 1e-6f, "measured gain is one half");
		Check(!SongLoudness.Measure(null).Ok, "null bytes");
		Check(!SongLoudness.Measure(new byte[] { 1, 2, 3 }).Ok, "short bytes");
		bool threw = false;
		try { SongLoudness.Measure(new byte[] { 1, 2, 3 }); }
		catch (Exception) { threw = true; }
		Check(!threw, "a bad file does not throw");
	}

	static void Session(Action<bool, string> Check, string root)
	{
		string song = Path.Combine(root, "castle.hps");
		string menu = Path.Combine(root, "ref-menu.hps");
		var fading = new SongLoudnessSession();
		float start = fading.FadeFrame(song, "menu01.hps");
		Check(Math.Abs(start - 1f) < 1e-5f, "unmeasured starts at 1");
		fading.Adopt(menu, 0.25d);
		fading.Adopt(song, 0.5d);
		fading.Reference(menu);
		float step = fading.FadeFrame(song, "menu01.hps");
		Check(Math.Abs(step - (1f - SongLoudness.FadePerFrame)) < 1e-5f, "one fade step toward the measurement");
		bool bounded = true;
		float g = step;
		for (int i = 0; i < 80; i++)
		{
			g = fading.FadeFrame(song, "menu01.hps");
			if (g > 1f + 1e-4f || g < 0.5f - 1e-4f)
				bounded = false;
		}
		Check(bounded, "the fade stays between the measurement and 1");
		Check(Math.Abs(g - 0.5f) < 1e-3f, "the fade arrives");
		float stay = fading.FadeFrame(song, "menu01.hps");
		Check(Math.Abs(stay - g) < 1e-5f, "the fade holds");

		var ready = new SongLoudnessSession();
		ready.Adopt(menu, 0.25d);
		ready.Adopt(song, 0.5d);
		ready.Reference(menu);
		Check(Math.Abs(ready.FadeFrame(song, "menu01.hps") - 0.5f) < 1e-4f, "a ready reading plays at once");
		ready.ClearReadings();
		Check(Math.Abs(ready.FadeFrame(song, "menu01.hps") - 0.5f) < 1e-4f, "the previous gain is held");
		string menuSong = Path.Combine(root, "menu01.hps");
		Check(Math.Abs(ready.FadeFrame(menuSong, "menu01.hps") - 1f) < 1e-5f, "menu playback stays at 1");
		string fan = Path.Combine(root, "ff_mario.hps");
		var fanSession = new SongLoudnessSession();
		fanSession.Adopt(menu, 0.01d);
		fanSession.Adopt(fan, 1d);
		fanSession.Reference(menu);
		Check(Math.Abs(fanSession.FadeFrame(fan, "menu01.hps") - 1f) < 1e-5f, "a fanfare is not attenuated");

		var logs = new List<string>();
		var missingSession = new SongLoudnessSession();
		missingSession.Use(null, logs.Add);
		string missing = Path.Combine(root, "gone.hps");
		missingSession.Consider(missing);
		missingSession.Flush();
		Check(logs.Count == 1, "a missing file logs once");
		Check(logs[0].IndexOf("gain 1", StringComparison.Ordinal) >= 0, "the log says gain 1");
		missingSession.Consider(missing);
		missingSession.Flush();
		Check(logs.Count == 1, "a missing file is not logged again");
		Check(Math.Abs(missingSession.FadeFrame(missing, "menu01.hps") - 1f) < 1e-5f, "a missing file plays at 1");
		bool threw = false;
		try { missingSession.Consider(missing); }
		catch (Exception) { threw = true; }
		Check(!threw, "consider does not throw");

		string junk = Path.Combine(root, "junk.hps");
		File.WriteAllBytes(junk, new byte[] { 1, 2, 3, 4 });
		int before = logs.Count;
		missingSession.Consider(junk);
		missingSession.Flush();
		Check(logs.Count == before + 1, "a damaged file logs once");

		string quietPath = Path.Combine(root, "files", "menu01.hps");
		string loudPath = Path.Combine(root, "files", "sp_end.hps");
		Directory.CreateDirectory(Path.GetDirectoryName(quietPath));
		File.WriteAllBytes(quietPath, Tone(0));
		File.WriteAllBytes(loudPath, Tone(1));
		string disk = Path.Combine(root, "files", "cache.txt");
		var first = new SongLoudnessSession();
		first.Use(disk, logs.Add);
		first.Consider(quietPath);
		first.Consider(loudPath);
		first.Reference(quietPath);
		Check(Math.Abs(first.FadeFrame(loudPath, "menu01.hps") - 0.5f) < 1e-4f, "a measured fight song is half the menu");

		var second = new SongLoudnessSession();
		second.Use(disk, logs.Add);
		second.Reference(quietPath);
		Check(Math.Abs(second.FadeFrame(loudPath, "menu01.hps") - 0.5f) < 1e-4f, "the disk cache is the previous gain");

		File.AppendAllText(loudPath, "x");
		var third = new SongLoudnessSession();
		third.Use(disk, logs.Add);
		third.Reference(quietPath);
		Check(Math.Abs(third.FadeFrame(loudPath, "menu01.hps") - 1f) < 1e-4f, "a replaced file is not the cached reading");

		ChangedFile(Check, root, quietPath, logs);
		Queue(Check, root);
	}

	/// <summary>Same write time, different size, quieter samples: the old reading misses and the file is measured again.</summary>
	static void ChangedFile(Action<bool, string> Check, string root, string menu, List<string> logs)
	{
		string song = Path.Combine(root, "again.hps");
		File.WriteAllBytes(song, Tone(1));
		long oldLength = new FileInfo(song).Length;
		SongLoudness.Reading loud = SongLoudness.Measure(Tone(1));
		SongLoudness.Reading quiet = SongLoudness.Measure(Tone(0));
		Check(loud.Ok && quiet.Ok && loud.Rms > quiet.Rms, "the replaced song was louder than the menu");
		byte[] quietTone = Tone(0);
		var bigger = new byte[quietTone.Length + 1];
		Buffer.BlockCopy(quietTone, 0, bigger, 0, quietTone.Length);
		File.WriteAllBytes(song, bigger);
		long ticks = new FileInfo(song).LastWriteTimeUtc.Ticks;
		Check(new FileInfo(song).Length != oldLength, "the replaced song is a different size");
		string cacheFile = Path.Combine(root, "again-cache.txt");
		var seeded = new SongLoudnessCache();
		seeded.Put(song, oldLength, ticks, loud.Rms, loud.Samples);
		Check(seeded.Save(cacheFile) == null, "the old reading is stored under the previous size");
		var again = new SongLoudnessSession();
		again.BackgroundWorkers = false;
		again.Use(cacheFile, logs.Add);
		again.Adopt(menu, quiet.Rms);
		again.Reference(menu);
		again.Request(song);
		Check(again.Pending == 1, "a changed file is queued for measure");
		Check(!again.HasReading(song), "a changed file is not served from the old reading");
		Check(again.MeasureNext(), "a changed file is measured");
		Check(Math.Abs(again.FadeFrame(song, "menu01.hps") - 1f) < 1e-4f, "a changed file is measured again");
	}

	static void Queue(Action<bool, string> Check, string root)
	{
		string menu = Path.Combine(root, "queue", "menu01.hps");
		string backlog = Path.Combine(root, "queue", "castle.hps");
		string next = Path.Combine(root, "queue", "sp_end.hps");
		Directory.CreateDirectory(Path.GetDirectoryName(menu));
		File.WriteAllBytes(menu, Tone(0));
		File.WriteAllBytes(backlog, Tone(0));
		File.WriteAllBytes(next, Tone(1));

		var session = new SongLoudnessSession();
		session.BackgroundWorkers = false;
		session.Premeasure(new[] { menu, backlog, next }, false);
		Check(session.Pending == 3, "premeasure queues every song");
		Check(!session.HasReading(menu) && !session.HasReading(backlog) && !session.HasReading(next), "premeasure does not measure on the caller");
		Check(session.MeasureNext(), "one queued song is measured");
		Check(session.Pending == 2, "the queue continues one at a time");
		Check(session.HasReading(menu), "the first queued song was the menu");
		Check(!session.HasReading(backlog) && !session.HasReading(next), "the other songs wait");
		session.Request(next);
		Check(session.MeasureNext(), "a song that starts is taken next");
		Check(session.HasReading(next), "the song that starts is measured before the backlog");
		Check(!session.HasReading(backlog), "the backlog stays queued");

		var play = new SongLoudnessSession();
		play.BackgroundWorkers = false;
		play.Reference(menu);
		float start = play.FadeFrame(next, "menu01.hps");
		Check(Math.Abs(start - 1f) < 1e-5f, "a queued song still starts at 1");
		play.Premeasure(new[] { menu, next }, false);
		play.MeasureNext();
		play.MeasureNext();
		float step = play.FadeFrame(next, "menu01.hps");
		Check(Math.Abs(step - (1f - SongLoudness.FadePerFrame)) < 1e-5f, "a queued song still fades to the measurement");

		var stop = new SongLoudnessSession();
		stop.BackgroundWorkers = false;
		stop.Premeasure(new[] { menu, backlog }, false);
		bool threw = false;
		try { stop.Stop(); stop.Stop(); }
		catch (Exception) { threw = true; }
		Check(!threw, "unload does not throw");
		Check(stop.Pending == 0, "unload cancels the queue");
		Check(!stop.MeasureNext(), "unload does not measure");

		bool measureThrew = false;
		SongLoudness.Reading cancelled = default;
		try { cancelled = SongLoudness.Measure(Tone(1), () => false); }
		catch (Exception) { measureThrew = true; }
		Check(!measureThrew && !cancelled.Ok, "a cancelled measure does not throw");
		SongLoudness.Reading cancelledEarly = SongLoudness.Measure(new byte[] { 1, 2, 3 }, () => false);
		Check(cancelledEarly.Error == "cancelled", "cancel is checked before the decoder");

		var live = new SongLoudnessSession();
		bool liveThrew = false;
		bool enteredOk = false;
		using (var entered = new ManualResetEventSlim(false))
		{
			int holds = 0;
			live.WaitBetweenChunks = () =>
			{
				if (Interlocked.Increment(ref holds) != 1)
					return;
				entered.Set();
				// The file is open here. Stay until Stop has returned if it forgot to join.
				Thread.Sleep(500);
			};
			try
			{
				live.Premeasure(new[] { menu }, true);
				enteredOk = entered.Wait(TimeSpan.FromSeconds(2));
				live.Stop();
			}
			catch (Exception) { liveThrew = true; }
		}
		Check(!liveThrew, "a background premeasure stops cleanly");
		Check(enteredOk, "the worker reached a chunk");
		Check(SongLoudnessSession.LiveNamed(SongLoudnessSession.WorkerName) == 0, "unload joins the song-loudness thread");
		Check(SongLoudnessSession.WorkerJoinTimeoutMs > 0 && SongLoudnessSession.WorkerJoinTimeoutMs <= 5000, "unload joins within a short timeout");
		bool released = false;
		try
		{
			using (new FileStream(menu, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
				released = true;
		}
		catch (Exception) { released = false; }
		Check(released, "unload releases the song file");

		bool fresh = false;
		try
		{
			live.ClearReadings();
			live.Premeasure(new[] { menu }, true);
			for (int i = 0; i < 300 && !live.HasReading(menu); i++)
				Thread.Sleep(10);
			fresh = live.HasReading(menu);
			live.Stop();
		}
		catch (Exception) { fresh = false; }
		Check(fresh, "a reload starts a fresh worker");
		Check(SongLoudnessSession.LiveNamed(SongLoudnessSession.WorkerName) == 0, "the fresh worker is joined too");
	}

	/// <summary>One mono frame, nibble 7, predictor 0, scale 2^<paramref name="scaleExp"/>. Samples are 7 * scale.</summary>
	static byte[] Tone(int scaleExp)
	{
		var d = new byte[0xA8];
		d[0] = 0x20;
		d[1] = (byte)'H';
		d[2] = (byte)'A';
		d[3] = (byte)'L';
		d[4] = (byte)'P';
		d[5] = (byte)'S';
		d[6] = (byte)'T';
		Be(d, 0x08, 32000);
		Be(d, 0x0C, 1);
		Be(d, 0x80, 8);
		Be(d, 0x84, 15);
		Be(d, 0x88, -1);
		d[0xA0] = (byte)(scaleExp & 0xF);
		for (int i = 0; i < 7; i++)
			d[0xA1 + i] = 0x77;
		return d;
	}

	static void Be(byte[] d, int o, int v)
	{
		d[o] = (byte)(v >> 24);
		d[o + 1] = (byte)(v >> 16);
		d[o + 2] = (byte)(v >> 8);
		d[o + 3] = (byte)v;
	}
}
