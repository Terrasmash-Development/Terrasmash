// SPDX-License-Identifier: GPL-3.0-or-later
using Microsoft.Xna.Framework;

namespace MeleeTerraria.Common.Players
{
	/// <summary>
	/// The player is the Terrarian for this visit to a world, without having chosen him: in a multiplayer world (the Melee engine runs in
	/// single player only), or when the engine cannot start. The saved choice stays the fighter, so the next single player world gives him
	/// back. Terraria-free: the tests run it.
	/// </summary>
	public struct TerrarianVisit
	{
		public const string MultiplayerNotice = "Melee fighters are for single player worlds only: here you play as the Terrarian";
		public static readonly Color NoticeColor = new(255, 190, 120);

		public static string EngineNotice(string why) => $"Melee fighter unavailable ({why ?? "see client.log"}): you play as the Terrarian in this world";

		/// <summary>True while the Terrarian is only this visit's.</summary>
		public bool Active { get; private set; }

		/// <summary>World entry. <paramref name="terrarian"/>: as loaded, or as the last visit left it. Returns who plays now (true: the Terrarian).</summary>
		public bool Enter(bool terrarian, bool singlePlayer)
		{
			bool chosen = terrarian && !Active;
			Active = !singlePlayer && !chosen;
			return chosen || Active;
		}

		/// <summary>The engine could not start: the Terrarian until the player picks a fighter or enters a world again.</summary>
		public void Begin() => Active = true;

		/// <summary>The player chose, a fighter or the Terrarian: from here the choice is the saved one.</summary>
		public void Chosen() => Active = false;

		/// <summary>What the player file keeps.</summary>
		public readonly bool Saved(bool terrarian) => terrarian && !Active;
	}
}
