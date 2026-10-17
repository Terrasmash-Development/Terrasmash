// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.UI.Hud
{
	/// <summary>One joint animation as a table: frames 0..End, each with [tx, ty, sx, sy] per part.</summary>
	public sealed class HudAnimTable
	{
		public int End;
		public float[][][] Frames;   // [frame][part][tx, ty, sx, sy]

		public float[] At(int frame, int part)
		{
			if (Frames == null || Frames.Length == 0)
				return null;
			float[][] f = Frames[Math.Clamp(frame, 0, Frames.Length - 1)];
			return part >= 0 && part < f.Length ? f[part] : null;
		}
	}

	/// <summary>
	/// One player's damage number, as the game keeps it: IfDamageState plus the four joints' translations and scales,
	/// driven by ifStatus_802F5B48 (the poll) and ifStatus_802F4EDC (the think), one call each per Melee frame, in that
	/// order (both are procs of the same GObj, set up in that order, priority 0x11). Parts 0..3 = Hundreds, Tens, Ones,
	/// Percent (if/forward.h). Transcribed from ifstatus.c; the joint animations are the DAT's (hud_layout.json), played
	/// with HSD's AObj rules (aobj.c: the first interpret after a request evaluates the requested frame, then +1 per call;
	/// reaching the end frame evaluates it and stops). The random numbers (HSD_Randf in the game) come from
	/// <see cref="Rand"/>: the HUD runs on the host, so these draws are not the engine's.
	/// Pure: no Terraria, no FNA.
	/// </summary>
	public sealed class HudDamagePanel
	{
		public const int Hundreds = 0, Tens = 1, Ones = 2, Percent = 3, Parts = 4;

		/// <summary>The panel's joint animations: index 0 = the entrance (at creation), 1 = when the number goes back (unk10).</summary>
		public HudAnimTable[] Anims;

		/// <summary>[0, 1) uniform, as HSD_Randf.</summary>
		public Func<float> Rand;

		/// <summary>The game's rules x2_7: an exploded number is freed 200 frames later (0xC8). Off in a normal VS match.</summary>
		public bool FreeAfterExplode;

		// IfDamageState
		public short DamagePercent = -1, OldDamage = -1;
		public byte DamageFromLastAttack, FramesOfShake, Unk9;
		public bool Explode, RandomizeVelocity, ForceShake, Unk10, HideAllDigits;
		public int AnimationStatusId;
		public readonly float[] StoredX = new float[Parts], StoredY = new float[Parts], VelocityX = new float[Parts], VelocityY = new float[Parts];

		// The joints (HSD_JObj translation / scale) and the material state the draw reads.
		public readonly float[] X = new float[Parts], Y = new float[Parts], SX = { 1f, 1f, 1f, 1f }, SY = { 1f, 1f, 1f, 1f };
		public bool HundredsHidden, TensHidden;
		public HudColor Color = HudColor.White;
		public readonly int[] DigitFrame = new int[3];
		public int SignFrame;

		/// <summary>True once the panel was freed (802F6788): nothing is drawn any more.</summary>
		public bool Freed;

		// The joint AObj (all four parts share the end frame).
		private int _anim, _frame;
		private bool _playing, _firstPlay;

		/// <summary>ifStatus_804D6D61, the sign toggle of the explosion's x velocity (a static shared by every panel).</summary>
		public static bool SignToggle;

		public bool Animating => _playing;
		public int AnimIndex => _anim;
		public int AnimFrame => _frame;

		private float R() => Rand != null ? Rand() : 0.5f;

		private void StartAnim(int a)
		{
			_anim = a;
			_frame = 0;
			_playing = Anims != null && a >= 0 && a < Anims.Length && Anims[a] != null;
			_firstPlay = true;
		}

		/// <summary>HSD_JObjAnimAll over the four parts (HSD_AObjInterpretAnim).</summary>
		private void AnimAll()
		{
			if (!_playing)
				return;
			if (_firstPlay)
				_firstPlay = false;
			else
				_frame += 1;
			HudAnimTable t = Anims[_anim];
			int f = Math.Min(_frame, t.End);
			for (int i = 0; i < Parts; i++)
			{
				float[] v = t.At(f, i);
				if (v == null)
					continue;
				X[i] = v[0];
				Y[i] = v[1];
				SX[i] = v[2];
				SY[i] = v[3];
			}
			if (t.End <= _frame)
				_playing = false;   // HSD_AObjStopAnim: AOBJ_NO_ANIM
		}

		/// <summary>
		/// ifStatus_802F6508 + ifStatus_802F5EC0: (re)creates the number for a slot. The state is reset, animation 0 is added
		/// and requested at frame 0 and evaluated once, the translations are stored, then one poll and one think run, with
		/// old_damage = !damage_percent so that the colour is written.
		/// </summary>
		public void Create(int value, bool stamina, bool hasEntity, bool staminaKoFlag)
		{
			DamagePercent = -1;
			OldDamage = -1;
			FramesOfShake = 0;
			Explode = false;
			RandomizeVelocity = false;
			ForceShake = false;
			Unk10 = false;
			Unk9 = 0;
			Freed = false;
			AnimationStatusId = 0;
			StartAnim(0);
			AnimAll();
			for (int i = 0; i < Parts; i++)
			{
				StoredX[i] = X[i];
				StoredY[i] = Y[i];
			}
			SignFrame = stamina ? 1 : 0;
			Poll(value, stamina, hasEntity, staminaKoFlag);
			OldDamage = (short)(DamagePercent == 0 ? 1 : 0);
			Think(stamina);
		}

		/// <summary>
		/// ifStatus_802F5B48, the poll. <paramref name="value"/> is Player_GetDamage, or Player_GetRemainingHP when the slot
		/// plays stamina (Player_GetMoreFlagsBit2). <paramref name="staminaKoFlag"/> stands for the scene's x4_b5 of the slot
		/// (the stamina KO): with the number at 0 HP last frame, it makes the digits explode (802F6948).
		/// </summary>
		public void Poll(int value, bool stamina, bool hasEntity, bool staminaKoFlag)
		{
			if (Freed)
				return;
			byte t = Unk9;
			if (t != 0)
			{
				t = (byte)(t + 1);
				Unk9 = t;
				if (t > 0xC8)
				{
					Freed = true;   // ifStatus_802F6788
					return;
				}
			}
			if (!hasEntity)
				return;
			OldDamage = DamagePercent;
			int diff;
			if (stamina)
			{
				DamagePercent = HudMath.ClampShown(value);
				if (OldDamage != -1 && DamagePercent < OldDamage)
				{
					ForceShake = true;
					diff = OldDamage - DamagePercent;
					if (diff < 0)
						diff = -diff;
					DamageFromLastAttack = (byte)diff;
				}
				else
					ForceShake = false;
				Unk10 = OldDamage != -1 && DamagePercent > OldDamage;
				if (OldDamage == 0 && staminaKoFlag)
					TriggerExplode();
			}
			else
			{
				DamagePercent = HudMath.ClampShown(value);
				Unk10 = OldDamage != -1 && DamagePercent < OldDamage;
				if (OldDamage != -1 && DamagePercent > OldDamage)
				{
					ForceShake = true;
					diff = OldDamage - DamagePercent;
					if (diff < 0)
						diff = -diff;
					DamageFromLastAttack = (byte)diff;
					return;
				}
				ForceShake = false;
			}
		}

		/// <summary>ifStatus_802F6948 / the KO's ifStatus_TriggerStockLoss: the digits start flying away.</summary>
		public void TriggerExplode()
		{
			if (!Explode)
			{
				Explode = true;
				RandomizeVelocity = true;
				if (FreeAfterExplode)
					Unk9 = 1;
			}
		}

		private static float Foo(float a, float b)
		{
			float result;
			if (SignToggle)
			{
				result = -a - b;
				SignToggle = false;
			}
			else
			{
				result = a + b;
				SignToggle = true;
			}
			return result;
		}

		/// <summary>ifStatus_PercentOnDeathAnimationThink.</summary>
		public void DeathStep()
		{
			if (RandomizeVelocity)
			{
				for (int i = 0; i < Parts; i++)
				{
					VelocityX[i] = Foo(0.6083f * R(), 0.3041f);
					VelocityY[i] = 0.811f * R() + 1.2165f;
				}
				RandomizeVelocity = false;
				return;
			}
			for (int i = 0; i < Parts; i++)
			{
				if (Math.Abs(X[i]) < 100.0f)
					X[i] += VelocityX[i];
				if (Y[i] > -100.0f)
				{
					Y[i] += VelocityY[i];
					VelocityY[i] -= 0.2028f;
				}
			}
		}

		/// <summary>ifStatus_802F4EDC, the think: animation, digit frames, hiding, colour, the "1" gap, then the shake.</summary>
		public void Think(bool stamina)
		{
			if (Freed)
				return;
			if (Explode)
			{
				DeathStep();
				return;
			}
			bool animating = _playing;   // lb_8000B09C before HSD_JObjAnimAll
			if (Unk10 && (AnimationStatusId != 1 || !animating))
			{
				AnimationStatusId = 1;
				StartAnim(1);
				SignFrame = stamina ? 1 : 0;
			}
			AnimAll();
			DigitFrame[Ones] = HudMath.Ones(DamagePercent);
			DigitFrame[Tens] = HudMath.Tens(DamagePercent);
			TensHidden = HudMath.TensHidden(DamagePercent);
			DigitFrame[Hundreds] = HudMath.Hundreds(DamagePercent);

			// ifStatus_UpdateDamageDisplay
			HundredsHidden = HudMath.HundredsHidden(DamagePercent);
			if (OldDamage != DamagePercent)
				Color = stamina ? HudMath.StaminaColor(DamagePercent) : HudMath.DamageColor(DamagePercent);
			if (_playing)
			{
				for (int i = 0; i < Parts; i++)
				{
					StoredX[i] = X[i];
					StoredY[i] = Y[i];
				}
			}

			// The "1" gap: percent, tens and hundreds are written; ones keeps its X.
			HudMath.GapX(DamagePercent, StoredX[Hundreds], StoredX[Tens], StoredX[Percent], out float h, out float t, out float p);
			X[Percent] = p;
			X[Tens] = t;
			X[Hundreds] = h;

			if (ForceShake)
				FramesOfShake = 10;
			ShakeStep();
		}

		/// <summary>ifStatus_802F4B84: 9 frames moved around the stored translations, then 1 frame put back.</summary>
		public void ShakeStep()
		{
			byte frames = FramesOfShake;
			if (frames == 0)
				return;
			if (frames == 1)
			{
				for (int i = 0; i < Parts; i++)
				{
					X[i] = StoredX[i];
					Y[i] = StoredY[i];
				}
				FramesOfShake = 0;
				return;
			}
			float mag = HudMath.ShakeMagnitude(DamageFromLastAttack);
			for (int i = 0; i < Parts; i++)
			{
				float ox = HudMath.ShakeOffset(mag, R());
				float oy = HudMath.ShakeOffset(mag, R());
				X[i] = StoredX[i] + ox;
				Y[i] = StoredY[i] + oy;
			}
			FramesOfShake -= 1;
		}
	}

	/// <summary>
	/// One player's stock row (ifstock.c, ifStock_802F98E8 at creation and fn_802F9410 every frame). Joints by tree index
	/// (x4[0..16]): 1..5 the icons, 6..7 the stock-steal icons, 14 the "x" (x3C) with 15 the units (x40) and 16 the tens
	/// (x44). Each icon's joint pose is the animation frame <see cref="Anim"/>[i] (0 = in place, 1..10 = flying off when a
	/// stock is lost, 10 = gone). Teams' stock stealing (slots 5..6) and the coin mode's digits are not used (no teams, no
	/// coins in this mod) and stay hidden.
	/// </summary>
	public sealed class HudStockRow
	{
		public const int JointCount = 17, X24 = 8, X28 = 9, X2C = 10, X30 = 11, X34 = 12, X38 = 13, X3C = 14, X40 = 15, X44 = 16;

		public int Mode;
		public bool Flag;
		public int Stocks;
		public readonly byte[] Anim = new byte[7];
		public readonly bool[] Hidden = new bool[JointCount];

		/// <summary>The animation frame each joint's pose is evaluated at (HSD_JObjReqAnimAll).</summary>
		public readonly float[] JointFrame = new float[JointCount];

		/// <summary>The texture frame of the stock digits x40 / x44 (their own ReqAnimAll value).</summary>
		public int UnitsFrame, TensFrame;

		/// <summary>True for the one frame a stock icon starts leaving (efSync_Spawn(0x474): the game's sparkle).</summary>
		public readonly bool[] LostThisFrame = new bool[5];

		/// <summary>Set the joints the file has hidden (HudLayout's stock "hidden" flags) before <see cref="Create"/>.</summary>
		public bool[] FileHidden;

		/// <summary>HSD_JObjSetFlagsAll / ClearFlagsAll: the joint and its children (x3C has x40 and x44, x24 the coin digits).</summary>
		private void HideAll(int j, bool hide)
		{
			Hidden[j] = hide;
			if (j == X3C)
			{
				Hidden[X40] = hide;
				Hidden[X44] = hide;
			}
			else if (j == X24)
			{
				for (int k = X28; k <= X38; k++)
					Hidden[k] = hide;
			}
		}

		/// <summary>ifStock_802F98E8(player, b): the stocks come from Player_GetStocks (negative read as 1).</summary>
		public void Create(int mode, int stocks)
		{
			Mode = mode;
			Flag = true;
			Array.Clear(Anim);
			for (int j = 0; j < JointCount; j++)
			{
				Hidden[j] = FileHidden != null && j < FileHidden.Length && FileHidden[j];
				JointFrame[j] = 0f;
			}
			Stocks = stocks < 0 ? 1 : stocks;
			switch (mode)
			{
				case 0:
					HideAll(X24, true);
					if (Stocks <= 5)
					{
						HideAll(X3C, true);
						for (int i = 0; i < 7; i++)
						{
							if (i < Stocks || i >= 5)
							{
								Anim[i] = 0;
								if (i >= 5)
									Hidden[i + 1] = true;
							}
							else
							{
								Anim[i] = 10;
								Hidden[i + 1] = true;
							}
							JointFrame[i + 1] = Anim[i];
						}
					}
					break;
				case 1:
				case 2:
					if (mode == 1)
					{
						HideAll(X24, true);
						HideAll(X3C, true);
					}
					else
					{
						HideAll(X28, true); HideAll(X2C, true); HideAll(X30, true); HideAll(X34, true);
						HideAll(X3C, true);
					}
					for (int i = 0; i < 7; i++)
					{
						Anim[i] = (byte)(i == 0 ? 0 : 10);
						if (i < 5)
						{
							JointFrame[i + 1] = Anim[i];
							if (i != 0)
								Hidden[i + 1] = true;
						}
						else
							Hidden[i + 1] = true;
					}
					break;
			}
			Update(stocks);
		}

		/// <summary>fn_802F9410: mode 0 = ifStock_802F8298 (stocks), 1 = the single icon; 2 (coins) keeps its icon only.</summary>
		public void Update(int playerStocks)
		{
			Array.Clear(LostThisFrame);
			if (Mode == 0)
			{
				Stocks = HudMath.ClampStocks(playerStocks);
				if (Stocks <= 5)
				{
					HideAll(X3C, true);
					for (int i = 0; i < 5; i++)
					{
						if (i < Stocks)
						{
							Hidden[i + 1] = false;
							Anim[i] = (byte)(Flag ? 0 : 10);
						}
						else
						{
							if (!Flag)
								Anim[i] = 10;
							if (Anim[i] == 0)
								LostThisFrame[i] = true;
							if (Anim[i] < 10)
								Anim[i] += 1;
						}
						JointFrame[i + 1] = Anim[i];
					}
				}
				else
				{
					HideAll(X3C, false);
					if (Stocks >= 10)
					{
						TensFrame = Stocks / 10;
						UnitsFrame = Stocks % 10;
						JointFrame[X44] = TensFrame;
						JointFrame[X40] = UnitsFrame;
					}
					else
					{
						TensFrame = Stocks;
						JointFrame[X44] = TensFrame;
						Hidden[X40] = true;
					}
					for (int i = 0; i < 5; i++)
					{
						Anim[i] = (byte)(i == 0 ? 0 : 10);
						JointFrame[i + 1] = Anim[i];
					}
				}
				// The steal icons (teams only; never started in this mod): hidden while their anim is 0, else shown and
				// stepped up to 10. Past 10 the game hands the flag back to the player the stock came from (not kept here).
				for (int i = 5; i <= 6; i++)
				{
					if (Anim[i] == 0)
						Hidden[i + 1] = true;
					else
					{
						Hidden[i + 1] = false;
						if (Anim[i] <= 10)
							Anim[i]++;
						else
							Anim[i] = 0;
					}
				}
			}
			else
			{
				JointFrame[1] = 0f;
			}
		}
	}

	/// <summary>What the engine says about one slot after a step (mtb_read_slot_match + mtb_read_state_slot).</summary>
	public struct HudSlotRead
	{
		/// <summary>Player_GetDamage, or Player_GetRemainingHP when <see cref="Stamina"/>.</summary>
		public int Value;
		/// <summary>Player_GetMoreFlagsBit2: the slot plays stamina.</summary>
		public bool Stamina;
		public int Stocks;
		/// <summary>MTB_PS_*: 0 alive, 1 dead (coming back), 2 respawning, 3 eliminated.</summary>
		public int State;
		public bool StaminaDead;
	}

	/// <summary>
	/// One slot's HUD for one Melee frame, as the game drives it: the poll and the think of the number, the stock row's
	/// update; a KO makes the digits fly (ifStatus_TriggerStockLoss, called by the death code), the respawn makes the number,
	/// emblem and stock row again (fn_8016719C calls ifStatus_802F6508). In stamina the digits fly from the poll (at 0 HP,
	/// with the slot's KO flag). Pure: the game side (HudSystem) builds the reads and calls this once per engine step.
	/// </summary>
	public static class HudSlotDriver
	{
		public const int StateAlive = 0, StateDead = 1, StateRebirth = 2, StateEliminated = 3;

		/// <summary>ifStatus_802F6508's part: the number (802F5EC0) and the stock row (802F98E8, mode b).</summary>
		public static void Create(HudPlayer hp, in HudSlotRead r, int mode, HudAnimTable[] anims, bool[] fileHidden)
		{
			hp.Stamina = r.Stamina;
			hp.Panel.Anims = anims;
			hp.Panel.Create(r.Value, r.Stamina, true, r.StaminaDead);
			hp.Stocks.FileHidden = fileHidden;
			hp.Stocks.Create(mode, r.Stocks);
		}

		/// <summary>One frame. <paramref name="lastState"/> is the slot's state at the previous frame (-1 = none yet).</summary>
		public static void Step(HudPlayer hp, ref int lastState, in HudSlotRead r, int mode, HudAnimTable[] anims, bool[] fileHidden)
		{
			int last = lastState;
			lastState = r.State;
			hp.Stamina = r.Stamina;
			if (!r.Stamina && (r.State == StateDead || r.State == StateEliminated) && (last == StateAlive || last == StateRebirth))
				hp.Panel.TriggerExplode();
			if (r.State == StateRebirth && last != StateRebirth && last != -1)
			{
				Create(hp, r, mode, anims, fileHidden);
				return;
			}
			hp.Panel.Poll(r.Value, r.Stamina, true, r.StaminaDead);
			hp.Panel.Think(r.Stamina);
			hp.Stocks.Update(r.Stocks);
		}
	}

	/// <summary>
	/// When the match timer runs (agent:hud-fix, docs/VERIFY_hud_magnifier.md 1.4: the mod's timer read n = F - 1 against Melee's
	/// n = F). Melee: fn_8016B7F8 ("GO") turns the input on and starts GO's 40 frames, whose end (fn_8016B784) sets hud_enabled,
	/// from which fn_8016CD98 ticks: input on at Slippi frame -39, the first tick at frame 1. The engine's start lock is that
	/// "GO" (mtb_set_start_lock(N): step N, 0-based since the creation, is the first with input), so the first tick is step
	/// N + 40, whatever the select screen's countdown does around it (its HudOn came one step later than that whenever the lock
	/// was Melee's 84). Without an armed lock (the countdown off, a DLL without the export, a re-creation before GO) the
	/// timer starts with the select screen's HudVisible, as before. Pure.
	/// </summary>
	public static class HudClockRule
	{
		/// <summary>The 0-based engine step of the first tick for a creation whose lock query (mtb_set_start_lock(-1)) gave
		/// <paramref name="lockGo"/>; -1 when no lock is armed.</summary>
		public static int FirstTickStep(int lockGo) => lockGo > 0 ? lockGo + HudClock.GoFramesVs : -1;

		/// <summary>Whether the timer runs in the step after which the engine's frame counter reads <paramref name="frameAfterStep"/>
		/// (mtb state .frame: steps since the creation, so the step's own 0-based index is frame - 1), for the creation
		/// <paramref name="spawn"/>; <paramref name="goSpawn"/> is the creation that armed <paramref name="firstTickStep"/>.</summary>
		public static bool Runs(int firstTickStep, int goSpawn, int spawn, uint frameAfterStep, bool hudVisible)
			=> firstTickStep >= 0 && spawn == goSpawn ? (long)frameAfterStep - 1 >= firstTickStep : hudVisible;
	}

	/// <summary>
	/// The match timer as the scene keeps it (gmvs.c): timer_seconds and the frame counter unk_2C, advanced by fn_8016CD98
	/// once per frame while hud_enabled is set (from "GO"); the start values are fn_8016E730's. The engine (melee_core.dll)
	/// does not run fn_8016CD98, so the host advances this copy itself, one call per Melee frame after GO.
	/// </summary>
	public sealed class HudClock
	{
		/// <summary>
		/// Frames from the engine's "GO" step to the timer's first tick (agent:hud-fix): fn_8016B7F8 turns the input on and
		/// shows status element 4 ("GO!"), whose end (fn_8016B784) sets hud_enabled, from which fn_8016CD98 counts. GO's joint
		/// animation is 40 frames in the user's IfAll.usd (ScInfCnt_scene_models 4, CssCountdown.DefaultGoFrames); against
		/// real Melee: input on at Slippi frame -39, the timer reads 1 tick at frame 1 (docs/VERIFY_hud_magnifier.md 1.4).
		/// </summary>
		public const int GoFramesVs = 40;

		public bool Enabled, CountsUp, ShowsHours;
		public uint Seconds;
		public int Unk2C;
		public uint TimeLimit;

		/// <summary>The scene's frame_count: fn_8016CD98's calls since the start (every tick, timer or not).</summary>
		public uint FrameCount;

		/// <summary>
		/// gm_GetMatchOutcome's timer rule (gmvs.c 899-912), checked at the start of a frame, before that frame's tick: a timer
		/// counting down is over at timer_seconds 0 with unk_2C 0x3B (0:00.00 on the HUD, after exactly 60 x limit ticks); one
		/// counting up never is (fn_8016E730 sets its time_limit to -1).
		/// </summary>
		public bool TimeOut => Enabled && !CountsUp && Seconds == 0 && Unk2C == 0x3B;

		/// <summary>The countdown model (tdsce) replaced the timer: the last five seconds (ifTime_UpdateTimers).</summary>
		public bool CountdownActive;
		public int CountdownIndex = -1, CountdownFrame;
		private bool _countdownFirst;

		public int Centiseconds => HudMath.Centiseconds(Unk2C, CountsUp);

		/// <summary>The start values (gmvs.c 1707-1726) for a timer of <paramref name="limitSeconds"/> counting down; 0 = no timer.</summary>
		public void Start(uint limitSeconds, bool countsUp = false)
		{
			Enabled = limitSeconds > 0 || countsUp;
			CountsUp = countsUp;
			TimeLimit = limitSeconds;
			FrameCount = 0;
			CountdownActive = false;
			CountdownIndex = -1;
			if (countsUp)
			{
				Unk2C = 0;
				Seconds = limitSeconds;
			}
			else
			{
				Seconds = limitSeconds == 0 ? uint.MaxValue : limitSeconds;
				Unk2C = 0x3B;
			}
		}

		/// <summary>fn_8016CD98's timer part (one Melee frame), then ifTime_UpdateTimers / ifTime_UpdateCountdown.</summary>
		public void Tick()
		{
			if (FrameCount < uint.MaxValue)
				FrameCount++;
			if (!Enabled)
				return;
			if (++Unk2C >= 60)
			{
				Unk2C = 0;
				if (CountsUp)
				{
					if (Seconds < uint.MaxValue)
						Seconds++;
				}
				else if (Seconds != 0)
					Seconds -= 1;
			}
			UpdateTimers();
		}

		/// <summary>The procs of the timer models for this frame (also right after <see cref="Start"/>, for the first picture).</summary>
		public void UpdateTimers()
		{
			if (!Enabled)
				return;
			if (!CountdownActive)
			{
				if (!CountsUp && Centiseconds == 0 && Seconds == 5)
				{
					CountdownActive = true;
					CountdownIndex = HudMath.CountdownSeconds((int)Seconds, Centiseconds);
					CountdownFrame = 0;
					_countdownFirst = true;
					StepCountdownAnim();   // HSD_JObjReqAnimAll(0) + HSD_JObjAnimAll
				}
				return;
			}
			int f = HudMath.CountdownSeconds((int)Seconds, Centiseconds);
			if (f != CountdownIndex)
			{
				CountdownIndex = f;
				CountdownFrame = 0;
				_countdownFirst = true;
				StepCountdownAnim();
			}
			StepCountdownAnim();
		}

		private void StepCountdownAnim()
		{
			if (_countdownFirst)
				_countdownFirst = false;
			else
				CountdownFrame++;
		}
	}
}
