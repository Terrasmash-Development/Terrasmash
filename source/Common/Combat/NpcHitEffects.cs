// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>Host NPC effects on an accepted, activation-deduplicated Melee hit.</summary>
	internal static class NpcHitEffects
	{
		internal const int DisableTicks = 120;
		internal const int FireTicks = 180;
		internal const int StunnedTicks = 120; // Mewtwo's Confusion (a grab: Melee has no victim timer for it) and the fallback.

		// U14: Melee's sleep timer, in frames (= Terraria ticks, both run at 60). ftCo_DamageSong.c inlineA0 (ftCo_800C318C), with
		// PlCo.dat ftCommonData x624..x644: percent * 2 + (8 * (9 - handicap) + 50 + 15 * (4 - (bigLoser + 1))) = percent * 2 + 95 at the
		// default handicap 9 and no big-loser flag, times 4 for element 7 (Sleep). Measured in the real engine at 0, 50 and 100 %
		// (product-builds/u14-sleep-visual/host): 95, 195 and 295 frames, then the victim's wake-up animation (60 frames, Jigglypuff's 76), not counted.
		// A Terraria NPC has no percent: the Hit Bridge's own stand-in for it, NpcReferencePercent (default 50), is used.
		internal const float SleepBaseTicks = 95f, SleepTicksPerPercent = 2f, SleepLongFactor = 4f, DefaultNpcPercent = 50f;

		// Melee HitElement (lb/forward.h): 1 Fire, 12 Disable, 13 Dark. Dark is the purple flame of Ganondorf's Warlock Punch, Gerudo
		// Dragon, Wizard's Foot and forward smash, of Mewtwo's Shadow Ball (item 112, Kirby's copy 144) and dark attacks, and of
		// Kirby's copy of Warlock Punch; no other fighter or item uses it (docs/HIT_BRIDGE.md, N04/N09).
		internal const uint ElementFire = 1, ElementNap = 6, ElementSleep = 7, ElementDisable = 12, ElementDark = 13;
		// ItemKind (it/forward.h) of Luigi's green fireball and of Kirby's copy of it. Both carry element 1 like Mario's fireball
		// (48, Kirby's copy 130), so only the item kind tells them apart (R26).
		internal const int ItemKindLuigiFire = 105, ItemKindKirbyLuigiFire = 132;

		/// <summary>
		/// The Terraria buff of a hit, or -1 when its element has none. <paramref name="itemKind"/> is the ItemKind behind an item
		/// capsule, or -1 for a fighter capsule and for an item whose kind is unknown (those keep the plain element effect).
		/// </summary>
		internal static int BuffFor(uint element, int itemKind)
		{
			switch (element)
			{
				case ElementNap:
				case ElementSleep:
					return ModContent.BuffType<Stunned>();
				case ElementDisable:
					return BuffID.Confused;
				case ElementDark:
					return BuffID.ShadowFlame;
				case ElementFire:
					return itemKind == ItemKindLuigiFire || itemKind == ItemKindKirbyLuigiFire ? BuffID.CursedInferno : BuffID.OnFire;
				default:
					return -1;
			}
		}

		/// <summary>U14: the sleep timer of a Nap (6) / Sleep (7) hit on something at <paramref name="percent"/> %.</summary>
		internal static int SleepTicks(uint element, float percent)
		{
			if (!float.IsFinite(percent)) percent = DefaultNpcPercent;
			float t = SleepBaseTicks + SleepTicksPerPercent * Math.Max(0f, percent);
			if (element == ElementSleep) t *= SleepLongFactor;
			return (int)Math.Ceiling(t);
		}

		internal static int TicksFor(int buff) => buff == ModContent.BuffType<Stunned>() ? StunnedTicks : buff == BuffID.Confused ? DisableTicks : FireTicks;

		/// <summary>boss-hits-debuffs-team: the <see cref="BossBurn"/> flame of a buff, -1 for a buff that is not a flame (Stunned, Confused).</summary>
		internal static int BurnOf(int buff)
			=> buff == BuffID.OnFire ? BossBurn.OnFire : buff == BuffID.ShadowFlame ? BossBurn.ShadowFlame : buff == BuffID.CursedInferno ? BossBurn.CursedInferno : -1;

		/// <summary><paramref name="human"/>: the hit was a human fighter's (HumanBalance), for a boss's burn (it converts like the hit).</summary>
		internal static void Apply(NPC npc, uint element, int itemKind = -1, bool confusion = false, float npcPercent = DefaultNpcPercent, bool human = true)
		{
			int buff = confusion ? ModContent.BuffType<Stunned>() : BuffFor(element, itemKind);
			// boss-hits-debuffs-team: a flame on a boss or miniboss burns a share of its pool (BossBurn); a stun or a confusion still never lands
			int burn = BurnOf(buff);
			if (burn >= 0 && NpcDamageProfile.IsBossOrMiniboss(npc))
			{
				BurnBoss(npc, buff, burn, human);
				return;
			}
			if (buff < 0 || !npc.active || npc.life <= 0 || npc.friendly || npc.townNPC
				|| npc.dontTakeDamage || npc.immortal || NpcDamageProfile.IsBossOrMiniboss(npc)
				|| (buff == ModContent.BuffType<Stunned>() && NpcDamageProfile.BossPart(npc.type))
				|| (uint)buff >= (uint)npc.buffImmune.Length || npc.buffImmune[buff])
				return;
			NPC target = NpcDamageProfile.Root(npc);
			if (!target.active || target.life <= 0 || target.dontTakeDamage || target.immortal
				|| target.friendly || target.townNPC
				|| (buff == ModContent.BuffType<Stunned>() && (NpcDamageProfile.IsBossOrMiniboss(target) || NpcDamageProfile.BossPart(target.type)))
				|| (uint)buff >= (uint)target.buffImmune.Length || target.buffImmune[buff])
				return;
			bool stun = buff == ModContent.BuffType<Stunned>(), sleep = stun && !confusion;
			target.AddBuff(buff, sleep ? SleepTicks(element, npcPercent) : TicksFor(buff));
			if (stun) target.GetGlobalNPC<NpcStunned>().MarkSleep(sleep);   // U14: only Sing's sleep gets Melee's Zzz
		}

		/// <summary>
		/// boss-hits-debuffs-team: a flame on a boss or miniboss (or a segment of one): the burn goes to its root (BossBurnNpc), with the same
		/// exclusions as a normal enemy's buff except the immunity: a boss immune to that buff burns all the same, only without the icon.
		/// When it is not immune it gets the buff too (the icon and Terraria's flames on the sprite; its flat damage is cancelled there).
		/// </summary>
		private static void BurnBoss(NPC npc, int buff, int burn, bool human)
		{
			if (!npc.active || npc.life <= 0 || npc.friendly || npc.townNPC || npc.dontTakeDamage || npc.immortal)
				return;
			NPC target = NpcDamageProfile.Root(npc);
			if (!target.active || target.life <= 0 || target.dontTakeDamage || target.immortal || target.friendly || target.townNPC)
				return;
			target.GetGlobalNPC<BossBurnNpc>().Start(burn, FireTicks, human);
			if ((uint)buff < (uint)target.buffImmune.Length && !target.buffImmune[buff])
				target.AddBuff(buff, FireTicks);
		}
	}

	/// <summary>
	/// boss-hits-debuffs-team: a boss's <see cref="BossBurn"/> in the game. Every update (ResetEffects) the flames count down; in the update a
	/// second ends, in Terraria's own damage-over-time step (UpdateLifeRegen, which Terraria skips while the NPC takes no damage), the
	/// second's Melee damage goes through NpcDamageProfile.NormalizedDamage and that much life is SUBTRACTED, as Terraria's own burn
	/// subtracts it (its floating number, and at 0 life its kill: life 1, then the instant-kill strike): never a StrikeNPC per tick, so no
	/// hit reaction, phase or rage of a mod's boss comes from it. While a flame of this burn is on, Terraria's flat damage of that same
	/// flame (onFire 8, onFire2 48, shadowFlame 30 of lifeRegen) is taken back, never past 0 (no heal): the burn is the damage, not both.
	/// Normal enemies never get a burn: they keep Terraria's buff and its flat damage (NpcHitEffects).
	/// </summary>
	public sealed class BossBurnNpc : GlobalNPC
	{
		public override bool InstancePerEntity => true;

		internal BossBurn Burn { get; private set; } = new();
		private bool _human = true;

		/// <summary>A copy of the NPC (NPC.Clone) never shares the boss's burn: it starts without one.</summary>
		public override GlobalNPC Clone(NPC from, NPC to)
		{
			var copy = (BossBurnNpc)base.Clone(from, to);
			copy.Burn = new BossBurn();
			return copy;
		}

		/// <summary>Terraria's lifeRegen of each flame (NPC.UpdateNPC_BuffApplyDOTs): On Fire, Shadowflame, Cursed Inferno.</summary>
		internal static int FlatRegen(int kind) => kind switch { BossBurn.OnFire => 8, BossBurn.ShadowFlame => 30, BossBurn.CursedInferno => 48, _ => 0 };

		internal void Start(int burn, int ticks, bool human)
		{
			Burn.Burn(burn, ticks);
			_human = human;
		}

		public override void ResetEffects(NPC npc) => Burn.Advance();

		public override void UpdateLifeRegen(NPC npc, ref int damage)
		{
			if (!Burn.Any && Burn.Due <= 0f)
				return;
			int flat = (npc.onFire && Burn.Burning(BossBurn.OnFire) ? FlatRegen(BossBurn.OnFire) : 0)
				+ (npc.shadowFlame && Burn.Burning(BossBurn.ShadowFlame) ? FlatRegen(BossBurn.ShadowFlame) : 0)
				+ (npc.onFire2 && Burn.Burning(BossBurn.CursedInferno) ? FlatRegen(BossBurn.CursedInferno) : 0);
			if (flat > 0 && npc.lifeRegen < 0)
				npc.lifeRegen = Math.Min(0, npc.lifeRegen + flat);
			float melee = Burn.Take();
			var cfg = HitBridgeConfig.Instance;
			if (melee <= 0f || cfg == null || npc.life <= 0 || npc.immortal)
				return;
			int loss = NpcDamageProfile.NormalizedDamage(npc, melee, cfg, _human);
			if (loss <= 0)
				return;
			npc.life -= loss;
			CombatText.NewText(npc.Hitbox, CombatText.LifeRegenNegative, loss, dramatic: false, dot: true);
			if (npc.life > 0)
				return;
			npc.life = 1;
			if (Main.netMode != NetmodeID.MultiplayerClient)
				npc.StrikeInstantKill();   // Terraria's StrikeNPCNoInteraction(9999) (internal): the same instant-kill strike, no player interaction
		}
	}
}
