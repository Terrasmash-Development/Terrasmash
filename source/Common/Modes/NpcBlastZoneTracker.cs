// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.Modes
{
	/// <summary>Where one NPC stands for the N03 blast zones, in this arena and this life (<see cref="NpcBlastZoneTracker"/>).</summary>
	public enum NpcBlastPhase : byte
	{
		/// <summary>Not seen in this arena and life (or forgotten).</summary>
		None = 0,
		/// <summary>Outside and not armed: it appeared outside, or left by a teleport. Being outside never KOs it.</summary>
		Outside = 1,
		/// <summary>Inside the arena (armed): leaving it now is a KO.</summary>
		Inside = 2,
		/// <summary>It left after being inside and the KO went to the host, once. Nothing more for this life in this arena.</summary>
		Resolved = 3,
	}

	/// <summary>One NPC as the host sampled it after the NPCs moved this tick (world pixels, Terraria's y down).</summary>
	public readonly struct NpcBlastSample
	{
		/// <summary>The NPC's life serial: a recycled slot, a SetDefaults or an OnSpawn gives a new one.</summary>
		public readonly uint Life;
		/// <summary>Its centre (the point the KO looks at, as the fighter's own blast-zone rule does).</summary>
		public readonly float X, Y;
		/// <summary>Its speed, pixels per tick (|velocity|), to tell a movement from a teleport.</summary>
		public readonly float Speed;
		/// <summary>False keeps an exit from being a KO (the NPC must come back in and leave again).</summary>
		public readonly bool KoAllowed;

		public NpcBlastSample(uint life, float x, float y, float speed, bool koAllowed = true)
		{
			Life = life;
			X = x;
			Y = y;
			Speed = speed;
			KoAllowed = koAllowed;
		}
	}

	/// <summary>What the blast-zone rule needs to know about one NPC (filled from Terraria's NPC by NpcBlastZoneSystem).</summary>
	public struct NpcBlastFacts
	{
		public bool Friendly, Town, Critter, Untouchable, BossOrMiniboss, BossPart, Segment, Persistent;
	}

	/// <summary>The pure rules of N03 (Terraria-free: the synthetic tests compile this file and MatchEnvironment.cs).</summary>
	public static class NpcBlastZoneRules
	{
		/// <summary>A step between two samples longer than this plus twice the NPC's speed is a teleport, never a crossing.</summary>
		public const float TeleportSlackPx = 64f;

		/// <summary>Only ordinary enemies: never a boss, a miniboss, a boss part, a town NPC or pet, a friendly NPC, a critter,
		/// an NPC that cannot be hurt, a segment of a multi-part NPC (its root decides) or a modded NPC that saves with the world.</summary>
		public static bool Eligible(in NpcBlastFacts f)
			=> !(f.Friendly || f.Town || f.Critter || f.Untouchable || f.BossOrMiniboss || f.BossPart || f.Segment || f.Persistent);

		/// <summary>Inside the blast-zone box, edges included: only a point strictly beyond an edge is out (Combat/BlastZone.IsOut).</summary>
		public static bool Inside(in ArenaBox b, float x, float y)
			=> x >= b.Left && x <= b.Right && y >= b.Top && y <= b.Bottom;

		/// <summary>True when the straight path between two samples touches the box (Liang-Barsky clip): an NPC fast enough to
		/// cross a corner or the whole arena between two ticks was inside on the way.</summary>
		public static bool SegmentTouches(in ArenaBox b, float x0, float y0, float x1, float y1)
		{
			float t0 = 0f, t1 = 1f, dx = x1 - x0, dy = y1 - y0;
			return Clip(-dx, x0 - b.Left, ref t0, ref t1) && Clip(dx, b.Right - x0, ref t0, ref t1)
			    && Clip(-dy, y0 - b.Top, ref t0, ref t1) && Clip(dy, b.Bottom - y0, ref t0, ref t1);
		}

		private static bool Clip(float p, float q, ref float t0, ref float t1)
		{
			if (p == 0f)
				return q >= 0f;
			float r = q / p;
			if (p < 0f)
			{
				if (r > t1) return false;
				if (r > t0) t0 = r;
			}
			else
			{
				if (r < t0) return false;
				if (r < t1) t1 = r;
			}
			return true;
		}

		/// <summary>True when the step from the last sample can be the NPC's own movement in one tick; a longer jump (a teleport,
		/// a NaN) is a discontinuity: it never counts as an entry or an exit.</summary>
		public static bool Continuous(float x0, float y0, float speed0, float x1, float y1, float speed1)
		{
			float dx = x1 - x0, dy = y1 - y0;
			float allowed = TeleportSlackPx + 2f * Math.Max(speed0, speed1);
			return dx * dx + dy * dy <= allowed * allowed;
		}

		/// <summary>Which edge a point outside the box is past, for the log.</summary>
		public static string Side(in ArenaBox b, float x, float y)
			=> y > b.Bottom ? "bottom" : y < b.Top ? "top" : x < b.Left ? "left" : x > b.Right ? "right" : "inside";
	}

	/// <summary>
	/// N03 (user requirement, docs: INSTRUCCIONES_FUTUROS_AGENTES_TERRASMASH V3, "Paquete K"): ordinary Terraria enemies are KO'd
	/// by the arena anchor's blast zones, but only after they were inside. One entry per NPC slot, keyed by the arena (an epoch
	/// that every anchor change, option change or world change bumps) and by the NPC's life serial:
	///   first sample inside -> Inside (armed); first sample outside -> Outside (never KO'd for being there);
	///   Outside, then a continuous sample inside -> Inside;  Inside, then a continuous sample outside -> KO, once (Resolved);
	///   Outside -> Outside along a continuous path that went through the box (a fast NPC between two ticks) -> KO, once;
	///   any discontinuity (a teleport, or ticks the host did not sample this NPC) never makes a crossing: an armed NPC that
	///   is outside after it is Outside again (it must come back in and leave), an outside one that is inside after it is
	///   armed only by the next continuous sample inside.
	/// The box is rectangular (convex), so between two samples inside it the NPC never left it. A new arena (moved, removed,
	/// re-placed), the option off and a world exit forget everyone without killing anyone; a recycled slot never inherits.
	/// Game thread only.
	/// </summary>
	public sealed class NpcBlastZoneTracker
	{
		private struct Entry
		{
			public int Epoch;
			public uint Life, Tick;
			public NpcBlastPhase Phase;
			public float X, Y, Speed;
		}

		private readonly Entry[] _entries;
		private uint _tick;

		/// <summary>The arena's number: every <see cref="Reset"/> starts a new one (every older entry is then unknown).</summary>
		public int Epoch { get; private set; } = 1;

		/// <summary>True between a <see cref="BeginTick"/> that found the option on and a box, and the next reset.</summary>
		public bool Tracking { get; private set; }

		/// <summary>The blast-zone box of this epoch (world pixels).</summary>
		public ArenaBox Box { get; private set; }

		/// <summary>KOs handed to the host since the tracker was made.</summary>
		public int KOs { get; private set; }

		public NpcBlastZoneTracker(int slots) => _entries = new Entry[Math.Max(0, slots)];

		/// <summary>Forgets every NPC (a new epoch); nobody is KO'd by it.</summary>
		public void Reset()
		{
			Epoch++;
			Tracking = false;
		}

		/// <summary>
		/// Once per tick, before the samples. <paramref name="enabled"/> = the option, the anchor and single player; a box that is
		/// not a real rectangle counts as none. A box different from the last one (the anchor moved) starts a new epoch. Returns
		/// true when the NPCs are to be sampled this tick.
		/// </summary>
		public bool BeginTick(bool enabled, ArenaBox box)
		{
			bool valid = enabled && box.Right > box.Left && box.Bottom > box.Top;
			if (!valid)
			{
				if (Tracking)
					Reset();
				return false;
			}
			if (!Tracking || !Same(box, Box))
			{
				Reset();
				Tracking = true;
				Box = box;
			}
			_tick++;
			return true;
		}

		private static bool Same(ArenaBox a, ArenaBox b)
			=> a.Left == b.Left && a.Top == b.Top && a.Right == b.Right && a.Bottom == b.Bottom;

		/// <summary>The slot's NPC is gone (inactive or dead): its entry is cleared.</summary>
		public void Forget(int slot)
		{
			if ((uint)slot < (uint)_entries.Length)
				_entries[slot].Phase = NpcBlastPhase.None;
		}

		/// <summary>The slot's phase for that life in this epoch (None when the entry belongs to another life or arena).</summary>
		public NpcBlastPhase PhaseOf(int slot, uint life)
		{
			if ((uint)slot >= (uint)_entries.Length)
				return NpcBlastPhase.None;
			ref Entry e = ref _entries[slot];
			return e.Epoch == Epoch && e.Life == life ? e.Phase : NpcBlastPhase.None;
		}

		/// <summary>
		/// One eligible NPC this tick. Returns true exactly once per life and arena: the NPC left the arena after being inside it,
		/// and the host must KO it now. A slot the host skips this tick (not eligible for a while) keeps its entry; its next sample
		/// is then a discontinuity.
		/// </summary>
		public bool Observe(int slot, in NpcBlastSample s)
		{
			if (!Tracking || (uint)slot >= (uint)_entries.Length)
				return false;
			ref Entry e = ref _entries[slot];
			bool inside = NpcBlastZoneRules.Inside(Box, s.X, s.Y);
			if (e.Epoch != Epoch || e.Life != s.Life || e.Phase == NpcBlastPhase.None)
			{
				// First sample of this life in this arena: inside arms it, outside never KOs it.
				e = new Entry { Epoch = Epoch, Life = s.Life, Phase = inside ? NpcBlastPhase.Inside : NpcBlastPhase.Outside };
				Keep(ref e, in s);
				return false;
			}
			bool ko = false;
			if (e.Phase != NpcBlastPhase.Resolved)
			{
				bool continuous = e.Tick + 1 == _tick && NpcBlastZoneRules.Continuous(e.X, e.Y, e.Speed, s.X, s.Y, s.Speed);
				if (!continuous)
				{
					if (e.Phase == NpcBlastPhase.Inside && !inside)
						e.Phase = NpcBlastPhase.Outside;   // teleported out (or unseen while it left): not a KO
				}
				else if (e.Phase == NpcBlastPhase.Inside)
					ko = !inside;
				else if (inside)
					e.Phase = NpcBlastPhase.Inside;
				else
					ko = NpcBlastZoneRules.SegmentTouches(Box, e.X, e.Y, s.X, s.Y);   // through the arena between two ticks
				if (ko)
				{
					if (s.KoAllowed)
					{
						e.Phase = NpcBlastPhase.Resolved;
						KOs++;
					}
					else
					{
						e.Phase = NpcBlastPhase.Outside;
						ko = false;
					}
				}
			}
			Keep(ref e, in s);
			return ko;
		}

		private void Keep(ref Entry e, in NpcBlastSample s)
		{
			e.X = s.X;
			e.Y = s.Y;
			e.Speed = s.Speed;
			e.Tick = _tick;
		}
	}
}
