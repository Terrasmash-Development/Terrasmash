// SPDX-License-Identifier: GPL-3.0-or-later
using System.Reflection;
using MeleeTerraria.Common.Audio;

// g45-heal-tick-mod: 15 SFX-125 onsets per heal, one per frame, at most one sounding burst per player.
// Terraria-free. Suite healtick-new (run_private.py). The healtick-* controls put the old rule back and must fail here.
static class HealTickTests
{
	static int checks, failed;
	static void Check(bool ok, string name) { checks++; if (!ok) { failed++; Console.WriteLine("FAIL " + name); } }

	static int PostsUntilQuiet(int player)
	{
		int posts = 0, guard = 0;
		while (HealTickBurst.Sounding(player) && guard++ < 100)
			if (HealTickBurst.Advance(player) >= 0) posts++;
		return posts;
	}

	static void FifteenAtOneFrame()
	{
		HealTickBurst.Reset();
		Check(HealTickBurst.TryBegin(0, true), "a heal with the bank arms a burst");
		for (int frame = 0; frame < 15; frame++)
		{
			int tick = HealTickBurst.Advance(0);
			Check(tick == frame, "frame " + frame + " posts onset " + tick);
		}
		Check(HealTickBurst.TicksPerHeal == 15, "the burst is 15, not the heal amount");
		var begin = typeof(HealTickBurst).GetMethod(nameof(HealTickBurst.TryBegin));
		ParameterInfo[] args = begin.GetParameters();
		Check(args.Length == 2 && args[0].ParameterType == typeof(int) && args[1].ParameterType == typeof(bool),
			"TryBegin takes a player and the bank, not a heal amount");
	}

	static void NotProportional()
	{
		HealTickBurst.Reset();
		Check(HealTickBurst.TryBegin(0, true), "first heal");
		Check(PostsUntilQuiet(0) == 15, "a heal posts 15 onsets");
		Check(!HealTickBurst.Sounding(0), "quiet after the sample");
		Check(HealTickBurst.TryBegin(0, true), "the next heal is a new burst");
		Check(PostsUntilQuiet(0) == 15, "the next heal is also 15, whatever the heart restored");
	}

	static void DroppedWhileSounding()
	{
		HealTickBurst.Reset();
		Check(HealTickBurst.TryBegin(0, true), "burst starts");
		for (int frame = 0; frame < 4; frame++)
			Check(HealTickBurst.Advance(0) == frame, "onset " + frame + " before the second heal");
		Check(!HealTickBurst.TryBegin(0, true), "a heal during the burst is dropped");
		Check(HealTickBurst.Advance(0) == 4, "the drop does not restart the burst");
		Check(PostsUntilQuiet(0) == 10, "the original burst finishes its remaining 10 onsets");

		HealTickBurst.Reset();
		Check(HealTickBurst.TryBegin(0, true), "tail burst");
		int tail = HealTickBurst.TailFramesFor(HealTickBurst.SampleMicroseconds, HealTickBurst.VideoHz);
		Check(tail == 6 && HealTickBurst.TailFrames == tail, "the last tick rings 6 frames after its onset");
		for (int frame = 0; frame < 15; frame++)
			Check(HealTickBurst.Advance(0) == frame, "tail setup onset " + frame);
		for (int extra = 0; extra < tail; extra++)
		{
			Check(HealTickBurst.Sounding(0), "still sounding " + extra + " frames after the last onset");
			Check(!HealTickBurst.TryBegin(0, true), "a heal during the last tick is dropped");
			Check(HealTickBurst.Advance(0) == -1, "the tail posts no new onset");
		}
		Check(!HealTickBurst.Sounding(0), "quiet once the sample has ended");
		Check(HealTickBurst.TryBegin(0, true), "a heal after the sample starts again");
	}

	static void PlayersAreIndependent()
	{
		HealTickBurst.Reset();
		Check(HealTickBurst.TryBegin(0, true), "player 0 starts");
		Check(HealTickBurst.Advance(0) == 0, "player 0 onset 0");
		Check(HealTickBurst.TryBegin(1, true), "player 1 starts while player 0 is sounding");
		Check(HealTickBurst.TryBegin(2, true) && HealTickBurst.TryBegin(3, true), "players 2 and 3 start too");
		Check(!HealTickBurst.TryBegin(4, true) && !HealTickBurst.TryBegin(-1, true), "only four players");
		Check(HealTickBurst.Advance(0) == 1, "player 0 continues at onset 1");
		Check(HealTickBurst.Advance(1) == 0, "player 1 has its own onset 0");
		var heard = new List<(int Player, int Tick)>();
		HealTickBurst.AdvanceAll((player, tick) => heard.Add((player, tick)));
		Check(heard.Count == 4, "each player posts on the same frame");
		Check(heard.Count == 4 && heard[0] == (0, 2) && heard[1] == (1, 1) && heard[2] == (2, 0) && heard[3] == (3, 0),
			"the four onsets stay on their own bursts: " + string.Join(" ", heard));
		Check(HealTickBurst.VoiceTrack(0, 0) == 0x5A, "player 0 uses the heal group 0x5A");
		Check(HealTickBurst.VoiceTrack(1, 0) == 0x5C, "player 1 uses its own group");
		Check(HealTickBurst.VoiceTrack(0, 1) == 0x5B, "a sub-fighter uses the next group");
		Check(HealTickBurst.HealTrackBase != 0, "the group is not 0, so each onset cuts the previous one");
		Check(HealTickBurst.CallerVolume == 0x7F && HealTickBurst.CallerPan == 0x40 && HealTickBurst.SoundId == 125,
			"the onset is SFX 125 at the heal call's volume and pan");
	}

	static void MissingBankIsSilent()
	{
		HealTickBurst.Reset();
		HealTickBurst.ResetMissingNote();
		Check(!HealTickBurst.TryBegin(0, false), "a missing bank does not arm a burst");
		Check(!HealTickBurst.Sounding(0) && HealTickBurst.Advance(0) == -1, "a missing bank posts nothing");
		Check(HealTickBurst.NoteMissingOnce() && HealTickBurst.MissingNotes == 1, "the miss is logged once");
		Check(!HealTickBurst.TryBegin(1, false), "a second player is also silent");
		Check(!HealTickBurst.NoteMissingOnce() && HealTickBurst.MissingNotes == 1, "the log does not repeat");
		HealTickBurst.Reset();
		Check(!HealTickBurst.NoteMissingOnce() && HealTickBurst.MissingNotes == 1, "a new match does not log the miss again");
		Check(HealTickBurst.MissingLine.Contains("main.ssm") && HealTickBurst.MissingLine.Contains("No heal sound"),
			"the log names the bank and the silence");

		string root = Path.Combine(Path.GetTempPath(), "healtick-" + Guid.NewGuid().ToString("N"));
		try
		{
			Check(HealTickBurst.MainBankPath(null) == null && HealTickBurst.MainBankPath("  ") == null, "no folder, no bank");
			Check(!HealTickBurst.BankReady(null) && !HealTickBurst.BankReady(root), "a missing folder is not ready");
			string bank = HealTickBurst.MainBankPath(root);
			Check(bank == Path.Combine(root, "audio", "us", "main.ssm"), "the bank is audio/us/main.ssm");
			Directory.CreateDirectory(Path.GetDirectoryName(bank));
			Check(!HealTickBurst.BankReady(root), "the folder without main.ssm is not ready");
			File.WriteAllBytes(bank, new byte[] { 1 });
			Check(HealTickBurst.BankReady(root), "main.ssm present is ready");
		}
		finally
		{
			if (Directory.Exists(root)) Directory.Delete(root, true);
		}
	}

	static int Main()
	{
		FifteenAtOneFrame();
		NotProportional();
		DroppedWhileSounding();
		PlayersAreIndependent();
		MissingBankIsSilent();
		Console.WriteLine($"HEAL TICK TESTS {checks - failed}/{checks}, failures {failed}");
		return failed == 0 ? 0 : 1;
	}
}
