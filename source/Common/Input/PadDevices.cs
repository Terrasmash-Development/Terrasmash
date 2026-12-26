// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;

namespace MeleeTerraria.Common.Input
{
	/// <summary>
	/// terrarian-p1 (Astra review 5, R5-1): the generation of the controller list. It changes whenever the list may have changed: the
	/// reader switched (XInput, FNA, none), the set of connected indices changed, or the list went unobserved (a read without the focus, a
	/// read that failed, more than <see cref="UnobservedGapMs"/> between two reads). Since round 7 it is the STRICT rule for a controller
	/// whose identity is unknown (PadDeviceTracker): such a controller stays the same device only while the generation does not change.
	/// Terraria-free and FNA-free.
	/// </summary>
	public sealed class DeviceListWatch
	{
		public const long UnobservedGapMs = 1000;

		public long Generation { get; private set; } = 1;

		private GamepadRoute _route;
		private int _mask;
		private bool _seen, _missed;
		private long _lastMs;

		/// <summary>A read in which the controllers could not be seen (no focus, a failed read). The next read starts a new generation.</summary>
		public void Missed() => _missed = true;

		/// <summary>One read of the controllers: the reader and the connected indices. Returns the generation.</summary>
		public long Observe(GamepadRoute route, int mask, long nowMs)
		{
			bool changed = !_seen
				|| _missed // tp1-gen-missed
				|| route != _route // tp1-gen-route
				|| mask != _mask // tp1-gen-mask
				|| nowMs - _lastMs > UnobservedGapMs || nowMs < _lastMs; // tp1-gen-gap
			if (changed)
				Generation++;
			_seen = true;
			_missed = false;
			_route = route;
			_mask = mask;
			_lastMs = nowMs;
			return Generation;
		}

		/// <summary>Forget everything (tests, unload). The next read starts a new generation.</summary>
		public void Forget()
		{
			Generation++;
			_seen = false;
			_missed = false;
		}
	}

	/// <summary>Which physical device sits on each controller index (0: none), and what the system says it is.</summary>
	public interface IPadDeviceView
	{
		long DeviceAt(int index);

		PadIdentity IdentityAt(int index);
	}

	/// <summary>
	/// terrarian-p1 rounds 7 and 8 (Astra reviews 6 and 7; the user's decision: a controller is its REAL device). Gives every controller a
	/// device number that stays the same while it is the same device, so a player keeps his controller by device, not by index.
	///
	/// Every connected controller's identity is ASKED AT EVERY READ (round 8, R7-1): no stretch of time is assumed too short for a
	/// controller to be replaced. A device keeps its number while its index stays connected and:
	///  - its identity is known and the same as before (<see cref="PadIdentity.SameAs"/>), between two consecutive reads or after a break
	///    (the window without the focus, a stall, a failed read, the reader's wait). Alt-tab and stalls keep it when the same controller is
	///    still there; another identity is another device (R6-2).
	///  - asking failed this read and there was no break: nothing shows a change, so it is kept and asked again at the next read. After a
	///    break a failed answer proves nothing, so the device is not kept.
	///  - its identity is unknown: only while the controller list does not change (<see cref="DeviceListWatch"/>), the STRICT rule.
	/// A switch of reader (XInput / FNA number the controllers their own way) moves a known device to its new index only when its real
	/// controller is the only one of its kind before and after (R6-1).
	///
	/// Steam Input's copy of a controller (Steam shows a second XInput pad repeating a real one) is NOT merged here (R7-3: the same model
	/// does not prove the same controller). PadLinks recognises it from what it does (it repeats a taken controller button for button).
	/// LIMIT: an identity names a model (plus Steam's slot and handle for a virtual pad), so a native controller replaced by another of
	/// the very same model, unseen between two reads, keeps its number. Terraria-free and FNA-free.
	/// </summary>
	public sealed class PadDeviceTracker : IPadDeviceView
	{
		/// <summary>
		/// Every controller index the mod knows. Dual reader (R8-1): 0..3 are the primary list (XInput's users, or SDL's controllers when XInput
		/// has none), 4..7 SDL's own devices beside XInput's list (<see cref="PrimaryPads"/>).
		/// </summary>
		public const int Slots = 8;

		/// <summary>The primary list: indices 0..3.</summary>
		public const int PrimaryPads = 4;

		/// <summary>Reads further apart than this are a break: a failed identity is then no reason to keep a device.</summary>
		public const long ContinuityGapMs = 250;

		/// <summary>
		/// Round 2 (Sol S3): a device with a hard key that left the inventory is HELD for this long, and the same key coming back re-attaches it. An
		/// SDL instance id is never reused, so a key that comes back is the very same connection: a read in which SDL could not be asked (a failed
		/// bridge call hides the pad for a while, it did not leave) must not turn the pad into a new device and orphan its slot. A real unplug never
		/// matches (a replugged pad is a new instance); the bound only keeps the table small.
		/// </summary>
		public const long HoldMs = 10000;

		private readonly DeviceListWatch _list = new();
		private readonly long[] _id = new long[Slots];
		private readonly PadIdentity[] _ident = new PadIdentity[Slots];
		private readonly long[] _listGeneration = new long[Slots];
		private readonly long[] _key = new long[Slots];
		private readonly Dictionary<long, long> _held = new();   // hard key -> device number of a keyed device that left the inventory
		private readonly Dictionary<long, long> _heldSince = new();
		private readonly HashSet<long> _bornPrimary = new();   // devices whose first read was on the primary list (0..3)
		private readonly List<long> _scratchKeys = new();
		private readonly Predicate<long> _gone;   // made once: a read allocates nothing
		private readonly PadIdentity[] _nowIdent = new PadIdentity[Slots];
		private readonly long[] _nowId = new long[Slots], _nowKey = new long[Slots];
		private readonly HashSet<long> _used = new();
		private GamepadRoute _route;
		private int _mask;
		private bool _seen, _missed;
		private long _lastMs, _next = 1;

		public PadDeviceTracker() => _gone = d => Array.IndexOf(_id, d) < 0 && !_held.ContainsValue(d);

		public long DeviceAt(int index) => index >= 0 && index < Slots ? _id[index] : 0;

		/// <summary>The identity of the controller at <paramref name="index"/> (unknown when none).</summary>
		public PadIdentity IdentityAt(int index) => DeviceAt(index) != 0 ? _ident[index] : PadIdentity.Unknown();

		/// <summary>
		/// The device's first read was on the primary list (indices 0..3), not beside it: SDL's pad that appeared while XInput had no controller.
		/// Round 2 (Sol S1): that history, not its index now, is what lets the old single-path rules publish an SDL pad nobody assigned.
		/// </summary>
		public bool BornInPrimary(long device) => device != 0 && _bornPrimary.Contains(device);

		/// <summary>The device was used (a button, a stick or a trigger past half) since it got its number.</summary>
		public bool Used(long device) => device != 0 && _used.Contains(device);

		/// <summary>A read in which the controllers could not be seen. The next read is after a break.</summary>
		public void Missed()
		{
			_missed = true;
			_list.Missed();
		}

		/// <summary>Forget everything (tests, a new world). Numbers are never reused.</summary>
		public void Forget()
		{
			Array.Clear(_id);
			Array.Clear(_ident);
			Array.Clear(_listGeneration);
			Array.Clear(_key);
			_held.Clear();
			_heldSince.Clear();
			_bornPrimary.Clear();
			_used.Clear();
			_seen = _missed = false;
			_mask = 0;
			_list.Forget();
		}

		/// <summary>A button, or a stick or trigger past half: somebody is holding this controller.</summary>
		public static bool UsedSample(in GamepadSample s) => Used(s) || s.Physical.Known && Used(s.Unmapped());

		private static bool Used(in GamepadSample s)
			=> s.Connected && (s.Buttons != GamepadButtons.None || s.LeftTriggerSwitch || s.RightTriggerSwitch
				|| Math.Abs(s.LeftX) >= 0.5f || Math.Abs(s.LeftY) >= 0.5f || Math.Abs(s.RightX) >= 0.5f
				|| Math.Abs(s.RightY) >= 0.5f || s.LeftTrigger >= 0.5f || s.RightTrigger >= 0.5f);

		private static PadIdentity Ask(IPadIdentifier identifier, GamepadRoute route, int index)
			=> identifier != null ? identifier.Identify(index >= PrimaryPads ? GamepadRoute.Fna : route, index) : PadIdentity.Unknown(); // the extras are SDL's

		/// <summary>
		/// One read of the controllers: the reader, the connected indices, the samples and who tells their identities. <paramref name="keys"/>
		/// (optional, one per index): a HARD key for the device on that index, 0 for none: SDL's instance id + 1, unique for the life of the
		/// process, so it names one connection. A device with a key is the device that had the same key on the last read, wherever that was
		/// (a switch of reader moves SDL's controllers between the primary list and indices 4..7), after any break, whatever it answers; a key
		/// never seen before is a new device, never matched by its model. Devices without a key follow the identity rules below.
		/// </summary>
		public void Observe(GamepadRoute route, int mask, GamepadSample[] pads, long nowMs, IPadIdentifier identifier, long[] keys = null)
		{
			long generation = _list.Observe(route, mask, nowMs);
			bool brk = !_seen || _missed || nowMs - _lastMs > ContinuityGapMs || nowMs < _lastMs; // tp1-break
			bool switched = _seen && route != _route;
			PadIdentity[] ident = _nowIdent;
			long[] id = _nowId, key = _nowKey;   // scratch tables, cleared each read: a read allocates nothing
			Array.Clear(ident);
			Array.Clear(id);
			Array.Clear(key);
			for (int i = 0; i < Slots; i++)
			{
				if ((mask & (1 << i)) == 0)
					continue;
				long hard = keys != null && i < keys.Length ? keys[i] : 0;
				if (hard != 0)
				{
					key[i] = hard;
					ident[i] = Ask(identifier, route, i);
					if (_seen)
						for (int q = 0; q < Slots; q++)
							if ((_mask & (1 << q)) != 0 && _id[q] != 0 && _key[q] == hard) // dr-key
							{
								id[i] = _id[q];
								break;
							}
					if (id[i] == 0 && _held.TryGetValue(hard, out long heldDevice)) // dr-hold
					{
						id[i] = heldDevice;   // the same instance came back after a read in which it could not be seen
						_held.Remove(hard);
						_heldSince.Remove(hard);
					}
					continue;   // a hard key decides; the rules below are for devices that have none
				}
				bool wasHere = _seen && !switched && (_mask & (1 << i)) != 0 && _id[i] != 0;
				PadIdentity before = wasHere ? _ident[i] : PadIdentity.Unknown();
				PadIdentity now = Ask(identifier, route, i); // tp1-ask-always
				ident[i] = now;
				if (!wasHere)
					continue;
				if (before.Known)
				{
					if (now.Known)
					{
						if (now.SameAs(before)) // tp1-same-device
							id[i] = _id[i];
					}
					else if (!brk) // tp1-unverified
					{
						ident[i] = before;   // no answer this read, and the controller never left: nothing shows a change; asked again next read
						id[i] = _id[i];
					}
				}
				else if (!brk && generation == _listGeneration[i]) // tp1-unknown-strict
					id[i] = _id[i];   // identity unknown (or just learned): kept only while the controller list does not change
			}

			// A switch of reader: a known device moves to its new index when its real controller is the only one of its kind on both sides.
			if (switched)
			{
				for (int r = 0; r < Slots; r++)
				{
					if ((mask & (1 << r)) == 0 || id[r] != 0 || key[r] != 0 || !ident[r].Known)
						continue;
					string kind = ident[r].RealKey;
					int kindNow = 0, kindBefore = 0;
					long previous = 0;
					for (int q = 0; q < Slots; q++)
					{
						if ((mask & (1 << q)) != 0 && ident[q].Known && ident[q].RealKey == kind)
							kindNow++;
						if ((_mask & (1 << q)) != 0 && _id[q] != 0 && _ident[q].Known && _ident[q].RealKey == kind)
						{
							kindBefore++;
							previous = _id[q];
						}
					}
					if (kindNow == 1 && kindBefore == 1) // tp1-rekey
					{
						if (Array.IndexOf(id, previous) < 0)   // dr-rekey-claim: a device a hard key already claimed is not taken again
							id[r] = previous;
					}
				}
			}

			// a device that carries on a device which had a key keeps that key even in a read that has none (SDL could not be asked, the device is
			// the same): the key coming back finds it (Sol S3)
			if (_seen)
				for (int i = 0; i < Slots; i++)
					if ((mask & (1 << i)) != 0 && key[i] == 0 && id[i] != 0)
						for (int q = 0; q < Slots; q++)
							if ((_mask & (1 << q)) != 0 && _id[q] == id[i])
							{
								key[i] = _key[q]; // dr-carry-key
								break;
							}

			for (int r = 0; r < Slots; r++)
				if ((mask & (1 << r)) != 0 && id[r] == 0)
				{
					id[r] = _next++;
					if (r < PrimaryPads)
						_bornPrimary.Add(id[r]);
				}

			// a keyed device that is not in this read is held, not forgotten
			for (int q = 0; q < Slots; q++)
			{
				long k = _key[q];
				if (_seen && (_mask & (1 << q)) != 0 && _id[q] != 0 && k != 0 && Array.IndexOf(key, k) < 0 && !_held.ContainsKey(k))
				{
					_held[k] = _id[q];
					_heldSince[k] = nowMs;
				}
			}
			if (_held.Count > 0)
			{
				_scratchKeys.Clear();
				foreach (var kv in _heldSince)
					if (nowMs < kv.Value || nowMs - kv.Value > HoldMs)
						_scratchKeys.Add(kv.Key);
				foreach (long k in _scratchKeys)
				{
					_held.Remove(k);
					_heldSince.Remove(k);
				}
			}

			for (int j = 0; j < Slots; j++)
			{
				_id[j] = (mask & (1 << j)) != 0 ? id[j] : 0;
				_key[j] = _id[j] != 0 ? key[j] : 0;
				_ident[j] = _id[j] != 0 ? ident[j] : PadIdentity.Unknown();
				_listGeneration[j] = generation;
				if (_id[j] != 0 && pads != null && j < pads.Length && UsedSample(pads[j]))
					_used.Add(_id[j]);
			}
			_used.RemoveWhere(_gone);
			if (_bornPrimary.Count > 0)
				_bornPrimary.RemoveWhere(_gone);
			_route = route;
			_mask = mask;
			_seen = true;
			_missed = false;
			_lastMs = nowMs;
		}
	}
}
