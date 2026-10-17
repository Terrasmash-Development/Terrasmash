// SPDX-License-Identifier: GPL-3.0-or-later
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;
using MeleeTerraria.Common.Players;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// No Terraria floating numbers on a Melee fighter (user request relayed by the coordinator, 2026-10-10; the rule and the IL
	/// facts are FighterCombatText's, in HitBridgeLogic.cs). Read in tModLoader's IL: Player.Hurt(HurtInfo, bool) always calls
	/// CombatText.NewText with the damage (IL_0124, no flag: Player.HurtModifiers has no switch for it), Player.UpdateLifeRegen
	/// does for damage over time and Player.HealEffect for healing, all at the player's own rectangle. While the hit bridge owns
	/// the fighter, HitBridgePlayer.ImmuneTo already returns before Player.Hurt(HurtInfo) (PlayerLoader.ImmuneTo, IL_003E of the
	/// main Hurt, comes first), so no number is made; the numbers still came from the other Melee paths (the C# engine, a DLL
	/// without the bridge, multiplayer, EnableHitBridge off) and from damage over time and healing.
	///
	/// Three detours open a scope for the player being hurt / regenerating / healed when <see cref="FighterCombatText.Hides"/>
	/// says so; inside it, CombatText.NewText (the int overload those three use) returns 100 -- the value it returns itself when
	/// it makes no text (Main.maxCombatText) -- for a text at THAT player's rectangle only, so nothing else changes (the life,
	/// the sounds, the numbers of NPCs or of other players). Everything else, and every non-fighter player, is vanilla.
	/// </summary>
	public class HitBridgeCombatText : ModSystem
	{
		private const int NoText = 100;   // what CombatText.NewText returns when it made no text (tModLoader IL: ldc.i4.s 100)

		private static Player _scoped;
		private static int _depth;

		/// <summary>Floating numbers not made for a fighter since the mod loaded (log and lab).</summary>
		public static int Hidden;

		public override void Load()
		{
			On_Player.Hurt_HurtInfo_bool += HurtInfoDetour;
			On_Player.UpdateLifeRegen += LifeRegenDetour;
			On_Player.HealEffect += HealEffectDetour;
			On_CombatText.NewText_Rectangle_Color_int_bool_bool += NewTextDetour;
		}

		public override void Unload()
		{
			On_Player.Hurt_HurtInfo_bool -= HurtInfoDetour;
			On_Player.UpdateLifeRegen -= LifeRegenDetour;
			On_Player.HealEffect -= HealEffectDetour;
			On_CombatText.NewText_Rectangle_Color_int_bool_bool -= NewTextDetour;
			_scoped = null;
			_depth = 0;
		}

		/// <summary>True when this player's own floating numbers are hidden now: a Melee fighter the mod moves.</summary>
		public static bool Hides(Player p)
		{
			if (p == null || !p.active || !p.TryGetModPlayer(out MeleePlayer mp))
				return false;
			return FighterCombatText.Hides(mp.MeleeModeActive, mp.HostOwnsMovement);
		}

		// The scope (no closure: UpdateLifeRegen runs every tick for every player).
		private static Player Enter(Player self)
		{
			Player outer = _scoped;
			_scoped = self;
			_depth++;
			return outer;
		}

		private static void Exit(Player outer)
		{
			_depth--;
			_scoped = outer;
		}

		private static void HurtInfoDetour(On_Player.orig_Hurt_HurtInfo_bool orig, Player self, Player.HurtInfo info, bool quiet)
		{
			if (!Hides(self))
			{
				orig(self, info, quiet);
				return;
			}
			Player outer = Enter(self);
			try { orig(self, info, quiet); }
			finally { Exit(outer); }
		}

		private static void LifeRegenDetour(On_Player.orig_UpdateLifeRegen orig, Player self)
		{
			if (!Hides(self))
			{
				orig(self);
				return;
			}
			Player outer = Enter(self);
			try { orig(self); }
			finally { Exit(outer); }
		}

		private static void HealEffectDetour(On_Player.orig_HealEffect orig, Player self, int healAmount, bool broadcast)
		{
			if (!Hides(self))
			{
				orig(self, healAmount, broadcast);
				return;
			}
			Player outer = Enter(self);
			try { orig(self, healAmount, broadcast); }
			finally { Exit(outer); }
		}

		private static int NewTextDetour(On_CombatText.orig_NewText_Rectangle_Color_int_bool_bool orig, Rectangle location, Color color, int amount,
		                                 bool dramatic, bool dot)
		{
			Player p = _scoped;
			if (_depth > 0 && p != null
			    && FighterCombatText.IsPlayersOwn(location.X, location.Y, location.Width, location.Height, (int)p.position.X, (int)p.position.Y, p.width, p.height))
			{
				Hidden++;
				return NoText;
			}
			return orig(location, color, amount, dramatic, dot);
		}
	}
}
