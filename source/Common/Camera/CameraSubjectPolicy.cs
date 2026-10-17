// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.Camera
{
	/// <summary>
	/// agent:camera-dead-focus (the user, 2026-10-15 23:22: "cuando muere un jugador no pierde el foco del jugador muerto"): the parameters of
	/// who the match camera frames. Change them here.
	/// </summary>
	public struct CameraSubjectRules
	{
		/// <summary>False = the engine's own behaviour (nobody is ever taken out of the camera): the tests' control, never a setting.</summary>
		public bool Enabled;
		/// <summary>Engine steps a fighter KO'd by the stamina rules stays a subject, counted from the step its KO was read: Melee's own
		/// timing for a dead fighter. Melee frames a dead fighter through its Dead* animation and lets go in the Sleep state that ends it
		/// (ft_0D31.c ftCo_DeadLeft_Anim: p_ftCommonData->x500 frames, then ftCo_800BFD9C -> ftCo_800BFD04: the camera box Inactive). Measured on
		/// the real engine (camera-dead-focus, DeadFocus harness): a side KO lasts 60 steps in DeadLeft / DeadRight (the star KO of the top
		/// blast zone, 176). A stamina KO (ftCo_800C8D00) never reaches Sleep, so the host applies the same 60 steps.</summary>
		public int HoldSteps;
		/// <summary>True: when nobody is left standing, keep the subject set already in force, and the host keeps the framing it was
		/// applying (interest, eye/position and fov; <see cref="CameraSubjectPolicy.HoldFraming"/>). Clearing the set put fighters who
		/// were already out back into the shot the step the last one fell, and leaving the framing live let those fallen bodies keep
		/// moving the camera. The 60-step rule still runs while somebody is standing. Both holds last until somebody stands again
		/// (Melee ends the match when the last fighter falls; Terrasmash brings somebody back).</summary>
		public bool KeepLastShot;

		public static CameraSubjectRules Default => new() { Enabled = true, HoldSteps = 60, KeepLastShot = true };

		/// <summary>The behaviour before camera-dead-focus: a KO'd fighter is a subject of the camera for as long as it lies there.</summary>
		public static CameraSubjectRules Never => default;
	}

	/// <summary>One fighter as read after an engine step: slot s main = index s, slot s second fighter (Nana) = index 4 + s.</summary>
	public struct CameraSubjectFighter
	{
		/// <summary>The fighter exists and is awake (a main fighter of a used slot; Nana only while she is not asleep). The phantom victim
		/// of the grabs is never given here: it is not a fighter of the match.</summary>
		public bool Present;
		/// <summary>KO'd by the stamina rules (MtbSlotMatch.StaminaDead / SubStaminaDead): HP 0, collapsed, still in the engine's camera
		/// list as an active box. Stock rules need nothing here: Melee puts the fighter to sleep after its Dead* animation.</summary>
		public bool Down;
	}

	/// <summary>
	/// agent:camera-dead-focus: which fighters the match camera must not frame, as a state machine (Terraria-free; the synthetic tests drive
	/// it). THE RULE, the Melee way: a fighter that falls stays a subject for Melee's own death time
	/// (<see cref="CameraSubjectRules.HoldSteps"/>), then the camera lets go of it (the engine's Sleep state does that for a stock KO; this
	/// does it for a stamina KO, which has no Sleep) and the living fighters frame the shot alone (one left = it follows him). It is a
	/// subject again the step it stops being KO'd (the host's respawn: the rebirth platform). A fighter whose KO is already there the first
	/// time a creation is read (a round that brings the KO'd back as they were: the carried re-creation of Boss Rush) is out at once, with no
	/// second hold. When nobody is left standing the previous subject set is kept (<see cref="CameraSubjectRules.KeepLastShot"/>):
	/// an eliminated fighter does not return. The framing the host applies (interest, eye/position and fov) is kept as well
	/// (<see cref="HoldFraming"/>), until somebody stands. The 60-step wait still runs while somebody is standing.
	/// Output: the bit mask <see cref="OffMask"/> for mtb_set_camera_subjects (bit s = slot s main fighter, bit 4 + s = its second fighter).
	/// The host's body-keeping follows <see cref="Applied"/>, the mask the engine accepted, not this decision.
	/// </summary>
	public sealed class CameraSubjectPolicy
	{
		public const int Fighters = 8;

		/// <summary>The bit of slot s's main fighter / second fighter in the mask.</summary>
		public static uint MainBit(int slot) => 1u << slot;

		public static uint SecondBit(int slot) => 1u << (4 + slot);

		/// <summary>The mask the host follows. <paramref name="decided"/> is this policy's answer and is left as it is.
		/// No export: 0, which is today's behaviour (the engine never took anyone out). A failed call: <paramref name="accepted"/>,
		/// the last mask the engine took. A call that succeeded: <paramref name="decided"/>.</summary>
		public static uint Applied(uint decided, uint accepted, bool exportPresent, bool callSucceeded)
			=> !exportPresent ? 0u : callSucceeded ? decided : accepted;

		public CameraSubjectRules Rules = CameraSubjectRules.Default;

		private readonly int[] _down = new int[Fighters];
		private readonly bool[] _sawUp = new bool[Fighters];
		private int _spawn = int.MinValue;

		/// <summary>The mask decided by the last <see cref="Update"/>.</summary>
		public uint OffMask { get; private set; }

		/// <summary>The last <see cref="Update"/> is keeping the shot: the rules are on, nobody is standing, and <see cref="CameraSubjectRules.KeepLastShot"/>.</summary>
		public bool HoldingShot { get; private set; }

		/// <summary>The interest, eye/position and fov last applied while a shot was being taken. Written back by <see cref="HoldFraming"/>.</summary>
		private MeleeCameraNative.MtbCameraState _shot;
		private bool _haveShot;

		/// <summary>Steps the fighter has been KO'd (0 = the step its KO was read; -1 = not KO'd). A carried KO starts at the hold.</summary>
		public int DownSteps(int index) => (uint)index < Fighters ? _down[index] : -1;

		public void Reset()
		{
			Array.Fill(_down, -1);
			Array.Clear(_sawUp, 0, _sawUp.Length);
			_spawn = int.MinValue;
			OffMask = 0;
			HoldingShot = false;
			_haveShot = false;
			_shot = default;
		}

		public CameraSubjectPolicy() => Reset();

		/// <summary>
		/// One engine step (and once right after a creation, before its first step). <paramref name="spawn"/> identifies the creation
		/// (EngineSession.Spawns): a new one forgets every fighter, so a round's re-creation starts clean.
		/// <paramref name="fighters"/>: the <see cref="Fighters"/> fighters, index = slot (main) or 4 + slot (second fighter).
		/// </summary>
		public uint Update(int spawn, ReadOnlySpan<CameraSubjectFighter> fighters)
		{
			if (spawn != _spawn)
			{
				Array.Fill(_down, -1);
				Array.Clear(_sawUp, 0, _sawUp.Length);
				_spawn = spawn;
				OffMask = 0; // a new creation has no shot yet; the engine clears its mask too
				_haveShot = false;
				_shot = default;
			}
			uint candidates = 0;
			bool standing = false;
			for (int i = 0; i < Fighters; i++)
			{
				CameraSubjectFighter f = i < fighters.Length ? fighters[i] : default;
				if (!f.Present)
				{
					_down[i] = -1;
					_sawUp[i] = false;
					continue;
				}
				if (!f.Down)
				{
					_down[i] = -1;
					_sawUp[i] = true;
					standing = true;
					continue;
				}
				if (_down[i] < 0)
					_down[i] = _sawUp[i] ? 0 : Math.Max(0, Rules.HoldSteps);   // seen up in this creation: a KO now; else it came KO'd (carried)
				else if (_down[i] < int.MaxValue)
					_down[i]++;
				if (_down[i] >= Rules.HoldSteps)
					candidates |= i < 4 ? MainBit(i) : SecondBit(i - 4);
			}
			if (!Rules.Enabled || (!standing && Rules.KeepLastShot))
			{
				// Enabled off: nobody leaves (the tests' control). Nobody standing: hold the set already framing the shot.
				// Zeroing it here brought an eliminated fighter back the step the last living one fell.
				if (!Rules.Enabled)
					candidates = 0;
				else
					candidates = OffMask;
			}
			OffMask = candidates;
			// The framing hold is the same moment, but not the same thing: the mask stays, and HoldFraming keeps the camera
			// the host was already applying. While somebody stands (the 60-step wait included) this is false.
			HoldingShot = Rules.Enabled && !standing && Rules.KeepLastShot;
			return candidates;
		}

		/// <summary>
		/// The camera the host applies after <see cref="Update"/> for this step. Call it with the <c>mtb_read_camera</c> result.
		/// While <see cref="HoldingShot"/> and a shot was already taken, interest, eye/position and fov stay as they were
		/// (the game camera and the CObj the picture is built from, and the targets the host converges from). The fallen
		/// bodies keep moving the engine's own camera; this is the copy the screen uses. The first usable read of a creation
		/// is kept as that shot, because a new creation has none yet. The scissor, the aspect, the frame and who is on screen
		/// stay the read's: only the framing is held. A read with no CObj is left alone (the host already keeps its last view).
		/// </summary>
		public void HoldFraming(ref MeleeCameraNative.MtbCameraState c)
		{
			if ((c.Flags & MeleeCameraNative.CamCobj) == 0)
				return;
			if (HoldingShot && _haveShot)
			{
				WriteFraming(_shot, ref c);
				return;
			}
			if (!FramingUsable(c))
				return;
			_shot = c;
			_haveShot = true;
		}

		/// <summary>A read worth keeping: finite interest, eye/position and fov, with a fov the picture can use.</summary>
		private static bool FramingUsable(in MeleeCameraNative.MtbCameraState c)
		{
			static bool Ok(float v) => float.IsFinite(v);
			static bool Fov(float v) => Ok(v) && v > 0.01f && v < 179.9f;
			return Ok(c.InterestX) && Ok(c.InterestY) && Ok(c.InterestZ)
				&& Ok(c.PositionX) && Ok(c.PositionY) && Ok(c.PositionZ) && Fov(c.Fov)
				&& Ok(c.TargetInterestX) && Ok(c.TargetInterestY) && Ok(c.TargetInterestZ)
				&& Ok(c.TargetPositionX) && Ok(c.TargetPositionY) && Ok(c.TargetPositionZ) && Fov(c.TargetFov)
				&& Ok(c.CobjEyeX) && Ok(c.CobjEyeY) && Ok(c.CobjEyeZ)
				&& Ok(c.CobjInterestX) && Ok(c.CobjInterestY) && Ok(c.CobjInterestZ) && Fov(c.CobjFov);
		}

		/// <summary>Writes the held interest, eye/position and fov onto the read. Everything else on the read stays.</summary>
		private static void WriteFraming(in MeleeCameraNative.MtbCameraState shot, ref MeleeCameraNative.MtbCameraState c)
		{
			c.InterestX = shot.InterestX; c.InterestY = shot.InterestY; c.InterestZ = shot.InterestZ;
			c.PositionX = shot.PositionX; c.PositionY = shot.PositionY; c.PositionZ = shot.PositionZ;
			c.Fov = shot.Fov;
			c.TargetInterestX = shot.TargetInterestX; c.TargetInterestY = shot.TargetInterestY; c.TargetInterestZ = shot.TargetInterestZ;
			c.TargetPositionX = shot.TargetPositionX; c.TargetPositionY = shot.TargetPositionY; c.TargetPositionZ = shot.TargetPositionZ;
			c.TargetFov = shot.TargetFov;
			c.CobjEyeX = shot.CobjEyeX; c.CobjEyeY = shot.CobjEyeY; c.CobjEyeZ = shot.CobjEyeZ;
			c.CobjInterestX = shot.CobjInterestX; c.CobjInterestY = shot.CobjInterestY; c.CobjInterestZ = shot.CobjInterestZ;
			c.CobjFov = shot.CobjFov;
		}
	}
}
