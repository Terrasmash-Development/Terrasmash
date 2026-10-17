// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// One heart policy for a real hostile death. Probability is 1/3, configurable through EngineConfig.HeartDropDenominator.
	/// A roll happens only when the victim is hostile and some connected living human needs healing.
	/// The same death identity does not roll again. This is not stacked on vanilla's 1/6 heart roll.
	/// </summary>
	public static class HostileHeartPolicy
	{
		public const int Numerator = 1;
		public const int Denominator = 3;
		public const int HeartItemId = 58;
		public const int ManaItemId = 184;

		/// <summary>One connected human. Distance is not an input: any needy human qualifies.</summary>
		public readonly record struct HumanNeed(
			bool Connected,
			bool Alive,
			bool UsesHp,
			int HpLeft,
			int HpMax,
			int Percent,
			bool PercentModeAllowed,
			bool AuthenticTerrarian,
			int StatLife,
			int StatLifeMax2);

		public static HumanNeed Melee(bool connected, bool alive, bool usesHp, int hpLeft, int hpMax, int percent, bool percentModeAllowed = true)
			=> new(connected, alive, usesHp, hpLeft, hpMax, percent, percentModeAllowed, false, 0, 0);

		public static HumanNeed Terrarian(bool connected, bool alive, int statLife, int statLifeMax2)
			=> new(connected, alive, false, 0, 0, 0, false, true, statLife, statLifeMax2);

		public static bool StaminaNeeds(in HumanNeed n)
			=> n.Connected && n.Alive && n.UsesHp && n.HpMax > 0 && n.HpLeft > 0 && n.HpLeft < n.HpMax;

		/// <summary>Percent mode stores damage in the percent field. Zero percent is full health, so it does not need a heart.</summary>
		public static bool PercentNeeds(in HumanNeed n)
			=> n.Connected && n.Alive && n.PercentModeAllowed && !n.UsesHp && n.Percent > 0;

		public static bool TerrarianNeeds(in HumanNeed n)
			=> n.Connected && n.AuthenticTerrarian && n.Alive && n.StatLifeMax2 > 0 && n.StatLife > 0 && n.StatLife < n.StatLifeMax2;

		public static bool AnyoneNeeds(ReadOnlySpan<HumanNeed> people)
		{
			for (int i = 0; i < people.Length; i++)
			{
				HumanNeed n = people[i];
				if (StaminaNeeds(n) || PercentNeeds(n) || TerrarianNeeds(n)) return true;
			}
			return false;
		}

		public static bool AnyoneNeeds(HumanNeed[] people)
			=> people != null && AnyoneNeeds(people.AsSpan());

		/// <summary>Boss, statue, value, lifeMax and damage are intentionally not arguments. They are not vetoes.
		/// A projectile NPC (Solar Flare, Solar Goop, the caster orbs) is an attack, not a death that leaves a heart.</summary>
		public static bool IsHostile(bool friendly, bool townNpc, bool critter, bool targetDummy, bool projectileNpc, bool synthetic)
			=> !friendly && !townNpc && !critter && !targetDummy && !projectileNpc && !synthetic;

		/// <summary>A heart heals the fighter whose body touches the item. Grab range is not a touch, so it does not collect.</summary>
		public static bool PickupByTouch(bool bodyTouchesItem) => bodyTouchesItem;

		/// <summary>
		/// <paramref name="next"/> matches <c>Random.Next(bound)</c> (0 .. bound-1).
		/// A numerator that covers the whole range is refused so a heart is never guaranteed.
		/// </summary>
		public static bool Roll(Func<int, int> next, int numerator = Numerator, int denominator = Denominator)
		{
			if (next == null || denominator <= 1 || numerator <= 0 || numerator >= denominator) return false;
			int roll = next(denominator);
			return (uint)roll < (uint)numerator;
		}

		public readonly record struct Decision(bool Commit, bool Rolled, bool Drop);

		/// <summary>The same life commits once. A later callback must not roll or spawn again.</summary>
		public static Decision Decide(bool alreadyDecidedThisLife, bool hostile, bool someoneNeeds, Func<int, int> next, int denominator = Denominator)
		{
			if (alreadyDecidedThisLife) return new Decision(false, false, false);
			if (!hostile || !someoneNeeds) return new Decision(true, false, false);
			return new Decision(true, true, Roll(next, Numerator, denominator));
		}

		/// <summary>True when this call site's type immediate is the heart item. Mana (184) stays.</summary>
		public static bool ShouldReplaceNewItem(string callee, int typeImmediate)
			=> typeImmediate == HeartItemId && callee != null && callee.Contains("Item::NewItem");
	}
}
