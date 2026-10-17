// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Terraria;
using Terraria.ID;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>Terraria facts for the normalized hit. Shared-health segments use the root's scaled lifeMax and victim key.</summary>
	public static class NpcDamageProfile
	{
		private sealed class Profile
		{
			public int Key, Life, Type, Width, Height, Anchor = -1;
			public bool Boss;
		}
		private sealed class Slot
		{
			public NPC Npc;
			public bool Active;
			public Profile Own, Shared, Eater;
			public int SharedIndex = -1;
		}
		// Cache by NPC identity, including Terraria's extra sentinel slot. NPC types are never slot indices.
		private static readonly Dictionary<int, Slot> Slots = new();
		private static int _nextKey;
		public static void Reset() { Slots.Clear(); _nextKey = 0; }
		// NPC.NewNPC can reuse an object/slot between snapshots. OnSpawn distinguishes that lifetime.
		public static void OnSpawn(NPC npc) => Slots[npc.whoAmI] = null;
		private static Profile NewProfile() => new Profile { Key = --_nextKey };
		private static Slot State(NPC npc)
		{
			Slots.TryGetValue(npc.whoAmI, out Slot s);
			if (s == null || !ReferenceEquals(s.Npc, npc) || (!s.Active && npc.active))
				Slots[npc.whoAmI] = s = new Slot { Npc = npc, Own = NewProfile() };
			s.Active = npc.active;
			if (npc.active || s.Own.Life == 0)
			{
				s.Own.Life = npc.lifeMax; s.Own.Type = npc.type; s.Own.Boss = npc.boss;
				s.Own.Width = npc.width; s.Own.Height = npc.height;
			}
			return s;
		}
		private static Profile Resolve(NPC npc)
		{
			Slot s = State(npc);
			if (IsEater(npc.type)) return s.Eater ?? s.Own;
			if (npc.realLife < 0 || npc.realLife >= Main.maxNPCs) { s.Shared = null; s.SharedIndex = -1; return s.Own; }
			// Keep the original root profile even after death or reuse of its Terraria slot.
			if (s.Shared == null || s.SharedIndex != npc.realLife)
			{
				s.Shared = State(Main.npc[npc.realLife]).Own;
				s.SharedIndex = npc.realLife;
			}
			Slots.TryGetValue(npc.realLife, out Slot root);
			if (root != null && ReferenceEquals(root.Own, s.Shared)) State(root.Npc);
			return s.Shared;
		}

		public static bool IsEater(int type) => type == NPCID.EaterofWorldsHead || type == NPCID.EaterofWorldsBody || type == NPCID.EaterofWorldsTail;

		public static void Snapshot()
		{
			// Only gameplay slots participate; Main.npc also contains the non-gameplay sentinel at maxNPCs.
			for (int i = 0; i < Main.maxNPCs; i++) State(Main.npc[i]);
			for (int i = 0; i < Main.maxNPCs; i++)
			{
				NPC n = Main.npc[i];
				if (n.active && !IsEater(n.type)) Resolve(n);
			}
			var chains = new List<List<int>>();
			var seen = new bool[Main.maxNPCs];
			for (int i = 0; i < Main.maxNPCs; i++)
			{
				if (seen[i] || !Main.npc[i].active || !IsEater(Main.npc[i].type)) continue;
				var chain = new List<int>(); var pending = new Stack<int>(); pending.Push(i); seen[i] = true;
				while (pending.Count > 0)
				{
					int index = pending.Pop(); chain.Add(index); NPC n = Main.npc[index];
					// Eater uses independent life and reciprocal follower/previous links, not realLife.
					for (int link = 0; link < 2; link++)
					{
						if ((link == 0 && n.type == NPCID.EaterofWorldsTail) || (link == 1 && n.type == NPCID.EaterofWorldsHead)) continue;
						float value = n.ai[link];
						if (value < 0 || value >= Main.maxNPCs || value != (int)value) continue;
						int other = (int)value; NPC neighbor = Main.npc[other];
						if (other == index || seen[other] || !neighbor.active || !IsEater(neighbor.type)) continue;
						if (neighbor.ai[1 - link] != index) continue;
						if ((link == 0 && neighbor.type == NPCID.EaterofWorldsHead) || (link == 1 && neighbor.type == NPCID.EaterofWorldsTail)) continue;
						seen[other] = true; pending.Push(other);
					}
				}
				chains.Add(chain);
			}
			var owners = new Dictionary<Profile, int>();
			var split = new HashSet<Profile>();
			for (int c = 0; c < chains.Count; c++) foreach (int i in chains[c])
			{
				Profile old = Slots[i].Eater;
				if (old != null)
				{
					if (!owners.ContainsKey(old)) owners.Add(old, c);
					else if (owners[old] != c) split.Add(old);
					if (i == old.Anchor) owners[old] = c;
				}
			}
			for (int c = 0; c < chains.Count; c++)
			{
				Profile profile = null; long total = 0;
				foreach (int i in chains[c])
				{
					total += Main.npc[i].lifeMax;
					Profile old = Slots[i].Eater;
					if (old != null && owners[old] == c) profile = old;
				}
				if (profile == null) profile = NewProfile();
				if (!chains[c].Contains(profile.Anchor))
				{
					profile.Anchor = chains[c][0];
					foreach (int i in chains[c]) if (Main.npc[i].type == NPCID.EaterofWorldsHead) { profile.Anchor = i; break; }
				}
				// A split partitions the budget too; neither branch includes the other branch's life.
				if (split.Contains(profile)) profile.Life = 0;
				// One surviving chain retains its budget when only its head/tail dies.
				profile.Life = Math.Max(profile.Life, (int)Math.Min(int.MaxValue, total));
				foreach (int i in chains[c]) Slots[i].Eater = profile;
			}
		}

		public static NPC Root(NPC npc)
			=> npc.realLife >= 0 && npc.realLife < Main.maxNPCs
				? Main.npc[npc.realLife] : npc;

		public static int VictimKey(NPC npc) => Resolve(npc).Key;
		public static int LifeMax(NPC npc) => Resolve(npc).Life;

		internal static bool TypeFlag(bool[] flags, int type) => (uint)type < (uint)flags.Length && flags[type];

		public static bool Miniboss(int type) => type == NPCID.Mothron || type == NPCID.Paladin || type == NPCID.IceGolem
			|| type == NPCID.SandElemental || type == NPCID.GoblinSummoner || type == NPCID.PirateShip
			|| type == NPCID.MartianSaucer || type == NPCID.MartianSaucerCore || type == NPCID.MourningWood
			|| type == NPCID.Pumpking || type == NPCID.Everscream || type == NPCID.SantaNK1 || type == NPCID.IceQueen
			|| type == NPCID.BigMimicCorruption || type == NPCID.BigMimicCrimson || type == NPCID.BigMimicHallow
			|| type == NPCID.DD2DarkMageT1 || type == NPCID.DD2DarkMageT3 || type == NPCID.DD2OgreT2 || type == NPCID.DD2OgreT3;

		/// <summary>The damage categories' boss/miniboss facts, without treating large ordinary enemies as minibosses.</summary>
		public static bool IsBossOrMiniboss(NPC npc)
		{
			Profile root = Resolve(npc);
			return npc.boss || root.Boss || IsEater(npc.type)
				|| TypeFlag(NPCID.Sets.ShouldBeCountedAsBoss, npc.type) || TypeFlag(NPCID.Sets.ShouldBeCountedAsBoss, root.Type)
				|| Miniboss(npc.type) || Miniboss(root.Type)
				|| TypeFlag(NPCID.Sets.DangerThatPreventsOtherDangers, npc.type) || TypeFlag(NPCID.Sets.DangerThatPreventsOtherDangers, root.Type);
		}

		public static NpcDamageNormalization.Category Category(NPC npc)
		{
			Profile root = Resolve(npc);
			bool counted = IsEater(npc.type) || TypeFlag(NPCID.Sets.ShouldBeCountedAsBoss, root.Type);
			bool miniboss = Miniboss(root.Type) || (!root.Boss && !counted && TypeFlag(NPCID.Sets.DangerThatPreventsOtherDangers, root.Type));
			// round 4: the class of the life before the Boss Rush players' multiplier (The Hungry stays Normal with four fighters)
			return NpcDamageNormalization.Classify(root.Boss, counted, miniboss, BaseLife(npc, root.Life), root.Width, root.Height);
		}

		/// <summary>N12 R2/R3: vanilla pieces of a boss with their own health (tModLoader metadata, 2026-10-15). Hooks, blades and
		/// eyes that are always dontTakeDamage, Wall of Flesh eyes (realLife = the Wall) and summoned minions (Creepers,
		/// Servants, Destroyer probes, bees, leech blobs) are not listed.</summary>
		public static bool BossPart(int type)
			=> type == NPCID.SkeletronHand            // Skeletron's two hands
			|| type == NPCID.PrimeCannon              // Skeletron Prime arm
			|| type == NPCID.PrimeSaw                 // Skeletron Prime arm
			|| type == NPCID.PrimeVice                // Skeletron Prime arm
			|| type == NPCID.PrimeLaser               // Skeletron Prime arm
			|| type == NPCID.GolemHead                // Golem's attached head (the detached GolemHeadFree is dontTakeDamage)
			|| type == NPCID.GolemFistLeft            // Golem fist
			|| type == NPCID.GolemFistRight           // Golem fist
			|| type == NPCID.PlanterasTentacle        // Plantera's phase-two tentacles (PlanterasHook is dontTakeDamage)
			|| type == NPCID.MartianSaucerTurret      // Martian Saucer gun turrets
			|| type == NPCID.MartianSaucerCannon      // Martian Saucer deathray cannon
			|| type == NPCID.PirateShipCannon         // Flying Dutchman cannons
			|| type == NPCID.TheHungry                // R3: the Wall of Flesh's tethered mouths (own life, no realLife link)
			|| type == NPCID.TheHungryII              // R4: the free flyer a dead Hungry leaves, also part of the Wall fight
			|| PartOverBoss(type);                    // R3: Moon Lord's head and hands

		/// <summary>N12 R3: boss pieces that vanilla flags boss = true but the user wants at the part scale: Moon Lord's head and
		/// hands (their eyes take the hits; the True Eyes they release are dontTakeDamage). Moon Lord's core stays a boss.</summary>
		public static bool PartOverBoss(int type) => type == NPCID.MoonLordHead || type == NPCID.MoonLordHand;

		/// <summary>N12: the one multiplier for this victim. Bosses and minibosses (segments included) use the boss scale, boss
		/// parts the part scale, every other enemy, large ones included, the normal scale. Size never makes a boss.
		/// boss-damage-norm: the boss and part scales are multiplied by the boss's <see cref="BossFactor"/>.
		/// g20: Lunar pillar toughness is not part of this scale; <see cref="NormalizedDamage"/> divides by it.</summary>
		public static float DamageScale(NPC npc, HitBridgeConfig cfg)
		{
			// N12 R2: the user wants the Martian Probe as a normal enemy here, although vanilla lists it as a danger. Only the
			// outgoing damage scale changes; camera, element effects and incoming reactions still call IsBossOrMiniboss.
			// R3: Moon Lord's head and hands are boss = true in vanilla; for this scale only they are parts, checked first.
			if (PartOverBoss(npc.type)) return cfg.FighterToBossPartDamageScale * BossFactor(npc, cfg);
			if (npc.type != NPCID.MartianProbe && IsBossOrMiniboss(npc)) return cfg.FighterToBossDamageScale * BossFactor(npc, cfg);
			// round 3 (research G12): a known mod part (Ravager's head and limbs) is a boss part while the normalization is on
			return BossPart(npc.type) || (cfg.NormalizeBossDamage && BossDamageNormalization.IsKnownPart(npc.type))
				? cfg.FighterToBossPartDamageScale * BossFactor(npc, cfg) : cfg.FighterToNpcDamageScale;
		}

		/// <summary>boss-damage-norm: the per-boss factor (<see cref="BossDamageNormalization"/>); a part or a segment takes its boss's.
		/// 1 with "Normalize Damage To Bosses" off, for minibosses, event bosses and the vanilla NPCs the table does not list. A mod
		/// NPC of a known encounter takes the encounter's; any other mod boss (boss = true, or a segment of one) goes by its
		/// progression or its life, except life-1 decoys and Boss Checklist's minibosses.</summary>
		public static float BossFactor(NPC npc, HitBridgeConfig cfg)
		{
			if (!cfg.NormalizeBossDamage) return 1f;
			Profile root = Resolve(npc);
			if (BossDamageNormalization.TryVanilla(npc.type, out float factor) || BossDamageNormalization.TryVanilla(root.Type, out factor)) return factor;
			if (root.Type < NPCID.Count) return 1f;
			if (BossDamageNormalization.TryKnown(npc.type, root.Type, out factor)) return factor;
			if (!(npc.boss || root.Boss) || root.Life <= 1 || BossDamageNormalization.IsModdedMiniboss(root.Type)) return 1f;
			NPC r = Root(npc);
			return BossDamageNormalization.ModdedFactor(root.Type, BaseLife(npc, root.Life), !r.noGravity && r.realLife < 0);
		}

		/// <summary>N12: the bridge skips Melee-to-enemy hits only when every scale is 0 (or NaN).</summary>
		public static bool AnyDamageScale(HitBridgeConfig cfg) => cfg.FighterToNpcDamageScale > 0f
			|| cfg.FighterToBossDamageScale > 0f || cfg.FighterToBossPartDamageScale > 0f;

		/// <summary>g20-pillars-x3: the four Lunar pillars. Shield and kill credit stay in <see cref="NpcEventCredit"/>.</summary>
		public static bool LunarPillar(int type)
			=> type == NPCID.LunarTowerSolar || type == NPCID.LunarTowerVortex
			|| type == NPCID.LunarTowerNebula || type == NPCID.LunarTowerStardust;

		/// <summary>Divisor of one hit's damage scale. 1 unless <paramref name="type"/> is a Lunar pillar and <paramref name="toughness"/>
		/// is finite and positive (1 = today's damage; 0, negative and non-finite stay today's damage).</summary>
		public static float LunarPillarDivisor(int type, float toughness)
			=> LunarPillar(type) && float.IsFinite(toughness) && toughness > 0f ? toughness : 1f;

		/// <summary>The Terraria damage of one Melee hit on this victim; native capsules and <see cref="Strike"/> both use it, so
		/// the scale is applied once, before rounding. Round 4: divided by the Boss Rush players' multiplier of the victim's root, so a
		/// boss whose max life is x m takes x m hits. g20: a Lunar pillar is also divided by <see cref="LunarPillarDivisor"/>.</summary>
		public static int NormalizedDamage(NPC npc, float meleeDamage, HitBridgeConfig cfg, bool human = true)
			=> NpcDamageNormalization.Damage(LifeMax(npc), meleeDamage, cfg.ReferenceMoveDamage,
				cfg.HitsFor(Category(npc)), DamageScale(npc, cfg) * (human ? cfg.OutgoingDifficultyScale() : 1f) / PlayerLifeOf(Root(npc))
					/ LunarPillarDivisor(npc.type, cfg.LunarPillarToughness));

		// ---------------------------------------------------------------- round 4: the Boss Rush's life per extra fighter

		// The multiplier each scaled NPC got at its SetDefaults (BossRushPlayerLife), by NPC object: a new SetDefaults (a new
		// spawn, a reused object, a transform) writes it again. Absent = 1.
		private static readonly ConditionalWeakTable<NPC, StrongBox<float>> PlayerLife = new();

		/// <summary>1 + perExtraPlayer x (fighters - 1); fighters clamped to 1..4; an invalid or negative per-player value is 0 (off).</summary>
		public static float PlayerLifeMultiplier(int fighters, float perExtraPlayer)
		{
			if (!float.IsFinite(perExtraPlayer) || perExtraPlayer <= 0f) return 1f;
			return 1f + perExtraPlayer * (Math.Clamp(fighters, 1, 4) - 1);
		}

		/// <summary>What the multiplier scales: bosses, worm segments with their own life (the Eater), minibosses, the counted-as-boss
		/// set and the boss parts (vanilla and known mod parts). Shared-life segments (realLife) follow their root; minions never;
		/// round 5: never a Fixed fight (Moon Lord: its core, head, hands and True Eyes keep their life with any number of fighters).</summary>
		public static bool ScalesWithPlayers(NPC npc)
			=> (npc.boss || IsEater(npc.type) || TypeFlag(NPCID.Sets.ShouldBeCountedAsBoss, npc.type) || Miniboss(npc.type)
				|| BossPart(npc.type) || BossDamageNormalization.IsKnownPart(npc.type)) && !BossDamageNormalization.IsFixed(npc.type);

		/// <summary>From SetDefaults (before Terraria's own difficulty scaling): max life x m and the multiplier remembered; m <= 1 forgets it.</summary>
		public static void ApplyPlayerLife(NPC npc, float m)
		{
			if (npc == null) return;
			PlayerLife.Remove(npc);
			if (!(m > 1f)) return;
			npc.lifeMax = (int)Math.Min(int.MaxValue, Math.Round(npc.lifeMax * (double)m));
			PlayerLife.Add(npc, new StrongBox<float>(m));
		}

		/// <summary>The players' multiplier this NPC got (1 = none).</summary>
		public static float PlayerLifeOf(NPC npc) => npc != null && PlayerLife.TryGetValue(npc, out StrongBox<float> m) ? m.Value : 1f;

		private static int BaseLife(NPC npc, int life) => (int)Math.Round(life / (double)PlayerLifeOf(Root(npc)));

		/// <summary>Grab/pummel and the C# fallback use the same health conversion as native hit capsules.</summary>
		public static void Strike(NPC npc, float meleeDamage, int direction)
		{
			var cfg = HitBridgeConfig.Instance;
			Snapshot();
			int damage = NormalizedDamage(npc, meleeDamage, cfg);
			if (damage <= 0) return;
			var mods = npc.GetIncomingStrikeModifiers(Terraria.ModLoader.DamageClass.Default, direction);
			mods.DefenseEffectiveness *= 0f;
			var info = mods.ToHitInfo(damage, false, 0f, damageVariation: false);
			info.Damage = damage;
			info.HideCombatText = true;   // user request U03: no floating damage number for a Melee fighter's hit (see HitBridge.Strike)
			npc.StrikeNPC(info);
		}
	}
}
