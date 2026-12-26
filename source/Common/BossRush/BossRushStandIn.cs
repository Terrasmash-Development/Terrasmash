// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.BossRush
{
	/// <summary>
	/// Boss Rush with partners: P1 is out of lives and somebody else still fights. The bosses' AIs only know Terraria's local player,
	/// who stays alive where P1's fighter was last KO'd (past the blast zones), so they went there. This says which partner they go for
	/// and where it stands; <see cref="BodyLoan{T}"/> shows them that place, inside their own calls and nowhere else.
	/// THIS FILE IS TERRARIA-FREE (tools/damage/standin.csproj compiles it).
	/// </summary>
	public sealed class BossRushStandIn
	{
		private bool _seen;
		private float _feetX, _feetY;

		/// <summary>The engine slot whose feet are shown, -1 before the first one.</summary>
		public int Slot { get; private set; } = -1;

		/// <summary>P1 has no life left in a run that goes on. A KO with lives left is not this: that fighter is coming back.</summary>
		public static bool LocalOut(bool running, bool down, int lives) => running && down && lives <= 0;

		/// <summary>Who the bosses go for: the same partner while it stands (the target must not jump), else the first one standing, else -1.</summary>
		public static int Partner(int current, ReadOnlySpan<bool> standing)
		{
			if (current > 0 && current < standing.Length && standing[current])
				return current;
			for (int slot = 1; slot < standing.Length; slot++)
				if (standing[slot])
					return slot;
			return -1;
		}

		/// <summary>
		/// Where the bosses look now. <paramref name="partner"/> stands on these feet, or is -1 when every partner left is waiting for
		/// its respawn: the last feet stay. False when nobody ever stood (they see the player where it is).
		/// </summary>
		public bool Follow(int partner, float feetX, float feetY, out float x, out float y)
		{
			if (partner > 0 && float.IsFinite(feetX) && float.IsFinite(feetY))
			{
				Slot = partner;
				_feetX = feetX;
				_feetY = feetY;
				_seen = true;
			}
			x = _feetX;
			y = _feetY;
			return _seen;
		}

		/// <summary>P1 plays again or the run is over: the next time starts from zero.</summary>
		public void Clear()
		{
			_seen = false;
			Slot = -1;
		}
	}

	/// <summary>
	/// A body shown somewhere else for the length of ONE call: the AI of a boss of the run, or of one of its projectiles. The host opens it
	/// right before the call and ends it in that call's finally, so nothing else of the tick (another NPC, a hook, a match that ends, a
	/// player that changes) ever finds the body away, whatever the AI threw. The object that was moved is the one put back, also when
	/// the host's current player is another one by then. A call of somebody else nested inside sees the body at home.
	/// </summary>
	public sealed class BodyLoan<T> where T : class
	{
		/// <summary>One open call: what <see cref="End"/> undoes. The default one undoes nothing.</summary>
		public readonly struct Held
		{
			internal readonly T Body;
			internal readonly float X, Y;
			internal readonly bool AwayAfter;
			internal Held(T body, float x, float y, bool awayAfter) { Body = body; X = x; Y = y; AwayAfter = awayAfter; }
		}

		private readonly Func<T, (float X, float Y)> _get;
		private readonly Action<T, float, float> _put;
		private T _away;
		private float _homeX, _homeY;

		public BodyLoan(Func<T, (float X, float Y)> get, Action<T, float, float> put)
		{
			_get = get;
			_put = put;
		}

		/// <summary>The body is shown somewhere else now.</summary>
		public bool Away => _away != null;

		/// <summary>The body goes to (x, y) until <see cref="End"/>. Already away (a call inside a call): nothing changes and nothing is undone.</summary>
		public Held Lend(T body, float x, float y)
		{
			if (body == null || _away != null)
				return default;
			(_homeX, _homeY) = _get(body);
			var held = new Held(body, _homeX, _homeY, false);
			_away = body;
			_put(body, x, y);
			return held;
		}

		/// <summary>A call that must not see the loan, inside one that does: the body is at home until <see cref="End"/>.</summary>
		public Held GoHome()
		{
			if (_away == null)
				return default;
			T body = _away;
			var (x, y) = _get(body);
			_away = null;
			_put(body, _homeX, _homeY);
			return new Held(body, x, y, true);
		}

		/// <summary>The call is over, normally or by an exception (the host's finally).</summary>
		public void End(in Held held)
		{
			if (held.Body == null)
				return;
			_away = held.AwayAfter ? held.Body : null;
			_put(held.Body, held.X, held.Y);
		}
	}
}
