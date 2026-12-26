// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;

namespace MeleeTerraria.Common.Input
{
	/// <summary>Which API the four controllers were read through this tick.</summary>
	public enum GamepadRoute
	{
		/// <summary>No controller connected on either route.</summary>
		None,
		/// <summary>XInputGetState, user indices 0..3 (the preferred route).</summary>
		XInput,
		/// <summary>FNA's GamePad.GetState(i, GamePadDeadZone.None), SDL order (when XInput sees no controller).</summary>
		Fna,
	}

	/// <summary>How a controller reached the mod.</summary>
	public enum PadOrigin : byte
	{
		Unknown,
		/// <summary>A controller XInput reports itself (its own vendor and product ids).</summary>
		XInput,
		/// <summary>Steam Input's virtual Xbox pad (28DE:11FF), standing for a real controller Steam holds (its slot in SteamVirtualGamepadInfo).</summary>
		SteamVirtual,
		/// <summary>A controller FNA (SDL) opened, with SDL's ids (GamePad.GetGUIDEXT).</summary>
		Fna,
	}

	/// <summary>
	/// The identity of one controller: which REAL device it is, as far as the system says. This is a shared component: terrarian-p1
	/// round 7 keeps a player's controller by it, and a later task reads <see cref="IsNintendo"/> and <see cref="IsSteamVirtual"/> for
	/// the button positions. Terraria-free and FNA-free.
	///  - XInput: xinput1_4's XInputGetCapabilitiesEx (ordinal 108) gives the vendor and product ids, the way SDL reads them.
	///  - Steam Input shows the controllers it handles as virtual Xbox pads, 28DE:11FF. XInputGetCapabilitiesEx also gives such a pad's
	///    Steam slot, and Steam's file SteamVirtualGamepadInfo names the real controller of each slot (ids, type, Steam's handle).
	///  - FNA: GamePad.GetGUIDEXT, SDL's ids as 8 hex digits ("xinput" when SDL has none).
	/// Without those ids the identity is unknown (<see cref="Known"/> false), and whoever relies on it falls back to its strict rule.
	/// An identity names a MODEL (vendor and product), plus Steam's slot and handle for a virtual pad. Two identical controllers are told
	/// apart only by watching them (PadDeviceTracker), never by their identity alone.
	/// </summary>
	public readonly struct PadIdentity
	{
		public readonly PadOrigin Origin;

		/// <summary>The ids the API reports (Steam's virtual pad: 28DE:11FF).</summary>
		public readonly ushort VendorId, ProductId;

		/// <summary>Steam's slot of a virtual pad (-1 otherwise).</summary>
		public readonly int SteamSlot;

		/// <summary>Steam's handle of the real controller behind a virtual pad (0 when not given).</summary>
		public readonly ulong SteamHandle;

		/// <summary>The real controller's ids: the reported ones, or for Steam's virtual pad the ones its slot's entry names.</summary>
		public readonly ushort RealVendorId, RealProductId;

		/// <summary>Steam's controller type of a virtual pad (SDL's names: xbox360, xboxone, ps4, ps5, switchpro, joyconleft, ...), or null.</summary>
		public readonly string SteamType;

		/// <summary>
		/// SDL says the controller has no analog stick (FNA's GamePad.GetCapabilities). With a Joy-Con's ids (057E:2006/2007) that is one
		/// of Nintendo Switch Online's NES or Famicom (HVC) controllers, which report a Joy-Con's ids and which SDL always delivers by letters.
		/// </summary>
		public readonly bool NoSticks;

		public PadIdentity(PadOrigin origin, ushort vendorId, ushort productId, int steamSlot, ulong steamHandle, ushort realVendorId, ushort realProductId,
			string steamType, bool noSticks = false)
		{
			NoSticks = noSticks;
			Origin = origin;
			VendorId = vendorId;
			ProductId = productId;
			SteamSlot = steamSlot;
			SteamHandle = steamHandle;
			RealVendorId = realVendorId;
			RealProductId = realProductId;
			SteamType = steamType;
		}

		public static PadIdentity Unknown(PadOrigin origin = PadOrigin.Unknown) => new(origin, 0, 0, -1, 0, 0, 0, null);

		public const ushort SteamVendor = 0x28DE, SteamVirtualProduct = 0x11FF;

		/// <summary>The real controller's ids are known: both of them (a vendor or a product of 0 is no identity: Astra review 7, R7-4).</summary>
		public bool Known => RealVendorId != 0 && RealProductId != 0; // tp1-known

		public bool IsSteamVirtual => Origin == PadOrigin.SteamVirtual;

		/// <summary>"vvvv:pppp" of the real controller (null when unknown).</summary>
		public string RealKey => Known ? RealVendorId.ToString("x4") + ":" + RealProductId.ToString("x4") : null;

		/// <summary>
		/// A Nintendo Switch family controller: Nintendo's own (057E), a licensed Switch pad SDL 2.28 lists (Hori, PDP, PowerA), or a Steam
		/// virtual pad whose type is switchpro or a Joy-Con.
		/// </summary>
		public bool IsNintendo => Known && (RealVendorId == 0x057E || IsLicensedSwitch(RealVendorId, RealProductId))
			|| SteamType != null && (SteamType.StartsWith("switch", StringComparison.OrdinalIgnoreCase) || SteamType.StartsWith("joycon", StringComparison.OrdinalIgnoreCase));

		/// <summary>A GameCube controller or adapter (Nintendo's 0337 and 2073, Mayflash, the PDP and PowerA GameCube-style pads).</summary>
		public bool IsGameCube => Known && (RealVendorId == 0x057E && (RealProductId == 0x0337 || RealProductId == 0x2073)
			|| RealVendorId == 0x0079 && (RealProductId == 0x1843 || RealProductId == 0x1844 || RealProductId == 0x1846)
			|| RealVendorId == 0x0E6F && RealProductId == 0x0185 || RealVendorId == 0x20D6 && RealProductId == 0xA711);

		private static bool IsLicensedSwitch(ushort vid, ushort pid)
			=> vid == 0x0F0D && (pid == 0x00C1 || pid == 0x0092 || pid == 0x00AA)
			   || vid == 0x0E6F && (pid == 0x0180 || pid == 0x0181 || pid == 0x0184 || pid == 0x0185 || pid == 0x0187 || pid == 0x0188)
			   || vid == 0x20D6 && pid >= 0xA711 && pid <= 0xA716;

		/// <summary>The same identity: both known, the same API view (origin, ids, Steam's slot and handle) and the same real controller.</summary>
		public bool SameAs(in PadIdentity o) => Known && o.Known && SameIds(o); // tp1-same-identity

		private bool SameIds(in PadIdentity o)
			=> Origin == o.Origin && VendorId == o.VendorId && ProductId == o.ProductId && SteamSlot == o.SteamSlot && SteamHandle == o.SteamHandle
			   && RealVendorId == o.RealVendorId && RealProductId == o.RealProductId && NoSticks == o.NoSticks;

		/// <summary>
		/// What XInputGetCapabilitiesEx says of one user index. Steam's virtual pad takes its real controller from its slot's entry
		/// (<paramref name="steamSlots"/>: SteamVirtualGamepadInfo); without an entry its real controller is unknown. A wireless pad with
		/// product 0 is Microsoft's wireless 360 receiver (045E:028E), as SDL reads it.
		/// </summary>
		public static PadIdentity FromXInput(ushort vendorId, ushort productId, uint unk2, ushort flags, IReadOnlyDictionary<int, SteamPadInfo> steamSlots)
		{
			if (productId == 0 && (flags & XInputNative.CapsWireless) != 0)
			{
				vendorId = 0x045E;
				productId = 0x028E;
			}
			if (vendorId == SteamVendor && productId == SteamVirtualProduct)
			{
				int slot = (int)unk2;
				if (steamSlots != null && steamSlots.TryGetValue(slot, out SteamPadInfo real) && (real.VendorId != 0 || real.ProductId != 0)) // tp1-steam-real
					return new PadIdentity(PadOrigin.SteamVirtual, vendorId, productId, slot, real.Handle, real.VendorId, real.ProductId, real.Type);
				return new PadIdentity(PadOrigin.SteamVirtual, vendorId, productId, slot, 0, 0, 0, null);
			}
			return new PadIdentity(PadOrigin.XInput, vendorId, productId, -1, 0, vendorId, productId, null);
		}

		/// <summary>
		/// FNA's GamePad.GetGUIDEXT: 8 hex digits, vendor and product little-endian ("c82d0631" = 2DC8:3106); "xinput", empty or anything
		/// else: unknown. Steam's virtual pad seen through SDL has no slot here, so its real controller is unknown.
		/// </summary>
		public static PadIdentity FromFnaGuid(string guidExt, bool noSticks = false)
		{
			if (guidExt == null || guidExt.Length != 8 || !uint.TryParse(guidExt, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint raw))
				return Unknown(PadOrigin.Fna);
			ushort vid = (ushort)(((raw >> 24) & 0xFF) | (((raw >> 16) & 0xFF) << 8));
			ushort pid = (ushort)(((raw >> 8) & 0xFF) | ((raw & 0xFF) << 8));
			if (vid == SteamVendor && pid == SteamVirtualProduct)
				return new PadIdentity(PadOrigin.SteamVirtual, vid, pid, -1, 0, 0, 0, null);
			return new PadIdentity(PadOrigin.Fna, vid, pid, -1, 0, vid, pid, null, noSticks);
		}

		public override string ToString()
		{
			string ids = VendorId.ToString("x4") + ":" + ProductId.ToString("x4");
			return Origin switch
			{
				PadOrigin.SteamVirtual => Known ? $"Steam virtual pad {ids} (Steam slot {SteamSlot}) of {RealKey}{(SteamType != null ? " " + SteamType : "")}"
					: $"Steam virtual pad {ids} (Steam slot {SteamSlot}), real controller unknown",
				PadOrigin.Unknown => "identity unknown",
				_ => Known ? $"{Origin} {ids}{(NoSticks ? ", no stick" : "")}" : $"{Origin}, identity unknown",
			};
		}
	}

	/// <summary>One slot of Steam's SteamVirtualGamepadInfo file: the real controller behind Steam's virtual pad of that slot.</summary>
	public readonly struct SteamPadInfo
	{
		public readonly string Name, Type;
		public readonly ushort VendorId, ProductId;
		public readonly ulong Handle;

		public SteamPadInfo(string name, string type, ushort vendorId, ushort productId, ulong handle)
		{
			Name = name;
			Type = type;
			VendorId = vendorId;
			ProductId = productId;
			Handle = handle;
		}
	}

	/// <summary>
	/// Steam's SteamVirtualGamepadInfo file, read as SDL reads it (SDL_steam_virtual_gamepad.c): blocks "[slot N]" with lines name=,
	/// VID=, PID=, type=, handle= (numbers in decimal or 0x hex). The first block of a slot wins. Round 8 (Astra review 7, R7-4): strict.
	/// A block counts only when it is complete and sound: a well-formed header, a VID and a PID in 1..0xFFFF, a handle that parses.
	/// Any header (a malformed one too) ends the block before it, so the fields under a malformed header belong to nobody. A read made
	/// while Steam writes the file is caught by <see cref="SteamPadFile"/>. Pure.
	/// </summary>
	public static class SteamVirtualPads
	{
		public static Dictionary<int, SteamPadInfo> Parse(string text)
		{
			var slots = new Dictionary<int, SteamPadInfo>();
			if (string.IsNullOrEmpty(text))
				return slots;
			int slot = -1;
			bool sound = false;
			string name = null, type = null;
			ulong vid = 0, pid = 0, handle = 0;
			void Flush()
			{
				if (slot >= 0 && sound && vid >= 1 && vid <= 0xFFFF && pid >= 1 && pid <= 0xFFFF && !slots.ContainsKey(slot)) // tp1-parse-complete
					slots[slot] = new SteamPadInfo(name, type, (ushort)vid, (ushort)pid, handle);
			}
			foreach (string raw in text.Split('\n'))
			{
				string line = raw.Trim();
				if (line.StartsWith("[", StringComparison.Ordinal)) // tp1-parse-header
				{
					Flush();
					slot = -1;
					sound = false;
					name = type = null;
					vid = pid = handle = 0;
					if (line.StartsWith("[slot ", StringComparison.OrdinalIgnoreCase) && line.EndsWith("]", StringComparison.Ordinal)
					    && int.TryParse(line.Substring(6, line.Length - 7).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int n))
					{
						slot = n;
						sound = true;
					}
					continue;
				}
				if (slot < 0)
					continue;
				int eq = line.IndexOf('=');
				if (eq <= 0)
					continue;
				string key = line.Substring(0, eq).Trim(), value = line.Substring(eq + 1).Trim();
				if (key.Equals("name", StringComparison.OrdinalIgnoreCase))
					name = value;
				else if (key.Equals("type", StringComparison.OrdinalIgnoreCase))
					type = value;
				else if (key.Equals("VID", StringComparison.OrdinalIgnoreCase))
					sound &= Number(value, out vid);
				else if (key.Equals("PID", StringComparison.OrdinalIgnoreCase))
					sound &= Number(value, out pid);
				else if (key.Equals("handle", StringComparison.OrdinalIgnoreCase))
					sound &= Number(value, out handle);
			}
			Flush();
			return slots;
		}

		/// <summary>strtoul with base 0: decimal or 0x hex. False for anything else (nothing is guessed from a broken value).</summary>
		private static bool Number(string s, out ulong value)
		{
			if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
				return ulong.TryParse(s.Substring(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value);
			return ulong.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out value);
		}
	}

	/// <summary>
	/// Steam's file as the controllers are read (Astra review 7, R7-2): checked at EVERY read of the controllers. Its stamp (write time
	/// and length) is compared, and the file is read again when the stamp moved, so a change of Steam's controllers is seen at once, also
	/// while a virtual pad stays connected. A read during Steam's write (the stamp moves while reading, or the bytes read are not the
	/// length the stamp gave) and any error give NO slots for that read, never the old ones. The next read tries again. The file
	/// functions are given, so the tests drive this same code.
	/// </summary>
	public sealed class SteamPadFile
	{
		public delegate bool StatFn(out DateTime stamp, out long length);

		private static readonly IReadOnlyDictionary<int, SteamPadInfo> None = new Dictionary<int, SteamPadInfo>();

		private readonly StatFn _stat;
		private readonly Func<byte[]> _read;
		private DateTime _stamp;
		private long _length;
		private bool _have;

		public SteamPadFile(StatFn stat, Func<byte[]> read)
		{
			_stat = stat;
			_read = read;
		}

		/// <summary>The slots of the last check (none when the file is missing, was being written or failed).</summary>
		public IReadOnlyDictionary<int, SteamPadInfo> Current { get; private set; } = None;

		public void Check()
		{
			try
			{
				if (_stat == null || !_stat(out DateTime stamp, out long length))
				{
					Forget();
					return;
				}
				if (_have && stamp == _stamp && length == _length) // tp1-steam-stamp
					return;
				byte[] bytes = _read();
				if (bytes == null || bytes.Length != length || !_stat(out DateTime after, out long lengthAfter) || after != stamp || lengthAfter != length) // tp1-steam-partial
				{
					Forget();   // Steam is writing it: no slots this read, the next read tries again
					return;
				}
				Current = SteamVirtualPads.Parse(System.Text.Encoding.UTF8.GetString(bytes));
				_stamp = stamp;
				_length = length;
				_have = true;
			}
			catch (Exception)
			{
				Forget(); // tp1-steam-error
			}
		}

		private void Forget()
		{
			Current = None;
			_have = false;
		}
	}

	/// <summary>Who tells a controller's identity: the system (MeleeGamepads.SystemIdentifier) or a test's fake.</summary>
	public interface IPadIdentifier
	{
		PadIdentity Identify(GamepadRoute route, int index);
	}

	/// <summary>
	/// The identity of one controller from the system's three sources, given as functions so the tests drive this same code: XInput's
	/// ids (XInputNative.TryGetCapabilitiesEx), FNA's GUID (GamePad.GetGUIDEXT) and Steam's slots (the SteamVirtualGamepadInfo file).
	/// Any failure gives an unknown identity.
	/// </summary>
	public sealed class PadIdentifier : IPadIdentifier
	{
		public delegate bool XInputIdsFn(int index, out ushort vendorId, out ushort productId, out uint unk2, out ushort flags);

		private readonly XInputIdsFn _xinput;
		private readonly Func<int, string> _fnaGuid;
		private readonly Func<IReadOnlyDictionary<int, SteamPadInfo>> _steamSlots;
		private readonly Func<int, bool> _fnaHasStick;

		/// <param name="fnaHasStick">SDL gives the controller an analog stick (FNA's GamePad.GetCapabilities); null: not asked.</param>
		public PadIdentifier(XInputIdsFn xinput, Func<int, string> fnaGuid, Func<IReadOnlyDictionary<int, SteamPadInfo>> steamSlots, Func<int, bool> fnaHasStick = null)
		{
			_xinput = xinput;
			_fnaGuid = fnaGuid;
			_steamSlots = steamSlots;
			_fnaHasStick = fnaHasStick;
		}

		public PadIdentity Identify(GamepadRoute route, int index)
		{
			try
			{
				if (route == GamepadRoute.XInput)
					return _xinput != null && _xinput(index, out ushort vid, out ushort pid, out uint unk2, out ushort flags)
					       && (vid != 0 || pid != 0 || (flags & XInputNative.CapsWireless) != 0)
						? PadIdentity.FromXInput(vid, pid, unk2, flags, _steamSlots?.Invoke())
						: PadIdentity.Unknown(PadOrigin.XInput);
				if (route == GamepadRoute.Fna)
				{
					// dual reader: the indices past the primary four are SDL's own devices beside XInput's list, FNA view (index - 4)
					int fna = index >= XInputNative.MaxUsers ? index - XInputNative.MaxUsers : index;
					return PadIdentity.FromFnaGuid(_fnaGuid?.Invoke(fna), _fnaHasStick != null && !_fnaHasStick(fna));
				}
			}
			catch (Exception)
			{
			}
			return PadIdentity.Unknown();
		}
	}
}

namespace MeleeTerraria.Common.Input
{
	/// <summary>
	/// dual reader (R8-1): what SDL itself says of the device FNA opened on one PlayerIndex. SDL can show a controller that XInput shows too
	/// (its XInput driver opens every XInput user, its raw input driver every device with an XInput interface), so the question for each SDL
	/// view is only whether SDL PROVES it is an XInput device. Facts, not timing and not what the controller does.
	/// </summary>
	public enum SdlViewKind : byte
	{
		/// <summary>SDL does not say (no path, no driver, SDL not asked): the old single-path rule applies to this view.</summary>
		Unknown,
		/// <summary>SDL's XInput driver: the path is "XInput#n", n the XInput user index. The SAME device as XInput user n.</summary>
		XInputUser,
		/// <summary>An XInput device whose user index SDL does not name: "IG_" in its device path (the XInput interface), or SDL's XInput ('x') or raw input ('r') driver. XInput lists it.</summary>
		XInputBacked,
		/// <summary>A device SDL opened itself (HIDAPI, DirectInput, WGI...) and that nothing proves to be an XInput device: its own entry.</summary>
		Independent,
	}

	/// <summary>One SDL view: the kind and the facts it was decided from. Pure.</summary>
	public readonly struct SdlView
	{
		public readonly SdlViewKind Kind;

		/// <summary>The XInput user a <see cref="SdlViewKind.XInputUser"/> view is (0..3), else -1.</summary>
		public readonly int XInputUser;

		/// <summary>The endpoint key the device tracker follows: SDL's instance id + 1, unique for the life of the process, so it names ONE connection (0: not read, which is what a default value says).</summary>
		public readonly long Key;

		/// <summary>SDL_GameControllerPath (null: SDL does not say) and the driver byte of the joystick GUID (byte 14; -1: not read). Logs only.</summary>
		public readonly string Path;
		public readonly int Driver;

		public SdlView(SdlViewKind kind, int xinputUser, long instance, string path, int driver, long externalKey = 0)
		{
			Kind = kind;
			XInputUser = kind == SdlViewKind.XInputUser ? xinputUser : -1;
			Key = instance >= 0 ? instance + 1 : externalKey; // dr-view-key
			Path = path;
			Driver = driver;
		}

		/// <summary>SDL's instance id of the opened device (-1: not read).</summary>
		public long Instance => Key > 0 ? Key - 1 : -1;

		internal static SdlView External(long key) => new(SdlViewKind.Independent, -1, -1, "WinUSB", -1, key);

		/// <summary>
		/// SDL 2.28's XInput driver names its devices "XInput#n" (n the user index); its raw input driver takes only devices with "IG_" in their
		/// path (the XInput interface); HIDAPI ('h') and DirectInput (0) skip those. Steam's virtual pad (28DE:11FF) is by definition an XInput pad
		/// (Steam Input emulates an Xbox 360 controller on XInput), whatever driver opens it. Proven XInput: a path "XInput#n", "IG_" in the path,
		/// the 'x' / 'r' driver, or Steam's virtual ids. Anything else SDL says something about is its own device. Neither a path nor a driver: unknown.
		/// </summary>
		public static SdlView From(string path, int driver, long instance, int vendor = 0, int product = 0)
		{
			if (path != null && path.StartsWith("XInput#", StringComparison.Ordinal)) // dr-path-xinput
			{
				bool user = path.Length == 8 && path[7] >= '0' && path[7] <= '3';
				return new SdlView(user ? SdlViewKind.XInputUser : SdlViewKind.XInputBacked, user ? path[7] - '0' : -1, instance, path, driver);
			}
			if (vendor == PadIdentity.SteamVendor && product == PadIdentity.SteamVirtualProduct) // dr-steam-virtual
				return new SdlView(SdlViewKind.XInputBacked, -1, instance, path, driver);
			if (driver == 'x' || driver == 'r' || path != null && path.IndexOf("IG_", StringComparison.OrdinalIgnoreCase) >= 0) // dr-xinput-interface
				return new SdlView(SdlViewKind.XInputBacked, -1, instance, path, driver);
			if (!string.IsNullOrEmpty(path) || driver >= 0)
				return new SdlView(SdlViewKind.Independent, -1, instance, path, driver);
			return new SdlView(SdlViewKind.Unknown, -1, instance, path, driver);
		}

		/// <summary>The view is a copy of a device XInput lists (its own entry would be an echo).</summary>
		public bool IsXInput => Kind == SdlViewKind.XInputUser || Kind == SdlViewKind.XInputBacked;

		public override string ToString() => Kind switch
		{
			SdlViewKind.XInputUser => $"XInput user {XInputUser} (path {Path})",
			SdlViewKind.XInputBacked => $"an XInput device (path {Path ?? "-"}, driver {DriverText(Driver)})",
			SdlViewKind.Independent => $"SDL's own device (path {Path ?? "-"}, driver {DriverText(Driver)})",
			_ => "SDL does not say",
		};

		private static string DriverText(int d) => d < 0 ? "?" : d >= 32 && d < 127 ? ((char)d).ToString() : d.ToString();
	}

	/// <summary>Asks SDL what it says of each FNA controller (the game: <c>SdlPads</c> in MeleeGamepads.cs; the tests give a fake).</summary>
	public interface ISdlViews
	{
		/// <summary>The device FNA opened on PlayerIndex <paramref name="fnaIndex"/>; <see cref="SdlViewKind.Unknown"/> when SDL cannot be asked.</summary>
		SdlView View(int fnaIndex);
	}
}
