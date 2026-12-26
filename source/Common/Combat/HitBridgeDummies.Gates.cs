// SPDX-License-Identifier: GPL-3.0-or-later
using MeleeTerraria.Common.Engine;

namespace MeleeTerraria.Common.Combat
{
	public static partial class HitBridgeDummies
	{
		/// <summary>
		/// OfferTick's enemy-contact gate for slots 1..3 and every slot's Nana: does an enemy's body meet this fighter at all? A human as before; an authorized CPU
		/// only while the session captured combat. P1's own fighter is not a caller (OnHurtAttempt owns it); slot 0 here is P1's Nana.
		/// </summary>
		public static bool NpcContactOpen(EngineSession s, int slot)
		{
			InteractionPolicy.Role role = InteractionPolicyHost.RoleOf(s, slot);
			InteractionPolicy.CpuEnemyPermissions perm = InteractionPolicyHost.Permissions(s, slot);
			bool body = s != null && CpuEnemyPolicy.BodyMeets(slot == 0 || s.IsHuman(slot), perm.AllowsFighterNpc(InteractionPolicy.Operation.Contact));
			bool meets = InteractionPolicy.FighterAndNpc(role, InteractionPolicy.Operation.Contact, perm).Allowed;
			bool from = InteractionPolicy.TerrariaOnFighter(InteractionPolicy.Origin.Npc, role, InteractionPolicy.Operation.Contact, perm).Allowed;
			return body && meets && from;
		}

		/// <summary>A stream or a beam re-hits only a body the session lets enemies touch. OfferProjectiles uses this for the flag.</summary>
		public static bool Stream(EngineSession s, int slot, int penetrate, int aiStyle, int type, bool lineHit)
			=> InteractionPolicyHost.NpcBody(s, slot) && HitBridgeLogic.IsContinuous(penetrate, aiStyle, type, lineHit);
	}
}
