// SPDX-License-Identifier: GPL-3.0-or-later
using MeleeTerraria.Common.Multiplayer;
using MeleeTerraria.Common.Terrasmash;

namespace MeleeTerraria.Common.UI.Css
{
	/// <summary>
	/// Who a port is in the match (DISENO_TERRARIANO_PVP_ASTRA, section 2): a Melee fighter, the Terrarian (P1's own Terraria
	/// character, with no Melee CharacterKind: never a fake fighter id), or nobody. PvP requires explicit opt-in.
	/// </summary>
	public enum MatchParticipant
	{
		None = 0,
		MeleeFighter = 1,
		Terrarian = 2,
	}

	/// <summary>
	/// The Terrarian cell of the character screen and who may use it (phase 1). Terraria-free.
	///  - The cell is index <see cref="CellIndex"/>: not one of the 25 portraits (CssGrid.Count stays 25, their indices do not move)
	///    and not a random corner. A random pick never lands on it, for P1 either: becoming the Terrarian is always deliberate.
	///  - Authorization is the TOKEN's owner, not the hand that carries it: only the human P1 token may rest there. A P2-P4 token, a
	///    CPU token, or P1's token while P1 is a CPU or NA is refused and stays where it was.
	///  - Modes: Terrasmash, plus Stock when PvP is on.
	/// </summary>
	public static class TerrarianPick
	{
		/// <summary>The Terrarian cell. Not a slot of CssGrid.Cells (indices 0..24).</summary>
		public const int CellIndex = 25;

		public const string Label = "TERRARIAN";
		public const string Badge = "P1 ONLY";
		public const string OwnerReason = "ONLY P1 (HMN) CAN BE THE TERRARIAN";
		public const string ModeReason = "Terrasmash or Stock PvP only";

		public static bool IsCell(int cell) => cell == CellIndex;

		/// <summary>The token's owner may be the Terrarian: port 0, human.</summary>
		public static bool OwnerMay(int port, PortKind kind) => port == 0 && kind == PortKind.Human; // tp1-owner

		/// <summary>The modes that let the Terrarian play in this phase.</summary>
		public static bool ModeAllows(TerrasmashMode mode, bool pvp = false) => mode == TerrasmashMode.Terrasmash || (pvp && mode == TerrasmashMode.Stock); // tp1-mode

		/// <summary>True when this port's token may rest on <paramref name="cell"/> (a portrait is always allowed here).</summary>
		public static bool MayLand(int port, PortKind kind, int cell, TerrasmashMode mode, bool pvp = false)
			=> !IsCell(cell) || (OwnerMay(port, kind) && ModeAllows(mode, pvp));

		public static string RefuseReason(int port, PortKind kind, TerrasmashMode mode)
			=> !OwnerMay(port, kind) ? OwnerReason : ModeReason;

		/// <summary>Shared screen: grey the cell only while an incompatible token is over it and no eligible one is.</summary>
		public static bool ShowRefusal(bool incompatibleOver, bool eligibleOver) => incompatibleOver && !eligibleOver;

		/// <summary>
		/// The cell P1 opens on when no plan is resumed: a saved Terrarian while the screen's mode allows it, else the last
		/// fighter picked on this screen (none on a first visit).
		/// </summary>
		public static int OpenCell(bool terrarianSelected, bool fighterPicked, int nativePortrait, TerrasmashMode mode, bool pvp = false)
		{
			if (terrarianSelected && ModeAllows(mode, pvp)) // tp1-open
				return CellIndex;
			return fighterPicked && nativePortrait >= 0 && nativePortrait != CellIndex ? nativePortrait : -1;
		}

		/// <summary>
		/// One port of a plan: the Terrarian stays only as a human P1 in a mode that allows it (cell <see cref="CellIndex"/>, no
		/// CharacterKind). Anywhere else the mark and the cell go (no fighter). A Melee portrait is left alone. An old, edited or
		/// mode-changed plan cannot bring the Terrarian into P2-P4, a CPU, or a mode that refuses it.
		/// </summary>
		public static void Clean(int port, PortKind[] kinds, int[] cells, int[] charKinds, MatchParticipant[] role, TerrasmashMode mode, bool pvp = false)
		{
			if (role == null || cells == null || charKinds == null || kinds == null
			    || (uint)port >= (uint)role.Length || port >= cells.Length || port >= charKinds.Length || port >= kinds.Length)
				return;
			if (role[port] != MatchParticipant.Terrarian && !IsCell(cells[port]))
				return;
			if (OwnerMay(port, kinds[port]) && ModeAllows(mode, pvp)) // tp1-clean
			{
				role[port] = MatchParticipant.Terrarian;
				cells[port] = CellIndex;
				charKinds[port] = -1;
				return;
			}
			role[port] = MatchParticipant.None;
			cells[port] = -1;
			charKinds[port] = -1;
		}

		/// <summary>
		/// Melee's "Ready" holds the Terrarian like the fighters: no movement, no item, no new attack, while the countdown is in its
		/// Ready phase. The phase is the countdown's own, not the fighters' pad lock (CssMatchStart.InputLocked stays false while the
		/// engine's start lock is armed, and the Terrarian has no engine lock).
		/// </summary>
		public static bool HoldDuringReady(bool terrarianSelected, bool readyPhase) => terrarianSelected && readyPhase; // tp1-ready-hold
	}
}
