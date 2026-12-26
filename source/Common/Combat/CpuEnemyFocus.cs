// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// cpu-focus phase A (design: DISENO_SOL_CPU_FOCO_PROYECTILES_20261023): the numbers and the small pure rules of a CPU's automatic
	/// focus on a Terraria enemy. Terraria-free: the synthetic suite compiles this file as it ships.
	/// The focus is the enemy a CPU "has in mind". In this phase it only feeds the projectile aim (<see cref="CpuProjectileAim"/>); the
	/// CPU's own brain still picks its movement and its Melee target, because the native target / lure hooks that would let a CPU walk
	/// to the enemy are not in the shipped DLL (phase B).
	/// </summary>
	public static class CpuFocusRules
	{
		public const int Slots = 4;
		public const float TilePx = 16f;

		/// <summary>An enemy closer than this (Terraria px, from the CPU) can be taken: 50 tiles.</summary>
		public const float AcquirePx = 50f * TilePx;

		/// <summary>A focus farther than this is let go: 65 tiles (hysteresis above <see cref="AcquirePx"/>, so a boundary does not flicker).</summary>
		public const float ReleasePx = 65f * TilePx;

		/// <summary>A focus is kept at least this many engine steps unless it becomes invalid.</summary>
		public const int KeepSteps = 60;

		/// <summary>A selection runs every this many steps, staggered by slot (the focus itself is validated every step).</summary>
		public const int ReviewEvery = 12;

		/// <summary>Steps a focus may stay out of sight before it is let go (the aim is suspended meanwhile).</summary>
		public const int LosGraceSteps = 60;

		/// <summary>Within the same category another enemy replaces the focus only when it is this much closer (distance x 0.75 = 25 % closer).</summary>
		public const float SwitchRatio = 0.75f;

		/// <summary>
		/// The most line-of-sight tests one selection runs. The walk goes best first and stops at the first enemy in sight; when this many
		/// in a row are walled off the next review goes on from there (a rotating start), so a seventh enemy in the open is found one review later.
		/// </summary>
		public const int MaxProbes = 6;

		/// <summary>Melee's CharacterKind of Fox and Falco (MeleeRoster FOX 2, FALCO 20): the first slice of the projectile aim.</summary>
		public const int FoxCss = 2, FalcoCss = 20;

		/// <summary>
		/// Melee's ItemKind (it/forward.h, the same numbers as NpcGrabPolicy.ItemFoxLaser / ItemFalcoLaser) of Fox's and Falco's laser: the only
		/// article the CPU aim may ever touch. The engine's aim export takes a slot and a point, no article kind, so the host keeps every other
		/// article away from it (<see cref="CpuArticleGuard"/>).
		/// </summary>
		public const int ItemKindFoxLaser = 54, ItemKindFalcoLaser = 55;

		/// <summary>The engine's actions 0..13 are Dead*, Sleep and Rebirth (HitBridgeVictims.Bodyless): the fighter is not playing.</summary>
		public const int LastBodylessAction = 13;

		/// <summary>
		/// The focus runs for this slot: the captured option inside Terrasmash, a single-player world that is running, a declared CPU,
		/// and a fighter that is playing (not in a KO, sleep or rebirth action). Anything else holds no focus and publishes no aim.
		/// </summary>
		public static bool Active(bool sessionOpen, bool singlePlayer, bool cpuRole, bool fighterActs)
			=> sessionOpen && singlePlayer && cpuRole && fighterActs; // cpu-focus-active

		/// <summary>The fighter exists and is not in a KO / sleep / rebirth action.</summary>
		public static bool Acts(int exists, int actionState) => exists != 0 && actionState > LastBodylessAction;

		/// <summary>
		/// The first slice: fighters whose only aimed article is the laser (Fox, Falco). The engine's article aim covers more classes
		/// (arrows, fireballs, needles, turnips...), which stay without CPU aim until each family is checked.
		/// </summary>
		public static bool AimsProjectile(int charKind) => charKind == FoxCss || charKind == FalcoCss; // cpu-focus-kind

		/// <summary>This ItemKind is Fox's or Falco's laser.</summary>
		public static bool IsLaserKind(int itemKind) => itemKind == ItemKindFoxLaser || itemKind == ItemKindFalcoLaser; // cpu-focus-laser-kind

		/// <summary>True when a squared distance is inside the circle of <paramref name="radiusPx"/> (false for NaN).</summary>
		public static bool Within(float dx, float dy, float radiusPx)
		{
			float d2 = dx * dx + dy * dy;
			return d2 <= radiusPx * radiusPx; // NaN compares false
		}
	}

	/// <summary>One Terraria enemy as the director sees it. Position is the centre in Terraria px (Y down).</summary>
	public readonly struct FocusNpc
	{
		public readonly int Id;
		/// <summary>Spawn serial (AutoAimNpcIdentity): the same index and type reborn is a different enemy.</summary>
		public readonly ulong Generation;
		public readonly float X, Y;
		/// <summary>AutoAimNpcPriority.Get: 3 boss, 2 elite or boss-head, 1 boss family, 0 normal.</summary>
		public readonly int Category;
		/// <summary>Active, alive, chaseable, not a citizen, not a critter or a dummy, not hidden inside a swallower, with a spawn serial.</summary>
		public readonly bool Eligible;
		/// <summary>
		/// The enemy this one is a part of: the root's index for a segment of a worm (Terraria's realLife, the shared life pool), else its own
		/// index. A segmented enemy counts once in a selection, whatever its length, and its root need not be a target itself (an invulnerable
		/// root leaves its hittable segments in the pool).
		/// </summary>
		public readonly int Group;

		public FocusNpc(int id, ulong generation, float x, float y, int category, bool eligible, int group = -1)
		{
			Id = id; Generation = generation; X = x; Y = y; Category = category; Eligible = eligible;
			Group = group >= 0 ? group : id;
		}
	}

	/// <summary>What the director asks of the world. A harness implements it with plain arrays; the mod with Terraria's NPC list.</summary>
	public interface ICpuFocusWorld
	{
		int NpcCount { get; }
		FocusNpc Npc(int id);
		/// <summary>Terraria's tile line of sight from (<paramref name="fromX"/>, <paramref name="fromY"/>) to that enemy.</summary>
		bool LineClear(int id, float fromX, float fromY);
	}

	public enum FocusEnd : byte { None, Inactive, NewLife, Invalid, Recycled, OutOfRange, NoLineOfSight, Switched, Reset }

	/// <summary>
	/// The per-CPU focus. Deterministic (same inputs, same focus), no allocation after construction. State per engine slot:
	/// the enemy (index + spawn serial), the steps it has been held, the steps it has been out of sight, and where the last
	/// selection stopped. Rules (design section 1, values in <see cref="CpuFocusRules"/>): eligible enemies within the acquisition radius
	/// with a clear line of sight; boss before elite before the rest, then the nearest, then the lowest index; a selection every 12 steps
	/// staggered by slot; the focus is validated every step and let go at once when its enemy dies, despawns, is recycled or stops being
	/// eligible, or when it is farther than the release radius; a lost line of sight is tolerated for 60 steps; a held focus is replaced
	/// only after 60 steps, by a higher category or by one in the same category that is 25 % closer.
	/// A selection tests the line of sight of the best-ranked enemies first, at most <see cref="CpuFocusRules.MaxProbes"/> per review, and
	/// stops at the first one in the open. When all of them are walled off the next review starts after the last one tried (a rotating start,
	/// wrapping at the end), so an enemy in the open is never hidden by the ones that rank above it. A segmented enemy (one group) counts once
	/// per review; the segment tried changes from review to review, so a worm with its nearest segments in a wall still shows one in the open.
	/// </summary>
	public sealed class CpuFocusDirector
	{
		private const int Capacity = 256;
		private readonly bool[] _has = new bool[CpuFocusRules.Slots];
		private readonly int[] _id = new int[CpuFocusRules.Slots];
		private readonly ulong[] _generation = new ulong[CpuFocusRules.Slots];
		private readonly int[] _held = new int[CpuFocusRules.Slots];
		private readonly int[] _outOfSight = new int[CpuFocusRules.Slots];
		private readonly bool[] _clear = new bool[CpuFocusRules.Slots];
		private readonly long[] _life = new long[CpuFocusRules.Slots];
		private readonly FocusEnd[] _lastEnd = new FocusEnd[CpuFocusRules.Slots];
		// Where the last selection of each slot stopped (the key of the last group it tried, all walled off): the next one goes on after it.
		private readonly bool[] _cursorSet = new bool[CpuFocusRules.Slots];
		private readonly int[] _cursorCategory = new int[CpuFocusRules.Slots];
		private readonly float[] _cursorD2 = new float[CpuFocusRules.Slots];
		private readonly int[] _cursorId = new int[CpuFocusRules.Slots];
		// How many times each group has been tried and found walled off, per slot: the next try takes another member.
		private readonly int[] _visits = new int[CpuFocusRules.Slots * Capacity];
		// The enemies of one selection that are eligible and in range (index, squared distance, category, group), in index order.
		private readonly int[] _cId = new int[Capacity];
		private readonly float[] _cD2 = new float[Capacity];
		private readonly int[] _cCategory = new int[Capacity];
		private readonly int[] _cGroup = new int[Capacity];
		// Per group of this selection (stamped, so nothing is cleared): the best-ranked member, the member count.
		private readonly int[] _gStamp = new int[Capacity];
		private readonly int[] _gBest = new int[Capacity];
		private readonly int[] _gCount = new int[Capacity];
		private int _stamp;

		/// <summary>Counters for the log and the tests.</summary>
		public int Acquired, Dropped, Switched, LineProbes;

		public CpuFocusDirector() => Clear();

		public bool Has(int slot) => (uint)slot < CpuFocusRules.Slots && _has[slot];
		public int NpcOf(int slot) => Has(slot) ? _id[slot] : -1;
		public ulong GenerationOf(int slot) => Has(slot) ? _generation[slot] : 0;
		/// <summary>The focus had a clear line to its enemy at the last step. False while the aim must stay suspended.</summary>
		public bool LineClearOf(int slot) => Has(slot) && _clear[slot];
		public int HeldSteps(int slot) => Has(slot) ? _held[slot] : 0;
		public FocusEnd LastEnd(int slot) => (uint)slot < CpuFocusRules.Slots ? _lastEnd[slot] : FocusEnd.None;

		public bool TryGet(int slot, out int npc, out ulong generation, out bool lineClear)
		{
			bool has = Has(slot);
			npc = has ? _id[slot] : -1;
			generation = has ? _generation[slot] : 0;
			lineClear = has && _clear[slot];
			return has;
		}

		/// <summary>A new world, session or creation: every focus gone, the counters back to zero.</summary>
		public void Clear()
		{
			for (int s = 0; s < CpuFocusRules.Slots; s++)
			{
				_has[s] = false; _id[s] = -1; _generation[s] = 0; _held[s] = 0; _outOfSight[s] = 0; _clear[s] = false;
				_life[s] = long.MinValue; _lastEnd[s] = FocusEnd.None; _cursorSet[s] = false;
			}
			Array.Clear(_visits);
			Array.Clear(_gStamp);
			_stamp = 0;
			Acquired = Dropped = Switched = LineProbes = 0;
		}

		public void Release(int slot, FocusEnd why)
		{
			if ((uint)slot >= CpuFocusRules.Slots || !_has[slot]) return;
			_has[slot] = false; _id[slot] = -1; _generation[slot] = 0; _held[slot] = 0; _outOfSight[slot] = 0; _clear[slot] = false;
			_lastEnd[slot] = why;
			Dropped++;
		}

		/// <summary>
		/// One engine step for one slot. <paramref name="active"/> is <see cref="CpuFocusRules.Active"/>. <paramref name="life"/> names the
		/// fighter's life (the session's spawn count): another value is another fighter and the focus is let go. (<paramref name="fromX"/>,
		/// <paramref name="fromY"/>) is the CPU's centre in Terraria px. Returns true while the slot holds a focus.
		/// </summary>
		public bool Step(int slot, long step, long life, bool active, float fromX, float fromY, ICpuFocusWorld world)
		{
			if ((uint)slot >= CpuFocusRules.Slots || world == null) return false;
			if (!active)
			{
				Release(slot, FocusEnd.Inactive);
				_cursorSet[slot] = false;
				return false;
			}
			if (life != _life[slot])
			{
				Release(slot, FocusEnd.NewLife);
				_cursorSet[slot] = false;
				_life[slot] = life;
			}
			if (!float.IsFinite(fromX) || !float.IsFinite(fromY))
			{
				Release(slot, FocusEnd.Invalid);
				return false;
			}
			if (_has[slot]) Validate(slot, fromX, fromY, world);
			long phase = (step + slot) % CpuFocusRules.ReviewEvery;
			if (phase < 0) phase += CpuFocusRules.ReviewEvery;
			if (phase == 0)
			{
				if (!_has[slot]) Take(slot, fromX, fromY, world);
				else if (_held[slot] >= CpuFocusRules.KeepSteps) Reconsider(slot, fromX, fromY, world);
			}
			return _has[slot];
		}

		// The focus' own checks, every step: the enemy is still that enemy, still eligible, in range, and seen (or not out of sight for long).
		private void Validate(int slot, float fromX, float fromY, ICpuFocusWorld world)
		{
			int id = _id[slot];
			if (id < 0 || id >= world.NpcCount) { Release(slot, FocusEnd.Invalid); return; }
			FocusNpc n = world.Npc(id);
			if (!n.Eligible) { Release(slot, FocusEnd.Invalid); return; }
			if (n.Generation != _generation[slot]) { Release(slot, FocusEnd.Recycled); return; }
			if (!CpuFocusRules.Within(n.X - fromX, n.Y - fromY, CpuFocusRules.ReleasePx)) { Release(slot, FocusEnd.OutOfRange); return; }
			_held[slot]++;
			LineProbes++;
			bool clear = world.LineClear(id, fromX, fromY);
			_clear[slot] = clear;
			if (clear) _outOfSight[slot] = 0;
			else if (++_outOfSight[slot] > CpuFocusRules.LosGraceSteps) Release(slot, FocusEnd.NoLineOfSight);
		}

		private void Take(int slot, float fromX, float fromY, ICpuFocusWorld world)
		{
			if (!SelectBest(slot, fromX, fromY, world, out FocusNpc best, out _)) return;
			_has[slot] = true; _id[slot] = best.Id; _generation[slot] = best.Generation;
			_held[slot] = 0; _outOfSight[slot] = 0; _clear[slot] = true; // SelectBest only returns an enemy it saw
			Acquired++;
		}

		private void Reconsider(int slot, float fromX, float fromY, ICpuFocusWorld world)
		{
			if (!SelectBest(slot, fromX, fromY, world, out FocusNpc best, out float bestD2)) return;
			if (best.Id == _id[slot] && best.Generation == _generation[slot]) return;
			FocusNpc cur = world.Npc(_id[slot]);
			// Another segment of the worm already followed is the same enemy: the focus changes segment only when it cannot see its own.
			if (best.Group == cur.Group && _clear[slot]) return;
			float dx = cur.X - fromX, dy = cur.Y - fromY, curD2 = dx * dx + dy * dy;
			bool higher = best.Category > cur.Category;
			bool closer = best.Category == cur.Category && bestD2 <= curD2 * (CpuFocusRules.SwitchRatio * CpuFocusRules.SwitchRatio);
			if (!higher && !closer) return;
			Release(slot, FocusEnd.Switched);
			_has[slot] = true; _id[slot] = best.Id; _generation[slot] = best.Generation;
			_held[slot] = 0; _outOfSight[slot] = 0; _clear[slot] = true;
			Switched++;
		}

		// The best enemy by (category high, squared distance low, index low) inside the acquisition radius whose line of sight is clear.
		// The enemies in range are listed once (index order); the walk then takes the group whose best member ranks next after the slot's
		// cursor, tests one member of it, and goes on until one is in the open or MaxProbes groups were tried. Each group is tried once per
		// review: a worm of eighty segments costs one test, not eighty. Out of budget, the cursor remembers the last group tried; out of
		// groups, the walk wraps to the top and stops where it began (everything was tried: none is in the open).
		private bool SelectBest(int slot, float fromX, float fromY, ICpuFocusWorld world, out FocusNpc best, out float bestD2)
		{
			best = default; bestD2 = 0;
			int m = Gather(fromX, fromY, world);
			if (m == 0) { _cursorSet[slot] = false; return false; }

			bool hasOrigin = _cursorSet[slot];
			int oCat = _cursorCategory[slot], oId = _cursorId[slot];
			float oD2 = _cursorD2[slot];
			bool hasAfter = hasOrigin, wrapped = false;
			int aCat = oCat, aId = oId;
			float aD2 = oD2;
			for (int budget = CpuFocusRules.MaxProbes; budget > 0;)
			{
				int pick = -1;
				for (int c = 0; c < m; c++)
				{
					if (_gBest[_cGroup[c]] != c) continue;                                                       // a group is stood for by its best member
					if (hasAfter && !Better(aCat, aD2, aId, _cCategory[c], _cD2[c], _cId[c])) continue;         // only what ranks after the cursor
					if (wrapped && !Better(_cCategory[c], _cD2[c], _cId[c], oCat, oD2, oId)) continue;          // after the wrap, only what ranks before where it began
					if (pick < 0 || Better(_cCategory[c], _cD2[c], _cId[c], _cCategory[pick], _cD2[pick], _cId[pick])) pick = c;
				}
				if (pick < 0)
				{
					if (hasOrigin && !wrapped) { wrapped = true; hasAfter = false; continue; }                   // the end of the order: go on from the top
					_cursorSet[slot] = false;                                                                    // every group was tried: none is in the open
					return false;
				}
				int g = _cGroup[pick], visit = slot * Capacity + g;
				int member = MemberToTest(visit, pick, m);
				LineProbes++;
				if (world.LineClear(_cId[member], fromX, fromY))
				{
					_cursorSet[slot] = false;
					_visits[visit] = 0;
					best = world.Npc(_cId[member]);
					bestD2 = _cD2[member];
					return true;
				}
				_visits[visit]++;
				budget--;
				hasAfter = true; aCat = _cCategory[pick]; aD2 = _cD2[pick]; aId = _cId[pick];
			}
			_cursorSet[slot] = true; _cursorCategory[slot] = aCat; _cursorD2[slot] = aD2; _cursorId[slot] = aId;
			return false;
		}

		// Lists the eligible enemies inside the acquisition radius and finds each group's best-ranked member. Returns how many were listed.
		private int Gather(float fromX, float fromY, ICpuFocusWorld world)
		{
			int count = Math.Min(world.NpcCount, Capacity), m = 0;
			_stamp++;
			for (int id = 0; id < count; id++)
			{
				FocusNpc n = world.Npc(id);
				if (!n.Eligible || n.Id != id) continue;
				float dx = n.X - fromX, dy = n.Y - fromY;
				if (!CpuFocusRules.Within(dx, dy, CpuFocusRules.AcquirePx)) continue;
				float d2 = dx * dx + dy * dy;
				int g = (uint)n.Group < Capacity ? n.Group : id;
				_cId[m] = id; _cD2[m] = d2; _cCategory[m] = n.Category; _cGroup[m] = g;
				if (_gStamp[g] != _stamp) { _gStamp[g] = _stamp; _gBest[g] = m; _gCount[g] = 1; }
				else
				{
					_gCount[g]++;
					int b = _gBest[g];
					if (Better(n.Category, d2, id, _cCategory[b], _cD2[b], _cId[b])) _gBest[g] = m;
				}
				m++;
			}
			return m;
		}

		// The member of a group to test now: its best-ranked one on the first visit, then the other members in index order, one more each time
		// the group is found walled off (so every member gets its turn).
		private int MemberToTest(int visit, int best, int m)
		{
			int g = _cGroup[best], members = _gCount[g];
			if (members <= 1) return best;
			int k = _visits[visit] % members;
			if (k == 0) return best;
			for (int c = 0; c < m; c++)
				if (_cGroup[c] == g && c != best && --k == 0) return c;
			return best;
		}

		// a is better than b: higher category, then the nearer, then the lower index (a total order: the same input gives the same focus).
		private static bool Better(int catA, float d2A, int idA, int catB, float d2B, int idB)
			=> catA != catB ? catA > catB : d2A != d2B ? d2A < d2B : idA < idB;
	}

	/// <summary>What <see cref="CpuArticleGuard"/> reads of the engine's article list (the host's item snapshot).</summary>
	public interface ICpuItemView
	{
		int Count { get; }
		/// <summary>False when the list may be missing articles (the host copies a fixed number of them): nothing can be ruled out.</summary>
		bool Complete { get; }
		uint Uid(int i);
		/// <summary>
		/// The slot whose aim would turn this article if it left a hand now: its owner when a fighter owns it, else the fighter holding it
		/// (-1 when none does), or <see cref="CpuArticleGuard.UnknownHolder"/> when it is held and neither is known.
		/// </summary>
		int HolderSlot(int i);
		int Kind(int i);
		bool Held(int i);
	}

	/// <summary>
	/// The article-kind restriction of the CPU aim. The engine's aim export (mtb_set_article_aim) takes a slot and a point and no article kind,
	/// and it turns every compatible article that leaves that slot's hands: Fox's and Falco's laser, but also a turnip a CPU picked up and
	/// throws (docs/AUTO_AIM_VERIFY.md). So the host never opens the aim for a slot that has held an article that is not a laser while that
	/// article still exists: a held article is remembered by its uid until it disappears from the list (it may be released, dropped or struck
	/// loose later, and the engine remembers its last carrier). With nothing remembered, the only article that can leave the slot is its own
	/// laser. Per slot, allocation-free after construction.
	/// </summary>
	public sealed class CpuArticleGuard
	{
		private const int PerSlot = 16;

		/// <summary>A held article whose holder the host could not learn: it may be this slot's, so it counts for every slot.</summary>
		public const int UnknownHolder = -2;

		private readonly uint[] _uid = new uint[CpuFocusRules.Slots * PerSlot];
		private readonly int[] _count = new int[CpuFocusRules.Slots];
		private readonly bool[] _overflow = new bool[CpuFocusRules.Slots];
		private readonly bool[] _unknown = new bool[CpuFocusRules.Slots];

		/// <summary>No article besides a laser has been in this slot's hands (or cannot be ruled out): its aim may be open.</summary>
		public bool IsClear(int slot) => (uint)slot < CpuFocusRules.Slots && _count[slot] == 0 && !_overflow[slot] && !_unknown[slot]; // cpu-focus-guard-clear

		/// <summary>How many articles the slot has held that still exist.</summary>
		public int Tracked(int slot) => (uint)slot < CpuFocusRules.Slots ? _count[slot] : 0;

		/// <summary>A new session, creation or world: the articles are gone.</summary>
		public void Reset()
		{
			Array.Clear(_uid);
			Array.Clear(_count);
			Array.Clear(_overflow);
			Array.Clear(_unknown);
		}

		/// <summary>One engine step for one slot (every step the slot's aim could open): forget what no longer exists, note what it carries now.</summary>
		public void Observe(int slot, ICpuItemView view)
		{
			if ((uint)slot >= CpuFocusRules.Slots || view == null) return;
			int n = view.Count, at = slot * PerSlot;
			_unknown[slot] = !view.Complete;
			if (view.Complete)
			{
				for (int t = 0; t < _count[slot];)
				{
					bool alive = false;
					for (int i = 0; i < n && !alive; i++) alive = view.Uid(i) == _uid[at + t];
					if (alive) t++;
					else _uid[at + t] = _uid[at + --_count[slot]];
				}
			}
			for (int i = 0; i < n; i++)
			{
				if (!view.Held(i) || CpuFocusRules.IsLaserKind(view.Kind(i))) continue; // cpu-focus-guard-held
				int holder = view.HolderSlot(i);
				if (holder != slot && holder != UnknownHolder) continue; // cpu-focus-guard-owner
				uint uid = view.Uid(i);
				bool known = false;
				for (int t = 0; t < _count[slot] && !known; t++) known = _uid[at + t] == uid;
				if (known) continue;
				if (_count[slot] == PerSlot) _overflow[slot] = true;
				else _uid[at + _count[slot]++] = uid;
			}
		}
	}

	/// <summary>What a CPU's projectile aim decided this step.</summary>
	public enum AimVerdict : byte
	{
		/// <summary>Publish the enemy's position as the article aim.</summary>
		Aim,
		/// <summary>The gate is closed: option off or not Terrasmash, a multiplayer world, not a CPU, or the fighter is not playing.</summary>
		Closed,
		/// <summary>No focus (nothing in range or in sight).</summary>
		NoFocus,
		/// <summary>The focus is a Melee fighter. Never aimed at.</summary>
		FighterTarget,
		/// <summary>This fighter's projectile is not in the first slice (only Fox and Falco lasers are).</summary>
		Unsupported,
		/// <summary>The enemy is out of sight now (tile line of sight): the aim is suspended, the focus kept.</summary>
		LineBlocked,
		/// <summary>The enemy is behind the fighter and the engine's article turn is not used for CPUs in this phase.</summary>
		Behind,
		/// <summary>A coordinate is not finite.</summary>
		NotFinite,
		/// <summary>The fighter has held an article that is not a laser (a turnip, an item) that still exists: the engine would aim that too.</summary>
		OtherArticle,
	}

	public enum FocusTargetKind : byte { None, Npc, Fighter }

	/// <summary>Everything the aim decision reads, as plain values.</summary>
	public struct CpuAimRequest
	{
		/// <summary><see cref="CpuEnemySession.Open"/>: the option captured on, inside Terrasmash.</summary>
		public bool SessionOpen;
		public bool SinglePlayer;
		public bool CpuRole;
		public bool FighterActs;
		/// <summary>Melee's CharacterKind of the CPU.</summary>
		public int CharKind;
		public FocusTargetKind Target;
		/// <summary>
		/// <see cref="CpuArticleGuard.IsClear"/>: nothing but a laser can leave this fighter's hands. False (the default) keeps the aim shut, so a
		/// caller that forgets to ask never opens it.
		/// </summary>
		public bool OnlyLaser;
		/// <summary>The focus has a clear tile line to its enemy right now.</summary>
		public bool LineClear;
		/// <summary>Enemy X minus fighter X (Terraria px) and the fighter's facing (+1 / -1).</summary>
		public float DeltaX, Facing;
		/// <summary>The enemy's position in Melee units, Y up (what mtb_set_article_aim takes).</summary>
		public float AimX, AimY;
	}

	/// <summary>
	/// The projectile aim of a CPU, decided from plain values. The engine does the turning, once, when the projectile is born
	/// (mtb_set_article_aim, the same export the player's Auto Aim uses); the host only says where the enemy is while the gate is open.
	/// Never an aim at a Melee fighter, never without the captured option, never in multiplayer, and in this first slice only Fox's and
	/// Falco's lasers: the fighter must be one of them and must not have held any other article (the export has no article kind).
	/// A target behind the fighter is not aimed at (the engine's article turn is not used for CPUs yet).
	/// </summary>
	public static class CpuProjectileAim
	{
		public static AimVerdict Decide(in CpuAimRequest r)
		{
			if (!CpuFocusRules.Active(r.SessionOpen, r.SinglePlayer, r.CpuRole, r.FighterActs)) return AimVerdict.Closed;          // cpu-focus-closed
			if (r.Target == FocusTargetKind.Fighter) return AimVerdict.FighterTarget;                                                  // cpu-focus-fighter
			if (r.Target != FocusTargetKind.Npc) return AimVerdict.NoFocus;
			if (!CpuFocusRules.AimsProjectile(r.CharKind)) return AimVerdict.Unsupported;
			if (!r.OnlyLaser) return AimVerdict.OtherArticle;                                                                          // cpu-focus-laser-only
			if (!float.IsFinite(r.AimX) || !float.IsFinite(r.AimY) || !float.IsFinite(r.DeltaX) || !float.IsFinite(r.Facing)) return AimVerdict.NotFinite;
			if (!r.LineClear) return AimVerdict.LineBlocked;                                                                           // cpu-focus-los
			if (r.DeltaX * r.Facing < 0f) return AimVerdict.Behind;                                                                    // cpu-focus-front
			return AimVerdict.Aim;
		}
	}
}
