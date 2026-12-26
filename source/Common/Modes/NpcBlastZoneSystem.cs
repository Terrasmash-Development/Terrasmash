// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using MeleeTerraria.Common.Combat;
using MeleeTerraria.Common.Debug;

namespace MeleeTerraria.Common.Modes
{
	/// <summary>
	/// N03: with HitBridgeConfig.BlastZonesKONormalEnemies on (off by default) and the arena anchor placed (key G, or a match's
	/// anchor), an ordinary Terraria enemy that was inside the anchor's blast-zone box and then leaves it is KO'd. The box is
	/// the one the engine KOs the fighters with: Final Destination's blast-zone points 0x97 / 0x98 around the anchor
	/// (<see cref="MeleeModes.TryAnchorBox"/>: the points MeleeModes.SendAnchorPoints gives the engine with mtb_set_stage_points,
	/// in world pixels around the same AnchorOriginPx; MatchEnvironmentSystem's clean stage reads the same box). The rules and
	/// their state are Terraria-free (<see cref="NpcBlastZoneTracker"/>); this system samples the NPCs once per tick, after
	/// they moved, and makes the KO a normal Terraria kill: one StrikeNPC with HitInfo.InstantKill (HitEffect, checkDead,
	/// loot, banners, OnKill, the heart policy), without adding a player interaction of its own, so the kill is credited the
	/// way vanilla already recorded it (the fighter's own hits call PlayerInteraction through StrikeNPC). Single player only,
	/// like the engine and the hit bridge: the anchor is local, and a client must never kill NPCs. While
	/// <see cref="TeaserDebug.BlastZonesOff"/> is true the sample stays off, so no NPC is KO'd and the tracker forgets;
	/// false leaves this rule as it is, and the next sample uses it again.
	/// </summary>
	public class NpcBlastZoneSystem : ModSystem
	{
		/// <summary>Superseded (user, 2026-10-15): the KO needs the exit to happen during a fighter's launch (NpcMeleeLaunch.InFighterLaunch),
		/// not just any earlier hit, so enemies leaving by their own AI never die. Kept false and unused for reference.</summary>
		internal static readonly bool KoNeedsPlayerHit = false;

		internal static readonly NpcBlastZoneTracker Tracker = new(Main.maxNPCs);
		private static Action<bool> _onAnchor;
		private static Mod _mod;

		private static void Log(string s) => _mod?.Logger.Info("[npc blast zones] " + s);

		public override void Load()
		{
			_mod = Mod;
			_onAnchor = active =>
			{
				// placed, moved or removed: a new arena, nobody is KO'd by the change
				if (Tracker.Tracking)
					Log(active ? "the anchor was placed again: every enemy forgotten, nobody KO'd" : "the anchor was removed: every enemy forgotten, nobody KO'd");
				Tracker.Reset();
			};
			MeleeModes.AnchorChanged += _onAnchor;
		}

		public override void Unload()
		{
			if (_onAnchor != null)
				MeleeModes.AnchorChanged -= _onAnchor;
			_onAnchor = null;
			Tracker.Reset();
			_mod = null;
		}

		public override void OnWorldLoad() => Tracker.Reset();

		public override void OnWorldUnload() => Tracker.Reset();

		/// <summary>After the NPCs moved: one sample per NPC, and the KOs of this tick.</summary>
		public override void PostUpdateNPCs()
		{
			bool was = Tracker.Tracking;
			bool on = Main.netMode == NetmodeID.SinglePlayer && !Main.gameMenu && MeleeModes.AnchorActive
			          && HitBridgeConfig.Instance?.BlastZonesKONormalEnemies == true
			          && !TeaserDebugRules.SuppressesNpcBlastKo(TeaserDebug.BlastZonesOff);
			ArenaBox box = default;
			if (on && MeleeModes.TryAnchorBox(MeleeModes.PointBlastTopLeft, MeleeModes.PointBlastBottomRight, out Rectangle r))
				box = new ArenaBox(r.Left, r.Top, r.Right, r.Bottom);
			int epoch = Tracker.Epoch;
			if (!Tracker.BeginTick(on, box))
			{
				if (was)
					Log("off: every enemy forgotten, nobody KO'd");
				return;
			}
			if (!was || Tracker.Epoch != epoch)
				Log($"on: blast zones {Tracker.Box} (arena {Tracker.Epoch}); an enemy that appears outside must come in before leaving counts");
			for (int i = 0; i < Main.maxNPCs; i++)
			{
				NPC n = Main.npc[i];
				if (n == null || !n.active || n.life <= 0)
				{
					Tracker.Forget(i);
					continue;
				}
				if (!NpcBlastZoneRules.Eligible(Facts(n)))
					continue;   // kept, not sampled: its next sample is a discontinuity
				var s = new NpcBlastSample(ElementalNpcIdentity.GetSerial(n), n.Center.X, n.Center.Y, n.velocity.Length(),
				                           NpcMeleeLaunch.InFighterLaunch(n));
				if (Tracker.Observe(i, in s))
					KO(n);
			}
		}

		private static NpcBlastFacts Facts(NPC n)
		{
			int t = n.type;
			return new NpcBlastFacts
			{
				Friendly = n.friendly,
				Town = n.townNPC || Flag(NPCID.Sets.ActsLikeTownNPC, t) || Flag(NPCID.Sets.IsTownPet, t)
				       || Flag(NPCID.Sets.IsTownSlime, t) || Flag(NPCID.Sets.IsTownChild, t),
				Critter = Flag(NPCID.Sets.CountsAsCritter, t) || n.CountsAsACritter,
				Untouchable = n.dontTakeDamage || n.immortal,
				Segment = n.realLife >= 0 && n.realLife != n.whoAmI,
				Persistent = NPCLoader.SavesAndLoads(n),
				// The damage categories' boss / miniboss rule (segments' roots included), plus a boss head icon as
				// ArenaCleanup.IsBossLike reads it (lunar pillars, event minibosses).
				BossOrMiniboss = n.boss || NpcDamageProfile.IsBossOrMiniboss(n) || n.GetBossHeadTextureIndex() >= 0
				                 || ((uint)t < (uint)NPCID.Sets.BossHeadTextures.Length && NPCID.Sets.BossHeadTextures[t] >= 0),
				BossPart = BossPiece(t),
			};
		}

		private static bool Flag(bool[] set, int type) => (uint)type < (uint)set.Length && set[type];

		/// <summary>Vanilla boss pieces with their own health and no boss flag or realLife link: the list of N12 R2/R3
		/// (NpcDamageProfile.BossPart on branch task/n12-boss-damage; Moon Lord's head and hands are boss = true already).</summary>
		private static bool BossPiece(int type)
			=> type == NPCID.SkeletronHand || type == NPCID.PrimeCannon || type == NPCID.PrimeSaw || type == NPCID.PrimeVice
			|| type == NPCID.PrimeLaser || type == NPCID.GolemHead || type == NPCID.GolemFistLeft || type == NPCID.GolemFistRight
			|| type == NPCID.PlanterasTentacle || type == NPCID.MartianSaucerTurret || type == NPCID.MartianSaucerCannon
			|| type == NPCID.PirateShipCannon || type == NPCID.TheHungry || type == NPCID.MoonLordHead || type == NPCID.MoonLordHand;

		/// <summary>The KO: Terraria's own death of a struck NPC, once (the tracker hands each life over once).</summary>
		private static void KO(NPC n)
		{
			ArenaBox b = Tracker.Box;
			string side = NpcBlastZoneRules.Side(b, n.Center.X, n.Center.Y);
			int dir = n.Center.X < (b.Left + b.Right) * 0.5f ? -1 : 1;
			NPC.HitInfo hit = n.CalculateHitInfo(1, dir, false, 0f, DamageClass.Default, false);
			hit.InstantKill = true;       // as much damage as its life, no damage number
			hit.HideCombatText = true;
			hit.Knockback = 0f;
			n.StrikeNPC(hit, false, true);   // noPlayerInteraction: the interaction vanilla recorded decides the credit
			Log($"KO {side}: {n.FullName} (type {n.type}, #{n.whoAmI}) at ({n.Center.X:0}, {n.Center.Y:0}); " +
			    $"{(n.active && n.life > 0 ? "still alive (a hook refused the death)" : "dead")}; KOs so far {Tracker.KOs}");
		}
	}
}
