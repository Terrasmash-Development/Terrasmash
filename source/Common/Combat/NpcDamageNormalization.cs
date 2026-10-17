// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>Pure Melee-percent to enemy-health conversion. No fighter-vs-fighter or incoming damage uses this.</summary>
	public static class NpcDamageNormalization
	{
		public enum Category { Normal, Large, Boss }

		public static Category Classify(bool boss, bool countedAsBoss, bool miniboss, int lifeMax, int width, int height)
		{
			if (miniboss) return Category.Large;
			if (boss || countedAsBoss) return Category.Boss;
			return lifeMax >= 500 || (lifeMax >= 250 && (long)width * height >= 2304)
				? Category.Large : Category.Normal;
		}

		public static double Fraction(float meleeDamage, float reference, float hits, float scale)
		{
			if (!float.IsFinite(meleeDamage) || !float.IsFinite(scale) || meleeDamage <= 0 || scale <= 0)
				return 0;
			if (!float.IsFinite(reference) || reference <= 0) reference = 10;
			if (!float.IsFinite(hits) || hits <= 0) hits = 2.5f;
			return (double)meleeDamage * scale / reference / hits;
		}

		public static int Damage(int lifeMax, float meleeDamage, float reference, float hits, float scale)
		{
			double fraction = Fraction(meleeDamage, reference, hits, scale);
			if (lifeMax <= 0 || fraction <= 0) return 0;
			// Terraria health is integral: nearest point, minimum one for a positive hit.
			return (int)Math.Min(int.MaxValue, Math.Max(1, Math.Round(lifeMax * fraction, MidpointRounding.AwayFromZero)));
		}
	}
}
