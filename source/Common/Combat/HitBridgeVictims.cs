// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Runtime.InteropServices;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Physics;

namespace MeleeTerraria.Common.Combat
{
	// The hit bridge for the CPU dummies (agent:bridge-dummies; docs/HIT_BRIDGE.md, "Puente para los munecos de CPU").
	// THIS FILE MUST STAY TERRARIA-FREE (like HitBridgeLogic.cs): the synthetic host compiles it as it ships and runs it
	// against the real melee_core.dll. HitBridgeDummies.cs collects Terraria's facts (NPCs, projectiles, tiles) and asks this.

	/// <summary>mtb.h MtbHurtbox (64 B, MTB v2.22): one hurt capsule of a fighter, Melee units.</summary>
	[StructLayout(LayoutKind.Sequential)]
	public struct MtbHurtbox
	{
		public uint Size;
		public int Slot, Index, State, Height, Bone, Grabbable, BodyStatus;
		public float AX, AY, AZ, BX, BY, BZ, Radius;
		public uint Flags;
	}

	/// <summary>
	/// The two pure reads of melee_core.dll MTB v2.22 (~/melee-pc/core-bridge-dummies, mtb.h block "hit bridge for the CPU
	/// dummies"), found BY NAME: mtb_read_hit_stats_slot (the bridge's counters of one victim slot) and mtb_read_hurtboxes
	/// (a fighter's hurt capsules). A DLL without them (v2.21 and older, e.g. db4f89ea) leaves both false: the bridge then keeps
	/// one hit in flight for the whole engine and gives the dummies a Terraria-player-sized body. Never throws.
	/// </summary>
	public static class HitBridgeVictimNative
	{
		public const int HurtboxSize = 64;
		public const uint HurtStale = 0x1, HurtRoot = 0x2;
		public const int HurtIntangible = 2;
		/// <summary>mtb.h MTB_SUB_PARTNER (NativeNana.SubPartner; this file stays free of that one).</summary>
		public const int SubPartner = 1;

		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int StatsSlotFn(int slot, ref MtbHitStats stats);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int HurtboxesFn(int slot, [In, Out] MtbHurtbox[] buf, int cap);

		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int StatsSubFn(int slot, int sub, ref MtbHitStats stats);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int HurtboxesSubFn(int slot, int sub, [In, Out] MtbHurtbox[] buf, int cap);

		private static StatsSlotFn _stats;
		private static HurtboxesFn _hurt;
		private static StatsSubFn _statsSub;
		private static HurtboxesSubFn _hurtSub;
		private static string _boundPath;

		public static bool HasSlotStats => Bind() && _stats != null;
		public static bool HasHurtboxes => Bind() && _hurt != null;

		/// <summary>nana-hits (MTB v2.50 r4): the engine takes a hit on a slot's Nana (MtbIncomingHit.VictimSub 1) and reads her capsules and
		/// her counters. False with any older DLL, which refuses VictimSub 1 (MTB_E_HIT): the host then never offers her one.</summary>
		public static bool HasPartnerHits => Bind() && _statsSub != null && _hurtSub != null && _stats != null;

		/// <summary>Binds once per loaded DLL. False while MeleeCore has no DLL.</summary>
		public static bool Bind()
		{
			if (!MeleeCore.IsLoaded)
				return false;
			if (_boundPath != null && string.Equals(_boundPath, MeleeCore.LoadedPath, StringComparison.OrdinalIgnoreCase))
				return true;
			_boundPath = MeleeCore.LoadedPath;
			_stats = null;
			_hurt = null;
			_statsSub = null;
			_hurtSub = null;
			if (Marshal.SizeOf<MtbHurtbox>() != HurtboxSize || (int)Marshal.OffsetOf<MtbHurtbox>("BodyStatus") != 28
			    || (int)Marshal.OffsetOf<MtbHurtbox>("AX") != 32 || (int)Marshal.OffsetOf<MtbHurtbox>("BX") != 44
			    || (int)Marshal.OffsetOf<MtbHurtbox>("Radius") != 56)
				return true;   // a layout this file does not match: both reads stay off
			IntPtr h;
			try { h = NativeLibrary.Load(_boundPath); }   // the module MeleeCore loaded: one more reference, never freed
			catch (Exception) { return true; }
			if (NativeLibrary.TryGetExport(h, "mtb_read_hit_stats_slot", out IntPtr fs))
				_stats = Marshal.GetDelegateForFunctionPointer<StatsSlotFn>(fs);
			if (NativeLibrary.TryGetExport(h, "mtb_read_hurtboxes", out IntPtr fh))
				_hurt = Marshal.GetDelegateForFunctionPointer<HurtboxesFn>(fh);
			if (NativeLibrary.TryGetExport(h, "mtb_read_hit_stats_sub", out IntPtr fss))
				_statsSub = Marshal.GetDelegateForFunctionPointer<StatsSubFn>(fss);
			if (NativeLibrary.TryGetExport(h, "mtb_read_hurtboxes_sub", out IntPtr fhs))
				_hurtSub = Marshal.GetDelegateForFunctionPointer<HurtboxesSubFn>(fhs);
			return true;
		}

		/// <summary>The counters of the hits for one victim slot (0 or a negative MTB code).</summary>
		public static int ReadStatsSlot(int slot, out MtbHitStats stats)
		{
			stats = default;
			stats.Size = HitBridgeNative.StatsSize;
			if (MeleeCore.Hidden(slot)) return MeleeCore.E_NO_FIGHTER;   // R16: the phantom victim is no victim of the host
			return MeleeCore.EnterLive() && HasSlotStats ? _stats(slot, ref stats) : MeleeCore.E_STATE;
		}

		/// <summary>The hurt capsules of slot's fighter: how many (copies up to buf.Length), or a negative MTB code.</summary>
		public static int ReadHurtboxes(int slot, MtbHurtbox[] buf) => MeleeCore.Hidden(slot) ? MeleeCore.E_NO_FIGHTER : MeleeCore.EnterLive() && HasHurtboxes ? _hurt(slot, buf, buf?.Length ?? 0) : MeleeCore.E_STATE;

		/// <summary>nana-hits: the counters of the hits on slot's Nana (0 or a negative MTB code).</summary>
		public static int ReadPartnerStats(int slot, out MtbHitStats stats)
		{
			stats = default;
			stats.Size = HitBridgeNative.StatsSize;
			if (MeleeCore.Hidden(slot)) return MeleeCore.E_NO_FIGHTER;
			return MeleeCore.EnterLive() && HasPartnerHits ? _statsSub(slot, SubPartner, ref stats) : MeleeCore.E_STATE;
		}

		/// <summary>nana-hits: the hurt capsules of slot's Nana: how many (0 without her), or a negative MTB code.</summary>
		public static int ReadPartnerHurtboxes(int slot, MtbHurtbox[] buf) => MeleeCore.Hidden(slot) ? MeleeCore.E_NO_FIGHTER : MeleeCore.EnterLive() && HasPartnerHits ? _hurtSub(slot, SubPartner, buf, buf?.Length ?? 0) : MeleeCore.E_STATE;
	}

	/// <summary>
	/// One <see cref="HitTickBrain"/> per victim (engine slot 0 = the local fighter, 1..3 = CPU dummies): every victim has its own
	/// one-hit-per-tick arbiter and its own spent memory (an enemy's swing that hit slot 0 can still hit slot 2 once, as one
	/// Melee hitbox activation hits each victim once). The engine's verdict of each queued hit:
	///  - with mtb_read_hit_stats_slot (MTB v2.22): each victim reads its own counters, so all victims can have a hit in the
	///    same step;
	///  - without it (db4f89ea and older): the counters are global, so at most ONE hit is in flight for the whole engine (the
	///    other victims' hits of that tick are "busy": not queued, not spent, offered again next tick while the contact lasts);
	///    the victim after the last one that queued goes first next time, so no victim starves.
	/// nana-hits: an Ice Climbers slot has a second victim, its Nana, with a brain of her own (her own spent memory, recovery window and
	/// shield window: a hit on Popo never protects her, nor hers him). Victim indices: 0..3 the slots' main fighters, 4..7 their partners.
	/// </summary>
	public sealed class HitVictimSet
	{
		public const int Slots = HitBridgeLogic.MaxSlots;
		/// <summary>nana-hits: every victim index, the partners' included.</summary>
		public const int Victims = 2 * Slots;

		public static int PartnerOf(int slot) => slot + Slots;
		public static bool IsPartner(int victim) => victim >= Slots;
		/// <summary>The engine slot of a victim index.</summary>
		public static int SlotOf(int victim) => victim % Slots;

		/// <summary>Reads the counters of victim <c>slot</c> (a victim index), or the global ones for slot &lt; 0. 0 = OK.</summary>
		public delegate int StatsFn(int slot, out MtbHitStats stats);

		public readonly HitTickBrain[] Brains = new HitTickBrain[Victims];
		private int _next;

		/// <summary>Flushes held back because another victim's hit held the engine (global counters only).</summary>
		public int HeldBack;

		/// <summary>d2d-reflect (MTB v2.47): the "countered" counter of victim <c>slot</c> (global for slot &lt; 0), read with the hit
		/// counters so a hit a counter answered resolves as <see cref="HitTickBrain.Fate.Countered"/>. Null: 0 (no seam, the old rule).</summary>
		public Func<int, uint> CounteredOf;

		public HitVictimSet(int npcSlots)
		{
			for (int v = 0; v < Victims; v++)
				Brains[v] = new HitTickBrain(npcSlots);
		}

		public bool AnyInFlight
		{
			get
			{
				foreach (HitTickBrain b in Brains)
					if (b.InFlight)
						return true;
				return false;
			}
		}

		public int CandidateCount
		{
			get
			{
				int n = 0;
				foreach (HitTickBrain b in Brains)
					n += b.CandidateCount;
				return n;
			}
		}

		public void Reset()
		{
			foreach (HitTickBrain b in Brains)
				b.Reset();
			_next = 0;
			HeldBack = 0;
		}

		/// <summary>nana-hits: forgets everything about one slot's fighters.</summary>
		public void ResetSlot(int slot)
		{
			Brains[slot].Reset();
			Brains[PartnerOf(slot)].Reset();
		}

		public void DiscardCandidates()
		{
			foreach (HitTickBrain b in Brains)
				b.DiscardCandidates();
		}

		public void AbortInflight()
		{
			foreach (HitTickBrain b in Brains)
				b.AbortInflight();
		}

		/// <summary>
		/// The tick is over: each victim's brain queues at most one hit (results[v], default when it had no offers). Returns how
		/// many were queued. <paramref name="perSlot"/>: the DLL has mtb_read_hit_stats_slot.
		/// </summary>
		public int Flush(uint frame, HitTickBrain.ApplyHitFn apply, StatsFn stats, bool perSlot, HitTickBrain.FlushResult[] results)
		{
			for (int v = 0; v < Victims; v++)
				results[v] = default;
			int queued = 0;
			if (perSlot)
			{
				for (int v = 0; v < Victims; v++)
				{
					HitTickBrain b = Brains[v];
					if (b.CandidateCount == 0)
						continue;
					if (stats(v, out MtbHitStats st) != 0)
					{
						b.DiscardCandidates();
						continue;
					}
					results[v] = b.Flush(frame, apply, in st, false, CounteredOf?.Invoke(v) ?? 0u);
					if (results[v].Queued)
						queued++;
				}
				return queued;
			}
			bool held = AnyInFlight;
			// _next is the victim that goes first, and a queued hit advances it for the NEXT tick.
			// Reading the field inside this loop skips the victim just after the one that queued:
			// k moves forward while _next jumps, so that victim stays a candidate and is never marked busy.
			int start = _next;
			for (int k = 0; k < Victims; k++)
			{
				int v = (start + k) % Victims;
				HitTickBrain b = Brains[v];
				if (b.CandidateCount == 0)
					continue;
				if (stats(-1, out MtbHitStats g) != 0)
				{
					b.DiscardCandidates();
					continue;
				}
				results[v] = b.Flush(frame, apply, in g, held, CounteredOf?.Invoke(-1) ?? 0u);
				if (results[v].Busy && held)
					HeldBack++;
				if (results[v].Queued)
				{
					queued++;
					held = true;
					_next = (v + 1) % Victims;
				}
			}
			return queued;
		}

		/// <summary>After an engine step: each victim's hit in flight gets its verdict (fates[v], None without one).</summary>
		public void Resolve(StatsFn stats, bool perSlot, HitTickBrain.Fate[] fates, uint frame = uint.MaxValue)
		{
			for (int v = 0; v < Victims; v++)
				fates[v] = HitTickBrain.Fate.None;
			bool haveGlobal = false;
			MtbHitStats g = default;
			for (int v = 0; v < Victims; v++)
			{
				HitTickBrain b = Brains[v];
				if (!b.InFlight)
					continue;
				if (perSlot)
				{
					if (stats(v, out MtbHitStats st) == 0)
						fates[v] = b.Resolve(in st, frame, CounteredOf?.Invoke(v) ?? 0u);
					continue;
				}
				if (!haveGlobal)
				{
					if (stats(-1, out g) != 0)
						return;
					haveGlobal = true;
				}
				fates[v] = b.Resolve(in g, frame, CounteredOf?.Invoke(-1) ?? 0u);
			}
		}
	}

	/// <summary>
	/// The swing of a Terraria enemy against a CPU dummy: NpcSwing's port decision (Idle -> Startup 12 -> Active 5 -> Recovery
	/// 26, engaging within 24 px of touching), one state per (enemy, victim index of <see cref="HitVictimSet"/>), because a dummy is not a Terraria player and
	/// NpcSwing only watches the local one. Terraria's AI is not changed (enemies keep chasing players): an enemy that happens
	/// to be next to a dummy winds up and hits it, as it would hit the local fighter. HitBridgeDummies checks at compile time
	/// that these numbers are NpcSwing's.
	/// </summary>
	public sealed class DummySwing
	{
		public const int StartupFrames = 12, ActiveFrames = 5, RecoveryFrames = 26;
		public const float EngageMargin = 24f;

		public enum Phase { Idle, Startup, Active, Recovery }

		private readonly Phase[,] _phase;
		private readonly int[,] _frame;

		public DummySwing(int npcSlots)
		{
			_phase = new Phase[npcSlots, HitVictimSet.Victims];
			_frame = new int[npcSlots, HitVictimSet.Victims];
		}

		public Phase PhaseOf(int npc, int slot)
			=> (uint)npc < (uint)_phase.GetLength(0) && (uint)slot < (uint)HitVictimSet.Victims ? _phase[npc, slot] : Phase.Idle;

		public void Reset(int npc, int slot)
		{
			if ((uint)npc >= (uint)_phase.GetLength(0) || (uint)slot >= (uint)HitVictimSet.Victims)
				return;
			_phase[npc, slot] = Phase.Idle;
			_frame[npc, slot] = 0;
		}

		public void ResetAll()
		{
			Array.Clear(_phase, 0, _phase.Length);
			Array.Clear(_frame, 0, _frame.Length);
		}

		/// <summary>
		/// One frame of enemy <paramref name="npc"/> against the dummy in <paramref name="slot"/>. <paramref name="eligible"/>: a
		/// live hostile enemy with contact damage and a live dummy body (otherwise the swing is reset); <paramref name="inRange"/>:
		/// <see cref="InRange"/>; <paramref name="charging"/>: <see cref="FastContact.Charges"/> (R20, human fighters only).
		/// NpcSwing.Step's transitions, which both run through <see cref="SwingRule.Advance"/>.
		/// </summary>
		public void Step(int npc, int slot, bool eligible, bool inRange, bool charging = false, bool instant = false)
		{
			if ((uint)npc >= (uint)_phase.GetLength(0) || (uint)slot >= (uint)HitVictimSet.Victims)
				return;
			if (!eligible)
			{
				Reset(npc, slot);
				return;
			}
			int phase = (int)_phase[npc, slot], frame = _frame[npc, slot];
			SwingRule.Advance(ref phase, ref frame, inRange, true, charging, false, instant);
			_phase[npc, slot] = (Phase)phase;
			_frame[npc, slot] = frame;
		}

		/// <summary>NpcSwing.InRange with the dummy's body box (pixels): centres within the half sizes plus the margin.</summary>
		public static bool InRange(float npcX, float npcY, float npcW, float npcH, float boxX, float boxY, float boxW, float boxH)
		{
			float dx = Math.Abs((npcX + npcW * 0.5f) - (boxX + boxW * 0.5f)) - (npcW + boxW) * 0.5f;
			float dy = Math.Abs((npcY + npcH * 0.5f) - (boxY + boxH * 0.5f)) - (npcH + boxH) * 0.5f;
			return dx <= EngageMargin && dy <= EngageMargin;
		}
	}

	/// <summary>
	/// The phase machine of an enemy's swing (Idle -> Startup 12 -> Active 5 -> Recovery 26, <see cref="DummySwing"/>'s numbers, which
	/// HitBridgeDummies proves are NpcSwing's) as ONE pure function: NpcSwing.Step (the local fighter) and DummySwing.Step (P2-P4) both
	/// call it, so what the tests run is what ships. With <c>charging</c> and <c>swept</c> false it is exactly the original machine.
	/// Phases: 0 Idle, 1 Startup, 2 Active, 3 Recovery.
	/// </summary>
	public static class SwingRule
	{
		public const int Idle = 0, Startup = 1, Active = 2, Recovery = 3;

		/// <summary>
		/// One frame. <paramref name="canStart"/>: this enemy may begin a swing now (NpcSwing: it takes damage). <paramref name="charging"/>
		/// (R20, <see cref="FastContact.Charges"/>): the enemy's own approach is the telegraph, so entering the engage range is the
		/// Active phase at once instead of 12 frames of wind-up it never stays long enough to complete. <paramref name="swept"/>
		/// (<see cref="FastContact.SweepCrosses"/>): it crossed the fighter between two ticks, so the swing is Active now. A swing in
		/// Active or Recovery is never restarted by either. <paramref name="instant"/>: a projectile NPC (Solar Flare, Solar Goop,
		/// the Fire Imp's Burning Sphere) is already the attack, so the first frame in range is Active. It dies before a 12-frame
		/// wind-up can finish. Active also stays up for the whole time it remains in range: five Active frames, opened at the 24 px
		/// margin, end before a 5 px/frame Burning Sphere's body overlaps the fighter (the collision test sees the previous tick).
		/// Leaving range drops it to Idle, so a later pass is a new hit and one overlap is still one hit (the swing stays spent
		/// while it stays Active).
		/// </summary>
		public static void Advance(ref int phase, ref int frame, bool inRange, bool canStart, bool charging, bool swept, bool instant = false)
		{
			if (swept && (phase == Startup || (phase == Idle && canStart)))
			{
				phase = Active;
				frame = 0;
				return;
			}
			// g78: a shot stays live while it is in range. Five Active frames expire inside the engage margin.
			if (instant && phase == Active)
			{
				if (!inRange)
				{
					phase = Idle;
					frame = 0;
					return;
				}
				frame = 0;
				return;
			}
			if (instant && inRange && canStart && (phase == Idle || phase == Startup))
			{
				phase = Active;
				frame = 0;
				return;
			}
			switch (phase)
			{
				case Idle:
					if (inRange && canStart)
					{
						phase = charging ? Active : Startup;
						frame = 0;
					}
					break;
				case Startup:
					if (!inRange) { phase = Idle; frame = 0; break; }
					if (charging || ++frame >= DummySwing.StartupFrames) { phase = Active; frame = 0; }
					break;
				case Active:
					if (++frame >= DummySwing.ActiveFrames) { phase = Recovery; frame = 0; }
					break;
				case Recovery:
					if (++frame >= DummySwing.RecoveryFrames) { phase = Idle; frame = 0; }
					break;
			}
		}
	}

	/// <summary>
	/// R20, the geometry of a fast enemy (pure; pixels, one tick = one step). Why: the swing only turns Active after StartupFrames frames
	/// in the engage range (<see cref="DummySwing.EngageMargin"/> beyond touching), and a dashing boss has gone through the fighter (and
	/// out of the range) by then, so Terraria's contact test (Player.Update_NPCCollision, one test per tick) finds the swing Active only
	/// when the boss is no longer touching, or the swing was reset to Idle on the way (NpcSwing.cs Startup branch). It is not a missed
	/// rectangle test: a 100 px boss moving 27 px per tick (Duke Fishron's dash, NPC.AI_069_DukeFishron num6) still overlaps the
	/// fighter on several ticks.
	/// </summary>
	public static class FastContact
	{
		/// <summary>
		/// True when the enemy's wind-up would end after it has passed through the fighter AND its path reaches the fighter within the
		/// Active window (so the swing opens when the hit is about to happen, not at the range's edge: Active lasts only 5 samples).
		/// Wind-up: from the tick it enters the engage range the swing needs StartupFrames more ticks before the first Active sample
		/// (hence +1), the enemy covers its step per tick, and the way from the range's edge to the far side of the overlap is the two
		/// bodies' extents along its motion plus the margin. No new number: the existing 12 frames, 24 px and 5 frames decide, per enemy
		/// size (moving sideways a 100 px boss needs 11.1 px/tick; the Eye of Cthulhu's dash, 6.8 to 8.84, is slower and keeps the
		/// original rule). An enemy dashing away or past never charges. Top-left corners and sizes in pixels.
		/// </summary>
		public static bool Charges(float stepX, float stepY, float npcX, float npcY, float npcW, float npcH,
		                           float fighterX, float fighterY, float fighterW, float fighterH)
		{
			float speed = MathF.Sqrt(stepX * stepX + stepY * stepY);
			if (!(speed > 0f) || !float.IsFinite(speed) || !(npcW > 0f && npcH > 0f && fighterW > 0f && fighterH > 0f))
				return false;
			float way = (npcW + fighterW) * MathF.Abs(stepX / speed) + (npcH + fighterH) * MathF.Abs(stepY / speed)
			            + DummySwing.EngageMargin;
			if (!(speed * (DummySwing.StartupFrames + 1) >= way))
				return false;
			float minX = fighterX - npcW, maxX = fighterX + fighterW, minY = fighterY - npcH, maxY = fighterY + fighterH;
			if (StrictlyInside(npcX, npcY, minX, maxX, minY, maxY))
				return true;   // touching it now
			float tEnter = 0f, tExit = DummySwing.ActiveFrames - 1;   // the samples at +0 .. +4 ticks
			return Clip(npcX, stepX, minX, maxX, ref tEnter, ref tExit) && Clip(npcY, stepY, minY, maxY, ref tEnter, ref tExit);
		}

		/// <summary>
		/// True when the enemy's step is its own movement and not a teleport, a spawn on top of the fighter or a segment glued to its
		/// head: Terraria moves an NPC by its velocity (position += velocity after tile collision), so a step much longer than the
		/// velocity (this tick's or last tick's) is a jump. The 1.5 x and 4 px only absorb rounding and a velocity changed after
		/// the move; a worm segment or a teleporting boss (Lunatic Cultist) fails it and keeps the original swing.
		/// </summary>
		public static bool Continuous(float stepX, float stepY, float velX, float velY, float prevVelX, float prevVelY)
		{
			float step = MathF.Sqrt(stepX * stepX + stepY * stepY);
			float v = MathF.Max(MathF.Sqrt(velX * velX + velY * velY), MathF.Sqrt(prevVelX * prevVelX + prevVelY * prevVelY));
			return float.IsFinite(step) && float.IsFinite(v) && step <= v * 1.5f + 4f;
		}

		/// <summary>
		/// True when the enemy's rectangle (top-left (x0,y0) one tick ago, (x1,y1) now, size w x h) crossed the fighter's rectangle
		/// (fx, fy, fw, fh) between the two ticks while overlapping it at NEITHER end (a sample that overlaps is the ordinary contact
		/// test's, Rectangle.Intersects: strict on every side). The path is the segment between the two top-left corners against the
		/// fighter's rectangle grown by the enemy's size (Minkowski sum), clipped slab by slab. The caller decides continuity.
		/// </summary>
		public static bool SweepCrosses(float x0, float y0, float x1, float y1, float w, float h, float fx, float fy, float fw, float fh)
		{
			float minX = fx - w, maxX = fx + fw, minY = fy - h, maxY = fy + fh;
			if (!(w > 0f && h > 0f && fw > 0f && fh > 0f) || !float.IsFinite(x0 + y0 + x1 + y1))
				return false;
			if (StrictlyInside(x0, y0, minX, maxX, minY, maxY) || StrictlyInside(x1, y1, minX, maxX, minY, maxY))
				return false;
			float tEnter = 0f, tExit = 1f;
			return Clip(x0, x1 - x0, minX, maxX, ref tEnter, ref tExit) && Clip(y0, y1 - y0, minY, maxY, ref tEnter, ref tExit);
		}

		private static bool StrictlyInside(float x, float y, float minX, float maxX, float minY, float maxY)
			=> x > minX && x < maxX && y > minY && y < maxY;

		/// <summary>Slab clip of p0 + t*d against the open interval (min, max); false when no t in [0,1] is strictly inside.</summary>
		private static bool Clip(float p0, float d, float min, float max, ref float tEnter, ref float tExit)
		{
			if (d == 0f)
				return p0 > min && p0 < max;
			float t1 = (min - p0) / d, t2 = (max - p0) / d;
			if (t1 > t2) (t1, t2) = (t2, t1);
			tEnter = MathF.Max(tEnter, t1);
			tExit = MathF.Min(tExit, t2);
			return tEnter < tExit;
		}
	}

	/// <summary>
	/// A CPU dummy's body in Terraria's world pixels, for the hazards to touch. With MTB v2.22 it is Melee's own body: the
	/// fighter's hurt capsules (mtb_read_hurtboxes; intangible ones and ones the engine could only give from an old frame left
	/// out). Without it (db4f89ea), or when no fresh capsule came back, it is the Terraria player's hitbox (20 x 42 px) standing
	/// on the dummy's feet: the same body the local fighter has for Terraria (its Player). An enemy's contact rectangle is
	/// tested against the capsules exactly; a projectile (Terraria's Projectile.Colliding, custom shapes included) and the
	/// tiles against the body's box.
	/// </summary>
	public sealed class DummyBody
	{
		public const int FallbackWidth = 20, FallbackHeight = 42;   // Player.width / Player.height
		public const int MaxCapsules = 16;

		public int Slot;
		public bool Live;
		public bool FromHurtboxes;
		public int Capsules, StaleCapsules;
		public float FeetX, FeetY;
		public float BoxX, BoxY, BoxW, BoxH;
		private readonly float[] _ax = new float[MaxCapsules], _ay = new float[MaxCapsules], _bx = new float[MaxCapsules],
			_by = new float[MaxCapsules], _r = new float[MaxCapsules];

		/// <summary>No body (slot empty, dead or asleep past a blast zone).</summary>
		public void Clear()
		{
			Live = false;
			FromHurtboxes = false;
			Capsules = StaleCapsules = 0;
		}

		/// <summary>The body from the dummy's state and, when given (n &gt; 0), its hurt capsules after the same step.</summary>
		public void Set(int slot, in MtbFighterState st, int originPxX, int originPxY, MtbHurtbox[] hb, int n)
		{
			Slot = slot;
			Live = true;
			FeetX = TileCollision.UnitsToPxX(st.PosX, originPxX);
			FeetY = TileCollision.UnitsToPxY(st.PosY, originPxY);
			Capsules = StaleCapsules = 0;
			float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
			for (int i = 0; hb != null && i < n && i < hb.Length; i++)
			{
				ref MtbHurtbox h = ref hb[i];
				if (h.State == HitBridgeVictimNative.HurtIntangible)
					continue;
				if (h.Flags != 0)
				{
					StaleCapsules++;
					continue;
				}
				if (Capsules >= MaxCapsules || !(h.Radius > 0f) || !float.IsFinite(h.AX) || !float.IsFinite(h.AY) || !float.IsFinite(h.BX)
				    || !float.IsFinite(h.BY))
					continue;
				int c = Capsules++;
				_ax[c] = TileCollision.UnitsToPxX(h.AX, originPxX);
				_ay[c] = TileCollision.UnitsToPxY(h.AY, originPxY);
				_bx[c] = TileCollision.UnitsToPxX(h.BX, originPxX);
				_by[c] = TileCollision.UnitsToPxY(h.BY, originPxY);
				_r[c] = h.Radius * MeleeUnits.ToPixels;
				minX = Math.Min(minX, Math.Min(_ax[c], _bx[c]) - _r[c]);
				maxX = Math.Max(maxX, Math.Max(_ax[c], _bx[c]) + _r[c]);
				minY = Math.Min(minY, Math.Min(_ay[c], _by[c]) - _r[c]);
				maxY = Math.Max(maxY, Math.Max(_ay[c], _by[c]) + _r[c]);
			}
			FromHurtboxes = Capsules > 0;
			if (FromHurtboxes)
			{
				BoxX = minX; BoxY = minY; BoxW = maxX - minX; BoxH = maxY - minY;
			}
			else
			{
				BoxX = FeetX - FallbackWidth * 0.5f; BoxY = FeetY - FallbackHeight; BoxW = FallbackWidth; BoxH = FallbackHeight;
			}
		}

		/// <summary>The box as an integer rectangle (x, y, w, h), as Terraria's Rectangle would hold it.</summary>
		public void BoxInt(out int x, out int y, out int w, out int h)
		{
			x = (int)MathF.Floor(BoxX);
			y = (int)MathF.Floor(BoxY);
			w = Math.Max(1, (int)MathF.Ceiling(BoxX + BoxW) - x);
			h = Math.Max(1, (int)MathF.Ceiling(BoxY + BoxH) - y);
		}

		/// <summary>True when the rectangle (pixels) touches the body: a capsule within its radius, or the fallback box
		/// (Terraria's Rectangle.Intersects: strict on every side).</summary>
		public bool Touches(float x, float y, float w, float h)
		{
			if (!Live)
				return false;
			if (!FromHurtboxes)
			{
				BoxInt(out int bx, out int by, out int bw, out int bh);
				return x < bx + bw && bx < x + w && y < by + bh && by < y + h;
			}
			if (x > BoxX + BoxW || x + w < BoxX || y > BoxY + BoxH || y + h < BoxY)
				return false;
			for (int c = 0; c < Capsules; c++)
				if (SegRectDist2(_ax[c], _ay[c], _bx[c], _by[c], x, y, x + w, y + h) <= _r[c] * _r[c])
					return true;
			return false;
		}

		/// <summary>Squared distance between the segment a-b and the rectangle [l, r] x [t, b] (0 when they touch).</summary>
		public static float SegRectDist2(float ax, float ay, float bx, float by, float l, float t, float r, float b)
		{
			if (Inside(ax, ay, l, t, r, b) || Inside(bx, by, l, t, r, b))
				return 0f;
			if (Cross(ax, ay, bx, by, l, t, r, t) || Cross(ax, ay, bx, by, r, t, r, b) || Cross(ax, ay, bx, by, r, b, l, b)
			    || Cross(ax, ay, bx, by, l, b, l, t))
				return 0f;
			float d = Math.Min(PointRect2(ax, ay, l, t, r, b), PointRect2(bx, by, l, t, r, b));
			d = Math.Min(d, PointSeg2(l, t, ax, ay, bx, by));
			d = Math.Min(d, PointSeg2(r, t, ax, ay, bx, by));
			d = Math.Min(d, PointSeg2(r, b, ax, ay, bx, by));
			return Math.Min(d, PointSeg2(l, b, ax, ay, bx, by));
		}

		private static bool Inside(float x, float y, float l, float t, float r, float b) => x >= l && x <= r && y >= t && y <= b;

		private static float PointRect2(float x, float y, float l, float t, float r, float b)
		{
			float dx = Math.Max(Math.Max(l - x, 0f), x - r);
			float dy = Math.Max(Math.Max(t - y, 0f), y - b);
			return dx * dx + dy * dy;
		}

		private static float PointSeg2(float px, float py, float ax, float ay, float bx, float by)
		{
			float abx = bx - ax, aby = by - ay;
			float len2 = abx * abx + aby * aby;
			float t = len2 > 0f ? Math.Clamp(((px - ax) * abx + (py - ay) * aby) / len2, 0f, 1f) : 0f;
			float cx = ax + abx * t - px, cy = ay + aby * t - py;
			return cx * cx + cy * cy;
		}

		private static bool Cross(float p1x, float p1y, float p2x, float p2y, float q1x, float q1y, float q2x, float q2y)
		{
			static float C(float ox, float oy, float ux, float uy, float vx, float vy) => (ux - ox) * (vy - oy) - (uy - oy) * (vx - ox);
			float d1 = C(q1x, q1y, q2x, q2y, p1x, p1y), d2 = C(q1x, q1y, q2x, q2y, p2x, p2y);
			float d3 = C(p1x, p1y, p2x, p2y, q1x, q1y), d4 = C(p1x, p1y, p2x, p2y, q2x, q2y);
			return ((d1 > 0f && d2 < 0f) || (d1 < 0f && d2 > 0f)) && ((d3 > 0f && d4 < 0f) || (d3 < 0f && d4 > 0f));
		}

		/// <summary>
		/// No body for the hazards: a dead or sleeping fighter (ActionState 0..11: past a blast zone, or out of the match) and one on
		/// the respawn platform (12 Rebirth, 13 RebirthWait: the engine runs no attack collision for it there, so every queued hit
		/// comes back "expired" -- synthetic host, test C -- and would only hold the queue).
		/// </summary>
		public static bool Bodyless(in MtbFighterState st) => st.Exists == 0 || (st.ActionState >= 0 && st.ActionState <= 13);
	}
}
