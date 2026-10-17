namespace MeleeTerraria.Common.Physics
{
	/// <summary>
	/// A fighter's movement attributes, exactly as Melee stores them in
	/// PlXx.dat -> SBM_FighterData.Attributes (SBM_CommonFighterAttributes).
	///
	/// These are NOT tuned by hand. The generated fighter file (Mario.g.cs for Mario)
	/// fills them in. The zeros below are only the shape: a fighter with no generated
	/// file must not carry another fighter's numbers.
	/// Units are Melee's own (world units per frame at 60 fps).
	/// </summary>
	public class FighterAttributes
	{
		// --- walking: Melee has three speeds, picked by how far the stick is pushed ---
		public float InitialWalkSpeed;
		public float WalkAcceleration;
		public float MidWalkPoint;   // stick fraction splitting slow/fast walk
		public float FastWalkSpeed;
		public float MaxWalkSpeed;
		public float WalkAnimationSpeed;

		// --- ground friction and turning ---
		public float Friction;
		public float StopTurnInitialSpeedA;
		public float StopTurnInitialSpeedB;
		public int   FramesToChangeDirectionOnStandingTurn;

		/// <summary>
		/// How long Melee's TURNING state lasts on the ground, in frames.
		///
		/// MEASURED from the game, not extracted: the ground-truth turns lasted one
		/// fixed length, and the fighter barely moved during them.
		///
		/// FramesToChangeDirectionOnStandingTurn is the real extracted attribute and
		/// answers a different question: when FACING flips, not when the state
		/// ends. Using it as the duration made the turn less than half as long, which is
		/// why reversing direction felt instant instead of committed.
		///
		/// Flagged in PARITY.md as measured rather than read from the .dat.
		/// The generated fighter file sets the measured length.
		/// </summary>
		public int   StandingTurnFrames;
		public float TiltTurnForcedVelocity;

		// --- dash and run ---
		public float InitialDashSpeed;
		public float InitialRunSpeed;
		public int   DashDurationBeforeRunning;
		public float RunAnimationScale;

		// --- jumping ---
		/// <summary>Jumpsquat: frames crouched before leaving the ground. Mario, Fox and Bowser differ.</summary>
		public int   JumpStartupLag;
		public float InitialVerticalJumpVelocity;
		public float InitialHorizontalJumpVelocity;
		/// <summary>Release jump during jumpsquat and you get this instead -- the short hop.</summary>
		public float MaximumShorthopVerticalVelocity;
		public float MaximumShorthopHorizontalVelocity;
		public float VerticalAirJumpMultiplier;
		public float HorizontalAirJumpMultiplier;
		public float GroundToAirJumpMomentumMultiplier;
		public int   AirJumps;

		// --- air ---
		public float Gravity;
		public float TerminalVelocity;
		public float FastFallTerminalVelocity;
		public float AerialSpeed;            // air acceleration
		public float MaxAerialHorizontalSpeed;
		public float AirFriction;
		public float AerialFriction;

		// --- landing lag. L-cancelling halves these. ---
		public int NormalLandingLag;
		public int NairLandingLag;
		public int FairLandingLag;
		public int BairLandingLag;
		public int UairLandingLag;
		public int DairLandingLag;

		// --- jab combo windows ---
		public int Jab2Window;
		public int Jab3Window;

		// --- body ---
		public float Weight;
		public float ModelScale;
		public float ShieldSize;
	}
}
