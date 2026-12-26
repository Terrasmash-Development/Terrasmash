// SPDX-License-Identifier: GPL-3.0-or-later
namespace MeleeTerraria.Common.Input
{
	/// <summary>How a controller's face buttons reach the mod.</summary>
	public enum FaceDelivery : byte
	{
		/// <summary>By position, as on an Xbox pad: the bottom button is the A bit, the right one B, the left one X, the top one Y.</summary>
		Positional,

		/// <summary>
		/// By a Nintendo pad's printed letters: its A (on the right) arrives as the A bit. Steam Input with "Use Nintendo Button Layout",
		/// SDL's NSO N64, Mega Drive, NES and Famicom (HVC) pads (SDL's AlwaysUsesLabels), FNA_GAMEPAD_IGNORE_PHYSICAL_LAYOUT=1.
		/// </summary>
		NintendoLabels,

		/// <summary>By a GameCube pad's printed letters: its B (bottom left) arrives as the B bit. The Mayflash 0079:1844 through SDL.</summary>
		GameCubeLabels,
	}

	/// <summary>What one controller is for the buttons: its printed letters and how its buttons arrive, and why (for the log).</summary>
	public readonly struct FaceProfile
	{
		public readonly FaceLabels Labels;
		public readonly FaceDelivery Delivery;
		public readonly string Why;

		public FaceProfile(FaceLabels labels, FaceDelivery delivery, string why)
		{
			Labels = labels;
			Delivery = delivery;
			Why = why;
		}

		public override string ToString()
			=> $"letters {Labels}, buttons {(Delivery == FaceDelivery.Positional ? "by position" : Delivery == FaceDelivery.NintendoLabels ? "by Nintendo letters" : "by GameCube letters")} ({Why})";
	}

	/// <summary>
	/// The user's rule (2026-10-23): "the Nintendo layout stays as Nintendo is, and it must not change when the option is off either".
	/// A controller the system names as Nintendo (PadIdentity.IsNintendo: Switch Pro, Joy-Con, NSO pads, licensed Switch pads, an 8BitDo in
	/// Switch mode) keeps the Nintendo layout, and a GameCube controller or adapter (PadIdentity.IsGameCube) the GameCube layout, whether
	/// Controller layout is Nintendo or Xbox (ButtonMap.ForLabels). Through Steam Input too: Steam's virtual pad is its real controller
	/// (PadIdentity). Every other controller, and one whose identity is unknown, follows Controller layout exactly as before.
	///
	/// Two things per controller (INVESTIGACION_MANDOS_NINTENDO_20261022.md, 1.2): its printed letters, and how its buttons arrive. A
	/// controller that delivers by its letters gets them turned back into positions here (<see cref="ToPositional"/>), once, in
	/// MeleeGamepads.Read, so the whole mod sees positions (fight, menus, the stage select's physical X, the Terrarian's view). Then the
	/// Nintendo map gives a Nintendo pad its printed letters, whichever way they arrived; without that turn, Steam Input's Nintendo layout
	/// and the Nintendo map would swap the buttons twice (the printed A would special). Terraria-free and FNA-free.
	/// </summary>
	public static class PadFaces
	{
		/// <summary>
		/// One controller's profile from its identity. <paramref name="ownLetters"/> off: every controller follows the layout, as before.
		/// <paramref name="steamNintendoLayout"/>: Steam Input's "Use Nintendo Button Layout" (the game cannot read it; an option mirrors it).
		/// <paramref name="fnaLabels"/>: FNA_GAMEPAD_IGNORE_PHYSICAL_LAYOUT=1.
		/// </summary>
		public static FaceProfile Classify(in PadIdentity id, bool ownLetters, bool steamNintendoLayout, bool fnaLabels)
		{
			if (!ownLetters) // pf-own-letters
				return new FaceProfile(FaceLabels.Unknown, FaceDelivery.Positional, "own letters off: the layout for every controller");
			if (!id.Known && !id.IsNintendo)
				return new FaceProfile(FaceLabels.Unknown, FaceDelivery.Positional, id.IsSteamVirtual ? "Steam's virtual pad without its real controller: the layout" : "identity unknown: the layout");
			FaceLabels labels = id.IsGameCube ? FaceLabels.GameCube // pf-gamecube-first
				: id.IsNintendo ? FaceLabels.Nintendo
				: id.RealVendorId == 0x045E || id.SteamType != null && id.SteamType.StartsWith("xbox", System.StringComparison.OrdinalIgnoreCase) ? FaceLabels.Xbox
				: FaceLabels.Unknown;
			if (labels != FaceLabels.Nintendo && labels != FaceLabels.GameCube)
				return new FaceProfile(labels, FaceDelivery.Positional, (labels == FaceLabels.Xbox ? "an Xbox controller" : "not a Nintendo controller") + ": the layout");
			FaceDelivery byLetters = labels == FaceLabels.GameCube ? FaceDelivery.GameCubeLabels : FaceDelivery.NintendoLabels;
			if (id.IsSteamVirtual)
				return steamNintendoLayout // pf-steam-layout
					? new FaceProfile(labels, byLetters, "through Steam Input with its Nintendo button layout: by letters")
					: new FaceProfile(labels, FaceDelivery.Positional, "through Steam Input without its Nintendo button layout: by position");
			if (id.Origin == PadOrigin.Fna)
			{
				if (fnaLabels)
					return new FaceProfile(labels, byLetters, "FNA_GAMEPAD_IGNORE_PHYSICAL_LAYOUT=1: SDL by letters");
				if (id.RealVendorId == 0x057E && (id.RealProductId == 0x2019 || id.RealProductId == 0x201E)) // pf-nso
					return new FaceProfile(labels, FaceDelivery.NintendoLabels, "an NSO N64 or Mega Drive pad: SDL always by letters");
				if (id.RealVendorId == 0x057E && (id.RealProductId == 0x2006 || id.RealProductId == 0x2007) && id.NoSticks) // pf-nes
					return new FaceProfile(labels, FaceDelivery.NintendoLabels, "an NSO NES or Famicom (HVC) controller (a Joy-Con's ids, no stick): SDL always by letters");
				if (id.RealVendorId == 0x0079 && id.RealProductId == 0x1844) // pf-mayflash
					return new FaceProfile(labels, FaceDelivery.GameCubeLabels, "Mayflash 0079:1844: SDL's only mapping is by letters");
				return new FaceProfile(labels, FaceDelivery.Positional, "through SDL, which FNA keeps by position");
			}
			return new FaceProfile(labels, FaceDelivery.Positional, "native: by position");
		}

		/// <summary>
		/// Buttons delivered by letters, turned into positions: a Nintendo pad's A and B, X and Y swap; a GameCube pad's B and X swap
		/// (its B sits left of A, its X right). By position: unchanged. Nothing else is touched (D-pad, Start, Back, LB/RB, the sticks).
		/// </summary>
		public static GamepadButtons ToPositional(GamepadButtons buttons, FaceDelivery delivery) => delivery switch
		{
			FaceDelivery.NintendoLabels => Swap(Swap(buttons, GamepadButtons.A, GamepadButtons.B), GamepadButtons.X, GamepadButtons.Y), // pf-swap
			FaceDelivery.GameCubeLabels => Swap(buttons, GamepadButtons.B, GamepadButtons.X),
			_ => buttons,
		};

		private static GamepadButtons Swap(GamepadButtons b, GamepadButtons p, GamepadButtons q)
		{
			bool hasP = (b & p) != 0, hasQ = (b & q) != 0;
			b &= ~(p | q);
			if (hasP)
				b |= q;
			if (hasQ)
				b |= p;
			return b;
		}

		// ---------------------------------------------------------------- each controller index (MeleeGamepads.Read)

		/// <summary>Every controller index (MeleeGamepads.MaxPads): 0..3 the primary list, 4..7 SDL's own devices beside XInput's.</summary>
		public const int Slots = 8;

		private static readonly long[] _device = new long[Slots];
		private static readonly PadIdentity[] _identity = new PadIdentity[Slots];
		private static readonly int[] _version = { -1, -1, -1, -1, -1, -1, -1, -1 };
		private static readonly FaceProfile[] _face = new FaceProfile[Slots];

		/// <summary>The profile of the controller on <paramref name="index"/> (Unknown and by position when none).</summary>
		public static FaceProfile FaceOf(int index) => index >= 0 && index < Slots ? _face[index] : default;

		/// <summary>
		/// One connected controller's read: its buttons by position and its letters set. The profile is worked out again only when the
		/// device on that index, its identity or the options change, never every tick. True when it changed (MeleeGamepads logs it).
		/// </summary>
		public static bool Apply(ref GamepadSample s, int index, long device, in PadIdentity identity)
		{
			if (index < 0 || index >= Slots || !s.Connected)
				return false;
			bool changed = false;
			if (device != _device[index] || !Equal(identity, _identity[index]) || _version[index] != PadFacesOptions.Version)
			{
				FaceProfile before = _face[index];
				_face[index] = Classify(identity, PadFacesOptions.OwnLetters, PadFacesOptions.SteamNintendoLayout, PadFacesOptions.FnaLabels);
				_device[index] = device;
				_identity[index] = identity;
				_version[index] = PadFacesOptions.Version;
				changed = _face[index].Labels != before.Labels || _face[index].Delivery != before.Delivery || _face[index].Why != before.Why;
			}
			if (!s.ActionMapped)
				s.Buttons = ToPositional(s.Buttons, _face[index].Delivery);
			s.Physical.Buttons = ToPositional(s.Physical.Buttons, _face[index].Delivery);
			s.Labels = _face[index].Labels;
			return changed;
		}

		/// <summary>Every field the same (an unknown identity too, unlike PadIdentity.SameAs).</summary>
		private static bool Equal(in PadIdentity a, in PadIdentity b)
			=> a.Origin == b.Origin && a.VendorId == b.VendorId && a.ProductId == b.ProductId && a.SteamSlot == b.SteamSlot && a.SteamHandle == b.SteamHandle
			   && a.RealVendorId == b.RealVendorId && a.RealProductId == b.RealProductId && a.SteamType == b.SteamType && a.NoSticks == b.NoSticks;

		/// <summary>TEST ONLY.</summary>
		public static void ResetForTests()
		{
			System.Array.Clear(_device);
			System.Array.Clear(_identity);
			System.Array.Fill(_version, -1);
			System.Array.Clear(_face);
		}
	}
}
