// SPDX-License-Identifier: GPL-3.0-or-later
using Terraria;
using Terraria.ModLoader;
using MeleeTerraria.Common.Systems;

namespace MeleeTerraria.Common.Globals
{
	/// <summary>
	/// Town NPCs do not talk to a Melee fighter: no chat, so no shop, no petting, no rescuing a bound NPC (the user's
	/// rule: enemies, bosses and traps only). Main.HoverOverNPCs reads the right mouse button directly, not
	/// Player.controlUseTile, so the lockout's control clearing does not reach it; NPCLoader.CanChat is checked right
	/// before it opens the chat, and also decides which NPCs smart interact offers (NPCSmartInteractCandidateProvider).
	/// Enemies never chat, so returning false for every NPC changes nothing else.
	/// </summary>
	public class LockoutGlobalNPC : GlobalNPC
	{
		public override bool? CanChat(NPC npc) => TerrariaLockout.BlocksLocal ? false : null;
	}

	/// <summary>
	/// No grappling hook fires for a Melee fighter. Three layers, outermost first: the lockout clears the hook key
	/// (Player.controlHook), Player.QuickGrapple returns at ItemCheck_CheckCanUse (the match's CanUseItem is false), and
	/// this, the hook-specific check right after it (ProjectileLoader.CanUseGrapple, only called from QuickGrapple). The
	/// last one keeps hooks off even if the match ever lets some item be used.
	/// </summary>
	public class LockoutGlobalProjectile : GlobalProjectile
	{
		public override bool? CanUseGrapple(int type, Player player) => TerrariaLockout.Blocks(player) ? false : null;

		/// <summary>
		/// The safety net of the summon family: a minion, sentry or pet of the locked-out local player is removed the first
		/// time its AI would run, through Projectile.Kill() (the vanilla way), whatever made it. It is NOT the main block:
		/// killing what keeps being re-created would repeat R1's pattern (a spawn and an OnKill every frame). The places
		/// that create summons are closed first: TerrariaLockoutPlayer.DismissSummons on the frame the lockout starts, the
		/// minion and pet buffs deleted before every UpdateBuffs, UpdateArmorSets (Stardust Guardian, modded set bonuses),
		/// UpdatePet and UpdatePetLight skipped, and no item can be used. So in vanilla this never fires; it is there for a
		/// mod that summons from somewhere else (a ModPlayer hook, a projectile spawning its own pet). Grappling hooks
		/// (the way off a hook) and trap projectiles are neither minions, sentries nor pets, and this mod's own projectiles
		/// are never touched.
		/// </summary>
		public override bool PreAI(Projectile projectile)
		{
			if (projectile.owner != Main.myPlayer || !TerrariaLockout.IsLockedOutSummon(projectile))
				return true;
			projectile.Kill();
			return false;
		}
	}
}
