// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.UI.Results
{
	public enum ResultsPhase
	{
		Off,
		/// <summary>Stamina: the match goes on in slow motion until the game's own end (gmstamina.c fn_801B96E8).</summary>
		Ending,
		/// <summary>The frozen match with "GAME!" / "TIME!" (MatchEndTiming.SignTicks).</summary>
		Sign,
		/// <summary>The results scene (gm_Scene_Results): the winner's pose, then the panels.</summary>
		Results,
		/// <summary>Over: the caller goes back to the character screen.</summary>
		Done,
	}

	/// <summary>What happened in one tick of the flow (sounds, music, the exit).</summary>
	[Flags]
	public enum ResultsCue
	{
		None = 0,
		/// <summary>The sign appears (first frozen tick): the world stops, the music stops (fn_8016C7F0: lbAudioAx_800236DC).</summary>
		SignShown = 1,
		/// <summary>The sign's voice ("GAME!" 0x7C855 / "TIME!" 0x7C860) at its frame 8.</summary>
		SignVoice = 2,
		/// <summary>The results scene starts: the victory fanfare (lbAudioAx_80023F28(fn_80160400(winner))).</summary>
		ResultsStart = 4,
		/// <summary>x8 == 2: 0xC355 and 0x144.</summary>
		Jingle = 8,
		/// <summary>x8 == 0x9A: the winner's name.</summary>
		WinnerName = 16,
		/// <summary>x8 == 0xA0: the panels come.</summary>
		Panels = 32,
		/// <summary>x8 == 0xA2: 0xB5.</summary>
		PanelSfx = 64,
		/// <summary>A panel page or a ready changed (fn_80174380 / fn_80174338 / fn_8017435C: the menu sounds).</summary>
		PanelMove = 128,
		/// <summary>The scene ends (gm_801A4B60): back to the character screen.</summary>
		Exit = 256,
	}

	/// <summary>One tick of the players' buttons on the results screen, by port (trigger = pressed this tick).</summary>
	public struct ResultsPad
	{
		public bool Connected;
		public bool AnyTrigger, StartTrigger, ATrigger, BTrigger, RightTrigger, LeftTrigger;
		public float StickY;
		public bool HoldB, HoldX, HoldY;
	}

	/// <summary>
	/// Melee's end of a VS match as a timeline, one call per game tick (60 Hz): the sign (MatchEndTiming.SignTicks), then the
	/// results scene with gmresultplayer.c fn_80179350's frame x8 and state x1 (0 the winner's pose; 1 the panels' animation to
	/// frame 40; 2 waiting for any button of a human; 3 the pages live from the animation's frame 50: A / right next page, B /
	/// left previous, START ready (again: not ready), a CPU always ready; 4 everybody ready: x3 frames, then the exit). The
	/// results of the match (the standings) are computed once, when the sign appears. Terraria-free.
	/// </summary>
	public sealed class ResultsFlow
	{
		public const int Pages = 3;

		/// <summary>
		/// br-rounds-results: the numbers of a finished Boss Rush when this flow shows one (null = Melee's own end of match). The panels
		/// then page through these instead of the KO table, the totals and the match page.
		/// </summary>
		public BossRushSummary BossRush { get; private set; }

		/// <summary>The pages of a panel: Melee's three, or the Boss Rush run page and its boss list.</summary>
		public int PageCount => BossRush != null ? BossRush.PageCount : Pages;

		public ResultsPhase Phase { get; private set; } = ResultsPhase.Off;
		public MatchEndSign Sign { get; private set; } = MatchEndSign.Game;

		/// <summary>Ticks in the current phase (the sign's frame; the results scene's x8).</summary>
		public int Frame { get; private set; }

		/// <summary>The results scene's state x1.</summary>
		public int State { get; private set; }

		/// <summary>The panels' animation frame (0 at x8 == 0xA0).</summary>
		public int PanelFrame { get; private set; }

		public ResultPlayer[] Players { get; private set; } = Array.Empty<ResultPlayer>();
		public int Winner { get; private set; }
		public bool Draw { get; private set; }
		/// <summary>The match was played in teams (not a Boss Rush, whose players are one side): the winner is a team.</summary>
		public bool Teams { get; private set; }
		public readonly int[] Variant = { 4, 4, 4, 4 };
		public readonly int[] Page = new int[ResultPlayer.Slots];
		public readonly bool[] Ready = new bool[ResultPlayer.Slots];
		private readonly int[] _cpuPageTimer = new int[ResultPlayer.Slots];
		private int _exitDelay;

		public string Why { get; private set; }

		/// <summary>Frames the Ending phase has waited for the engine's own end.</summary>
		public int EndingFrames { get; private set; }

		/// <summary>The most the Ending phase waits for the engine (Melee: 101 game frames after the elimination).</summary>
		public const int EndingFallbackFrames = 180;

		public bool Active => Phase != ResultsPhase.Off && Phase != ResultsPhase.Done;

		/// <summary>True while the world must not move (the sign and the results).</summary>
		public bool Frozen => Phase == ResultsPhase.Sign || Phase == ResultsPhase.Results;

		public void Reset()
		{
			Phase = ResultsPhase.Off;
			Frame = State = PanelFrame = 0;
			EndingFrames = 0;
			Players = Array.Empty<ResultPlayer>();
			Why = null;
			Draw = false;
			Teams = false;
			BossRush = null;
			for (int i = 0; i < ResultPlayer.Slots; i++)
			{
				Variant[i] = 4;
				Page[i] = 0;
				Ready[i] = false;
				_cpuPageTimer[i] = 0;
			}
		}

		/// <summary>Stamina: the match goes on until the engine ends it (or <see cref="EndingFallbackFrames"/> game frames).</summary>
		public void BeginEnding(string why)
		{
			if (Active)
				return;
			Phase = ResultsPhase.Ending;
			EndingFrames = 0;
			Why = why;
		}

		/// <summary>One game frame of the Ending phase; true when the fallback says the end is now.</summary>
		public bool EndingStep() => Phase == ResultsPhase.Ending && ++EndingFrames >= EndingFallbackFrames;

		/// <summary>The match is over now: the sign comes on the next tick. <paramref name="players"/> are the standings' rows.</summary>
		public void BeginSign(MatchEndSign sign, ResultPlayer[] players, Standings.Rules rules, int endFrame, string why, Func<int> random3 = null, bool teams = false, bool settled = false, BossRushSummary bossRush = null)
		{
			if (Phase == ResultsPhase.Sign || Phase == ResultsPhase.Results)
				return;
			Sign = sign;
			Players = players ?? Array.Empty<ResultPlayer>();
			if (!settled)
			{
				Standings.Compute(Players, rules, endFrame, teams: teams);
				if (teams) TeamStandings.Compute(Players, rules);
			}
			Winner = Standings.FirstPlace(Players);
			int leaders = 0, firstTeam = -1;
			Draw = false;
			foreach (ResultPlayer p in Players)
				if (p.Present && p.Rank == 0)
				{
					if (!teams) leaders++;
					else if (firstTeam < 0) { firstTeam = p.Team; leaders = 1; }
					else if (p.Team != firstTeam) leaders = 2;
				}
			// The host starts Sudden Death for eligible ties after the sign; other ties keep DRAW.
			Draw = leaders > 1;
			// br-rounds-results: a Boss Rush has no standing between its players (they are on one side): beaten = they all win (the
			// victory poses and fanfare), lost = nobody wins (the same scene as a draw: no fanfare, no name, everybody claps)
			BossRush = bossRush;
			Teams = teams && bossRush == null;
			if (bossRush != null)
				Draw = !bossRush.Won;
			Why = why ?? Why;
			Phase = ResultsPhase.Sign;
			Frame = -1;
			State = 0;
			PanelFrame = 0;
			_exitDelay = 0;
			_live = _noHuman = false;
			for (int i = 0; i < ResultPlayer.Slots; i++)
			{
				Page[i] = 0;
				Ready[i] = false;
				_cpuPageTimer[i] = 0;
				Variant[i] = 4;
			}
			_random3 = random3;
		}

		private Func<int> _random3;

		/// <summary>One tick. <paramref name="pads"/> by port (index = the player's slot), may be null outside the results.</summary>
		public ResultsCue Step(ResultsPad[] pads)
		{
			var cue = ResultsCue.None;
			switch (Phase)
			{
				case ResultsPhase.Sign:
					if (Frame < MatchEndTiming.SignTicks - 1)
					{
						Frame++;
						if (Frame == 0)
							cue |= ResultsCue.SignShown;
						if (Frame == MatchEndTiming.SignVoiceFrame)
							cue |= ResultsCue.SignVoice;
						break;
					}
					// gm_Scene_Results_OnEnter: the poses are picked from the buttons held now (fn_8017A67C).
					Phase = ResultsPhase.Results;
					Frame = -1;
					for (int i = 0; i < Players.Length && i < ResultPlayer.Slots; i++)
					{
						ResultPlayer p = Players[i];
						if (!p.Present)
							continue;
						ResultsPad pad = pads != null && i < pads.Length ? pads[i] : default;
						int roll = _random3 != null ? _random3() : 0;
						Variant[i] = MatchEndTiming.VictoryVariant(!Draw && p.Rank == 0, p.Human && pad.HoldB, p.Human && pad.HoldY, p.Human && pad.HoldX, roll);
					}
					cue |= StepResults(pads);
					break;
				case ResultsPhase.Results:
					cue |= StepResults(pads);
					break;
			}
			return cue;
		}

		private ResultsCue StepResults(ResultsPad[] pads)
		{
			var cue = ResultsCue.None;
			Frame++;
			if (Frame == 0)
				cue |= ResultsCue.ResultsStart;
			if (Frame == MatchEndTiming.ResultsJingleFrame)
				cue |= ResultsCue.Jingle;
			if (Frame == MatchEndTiming.WinnerNameFrame)
				cue |= ResultsCue.WinnerName;
			if (Frame == MatchEndTiming.PanelSfxFrame)
				cue |= ResultsCue.PanelSfx;
			if (State < 1)
			{
				if (Frame == MatchEndTiming.PanelsFrame)
				{
					State = 1;
					PanelFrame = 0;
					cue |= ResultsCue.Panels;
				}
				return cue;
			}
			switch (State)
			{
				case 1:
					PanelFrame++;
					if (PanelFrame >= MatchEndTiming.PanelIntroFrames)
					{
						PanelFrame = MatchEndTiming.PanelIntroFrames;
						State = 2;
					}
					break;
				case 2:
					// fn_80177920: any button of a human with a controller; with none, any controller.
					bool any = false, humanPads = false, connected = false;
					for (int i = 0; i < ResultPlayer.Slots && pads != null && i < pads.Length; i++)
					{
						connected |= pads[i].Connected;
						if (i < Players.Length && Players[i].Present && Players[i].Human && pads[i].Connected)
						{
							humanPads = true;
							any |= pads[i].AnyTrigger;
						}
					}
					if (!humanPads && pads != null)
						foreach (ResultsPad p in pads)
							any |= p.Connected && p.AnyTrigger;
					if (any || !connected)
					{
						State = 3;
						cue |= ResultsCue.PanelMove;
					}
					break;
				case 3:
					cue |= StepPages(pads);
					break;
				case 4:
					if (_exitDelay > 0)
						_exitDelay--;
					else
					{
						Phase = ResultsPhase.Done;
						cue |= ResultsCue.Exit;
					}
					break;
			}
			return cue;
		}

		private bool _live;
		private bool _noHuman;

		/// <summary>True once the pages take buttons (the panel animation passed frame 50).</summary>
		public bool PagesLive => State == 3 && _live || State == 4;

		private ResultsCue StepPages(ResultsPad[] pads)
		{
			var cue = ResultsCue.None;
			if (!_live)
			{
				PanelFrame++;
				if (PanelFrame < MatchEndTiming.PanelLiveFrame)
					return cue;
				_live = true;
				_noHuman = true;
				for (int i = 0; i < Players.Length; i++)
					if (Players[i].Present && Players[i].Human)
						_noHuman = false;
				_exitDelay = _noHuman ? MatchEndTiming.ExitDelayNoHuman : MatchEndTiming.ExitDelayHuman;
				for (int i = 0; i < ResultPlayer.Slots; i++)
				{
					bool present = i < Players.Length && Players[i].Present;
					// fn_80178050 phase 1: closed slots and CPUs are ready, humans are not.
					Ready[i] = !present || !Players[i].Human;
				}
			}
			bool exit = false;
			for (int i = 0; i < ResultPlayer.Slots; i++)
			{
				bool present = i < Players.Length && Players[i].Present;
				ResultsPad pad = pads != null && i < pads.Length ? pads[i] : default;
				if (!present)
				{
					if (_noHuman && pad.Connected && pad.StartTrigger)
						exit = true;
					continue;
				}
				if (Players[i].Human)
				{
					if (!Ready[i])
					{
						if (pad.BTrigger || pad.LeftTrigger)
						{
							if (Page[i] > 0) { Page[i]--; cue |= ResultsCue.PanelMove; }
						}
						else if (pad.ATrigger || pad.RightTrigger)
						{
							if (Page[i] < PageCount - 1) { Page[i]++; cue |= ResultsCue.PanelMove; }
						}
						// fn_80178050: START, or the controller gone, makes the human ready.
						if (!pad.Connected || pad.StartTrigger)
						{
							Ready[i] = true;
							cue |= ResultsCue.PanelMove;
						}
					}
					else if (pad.StartTrigger)
					{
						Ready[i] = false;
						cue |= ResultsCue.PanelMove;
					}
				}
				else
				{
					// fn_80177DD0: a CPU's panel turns its own pages.
					_cpuPageTimer[i]++;
					if (Page[i] == 0 && _cpuPageTimer[i] > MatchEndTiming.CpuPage0Frames)
					{
						_cpuPageTimer[i] = 0;
						Page[i] = Math.Min(PageCount - 1, 1);
					}
					else if (Page[i] == 1 && _cpuPageTimer[i] > MatchEndTiming.CpuPage1Frames)
					{
						_cpuPageTimer[i] = 0;
						Page[i] = Math.Min(PageCount - 1, 2);   // br-rounds-results round 2 (review finding F): the page count of the flow, not Melee's constant
					}
					if (_noHuman && pad.Connected && pad.StartTrigger)
						exit = true;
				}
			}
			bool all = true;
			for (int i = 0; i < ResultPlayer.Slots; i++)
				all &= Ready[i];
			if (all || exit)
				State = 4;
			return cue;
		}

		/// <summary>Ends the flow at once (a world unload, the engine gone): nothing more is drawn or played.</summary>
		public void Abort(string why)
		{
			Why = why;
			Phase = ResultsPhase.Done;
		}

		/// <summary>After the exit has been handled.</summary>
		public void Finish()
		{
			Reset();
			_live = false;
			_noHuman = false;
		}
	}

	/// <summary>
	/// Melee's game speed for the host's ticks (gmvs.c gm_SetGameSpeed: a game frame every 1 / (60 x speed) s): the ticks the
	/// world runs at speed 0.4 are 2 of every 5. Stamina's slow motion (gmstamina.c gm_801B97C4 / fn_801B96E8): a new elimination
	/// sets 0.4 for the next 99 game frames (the slot's counter goes 1 -> 100 one per frame, the frame it reaches 100 sets 1.0).
	/// Terraria-free.
	/// </summary>
	public sealed class GameSpeedPacer
	{
		private double _acc;
		private readonly bool[] _out = new bool[ResultPlayer.Slots];

		/// <summary>Game frames of slow motion left (per the last elimination).</summary>
		public int SlowFramesLeft { get; private set; }

		public float Speed => SlowFramesLeft > 0 ? MatchEndTiming.StaminaSlowMoSpeed : 1f;

		public void Reset()
		{
			_acc = 0;
			SlowFramesLeft = 0;
			Array.Clear(_out, 0, _out.Length);
		}

		/// <summary>A slot was seen eliminated after a game frame (Stamina only): the slow motion (re)starts if it is new.</summary>
		public bool NoteEliminated(int slot)
		{
			if (slot < 0 || slot >= _out.Length || _out[slot])
				return false;
			_out[slot] = true;
			SlowFramesLeft = MatchEndTiming.StaminaSlowMoCounterEnd - 1;
			return true;
		}

		/// <summary>One game frame ran (after the elimination's own frame).</summary>
		public void GameFrame()
		{
			if (SlowFramesLeft > 0)
				SlowFramesLeft--;
		}

		/// <summary>One host tick: true when the world runs a frame this tick.</summary>
		public bool RunThisTick()
		{
			if (SlowFramesLeft <= 0)
			{
				_acc = 0;
				return true;
			}
			_acc += MatchEndTiming.StaminaSlowMoSpeed;
			if (_acc >= 1.0 - 1e-9)
			{
				_acc -= 1.0;
				return true;
			}
			return false;
		}
	}
}
