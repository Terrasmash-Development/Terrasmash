// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.Moves
{
	/// <summary>One throw, with the knockback Melee's Throw event carries.</summary>
	public readonly struct ThrowData
	{
		public readonly int Frame;
		public readonly float Damage;
		public readonly int Angle;
		public readonly float BaseKnockback;
		public readonly float KnockbackGrowth;

		public ThrowData(int frame, float damage, int angle,
		                 float baseKnockback, float knockbackGrowth)
		{
			Frame = frame; Damage = damage; Angle = angle;
			BaseKnockback = baseKnockback; KnockbackGrowth = knockbackGrowth;
		}
	}

	/// <summary>
	/// A non-attack action with frame data: a roll, a dodge, a tech, a grab, a throw, a
	/// ledge option, a crouch.
	///
	/// The interesting field is the intangibility window, because it is the whole point of
	/// a dodge and the one thing a hand-written version always gets wrong. It comes from
	/// the script's Set Body Collision State events, so it is the fighter's own.
	/// </summary>
	public class MeleeAction
	{
		/// <summary>The mod's name, e.g. "RollForward".</summary>
		public readonly string Name;

		/// <summary>Melee's action name, which is also the animation sheet's name.</summary>
		public readonly string Clip;

		/// <summary>Frames until the fighter can act again.</summary>
		public readonly int Total;

		/// <summary>First intangible frame, or -1 if this action never is.</summary>
		public readonly int IntangibleFrom;

		/// <summary>Frame intangibility ends.</summary>
		public readonly int IntangibleTo;

		public readonly Hitbox[] Hitboxes;
		public readonly ThrowData[] Throws;

		public MeleeAction(string name, string clip, int total,
		                   int intangibleFrom, int intangibleTo,
		                   Hitbox[] hitboxes, ThrowData[] throws)
		{
			Name = name; Clip = clip; Total = total;
			IntangibleFrom = intangibleFrom; IntangibleTo = intangibleTo;
			Hitboxes = hitboxes ?? Array.Empty<Hitbox>();
			Throws = throws ?? Array.Empty<ThrowData>();
		}

		public bool IsIntangible(int frame)
			=> IntangibleFrom >= 0 && frame >= IntangibleFrom && frame < IntangibleTo;

		public Hitbox[] LiveOn(int frame)
			=> Array.FindAll(Hitboxes, h => h.LiveOn(frame));
	}

	/// <summary>Non-attack actions by fighter. Same shape as MoveRegistry.</summary>
	public static class ActionRegistry
	{
		private static readonly System.Collections.Generic.Dictionary<
			string, System.Collections.Generic.Dictionary<string, MeleeAction>> _byFighter
			= new(StringComparer.OrdinalIgnoreCase);

		public static void Register(string fighter, MeleeAction[] actions)
		{
			var d = new System.Collections.Generic.Dictionary<string, MeleeAction>(
				StringComparer.OrdinalIgnoreCase);
			foreach (MeleeAction a in actions) d[a.Name] = a;
			_byFighter[fighter] = d;
		}

		public static MeleeAction Get(string fighter, string action)
			=> _byFighter.TryGetValue(fighter, out var d) && d.TryGetValue(action, out var a)
				? a : null;

		public static int Count(string fighter)
			=> _byFighter.TryGetValue(fighter, out var d) ? d.Count : 0;

		public static void Clear() => _byFighter.Clear();
	}
}
