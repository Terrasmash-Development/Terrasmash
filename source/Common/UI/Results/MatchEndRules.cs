// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.UI.Results
{
	/// <summary>Which status sign ends the match: the index of the element in IfAll's ScInfCnt_scene_models (if_2F6E.c).</summary>
	public enum MatchEndSign
	{
		/// <summary>"TIME!": element 0, played on OUTCOME_TIMEOUT (ifStatus_802F7034).</summary>
		Time = 0,
		/// <summary>"GAME!": element 5, every other VS outcome.</summary>
		Game = 5,
	}

	/// <summary>
	/// Melee's match end as numbers (docs/TERRASMASH_MODES.md, "Final de partida como Melee"), read in the decomp (melee-pc,
	/// src/melee): gmvs.c fn_8016CFE0 / fn_8016D634 / gm_GetMatchOutcome, if_2F6E.c / if_2F72.c (the status signs), gmscene.c
	/// (the pause masks), gmstamina.c (the Stamina slow motion), gmresult.c / gmresultplayer.c / gm_1798.c (the results scene).
	/// Terraria-free: the synthetic tests compile it as-is.
	/// </summary>
	public static class MatchEndTiming
	{
		/// <summary>The sign plays its sound when its joint animation reaches this frame (ifStatus_803F9628[0] and [5].x10 = 8,
		/// tested in fn_802F7288).</summary>
		public const int SignVoiceFrame = 8;

		/// <summary>"GAME!" (ifStatus_803F9628[5].xC) and "TIME!" ([0].xC): the announcer.</summary>
		public const int GameVoice = 0x7C855, TimeVoice = 0x7C860;

		/// <summary>StartMeleeRules.xD for VS (gm_SetupRulesDefaults: 110): the frames fn_8016D634 waits after the end.</summary>
		public const int SceneHoldFrames = 110;

		/// <summary>
		/// Ticks the frozen match with its sign stays on screen, the end frame included. The end frame E runs fn_8016C7F0 and
		/// ifStatus_802F7034 and sets pause flag 4 (gmscene.c gm_803DA888[4] = 0x800FFA: the fighters' procs 1/4/5/9, items and
		/// effects stop; the sign's own proc, priority 0, runs); fn_8016D634 returns while unk_30++ &lt;= xD (E+1..E+111), sets
		/// unk_0 = 3 at E+112, and gm_801A4B60 ends the scene at E+113. So E..E+113 = xD + 4 = 114 ticks.
		/// </summary>
		public const int SignTicks = SceneHoldFrames + 4;

		/// <summary>gmstamina.c gm_801B97C4 / fn_801B96E8: an elimination sets the game speed to 0.4 (gm_SetGameSpeed: one game
		/// frame every 1 / (60 x 0.4) s) until that slot's counter, 1 at the elimination and +1 per game frame, reaches 100.</summary>
		public const float StaminaSlowMoSpeed = 0.4f;
		public const int StaminaSlowMoCounterEnd = 100;

		/// <summary>fn_801B96E8: with one fighter (or team) left, done_counter counts the game frames; above 100 the match ends.</summary>
		public const int StaminaDoneFrames = 100;

		// ---------------------------------------------------------------- the results scene (gmresultplayer.c fn_80179350, x8 = its frame)

		/// <summary>x8 == 2: 0xC355 and 0x144 (a match that was not cancelled).</summary>
		public const int ResultsJingleFrame = 2;
		public const int ResultsJingle = 0xC355, ResultsJingle2 = 0x144;

		/// <summary>x8 == 0x9A: fn_80168E54, the winner's name (gm_80168C5C).</summary>
		public const int WinnerNameFrame = 0x9A;

		/// <summary>x8 == 0xA0: fn_801791E4 is true and the panels come (fn_80178BB4).</summary>
		public const int PanelsFrame = 0xA0;

		/// <summary>x8 == 0xA2: 0xB5.</summary>
		public const int PanelSfxFrame = 0xA2;
		public const int PanelSfx = 0xB5;

		/// <summary>x1 == 1: the panels' animation; at its frame 10 the placings show (fn_80177748), at 40 the panels wait (x1 = 2).</summary>
		public const int PanelPlacingsFrame = 10, PanelIntroFrames = 40;

		/// <summary>x1 == 3 (fn_80178050): the pages become live when the panel animation passes frame 50.</summary>
		public const int PanelLiveFrame = 50;

		/// <summary>x1 == 4: x3 frames before gm_801A4B60 (0x0A with a human in the standings, 0x14 without).</summary>
		public const int ExitDelayHuman = 0x0A, ExitDelayNoHuman = 0x14;

		/// <summary>fn_80177DD0: a CPU's panel turns its pages by itself (page 0 after 180 frames, page 1 after 1000).</summary>
		public const int CpuPage0Frames = 180, CpuPage1Frames = 1000;

		/// <summary>The announcer says the winner's name (gm_80168C5C, by CharacterKind); -1 when none.</summary>
		public static int NameVoice(int charKind) => charKind switch
		{
			0 => 0x7C830, 1 => 0x7C831, 2 => 0x7C835, 3 => 0x7C83A, 4 => 0x7C83F, 5 => 0x7C840, 6 => 0x7C842, 7 => 0x7C844,
			8 => 0x7C845, 9 => 0x7C846, 10 => 0x7C848, 11 => 0x7C84A, 12 => 0x7C84B, 13 => 0x7C84D, 14 => 0x7C83B,
			15 => 0x7C83D, 16 => 0x7C84E, 17 => 0x7C84F, 18 => 0x7C851, 19 => 0x7C850, 20 => 0x7C834, 21 => 0x7C843,
			22 => 0x7C832, 23 => 0x7C83C, 24 => 0x7C84C, 25 => 0x7C836,
			_ => -1,
		};

		/// <summary>The winner's victory fanfare (gm_1601.c ckind_victory_themes -> lbaudio_ax.c hps file table): the .hps of the
		/// user's disc; null when none.</summary>
		public static string VictoryTheme(int charKind) => charKind switch
		{
			0 => "ff_fzero.hps", 1 => "ff_dk.hps", 2 => "ff_fox.hps", 3 => "ff_flat.hps", 4 => "ff_kirby.hps",
			5 => "ff_mario.hps", 6 => "ff_link.hps", 7 => "ff_mario.hps", 8 => "ff_mario.hps", 9 => "ff_emb.hps",
			10 => "ff_poke.hps", 11 => "ff_nes.hps", 12 => "ff_mario.hps", 13 => "ff_poke.hps", 14 => "ff_ice.hps",
			15 => "ff_poke.hps", 16 => "ff_samus.hps", 17 => "ff_yoshi.hps", 18 => "ff_link.hps", 19 => "ff_link.hps",
			20 => "ff_fox.hps", 21 => "ff_link.hps", 22 => "ff_mario.hps", 23 => "ff_emb.hps", 24 => "ff_poke.hps",
			25 => "ff_link.hps",
			_ => null,
		};

		/// <summary>
		/// The victory pose variant of a slot (gm_1798.c fn_8017A67C): a winner holding B gets 0 (Win1), Y 1 (Win2), X 2 (Win3),
		/// else HSD_Randi(3); every other player 4 (the loser's clap). <paramref name="random3"/> is the 0..2 roll.
		/// </summary>
		public static int VictoryVariant(bool winner, bool holdB, bool holdY, bool holdX, int random3)
		{
			if (!winner)
				return 4;
			if (holdB)
				return 0;
			if (holdY)
				return 1;
			if (holdX)
				return 2;
			return Math.Clamp(random3, 0, 2);
		}
	}

	/// <summary>
	/// Melee's match timer (gmvs.c): the start values (1707-1726: counting down, timer_seconds = time_limit and unk_2C = 0x3B),
	/// fn_8016CD98's count (one per game frame once hud_enabled is set by the GO sign's end, fn_8016B784), and
	/// gm_GetMatchOutcome's time-out test (timer_seconds == 0 and unk_2C == 0x3B), made at the START of a frame, before the
	/// count. With a limit of T seconds the match ends after exactly 60·T counted frames, the frame its display reads 0:00.00.
	/// Terraria-free.
	/// </summary>
	public sealed class MeleeMatchTimer
	{
		public bool Enabled { get; private set; }
		public uint Seconds { get; private set; }
		public int Unk2C { get; private set; }

		/// <summary>Frames counted since <see cref="Start"/>.</summary>
		public int Counted { get; private set; }

		/// <summary>The limit it was started with (seconds).</summary>
		public int Limit { get; private set; }

		public void Start(int limitSeconds)
		{
			Enabled = limitSeconds > 0;
			Limit = Math.Max(0, limitSeconds);
			Seconds = Enabled ? (uint)limitSeconds : 0u;
			Unk2C = 0x3B;
			Counted = 0;
		}

		public void Stop()
		{
			Enabled = false;
			Counted = 0;
		}

		/// <summary>gm_GetMatchOutcome's OUTCOME_TIMEOUT test for a timer counting down.</summary>
		public bool TimeUp => Enabled && Seconds == 0 && Unk2C == 0x3B;

		/// <summary>fn_8016CD98's timer part: one game frame.</summary>
		public void Count()
		{
			if (!Enabled)
				return;
			Counted++;
			if (++Unk2C >= 60)
			{
				Unk2C = 0;
				if (Seconds != 0)
					Seconds--;
			}
		}

		/// <summary>Frames left until <see cref="TimeUp"/> (0 when up or off).</summary>
		public int FramesLeft => !Enabled || TimeUp ? 0 : Math.Max(0, Limit * 60 - Counted);
	}

	/// <summary>One player of the match as the results need it (gm_80166378's player_standings).</summary>
	public sealed class ResultPlayer
	{
		public const int Slots = 4;

		/// <summary>pkind != 3 (Gm_PKind_NA).</summary>
		public bool Present;
		public bool Human;
		/// <summary>The port (0..3: colour, P1..P4) and the engine slot.</summary>
		public int Port, Slot;
		public int CharKind = -1, Costume;
		public int Stocks;
		/// <summary>Player_GetMatchFrameCount: the game frame (from GO) the player was eliminated, or -1 (still in).</summary>
		public int ElimFrame = -1;
		/// <summary>kos_by_player: KOs of this player ON each slot (the slot's own = its self-destructs in the KO table).</summary>
		public readonly int[] Kills = new int[Slots];
		public int Falls, SelfDestructs;
		/// <summary>Player_GetRemainingHP (stamina) and the integer percent.</summary>
		public int HpLeft, Percent;
		/// <summary>pl_ stale-move table: damage given (xC6C), taken (xC60), peak damage (xC64), recovered (xC68). -1 = unknown.</summary>
		public int DamageGiven = -1, DamageTaken = -1, PeakDamage = -1, DamageRecovered = -1;
		/// <summary>True when Kills / Falls / SelfDestructs come from the engine's own counters (else the host counted what it saw).</summary>
		public bool EngineStats;
		public int Team;

		// computed (Standings.Compute)
		public int Score, TieBreak, Rank, Place;
		/// <summary>gm_80166378's x20 and x24: KOs on the others, and falls with the self-destructs.</summary>
		public int TotalKOs, TotalFalls;

		public bool Winner => Present && Rank == 0;
	}

	/// <summary>
	/// Melee's placings (gm_1601.c), ported as-is: gm_80166378 sums the KO table (x20 = KOs on the others, x24 = falls plus
	/// the self-destructs in it), fn_8016588C is the score (Stamina: the elimination time, survivors last; stock: the stocks
	/// left, else the elimination time; time: KOs - falls + SDs x SD penalty), fn_801656A8 the tie break (more KOs than,
	/// fewer falls than, then the lower slot), fn_80165AC0 the rank (is_big_loser: players with a higher score; 0 = a winner)
	/// and fn_80165D60 the place (is_small_loser: the rank broken by the tie break, 0 = first). TeamStandings then aggregates
	/// team scores. Terraria-free.
	/// </summary>
	public static class Standings
	{
		public enum Rules
		{
			/// <summary>match_kind 0: a time match (the score is KOs - falls).</summary>
			Time = 0,
			/// <summary>match_kind 1: a stock match.</summary>
			Stock = 1,
			/// <summary>GM_STAMINA_VS.</summary>
			Stamina = 2,
		}

		/// <summary>The SD penalty of Melee's default rules (gm_80167BC8: option 0 -> sd_penalty -1).</summary>
		public const int DefaultSdPenalty = -1;

		private const int Lim = (1 << 24) - 1;

		private static int Clamp(int v) => v > Lim ? Lim : v < -Lim ? -Lim : v;

		/// <summary>fn_8016588C's elimination time: frames / 60 + 0xFF000001 (seconds, far below any stock count).</summary>
		public static int ElimScore(int frames) => Clamp(frames / 60 + unchecked((int)0xFF000001));

		/// <param name="endFrame">gm_GetFrameCount at the end: the frame count of a player still in (Player_GetMatchFrameCount -1).</param>
		public static void Compute(ResultPlayer[] p, Rules rules, int endFrame, int sdPenalty = DefaultSdPenalty, bool teams = false)
		{
			if (p == null)
				return;
			int n = p.Length;
			for (int i = 0; i < n; i++)
			{
				ResultPlayer a = p[i];
				a.TotalKOs = 0;
				a.TotalFalls = a.Falls;
				a.Score = a.TieBreak = a.Rank = a.Place = 0;
			}
			// gm_80166378: opposing KOs count; self/team KOs add to self-destructs and falls.
			int[] sd = new int[n];
			for (int i = 0; i < n; i++)
			{
				ResultPlayer a = p[i];
				sd[i] = a.SelfDestructs;
				if (!a.Present)
					continue;
				for (int j = 0; j < n && j < ResultPlayer.Slots; j++)
				{
					if (!p[j].Present)
						continue;
					if (i != j && (!teams || a.Team != p[j].Team))
						a.TotalKOs += a.Kills[j];
					else
					{
						sd[i] += a.Kills[j];
						a.TotalFalls += a.Kills[j];
					}
				}
			}
			for (int i = 0; i < n; i++)
			{
				ResultPlayer a = p[i];
				if (!a.Present)
					continue;
				int x28 = a.ElimFrame >= 0 ? a.ElimFrame : Math.Max(0, endFrame);
				switch (rules)
				{
					case Rules.Stamina:
						a.Score = x28 != 0 ? ElimScore(x28) : Clamp(a.HpLeft);
						break;
					case Rules.Stock:
						a.Score = a.Stocks != 0 ? Clamp(a.Stocks) : ElimScore(x28);
						break;
					default:
						a.Score = Clamp(a.TotalKOs - (a.TotalFalls - sd[i]) + sd[i] * sdPenalty);
						break;
				}
				// fn_801656A8
				int gt = 0, lt = 0;
				for (int j = 0; j < n; j++)
				{
					if (!p[j].Present)
						continue;
					if (a.TotalKOs > p[j].TotalKOs)
						gt++;
					if ((uint)a.TotalFalls < (uint)p[j].TotalFalls)
						lt++;
				}
				a.TieBreak = (gt * 0x10 + lt) * 0x10 + (6 - i);
			}
			// fn_80165AC0
			for (int i = 0; i < n; i++)
			{
				if (!p[i].Present)
					continue;
				for (int j = 0; j < n; j++)
					if (p[j].Present && i != j && p[i].Score < p[j].Score)
						p[i].Rank++;
			}
			// fn_80165D60
			for (int i = 0; i < n; i++)
			{
				if (!p[i].Present)
					continue;
				p[i].Place = p[i].Rank;
				for (int j = 0; j < n; j++)
					if (p[j].Present && i != j && p[i].Rank == p[j].Rank && p[i].TieBreak < p[j].TieBreak)
						p[i].Place++;
			}
		}

		/// <summary>fn_80165418: the slot with place 0 (the last one found, as the loop keeps overwriting), 0 when none.</summary>
		public static int FirstPlace(ResultPlayer[] p)
		{
			int w = 0;
			for (int i = 0; i < p.Length && i < ResultPlayer.Slots; i++)
				if (p[i].Present && p[i].Place == 0)
					w = i;
			return w;
		}

		/// <summary>The number a panel shows (fn_80177748: the overall first gets the winner's frame, the others rank + 1).</summary>
		public static int ShownPlace(ResultPlayer a) => a.Place == 0 ? 1 : a.Rank + 1;
	}
}
