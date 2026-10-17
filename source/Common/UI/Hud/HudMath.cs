// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.UI.Hud
{
	/// <summary>An 8-bit colour, as GX keeps a material's diffuse.</summary>
	public readonly struct HudColor
	{
		public readonly byte R, G, B;

		public HudColor(byte r, byte g, byte b)
		{
			R = r;
			G = g;
			B = b;
		}

		public static readonly HudColor White = new(255, 255, 255);

		public override string ToString() => $"({R}, {G}, {B})";
	}

	/// <summary>
	/// The arithmetic of Melee's in-match HUD, transcribed from the decomp (~/melee-pc/src/melee/if/ifstatus.c, ifstock.c,
	/// iftime.c, ifall.c; gm/gm_1601.c; gm/gmvs.c). docs/HUD_CONTROLS.md sections 1.2-1.7 and "Implementacion". Pure:
	/// Terraria-free and FNA-free; the tests compile it as-is and compare it, value for value, with the C compiled from
	/// the decomp's own lines.
	/// </summary>
	public static class HudMath
	{
		// ------------------------------------------------------------------------------------------- damage number

		/// <summary>ifStatus_802F5B48: the value is stored in the s16 damage_percent first (truncated), THEN clamped to 0..999 (0x3E7).</summary>
		public static short ClampShown(int v)
		{
			short s = unchecked((short)v);
			return (short)(s > 0x3E7 ? 0x3E7 : s < 0 ? 0 : s);
		}

		/// <summary>Color endpoints (ifstatus.c ifStatus_804D57A8 / ifStatus_804D57AC).</summary>
		private const int StartR = 0xFF, StartG = 0xFF, StartB = 0xFF, EndR = 0x50, EndG = 0x00, EndB = 0x00;

		/// <summary>The percent colour: factor = clamp(damage, 0, 300) / 300, white -> {0x50, 0, 0}, stored as u8 (truncated).</summary>
		public static HudColor DamageColor(short damage)
		{
			short c = damage;
			if (c > 300)
				c = 300;
			else if (c < 0)
				c = 0;
			float factor = (float)c / 300.0f;
			return Lerp(factor);
		}

		/// <summary>The stamina colour: factor = 1 - clamp(hp, 0, 100) / 100.</summary>
		public static HudColor StaminaColor(short hp)
		{
			short c = hp;
			if (c > 100)
				c = 100;
			else if (c < 0)
				c = 0;
			float factor = 1.0f - ((float)c / 100.0f);
			return Lerp(factor);
		}

		// (u8)(factor * (f32)(end - start) + (f32)start): float, then truncation toward zero to u8.
		private static HudColor Lerp(float factor)
			=> new((byte)(int)(factor * (float)(EndR - StartR) + (float)StartR),
			       (byte)(int)(factor * (float)(EndG - StartG) + (float)StartG),
			       (byte)(int)(factor * (float)(EndB - StartB) + (float)StartB));

		/// <summary>The digit of each place: hundreds (damage % 1000) / 100, tens (damage % 100) / 10, ones damage % 10.</summary>
		public static int Hundreds(short d) => (d % 1000) / 100;
		public static int Tens(short d) => (d % 100) / 10;
		public static int Ones(short d) => d % 10;

		/// <summary>ifStatus_UpdateDamageDisplay: the hundreds joint is hidden when its digit is 0.</summary>
		public static bool HundredsHidden(short d) => Hundreds(d) == 0;

		/// <summary>ifStatus_802F4EDC: the tens joint is hidden only when the hundreds AND the tens digits are 0.</summary>
		public static bool TensHidden(short d) => Hundreds(d) == 0 && Tens(d) == 0;

		/// <summary>The digit texture-animation frame: 2.0 * digit (the DAT's frame; the picture comes from its TIMG track).</summary>
		public static float DigitFrame(int digit) => 2.0f * digit;

		/// <summary>
		/// ifStatus_802F4EDC, the "1" gap (ifstatus.c 456-480): the X each joint is written at, from the stored X. Ones is not
		/// written (index 2 keeps its X). Returns false for the ones place. Percent: stored - ones; tens: stored + (ones + tens);
		/// hundreds: stored - -(ones + tens + tens + hundreds).
		/// </summary>
		public static void GapX(short damage, float storedH, float storedT, float storedP, out float h, out float t, out float p)
		{
			float onesOffset = (damage % 10 == 1) ? 0.5069F : 0.0F;
			float tensOffset = ((damage % 100) / 10 == 1) ? 0.5069F : 0.0F;
			p = storedP - onesOffset;
			float digitOffset = onesOffset;
			digitOffset += tensOffset;
			t = storedT + digitOffset;
			float hundredsOffset = ((damage % 1000) / 100 == 1) ? 0.5069F : 0.0F;
			digitOffset += tensOffset + hundredsOffset;
			h = storedH - -digitOffset;
		}

		/// <summary>ifStatus_ClampShakeMagnitude(0.1014f * damage_from_last_attack): 0.1014 .. 1.5207 joint units.</summary>
		public static float ShakeMagnitude(byte damageFromLastAttack)
		{
			float v = 0.1014f * damageFromLastAttack;
			if (v < 0.1014f)
				v = 0.1014f;
			else if (v > 1.5207f)
				v = 1.5207f;
			return v;
		}

		/// <summary>One shake offset (ifStatus_802F4B84): mag * (2 * (rand - 0.5)), then pushed away from 0 by 0.2028.</summary>
		public static float ShakeOffset(float mag, float rand)
		{
			float o = mag * (2.0f * (rand - 0.5f));
			if (o < 0.0f)
				o -= 0.2028f;
			else
				o += 0.2028f;
			return o;
		}

		// ------------------------------------------------------------------------------------------- stocks

		/// <summary>ifStock_802F8298: Player_GetStocks capped at 99, a negative count read as 1.</summary>
		public static int ClampStocks(int stocks) => stocks > 99 ? 99 : stocks < 0 ? 1 : stocks;

		/// <summary>
		/// The stock display mode b of ifStock_802F98E8, as ifStatus_802F6508 chooses it: match_kind 1 (stock) or rules
		/// x4_2 -> 0 (one icon per stock), match_kind 2 (coin) -> 2, anything else (time) -> 1 (one icon).
		/// </summary>
		public static int StockMode(int matchKind, bool x4_2) => matchKind == 1 || x4_2 ? 0 : matchKind == 2 ? 2 : 1;

		// ------------------------------------------------------------------------------------------- icons and colours

		public const int CKindZelda = 0x12, CKindSeak = 0x13, CKindMasterH = 0x1A, CKindBoy = 0x1B, CKindGirl = 0x1C,
			CKindGKoops = 0x1D, CKindCrezyH = 0x1E, CKindSandbag = 0x1F, CKindPopo = 0x20, CKindPopoNana = 0x0E;

		/// <summary>FighterKind of Sheik (Player_80036394 returns the active fighter's kind; 7 = Sheik).</summary>
		public const int FtKindSeak = 7;

		/// <summary>gm_80168B34(ckind, arg1, arg2): the icon frame. arg1 is the active fighter's kind (Player_80036394), arg2 the costume.</summary>
		public static float IconFrame(int ckind, int arg1, int arg2)
		{
			int b;
			if (ckind == CKindGKoops)
				return 58.0F;
			if (ckind == CKindBoy || ckind == CKindGirl)
				return 26.0F;
			if (ckind == CKindMasterH)
				return 28.0F;
			if (ckind == CKindCrezyH)
				return 27.0F;
			if (ckind == CKindZelda || ckind == CKindSeak)
				b = arg1 == FtKindSeak ? 0x19 : 0x12;
			else if (ckind == CKindSandbag)
				return 59.0F;
			else if (ckind == CKindPopo)
				b = 0xE;
			else if (ckind > CKindSeak)
				b = ckind - 1;
			else
				b = ckind;
			return b + arg2 * 30;
		}

		/// <summary>The emblem's frame (ifStatus_802F61FC): Master Hand and the two kinds after Giga Bowser read as Boy, then 0.5 + gm_80168B34(chara, 0, 0).</summary>
		public static float MarkFrame(int ckind)
		{
			if (ckind == CKindMasterH || (uint)(ckind - CKindGKoops) <= 1)
				ckind = CKindBoy;
			return 0.5f + IconFrame(ckind, 0, 0);
		}

		/// <summary>Gm_PKind_Human is 0 in the game; anything else (CPU...) takes colour 4 outside teams.</summary>
		public const int SlotHuman = 0, SlotCpu = 1;

		/// <summary>gm_80160854(slot, team, is_teams, slot_type): the colour index.</summary>
		public static int PortColorIndex(int slot, int team, bool isTeams, int slotType)
		{
			if (isTeams)
			{
				switch (team)
				{
					case 0: return slotType == SlotHuman ? 0 : 5;
					case 1: return slotType == SlotHuman ? 1 : 6;
					case 2: return slotType == SlotHuman ? 3 : 8;
					case 3: return slotType == SlotHuman ? 2 : 7;
					case 4: return 4;
				}
			}
			else
			{
				if (slotType != SlotHuman)
					return 4;
				switch (slot)
				{
					case 0: return 0;
					case 1: return 1;
					case 2: return 2;
					case 3: return 3;
				}
			}
			return 0;
		}

		private static readonly HudColor[] PortColors =
		{
			new(0x99, 0x1A, 0x1A), new(0x33, 0x33, 0x80), new(0x80, 0x66, 0x00), new(0x1A, 0x66, 0x1A), new(0x66, 0x66, 0x66),
			new(0x66, 0x4D, 0x4D), new(0x4D, 0x4D, 0x66), new(0x66, 0x59, 0x33), new(0x4D, 0x66, 0x4D),
		};

		/// <summary>gm_80160968(index): lbl_803B7864[(u8) index] (9 entries).</summary>
		public static HudColor PortColor(int index) => PortColors[Math.Clamp(index & 0xFF, 0, PortColors.Length - 1)];

		// ------------------------------------------------------------------------------------------- panel positions

		/// <summary>
		/// ifAll_802F343C(count): which ScInfDmg_scene_data joint gives HUD position i, for 1..6 players, and whether its x
		/// is multiplied by 0.65 (5 or 6). -1 when the count does not set position i (ifAll_802F370C's 4-player default stays).
		/// </summary>
		public static int PanelJoint(int count, int i, out bool narrow)
		{
			narrow = false;
			switch (count)
			{
				case 1: return i == 0 ? 9 : -1;
				case 2: return i < 2 ? i + 11 : -1;
				case 3: return i < 3 ? i + 8 : -1;
				case 4: return i < 4 ? i + 2 : -1;
				case 5:
				case 6:
					narrow = true;
					if (i == 0) return 6;
					if (i == 5) return 7;
					return i >= 1 && i < 5 ? i + 1 : -1;
				default: return -1;
			}
		}

		/// <summary>ifAll_802F370C's default: positions 0..5 = joints 2..7 (before ifAll_802F343C rewrites them).</summary>
		public static int DefaultPanelJoint(int i) => i >= 0 && i < 6 ? i + 2 : -1;

		// ------------------------------------------------------------------------------------------- timer

		/// <summary>gm_8016AF0C: centiseconds from the frames-in-second counter unk_2C (0..59); counting down they are 99 - x.</summary>
		public static int Centiseconds(int unk2C, bool countsUp)
		{
			int tmp = (int)(99.0F * unk2C / 59.0F);
			ushort v = (ushort)tmp;
			if (!countsUp)
				v = (ushort)(0x63 - v);
			return v;
		}

		/// <summary>ifTime_GetCountdownSeconds: 5 - seconds at .00, else 4 - seconds; negative -> 0.</summary>
		public static int CountdownSeconds(int seconds, int centiseconds)
		{
			int s = centiseconds == 0 ? 5 - seconds : 4 - seconds;
			return s < 0 ? 0 : s;
		}

		public const int TimeHourSep = 0, TimeMinuteSep = 1, TimeHourTen = 2, TimeHourOne = 3, TimeMinuteTen = 4,
			TimeMinuteOne = 5, TimeCentiTen = 6, TimeCentiOne = 7, TimeSecondTen = 8, TimeSecondOne = 9;

		/// <summary>
		/// ifTime_SetTime: the frame of each of the ten timer joints (digit value; -1 = not written) and which are hidden.
		/// The hour separator and both hour digits are hidden when the hour is 0; a zero tens-of-hours is hidden too.
		/// </summary>
		public static void TimerDigits(int seconds, int centiseconds, bool showsHours, int[] frame, bool[] hidden)
		{
			for (int i = 0; i < 10; i++)
			{
				frame[i] = -1;
				hidden[i] = false;
			}
			int hours;
			if (showsHours)
			{
				frame[TimeMinuteTen] = ((seconds / 60) % 60 % 100) / 10;
				hours = (seconds / 60) / 60;
			}
			else
			{
				frame[TimeMinuteTen] = ((seconds / 60) % 100) / 10;
				hours = 0;
			}
			frame[TimeMinuteOne] = ((seconds / 60) % 60) % 10;
			frame[TimeSecondTen] = ((seconds % 60) % 100) / 10;
			frame[TimeSecondOne] = (seconds % 60) % 10;
			if (hours != 0)
			{
				frame[TimeHourOne] = hours % 10;
				int hoursTen = (hours % 100) / 10;
				if (hoursTen > 0)
					frame[TimeHourTen] = hoursTen;
				else
					hidden[TimeHourTen] = true;
			}
			else
			{
				hidden[TimeHourOne] = true;
				hidden[TimeHourTen] = true;
				hidden[TimeHourSep] = true;
			}
			frame[TimeCentiTen] = (centiseconds % 100) / 10;
			frame[TimeCentiOne] = centiseconds % 10;
			for (int i = 0; i < 10; i++)
				if (frame[i] >= 0)
					frame[i] &= 0xFF;
		}
	}
}
