// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using MeleeTerraria.Common.Terrasmash;

namespace MeleeTerraria.Common.Camera
{
	/// <summary>
	/// agent:g6-camera-viewport (N13, V3 "Paquete B/A/K", decision D26): the parameters the user did NOT decide. Conservative
	/// defaults, proposed, not approved: change them here (or ask) before tuning the feel.
	/// </summary>
	public struct CameraLimitRules
	{
		/// <summary>Consecutive engine frames a fighter must stay out of the picture, at the camera's limit, before it can be KO'd
		/// (60 = one second at Melee's 60 Hz). Re-entering resets it.</summary>
		public int GraceFrames;
		/// <summary>Melee units past the edge of the picture (the body box, not a point) before "out" counts for the KO; 0 would be the
		/// edge itself (the magnifier's rule). 8 u = 28 Terraria pixels.</summary>
		public float ExitMarginUnits;
		/// <summary>Engine frames after an accepted KO during which no other KO is requested (the engine resolves it, the camera adapts).
		/// The other candidates keep their seniority meanwhile.</summary>
		public int KoCooldownFrames;
		/// <summary>Samples a requested KO may take to show (the fighter dead): past them, a fighter still alive and out is re-armed with
		/// its seniority intact (the request was lost: a re-creation between steps).</summary>
		public int KoConfirmSamples;
		/// <summary>agent:ans-camera (row 43, "sin injusticias"): what an exact tie (the same first-exit frame) does. Together (default):
		/// every tied candidate is KO'd in the same sample, as two fighters crossing Melee's blast zones on the same frame both die;
		/// no port is ever favoured. Port: the old P1 -> P4 order (kept only as a named alternative and as the tests' control).</summary>
		public CameraLimitTie Tie;
		/// <summary>agent:ans-camera (round 2, answer 117; the user: "lo que sea más justo para el gameplay", the coordinator's decision):
		/// the camera never KOs every fighter still standing in the same sample. When the KO it would ask for (a tie group under
		/// <see cref="CameraLimitTie.Together"/>, or a single candidate) covers every fighter still standing, NOBODY falls that sample:
		/// the candidates keep their seniority and the rule keeps evaluating every sample, until one of them has been out of the
		/// picture longer than the others (the others came back into the picture) or somebody else is standing again (a respawn).
		/// Melee's sudden-death spirit: a tie never ends with nobody left. False = the round-1 rule (the tests' control). Never for ever:
		/// see <see cref="MaxHoldFrames"/>.</summary>
		public bool KeepOneStanding;
		/// <summary>agent:ans-camera (review R1 finding 3, FIX_ANS_CAMERA_R3.md point 3, the coordinator's decision): the progress
		/// guarantee of <see cref="KeepOneStanding"/>. A hold lasts at most this many engine frames of continuous holding (120 = 2 s);
		/// then the held candidates fall together (the tie group, or the lone last one standing). In TERRASMASH! everybody comes back
		/// (LocalRespawn), so this never ends a match with no winner. Re-entering the picture or somebody standing again still ends the
		/// hold earlier. 0 = no cap (round 2's rule, the tests' control).</summary>
		public int MaxHoldFrames;
		/// <summary>agent:ans-camera (review R2, the coordinator's direction): the expiry of a hold stays with ITS candidates
		/// (<see cref="CameraLimitArbiter.SlotState.HoldSpent"/>). When the expired group falls and the seam accepts some slots but refuses
		/// others, the refused ones are asked again right after the usual <see cref="KoCooldownFrames"/>, never after a new 2 s wait. A
		/// new candidate (another life, or back in the picture and out again) gets its own hold as before. False = round 3's rule (the
		/// tests' control: any accepted KO restarted the wait of the refused ones).</summary>
		public bool HoldExpiryPerCandidate;

		public static CameraLimitRules Default => new()
		{
			GraceFrames = 60, ExitMarginUnits = 8f, KoCooldownFrames = 30, KoConfirmSamples = 6, Tie = CameraLimitTie.Together,
			KeepOneStanding = true, MaxHoldFrames = 120, HoldExpiryPerCandidate = true,
		};
	}

	/// <summary>agent:ans-camera (row 43): how an exact tie between candidates is broken (<see cref="CameraLimitRules.Tie"/>).</summary>
	public enum CameraLimitTie
	{
		/// <summary>Every candidate tied on the earliest first-exit frame is KO'd in the same sample (default).</summary>
		Together = 0,
		/// <summary>The lowest port only (P1 first): the rule before row 43.</summary>
		Port = 1,
	}

	/// <summary>One human slot as sampled after an engine step (Melee units, Y up).</summary>
	public struct CameraLimitSlot
	{
		/// <summary>A HUMAN fighter is in this slot (never a CPU dummy).</summary>
		public bool Present;
		/// <summary>Alive and magnifiable: not in a Dead / Sleep state, not Rebirth, not stamina-dead, not eliminated.</summary>
		public bool Alive;
		/// <summary>The renderer gave a body box this creation (a missing box is never a candidate: it counts as visible).</summary>
		public bool HasBox;
		/// <summary>The Melee port 0..3 (P1..P4): the tie-break order.</summary>
		public int Port;
		/// <summary>The life's identity (LocalParticipantRegistry.Handle.LifeEpoch): a new life never inherits the old one's priority.</summary>
		public int LifeEpoch;
		/// <summary>The fighter's position now.</summary>
		public float PosX, PosY;
		/// <summary>The body AABB sampled at (Box.PosX, Box.PosY): the same box the host view gives the engine (MTB 2.25).</summary>
		public NativeHostView.Box Box;
	}

	/// <summary>One sample: the picture, the picture the camera is converging to, and the slots.</summary>
	public struct CameraLimitInput
	{
		/// <summary>Terrasmash, no arena anchor, the follow camera on, two or more human players, the option on.</summary>
		public bool Enabled;
		/// <summary>MeleeCameraSystem.ViewportEpoch: a resize, an aspect change, a creation, a teleport, a respawn, key G (everything resets).</summary>
		public uint Epoch;
		/// <summary>EngineSession.Spawns of the creation sampled.</summary>
		public int Spawn;
		/// <summary>The canonical simulation clock: the engine frame after the step (never the draw time).</summary>
		public uint Frame;
		/// <summary>Both rectangles below are usable this sample.</summary>
		public bool HaveViews;
		/// <summary>The game area shown this frame, Melee units (left &lt; right, bottom &lt; top).</summary>
		public float ViewLeft, ViewRight, ViewBottom, ViewTop;
		/// <summary>The game area the camera is converging to (its target eye / interest / fov with the same aspect): a fighter
		/// outside it too is beyond what the camera can do for it (the stage camera bounds or the zoom limit), the camera "at its limit".</summary>
		public float TargetLeft, TargetRight, TargetBottom, TargetTop;
		/// <summary>Four slots (the array is reused; null = nothing).</summary>
		public CameraLimitSlot[] Slots;
		/// <summary>agent:ans-camera (round 2, answer 117): fighters still standing that are not in <see cref="Slots"/> (the plan's CPU
		/// fighters alive; never the hidden phantom of a grab, never a fighter waiting for its respawn). They are players of the match
		/// too: while one stands, KOing every human at once still leaves somebody (<see cref="CameraLimitRules.KeepOneStanding"/>).</summary>
		public int OthersStanding;
		public bool RespawnPending;
	}

	/// <summary>
	/// The camera-limit KO of N13 as a state machine (Terraria-free; the synthetic tests drive it). Per identity (slot + life):
	/// Inside -> OutsidePending (the first engine frame out of the picture is remembered and never refreshed while it stays out)
	/// -> Selected (asked of the KO seam, then waited for: the fighter dies and leaves the table). Eligible: out of the shown picture AND
	/// out of the picture the camera is converging to, by <see cref="CameraLimitRules.ExitMarginUnits"/>, for
	/// <see cref="CameraLimitRules.GraceFrames"/> consecutive samples. Among the eligible, the EARLIEST first-exit frame wins (P2 before P1
	/// if P2 left first, however far P1 is). Correction R2: an accepted KO clears ONLY that slot's candidacy; the others keep their
	/// first-exit frames (seniority), so the next KO is still the earliest exit. A KO that does not show within
	/// <see cref="CameraLimitRules.KoConfirmSamples"/> re-arms that slot with its seniority intact. Re-entering clears a slot; a new life
	/// clears that slot only.
	/// agent:ans-camera (row 43, the user: "lo mejor para el gameplay, pero sin injusticias"), THE FAIRNESS RULE:
	///  1. Seniority = the first engine frame a fighter left the picture in its current run out; the earliest eligible goes first.
	///  2. Another player's respawn or KO never resets anybody's seniority (the system feeds MeleeCameraSystem.PictureEpoch, which a
	///     respawn does not bump; only a real change of picture -- resize, aspect, key G, teleport, a new creation -- clears everything).
	///  3. An exact tie (the same first-exit frame) KOs every tied candidate in the same sample (<see cref="CameraLimitTie.Together"/>),
	///     as Melee's blast zones KO everybody who crosses them on the same frame: no port ever wins a tie, P1 included.
	///  4. After a KO the others wait <see cref="CameraLimitRules.KoCooldownFrames"/> (the camera turns to the survivors; whoever comes
	///     back into the picture is cleared), then the earliest still out goes.
	///  5. (round 2, answer 117) Never everybody at once (<see cref="CameraLimitRules.KeepOneStanding"/>): when the KO of rule 1/3 would
	///     take every fighter still standing (alive and present, the humans of the table plus
	///     <see cref="CameraLimitInput.OthersStanding"/>; a fighter whose accepted KO has not shown yet is already falling and does not
	///     count), nobody falls that sample (<see cref="HeldMask"/>); they keep their seniority and the rule is evaluated again every
	///     sample, so the tie breaks as soon as one of them has been out longer (the others came back in) or somebody is standing again.
	///     In TERRASMASH! (the only mode this rule runs in) a KO never eliminates (LocalRespawn brings the fighter back), so "everybody
	///     still in the match" is everybody standing: all of them down at once would leave nobody to follow or to respawn next to.
	///     Review R1 (finding 3): a hold never lasts for ever. After <see cref="CameraLimitRules.MaxHoldFrames"/> frames of continuous
	///     holding (2 s) the held candidates fall together (<see cref="HoldExpired"/>), so two fighters who left on the same frame and
	///     stay out can never freeze the rule. The timer ends with any sample that is not a hold and with an accepted KO. Review R2:
	///     the expiry stays with the candidates that were held (<see cref="SlotState.HoldSpent"/>): one whose KO the seam refused while
	///     the rest of its group was accepted is asked again right after the cooldown, never after another 2 s.
	/// </summary>
	public sealed class CameraLimitArbiter
	{
		public enum Phase
		{
			Inside = 0,
			OutsidePending = 1,
			Selected = 2,
		}

		public struct SlotState
		{
			public Phase Phase;
			/// <summary>The engine frame of the first sample out of the picture in the current run.</summary>
			public uint FirstExitFrame;
			/// <summary>Consecutive samples out of the picture.</summary>
			public int OutsideRun;
			/// <summary>Consecutive samples at the camera's limit (out of both pictures by the margin).</summary>
			public int LimitRun;
			public int LifeEpoch;
			/// <summary>Times the seam refused this slot's KO (it stays a candidate and is asked again).</summary>
			public int Retries;
			/// <summary>A KO was accepted for this slot at <see cref="KoFrame"/> and has not shown yet.</summary>
			public bool KoPending;
			public uint KoFrame;
			/// <summary>Review R2: this candidate already spent its hold (<see cref="CameraLimitRules.MaxHoldFrames"/> ran out while it was
			/// held): it is never held again in this run out of the picture (cleared with the slot's state on re-entry, a new life, its
			/// death or a new picture).</summary>
			public bool HoldSpent;
			public bool SeenInside;
		}

		private readonly SlotState[] _slots = new SlotState[4];
		private uint _epoch;
		private int _spawn = int.MinValue;
		private bool _seeded;
		private uint _cooldownUntil;
		private bool _cooling;
		private bool _holding;
		private bool _pendingHold;
		private uint _pendingSince;
		private uint _holdStart;

		public CameraLimitRules Rules = CameraLimitRules.Default;

		/// <summary>Bit slot = out of the shown picture this sample (alive, with a box): the magnifier's bubbles.</summary>
		public int OffscreenBits { get; private set; }

		/// <summary>The slot selected this sample (asked of the seam), or -1. With a tie, the lowest slot of <see cref="SelectedMask"/>.</summary>
		public int SelectedSlot { get; private set; } = -1;

		/// <summary>agent:ans-camera (row 43): every slot selected this sample (bit slot); more than one only for an exact tie under
		/// <see cref="CameraLimitTie.Together"/>. The system asks the seam for each of them.</summary>
		public int SelectedMask { get; private set; }

		/// <summary>agent:ans-camera (round 2, answer 117): the candidates the rule would have KO'd this sample but held because they are
		/// every fighter still standing (<see cref="CameraLimitRules.KeepOneStanding"/>); 0 otherwise. Nothing is selected then.</summary>
		public int HeldMask { get; private set; }

		/// <summary>Samples held so far (diagnostics).</summary>
		public int Holds { get; private set; }

		/// <summary>Review R1 (finding 2): true only on the sample a hold starts or its mask changes, so the system builds its client.log
		/// text then and never once per held sample (<see cref="HoldText"/>).</summary>
		public bool HoldBegan { get; private set; }

		/// <summary>Review R1 (finding 3): true on a sample whose selection is a hold that reached <see cref="CameraLimitRules.MaxHoldFrames"/>:
		/// the held candidates fall together now.</summary>
		public bool HoldExpired { get; private set; }

		/// <summary>The engine frame the current hold started (diagnostics; meaningful while <see cref="HeldMask"/> is not 0).</summary>
		public uint HoldStartFrame => _holdStart;

		/// <summary>The client.log line of a hold. Built only when <see cref="HoldBegan"/> (review R1 finding 2: no string per held sample).</summary>
		public string HoldText(uint epoch, uint frame)
			=> $"camera limit: mask 0x{HeldMask:X} held since engine frame {_holdStart} (they are everybody still standing): nobody falls until one " +
			   $"has been out longer, somebody stands again, {Rules.MaxHoldFrames} frames pass, or a pending respawn is still out after " +
			   $"{TerrasmashModes.PendingHoldFrames(Rules.MaxHoldFrames)} frames (then they fall together); epoch {epoch}, engine frame {frame}";

		/// <summary>Accepted KOs that did not show within the confirmation window and were re-armed (diagnostics).</summary>
		public int Lost { get; private set; }

		/// <summary>The state of a slot (diagnostics and tests).</summary>
		public SlotState StateOf(int slot) => slot >= 0 && slot < 4 ? _slots[slot] : default;

		/// <summary>The native host-view rule (mtb_core.c mtbi_host_offscreen) with a margin: the box, moved by how far the fighter
		/// went since it was sampled, lies entirely beyond one edge of the rectangle by more than <paramref name="margin"/>.</summary>
		public static bool Outside(in NativeHostView.Box b, float posX, float posY, float left, float right, float bottom, float top, float margin)
		{
			float dx = posX - b.PosX, dy = posY - b.PosY;
			if (!float.IsFinite(dx) || !float.IsFinite(dy))
				return false;
			return b.Right + dx < left - margin || b.Left + dx > right + margin || b.Top + dy < bottom - margin || b.Bottom + dy > top + margin;
		}

		public void Reset()
		{
			Array.Clear(_slots, 0, _slots.Length);
			OffscreenBits = 0;
			SelectedSlot = -1;
			SelectedMask = 0;
			HeldMask = 0;
			HoldExpired = false;
			_cooling = false;
			_holding = false;
			_pendingHold = false;
		}

		/// <summary>One sample after an engine step. The slot to KO this sample (ask the seam, then NoteKo*), or -1.</summary>
		public int Step(in CameraLimitInput i)
		{
			int heldBefore = HeldMask;
			int r = StepCore(in i);
			HoldBegan = HeldMask != 0 && HeldMask != heldBefore;
			return r;
		}

		private int StepCore(in CameraLimitInput i)
		{
			HoldExpired = false;
			if (!i.Enabled || i.Slots == null || i.Slots.Length < 4)
			{
				Reset();
				_seeded = false;
				return -1;
			}
			if (!_seeded || i.Epoch != _epoch || i.Spawn != _spawn)
			{
				Span<bool> seen = stackalloc bool[4];
				for (int k = 0; k < 4; k++)
					seen[k] = _seeded && i.Spawn == _spawn && i.Slots[k].Alive &&
					          _slots[k].LifeEpoch == i.Slots[k].LifeEpoch && _slots[k].SeenInside;
				Reset();
				for (int k = 0; k < 4; k++)
				{
					_slots[k].LifeEpoch = i.Slots[k].LifeEpoch;
					_slots[k].SeenInside = seen[k];
				}
				_seeded = true;
				_epoch = i.Epoch;
				_spawn = i.Spawn;
			}
			// g32: the pending window starts the sample RespawnPending becomes true (the KO), not when the survivor
			// later becomes eligible, and ends after PendingHoldFrames even if the life is still pending.
			if (!i.RespawnPending)
				_pendingHold = false;
			else if (!_pendingHold)
			{
				_pendingHold = true;
				_pendingSince = i.Frame;
			}
			if (!i.HaveViews)
			{
				// No usable picture this sample (a camera gap): nothing is out, nothing accrues, nothing is forgotten either.
				OffscreenBits = 0;
				SelectedSlot = -1;
				SelectedMask = 0;
				HeldMask = 0;
				return -1;
			}
			int bits = 0;
			for (int k = 0; k < 4; k++)
			{
				ref SlotState st = ref _slots[k];
				CameraLimitSlot s = i.Slots[k];
				if (!s.Present || !s.Alive)
				{
					st = default;   // dead (a KO that showed) or gone: no candidate, no pending KO
					continue;
				}
				if (st.LifeEpoch != s.LifeEpoch)
				{
					st = default;   // a new life never inherits the old one's first-exit frame
					st.LifeEpoch = s.LifeEpoch;
				}
				if (!s.HasBox)
				{
					bool seen = st.SeenInside;
					st = new SlotState { LifeEpoch = s.LifeEpoch, SeenInside = seen };
					continue;
				}
				bool outside = Outside(s.Box, s.PosX, s.PosY, i.ViewLeft, i.ViewRight, i.ViewBottom, i.ViewTop, 0f);
				if (!outside)
				{
					int life = st.LifeEpoch;
					st = default;   // re-entry clears everything of the slot, a pending KO's wait included
					st.LifeEpoch = life;
					st.SeenInside = true;
					continue;
				}
				bits |= 1 << k;
				if (st.Phase == Phase.Inside)
				{
					st.Phase = Phase.OutsidePending;
					st.FirstExitFrame = i.Frame;   // kept while it stays out
					st.OutsideRun = 0;
					st.LimitRun = 0;
				}
				st.OutsideRun++;
				bool beyond = Outside(s.Box, s.PosX, s.PosY, i.ViewLeft, i.ViewRight, i.ViewBottom, i.ViewTop, Rules.ExitMarginUnits)
				              && Outside(s.Box, s.PosX, s.PosY, i.TargetLeft, i.TargetRight, i.TargetBottom, i.TargetTop, Rules.ExitMarginUnits);
				st.LimitRun = beyond ? st.LimitRun + 1 : 0;
				if (st.KoPending && (int)(i.Frame - st.KoFrame) > Math.Max(0, Rules.KoConfirmSamples))
				{
					// The accepted KO did not show (lost between steps): back to a candidate, its seniority untouched.
					st.KoPending = false;
					st.Phase = Phase.OutsidePending;
					Lost++;
				}
			}
			OffscreenBits = bits;
			SelectedSlot = -1;
			SelectedMask = 0;
			HeldMask = 0;
			if (_cooling)
			{
				if ((int)(i.Frame - _cooldownUntil) < 0)
					return -1;
				_cooling = false;
			}
			int best = -1;
			for (int k = 0; k < 4; k++)
			{
				if (!Eligible(k))
					continue;
				if (best < 0 || Earlier(_slots[k], i.Slots[k].Port, _slots[best], i.Slots[best].Port, Rules.Tie))
					best = k;
			}
			if (best < 0)
			{
				_holding = false;
				return -1;
			}
			// Row 43: an exact tie on the earliest first-exit frame selects every tied candidate (CameraLimitTie.Together); Port keeps
			// the single lowest port.
			int mask = 1 << best;
			if (Rules.Tie == CameraLimitTie.Together)
				for (int k = 0; k < 4; k++)
					if (k != best && Eligible(k) && _slots[k].FirstExitFrame == _slots[best].FirstExitFrame)
						mask |= 1 << k;
			// Round 2 (answer 117): never every fighter still standing in one sample. Held: nobody falls now, nothing is forgotten, and
			// the same rule runs again next sample (the tie breaks once one of them has been out longer or somebody stands again).
			// Review R1 (finding 3): for at most MaxHoldFrames of continuous holding; then they fall together.
			// Review R2: a candidate whose hold already ran out (its KO refused while others of its group were accepted) is never held
			// again: it is asked right after the usual cooldown, with whoever is tied with it.
			if (Rules.KeepOneStanding && i.OthersStanding <= 0 && (StandingMask(i) & ~mask) == 0)
			{
				if (i.RespawnPending)
				{
					_holding = false;
					_holdStart = _pendingSince;
					int cap = TerrasmashModes.PendingHoldFrames(Rules.MaxHoldFrames);
					if (cap <= 0 || (int)(i.Frame - _pendingSince) < cap)
					{
						for (int k = 0; k < 4; k++) _slots[k].HoldSpent = false;
						HeldMask = mask;
						Holds++;
						return -1;
					}
				}
				else if (!(Rules.HoldExpiryPerCandidate && SpentIn(mask)))
				{
					if (!_holding)
					{
						_holding = true;
						_holdStart = i.Frame;
					}
					if (Rules.MaxHoldFrames <= 0 || (int)(i.Frame - _holdStart) < Rules.MaxHoldFrames)
					{
						HeldMask = mask;
						Holds++;
						return -1;
					}
				}
				HoldExpired = true;   // 2 s held: the whole group falls in this sample (asked again each sample if the seam refuses)
				if (Rules.HoldExpiryPerCandidate)
					for (int k = 0; k < 4; k++)
						if ((mask & (1 << k)) != 0)
							_slots[k].HoldSpent = true;
			}
			else
				_holding = false;
			for (int k = 0; k < 4; k++)
				if ((mask & (1 << k)) != 0)
					_slots[k].Phase = Phase.Selected;
			SelectedMask = mask;
			for (int k = 0; k < 4; k++)
				if ((mask & (1 << k)) != 0) { SelectedSlot = k; break; }
			return SelectedSlot;
		}

		/// <summary>Round 2 (answer 117): bit slot = a human of the table still standing (present and alive; a box is not needed). A fighter
		/// whose accepted KO has not shown yet is already falling: not standing.</summary>
		private int StandingMask(in CameraLimitInput i)
		{
			int m = 0;
			for (int k = 0; k < 4; k++)
				if (i.Slots[k].Present && i.Slots[k].Alive && !_slots[k].KoPending)
					m |= 1 << k;
			return m;
		}

		/// <summary>Review R2: a slot of <paramref name="mask"/> already spent its hold.</summary>
		private bool SpentIn(int mask)
		{
			for (int k = 0; k < 4; k++)
				if ((mask & (1 << k)) != 0 && _slots[k].HoldSpent)
					return true;
			return false;
		}

		private bool Eligible(int k)
		{
			ref SlotState st = ref _slots[k];
			return st.SeenInside && st.Phase != Phase.Inside && !st.KoPending && st.LimitRun >= Math.Max(1, Rules.GraceFrames);
		}

		/// <summary>a before b: the earlier first-exit frame. The same frame: under Port the lower port; under Together neither (every
		/// tied candidate is selected).</summary>
		private static bool Earlier(in SlotState a, int portA, in SlotState b, int portB, CameraLimitTie tie)
		{
			if (a.FirstExitFrame != b.FirstExitFrame)
				return (int)(a.FirstExitFrame - b.FirstExitFrame) < 0;
			return tie == CameraLimitTie.Port && portA < portB;
		}

		/// <summary>The seam accepted the KO of <paramref name="slot"/>: that slot waits for it (it leaves the table when it dies); the other
		/// candidates keep their seniority; no other KO is asked for <see cref="CameraLimitRules.KoCooldownFrames"/>.</summary>
		public void NoteKoAccepted(int slot, uint frame)
		{
			if (slot >= 0 && slot < 4)
			{
				ref SlotState st = ref _slots[slot];
				st.KoPending = true;
				st.KoFrame = frame;
				st.Phase = Phase.Selected;
				st.Retries = 0;
			}
			SelectedSlot = -1;
			_holding = false;   // a hold ends with a KO; the next one gets its own MaxHoldFrames
			_cooldownUntil = frame + (uint)Math.Max(0, Rules.KoCooldownFrames);
			_cooling = Rules.KoCooldownFrames > 0;
		}

		/// <summary>The seam refused (no native queue, the slot not live for it): the candidate keeps its place and is asked again next sample.</summary>
		public void NoteKoRefused(int slot)
		{
			if (slot < 0 || slot >= 4)
				return;
			ref SlotState st = ref _slots[slot];
			st.Retries++;
			st.Phase = Phase.OutsidePending;
			SelectedSlot = -1;
		}
	}
}
