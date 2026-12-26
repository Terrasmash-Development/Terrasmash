// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;

namespace MeleeTerraria.Common.Input
{
	/// <summary>The picture a Controllers card draws for a controller (controllers-screen).</summary>
	public enum ControllerFamily : byte
	{
		Generic,
		Xbox,
		PlayStation,
		Switch,
		GameCube,
		Keyboard,
	}

	/// <summary>What a Controllers card says of one controller: its picture's family and its name (English, visible).</summary>
	public readonly struct ControllerKind
	{
		public readonly ControllerFamily Family;
		public readonly string Name;

		/// <summary>The controller reaches the game through Steam Input's virtual pad.</summary>
		public readonly bool ViaSteam;

		/// <summary>The card's line: the name, and "(Steam)" when Steam Input stands in between (made once: drawing it allocates nothing).</summary>
		public readonly string Label;

		public ControllerKind(ControllerFamily family, string name, bool viaSteam = false)
		{
			Family = family;
			Name = name;
			ViaSteam = viaSteam;
			Label = viaSteam ? name + " (Steam)" : name;
		}

		public override string ToString() => $"{Family} \"{Label}\"";
	}

	/// <summary>
	/// The family and the name of a controller from what the system says of it (PadIdentity: the vendor and product ids XInput or SDL report, and for
	/// Steam Input's virtual pad the real controller its slot names in SteamVirtualGamepadInfo, or Steam's type). Only a name and a picture: nothing
	/// here decides who plays. Pure.
	/// </summary>
	public static class ControllerKinds
	{
		public const ushort Microsoft = 0x045E, Sony = 0x054C, Nintendo = 0x057E, Valve = 0x28DE, EightBitDo = 0x2DC8, Logitech = 0x046D,
			Hori = 0x0F0D, Pdp = 0x0E6F, PowerA = 0x20D6, Mayflash = 0x0079;

		public static ControllerKind Of(in PadIdentity id)
		{
			bool steam = id.IsSteamVirtual;
			if (id.Known)
			{
				ControllerKind k = FromIds(id.RealVendorId, id.RealProductId, id.NoSticks);
				// a GameCube adapter or a licensed Switch pad the ids alone do not name (PadIdentity knows the lists)
				if (k.Family == ControllerFamily.Generic && id.IsGameCube)
					k = new ControllerKind(ControllerFamily.GameCube, "GameCube Controller");
				else if (k.Family == ControllerFamily.Generic && id.IsNintendo)
					k = new ControllerKind(ControllerFamily.Switch, "Switch Controller");
				return new ControllerKind(k.Family, k.Name, steam);
			}
			if (steam)
			{
				ControllerKind byType = FromSteamType(id.SteamType);
				return new ControllerKind(byType.Family, byType.Name, true);
			}
			// XInput is the Xbox controllers' own protocol: a pad it reports without ids is still one of those.
			return id.Origin == PadOrigin.XInput ? new ControllerKind(ControllerFamily.Xbox, "Xbox Controller")
				: new ControllerKind(ControllerFamily.Generic, "Controller");
		}

		/// <summary>The family and the name a vendor and product id say (SDL's own lists for the common ones; anything else is a generic controller).</summary>
		public static ControllerKind FromIds(ushort vendor, ushort product, bool noSticks = false)
		{
			switch (vendor)
			{
				case Microsoft:
					switch (product)
					{
						case 0x028E: case 0x028F: case 0x0291: case 0x02A1: case 0x0719:
							return new ControllerKind(ControllerFamily.Xbox, "Xbox 360 Controller");
						case 0x0B12: case 0x0B13: case 0x0B20: case 0x0B21: case 0x0B22:
							return new ControllerKind(ControllerFamily.Xbox, "Xbox Series Controller");
						case 0x02E3: case 0x0B00: case 0x0B05: case 0x0B0A:
							return new ControllerKind(ControllerFamily.Xbox, "Xbox Elite Controller");
						default:
							return new ControllerKind(ControllerFamily.Xbox, "Xbox Controller");
					}
				case Sony:
					switch (product)
					{
						case 0x0CE6:
							return new ControllerKind(ControllerFamily.PlayStation, "DualSense");
						case 0x0DF2:
							return new ControllerKind(ControllerFamily.PlayStation, "DualSense Edge");
						case 0x05C4: case 0x09CC: case 0x0BA0:
							return new ControllerKind(ControllerFamily.PlayStation, "DualShock 4");
						case 0x0268:
							return new ControllerKind(ControllerFamily.PlayStation, "DualShock 3");
						default:
							return new ControllerKind(ControllerFamily.PlayStation, "PlayStation Controller");
					}
				case Nintendo:
					switch (product)
					{
						case 0x0337: case 0x2073:
							return new ControllerKind(ControllerFamily.GameCube, "GameCube Controller");
						case 0x2009:
							return new ControllerKind(ControllerFamily.Switch, "Switch Pro Controller");
						case 0x2006:
							return new ControllerKind(ControllerFamily.Switch, noSticks ? "NES Controller" : "Joy-Con (L)");
						case 0x2007:
							return new ControllerKind(ControllerFamily.Switch, noSticks ? "NES Controller" : "Joy-Con (R)");
						case 0x200E:
							return new ControllerKind(ControllerFamily.Switch, "Joy-Con Pair");
						case 0x2017:
							return new ControllerKind(ControllerFamily.Switch, "SNES Controller");
						case 0x2019:
							return new ControllerKind(ControllerFamily.Switch, "N64 Controller");
						default:
							return new ControllerKind(ControllerFamily.Switch, "Nintendo Controller");
					}
				case Valve:
					return product == 0x1205 ? new ControllerKind(ControllerFamily.Generic, "Steam Deck")
						: product == 0x11FF ? new ControllerKind(ControllerFamily.Generic, "Steam Input Controller")
						: new ControllerKind(ControllerFamily.Generic, "Steam Controller");
				case EightBitDo:
					return new ControllerKind(ControllerFamily.Generic, "8BitDo Controller");
				case Logitech:
					return new ControllerKind(ControllerFamily.Generic, "Logitech Controller");
				case Hori:
					return new ControllerKind(ControllerFamily.Generic, "HORI Controller");
				case Pdp:
					return new ControllerKind(ControllerFamily.Generic, "PDP Controller");
				case PowerA:
					return new ControllerKind(ControllerFamily.Generic, "PowerA Controller");
				case Mayflash:
					return new ControllerKind(ControllerFamily.Generic, "Mayflash Adapter");
				default:
					return new ControllerKind(ControllerFamily.Generic, "Controller");
			}
		}

		/// <summary>Steam's type of a virtual pad's real controller (SDL's names) when its ids are not known.</summary>
		public static ControllerKind FromSteamType(string type)
		{
			string t = type?.Trim().ToLowerInvariant() ?? "";
			if (t == "ps5")
				return new ControllerKind(ControllerFamily.PlayStation, "DualSense");
			if (t == "ps4")
				return new ControllerKind(ControllerFamily.PlayStation, "DualShock 4");
			if (t == "ps3")
				return new ControllerKind(ControllerFamily.PlayStation, "DualShock 3");
			if (t == "switchpro")
				return new ControllerKind(ControllerFamily.Switch, "Switch Pro Controller");
			if (t.StartsWith("joycon", StringComparison.Ordinal))
				return new ControllerKind(ControllerFamily.Switch, "Joy-Con");
			if (t == "xboxone")
				return new ControllerKind(ControllerFamily.Xbox, "Xbox One Controller");
			if (t == "xbox360")
				return new ControllerKind(ControllerFamily.Xbox, "Xbox 360 Controller");
			return new ControllerKind(ControllerFamily.Generic, "Steam Input Controller");
		}

		/// <summary>P1's keyboard and mouse (the PC port mixes them into P1).</summary>
		public static ControllerKind Keyboard => new(ControllerFamily.Keyboard, "Keyboard & Mouse");
	}

	/// <summary>
	/// controllers-screen (the user's request of 2026-10-23): the four player slots of the Controllers screen, P1 to P4, each holding ONE DEVICE
	/// (PadDeviceTracker's number: a device keeps its number while it is the same controller, whatever index it is on, and a number is never
	/// reused, so a slot can never silently pass to another controller). Astra's deterministic design: a controller enters a slot only by an
	/// explicit act on that very controller (A, or LB + RB together), never because of what other controllers do or WHEN they do it, and
	/// nothing here merges, drops or renumbers a player by itself. Joining takes the LOWEST free slot (Nintendo's order: nobody has to check
	/// which controller is which). P1 starts on the controller the game already gave port 0 (<see cref="P1Auto"/>) until the player changes
	/// anything here; from then on P1 keeps its own device like everybody else.
	///
	/// Steam Input's copy (round 2, the coordinator's decision on Sol's review): Steam can show a second pad that repeats a real one (its
	/// virtual pad 28DE:11FF next to the same controller's own XInput or SDL entry). Two entries are ONE controller only when facts prove it
	/// (<see cref="ProvenTwin"/>): Steam's SteamVirtualGamepadInfo file, read whole, names the model the virtual pad wraps, and exactly one
	/// connected native entry is that model (and that native entry has exactly one such virtual pad). Then only one of the two can hold a slot:
	/// the other is refused (<see cref="JoinResult.Copy"/>) and shown as that player's Steam copy. When the facts cannot decide (the file
	/// does not name the model, two pads of the model, no file at all), both entries are separate controllers and may both join; P1 removes a
	/// duplicate with its X. No time window, no comparison of what the entries press. astra-m2: the screens compare presses before they ask
	/// here, for two pads of one model, because one press took two slots (<see cref="JoinEcho"/>); it refuses that press only, never a controller.
	///
	/// The slots live for the session (device numbers mean nothing after a restart, and Astra's design forbids reusing a choice by model).
	/// <see cref="Explicit"/> turns true at the first change the player makes; from then on the match setup follows the slots
	/// (MeleeMatchSetup.Slots). Terraria-free and FNA-free.
	/// </summary>
	public sealed class ControllerSlots
	{
		public const int Count = 4;

		public const GamepadButtons Pair = GamepadButtons.LeftShoulder | GamepadButtons.RightShoulder;

		public enum SlotState
		{
			/// <summary>Nobody: a controller that joins takes it.</summary>
			Empty,
			/// <summary>Its controller is connected.</summary>
			Connected,
			/// <summary>Its controller is gone (unplugged, or the system cannot say it is the same one): the slot waits, and a join fills it first.</summary>
			Gone,
		}

		public enum JoinResult
		{
			Joined,
			AlreadyIn,
			NoDevice,
			Full,
			/// <summary>Refused: the entry is proven to be Steam's copy of a controller that already holds a slot (<see cref="ProvenTwin"/>).</summary>
			Copy,
		}

		public enum EventKind
		{
			Joined,
			Copy,
			Removed,
			P1Default,
		}

		public readonly struct SlotEvent
		{
			public readonly EventKind Kind;
			public readonly int Slot, Index;
			public readonly long Device;

			public SlotEvent(EventKind kind, int slot, int index, long device)
			{
				Kind = kind;
				Slot = slot;
				Index = index;
				Device = device;
			}

			public override string ToString() => $"{Kind} slot {Slot} index {Index} device #{Device}";
		}

		private readonly long[] _device = new long[Count];

		/// <summary>A controller the last time it was seen: what it is, where it was and what was around it, so that it is known when it is back.</summary>
		internal struct Sight
		{
			public long Device, Newest;
			public PadIdentity Identity;
			public int Index, Beside;
		}

		// fix-1225-h: P1's own controller while nobody chose, so that it gets P1 back
		private Sight _home;
		// fix-1225-t: every slot's own controller, so that it is known when it is back (ReturningSlot)
		private readonly Sight[] _sights = new Sight[Count];
		private readonly long[] _player = new long[Count];
		private long _settled;

		/// <summary>What the last <see cref="Update"/> and <see cref="TryJoin"/> calls did (cleared by <see cref="Update"/>).</summary>
		public readonly List<SlotEvent> Events = new(8);

		/// <summary>
		/// P1 follows the controller the game gives port 0 until the player changes anything here (round 2, Sol S3: once the slots are explicit,
		/// P1 keeps its own device; when it disconnects its slot waits, and P1 joins again with A on any free controller).
		/// </summary>
		public bool P1Auto { get; private set; } = true;

		/// <summary>The player changed the slots in this session: the match setup follows them from now on.</summary>
		public bool Explicit { get; private set; }

		/// <summary>Changes whenever a slot changes (never 0).</summary>
		public long Version { get; private set; } = 1;

		public long DeviceOf(int slot) => (uint)slot < Count ? _device[slot] : 0;

		/// <summary>
		/// Who is in the slot: a number (0: nobody) that stays the same when that player's controller drops and comes back, although a replugged
		/// controller is a new device. So a door follows a new player and not a controller's blip.
		/// </summary>
		public long PlayerOf(int slot) => (uint)slot < Count ? _player[slot] : 0;

		/// <summary>The one place that writes a slot. <paramref name="player"/> 0: a new player, called by its device.</summary>
		private void Set(int slot, long device, long player = 0)
		{
			_device[slot] = device;
			_player[slot] = device == 0 ? 0 : player != 0 ? player : device;
		}

		/// <summary>The slot holding <paramref name="device"/>, or -1.</summary>
		public int SlotOf(long device)
		{
			if (device == 0)
				return -1;
			for (int s = 0; s < Count; s++)
				if (_device[s] == device)
					return s;
			return -1;
		}

		/// <summary>The index <paramref name="device"/> is on now, or -1 (gone).</summary>
		public static int IndexOf(IPadDeviceView view, long device)
		{
			if (device == 0 || view == null)
				return -1;
			for (int i = 0; i < PadDeviceTracker.Slots; i++)
				if (view.DeviceAt(i) == device)
					return i;
			return -1;
		}

		/// <summary>The index slot <paramref name="slot"/>'s controller is on now, -1 when the slot is empty or its controller is gone.</summary>
		public int IndexOfSlot(int slot, IPadDeviceView view) => IndexOf(view, DeviceOf(slot));

		public SlotState StateOf(int slot, IPadDeviceView view)
		{
			long d = DeviceOf(slot);
			if (d == 0)
				return SlotState.Empty;
			return IndexOf(view, d) >= 0 ? SlotState.Connected : SlotState.Gone;
		}

		/// <summary>The slot of the controller at <paramref name="index"/>, or -1.</summary>
		public int SlotOfIndex(int index, IPadDeviceView view) => view == null || (uint)index >= PadDeviceTracker.Slots ? -1 : SlotOf(view.DeviceAt(index));

		/// <summary>The lowest slot a join fills: empty or waiting for a controller that is gone; with <paramref name="goneOnly"/>, only a waiting one. -1: none. <paramref name="skip"/>: slots (bits) it does not fill.</summary>
		public int LowestFree(IPadDeviceView view, bool goneOnly = false, int skip = 0)
		{
			for (int s = 0; s < Count; s++) // join-lowest
			{
				if ((skip & (1 << s)) != 0)
					continue;
				SlotState st = StateOf(s, view);
				if (st == SlotState.Gone || st == SlotState.Empty && !goneOnly)
					return s;
			}
			return -1;
		}

		/// <summary>
		/// The entry PROVEN to be the same controller as the one at <paramref name="index"/>, or -1 (round 2: facts only). One of the two is
		/// Steam's virtual pad and Steam's file names its real model (<see cref="PadIdentity.Known"/> on a virtual pad comes only from that file,
		/// read whole and checked: PadIdentity.FromXInput, SteamPadFile); the other is a native entry of exactly that model; and neither side has
		/// another candidate (exactly one native entry of the model and exactly one virtual pad naming it). Two native entries are never one
		/// controller, nor are two virtual pads (each is its own Steam slot), nor entries whose model nobody names.
		/// </summary>
		public static int ProvenTwin(IPadDeviceView view, int index)
		{
			if (view == null || (uint)index >= PadDeviceTracker.Slots || view.DeviceAt(index) == 0)
				return -1;
			PadIdentity me = view.IdentityAt(index);
			if (!me.Known) // twin-known
				return -1;
			int natives = 0, virtuals = 0, other = -1;
			for (int i = 0; i < PadDeviceTracker.Slots; i++)
			{
				if (view.DeviceAt(i) == 0)
					continue;
				PadIdentity id = view.IdentityAt(i);
				if (!id.Known || id.RealVendorId != me.RealVendorId || id.RealProductId != me.RealProductId)   // the same model (ids compared, nothing allocated)
					continue;
				if (id.IsSteamVirtual)
					virtuals++;
				else
					natives++;
				if (i != index && id.IsSteamVirtual != me.IsSteamVirtual) // twin-sides
					other = i;
			}
			return natives == 1 && virtuals == 1 ? other : -1; // twin-exactly-one
		}

		/// <summary>
		/// One frame: while <see cref="P1Auto"/> (nobody changed anything yet) P1 takes the controller the game gives port 0
		/// (<paramref name="p1Index"/>; -1: the lowest connected native one nobody holds, then any). Nothing else happens without an act.
		/// fix-1225-h: another one covers for P1's while that is gone, and P1 goes back to it by itself when it returns (<see cref="HomeBack"/>).
		/// </summary>
		public void Update(IPadDeviceView view, int connectedMask, int p1Index = -1)
		{
			Events.Clear();
			for (int s = 0; s < Count; s++)
				if (IndexOf(view, _device[s]) >= 0)
					Watch(view, _device[s], ref _sights[s]);
			int back = HomeBack(view, connectedMask);
			if (back >= 0)
			{
				TakeP1(view, back);
				Watch(view, _device[0], ref _home);
				return;
			}
			if (!P1Auto || StateOf(0, view) == SlotState.Connected) // p1-keep
			{
				if (P1Auto && _device[0] == _home.Device)
					Watch(view, _device[0], ref _home);
				return;
			}
			int pick = -1;
			if ((uint)p1Index < PadDeviceTracker.Slots && (connectedMask & (1 << p1Index)) != 0 && Free(view, p1Index))
				pick = p1Index;
			for (int i = 0; i < PadDeviceTracker.Slots && pick < 0; i++)
				if ((connectedMask & (1 << i)) != 0 && Free(view, i) && !view.IdentityAt(i).IsSteamVirtual)
					pick = i;   // a native entry before Steam's virtual one
			for (int i = 0; i < PadDeviceTracker.Slots && pick < 0; i++)
				if ((connectedMask & (1 << i)) != 0 && Free(view, i))
					pick = i;
			if (pick < 0)
				return;
			TakeP1(view, pick);
			if (_home.Device == 0)
				Watch(view, _device[0], ref _home);
		}

		private void TakeP1(IPadDeviceView view, int index)
		{
			Set(0, view.DeviceAt(index));
			Version++;
			Events.Add(new SlotEvent(EventKind.P1Default, 0, index, _device[0]));
		}

		/// <summary>
		/// Where P1's own controller is when P1 has to go back to it, else -1. A replugged controller is a new device (PadDeviceTracker), so it is
		/// recognised by facts: it appeared after P1's was last seen, on an index no other controller had then, with the same identity (two
		/// controllers without one: on the very index P1's had). Its old index wins over another.
		/// </summary>
		private int HomeBack(IPadDeviceView view, int connectedMask)
		{
			if (!P1Auto || _home.Device == 0)
				return -1;
			int back = IndexOf(view, _home.Device);
			if (back >= 0)
				return _device[0] == _home.Device ? -1 : back;
			for (int i = 0; i < PadDeviceTracker.Slots && back < 0; i++)
				if ((connectedMask & (1 << i)) != 0 && IsBack(view, i, _home))
					back = i;
			if (back >= 0 && view.DeviceAt(back) == _device[0])
			{
				_home.Device = _device[0];   // the one already covering is it
				return -1;
			}
			return back;
		}

		/// <summary>The controller at <paramref name="index"/> is the one of <paramref name="was"/>, gone since, that is back (the facts of <see cref="HomeBack"/>).</summary>
		private static bool IsBack(IPadDeviceView view, int index, in Sight was)
			=> Matches(view, index, was) && (index == was.Index || !Matches(view, was.Index, was));   // its old index wins over another

		private static bool Matches(IPadDeviceView view, int index, in Sight was)
		{
			if (view.DeviceAt(index) <= was.Newest || (was.Beside & (1 << index)) != 0)
				return false;
			PadIdentity id = view.IdentityAt(index);
			return was.Identity.Known ? id.SameAs(was.Identity) : !id.Known && index == was.Index;
		}

		/// <summary><paramref name="device"/> is here: remember what it is and who else is.</summary>
		private static void Watch(IPadDeviceView view, long device, ref Sight sight)
		{
			if (sight.Device != device)
				sight = new Sight { Device = device };
			sight.Beside = 0;
			for (int i = 0; i < PadDeviceTracker.Slots; i++)
			{
				long d = view.DeviceAt(i);
				if (d == 0)
					continue;
				if (d == device)
				{
					sight.Index = i;
					sight.Identity = view.IdentityAt(i);
				}
				else
					sight.Beside |= 1 << i;
				sight.Newest = Math.Max(sight.Newest, d);
			}
		}

		/// <summary>
		/// The slot that waits for the controller at <paramref name="index"/>: its own one dropped (battery, signal, cable) and this is it, back
		/// (<see cref="IsBack"/>), or -1. Two waiting slots of the same model: the one that had this index.
		/// </summary>
		public int ReturningSlot(IPadDeviceView view, int index)
		{
			if (!Explicit || view == null || (uint)index >= PadDeviceTracker.Slots || view.DeviceAt(index) == 0 || SlotOf(view.DeviceAt(index)) >= 0)
				return -1;
			int slot = -1;
			for (int s = 0; s < Count; s++)
				if (_device[s] != 0 && _sights[s].Device == _device[s] && IndexOf(view, _device[s]) < 0 && IsBack(view, index, _sights[s])
				    && (slot < 0 || _sights[s].Index == index))
					slot = s; // slot-returns
			return slot;
		}

		/// <summary>
		/// Outside the screens: a button pressed (<paramref name="pressed"/>, bits by index) on a controller that is back takes its own waiting
		/// slot again, so its player goes on playing. An act on that very controller, like every join; no other controller gets in this way.
		/// </summary>
		public bool TakeBack(IPadDeviceView view, int pressed)
		{
			bool any = false;
			for (int k = 0; k < PadDeviceTracker.Slots; k++)
				if ((pressed & (1 << k)) != 0 && ReturningSlot(view, k) >= 0)
					any |= TryJoin(k, view, goneOnly: true) == JoinResult.Joined;
			return any;
		}

		/// <summary>The controllers (bits by index) proven to be the same controller as one of <paramref name="pads"/> (<see cref="ProvenTwin"/>).</summary>
		public static int TwinsOf(IPadDeviceView view, int[] pads)
		{
			int mask = 0;
			foreach (int k in pads)
			{
				int twin = ProvenTwin(view, k);
				if (twin >= 0)
					mask |= 1 << twin;
			}
			return mask;
		}

		/// <summary>While the slots are in charge: the controllers (bits by index) that hold a slot, or whose own slot waits for them. Theirs is a seat, not a new arrival.</summary>
		public int SeatedMask(IPadDeviceView view)
		{
			int mask = 0;
			for (int k = 0; Explicit && k < PadDeviceTracker.Slots; k++)
				if (SlotOfIndex(k, view) >= 0 || ReturningSlot(view, k) >= 0)
					mask |= 1 << k;
			return mask;
		}

		/// <summary>The entry holds no slot and is not proven to be the copy of one that does.</summary>
		private bool Free(IPadDeviceView view, int index)
		{
			if (view == null || view.DeviceAt(index) == 0 || SlotOf(view.DeviceAt(index)) >= 0)
				return false;
			int twin = ProvenTwin(view, index);
			return twin < 0 || SlotOf(view.DeviceAt(twin)) < 0;
		}

		/// <summary>
		/// The controller at <paramref name="index"/> asks for a slot (A or LB + RB on it): the lowest free one (<paramref name="goneOnly"/>: only a
		/// slot whose controller is gone, the rule outside the Controllers screen and the select screen). Refused when the entry is proven to be
		/// the copy of a controller that already holds a slot (<see cref="ProvenTwin"/>). The first act puts the slots in charge. A controller whose
		/// own slot waits for it takes that one. <paramref name="skip"/>: slots (bits) it does not take.
		/// </summary>
		public JoinResult TryJoin(int index, IPadDeviceView view, bool goneOnly = false, int skip = 0)
		{
			if (view == null || (uint)index >= PadDeviceTracker.Slots)
				return JoinResult.NoDevice;
			long d = view.DeviceAt(index);
			if (d == 0)
				return JoinResult.NoDevice;
			if (SlotOf(d) >= 0)
				return JoinResult.AlreadyIn;
			int twin = ProvenTwin(view, index);
			if (twin >= 0 && SlotOf(view.DeviceAt(twin)) >= 0) // copy-refused
			{
				Events.Add(new SlotEvent(EventKind.Copy, SlotOf(view.DeviceAt(twin)), index, d));
				return JoinResult.Copy;
			}
			int slot = ReturningSlot(view, index);
			long player = 0;
			if (slot >= 0 && (skip & (1 << slot)) == 0)
				player = _player[slot]; // same-player
			else
				slot = LowestFree(view, goneOnly, skip);
			if (slot < 0)
				return JoinResult.Full;
			Set(slot, d, player);
			MakeExplicit();
			Version++;
			Events.Add(new SlotEvent(EventKind.Joined, slot, index, d));
			return JoinResult.Joined;
		}

		/// <summary>
		/// The select screen's join. <see cref="TryJoin"/> with what only that screen knows: <paramref name="cpuDoors"/> (bits), the doors that are
		/// CPUs, and <paramref name="hands"/>, the controller index of each HUMAN door's hand (-1: none).
		///  - A slot under a CPU door is not given: its door would not open. A controller whose own slot is under one moves to the lowest free one.
		///  - P1's empty slot is only given to the controller P1 had there: P1 plays with the keyboard, and a friend is not his second hand. A slot whose own controller is back is not given to another one.
		///  - The join that puts the slots in charge first writes down who already plays (the automatic ports), so it takes nobody's place.
		/// <paramref name="slot"/>: the slot the controller holds after it (for a copy, the slot of its twin), or -1.
		/// </summary>
		public JoinResult TryJoinDoor(int index, IPadDeviceView view, int cpuDoors, int[] hands, out int slot)
		{
			slot = -1;
			if (view == null || (uint)index >= PadDeviceTracker.Slots || view.DeviceAt(index) == 0)
				return JoinResult.NoDevice;
			long d = view.DeviceAt(index);
			Memory before = Explicit ? null : Save();
			if (before != null && hands != null)
				Adopt(view, hands); // css-adopt
			int skip = cpuDoors; // css-cpu-door
			if (_device[0] == 0 && (before != null || _sights[0].Device != d))
				skip |= 1; // css-keyboard-p1
			for (int k = 0; k < PadDeviceTracker.Slots; k++)
			{
				int back = k == index ? -1 : ReturningSlot(view, k);
				if (back >= 0)
					skip |= 1 << back; // css-reserved
			}
			JoinResult r;
			int held = SlotOf(d);
			if (held > 0 && (cpuDoors & (1 << held)) != 0)
			{
				int to = LowestFree(view, skip: skip);
				r = to < 0 ? JoinResult.Full : JoinResult.Joined;
				if (to >= 0)
				{
					Set(held, 0);
					Set(to, d);
					MakeExplicit();
					Version++;
					Events.Add(new SlotEvent(EventKind.Joined, to, index, d));
				}
			}
			else
				r = TryJoin(index, view, skip: skip);
			if (r != JoinResult.Joined && before != null)
				PutBack(before);   // refused: nobody is in charge yet
			slot = SlotOf(r == JoinResult.Copy ? view.DeviceAt(ProvenTwin(view, index)) : d);
			return r;
		}

		/// <summary>The slots of the players the automatic ports already have. P1's own controller that is gone keeps its slot waiting.</summary>
		private void Adopt(IPadDeviceView view, int[] hands)
		{
			for (int s = 0; s < Count; s++)
			{
				int k = s < hands.Length ? hands[s] : -1;
				if (k >= 0)
					Set(s, view.DeviceAt(k));
				else if (s > 0 || IndexOf(view, _device[0]) >= 0)
				{
					Set(s, 0);
					_sights[s] = default;   // the default of a P1 who plays with the keyboard was never his
				}
			}
		}

		/// <summary>The slots at one moment (<see cref="Save"/>). Opaque.</summary>
		public sealed class Memory
		{
			internal readonly long[] Device = new long[Count], Player = new long[Count];
			internal readonly Sight[] Sights = new Sight[Count];
			internal Sight Home;
			internal bool P1Auto, Explicit;
			internal long Version;
		}

		/// <summary>A copy of the slots, for a select screen that may be cancelled (MeleeMatchSetup.Capture).</summary>
		public Memory Save()
		{
			var m = new Memory { Home = _home, P1Auto = P1Auto, Explicit = Explicit, Version = Version };
			Array.Copy(_device, m.Device, Count);
			Array.Copy(_player, m.Player, Count);
			Array.Copy(_sights, m.Sights, Count);
			return m;
		}

		/// <summary>
		/// The select screen was cancelled: the slots are as they were at <see cref="Save"/> (its joins, moves and splits undone). Not when the
		/// player set them on the Controllers screen since (<see cref="Settle"/>): that is a choice of its own and stays. True: they are as saved.
		/// </summary>
		public bool Load(Memory m)
		{
			if (m == null || _settled > m.Version)
				return false;
			if (Version != m.Version)
				PutBack(m);
			return true;
		}

		private void PutBack(Memory m)
		{
			for (int s = 0; s < Count; s++)
			{
				Set(s, m.Device[s], m.Player[s]);
				if (_sights[s].Device != _device[s])
					_sights[s] = m.Sights[s];
			}
			if (_home.Device != m.Home.Device)
				_home = m.Home;
			P1Auto = m.P1Auto;
			Explicit = m.Explicit;
			Version++;
		}

		/// <summary>The Controllers screen changed the slots: a cancelled select screen does not undo it.</summary>
		public void Settle() => _settled = Version; // slots-settle

		/// <summary>The player's first act: the slots are in charge, and P1 keeps its own device from now on (Sol S3).</summary>
		private void MakeExplicit()
		{
			Explicit = true;
			P1Auto = false; // explicit-p1
		}

		/// <summary>P1's hand on a card's X: that player leaves (P1 too: the slot is then free, and P1 keeps the keyboard and the mouse).</summary>
		public bool Remove(int slot)
		{
			if ((uint)slot >= Count || _device[slot] == 0)
				return false;
			long d = _device[slot];
			Set(slot, 0);
			MakeExplicit(); // remove-p1
			Version++;
			Events.Add(new SlotEvent(EventKind.Removed, slot, -1, d));
			return true;
		}

		/// <summary>
		/// The select screen gave a port a controller (the shared-P1 split, a join there): the slot follows, the device leaves any other slot.
		/// Only while the slots are in charge (MeleeMatchSetup tells it then). A device of 0 empties the slot.
		/// </summary>
		public void Put(int slot, long device)
		{
			if ((uint)slot >= Count)
				return;
			if (_device[slot] == device)
				return;
			if (device != 0)
				for (int s = 0; s < Count; s++)
					if (s != slot && _device[s] == device)
					{
						Set(s, 0);
						if (s == 0)
							P1Auto = false;   // P1's controller given away (the split): P1 plays with the keyboard
					}
			Set(slot, device);
			if (slot == 0 && device == 0)
				P1Auto = false;
			Version++;
		}

		/// <summary>Forget everything (tests; a new session starts this way).</summary>
		public void Reset()
		{
			Array.Clear(_device);
			Array.Clear(_player);
			Array.Clear(_sights);
			_home = default;
			P1Auto = true;
			Explicit = false;
			Version++;
			Events.Clear();
		}

		/// <summary>A trigger pulled this far counts as held for <see cref="HoldsPair"/>.</summary>
		public const float PairTrigger = 0.6f;

		/// <summary>
		/// The controller holds LB and RB together (Nintendo's L + R on a Switch pad), or both triggers (a GameCube controller has no LB: its
		/// L and R are the triggers). With a saved mapping: its two shields, or the controller's own LB and RB, which the mapping does not have.
		/// </summary>
		public static bool HoldsPair(in GamepadSample s) => HoldsPairIn(s) || s.Physical.Known && HoldsPairIn(s.Unmapped());

		private static bool HoldsPairIn(in GamepadSample s)
			=> s.Connected && ((s.Buttons & Pair) == Pair || s.LeftTrigger >= PairTrigger && s.RightTrigger >= PairTrigger
				|| s.LeftTriggerSwitch && s.RightTriggerSwitch); // pair-triggers

		public override string ToString()
		{
			var parts = new string[Count];
			for (int s = 0; s < Count; s++)
				parts[s] = $"P{s + 1}:{(_device[s] == 0 ? "-" : "#" + _device[s])}";
			return string.Join(" ", parts) + (Explicit ? " explicit" : "") + (P1Auto ? " p1auto" : "");
		}
	}

	/// <summary>
	/// One press, one player (astra-m2). A controller Windows shows twice, by itself and through Steam Input, presses on both entries at once.
	/// With two controllers of one model nothing proves which entry is whose (<see cref="ControllerSlots.ProvenTwin"/>), so the press tells:
	/// an entry that asks to join within <see cref="Frames"/> frames of a press on an entry of the other kind (native / Steam's) and the same
	/// model is that controller again, and asks nothing. The kind its players already use is taken first, else the native one, at once unless
	/// the other kind plays too; the rest wait those frames for the other's press, and join when it does not come: a refusal is of one press,
	/// never of a controller. Entries of one kind are always different controllers. An entry whose model has no other kind, or whose twin is
	/// proven, is not looked at here. Pure, allocates nothing.
	/// </summary>
	public sealed class JoinEcho
	{
		public const int Frames = 6;

		private const int Never = 1 << 20;
		private readonly long[] _device = new long[PadDeviceTracker.Slots];
		private readonly int[] _since = new int[PadDeviceTracker.Slots];
		private readonly int[] _waited = new int[PadDeviceTracker.Slots];

		public JoinEcho() => Reset();

		public void Reset()
		{
			Array.Fill(_since, Never);
			Array.Fill(_waited, -1);
		}

		/// <summary>
		/// One frame, bits by index: the entries with a new press (<paramref name="edges"/>: A, Start or LB + RB, players' too), the ones that ask
		/// to join with it (<paramref name="asks"/>) and the ones that play (<paramref name="seated"/>). Returns the requests to answer now.
		/// </summary>
		public int Step(IPadDeviceView view, int edges, int asks, int seated)
		{
			int go = 0;
			for (int i = 0; i < _device.Length; i++)
			{
				long d = view?.DeviceAt(i) ?? 0;
				if (d != _device[i])
				{
					_device[i] = d;
					_since[i] = Never;
					_waited[i] = -1;
				}
				_since[i] = (edges & (1 << i)) != 0 ? 0 : Math.Min(_since[i] + 1, Never);
				if (_waited[i] >= 0)
					_waited[i] = (seated & (1 << i)) != 0 ? -1 : _waited[i] + 1;
				else if (d != 0 && (asks & (1 << i)) != 0)
					_waited[i] = 0;
			}
			for (int i = 0; i < _device.Length; i++)
				if (_waited[i] >= 0 && Answer(view, i, seated) is bool joins)
				{
					_waited[i] = -1;
					if (joins)
						go |= 1 << i;
				}
			return go;
		}

		/// <summary>Joins (true), is another entry's press (false), or waits (null).</summary>
		private bool? Answer(IPadDeviceView view, int index, int seated)
		{
			PadIdentity me = view.IdentityAt(index);
			if (!me.Known || ControllerSlots.ProvenTwin(view, index) >= 0)
				return true;
			bool others = false, othersPlay = false, minePlay = false, pressed = false, playerPressed = false;
			for (int i = 0; i < _device.Length; i++)
			{
				if (i == index || _device[i] == 0)
					continue;
				PadIdentity id = view.IdentityAt(i);
				if (!id.Known || id.RealVendorId != me.RealVendorId || id.RealProductId != me.RealProductId)
					continue;
				bool plays = (seated & (1 << i)) != 0;
				if (id.IsSteamVirtual == me.IsSteamVirtual)
				{
					minePlay |= plays;
					continue;
				}
				bool now = _since[i] <= _waited[index] + Frames;
				others = true;
				othersPlay |= plays;
				pressed |= now;
				playerPressed |= now && plays;
			}
			if (!others)
				return true;
			bool first = me.IsSteamVirtual ? minePlay && !othersPlay : !othersPlay || minePlay;
			if (first ? playerPressed : pressed) // join-echo
				return false;
			return first && !othersPlay || _waited[index] >= Frames ? true : null; // join-echo-wait
		}
	}

	/// <summary>
	/// The highlight of a Controllers card (the user's rule: a player's card lights up and grows a little only WHILE that player's controller
	/// shows a button or a movement). <see cref="ShowsInput"/> is the input. Round 2 (Sol S7): no hold; the first frame without input it is
	/// already dimmer, and it is off after <see cref="FadeFrames"/> frames (a three-frame fade, ~50 ms, so it does not flicker). A stick's drift
	/// (under <see cref="StickActive"/>) and a trigger's rest are not input. Pure.
	/// </summary>
	public sealed class SlotGlow
	{
		public const int FadeFrames = 3;
		public const float StickActive = 0.3f, TriggerActive = 0.25f;

		/// <summary>How much bigger a fully lit card is (7 %).</summary>
		public const float Grow = 0.07f;

		private const int Never = 1 << 20;
		private readonly int[] _since = { Never, Never, Never, Never };

		/// <summary>A button held, a stick out of its drift or a trigger pulled.</summary>
		public static bool ShowsInput(in GamepadSample s)
			=> s.Connected && (s.Buttons != GamepadButtons.None // glow-buttons
				|| Math.Abs(s.LeftX) >= StickActive || Math.Abs(s.LeftY) >= StickActive || Math.Abs(s.RightX) >= StickActive || Math.Abs(s.RightY) >= StickActive
				|| s.LeftTrigger >= TriggerActive || s.RightTrigger >= TriggerActive);

		/// <summary>One frame of slot <paramref name="slot"/>: <paramref name="input"/> says its controller shows input now.</summary>
		public void Step(int slot, bool input)
		{
			if ((uint)slot >= ControllerSlots.Count)
				return;
			_since[slot] = input ? 0 : Math.Min(_since[slot] + 1, Never);
		}

		/// <summary>0 (at rest) .. 1 (lit: input this frame).</summary>
		public float Level(int slot)
		{
			if ((uint)slot >= ControllerSlots.Count)
				return 0f;
			int since = _since[slot];
			if (since == 0) // glow-now
				return 1f;
			if (since > FadeFrames) // glow-off
				return 0f;
			return 1f - since / (float)(FadeFrames + 1);
		}

		/// <summary>The card's size factor: 1 at rest, 1 + <see cref="Grow"/> lit.</summary>
		public float Scale(int slot) => 1f + Grow * Level(slot);

		public void Clear(int slot)
		{
			if ((uint)slot < ControllerSlots.Count)
				_since[slot] = Never;
		}
	}
}
