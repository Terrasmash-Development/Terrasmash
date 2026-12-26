// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using MeleeTerraria.Common.Input;

namespace MeleeTerraria.Common.Engine
{
	/// <summary>
	/// <see cref="TerrarianCpuRules.SeekDown"/>'s memory, per engine slot. It belongs to one match, one creation of the fighters and
	/// one life: any of the three changing forgets it.
	/// </summary>
	public sealed class TerrarianSeek
	{
		private readonly bool[] _down = new bool[4];
		private object _match, _session;
		private int _spawns;

		public void Sync(object match, object session, int spawns)
		{
			if (ReferenceEquals(match, _match) && ReferenceEquals(session, _session) && spawns == _spawns) return;
			(_match, _session, _spawns) = (match, session, spawns);
			Array.Clear(_down);
		}

		public void Forget(int slot) => _down[slot] = false;

		public bool Step(int slot, float dx, float dy) => _down[slot] = TerrarianCpuRules.SeekDown(_down[slot], dx, dy);
	}

	public static class TerrarianCpuRules
	{
		public static MeleePad Decide(int level, uint frame, float dx, float dy, bool air, bool jump,
			bool wall, bool gap, float facing, bool solidFloor = false, int exit = 0, bool hanging = false, bool seekDown = false)
		{
			if (!float.IsFinite(dx) || !float.IsFinite(dy)) return default;
			level = Math.Clamp(level, 1, 9);
			int side = Math.Sign(dx);
			float distance = Math.Abs(dx);
			uint period = (uint)(49 - 4 * level);
			var pad = new MeleePad();
			// Hanging from the edge above the target: let go (climbing back up would never reach it).
			if (hanging && dy > 10)
			{
				pad.StickY = frame % 16 < 8 ? -80 : 0;
				return pad;
			}
			if (distance > 24 || dx * facing < 0)
				pad.StickX = side * (distance > 58 ? 80 : 44);
			if (dy < -45 || (wall && dy < 24) || (gap && distance > 45 && dy < 45))
			{
				if (!air || jump)
				{
					if (frame % 16 == 0) pad.Buttons = PadButton.X;
				}
				else if (dy < -60 && frame % 12 == 0)
				{
					pad.StickY = 80;
					pad.Buttons = PadButton.B;
				}
			}
			else if (!air && dy > 50 && (distance < 65 || seekDown))
			{
				// Down only drops through a platform. On solid ground the way down is the nearest edge.
				if (!solidFloor) pad.StickY = frame % 16 < 8 ? -80 : 0;
				else if (exit != 0) pad.StickX = Math.Sign(exit) * 60;
			}
			else if (distance < 51 && Math.Abs(dy) < 46 && frame % period == 0)
			{
				pad.Buttons = !air && distance <= 32 && Math.Abs(dy) < 22 && frame / period % 4 == 2
					? PadButton.Z : PadButton.A;
				if (dy < -20) pad.StickY = 70;
				else if (level >= 5 && frame / period % 3 == 0) pad.StickX = side * 80;
			}
			return pad;
		}

		public const uint ShieldLead = 20;   // the shield goes up before the recovery ends, not when the next hit already lands
		public const float ShieldReserve = 18;   // of 60: below it the shield would soon break
		/// <summary>With the shield almost spent it goes down and stays down until <see cref="ShieldRefill"/> more is back: no flicker at the limit.</summary>
		public const float ShieldRefill = 12;

		/// <summary>
		/// The CPU answers an attack of the Terrarian with its shield: how often depends on its level (about 1 of 12 attacks at level 1,
		/// 3 of 4 at level 9). The choice holds for 24 frames, so the shield doesn't flicker.
		/// </summary>
		public static bool Shields(int level, uint frame, bool threat, bool air, float shield, bool raised = false)
			=> threat && !air && shield > ShieldReserve + (raised ? 0 : ShieldRefill) && ((frame / 24 * 2654435761u) >> 16) % 12 < Math.Clamp(level, 1, 9);

		public static MeleePad Shield => new() { Buttons = PadButton.R, TriggerR = MeleePad.TriggerMax };

		/// <summary>
		/// The search for a way down starts above the target and lasts until the CPU is no longer above it: the opening may be
		/// further from the target than the distance that started the search.
		/// </summary>
		public static bool SeekDown(bool seeking, float dx, float dy) =>
			dy > 50 && (Math.Abs(dx) < 65 || (seeking && Math.Abs(dx) < 450));

		/// <summary>
		/// The side of the nearest way down from solid ground: +1 right, -1 left, 0 none within reach.
		/// A column that is walled off ends the search on that side; a tie goes towards the target.
		/// </summary>
		public static int Exit(Func<int, bool> open, Func<int, bool> walled, int columns, int towards)
		{
			int first = towards < 0 ? -1 : 1;
			bool near = true, far = true;
			for (int i = 1; i <= columns && (near || far); i++)
			{
				near = near && !walled(first * i);
				if (near && open(first * i)) return first;
				far = far && !walled(-first * i);
				if (far && open(-first * i)) return -first;
			}
			return 0;
		}
	}
}
