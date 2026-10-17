// SPDX-License-Identifier: GPL-3.0-or-later
namespace MeleeTerraria.Common.Combat
{
	// Config values only, never native reaction IDs. Preserve the existing Normal/None/Light ordinals.
	public enum IncomingKnockbackChoice { Legacy = -1, Normal = 0, None = 1, Light = 2, High = 3 }

	public static class IncomingKnockbackPolicy
	{
		public static int Resolve(IncomingKnockbackChoice choice, int legacy) => choice switch
		{
			IncomingKnockbackChoice.None => 1,
			IncomingKnockbackChoice.Light => 2,
			IncomingKnockbackChoice.Normal => 0,
			// TODO T10: no authoritative High preset/capability in the current bridge. Do not invent BKB/KBG.
			// High deliberately uses Normal until a Melee-data preset is approved and verified.
			IncomingKnockbackChoice.High => 0,
			_ => legacy
		};

		public static int Npc(bool enabled, bool boss, bool miniboss, bool normalOverride, bool smash,
			IncomingKnockbackChoice normal, IncomingKnockbackChoice bosses, IncomingKnockbackChoice minibosses)
		{
			if (!enabled) return 0;
			if (miniboss) return Resolve(minibosses, 0);
			if (boss) return Resolve(bosses, 0);
			if (normalOverride || smash) return 0;
			// g75b: `smash` is SmashKnockbackPolicy.OptionActs for FullMeleeKnockbackWithAnchor (default on):
			// the option on, a live stock anchor, not stamina. That forces reaction 0 (Normal) for an ordinary
			// NPC, so the configured base and growth scale with percent. Off, `smash` is false, so only the
			// normal-type list forces reaction 0 and the choice below stands with or without the anchor.
			return Resolve(normal, 2);
		}

		public static int Projectile(bool enabled, bool strongOverride, bool weakOverride, bool small, IncomingKnockbackChoice choice)
		{
			if (!enabled || strongOverride) return 0;
			if (weakOverride) return 1;
			return Resolve(choice, small ? 1 : 0);
		}
	}
}
