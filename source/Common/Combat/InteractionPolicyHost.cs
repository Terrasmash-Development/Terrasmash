// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using Terraria;
using Terraria.ModLoader;
using MeleeTerraria.Common.Engine;
using static MeleeTerraria.Common.Combat.InteractionPolicy;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// R29 / D11 / D12 wiring (task g4-cpu-npc-isolation): reads the host's facts (the match plan's roles, a projectile's
	/// provenance, the engine's item list) and asks <see cref="InteractionPolicy"/>. Its consumers, each BEFORE any effect:
	///  - Terraria -> fighter: HitBridgeDummies (an enemy's swing and contact, hostile projectiles) and HitBridge.OfferTo (every
	///    Terraria hit offered to any fighter: the last gate before the arbiter spends, queues or samples a status);
	///  - fighter -> Terraria: HitBridge.AfterEngineStep (the capsules of slots 1..3 and of every item, before TryStrike);
	///  - the rest: LocalParticipantSystem (NPC targeting: the registry publishes only who passes Target), AutoAimSystem (Aim),
	///    MeleeHeartActors (Heal / Loot: the hearts enemies drop).
	/// A rejection is counted by reason and logged once per kind of thing; it is a diagnostic, never a receipt (nothing applied).
	/// </summary>
	public static class InteractionPolicyHost
	{
		/// <summary>Rejected checks by <see cref="Reason"/> (the gates that report them: OfferTo, items, untraced projectiles).</summary>
		public static readonly int[] Rejections = new int[ReasonCount];

		private static readonly HashSet<string> _logged = new();
		private static readonly ItemProvenance _items = new();
		private static bool _anyNonHuman;
		private static EngineSession _observedSession;
		private static int _observedSpawns;
		private static uint _observedFrame;

		/// <summary>A new world or a mod reload (HitBridge.Reset).</summary>
		public static void Reset()
		{
			Array.Clear(Rejections);
			_logged.Clear();
			_items.Reset();
			_anyNonHuman = false;
			_observedSession = null;
		}

		/// <summary>The role of engine slot <paramref name="slot"/> in the current match plan (slot 0: the local player, human).</summary>
		public static Role RoleOf(EngineSession s, int slot)
			=> slot == 0 ? Role.Human : s == null ? Role.Unknown : InteractionPolicy.RoleOf(slot, s.HasOther(slot), s.IsHuman(slot), s.IsDummy(slot));

		/// <summary>True when a fighter that is not a declared human (a CPU dummy, the lab rival) is in the match.</summary>
		public static bool AnyNonHuman(EngineSession s)
		{
			if (s == null)
				return false;
			for (int slot = 1; slot < MaxSlots; slot++)
				if (s.HasOther(slot) && RoleOf(s, slot) != Role.Human)
					return true;
			return false;
		}

		/// <summary>Permissions captured for this session. Closed (the default) is an empty value, and every verdict stays today's.</summary>
		public static CpuEnemyPermissions Permissions(EngineSession s, int slot)
			=> !CpuEnemySession.Open || s == null ? default : CpuEnemySession.ForRole(RoleOf(s, slot));

		/// <summary>True when this slot's outgoing hits use the human PvE curve (an authorized CPU). False leaves <see cref="HumanBalance.Applies"/>.</summary>
		public static bool CpuBalance(EngineSession s, int slot) => Permissions(s, slot).Balance;

		/// <summary>
		/// Balance for this capsule. A live owner uses <see cref="CpuBalance(EngineSession, int)"/>. An ownerless article uses the
		/// last explicit owner's permission, the same resolution as <see cref="ItemMayStrike"/>. Closed session, a gap, or a
		/// recycled slot: false, so damage and burn stay on the curve from before this option.
		/// </summary>
		public static bool CpuBalance(EngineSession s, in MtbHitbox h)
		{
			if (h.OwnerKind != HitBridgeNative.OwnerItem || h.OwnerSlot >= 0)
				return CpuBalance(s, h.OwnerSlot);
			if (_items.TryLastOwner(h.ItemUid, out int lastSlot, out Role lastRole))
				return CpuEnemyPolicy.PermissionForLastOwner(CpuEnemySession.Open, lastSlot, lastRole, RoleOf(s, lastSlot)).Balance; // cpu-enemies-balance-host
			return false;
		}

		/// <summary>Enemy contact, charges and continuous projectiles. A human as before (slot 0, the local player, is one: nana-hits asks for P1's Nana); an authorized CPU too; otherwise only a human.</summary>
		public static bool NpcBody(EngineSession s, int slot)
			=> s != null && CpuEnemyPolicy.BodyMeets(slot == 0 || s.IsHuman(slot), Permissions(s, slot).AllowsFighterNpc(Operation.Contact));

		/// <summary>May slot's fighter and Terraria's enemies interact (either direction)? Quiet: per-frame filters ask this.</summary>
		public static bool MeetsNpcs(EngineSession s, int slot, Operation op) => FighterAndNpc(RoleOf(s, slot), op, Permissions(s, slot)).Allowed;

		/// <summary>A projectile's origin now: the provenance it was born with (kept through owner changes and splits), or the
		/// environment's when Terraria flags an untraced one as a trap.</summary>
		public static Origin OriginOf(Projectile p)
			=> p == null ? Origin.Unknown : Effective(p.GetGlobalProjectile<HitBridgeProjectile>().Origin, p.trap);

		/// <summary>
		/// HitBridgeDummies, before any collision test: may this hostile projectile meet slot's fighter? A CPU fighter meets only
		/// the environment's. An untraced one is logged once per type (D12 UNKNOWN).
		/// </summary>
		public static bool ProjectileMeets(EngineSession s, int slot, Projectile p)
		{
			Origin origin = OriginOf(p);
			Verdict v = TerrariaOnFighter(origin, RoleOf(s, slot), Operation.Projectile, Permissions(s, slot));
			if (!v.Allowed && origin == Origin.Unknown)
				LogOnce(v, Operation.Projectile, $"projectile type {p.type}");
			return v.Allowed;
		}

		/// <summary>The origin of a source offered to the arbiter. A projectile is found by index AND serial: a recycled index is Unknown.</summary>
		public static Origin OriginOf(in HitSourceId id)
		{
			switch (id.Kind)
			{
				case HitBridgeLogic.KindNpc:
					return Origin.Npc;
				case HitBridgeLogic.KindEnvironment:
					return Origin.Environment;
				case HitBridgeLogic.KindProjectile:
					if ((uint)id.Index < (uint)Main.maxProjectiles)
					{
						Projectile p = Main.projectile[id.Index];
						if (p.active && p.GetGlobalProjectile<HitBridgeProjectile>().Serial == id.Serial)
							return OriginOf(p);
					}
					return Origin.Unknown;
				default:
					return Origin.Unknown;
			}
		}

		/// <summary>HitBridge.OfferTo's gate, for every Terraria hit and every victim: may it be offered at all?</summary>
		public static bool MayOffer(int slot, in HitSourceId id)
		{
			Origin origin = OriginOf(in id);
			Operation op = id.Kind == HitBridgeLogic.KindNpc ? Operation.Contact
				: id.Kind == HitBridgeLogic.KindProjectile ? Operation.Projectile : Operation.Hazard;
			Verdict v = TerrariaOnFighter(origin, RoleOf(EngineDriver.Session, slot), op, Permissions(EngineDriver.Session, slot));
			if (!v.Allowed)
				Note(v, op, $"slot {slot} <- {WhatOf(in id)}");
			return v.Allowed;
		}

		private static string WhatOf(in HitSourceId id)
		{
			if (id.Kind == HitBridgeLogic.KindNpc && (uint)id.Index < (uint)Main.maxNPCs)
				return $"npc type {Main.npc[id.Index].type}";
			if (id.Kind == HitBridgeLogic.KindProjectile && (uint)id.Index < (uint)Main.maxProjectiles)
				return $"projectile type {Main.projectile[id.Index].type}";
			return id.ToString();
		}

		/// <summary>
		/// HitBridge.AfterEngineStep, before the item capsules strike: this step's WHOLE item list (owners, for provenance). Not the
		/// session's copy: that one keeps only the first <see cref="EngineSession.MaxItems"/> and is empty when the read fails, and
		/// an absence there proves nothing (review R1-01). Whether this read was complete goes to the tracker.
		/// </summary>
		public static void ObserveItems(EngineSession s)
		{
			if (ReferenceEquals(_observedSession, s) && _observedSpawns == s.Spawns && _observedFrame == s.State.Frame) return;
			_observedSession = s; _observedSpawns = s.Spawns; _observedFrame = s.State.Frame;
			_anyNonHuman = AnyNonHuman(s);
			_items.Begin(s, s.Spawns);
			int n = ReadAllItems(out bool complete);
			for (int i = 0; i < n; i++)
				_items.Observe(_list[i].Uid, _list[i].Kind, _list[i].OwnerSlot, RoleOf(s, _list[i].OwnerSlot));
			_items.EndObserve(complete);
		}

		/// <summary>Items one provenance read may hold; a longer list is read cut (incomplete), never trusted for absence.</summary>
		public const int MaxTrackedItems = 4096;

		private static MtbItemState[] _list = new MtbItemState[EngineSession.MaxItems];

		/// <summary>
		/// mtb_read_items after the step: count first (consumes nothing), the buffer grows to the count, then copy. Pure reads, the
		/// same the session makes. Returns how many items are in <see cref="_list"/>; <paramref name="complete"/> per
		/// <see cref="ItemListComplete"/>.
		/// </summary>
		private static int ReadAllItems(out bool complete)
		{
			int total = MeleeCore.ReadItems(null, 0);
			int got = 0;
			if (total > 0)
			{
				if (total > _list.Length && _list.Length < MaxTrackedItems)
					_list = new MtbItemState[Math.Min(MaxTrackedItems, Math.Max(total, _list.Length * 2))];
				got = MeleeCore.ReadItems(_list, _list.Length);
			}
			complete = ItemListComplete(total, got, _list.Length);
			return total > 0 && got > 0 ? Math.Min(got, _list.Length) : 0;
		}

		/// <summary>May this item capsule strike Terraria's enemies? (After <see cref="ObserveItems"/> of the same step.)</summary>
		public static bool ItemMayStrike(EngineSession s, in MtbHitbox h)
		{
			CpuEnemyPermissions perm = Permissions(s, h.OwnerSlot);
			// Ownerless: the last explicit owner's permission, not the empty permission of slot -1. A gap hides that owner.
			if (h.OwnerSlot < 0 && _items.TryLastOwner(h.ItemUid, out int lastSlot, out Role lastRole))
				perm = CpuEnemyPolicy.PermissionForLastOwner(CpuEnemySession.Open, lastSlot, lastRole, RoleOf(s, lastSlot));
			Verdict v = _items.MayStrikeNpc(h.ItemUid, h.OwnerSlot, RoleOf(s, h.OwnerSlot), _anyNonHuman, perm);
			if (!v.Allowed)
				Note(v, Operation.Item, $"item kind {_items.KindOf(h.ItemUid)} of slot {h.OwnerSlot}");
			return v.Allowed;
		}

		private static void Note(Verdict v, Operation op, string what)
		{
			Rejections[(int)v.Reason]++;
			LogOnce(v, op, what);
		}

		private static void LogOnce(Verdict v, Operation op, string what)
		{
			if (_logged.Count < 256 && _logged.Add($"{v.Reason}|{op}|{what}"))
				ModContent.GetInstance<MeleeTerraria>()?.Logger.Info($"[r29] {op} {what}: rejected, {Describe(v.Reason)} (logged once)");
		}
	}
}
