// SPDX-License-Identifier: GPL-3.0-or-later
using Microsoft.Xna.Framework;
using Terraria;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Physics;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// After the hit bridge struck an NPC with an ITEM's hitbox (direction A, HitBridge.Strike), tells the engine, so the
	/// item reacts as it does in Melee when it hits something (docs/ITEMS_TERRARIA.md "Ronda 3: objetos de Peach"): a thrown
	/// turnip or Beam Sword bounces off, a Bob-omb explodes, Mr. Saturn bounces. mtb_note_item_hit_npc (MTB v2.20) queues it
	/// for the next engine step and the item's own DmgDealt callback does the rest, as when an item strikes another item
	/// (itcoll.c it_802706D0_sub3). Held items are refused by the engine (their holder's swing is a fighter hit, and a
	/// fighter's own hit on an NPC tells the engine nothing either). The dedupe stays the bridge's: one strike per
	/// (owner, group, activation, NPC), so one note per strike. Without the export this is a no-op (items pass through
	/// NPCs, the behaviour before v2.20). Never throws.
	/// </summary>
	public static class ItemsNpcNote
	{
		public static int Notes, Refused, Failed;

		/// <summary>From HitBridge.Strike, right after npc.StrikeNPC. h = the striking capsule (Melee units), hitPos = its
		/// centre in world pixels (the same point the bridge used for the direction).</summary>
		public static void AfterStrike(in MtbHitbox h, NPC npc, Vector2 hitPos)
		{
			if (h.OwnerKind != HitBridgeNative.OwnerItem || npc == null || !NativeItems.HasNote)
				return;
			// The NPC's centre in Melee units, from the capsule's own pair (units, pixels): no session needed.
			float ux = h.PosX + (npc.Center.X - hitPos.X) / MeleeUnits.ToPixels;
			float uy = h.PosY - (npc.Center.Y - hitPos.Y) / MeleeUnits.ToPixels;
			int r = NativeItems.NoteHitNpc(h.ItemUid, h.Damage, ux, uy);
			if (r > 0) Notes++;
			else if (r == 0) Refused++;
			else Failed++;
		}
	}
}
