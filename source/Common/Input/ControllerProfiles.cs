// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace MeleeTerraria.Common.Input
{
	internal enum ControlKind : byte { None, Button, Axis, Hat }

	internal readonly record struct ControlBinding(ControlKind Kind, int Index, int Direction)
	{
		internal bool Valid => Kind switch
		{
			ControlKind.None => Index == 0 && Direction == 0,
			ControlKind.Button => (uint)Index < 128 && Direction == 0,
			ControlKind.Axis => (uint)Index < 32 && Direction is -1 or 1,
			ControlKind.Hat => (uint)Index < 16 && Direction is 1 or 2 or 4 or 8,
			_ => false,
		};

		internal bool Held(ControllerRawInput input, short[] center, int threshold = 12000) => Kind switch
		{
			ControlKind.Button => input.Buttons[Index],
			ControlKind.Hat => (input.Hats[Index] & Direction) != 0,
			ControlKind.Axis => (input.Axes[Index] - center[Index]) * Direction >= threshold,
			_ => false,
		};
	}

	internal sealed class ControllerRawInput
	{
		internal readonly short[] Axes = new short[32];
		internal readonly bool[] Buttons = new bool[128];
		internal readonly byte[] Hats = new byte[16];

		private static readonly GamepadButtons[] XInputButtons =
		{
			GamepadButtons.A, GamepadButtons.B, GamepadButtons.X, GamepadButtons.Y,
			GamepadButtons.LeftShoulder, GamepadButtons.RightShoulder, GamepadButtons.Start,
			GamepadButtons.Back, GamepadButtons.LeftStick, GamepadButtons.RightStick,
		};

		internal void FromXInput(in GamepadSample sample)
		{
			for (int i = 0; i < XInputButtons.Length; i++)
				Buttons[i] = sample.Held(XInputButtons[i]);
			Axes[0] = (short)MathF.Round(sample.LeftX * 32767f);
			Axes[1] = (short)MathF.Round(sample.LeftY * 32767f);
			Axes[2] = (short)MathF.Round(sample.RightX * 32767f);
			Axes[3] = (short)MathF.Round(sample.RightY * 32767f);
			Axes[4] = (short)MathF.Round(sample.LeftTrigger * 32767f);
			Axes[5] = (short)MathF.Round(sample.RightTrigger * 32767f);
			Hats[0] = (byte)((sample.Held(GamepadButtons.DPadUp) ? 1 : 0) | (sample.Held(GamepadButtons.DPadRight) ? 2 : 0)
				| (sample.Held(GamepadButtons.DPadDown) ? 4 : 0) | (sample.Held(GamepadButtons.DPadLeft) ? 8 : 0));
		}
	}

	internal sealed class ControllerProfile
	{
		internal const int Attack = 0, Special = 1, Jump = 2, Grab = 3, Shield = 4, Pause = 5,
			MoveX = 6, MoveY = 7, CX = 8, CY = 9, Up = 10, Down = 11, Left = 12, Right = 13, OtherShield = 14, Count = 15;

		public ControlBinding[] Bindings { get; set; } = Array.Empty<ControlBinding>();

		internal static bool Optional(int step) => step >= CX;
		internal static bool Stick(int step) => step is >= MoveX and <= CY;
		internal bool Valid
		{
			get
			{
				if (Bindings?.Length != Count)
					return false;
				for (int i = 0; i < Bindings.Length; i++)
				{
					var binding = Bindings[i];
					if (!binding.Valid || (binding.Kind == ControlKind.None && !Optional(i)) ||
						(Stick(i) && binding.Kind is not (ControlKind.None or ControlKind.Axis)))
						return false;
				}
				return true;
			}
		}

		/// <summary>
		/// Each axis's rest position on a joystick SDL reads, from its first read (XInput's is known: <see cref="XInputRest"/>). One
		/// already past a quarter of its travel the way an action uses it was held (GameCubeUsbPad.Rest): its rest is the middle, or letting go would move the fighter the other way until the next connection.
		/// Any other keeps what it read: a stick a little off its middle, a trigger resting at its far end.
		/// </summary>
		internal short[] RestOf(ControllerRawInput first)
		{
			var rest = (short[])first.Axes.Clone();
			for (int i = 0; i < Bindings.Length; i++)
			{
				ControlBinding binding = Bindings[i];
				if (binding.Kind != ControlKind.Axis)
					continue;
				int away = first.Axes[binding.Index] * (Stick(i) ? Math.Sign((int)first.Axes[binding.Index]) : binding.Direction);
				if (away > HeldAtFirst) // rest-held
					rest[binding.Index] = 0;
			}
			return rest;
		}

		private const int HeldAtFirst = 8192;

		/// <summary>XInput's axes rest at 0, sticks and triggers: nothing to measure, so nothing held at the first read can be taken for it.</summary>
		internal static readonly short[] XInputRest = new short[32];

		/// <summary>XInput's Back in <see cref="ControllerRawInput.FromXInput"/>.</summary>
		internal const int XInputBack = 7;

		/// <summary>
		/// The controller's own read beside the mapped one (GamepadSample.Unmapped), for the menus and Select. Select
		/// (<paramref name="back"/>: its button in the raw input, -1 unknown) taught to an action is no longer Select; taught to pause, it is Start.
		/// </summary>
		internal PadPhysical Own(in GamepadSample read, int back)
		{
			PadPhysical own = PadPhysical.Of(read);
			if (back < 0 || (own.Buttons & GamepadButtons.Back) == 0)
				return own;
			var button = new ControlBinding(ControlKind.Button, back, 0);
			for (int i = 0; i < Bindings.Length; i++)
				if (Bindings[i] == button) // own-select
				{
					own.Buttons &= ~GamepadButtons.Back;
					if (i == Pause)
						own.Buttons |= GamepadButtons.Start;
				}
			return own;
		}

		internal GamepadSample Sample(ControllerRawInput raw, short[] center, bool gameCube)
		{
			var sample = new GamepadSample
			{
				Connected = true, ActionMapped = true, GameCubeStickUnits = gameCube, HasTriggerSwitches = true,
				LeftX = Axis(MoveX), LeftY = Axis(MoveY), RightX = Axis(CX), RightY = Axis(CY),
				LeftTrigger = Trigger(Shield), RightTrigger = Trigger(OtherShield),
				LeftTriggerSwitch = Pressed(Shield), RightTriggerSwitch = Pressed(OtherShield),
			};
			if (Pressed(Attack)) sample.Buttons |= GamepadButtons.A;
			if (Pressed(Special)) sample.Buttons |= GamepadButtons.X;
			if (Pressed(Jump)) sample.Buttons |= GamepadButtons.Y;
			if (Pressed(Grab)) sample.Buttons |= GamepadButtons.RightShoulder;
			if (Pressed(Pause)) sample.Buttons |= GamepadButtons.Start;
			if (Pressed(Up)) sample.Buttons |= GamepadButtons.DPadUp;
			if (Pressed(Down)) sample.Buttons |= GamepadButtons.DPadDown;
			if (Pressed(Left)) sample.Buttons |= GamepadButtons.DPadLeft;
			if (Pressed(Right)) sample.Buttons |= GamepadButtons.DPadRight;
			return sample;

			bool Pressed(int step) => Bindings[step].Held(raw, center);
			float Axis(int step)
			{
				ControlBinding binding = Bindings[step];
				if (binding.Kind != ControlKind.Axis)
					return 0;
				float distance = (raw.Axes[binding.Index] - center[binding.Index]) * binding.Direction;
				return gameCube ? Math.Clamp(MathF.Round(distance / 256f), -80f, 80f) / 80f : Math.Clamp(distance / 32767f, -1f, 1f);
			}
			float Trigger(int step)
			{
				ControlBinding binding = Bindings[step];
				if (binding.Kind != ControlKind.Axis)
					return Pressed(step) ? 1f : 0f;
				int origin = center[binding.Index];
				int range = binding.Direction > 0 ? 32767 - origin : origin + 32768;
				return Math.Clamp((raw.Axes[binding.Index] - origin) * binding.Direction / (float)Math.Max(range, 1), 0f, 1f);
			}
		}
	}

	internal sealed class ControllerMappingWizard
	{
		internal static readonly string[] Prompts =
		{
			"Press the attack button", "Press the special button", "Press the jump button", "Press the grab button",
			"Press the shield button or trigger", "Press the pause button",
			"Move the main stick right", "Move the main stick up",
			"Move the C-stick right", "Move the C-stick up", "Press D-pad up", "Press D-pad down", "Press D-pad left", "Press D-pad right",
			"Press the second shield button or trigger",
		};

		internal readonly ControllerProfile Profile = new() { Bindings = new ControlBinding[ControllerProfile.Count] };
		private readonly short[] _center;
		private readonly bool[] _heldAtStart;
		private readonly bool _mayflash;
		private ControlBinding _release;
		/// <summary>Consecutive reads each axis has been at its first value since the last step was taken (stays at <see cref="RestReads"/> once reached).</summary>
		private readonly byte[] _rested = new byte[32];
		private const int RestReads = 6;
		internal int Step { get; private set; }
		internal bool Complete => Step == ControllerProfile.Count && _release.Kind == ControlKind.None;
		internal bool Release => _release.Kind != ControlKind.None;
		internal string Prompt => Step >= ControllerProfile.Count ? "Release the control"
			: _mayflash && Step == ControllerProfile.Shield ? "Press L until it clicks"
			: _mayflash && Step == ControllerProfile.OtherShield ? "Press R until it clicks" : Prompts[Step];

		internal ControllerMappingWizard(ControllerRawInput neutral, bool mayflash = false)
		{
			_center = (short[])neutral.Axes.Clone();
			_heldAtStart = (bool[])neutral.Buttons.Clone();
			_mayflash = mayflash;
		}

		internal void Observe(ControllerRawInput input)
		{
			for (int i = 0; i < _rested.Length; i++)
				if (_rested[i] < RestReads)
					_rested[i] = Math.Abs(input.Axes[i] - _center[i]) < 6500 ? (byte)(_rested[i] + 1) : (byte)0;
			if (Release)
			{
				if (!_release.Held(input, _center, 6500))
					_release = default;
				return;
			}
			if (Complete)
				return;
			ControlBinding binding = Detect(input);
			if (binding.Kind == ControlKind.None)
				return;
			Profile.Bindings[Step++] = binding;
			_release = binding;
			Array.Clear(_rested);
		}

		internal void Skip()
		{
			if (!Complete && !Release && ControllerProfile.Optional(Step))
				Step++;
		}

		private bool AlreadyUsed(ControlBinding binding)
		{
			for (int i = 0; i < Step; i++)
			{
				ControlBinding previous = Profile.Bindings[i];
				if (previous == binding || (ControllerProfile.Stick(i) || ControllerProfile.Stick(Step))
					&& previous.Kind == ControlKind.Axis && binding.Kind == ControlKind.Axis && binding.Index == previous.Index)
					return true;
			}
			return false;
		}

		private bool UsesAxis(int index)
		{
			for (int i = 0; i < Step; i++)
				if (Profile.Bindings[i].Kind == ControlKind.Axis && Profile.Bindings[i].Index == index)
					return true;
			return false;
		}

		/// <summary>The control the player is using for this step. Controls that already have an action are passed over, never chosen and then refused.</summary>
		private ControlBinding Detect(ControllerRawInput input)
		{
			if (!ControllerProfile.Stick(Step))
			{
				for (int i = 0; i < input.Buttons.Length; i++)
				{
					_heldAtStart[i] &= input.Buttons[i];
					if (input.Buttons[i] && !_heldAtStart[i] && !AlreadyUsed(new ControlBinding(ControlKind.Button, i, 0)))
						return new ControlBinding(ControlKind.Button, i, 0);
				}
				if (_mayflash && Step is ControllerProfile.Shield or ControllerProfile.OtherShield)
					return default;
				for (int i = 0; i < input.Hats.Length; i++)
					if (input.Hats[i] is 1 or 2 or 4 or 8 && !AlreadyUsed(new ControlBinding(ControlKind.Hat, i, input.Hats[i])))
						return new ControlBinding(ControlKind.Hat, i, input.Hats[i]);
			}
			int best = -1, movement = 15000;
			for (int i = 0; i < input.Axes.Length; i++)
			{
				int delta = Math.Abs(input.Axes[i] - _center[i]);
				// An axis with an action is offered again (its other direction) only after it came back to rest: a trigger that now rests
				// at its other end does not.
				if (delta > movement && !(UsesAxis(i) && _rested[i] < RestReads)
					&& !AlreadyUsed(new ControlBinding(ControlKind.Axis, i, Math.Sign(input.Axes[i] - _center[i]))))
				{
					best = i;
					movement = delta;
				}
			}
			return best < 0 ? default : new ControlBinding(ControlKind.Axis, best, Math.Sign(input.Axes[best] - _center[best]));
		}
	}

	internal sealed class ControllerProfiles
	{
		internal static readonly ControllerProfiles Active = new();
		private Dictionary<string, ControllerProfile> _profiles = new(StringComparer.Ordinal);
		private string _path;
		private bool _canSave;
		internal int Version { get; private set; }
		internal bool HasXInput { get; private set; }

		internal ControllerProfile Find(string model) => model != null && _profiles.TryGetValue(model, out ControllerProfile profile) ? profile : null;

		internal bool Load(string path)
		{
			path = string.IsNullOrEmpty(path) ? null : Path.GetFullPath(path);
			if (!string.Equals(_path, path, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
				Replace(new(StringComparer.Ordinal));
			_path = path;
			_canSave = false;
			if (path == null)
				return true;
			var profiles = new Dictionary<string, ControllerProfile>(StringComparer.Ordinal);
			try
			{
				string json = File.ReadAllText(path);
				if (!string.IsNullOrWhiteSpace(json) || _profiles.Count != 0)
				{
					using var document = JsonDocument.Parse(json);
					if (document.RootElement.ValueKind != JsonValueKind.Object)
						return false;
					foreach (JsonProperty entry in document.RootElement.EnumerateObject())
					{
						try
						{
							ControllerProfile profile = entry.Value.Deserialize<ControllerProfile>();
							if (profile?.Valid == true)
								profiles[entry.Name] = profile;
						}
						catch (JsonException)
						{
							// An invalid entry does not prevent loading the other models.
						}
					}
				}
			}
			catch (FileNotFoundException) { }
			catch (DirectoryNotFoundException) { }
			catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
			{
				// Retain the last good profiles for this file and protect the unreadable file from replacement.
				return false;
			}
			Replace(profiles);
			_canSave = true;
			return true;
		}

		internal void Save(string model, ControllerProfile profile)
		{
			if (!_canSave || string.IsNullOrEmpty(model) || profile?.Valid != true)
				throw new InvalidOperationException("The controller profile could not be saved.");
			var profiles = new Dictionary<string, ControllerProfile>(_profiles, StringComparer.Ordinal) { [model] = profile };
			if (File.Exists(_path) && (File.GetAttributes(_path) & FileAttributes.ReadOnly) != 0)
				throw new UnauthorizedAccessException("The controller profiles file is read-only.");
			Directory.CreateDirectory(Path.GetDirectoryName(_path));
			string pending = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
			try
			{
				using (var stream = new FileStream(pending, FileMode.CreateNew, FileAccess.Write))
					JsonSerializer.Serialize(stream, profiles);
				File.Move(pending, _path, overwrite: true);
			}
			finally
			{
				try { File.Delete(pending); }
				catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
			}
			Replace(profiles);
		}

		private void Replace(Dictionary<string, ControllerProfile> profiles)
		{
			_profiles = profiles;
			HasXInput = false;
			foreach (string model in _profiles.Keys)
				HasXInput |= model.StartsWith("xinput:", StringComparison.Ordinal);
			Version++;
		}
	}
}
