// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.UI.Prompts;

namespace MeleeTerraria.Common.Mechanisms
{
	/// <summary>
	/// traps-switches round 2: the wiring around one port's press, shared by <see cref="MechanismSystem"/> and the mechwire tests.
	/// A skipped Decide (character select, stage select, the start lock, the pause, any path that returns before it) arms a release
	/// barrier. P1's fighter is not P2-P4's. The keyboard's jump and the pad's left button are two presses. A pad that disconnects or
	/// comes back, even on the same index, is a new device. Nana steps on plates with her own body. Terraria-free.
	/// </summary>
	public static class PortGate
	{
		/// <summary>
		/// The left button is ignored. Menus and a session that is not running block every port. P1 also needs its own fighter.
		/// P2-P4 are judged by their own human fighter: P1 becoming the Terrarian does not block them.
		/// </summary>
		public static bool PressBlocked(int slot, bool uiBlocked, bool sessionReady, bool p1HasFighter, bool thisHuman, bool thisBodyless)
		{
			if ((uint)slot >= FighterStepHistory.Slots || uiBlocked || !sessionReady)
				return true;
			if (slot == 0)
				return !p1HasFighter || thisBodyless; // mi-p1only
			return !thisHuman || thisBodyless; // mi-ownport
		}

		/// <summary>Plates keep running for the companions while P1 has no fighter (the Terrarian), as long as the session is up.</summary>
		public static bool PlatesLive(bool sessionReady, bool p1HasFighter, bool companions)
			=> sessionReady && (p1HasFighter || companions); // mi-companions
	}

	/// <summary>Which device generation a port's left button belongs to. Lose, gain, or a different id at the same index bumps it.</summary>
	public sealed class PadConnection
	{
		/// <summary>The controller indices (MeleeGamepads.MaxPads): 0..3 the primary list, 4..7 SDL's own devices beside XInput's (dual reader).</summary>
		public const int Pads = 8;

		private readonly int[] _gen = new int[Pads];
		private readonly bool[] _on = new bool[Pads];
		private readonly bool[] _seen = new bool[Pads];
		private readonly string[] _id = new string[Pads];

		public int Generation(int index) => (uint)index < Pads ? _gen[index] : 0;

		/// <summary>
		/// One sample of controller <paramref name="index"/>. The first sample only records it. After that, a connected-bit change
		/// (the pad left or came back, same index and family included) or a different id (a swap the mask did not show) bumps the
		/// generation. While the pad stays connected, an empty read keeps the last non-empty id, so a failed read does not look like a
		/// new pad and a later different id still does. Disconnect clears the id; the bit change is what bumps.
		/// </summary>
		public bool Observe(int index, bool connected, string deviceId)
		{
			if ((uint)index >= Pads)
				return false;
			string incoming = connected ? deviceId ?? "" : null;
			string id = incoming;
			// A blank GUID is a failed read, not a new controller. Keep the last real id so the next one is compared with it.
			if (connected && string.IsNullOrEmpty(incoming) && !string.IsNullOrEmpty(_id[index]))
				id = _id[index]; // mi-empty
			bool changed = false;
			if (_seen[index])
			{
				if (_on[index] != connected)
					changed = true;
				else if (connected && !string.IsNullOrEmpty(_id[index]) && !string.IsNullOrEmpty(id)
				         && !string.Equals(_id[index], id, StringComparison.Ordinal))
					changed = true;
			}
			if (changed)
				_gen[index]++; // mi-conn
			_seen[index] = true;
			_on[index] = connected;
			_id[index] = id;
			return changed;
		}

		public void Reset()
		{
			for (int i = 0; i < Pads; i++)
			{
				_gen[i] = 0;
				_on[i] = _seen[i] = false;
				_id[i] = null;
			}
		}
	}

	/// <summary>Packs the device key MechanismSystem compares. The generation is the high half, so the same index, family and map still differ.</summary>
	public static class DeviceIdentity
	{
		public static int Pack(int index, int family, int mapX, int mapY, int generation)
		{
			if (index < 0)
				return -1;
			return index
			       | (family & 15) << 4
			       | (mapX & 15) << 8
			       | (mapY & 15) << 12
			       | (generation & 0xFFFF) << 16;
		}
	}

	/// <summary>
	/// One port's physical sources. Slot 0 has the pad's left button and the keyboard's jump; the other slots have the pad only.
	/// Each source keeps its own edge and its own consumption. Two edges in one tick ask for one activation.
	/// </summary>
	public sealed class PressSources
	{
		private readonly MechanismPressRule[] _pad = { new(), new(), new(), new() };
		private readonly MechanismPressRule _key = new();

		public readonly struct Result
		{
			public readonly bool Activate, SuppressPad, SuppressKey;

			public Result(bool activate, bool suppressPad, bool suppressKey)
			{
				Activate = activate;
				SuppressPad = suppressPad;
				SuppressKey = suppressKey;
			}
		}

		/// <summary>Decide was not called for this slot since the last watch: arm both of its sources.</summary>
		public void ArmSkipped(int slot)
		{
			if ((uint)slot >= FighterStepHistory.Slots)
				return;
			_pad[slot].ArmRelease(); // mi-skip
			if (slot == 0)
				_key.ArmRelease();
		}

		/// <summary>The pad's identity changed. The keyboard's press is a different source and is left alone.</summary>
		public Result Step(int slot, bool padHeld, bool keyHeld, bool inReach, bool blocked, bool deviceChanged)
		{
			if ((uint)slot >= FighterStepHistory.Slots)
				return default;
			if (deviceChanged)
				_pad[slot].RequireRelease();
			MechanismPressRule.Verdict pad = _pad[slot].Step(padHeld, inReach, blocked); // mi-sources
			MechanismPressRule.Verdict key = slot == 0 ? _key.Step(keyHeld, inReach, blocked) : default;
			return new Result(pad.Activate || key.Activate, pad.Suppress, key.Suppress);
		}

		public bool AnyConsuming(int slot)
			=> (uint)slot < FighterStepHistory.Slots && (_pad[slot].Consuming || (slot == 0 && _key.Consuming));

		public void Reset()
		{
			for (int i = 0; i < FighterStepHistory.Slots; i++)
				_pad[i].Reset();
			_key.Reset();
		}
	}

	/// <summary>
	/// Frames where a slot's Decide did not run. <see cref="CloseFrame"/> is the start of the next frame (UpdateUI runs before the
	/// player update, and it also runs while the game is paused): a slot that was not seen is armed, then the marks are cleared.
	/// </summary>
	public sealed class SkipWatch
	{
		private readonly bool[] _seen = new bool[FighterStepHistory.Slots];

		public void SawDecide(int slot)
		{
			if ((uint)slot < FighterStepHistory.Slots)
				_seen[slot] = true;
		}

		public void CloseFrame(PressSources press)
		{
			if (press == null)
				return;
			for (int slot = 0; slot < FighterStepHistory.Slots; slot++)
			{
				if (!_seen[slot]) // mi-seen
					press.ArmSkipped(slot);
				_seen[slot] = false;
			}
		}

		public void Reset()
		{
			for (int i = 0; i < FighterStepHistory.Slots; i++)
				_seen[i] = false;
		}
	}

	/// <summary>The line over a mechanism: only a source that can toggle, and the printed button when the pictures are off.</summary>
	public static class MechanismPrompt
	{
		public readonly struct Choice
		{
			public readonly string Text;
			public readonly bool Pictures;

			public Choice(string text, bool pictures)
			{
				Text = text;
				Pictures = pictures;
			}

			public bool Show => Text != null;
		}

		/// <summary>The word drawn when Button icons is Off (the picture is gone, so the Xbox letter is the wrong button on other pads).</summary>
		public static string Printed(PromptFamily device)
		{
			switch (device)
			{
				case PromptFamily.PlayStation: return "Square";
				case PromptFamily.Switch: return "Y"; // mi-icons
				case PromptFamily.GameCube: return "Y";
				default: return "X";
			}
		}

		/// <summary>
		/// The prompt text, or null when nothing this human can press would toggle (keyboard fighter off and no pad: not Space).
		/// Both sources, when both can toggle, are named. Pictures use the atlas word (X, or Y on a GameCube); Off uses <see cref="Printed"/>.
		/// </summary>
		public static Choice Format(bool keyboardEnabled, string keyboardKey, bool padConnected, PromptFamily device, bool iconsOn, string action)
		{
			string key = keyboardEnabled ? keyboardKey : null; // mi-prompt
			bool hasKey = !string.IsNullOrEmpty(key);
			bool pad = padConnected;
			if (!hasKey && !pad)
				return default;
			string padWord = pad ? (iconsOn ? MechanismButtons.PromptWordFor(device) : Printed(device)) : null;
			string text;
			if (pad && hasKey)
				text = iconsOn ? padWord + ": " + action + " (" + key + ")" : padWord + " / " + key + ": " + action; // mi-both
			else if (pad)
				text = padWord + ": " + action;
			else
				text = key + ": " + action;
			return new Choice(text, iconsOn && pad);
		}
	}

	/// <summary>Nana's plate body, separate from the slot's main fighter. The leader's press is not hers.</summary>
	public static class PlateRoster
	{
		/// <summary>P2-P4's weighted-plate ids (254, 253, 252). P1 stays on its Terraria whoAmI.</summary>
		public static int MainOccupant(int slot) => 255 - slot;

		/// <summary>The partner's id, clear of the mains' (251 down to 248).</summary>
		public static int PartnerOccupant(int slot) => 251 - slot;

		/// <summary>
		/// The Ice Climbers' Nana is on a plate of her own when she exists, her position is finite, and she is not dead or asleep
		/// (the same 0..11 window as LocalCollisionWindows.CoversPartner). Popo's body is not consulted.
		/// </summary>
		public static bool PartnerBody(int exists, int actionState, float x, float y)
			=> exists != 0 && float.IsFinite(x) && float.IsFinite(y) && !(actionState >= 0 && actionState <= 11); // mi-nana
	}
}
