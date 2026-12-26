// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;
using MeleeTerraria.Common.Multiplayer;
using MeleeTerraria.Common.UI.Css;
using MeleeTerraria.Common.UI.Prompts;

namespace MeleeTerraria.Common.Input
{
	/// <summary>
	/// controllers-screen: the session's <see cref="ControllerSlots"/> in the game. Owns the one instance (the slots live for the game session),
	/// gives it to the match setup (<see cref="MeleeMatchSetup.Slots"/>: the ports follow the slots once the player set them), steps it once per
	/// frame outside the Controllers screen (P1's default controller until the player changes anything, any button of a player's controller that is
	/// back after a drop, and LB + RB on a new controller, to take back a slot whose controller is gone), lets the select screen join through it (<see cref="CssJoin"/>), and remembers what each
	/// controller is (by device) so a card can still name one that was unplugged, without making its name again every frame.
	/// </summary>
	public sealed class ControllerSlotsSystem : ModSystem
	{
		public static readonly ControllerSlots Slots = new();

		private static readonly PortSlots Link = new();
		private static readonly Dictionary<long, (PadIdentity Id, ControllerKind Kind)> Kinds = new();
		private static readonly List<long> Drop = new();
		private static long _frame;
		private static int _pairWas, _downWas;

		/// <summary>One number per game frame (UpdateUI runs while the world is paused too).</summary>
		public static long Frame => _frame;

		/// <summary>True while the Controllers screen steps the slots itself.</summary>
		public static bool ScreenOpen;

		public override void Load()
		{
			if (!Main.dedServ)
			{
				WinUsbGameCubeSource.Enable();
				try
				{
					string localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify);
					if (!ControllerProfiles.Active.Load(string.IsNullOrEmpty(localData) ? null
						: System.IO.Path.Combine(localData, "Terrasmash", "controller-profiles.json")))
						ModContent.GetInstance<MeleeTerraria>()?.Logger.Warn("[controllers] Could not read controller-profiles.json.");
				}
				catch (Exception e)
				{
					ModContent.GetInstance<MeleeTerraria>()?.Logger.Warn("[controllers] " + e.Message);
				}
			}
			MeleeMatchSetup.Slots = Link;
			MeleeGamepads.Admitted = Admits;
			MeleeGamepads.LegacyRules = NotInCharge;
		}

		public override void Unload()
		{
			if (ReferenceEquals(MeleeMatchSetup.Slots, Link))
				MeleeMatchSetup.Slots = null;
			if (MeleeGamepads.Admitted == (Func<long, bool>)Admits)
				MeleeGamepads.Admitted = null;
			if (MeleeGamepads.LegacyRules == (Func<bool>)NotInCharge)
				MeleeGamepads.LegacyRules = null;
			Slots.Reset();
			Kinds.Clear();
			ScreenOpen = false;
			SdlPads.Instance.Inventory.Dispose();
			WinUsbGameCubeSource.Disable();
			ControllerProfiles.Active.Load(null);
		}

		public override void UpdateUI(GameTime gameTime)
		{
			if (Main.dedServ)
				return;
			_frame++;
			if (ScreenOpen)
			{
				LetGo();
				return;   // the Controllers screen steps them
			}
			try
			{
				StepOutside(cssOpen: CssSystem.CharacterScreenOpen);
			}
			catch (Exception e)
			{
				ModContent.GetInstance<MeleeTerraria>()?.Logger.Warn("[controllers] the slots' step failed: " + e.Message);
			}
		}

		/// <summary>
		/// dual reader (R8-1): SDL's own device beside XInput's list (MeleeGamepads indices 4..7) plays only while its device holds a slot. Every
		/// other controller needs no admission: the primary list is the old list and its automatic rules are untouched.
		/// </summary>
		public static bool Admits(long device) => device != 0 && Slots.SlotOf(device) >= 0; // dr-admit

		/// <summary>Round 2 (Sol S1): nobody changed the slots yet, so an SDL pad born on the primary list plays by the old automatic rules (MeleeGamepads.LegacyRules).</summary>
		public static bool NotInCharge() => !Slots.Explicit; // dr-legacy

		/// <summary>Bit i: controller i holds LB and RB together (or both triggers) this frame. Every PRESENT controller counts, assigned or not: it has to be seen to take a slot.</summary>
		public static int PairMask()
		{
			int pair = 0;
			for (int k = 0; k < MeleeGamepads.MaxPads; k++)
				if (MeleeGamepads.IsPresent(k) && ControllerSlots.HoldsPair(MeleeGamepads.GetRaw(k)))
					pair |= 1 << k;
			return pair;
		}

		/// <summary>The controller the game gives port 0 now (P1's default while nobody chose).</summary>
		public static int P1Index() => MeleeMatchSetup.ResolveLocalPad(MeleeMatchSetup.Current, Preferred());

		private static int Preferred()
		{
			int preferred = MeleeControls.PreferredControllerIndex;
			return preferred < 0 ? MeleeControls.LastControllerIndex : preferred;
		}

		/// <summary>
		/// For ControllerJoinGate: the controller each port reads now, into <paramref name="seatPads"/>, and the controllers (bits) that are a
		/// player's whatever the ports say.
		/// </summary>
		public static int PlayersPads(int[] seatPads)
		{
			MeleeMatchSetup.SeatPads(MeleeMatchSetup.Current, Preferred(), seatPads);
			return Slots.SeatedMask(MeleeGamepads.Devices) | ControllerSlots.TwinsOf(MeleeGamepads.Devices, seatPads);
		}

		/// <summary>
		/// fix-1225-t: a player's own controller back after a drop takes its slot with any button (ControllerSlots.ReturningSlot), outside the two
		/// screens. fix-1225-aa: GamepadCapture asks right after its read, so that the very press counts (a controller without its slot does not
		/// play, and the UI step comes a frame later, when a short Start is over); <see cref="StepOutside"/> asks too. A press counts once.
		/// </summary>
		public static void TakeBackReturning()
		{
			if (ScreenOpen)
				return;   // the Controllers screen's joins are its own
			int down = 0;
			for (int k = 0; k < MeleeGamepads.MaxPads; k++)
				if (!MeleeGamepads.IsPresent(k) || MeleeGamepads.GetRaw(k).Buttons != GamepadButtons.None)
					down |= 1 << k;   // a controller that is not there counts as held: only a press seen from its start is an act
			int pressed = down & ~_downWas;
			_downWas = down;
			if (!Slots.Explicit || CssSystem.CharacterScreenOpen)
				return;
			if (Slots.TakeBack(MeleeGamepads.Devices, pressed)) // slots-take-back
				Log($"a player's controller is back in its slot; slots {Slots}");
		}

		private static readonly JoinEcho Echo = new();

		/// <summary>Another screen answers the joins now: a request that waited here dies, and an LB + RB held when that screen closes is not a new one.</summary>
		private static void LetGo()
		{
			Echo.Reset(); // outside-echo-reset
			_pairWas = PairMask(); // outside-pair-held
		}

		private static void StepOutside(bool cssOpen)
		{
			// the controllers as last read (the game reads them once per tick right before the engine; nothing is read here)
			int pair = PairMask();
			int rising = pair & ~_pairWas;
			_pairWas = pair;
			Slots.Update(MeleeGamepads.Devices, MeleeGamepads.PresentMask, P1Index());
			Remember();
			foreach (ControllerSlots.SlotEvent e in Slots.Events)
				Log($"{e}; slots {Slots}");
			TakeBackReturning();
			if (!Slots.Explicit || cssOpen)
			{
				LetGo();
				return;
			}
			// LB + RB on any controller that holds no slot takes back a slot whose controller is gone. Empty slots are only taken on the
			// Controllers screen and the select screen.
			int seated = 0;
			for (int k = 0; k < MeleeGamepads.MaxPads; k++)
				if (Slots.SlotOfIndex(k, MeleeGamepads.Devices) >= 0)
					seated |= 1 << k;
			int asks = Echo.Step(MeleeGamepads.Devices, rising, rising & ~seated, seated); // outside-echo
			for (int k = 0; k < MeleeGamepads.MaxPads; k++)
				if ((asks & (1 << k)) != 0)
				{
					ControllerSlots.JoinResult r = Slots.TryJoin(k, MeleeGamepads.Devices, goneOnly: true);
					if (r == ControllerSlots.JoinResult.Joined || r == ControllerSlots.JoinResult.Copy)
						Log($"controller {k} ({MeleeGamepads.IdentityOf(k)}) LB + RB: {r}; slots {Slots}");
				}
		}

		/// <summary>What every connected controller is, kept by device (made again only when the system says something else of it).</summary>
		public static void Remember()
		{
			for (int k = 0; k < MeleeGamepads.MaxPads; k++)
				KindOfIndex(k);
			if (Kinds.Count <= 64)
				return;
			// forget the controllers that are neither connected nor in a slot
			Drop.Clear();
			foreach (long d in Kinds.Keys)
				if (Slots.SlotOf(d) < 0 && ControllerSlots.IndexOf(MeleeGamepads.Devices, d) < 0)
					Drop.Add(d);
			foreach (long d in Drop)
				Kinds.Remove(d);
		}

		/// <summary>What the controller at index <paramref name="k"/> is (null: none connected).</summary>
		public static ControllerKind? KindOfIndex(int k)
		{
			long d = MeleeGamepads.DeviceAt(k);
			if (d == 0)
				return null;
			PadIdentity id = MeleeGamepads.IdentityOf(k);
			if (Kinds.TryGetValue(d, out var known) && Same(known.Id, id))
				return known.Kind;
			ControllerKind kind = ControllerKinds.Of(id);
			Kinds[d] = (id, kind);
			return kind;
		}

		/// <summary>What slot <paramref name="slot"/>'s controller is (null: empty; a controller that is gone keeps the name it had).</summary>
		public static ControllerKind? KindOfSlot(int slot)
		{
			long d = Slots.DeviceOf(slot);
			if (d == 0)
				return null;
			int k = Slots.IndexOfSlot(slot, MeleeGamepads.Devices);
			if (k >= 0)
				return KindOfIndex(k);
			return Kinds.TryGetValue(d, out var known) ? known.Kind : null;
		}

		private static bool Same(in PadIdentity a, in PadIdentity b)
			=> a.Origin == b.Origin && a.VendorId == b.VendorId && a.ProductId == b.ProductId && a.RealVendorId == b.RealVendorId
			   && a.RealProductId == b.RealProductId && a.SteamSlot == b.SteamSlot && a.NoSticks == b.NoSticks && string.Equals(a.SteamType, b.SteamType);

		/// <summary>
		/// The select screen's join while the slots are in charge (CssHost.SlotJoin): A, Start or LB + RB on a controller nobody holds asks the
		/// slots for the lowest free one (a proven Steam copy of a player's controller is refused there); the door opens when the slot is taken
		/// (CssHost syncs it).
		/// </summary>
		public static ControllerSlots.JoinResult CssJoin(int k, int cpuDoors, int[] hands, out int slot)
		{
			ControllerSlots.JoinResult r = Slots.TryJoinDoor(k, MeleeGamepads.Devices, cpuDoors, hands, out slot);
			Log($"select screen: controller {k} ({MeleeGamepads.IdentityOf(k)}) asks for a slot: {r}; slots {Slots}");
			return r;
		}

		/// <summary>
		/// Round 2 (Sol S2): the select screen's join for a controller that is PRESENT but does not play (an SDL pad beside XInput's list, or one
		/// nobody assigned once the slots are in charge): its A, Start or LB + RB asks for the lowest free slot whether or not the slots are in
		/// charge yet (the join itself puts them in charge, as on the Controllers screen). A slot whose controller is gone (a DualSense that was
		/// plugged out and in again) is taken first when it is the lowest.
		/// </summary>
		public static ControllerSlots.JoinResult CssJoinUnassigned(int k, int cpuDoors, int[] hands, out int slot)
		{
			ControllerSlots.JoinResult r = Slots.TryJoinDoor(k, MeleeGamepads.Devices, cpuDoors, hands, out slot);
			Log($"select screen: unassigned controller {k} ({MeleeGamepads.IdentityOf(k)}) asks for a slot: {r}; slots {Slots}");
			return r;
		}

		public static void Log(string line) => ModContent.GetInstance<MeleeTerraria>()?.Logger.Info("[controllers] " + line);

		/// <summary>The slots as the match setup sees them.</summary>
		private sealed class PortSlots : MeleeMatchSetup.IPortSlots
		{
			public long Version => Slots.Explicit ? Slots.Version : 0;

			public int IndexOf(int slot) => Slots.IndexOfSlot(slot, MeleeGamepads.Devices);

			public long PlayerOf(int slot) => Slots.PlayerOf(slot);

			public object Save() => Slots.Save();

			public void Load(object saved) => Log((Slots.Load(saved as ControllerSlots.Memory) ? "the select screen was cancelled: " : "the Controllers screen's choice stays: ") + $"slots {Slots}");

			public void Assigned(int port, int index)
			{
				Slots.Put(port, index >= 0 ? MeleeGamepads.DeviceAt(index) : 0);
				Log($"the select screen put controller {index} in P{port + 1}; slots {Slots}");
			}
		}
	}
}
