// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;

namespace MeleeTerraria.Common.Camera
{
	/// <summary>
	/// Host identity of one native boss family. Pieces that share an id are one life (a worm), not a new family.
	/// The anchor is the piece centre closest to the previous anchor, so a far segment does not bump the generation.
	/// A move farther than <see cref="TeleportUnits"/> Melee units, or <see cref="MarkDiscontinuity"/>, bumps it.
	/// Generation 0 is illegal on the native side and is skipped.
	/// </summary>
	public sealed class BossCameraRoster
	{
		public const float TeleportUnits = 400f;

		public struct Member
		{
			public uint Id;
			public uint Generation;
			public float AnchorX, AnchorY;
			public bool Seen;
		}

		private readonly Dictionary<uint, Member> _tracks = new Dictionary<uint, Member>();

		public static uint NextGeneration(uint generation)
		{
			if (generation == 0 || generation == uint.MaxValue) return 1u;
			uint next = generation + 1u;
			return next == 0 ? 1u : next;
		}

		/// <summary>The centre closest to the previous anchor, or to the origin when this id has not been seen.</summary>
		public static void NearestAnchor(IReadOnlyList<float> xs, IReadOnlyList<float> ys, bool havePrev, float prevX, float prevY, out float ax, out float ay)
		{
			ax = ay = 0f;
			int n = xs == null || ys == null ? 0 : Math.Min(xs.Count, ys.Count);
			float rx = havePrev ? prevX : 0f, ry = havePrev ? prevY : 0f;
			float best = float.MaxValue;
			bool any = false;
			for (int i = 0; i < n; i++)
			{
				float dx = xs[i] - rx, dy = ys[i] - ry, d = dx * dx + dy * dy;
				if (any && d >= best) continue;
				best = d;
				ax = xs[i];
				ay = ys[i];
				any = true;
			}
		}

		public uint Observe(uint id, float anchorX, float anchorY, bool forceBreak)
		{
			if (id == 0) return 0;
			if (!_tracks.TryGetValue(id, out Member m) || !m.Seen || m.Generation == 0)
			{
				m = new Member { Id = id, Generation = 1, AnchorX = anchorX, AnchorY = anchorY, Seen = true };
				_tracks[id] = m;
				return 1;
			}
			float dx = anchorX - m.AnchorX, dy = anchorY - m.AnchorY;
			if (forceBreak || dx * dx + dy * dy > TeleportUnits * TeleportUnits)
				m.Generation = NextGeneration(m.Generation);
			m.AnchorX = anchorX;
			m.AnchorY = anchorY;
			m.Seen = true;
			m.Id = id;
			_tracks[id] = m;
			return m.Generation;
		}

		public void MarkDiscontinuity(uint id)
		{
			if (!_tracks.TryGetValue(id, out Member m) || !m.Seen) return;
			m.Generation = NextGeneration(m.Generation);
			_tracks[id] = m;
		}

		public bool TryGet(uint id, out Member member) => _tracks.TryGetValue(id, out member);

		public Member[] Capture()
		{
			var list = new List<Member>(_tracks.Count);
			foreach (KeyValuePair<uint, Member> kv in _tracks)
				if (kv.Value.Seen && kv.Value.Id != 0 && kv.Value.Generation != 0) list.Add(kv.Value);
			list.Sort((a, b) => a.Id.CompareTo(b.Id));
			return list.ToArray();
		}

		public void Restore(Member[] snapshot)
		{
			_tracks.Clear();
			if (snapshot == null) return;
			for (int i = 0; i < snapshot.Length; i++)
			{
				Member m = snapshot[i];
				if (m.Id == 0 || m.Generation == 0) continue;
				m.Seen = true;
				_tracks[m.Id] = m;
			}
		}

		public void Clear() => _tracks.Clear();
	}

	/// <summary>
	/// 128-frame ring of the pieces and the roster that were submitted. Replay restores that snapshot
	/// and does not read a live NPC list. A wrapped slot whose frame no longer matches is a miss.
	/// </summary>
	public sealed class BossCameraJournal
	{
		public const int Capacity = 128;

		public struct Piece
		{
			public uint Id, Generation;
			public float Left, Bottom, Right, Top;
		}

		public sealed class Record
		{
			public uint Frame, Epoch, OriginRevision, Flags, HostTick;
			public float MaxViewWidth, MaxViewHeight;
			public Piece[] Pieces = Array.Empty<Piece>();
			public BossCameraRoster.Member[] Roster = Array.Empty<BossCameraRoster.Member>();
		}

		private readonly Record[] _slots = new Record[Capacity];

		public void Clear() => Array.Clear(_slots, 0, _slots.Length);

		public void Store(Record record)
		{
			if (record == null) return;
			_slots[record.Frame % Capacity] = record;
		}

		/// <summary>Restores <paramref name="roster"/> from the stored frame. False when the slot is empty or overwritten.</summary>
		public bool Replay(uint epoch, uint frame, BossCameraRoster roster, out Record record)
		{
			record = _slots[frame % Capacity];
			if (record == null || record.Frame != frame || record.Epoch != epoch)
			{
				record = null;
				return false;
			}
			if (roster != null) roster.Restore(record.Roster);
			return true;
		}
	}
}
