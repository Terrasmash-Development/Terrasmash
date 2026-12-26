// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.Engine
{
	/// <summary>
	/// Grok review of the Nana fix: when the partners (Nana) are tried again after they did not fit with the mains. One instance is shared by
	/// the streamer and EngineDriver's reload (TileCollisionStreaming.Cadence), so neither retries every few ticks. Terraria-free.
	/// </summary>
	public sealed class PartnerCadence
	{
		/// <summary>Ticks before partners left out are tried again.</summary>
		public const int RetryTicks = 60;

		public enum Outcome { Covered, BackAgain, FirstLeftOut, StillOut }

		/// <summary>The partners did not fit in the last attempt and the retry time has not come yet (or has).</summary>
		public bool LeftOut { get; private set; }

		public uint LeftOutAt { get; private set; }

		/// <summary>How many attempts failed since the world was loaded (the streamer's PartnersLeftOut counter).</summary>
		public int TimesLeftOut { get; private set; }

		/// <summary>Whether the union with the partners is built now: there are partners, and they were not left out less than <see cref="RetryTicks"/> ago.</summary>
		public bool MayTry(int partnerCount, uint now)
		{
			if (partnerCount <= 0)
			{
				LeftOut = false;
				return false;
			}
			return !LeftOut || now - LeftOutAt >= RetryTicks;
		}

		/// <summary>The result of an attempt: covered (and if they were left out before, back again), or left out (the first time of a run of failures gets the warning).</summary>
		public Outcome Note(bool covered, uint now)
		{
			if (covered)
			{
				bool was = LeftOut;
				LeftOut = false;
				return was ? Outcome.BackAgain : Outcome.Covered;
			}
			TimesLeftOut++;
			bool first = !LeftOut;
			LeftOut = true;
			LeftOutAt = now;
			return first ? Outcome.FirstLeftOut : Outcome.StillOut;
		}

		public void Reset()
		{
			LeftOut = false;
			LeftOutAt = 0;
		}
	}

	/// <summary>
	/// Grok review of the Nana fix: a window move writes one log line at most every <see cref="EveryTicks"/> ticks, with how many it held back.
	/// A Nana with only her 8 x 8 support and a hit of 9 u per frame re-centres every tick; the log said so every tick. Terraria-free.
	/// </summary>
	public sealed class MoveLogGate
	{
		public const int EveryTicks = 60;
		private uint _last;
		private bool _any;
		private int _held;

		/// <summary>True when this move writes its line; <paramref name="held"/> is how many moves since the last line were not written.</summary>
		public bool Take(uint now, out int held)
		{
			if (!_any || now - _last >= EveryTicks)
			{
				held = _held;
				_held = 0;
				_last = now;
				_any = true;
				return true;
			}
			_held++;
			held = 0;
			return false;
		}

		public void Reset()
		{
			_any = false;
			_held = 0;
			_last = 0;
		}
	}

	/// <summary>
	/// The collision window's decision, one step per tick (Terraria-free: the streamer, TileCollisionStreaming.PreUpdatePlayers, reads the
	/// session and the world into a <see cref="WindowInput"/> and calls <see cref="Step"/>; the tests call it with synthetic ground). It is
	/// the streamer's logic as it was (when to move, what to build, the fallbacks) plus the Grok review of the Nana fix: the lead for a
	/// union with partners, the retry cadence in <see cref="Cadence"/>, the log gate, and the reasons for every refusal.
	/// </summary>
	public sealed class WindowPlanner
	{
		public const int PollTicks = 4;
		public const int MinTicksBetweenMoves = 10;

		/// <summary>Exact-length position arrays borrowed for one synchronous Step.</summary>
		internal sealed class Positions
		{
			private readonly (int X, int Y)[] _tiles;
			private readonly (int X, int Y)[][] _byCount;
			public int Count { get; private set; }

			public Positions(int slots)
			{
				_tiles = new (int, int)[slots];
				_byCount = new (int, int)[slots + 1][];
				for (int i = 0; i < slots; i++) _byCount[i] = new (int, int)[i];
				_byCount[slots] = _tiles;
			}

			public void Clear() => Count = 0;
			public void Add((int X, int Y) tile) => _tiles[Count++] = tile;
			public (int X, int Y)[] Current()
			{
				var tiles = _byCount[Count];
				if (tiles != _tiles) Array.Copy(_tiles, tiles, Count);
				return tiles;
			}
		}

		/// <summary>What the streamer reads each tick.</summary>
		public readonly struct WindowInput
		{
			public readonly CollisionMesh Installed;
			/// <summary>Tiles of the fighters of the union; [0] is the local one (the lead is its).</summary>
			public readonly (int X, int Y)[] Fighters;
			/// <summary>Tiles of every live partner (the cadence decides whether they are tried this tick).</summary>
			public readonly (int X, int Y)[] Partners;
			public readonly uint Now;
			/// <summary>Slot 0's motion LeadFrames ahead, tiles (ChooseWindow's lead).</summary>
			public readonly int LeadX, LeadY;

			public WindowInput(CollisionMesh installed, (int X, int Y)[] fighters, (int X, int Y)[] partners, uint now, int leadX, int leadY)
			{
				Installed = installed; Fighters = fighters; Partners = partners; Now = now; LeadX = leadX; LeadY = leadY;
			}
		}

		public enum StepKind
		{
			/// <summary>Nothing to do this tick.</summary>
			None,
			/// <summary>A new window was installed.</summary>
			Reloaded,
			/// <summary>No window fits the engine's limits: the installed collision stays.</summary>
			BuildFailed,
			/// <summary>The window was built but the session refused it.</summary>
			ReloadFailed,
		}

		public struct WindowResult
		{
			public StepKind Kind;
			/// <summary>"window", "converter" or "tiles".</summary>
			public string Reason;
			/// <summary>The last build's reason when it failed.</summary>
			public string Why;
			/// <summary>False when the fighters are too far apart: the window follows slot 0 only.</summary>
			public bool All;
			public bool PartnersTried, PartnersIn;
			/// <summary>Why the union with the partners failed (null when it was not tried or fit).</summary>
			public string PartnerWhy;
			public PartnerCadence.Outcome PartnerOutcome;
			/// <summary>This move writes its log line, and how many were held back since the last one.</summary>
			public bool LogMove;
			public int HeldMoves;
		}

		public readonly PartnerCadence Cadence;
		public readonly MoveLogGate LogGate = new();
		private readonly (int W, int H)[] _sizes;
		private CollisionMesh _mine;
		private uint _lastMove, _lastPoll;
		private bool _dirty;

		public WindowPlanner(PartnerCadence cadence, (int W, int H)[] sizes)
		{
			Cadence = cadence;
			_sizes = sizes;
		}

		/// <summary>A tile in the window changed: the next step re-reads it.</summary>
		public void MarkDirty() => _dirty = true;

		/// <summary>The streamer's reset on a world unload.</summary>
		public void Reset()
		{
			_dirty = false;
			_mine = null;
			_lastMove = _lastPoll = 0;
			Cadence.Reset();
			LogGate.Reset();
		}

		/// <summary>The window the planner last installed or validated.</summary>
		public CollisionMesh Mine => _mine;

		private static bool Current(CollisionMesh m, Func<int, int, TileCell> classify)
			=> m.Grid != null && m.StepRamps == TileCollision.StepRampsActive && m.DeferredRamps == 0 && m.DeferredGaps == 0
			   && m.GapBridgeTiles == TileCollision.GapBridgeTilesActive && LocalCollisionWindows.SameAsWorld(m, classify);

		/// <summary>
		/// One tick. <paramref name="classify"/> is the world's tile cell, <paramref name="sampleRect"/> a rectangle of them,
		/// <paramref name="reload"/> installs a mesh in the session and returns the installed one (null: refused).
		/// </summary>
		public WindowResult Step(in WindowInput input, Func<int, int, TileCell> classify, Func<int, int, int, int, TileCell[,]> sampleRect,
			Func<CollisionMesh, CollisionMesh> reload)
		{
			CollisionMesh m = input.Installed;
			uint now = input.Now;
			var result = new WindowResult { All = true };
			(int X, int Y)[] span = input.Fighters;
			bool tryPartners = Cadence.MayTry(input.Partners.Length, now);
			(int X, int Y)[] partners = tryPartners ? input.Partners : Array.Empty<(int X, int Y)>();

			string reason = null;
			bool near = false;
			foreach (var (fx, fy) in span)
				near |= !LocalCollisionWindows.Contains(m, fx, fy, 3);
			foreach (var (fx, fy) in partners)
				near |= !LocalCollisionWindows.Contains(m, fx, fy, 3);
			// Any fighter already outside the sampled union moves it at once, without waiting
			// MinTicksBetweenMoves (a throw can carry it 5 tiles per frame).
			bool out0 = false;
			foreach (var (fx, fy) in span)
				out0 |= !LocalCollisionWindows.Contains(m, fx, fy, 1);
			foreach (var (fx, fy) in partners)
				out0 |= !LocalCollisionWindows.Contains(m, fx, fy, 1);
			bool fresh = !ReferenceEquals(m, _mine);
			bool multiple = span.Length + partners.Length > 1;
			// A spawn or external reload may already have installed the required window.
			if (fresh && !near && multiple == LocalCollisionWindows.IsUnion(m) && Current(m, classify))
			{
				_mine = m;
				_lastPoll = now;
				_dirty = false;
				return result;
			}
			if (multiple && fresh) out0 = near = true;
			if (near && (now - _lastMove >= MinTicksBetweenMoves || out0))
				reason = "window";
			else if (fresh)
				reason = "converter";
			else if (_dirty || now - _lastPoll >= PollTicks)
			{
				_lastPoll = now;
				_dirty = false;
				if (Current(m, classify))
					return result;   // (a flipped step-ramp or gap-bridge gate, or a ramp/bridge waiting for a fighter to leave: rebuilt as a tile change)
				reason = "tiles";
			}
			if (reason == null)
				return result;
			result.Reason = reason;

			CollisionMesh mesh = null;
			string why = null;
			bool all = true;
			// The mains and the partners in one union, the mains' rings first (LocalCollisionWindows.Build); when the partners do not fit,
			// the mains alone below, exactly as before. The local fighter's ring leads (Grok review).
			if (partners.Length > 0)
			{
				mesh = LocalCollisionWindows.Build(span, partners, classify, m.OriginPxX, m.OriginPxY, out why, input.LeadX, input.LeadY);
				result.PartnersTried = true;
				result.PartnersIn = mesh != null;
				result.PartnerWhy = mesh == null ? (string.IsNullOrEmpty(why) ? "no ring fits the engine's limits" : why) : null;
				result.PartnerOutcome = Cadence.Note(mesh != null, now);
			}
			// The same rectangle again: one main, not a window move, and the installed mesh is a rectangle (a union's box, Popo and a
			// distant Nana or a gone dummy, can be far larger than any window: a new one is chosen instead).
			bool sameRect = span.Length == 1 && reason != "window" && !LocalCollisionWindows.IsUnion(m);
			if (mesh == null && span.Length > 1)
				mesh = LocalCollisionWindows.Build(span, classify, m.OriginPxX, m.OriginPxY, out why);
			if (mesh == null && sameRect)
				mesh = TileCollision.Build(sampleRect(m.TileX, m.TileY, m.Width, m.Height), m.TileX, m.TileY, m.OriginPxX, m.OriginPxY, out why);
			foreach (var (sw, sh) in _sizes)
			{
				if (span.Length > 1) break;   // Never fall back to a P1-only window after a union build failure.
				if (mesh != null)
					break;
				if (sameRect && sw >= m.Width && sh >= m.Height)
					continue;   // already tried at that size
				all = TileCollision.ChooseWindow(span, input.LeadX, input.LeadY, sw, sh, out int ax, out int ay);
				mesh = TileCollision.Build(sampleRect(ax, ay, sw, sh), ax, ay, m.OriginPxX, m.OriginPxY, out why);
			}
			result.Why = why;
			if (mesh == null)
			{
				_mine = m;   // keep the installed collision, and do not rebuild three windows every tick
				_lastPoll = now;
				_lastMove = now;
				result.Kind = StepKind.BuildFailed;
				return result;
			}
			CollisionMesh installed = reload(mesh);
			if (installed == null)
			{
				result.Kind = StepKind.ReloadFailed;
				return result;   // the session failed: EngineDriver gives up on its next PreUpdate
			}
			_mine = installed;
			_lastPoll = now;
			if (reason == "window")
				_lastMove = now;
			result.All = all;
			result.Kind = StepKind.Reloaded;
			if (reason != "tiles")
				result.LogMove = LogGate.Take(now, out result.HeldMoves);
			return result;
		}
	}
}
