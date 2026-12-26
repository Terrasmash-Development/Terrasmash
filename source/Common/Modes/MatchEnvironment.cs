// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;

namespace MeleeTerraria.Common.Modes
{
	/// <summary>
	/// The original (Smash) modes' match environment, the pure part (Terraria-free; docs/TERRASMASH_MODES.md, "Entorno de los
	/// modos originales"). User decision D-user-original-mode-env: while a STOCK / TIME / STAMINA match is on, the world is
	/// paused (no time, no day/night, no spawns, no events, no natural bosses) and the stage is clean (no hostile NPC in the
	/// arena); Terrasmash is unchanged. MatchEnvironmentSystem applies these decisions to Terraria.
	/// </summary>
	public static class MatchEnvironmentRules
	{
		/// <summary>The local match wants the paused world: an original mode (map anchor) whose anchor is placed, in a world.</summary>
		public static bool LocalMatchWantsEnvironment(bool originalMode, bool anchorActive, bool inWorld) => originalMode && anchorActive && inWorld;

		/// <summary>The Final Destination background shows only on a built Final Destination, for the local player's match.</summary>
		public static bool WantsFinalDestinationBackground(bool localMatch, bool finalDestinationBuilt) => localMatch && finalDestinationBuilt;

		/// <summary>
		/// The match frame the background follows: Melee's stage timer runs from the stage start callback (GO), so the frames
		/// before GO (the countdown) all show phase 1's start.
		/// </summary>
		public static bool MatchClockRuns(bool envActive, bool countdownLocked, int readyStepsLeft) => envActive && !countdownLocked && readyStepsLeft <= 0;
	}

	/// <summary>A world-pixel rectangle (left, top, right, bottom), Terraria's y down.</summary>
	public readonly struct ArenaBox
	{
		public readonly float Left, Top, Right, Bottom;

		public ArenaBox(float left, float top, float right, float bottom)
		{
			Left = Math.Min(left, right);
			Right = Math.Max(left, right);
			Top = Math.Min(top, bottom);
			Bottom = Math.Max(top, bottom);
		}

		public bool Intersects(float x, float y, float w, float h) => x < Right && x + w > Left && y < Bottom && y + h > Top;

		public override string ToString() => $"({Left:0}, {Top:0})-({Right:0}, {Bottom:0}) px";
	}

	/// <summary>
	/// Who wants the paused world. Single player: the local match. A server: every client that reported an original match
	/// (the original modes are host-wide: one client's match pauses the world for everybody), until it reports the end or leaves.
	/// </summary>
	public sealed class MatchEnvironmentAuthority
	{
		private readonly Dictionary<int, ArenaBox> _clients = new();
		private bool _local;
		private ArenaBox _localBox;

		public bool Active => _local || _clients.Count > 0;

		public int ClientCount => _clients.Count;

		/// <summary>Every arena that must stay clean (the local one and each client's).</summary>
		public IEnumerable<ArenaBox> Boxes
		{
			get
			{
				if (_local)
					yield return _localBox;
				foreach (var b in _clients.Values)
					yield return b;
			}
		}

		/// <summary>The local match (single player). Returns true when <see cref="Active"/> changed.</summary>
		public bool SetLocal(bool on, ArenaBox box)
		{
			bool was = Active;
			_local = on;
			_localBox = box;
			return was != Active;
		}

		/// <summary>A client's report (server). Returns true when <see cref="Active"/> changed.</summary>
		public bool SetClient(int player, bool on, ArenaBox box)
		{
			bool was = Active;
			if (on)
				_clients[player] = box;
			else
				_clients.Remove(player);
			return was != Active;
		}

		/// <summary>A client left (server): its match is over for the world. Returns true when <see cref="Active"/> changed.</summary>
		public bool RemoveClient(int player) => SetClient(player, false, default);

		public void Clear()
		{
			_clients.Clear();
			_local = false;
		}
	}

	/// <summary>What the clean-stage rule needs to know about one NPC (filled from Terraria's NPC by the system).</summary>
	public struct NpcFacts
	{
		public int WhoAmI;
		public bool Active, Friendly, TownNPC, ActsLikeTownNPC, Critter, Boss, CountsAsBoss, HasBossHead, Immortal, DontTakeDamage;
		public int LifeMax, Rarity, RealLife;
		public float X, Y, Width, Height;
		public string Name;
	}

	/// <summary>
	/// The clean stage (Melee has no enemy on a stage): hostile NPCs inside the arena's blast-zone box are despawned the way
	/// vanilla despawns an NPC that is too far away (NPC.CheckActive: active = false, no loot, no kill count; tModLoader IL
	/// IL_033F..IL_0399). Never a town NPC, a friendly or bound NPC, a critter, a boss or a boss part, an NPC with a boss head
	/// icon (lunar pillars, event minibosses), a rare NPC (Lifeform Analyzer rarity), an immortal one (target dummy) or one that
	/// cannot be hurt (Old One's Army portals, the Mysterious Tablet). A multi-part NPC (worms: realLife) goes or stays whole.
	/// </summary>
	public static class ArenaCleanup
	{
		public static bool IsBossLike(in NpcFacts f) => f.Active && (f.Boss || f.CountsAsBoss || f.HasBossHead);

		/// <summary>An NPC the clean-stage rule may remove (wherever it is).</summary>
		public static bool IsRemovableHostile(in NpcFacts f) =>
			f.Active && !f.Friendly && !f.TownNPC && !f.ActsLikeTownNPC && !f.Critter && f.LifeMax > 5 && !IsBossLike(f)
			&& f.Rarity <= 0 && !f.Immortal && !f.DontTakeDamage;

		/// <summary>The NPCs to despawn: every member of a group (realLife) is removable and at least one member is inside a box.</summary>
		public static List<int> Pick(IReadOnlyList<NpcFacts> npcs, IEnumerable<ArenaBox> boxes)
		{
			var result = new List<int>();
			var boxList = new List<ArenaBox>(boxes);
			if (boxList.Count == 0 || npcs == null)
				return result;
			// group key: the realLife root when it points at an active NPC, else the NPC itself
			var byIndex = new Dictionary<int, NpcFacts>();
			foreach (var f in npcs)
				if (f.Active)
					byIndex[f.WhoAmI] = f;
			var groups = new Dictionary<int, List<NpcFacts>>();
			foreach (var f in byIndex.Values)
			{
				int key = f.RealLife >= 0 && byIndex.ContainsKey(f.RealLife) ? f.RealLife : f.WhoAmI;
				if (!groups.TryGetValue(key, out var g))
					groups[key] = g = new List<NpcFacts>();
				g.Add(f);
			}
			foreach (var g in groups.Values)
			{
				bool allRemovable = true, anyInside = false;
				foreach (var f in g)
				{
					if (!IsRemovableHostile(f))
					{
						allRemovable = false;
						break;
					}
					foreach (var b in boxList)
						if (b.Intersects(f.X, f.Y, f.Width, f.Height))
						{
							anyInside = true;
							break;
						}
				}
				if (allRemovable && anyInside)
					foreach (var f in g)
						result.Add(f.WhoAmI);
			}
			result.Sort();
			return result;
		}

		/// <summary>
		/// Why an original match must not start now (shown on the stage select), or null. A boss fight is never cut short
		/// and never pulled into a Smash arena: any boss, boss part or NPC with a boss head icon alive anywhere in the world
		/// (the original modes are host-wide), or the Moon Lord's arrival countdown (NPC.MoonLordCountdown, run by
		/// Main.UpdateTime IL_04BD..IL_0510). Everything else is paused by the environment instead of refused.
		/// </summary>
		public static string StartRefusal(IReadOnlyList<NpcFacts> npcs, int moonLordCountdown)
		{
			if (npcs != null)
				foreach (var f in npcs)
					if (IsBossLike(f))
						return $"A BOSS FIGHT IS ON ({(string.IsNullOrEmpty(f.Name) ? "a boss" : f.Name.ToUpperInvariant())}): FINISH IT BEFORE A SMASH MATCH";
			if (moonLordCountdown > 0)
				return "THE MOON LORD IS COMING: FINISH THAT FIGHT BEFORE A SMASH MATCH";
			return null;
		}
	}

	/// <summary>The event starts the paused world holds back: they happen right after the match instead (nothing is lost).</summary>
	public enum DeferredEventKind
	{
		Invasion,
		SlimeRain,
		Rain,
		PumpkinMoon,
		FrostMoon,
		OldOnesArmy,
	}

	/// <summary>
	/// The queue of event starts asked for during a match (a Martian Probe that escapes, a server request, another mod...):
	/// kept in order, one entry per kind and argument, and handed back when the match ends.
	/// </summary>
	public sealed class DeferredEvents
	{
		private readonly List<(DeferredEventKind Kind, int Arg)> _list = new();

		public int Count => _list.Count;

		/// <summary>Adds a start; false when the same start is already waiting.</summary>
		public bool Add(DeferredEventKind kind, int arg)
		{
			foreach (var e in _list)
				if (e.Kind == kind && e.Arg == arg)
					return false;
			_list.Add((kind, arg));
			return true;
		}

		/// <summary>Every waiting start, in the order asked, and the queue is emptied.</summary>
		public List<(DeferredEventKind Kind, int Arg)> Drain()
		{
			var r = new List<(DeferredEventKind, int)>(_list);
			_list.Clear();
			return r;
		}

		public void Clear() => _list.Clear();
	}

	/// <summary>
	/// The world clock as Main.UpdateTime moves it (time, day or night, moon phase, the dial fast-forwards and their
	/// cooldowns). Saved when the match starts and written back exactly when it ends.
	/// </summary>
	public struct WorldClock : IEquatable<WorldClock>
	{
		public double Time;
		public bool DayTime;
		public int MoonPhase;
		public bool FastForwardToDawn, FastForwardToDusk;
		public int SundialCooldown, MoondialCooldown;

		public bool Equals(WorldClock o) =>
			Time.Equals(o.Time) && DayTime == o.DayTime && MoonPhase == o.MoonPhase && FastForwardToDawn == o.FastForwardToDawn
			&& FastForwardToDusk == o.FastForwardToDusk && SundialCooldown == o.SundialCooldown && MoondialCooldown == o.MoondialCooldown;

		public override bool Equals(object obj) => obj is WorldClock c && Equals(c);

		public override int GetHashCode() => HashCode.Combine(Time, DayTime, MoonPhase, FastForwardToDawn, FastForwardToDusk, SundialCooldown, MoondialCooldown);

		public override string ToString() =>
			$"{(DayTime ? "day" : "night")} {Time:0.##}, moon {MoonPhase}, dawn ff {FastForwardToDawn}, dusk ff {FastForwardToDusk}, dials {SundialCooldown}/{MoondialCooldown}";
	}

	/// <summary>
	/// The paused world's state machine, Terraria-free: the clock saved at the start and given back at the end, the event
	/// starts held back, and how many world ticks the pause covered. MatchEnvironmentSystem drives it.
	/// </summary>
	public sealed class PausedWorld
	{
		public bool Active { get; private set; }
		public WorldClock Saved { get; private set; }
		/// <summary>The real clock while the live one is the match's; null when the live clock is the real one.</summary>
		public WorldClock? RealClock => Active ? Saved : null;
		public long PausedTicks { get; private set; }
		public readonly DeferredEvents Deferred = new();

		/// <summary>The match starts: the clock is saved. False if it was already on.</summary>
		public bool Begin(WorldClock now)
		{
			if (Active)
				return false;
			Saved = now;     // before Active: an autosave reads RealClock from its own thread
			Active = true;
			PausedTicks = 0;
			return true;
		}

		/// <summary>One world tick passed while paused (Main.UpdateTime was not run).</summary>
		public void Tick()
		{
			if (Active)
				PausedTicks++;
		}

		/// <summary>The match ends: the clock to write back (exactly the saved one) and the event starts to run now.</summary>
		public bool End(out WorldClock restore, out List<(DeferredEventKind Kind, int Arg)> starts)
		{
			restore = Saved;
			starts = Deferred.Drain();
			if (!Active)
				return false;
			Active = false;
			return true;
		}

		/// <summary>The world is gone (unload): nothing to restore, nothing to start.</summary>
		public void Forget()
		{
			Active = false;
			PausedTicks = 0;
			Deferred.Clear();
		}
	}
}
