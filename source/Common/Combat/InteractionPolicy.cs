// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// R29 / D11 / D12 (task g4-cpu-npc-isolation): the ONE rule for what may touch a Melee fighter from Terraria's side and what
	/// a fighter may touch there. A CPU Melee fighter and a Terraria enemy never interact, in either direction -- "as if they were
	/// not on the same plane of existence": no targeting or aim, no contact or bodyblock, no damage, knockback, hitlag or status,
	/// no projectile or item of either side, no grab, inhale, reflect, heal or loot. The environment (terrain, platforms, lava,
	/// spikes, traps) still affects every fighter. Passing <see cref="CpuEnemyPermissions"/> (default: none) can allow combat hits
	/// only — strike, item, contact, projectile, status — for a declared CPU. Targeting, aim, grabs, inhales, reflects, body
	/// block, heal and loot are separate permissions and stay closed in this phase. Human fighters (P1, and P2-P4 when the match
	/// plan says human) keep every Terraria interaction. Melee against Melee (human or CPU) is the engine's and never asks here.
	///
	/// Roles are explicit data from the match plan (EngineSession.IsHuman / IsDummy), never "slot &gt; 0". D12: an origin that
	/// cannot be traced (no source, a modded source this file does not know, a recycled index, an ownerless item while a CPU is in
	/// the match) gives a CPU nothing and lets no CPU's thing through; an observed owner change (reflect, catch) transfers responsibility to the current fighter.
	/// Every consumer asks BEFORE any effect (InteractionPolicyHost wires them).
	/// THIS FILE MUST STAY TERRARIA-FREE: the synthetic tests compile it as it ships.
	/// </summary>
	public static class InteractionPolicy
	{
		/// <summary>Who a Melee fighter is. Unknown: the lab rival, a slot that does not exist, a contradictory plan.</summary>
		public enum Role : byte { Human, Cpu, Unknown }

		/// <summary>Where a Terraria thing (a hit, a projectile, a hazard) comes from.</summary>
		public enum Origin : byte { Unknown, Npc, Environment, Terrarian }

		/// <summary>The spawn source of a Terraria projectile, as the host adapter reads its IEntitySource.</summary>
		public enum Spawn : byte { None, Npc, Projectile, Terrarian, Tile, Other, WorldEvent }

		/// <summary>What is asked (the verdict never depends on it today; it names the path in the counters and the log).</summary>
		public enum Operation : byte { Target, Aim, Contact, Projectile, Hazard, Strike, Item, Status, Grab, Inhale, Reflect, Bodyblock, Heal, Loot }

		public enum Reason : byte { Human, Environment, CpuAndNpc, TerrariaNotEnvironment, UnknownOrigin, UnknownRole, CpuCombat }

		public const int ReasonCount = 7;

		/// <summary>Engine slots (slot 0 = the local player, 1..3 = the plan's fighters); HitBridgeLogic.MaxSlots.</summary>
		public const int MaxSlots = 4;

		public readonly struct Verdict
		{
			public readonly bool Allowed;
			public readonly Reason Reason;
			public Verdict(bool allowed, Reason reason) { Allowed = allowed; Reason = reason; }
			public override string ToString() => (Allowed ? "allow: " : "reject: ") + Describe(Reason);
		}

		private static Verdict Allow(Reason r) => new(true, r);
		private static Verdict Reject(Reason r) => new(false, r);

		public static string Describe(Reason r) => r switch
		{
			Reason.Human => "a human fighter keeps Terraria's rules",
			Reason.Environment => "the environment affects every fighter",
			Reason.CpuAndNpc => "R29: a CPU fighter and a Terraria enemy never interact",
			Reason.TerrariaNotEnvironment => "R29: only the environment of Terraria affects a CPU fighter",
			Reason.UnknownOrigin => "D12: UNKNOWN origin, no effect by default",
			Reason.CpuCombat => "Terrasmash: an authorized CPU and a Terraria enemy may hit each other",
			_ => "D12: the fighter's role is not a declared human",
		};

		/// <summary>
		/// What an authorized CPU may do with Terraria. Default (every flag false) is today's D11. Combat is hits both ways.
		/// Target, balance, heal and loot are separate so a later phase can open one without the others.
		/// </summary>
		public readonly struct CpuEnemyPermissions
		{
			public readonly bool Combat;
			public readonly bool Target;
			public readonly bool Balance;
			public readonly bool Heal;
			public readonly bool Loot;

			public CpuEnemyPermissions(bool combat, bool target, bool balance, bool heal, bool loot)
			{
				Combat = combat;
				Target = target;
				Balance = balance;
				Heal = heal;
				Loot = loot;
			}

			/// <summary>CPU → enemy, and the enemy-contact question the bridge asks through <see cref="FighterAndNpc"/>.</summary>
			public bool AllowsFighterNpc(Operation op)
			{
				if (Combat && (op == Operation.Strike || op == Operation.Item || op == Operation.Contact || op == Operation.Projectile || op == Operation.Status))
					return true;
				if (Target && (op == Operation.Target || op == Operation.Aim))
					return true;
				if (Heal && op == Operation.Heal)
					return true;
				if (Loot && op == Operation.Loot)
					return true;
				return false;
			}

			/// <summary>Enemy → CPU through the hit bridge (contact, projectile, status). Not a Terrarian's, not an unknown origin.</summary>
			public bool AllowsIncoming(Operation op)
				=> Combat && (op == Operation.Contact || op == Operation.Projectile || op == Operation.Status);
		}

		/// <summary>
		/// The role of engine slot <paramref name="slot"/>: slot 0 is the local player (always human, as the contact seam's
		/// HumanMask); slots 1..3 are what the match plan created them as. A slot that is both or neither (the lab rival) is
		/// Unknown, which interacts like a CPU (D12).
		/// </summary>
		public static Role RoleOf(int slot, bool exists, bool human, bool dummy)
		{
			if (slot == 0)
				return Role.Human;
			if (slot < 0 || slot >= MaxSlots || !exists || human == dummy)
				return Role.Unknown;
			return human ? Role.Human : Role.Cpu;
		}

		/// <summary>Row 12: only human fighters may break world tiles and objects.</summary>
		public static bool MayBreakWorld(Role fighter) => fighter == Role.Human;

		/// <summary>
		/// A fighter and a Terraria enemy, either direction (enemy targets / touches / shoots the fighter, the fighter strikes /
		/// grabs / inhales / reflects at the enemy, the fighter heals from or loots what the enemy left).
		/// </summary>
		public static Verdict FighterAndNpc(Role fighter, Operation op, CpuEnemyPermissions perm = default)
		{
			if (fighter == Role.Human)
				return Allow(Reason.Human);
			if (fighter == Role.Cpu)
				return perm.AllowsFighterNpc(op) ? Allow(Reason.CpuCombat) : Reject(Reason.CpuAndNpc);
			return Reject(Reason.UnknownRole);
		}

		/// <summary>A Terraria thing of <paramref name="origin"/> on a fighter: the environment always, everything for a human.</summary>
		public static Verdict TerrariaOnFighter(Origin origin, Role fighter, Operation op, CpuEnemyPermissions perm = default)
		{
			if (origin == Origin.Environment)
				return Allow(Reason.Environment);
			if (fighter == Role.Human)
				return Allow(Reason.Human);
			if (fighter == Role.Cpu && origin == Origin.Npc && perm.AllowsIncoming(op))
				return Allow(Reason.CpuCombat);
			if (fighter != Role.Cpu)
				return Reject(Reason.UnknownRole);
			return origin switch
			{
				Origin.Npc => Reject(Reason.CpuAndNpc),
				Origin.Terrarian => Reject(Reason.TerrariaNotEnvironment),
				_ => Reject(Reason.UnknownOrigin),
			};
		}

		/// <summary>
		/// The origin a projectile is born with: an enemy's (EntitySource_Parent of an NPC), a Terrarian's (of a Player), the
		/// world's tiles (wiring, a broken or updated tile, a tile entity), or its parent projectile's (a split keeps the chain).
		/// Explicit world-event sources are environment; no source, Misc and unknown mod sources stay Unknown.
		/// </summary>
		public static Origin SpawnOrigin(Spawn spawn, Origin parent = Origin.Unknown, bool parentTrap = false) => spawn switch
		{
			Spawn.Npc => Origin.Npc,
			Spawn.Projectile => Effective(parent, parentTrap),
			Spawn.Terrarian => Origin.Terrarian,
			Spawn.Tile => Origin.Environment,
			Spawn.WorldEvent => Origin.Environment,
			_ => Origin.Unknown,
		};

		/// <summary>
		/// Terraria's own trap flag (dart, spear, spiky ball, flame and geyser traps) names an untraced projectile the
		/// environment's. It never launders an enemy's or a Terrarian's projectile.
		/// </summary>
		public static Origin Effective(Origin spawnOrigin, bool trap) => spawnOrigin == Origin.Unknown && trap ? Origin.Environment : spawnOrigin;

		/// <summary>
		/// One read of the engine's item list proves an absence only when it is COMPLETE: the count and the copy succeeded, and
		/// the copy holds every item (<paramref name="got"/> = the count the DLL reports, never more than the buffer). A failed
		/// read (negative code) or a cut one (more items than the buffer) says nothing about the items it does not list.
		/// </summary>
		public static bool ItemListComplete(int total, int got, int capacity)
			=> total == 0 || (total > 0 && got >= 0 && got == total && got <= capacity);

		/// <summary>
		/// The provenance of Melee items (articles), by uid: the last explicit owner takes responsibility.
		/// A human reflection/catch permits enemy hits. A CPU reflection/catch permits them only when the caller passes that
		/// owner's combat permission (the option on, and the slot still that CPU); with the option off, or when the history has
		/// a gap or an unknown owner, the article is rejected. Ownerless articles retain the last observed owner; unread gaps
		/// remain unknown until an explicit owner is observed. With only humans in the match an item behaves as before
		/// (N7: every item, ownerless ones too, may strike).
		/// R2 (review R1-01): only a COMPLETE read can show an item is gone (absent from three complete reads in a row); a failed
		/// or cut read never deletes a history. An item that a read could not see may have changed owner unseen, so its history
		/// gets a gap, as does an item first seen right after such a read; with a non-human fighter in the match a history with a
		/// gap is UNKNOWN, never a proven human's. While the combat permission is closed, a CPU history is still rejected as
		/// CPU-and-enemy first, gap or not (the same counter as before this option).
		/// </summary>
		public sealed class ItemProvenance
		{
			[Flags]
			private enum Seen : byte { None = 0, Human = 1, Cpu = 2, Unknown = 4, Ownerless = 8, Gap = 16 }

			private struct Entry
			{
				public Seen Owners;
				public int Kind;
				public uint LastStep;
				/// <summary>Complete reads in a row without this item.</summary>
				public int Missed;
				/// <summary>Last explicit owner, or -1 when this uid was only ever seen ownerless.</summary>
				public int LastSlot;
				public Role LastRole;
			}

			private readonly Dictionary<uint, Entry> _items = new();
			private readonly List<uint> _drop = new();
			private readonly List<KeyValuePair<uint, Entry>> _updates = new();
			private object _session;
			private int _creation = int.MinValue;
			private uint _step;
			private bool _gapPending;

			public int Count => _items.Count;

			/// <summary>The kind the item was last seen with, -1 when it is not in the table (log key only).</summary>
			public int KindOf(uint uid) => _items.TryGetValue(uid, out Entry e) ? e.Kind : -1;

			/// <summary>True when the item's history has a step no read could see (diagnostics and tests).</summary>
			public bool HasGap(uint uid) => _items.TryGetValue(uid, out Entry e) && (e.Owners & Seen.Gap) != 0;

			/// <summary>
			/// The last explicit owner, when the history can still name one. A gap or an unknown owner hides it: the caller must
			/// not resolve a permission from a history no read could prove.
			/// </summary>
			public bool TryLastOwner(uint uid, out int slot, out Role role)
			{
				slot = -1;
				role = Role.Unknown;
				if (!_items.TryGetValue(uid, out Entry e) || e.LastSlot < 0 || (e.Owners & (Seen.Gap | Seen.Unknown)) != 0)
					return false;
				slot = e.LastSlot;
				role = e.LastRole;
				return true;
			}

			public void Reset()
			{
				_items.Clear();
				_session = null;
				_creation = int.MinValue;
				_gapPending = false;
			}

			/// <summary>One engine step's item list starts; a new session or creation forgets every uid of the old one.</summary>
			public void Begin(object session, int creation)
			{
				if (!ReferenceEquals(session, _session) || creation != _creation)
				{
					_items.Clear();
					_session = session;
					_creation = creation;
					_gapPending = false;
				}
				_step++;
			}

			private static Seen Of(int ownerSlot, Role role)
				=> ownerSlot < 0 ? Seen.Ownerless : role switch { Role.Human => Seen.Human, Role.Cpu => Seen.Cpu, _ => Seen.Unknown };

			/// <summary>
			/// An item of the list with its owner now. A uid seen again with another kind is a new item; a new item seen after a read
			/// that was not complete may have lived (and changed owner) unseen, so its history starts with a gap.
			/// </summary>
			public void Observe(uint uid, int kind, int ownerSlot, Role ownerRole)
			{
				Seen s = Of(ownerSlot, ownerRole);
				if (_items.TryGetValue(uid, out Entry e) && e.Kind == kind)
				{
					if (ownerSlot >= 0)
					{
						e.Owners = s;
						e.LastSlot = ownerSlot;
						e.LastRole = ownerRole;
					}
					else
						e.Owners |= s;
				}
				else
					e = new Entry
					{
						Owners = s | (_gapPending && ownerSlot < 0 ? Seen.Gap : Seen.None),
						Kind = kind,
						LastSlot = ownerSlot >= 0 ? ownerSlot : -1,
						LastRole = ownerSlot >= 0 ? ownerRole : Role.Unknown,
					};
				e.LastStep = _step;
				e.Missed = 0;
				_items[uid] = e;
			}

			/// <summary>
			/// The step's list is over. <paramref name="complete"/> (see <see cref="ItemListComplete"/>): an item absent from three
			/// complete reads in a row is gone (the hit bridge's rule for activations). After a failed or cut read nothing is
			/// deleted; every item it did not list gets a gap, and so does every item first seen before the next complete read.
			/// </summary>
			public void EndObserve(bool complete)
			{
				_drop.Clear();
				_updates.Clear();
				foreach (KeyValuePair<uint, Entry> kv in _items)
				{
					if (kv.Value.LastStep == _step)
						continue;
					Entry e = kv.Value;
					if (!complete)
						e.Owners |= Seen.Gap;
					else if (++e.Missed > 2)
					{
						_drop.Add(kv.Key);
						continue;
					}
					_updates.Add(new KeyValuePair<uint, Entry>(kv.Key, e));
				}
				foreach (KeyValuePair<uint, Entry> kv in _updates)
					_items[kv.Key] = kv.Value;
				foreach (uint uid in _drop)
					_items.Remove(uid);
				_gapPending = !complete;
			}

			/// <summary>
			/// May this item capsule strike a Terraria enemy? <paramref name="ownerSlot"/> / <paramref name="ownerRole"/>: the
			/// capsule's owner now (-1 = ownerless); <paramref name="anyNonHuman"/>: a CPU or the lab rival is in the match.
			/// </summary>
			public Verdict MayStrikeNpc(uint uid, int ownerSlot, Role ownerRole, bool anyNonHuman, CpuEnemyPermissions perm = default)
			{
				// An explicit current owner supersedes earlier ownership, including CPU origin.
				if (ownerSlot >= 0) return FighterAndNpc(ownerRole, Operation.Item, perm);
				Seen owners = Of(ownerSlot, ownerRole);
				bool seen = _items.TryGetValue(uid, out Entry e);
				if (seen)
					owners |= e.Owners;
				if ((owners & Seen.Unknown) != 0)
					return Reject(Reason.UnknownRole);
				if ((owners & Seen.Cpu) != 0)
				{
					// Closed permission: CPU provenance is rejected before a gap, as it was before this option
					// (the rejection counter and the log stay CpuAndNpc). An open permission still refuses a step no read could see.
					if (!perm.AllowsFighterNpc(Operation.Item))
						return Reject(Reason.CpuAndNpc); // cpu-enemies-gap-off
					if ((owners & Seen.Gap) != 0)
						return Reject(Reason.UnknownOrigin);
					return Allow(Reason.CpuCombat); // cpu-enemies-item
				}
				// D12: never in the item list, never owned by a human (ownerless all along), or with a history no read could see in
				// full, while a non-human fighter is in the match: it may be a CPU's. A human's item that became ownerless keeps its
				// human provenance.
				if (anyNonHuman && (!seen || (owners & Seen.Human) == 0 || (owners & Seen.Gap) != 0))
					return Reject(Reason.UnknownOrigin);
				return Allow(Reason.Human);
			}
		}
	}
}
