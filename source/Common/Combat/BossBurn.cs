// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// Task boss-hits-debuffs-team (user 2026-10-15: "tampoco meten el daño de los debuffs como el darkflames de Mewtwo o lo demás"): the
	/// flames a fighter's hit leaves on a BOSS or miniboss (NpcHitEffects: On Fire, Shadowflame, Luigi's Cursed Inferno). Terraria's own
	/// damage over time is flat life (lifeRegen: On Fire 4, Shadowflame 15, Cursed Inferno 24 a second), nothing on a boss's pool, so on a
	/// boss the burn is a small Melee hit once a second, converted like a fighter's hit (NpcDamageProfile.NormalizedDamage: the boss's
	/// factor, Moon Lord's fixed one, the Boss Rush life per extra fighter): <see cref="MeleePerSecond"/> of each flame for its buff time.
	/// A new hit only refreshes that flame's time (never a second rate on top); different flames add up as Terraria's do.
	/// One instance per boss (its root). THIS FILE IS TERRARIA-FREE (the effects and damage tests run it as it ships).
	/// </summary>
	public sealed class BossBurn
	{
		public const int Kinds = 3, OnFire = 0, ShadowFlame = 1, CursedInferno = 2;

		/// <summary>Terraria ticks per damage tick.</summary>
		public const int SecondTicks = 60;

		/// <summary>The Melee damage (percent) one second of each flame is worth: On Fire 1, Shadowflame 2, Cursed Inferno 3 (the task's
		/// proposal: about 0.9 % of a boss's pool for a 3 s On Fire at the default scales).</summary>
		public static float MeleePerSecond(int kind) => kind switch { OnFire => 1f, ShadowFlame => 2f, CursedInferno => 3f, _ => 0f };

		private readonly int[] _left = new int[Kinds];
		private int _clock;

		/// <summary>The Melee damage of the second that ended in this update (0 in the other updates); <see cref="Take"/> consumes it.</summary>
		public float Due { get; private set; }

		public bool Burning(int kind) => (uint)kind < Kinds && _left[kind] > 0;

		public bool Any => _left[OnFire] > 0 || _left[ShadowFlame] > 0 || _left[CursedInferno] > 0;

		/// <summary>A hit's flame: <paramref name="ticks"/> more of it, the longest of the old and the new time (refreshed, never stacked).
		/// The first second counts from the first flame.</summary>
		public void Burn(int kind, int ticks)
		{
			if ((uint)kind >= Kinds || ticks <= 0)
				return;
			if (!Any)
				_clock = 0;
			_left[kind] = Math.Max(_left[kind], ticks);
		}

		/// <summary>One update of the NPC (its ResetEffects, every update): the flames count down; every <see cref="SecondTicks"/> the
		/// rate of the flames still burning becomes <see cref="Due"/>.</summary>
		public void Advance()
		{
			Due = 0f;
			if (!Any)
			{
				_clock = 0;
				return;
			}
			float rate = 0f;
			for (int k = 0; k < Kinds; k++)
				if (_left[k] > 0)
				{
					rate += MeleePerSecond(k);
					_left[k]--;
				}
			if (++_clock >= SecondTicks)
			{
				_clock = 0;
				Due = rate;
			}
		}

		/// <summary>The damage due now, once (an update in which Terraria skips the damage over time, dontTakeDamage, loses it as Terraria's does).</summary>
		public float Take()
		{
			float d = Due;
			Due = 0f;
			return d;
		}

		public void Clear()
		{
			Array.Clear(_left, 0, Kinds);
			_clock = 0;
			Due = 0f;
		}
	}
}
