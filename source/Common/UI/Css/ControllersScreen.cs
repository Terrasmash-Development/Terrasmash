// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.UI.Prompts;

namespace MeleeTerraria.Common.UI.Css
{
	/// <summary>One frame of the Controllers screen's input: every controller, P1's keyboard and mouse.</summary>
	public struct ControllersInput
	{
		public bool Focus;

		/// <summary>The four controllers by index (MeleeGamepads), connected or not.</summary>
		public GamepadSample[] Pads;

		/// <summary>Each controller's buttons through its own MENU map (MenuPad.MapForPad: accept = its printed A, back = its printed B).</summary>
		public PadButton[] MenuButtons;

		/// <summary>Each controller's stick through its menu map, -80..80 (GamepadMapping.ToMeleePad).</summary>
		public int[] StickX, StickY;

		public int ConnectedMask;

		/// <summary>The mouse moved this frame. <see cref="PointerX"/>, <see cref="PointerY"/>: where it is, in the screen's units (+Y up), every frame.</summary>
		public bool PointerMoved;
		public float PointerX, PointerY;

		/// <summary>The mouse buttons (held).</summary>
		public bool Click, RightClick;

		/// <summary>The menus' mouse hand is showing (MouseHandPolicy): without a P1 controller the hand is the mouse's, shown only then.</summary>
		public bool MouseHand;

		/// <summary>The index the game gives port 0 (P1's default controller while nobody chose; -1: none).</summary>
		public int P1Index;

		/// <summary>The game's frame number (ControllerSlotsSystem.Frame, shared with every other step of the slots); 0: the screen counts its own.</summary>
		public long Frame;
	}

	/// <summary>
	/// controllers-screen (the user's requests of 2026-10-23): the "Controllers" screen of Melee's mode menu. Four cards, P1 to P4, show which
	/// controller holds each slot: its picture and name, or how to join.
	///  - Joining is Nintendo's: A (the button PRINTED A on that controller), or LB + RB together, on a controller that holds no slot takes the
	///    lowest free slot (<see cref="ControllerSlots.TryJoin"/>; an entry PROVEN to be Steam's copy of a player's controller is refused there).
	///    Two entries asking in the same frame are taken in a fixed order (native entries first, then by index), never by timing.
	///  - P1 (the controller in slot 1, or the keyboard and the mouse) drives a Smash hand: the stick or the D-pad moves it, the mouse puts it
	///    where it points. Every taken card shows an X; P1's A (or a click) on it frees that slot, P1's own included.
	///  - B (printed B; Circle on a PlayStation pad), Escape or a right click goes back to the mode menu, from P1 ONLY: B on P2-P4 does
	///    nothing at all (it neither leaves the screen nor removes anybody).
	///  - A card lights up and grows a little only while its controller shows a button or a movement (<see cref="SlotGlow"/>).
	/// Buttons held when the screen opens are not presses. Terraria-free: the host gives it the controllers and the mouse.
	/// </summary>
	public sealed class ControllersScreen
	{
		public readonly ControllerSlots Slots;
		public readonly SlotGlow Glow = new();

		/// <summary>Sounds this frame asked for: 0 back, 1 forward, 2 move, 3 error (the mode menu's four).</summary>
		public readonly List<int> Sounds = new();

		/// <summary>P1's hand: where its fingertip points, in the screen's units.</summary>
		public float HandX = ControllersLayout.HandStartX, HandY = ControllersLayout.HandStartY;

		/// <summary>The hand is drawn: P1 has a connected controller, or the mouse hand is showing.</summary>
		public bool HandVisible { get; private set; }

		/// <summary>The card whose X the fingertip is on, or -1.</summary>
		public int HoverX { get; private set; } = -1;

		/// <summary>P1 went back (B, Escape or a right click): the host closes the screen.</summary>
		public bool Finished { get; private set; }

		public long Frame { get; private set; }

		private readonly PadButton[] _prev = new PadButton[PadDeviceTracker.Slots];
		private readonly bool[] _pairPrev = new bool[PadDeviceTracker.Slots];
		// round 2 (Sol S6): this frame's buttons, kept between frames so a step allocates nothing
		private readonly PadButton[] _held = new PadButton[PadDeviceTracker.Slots];
		private readonly bool[] _pair = new bool[PadDeviceTracker.Slots];
		private readonly bool[] _asks = new bool[PadDeviceTracker.Slots];
		private readonly JoinEcho _echo = new();
		private bool _prevClick, _prevRight, _primed;

		public ControllersScreen(ControllerSlots slots) => Slots = slots ?? new ControllerSlots();

		internal void SuspendInput() => _primed = false;

		/// <summary>Escape from the keyboard (Terraria's inventory key): P1's back.</summary>
		public void Back()
		{
			if (Finished)
				return;
			Finished = true;
			Sounds.Add(0);
		}

		public void Step(in ControllersInput input, IPadDeviceView view)
		{
			Sounds.Clear();
			if (Finished)
				return;
			Frame = input.Frame != 0 ? input.Frame : Frame + 1;
			int n = PadDeviceTracker.Slots;
			PadButton[] held = _held;
			bool[] pair = _pair;
			for (int i = 0; i < n; i++)
			{
				bool on = (input.ConnectedMask & (1 << i)) != 0 && input.Pads != null && i < input.Pads.Length && input.Pads[i].Connected;
				held[i] = on && input.MenuButtons != null && i < input.MenuButtons.Length ? input.MenuButtons[i] : PadButton.None;
				pair[i] = on && ControllerSlots.HoldsPair(input.Pads[i]);
			}
			if (!input.Focus || !_primed)
			{
				// Without the focus nothing is a press; the first frame only records what is held (the A that opened the screen).
				_primed = input.Focus;
				Array.Copy(held, _prev, n);
				Array.Copy(pair, _pairPrev, n);
				_prevClick = input.Click;
				_prevRight = input.RightClick;
				_echo.Reset();
				if (input.Focus)
					Slots.Update(view, input.ConnectedMask, input.P1Index);
				HandVisible = input.Focus && (Slots.IndexOfSlot(0, view) >= 0 || input.MouseHand);
				return;
			}

			Slots.Update(view, input.ConnectedMask, input.P1Index);
			int p1 = Slots.IndexOfSlot(0, view);

			// P1's hand: the mouse puts the fingertip where it points; P1's stick (or D-pad) moves it.
			if (input.PointerMoved)
			{
				HandX = ControllersLayout.ClampX(input.PointerX);
				HandY = ControllersLayout.ClampY(input.PointerY);
			}
			if (p1 >= 0)
			{
				int sx = input.StickX != null && p1 < input.StickX.Length ? input.StickX[p1] : 0;
				int sy = input.StickY != null && p1 < input.StickY.Length ? input.StickY[p1] : 0;
				if ((held[p1] & PadButton.DPadLeft) != 0) sx = -MeleePad.StickMax;
				if ((held[p1] & PadButton.DPadRight) != 0) sx = MeleePad.StickMax;
				if ((held[p1] & PadButton.DPadUp) != 0) sy = MeleePad.StickMax;
				if ((held[p1] & PadButton.DPadDown) != 0) sy = -MeleePad.StickMax;
				var (dx, dy) = ControllersLayout.HandDelta(sx, sy);
				HandX = ControllersLayout.ClampX(HandX + dx);
				HandY = ControllersLayout.ClampY(HandY + dy);
			}
			HandVisible = p1 >= 0 || input.MouseHand;
			HoverX = HandVisible || input.PointerMoved ? ControllersLayout.XAt(Slots, view, HandX, HandY) : -1;

			bool mouseClick = input.Click && !_prevClick;
			bool clicked = mouseClick;
			bool right = input.RightClick && !_prevRight;
			_prevClick = input.Click;
			_prevRight = input.RightClick;

			bool back = right;
			int edges = 0, asks = 0, seated = 0;
			for (int i = 0; i < n; i++)
			{
				PadButton pressed = held[i] & ~_prev[i];
				bool pairNow = pair[i] && !_pairPrev[i];   // A and LB + RB have their own edges (round 2, Sol S1)
				bool asked = (pressed & PadButton.A) != 0 || pairNow;
				if (asked)
					edges |= 1 << i;
				if (Slots.SlotOfIndex(i, view) >= 0)
				{
					seated |= 1 << i;
					// a player's controller: only P1's does anything here (its hand's A, its B)
					if (i != p1)
						continue; // b-p1-only
					if ((pressed & PadButton.B) != 0)
						back = true;
					if ((pressed & PadButton.A) != 0)
						clicked = true;
					continue;
				}
				if (asked)
					asks |= 1 << i;
			}
			asks = _echo.Step(view, edges, asks, seated); // screen-echo
			for (int i = 0; i < n; i++)
				_asks[i] = (asks & (1 << i)) != 0;
			// the joins of this frame in a fixed order, never by timing: native entries first (a Steam copy and its controller pressing
			// together leave the slot to the controller's own entry), then by index
			for (int pass = 0; pass < 2; pass++)
				for (int i = 0; i < n; i++)
				{
					if (!_asks[i] || view.IdentityAt(i).IsSteamVirtual != (pass == 1)) // join-natives-first
						continue;
					switch (Slots.TryJoin(i, view))
					{
						case ControllerSlots.JoinResult.Joined:
							Slots.Settle();
							Sounds.Add(1);
							break;
						case ControllerSlots.JoinResult.Full:
						case ControllerSlots.JoinResult.Copy:
							Sounds.Add(3);
							break;
					}
				}
			Array.Copy(held, _prev, n);
			Array.Copy(pair, _pairPrev, n);

			if (clicked)
			{
				if (mouseClick)
				{
					// a click is where the mouse is, wherever P1's stick took the hand since
					HandX = ControllersLayout.ClampX(input.PointerX);
					HandY = ControllersLayout.ClampY(input.PointerY);
				}
				int x = ControllersLayout.XAt(Slots, view, HandX, HandY);
				if (x >= 0 && Slots.Remove(x)) // x-remove
				{
					Slots.Settle();
					Glow.Clear(x);
					Sounds.Add(0);
					HoverX = -1;
				}
			}

			// the highlight: a card lights up while its controller shows input
			for (int s = 0; s < ControllerSlots.Count; s++)
			{
				int k = Slots.IndexOfSlot(s, view);
				Glow.Step(s, k >= 0 && input.Pads != null && k < input.Pads.Length && SlotGlow.ShowsInput(input.Pads[k])); // glow-own
			}

			if (back)
				Back();
		}
	}

	/// <summary>
	/// Where the Controllers screen puts things, in the mode menu's units (the menu camera: half height <see cref="HalfHeight"/>, +Y up).
	/// Four tall cards side by side, an X in each one's top right corner.
	/// Terraria-free.
	/// </summary>
	public static class ControllersLayout
	{
		/// <summary>This screen's own sizes for a game without a converted disc; with one, the mode menu's measured values are used.</summary>
		public const float StandInHalfHeight = 20f, StandInTitleW = 16f, StandInTitleH = 4f;

		/// <summary>The mode menu's camera and bar, as the player's converted layout has them (ModeMenuSession).</summary>
		public static float HalfHeight => Disc(ModeMenuSession.HalfHeight, StandInHalfHeight);
		public static float TitleW => Disc(ModeMenuSession.BarWidth, StandInTitleW);
		public static float TitleH => Disc(ModeMenuSession.BarHeight, StandInTitleH);

		static float Disc(float measured, float standIn) => measured > 0f ? measured : standIn;

		public const float CardW = 13.6f, CardH = 21.2f, CardGap = 2.4f, CardTop = 12.2f;
		public static float CardsLeft => -(4f * CardW + 3f * CardGap) * 0.5f;

		/// <summary>The X: its centre from the card's top right corner, its radius and the radius that takes a click.</summary>
		public const float XInset = 1.6f, XRadius = 1.15f, XHitRadius = 1.6f;

		/// <summary>The title bar (the mode menu's own bar with the Controllers label), top left.</summary>
		public const float TitleLeft = -30.8f, TitleTop = 18.6f;

		/// <summary>P1's hand starts under P1's card, left of the waiting controllers (nothing there takes a press).</summary>
		public const float HandStartX = -28.5f, HandStartY = -13.5f;
		public const float HandMinX = -34f, HandMaxX = 34f, HandMinY = -19f, HandMaxY = 19f;

		/// <summary>The select screen's hand, in these units: its camera is <see cref="CssGeometry.HalfHeight"/> tall, this one <see cref="HalfHeight"/>.</summary>
		public static float CssToMenu => HalfHeight / CssGeometry.HalfHeight;

		public static CssBox Card(int slot)
		{
			float left = CardsLeft + slot * (CardW + CardGap);
			return new CssBox(left, left + CardW, CardTop, CardTop - CardH);
		}

		public static (float X, float Y) XCentre(int slot)
		{
			CssBox b = Card(slot);
			return (b.Right - XInset, b.Top - XInset);
		}

		/// <summary>The taken card (connected or waiting) whose X is under the point, or -1.</summary>
		public static int XAt(ControllerSlots slots, IPadDeviceView view, float x, float y)
		{
			for (int s = 0; s < ControllerSlots.Count; s++)
			{
				if (slots == null || slots.StateOf(s, view) == ControllerSlots.SlotState.Empty)
					continue;
				var (cx, cy) = XCentre(s);
				float dx = x - cx, dy = y - cy;
				if (dx * dx + dy * dy <= XHitRadius * XHitRadius)
					return s;
			}
			return -1;
		}

		/// <summary>The select screen's hand speed (CssGeometry.CursorDelta), in these units.</summary>
		public static (float Dx, float Dy) HandDelta(int stickX, int stickY)
		{
			var (dx, dy) = CssGeometry.CursorDelta(stickX, stickY);
			return (dx * CssToMenu, dy * CssToMenu);
		}

		public static float ClampX(float x) => Math.Clamp(x, HandMinX, HandMaxX);
		public static float ClampY(float y) => Math.Clamp(y, HandMinY, HandMaxY);

		/// <summary>The strip of connected controllers that hold no slot yet, under the cards: its centre line and each entry's width.</summary>
		public const float WaitingY = -11.9f, WaitingStep = 9.5f;

		/// <summary>The title "Not playing yet:" takes this much of the strip, and the whole strip (title and entries) never takes more than <see cref="WaitingSpan"/>.</summary>
		public const float WaitingTitleW = 9.5f, WaitingSpan = 66f;
		/// <summary>
		/// controller-pictures: the box a card's controller picture fits in (centred on the card, 2.6 above its middle) and the box of a waiting
		/// controller's picture, in these units. With the 128 x 88 pictures: a card's is 2x at 1080p, 3x at 1440p, 4x at 2160p; a waiting one 1x
		/// at 1080p and 1440p, 2x at 2160p (<see cref="ControllerPictures.FitScale"/>).
		/// </summary>
		public const float PictureW = 10.6f, PictureH = 7.4f, WaitingPictureW = 4.6f, WaitingPictureH = 3.2f;
	}

	/// <summary>The mapping of the Controllers screen: the mode menu's view (same letterbox, same camera height).</summary>
	public readonly struct ControllersView
	{
		public readonly CssView View;
		public readonly float Scale;

		public ControllersView(CssView v)
		{
			View = v;
			Scale = v.Height / (2f * ControllersLayout.HalfHeight);
		}

		public (float Px, float Py) ToScreen(float x, float y) => (View.CenterX + x * Scale, View.CenterY - y * Scale);

		public (float X, float Y) FromScreen(float px, float py) => ((px - View.CenterX) / Scale, (View.CenterY - py) / Scale);

		public (float Px, float Py, float W, float H) ToScreen(in CssBox b)
		{
			var (x0, y0) = ToScreen(b.Left, b.Top);
			var (x1, y1) = ToScreen(b.Right, b.Bottom);
			return (x0, y0, x1 - x0, y1 - y0);
		}
	}

	/// <summary>
	/// Draws the Controllers screen: Melee's main menu background, the title bar with "Controllers" in Melee's own letters, four cards on the
	/// select screen's own port panels (P1 red, P2 blue, P3 yellow, P4 green; grey when empty) with Melee's P1-P4 badges, each controller's
	/// picture (<see cref="ControllerArt"/>) and name, how to join on an empty card, the X on taken ones, the controls line in P1's buttons,
	/// and P1's hand. A card lit by its controller's input grows and glows (<see cref="SlotGlow"/>). Every converted picture has a stand-in.
	/// Terraria-free.
	/// </summary>
	public static class ControllersPainter
	{
		public const string TitleKey = "menu/label/controllers";

		/// <summary>The words on the cards and under them (English, visible).</summary>
		public const string EmptyLine = "to join", GoneLine = "Disconnected", KeyboardLine = "+ Keyboard & Mouse", WaitingTitle = "Not playing yet:";

		/// <summary>Under an entry proven to be Steam's copy of a player's controller (English, visible): "Steam copy of P2".</summary>
		public static readonly string[] CopyNote = { "Steam copy of P1", "Steam copy of P2", "Steam copy of P3", "Steam copy of P4" };

		// round 2 (Sol S6): every key, word and line made once; drawing a frame allocates nothing
		private static readonly string[] PanelHuman = { "panel/0/human", "panel/1/human", "panel/2/human", "panel/3/human" };
		private static readonly string[] PanelClosed = { "panel/0/closed", "panel/1/closed", "panel/2/closed", "panel/3/closed" };
		private static readonly string[] BadgeKey = { "handbadge/0", "handbadge/1", "handbadge/2", "handbadge/3" };
		private static readonly string[] PortWord = { "P1", "P2", "P3", "P4" };
		private static readonly ControllerKind GenericKind = new(ControllerFamily.Generic, "Controller");
		private static readonly PromptParts.Part[] PressA = { PromptParts.Text("Press "), PromptParts.Key(PromptKey.PadA, "A") };
		private static readonly PromptParts.Part[] OrPair = { PromptParts.Text("or "), PromptParts.Key(PromptKey.PadLB, "LB"), PromptParts.Text(" + "), PromptParts.Key(PromptKey.PadRB, "RB") };

		/// <summary>P1's controls with a controller (English, visible): the stick moves the hand, A on an X removes, B goes back.</summary>
		public static readonly PromptParts.Part[] PadControls =
		{
			PromptParts.Key(PromptKey.StickLeft, "STICK"), PromptParts.Text(": MOVE HAND   "), PromptParts.Key(PromptKey.PadA, "A"),
			PromptParts.Text(": REMOVE PLAYER (X)   "), PromptParts.Key(PromptKey.PadB, "B"), PromptParts.Text(": BACK"),
		};

		/// <summary>P1's controls with the keyboard and the mouse (English, visible).</summary>
		public static readonly PromptParts.Part[] KeyboardControls =
		{
			PromptParts.Key(PromptKey.MouseLeft, "CLICK"), PromptParts.Text(" X: REMOVE PLAYER   "), PromptParts.Key(PromptKey.KeyEsc, "ESC"),
			PromptParts.Text(": BACK"),
		};

		/// <param name="kinds">What each slot's controller is (index = slot); null entries draw a generic one.</param>
		/// <param name="padKinds">What each connected controller is (index = controller index): the ones without a slot are listed under the cards.</param>
		/// <param name="p1Device">P1's prompts: Pad or Keyboard (the controls line names that device's controls only).</param>
		/// <param name="family">The family of P1's button pictures (the screen's prompts follow P1 only).</param>
		public static void Draw(ICssCanvas c, ControllersScreen s, IPadDeviceView view, ControllerKind?[] kinds, ControllerKind?[] padKinds, CssView view16,
			int backbufferW, int backbufferH, PromptDevice p1Device = PromptDevice.Pad, PromptFamily family = PromptFamily.Xbox)
		{
			var v = new ControllersView(view16);
			c.Rect(0, 0, backbufferW, backbufferH, CssColor.Black);
			c.Clip(view16.X, view16.Y, view16.Width, view16.Height);
			if (!c.Image("menu/bg", view16.X, view16.Y, view16.Width, view16.Height, CssColor.White))
				c.Gradient(view16.X, view16.Y, view16.Width, view16.Height, new CssColor(6, 8, 28), new CssColor(18, 22, 70));

			DrawTitle(c, v);
			for (int slot = 0; slot < ControllerSlots.Count; slot++)
				DrawCard(c, v, s, view, slot, kinds != null && slot < kinds.Length ? kinds[slot] : null, family);

			DrawWaiting(c, v, s, view, padKinds);
			// P1's controls at the bottom (P1's own buttons: the screen's prompts follow P1 only)
			var (hx, hy) = v.ToScreen(0f, -ControllersLayout.HalfHeight + 2.1f);
			PromptParts.Part[] controls = Controls(p1Device, s.Slots.IndexOfSlot(0, view) >= 0);
			float hs = Math.Max(10f, v.Scale * 0.85f) * PromptText.Boost;
			float hw = PromptParts.Width(c, controls, hs, family), maxW = view16.Width * 0.96f;
			if (hw > maxW)
				hs *= maxW / hw;
			PromptParts.Draw(c, controls, hx, hy, hs, new CssColor(190, 196, 220, 220), 0.5f, true, family);

			if (s.HandVisible)
			{
				var (px, py) = v.ToScreen(s.HandX, s.HandY);
				MenuHandPicture.Draw(c, px, py, v.Scale * ControllersLayout.CssToMenu * CssGeometry.DepthScale(CssGeometry.HandZ), s.HoverX >= 0 ? 0 : 2, 0);
			}
			c.Unclip();
		}

		/// <summary>P1's controls: the controller's when P1 has one and uses it, else the keyboard's and the mouse's.</summary>
		public static PromptParts.Part[] Controls(PromptDevice device, bool p1Pad)
			=> device == PromptDevice.Keyboard || !p1Pad ? KeyboardControls : PadControls;

		/// <summary>A connected controller that holds no slot (the strip under the cards lists them).</summary>
		public static bool Waiting(ControllersScreen s, IPadDeviceView view, int index)
			=> view != null && view.DeviceAt(index) != 0 && s.Slots.SlotOfIndex(index, view) < 0;

		/// <summary>The slot whose controller the entry at <paramref name="index"/> is PROVEN to copy (<see cref="ControllerSlots.ProvenTwin"/>), or -1.</summary>
		public static int CopyOf(ControllersScreen s, IPadDeviceView view, int index)
		{
			int twin = ControllerSlots.ProvenTwin(view, index);
			return twin < 0 ? -1 : s.Slots.SlotOfIndex(twin, view);
		}

		/// <summary>Under the cards: every connected controller that holds no slot yet, small, with its name; a proven Steam copy of a player's controller says whose.</summary>
		private static void DrawWaiting(ICssCanvas c, ControllersView v, ControllersScreen s, IPadDeviceView view, ControllerKind?[] padKinds)
		{
			int count = 0;
			for (int i = 0; i < PadDeviceTracker.Slots; i++)
				if (Waiting(s, view, i))
					count++;
			if (count == 0)
				return;
			float step = ControllersLayout.WaitingStep, y = ControllersLayout.WaitingY;
			float x0 = -(count - 1) * step * 0.5f + 3.5f;
			if (count * step + ControllersLayout.WaitingTitleW > ControllersLayout.WaitingSpan)
			{
				// dual reader (R8-1): up to eight controllers can wait (XInput's four and SDL's own four): the strip narrows to stay on the screen
				step = (ControllersLayout.WaitingSpan - ControllersLayout.WaitingTitleW) / count;
				x0 = -ControllersLayout.WaitingSpan * 0.5f + ControllersLayout.WaitingTitleW + step * 0.5f;
			}
			var (tx, ty) = v.ToScreen(x0 - step * 0.5f - 0.6f, y + 0.55f);
			c.Text(WaitingTitle, tx, ty, v.Scale * 1.0f, new CssColor(200, 204, 222), 1f, true);
			int n = 0;
			for (int i = 0; i < PadDeviceTracker.Slots; i++)
			{
				if (!Waiting(s, view, i))
					continue;
				ControllerKind kind = padKinds != null && i < padKinds.Length && padKinds[i].HasValue ? padKinds[i].Value : GenericKind;
				int copy = CopyOf(s, view, i);
				var (px, py) = v.ToScreen(x0 + n * step, y + 0.9f);
				ControllerArt.Draw(c, kind.Family, px, py, v.Scale * ControllersLayout.WaitingPictureW, v.Scale * ControllersLayout.WaitingPictureH, copy >= 0 ? 150 : 235);
				var (nx, ny) = v.ToScreen(x0 + n * step, y - 0.9f);
				string name = kind.Label;
				float size = v.Scale * 0.8f, maxW = v.Scale * (step - 0.6f);
				if (c.TextWidth(name, size) > maxW)
					size *= maxW / c.TextWidth(name, size);
				c.Text(name, nx, ny, size, new CssColor(225, 228, 242), 0.5f, true);
				if (copy >= 0)
					c.Text(CopyNote[copy], nx, ny + v.Scale * 0.95f, v.Scale * 0.75f, new CssColor(255, 196, 120), 0.5f, true);
				n++;
			}
		}

		private static void DrawTitle(ICssCanvas c, ControllersView v)
		{
			var box = new CssBox(ControllersLayout.TitleLeft, ControllersLayout.TitleLeft + ControllersLayout.TitleW, ControllersLayout.TitleTop,
				ControllersLayout.TitleTop - ControllersLayout.TitleH);
			var (x, y, w, h) = v.ToScreen(box);
			if (!c.Image("menu/bar/on", x, y, w, h, CssColor.White))
			{
				float inset = h * 0.26f;
				c.Rect(x + inset, y + inset * 0.5f, w - inset * 1.6f, h - inset, new CssColor(255, 240, 150));
				c.Rect(x + inset + 2, y + inset * 0.5f + 2, w - inset * 1.6f - 4, h - inset - 4, new CssColor(255, 214, 0, 240));
			}
			// the label box of a bar, as the mode menu draws its rows
			ModeMenuSession.LabelInset(out float ix, out float iw, out float iy, out float ih);
			float lx = x + w * ix, lw = w * iw, ly = y + h * iy, lh = h * ih;
			if (!c.Image(TitleKey, lx, ly, lw, lh, ModeMenuInk))
			{
				float size = h * 0.42f;
				c.Text("Controllers", x + w * 0.43f, y + h * 0.5f - size * 0.55f, size, ModeMenuInk, 0.5f, true);
			}
		}

		/// <summary>The mode menu's label gray (ModeMenuPainter.LabelIdle: Melee's 0.6).</summary>
		private static readonly CssColor ModeMenuInk = new(153, 153, 153);

		private static void DrawCard(ICssCanvas c, ControllersView v, ControllersScreen s, IPadDeviceView view, int slot, ControllerKind? kind, PromptFamily family)
		{
			ControllerSlots.SlotState state = s.Slots.StateOf(slot, view);
			bool taken = state != ControllerSlots.SlotState.Empty;
			float level = s.Glow.Level(slot);
			float k = s.Glow.Scale(slot);
			CssBox b0 = ControllersLayout.Card(slot);
			float cx = (b0.Left + b0.Right) * 0.5f, cy = (b0.Top + b0.Bottom) * 0.5f;
			float hw = ControllersLayout.CardW * 0.5f * k, hh = ControllersLayout.CardH * 0.5f * k;
			var b = new CssBox(cx - hw, cx + hw, cy + hh, cy - hh);
			var (x, y, w, h) = v.ToScreen(b);
			CssColor port = CssPainter.PortColor[slot];

			// the panel picture's own rectangle inside the card's box, as the player's converted layout has it (the stand-in fills the box)
			var crop = (X: 0f, Y: 0f, W: 1f, H: 1f);
			if (c is ICssCropCanvas cropped && cropped.TryCrop(PanelHuman[slot], out float cropX, out float cropY, out float cropW, out float cropH))
				crop = (cropX, cropY, cropW, cropH);
			float panelX = x + w * crop.X, panelY = y + h * crop.Y;
			float panelW = w * crop.W, panelH = h * crop.H;
			if (level > 0f)
			{
				// the glow: rings of the port's colour and white around the panel, stronger the more it is lit
				for (int ring = 3; ring >= 1; ring--)
				{
					float g = v.Scale * 0.22f * ring;
					Outline(c, panelX - g, panelY - g, panelW + 2 * g, panelH + 2 * g, v.Scale * 0.24f,
						new CssColor(port.R, port.G, port.B, (int)(level * (200 - 50 * ring))));
				}
				Outline(c, panelX - v.Scale * 0.08f, panelY - v.Scale * 0.08f, panelW + v.Scale * 0.16f, panelH + v.Scale * 0.16f, v.Scale * 0.16f,
					new CssColor(255, 255, 255, (int)(230 * level)));
			}
			string panel = taken ? PanelHuman[slot] : PanelClosed[slot];
			if (!c.Image(panel, x, y, w, h, state == ControllerSlots.SlotState.Gone ? new CssColor(150, 150, 150) : CssColor.White))
			{
				CssColor fill = taken ? port.Scale(state == ControllerSlots.SlotState.Gone ? 0.35f : 0.55f) : new CssColor(70, 72, 84);
				c.Rect(x, y, w, h, taken ? port : new CssColor(120, 122, 132));
				c.Rect(x + w * 0.05f, y + h * 0.08f, w * 0.9f, h * 0.88f, fill);
			}
			// Melee's P1-P4 badge (the select screen's hand badges), top left
			float bw = v.Scale * 2.7f * k, bh = v.Scale * 2.18f * k;
			float bx = panelX + v.Scale * 0.55f * k, by = panelY + v.Scale * 0.45f * k;
			if (!c.Image(BadgeKey[slot], bx, by, bw, bh, CssColor.White))
			{
				c.Rect(bx, by, bw, bh, port);
				c.Text(PortWord[slot], bx + bw * 0.5f, by + bh * 0.06f, bh * 0.82f, CssColor.White, 0.5f, true);
			}

			var (pcx, pcy) = v.ToScreen(cx, cy + 2.6f * k);
			// the picture's box at the card's own size: a lit card grows, its picture keeps its whole scale (the stand-in grows with it)
			float picW = v.Scale * ControllersLayout.PictureW, picH = v.Scale * ControllersLayout.PictureH;
			if (taken)
			{
				ControllerKind kd = kind ?? GenericKind;
				int alpha = state == ControllerSlots.SlotState.Gone ? 110 : 255;
				ControllerArt.Draw(c, kd.Family, pcx, pcy, picW, picH, alpha, k);
				var (nx, ny) = v.ToScreen(cx, cy - 3.6f * k);
				float size = v.Scale * 1.2f * k;
				string name = kd.Label;
				float maxW = w * 0.88f;
				if (c.TextWidth(name, size) > maxW)
					size *= maxW / c.TextWidth(name, size);
				c.Text(name, nx, ny, size, CssColor.White, 0.5f, true);
				var (sx, sy) = v.ToScreen(cx, cy - 6.0f * k);
				string status = state == ControllerSlots.SlotState.Gone ? GoneLine : slot == 0 ? KeyboardLine : null;
				if (status != null)
					c.Text(status, sx, sy, v.Scale * 0.95f * k, state == ControllerSlots.SlotState.Gone ? new CssColor(255, 170, 150) : new CssColor(220, 224, 240), 0.5f, true);
				DrawX(c, v, slot, k, cx, cy, s.HoverX == slot);
			}
			else
			{
				if (slot == 0)
				{
					// P1 without a controller still has the keyboard and the mouse (the PC port)
					ControllerArt.Draw(c, ControllerFamily.Keyboard, pcx, pcy, picW, picH, 200, k);
					var (nx, ny) = v.ToScreen(cx, cy - 3.6f * k);
					c.Text(ControllerKinds.Keyboard.Name, nx, ny, v.Scale * 1.1f * k, new CssColor(230, 232, 245), 0.5f, true);
				}
				var (jx, jy) = v.ToScreen(cx, cy - (slot == 0 ? 6.2f : 0.2f) * k);
				float js = v.Scale * 1.25f * k;
				PromptParts.Draw(c, PressA, jx, jy - js * 1.2f, js, new CssColor(235, 238, 255), 0.5f, true, family);
				PromptParts.Draw(c, OrPair, jx, jy + js * 0.2f, js, new CssColor(235, 238, 255), 0.5f, true, family);
				c.Text(EmptyLine, jx, jy + js * 1.6f, js * 0.85f, new CssColor(200, 204, 222), 0.5f, true);
			}
		}

		/// <summary>A rectangle's border, <paramref name="t"/> pixels thick.</summary>
		private static void Outline(ICssCanvas c, float x, float y, float w, float h, float t, CssColor col)
		{
			c.Rect(x, y, w, t, col);
			c.Rect(x, y + h - t, w, t, col);
			c.Rect(x, y + t, t, h - 2 * t, col);
			c.Rect(x + w - t, y + t, t, h - 2 * t, col);
		}

		private static void DrawX(ICssCanvas c, ControllersView v, int slot, float k, float cardCx, float cardCy, bool hover)
		{
			var (ox, oy) = ControllersLayout.XCentre(slot);
			// the X follows the card when it grows
			float xx = cardCx + (ox - cardCx) * k, xy = cardCy + (oy - cardCy) * k;
			var (px, py) = v.ToScreen(xx, xy);
			float r = v.Scale * ControllersLayout.XRadius * k * (hover ? 1.18f : 1f);
			c.Circle(px, py + r * 0.12f, r * 1.08f, new CssColor(0, 0, 0, 120));
			c.Circle(px, py, r, new CssColor(250, 250, 252));
			c.Circle(px, py, r * 0.82f, hover ? new CssColor(236, 60, 60) : new CssColor(196, 36, 40));
			float a = r * 0.42f, t = Math.Max(2f, r * 0.24f);
			c.Line(px - a, py - a, px + a, py + a, t, CssColor.White);
			c.Line(px - a, py + a, px + a, py - a, t, CssColor.White);
		}
	}

	/// <summary>
	/// A line made of words and button pictures (Kenney's Input Prompts Pixel, CC0, the same tiles the hints use), for what the prompt
	/// tokenizer does not read ("LB + RB" pressed together). A canvas without pictures draws the words. Terraria-free.
	/// </summary>
	public static class PromptParts
	{
		public readonly struct Part
		{
			public readonly string Word;
			public readonly PromptKey Key;

			public Part(string word, PromptKey key)
			{
				Word = word;
				Key = key;
			}
		}

		public static Part Text(string s) => new(s, PromptKey.None);

		public static Part Key(PromptKey key, string word) => new(word, key);

		private static bool Picture(PromptFamily family, in Part p, out PromptIcon icon)
		{
			icon = default;
			return p.Key != PromptKey.None && family != PromptFamily.None && PromptAtlas.TryGet(family, p.Key, out icon);
		}

		public static float Width(ICssCanvas c, Part[] parts, float size, PromptFamily family)
		{
			bool pictures = c is IPromptIconCanvas;
			float ih = PromptText.IconHeight(size), w = 0f;
			foreach (Part p in parts)
				w += pictures && Picture(family, p, out PromptIcon icon) ? ih * icon.Aspect + ih * PromptText.GapScale : c.TextWidth(p.Word, size);
			return w;
		}

		/// <summary>The line with its top at <paramref name="y"/>; <paramref name="align"/> as <see cref="ICssCanvas.Text"/>.</summary>
		public static void Draw(ICssCanvas c, Part[] parts, float x, float y, float size, CssColor color, float align, bool outline, PromptFamily family)
		{
			var icons = c as IPromptIconCanvas;
			float ih = PromptText.IconHeight(size);
			float pen = x - Width(c, parts, size, family) * align;
			foreach (Part p in parts)
			{
				if (icons != null && Picture(family, p, out PromptIcon icon) && icons.DrawIcon(icon, pen, y + (size - ih) * 0.5f, ih, color.A))
				{
					pen += ih * icon.Aspect + ih * PromptText.GapScale;
					continue;
				}
				c.Text(p.Word, pen, y, size, color, 0f, outline);
				pen += c.TextWidth(p.Word, size);
			}
		}
	}

	/// <summary>
	/// controller-pictures: a canvas that can draw the controller pictures the mod ships (Assets/UI/Controllers/*.png, pixel art made for
	/// Terrasmash by the project author). The mod's canvas can once a picture is loaded (CssSpriteBatchCanvas, POINT sampled); a canvas without
	/// them (the tests, the headless hosts) is not one, and <see cref="ControllerArt"/> draws its stand-in shapes.
	/// </summary>
	public interface IControllerPictureCanvas
	{
		/// <summary>The picture's size in its own pixels; false when it is not loaded (the caller draws the stand-in).</summary>
		bool PictureSize(ControllerFamily family, out int width, out int height);

		/// <summary>Draws it with its top left at (x, y), <paramref name="scale"/> screen pixels per picture pixel, POINT sampled. False: not drawn.</summary>
		bool DrawPicture(ControllerFamily family, float x, float y, float scale, int alpha);
	}

	/// <summary>
	/// A canvas that knows where a converted picture's visible pixels sit inside the box <see cref="ICssCanvas.Image"/> draws it in, as fractions
	/// of that box. The numbers belong to the player's own conversion (css_layout.json), so they are asked for and never written here.
	/// </summary>
	public interface ICssCropCanvas
	{
		/// <summary>False when the picture is not loaded.</summary>
		bool TryCrop(string key, out float x, out float y, out float w, out float h);
	}

	/// <summary>
	/// controller-pictures: which shipped picture each family draws, and how big. Every picture is 128 x 88 pixel art on a transparent canvas,
	/// centred with a 4 px margin. Terraria-free.
	/// </summary>
	public static class ControllerPictures
	{
		/// <summary>The pictures' folder, as ModContent names it (the mod's Assets/UI/Controllers).</summary>
		public const string Folder = "MeleeTerraria/Assets/UI/Controllers/";

		/// <summary>The size every shipped picture has (the layout's boxes are made for it).</summary>
		public const int Width = 128, Height = 88;

		// by family (index = (int)ControllerFamily: Generic, Xbox, PlayStation, Switch, GameCube, Keyboard), made once
		private static readonly string[] Names = { "generic", "xbox", "playstation", "switch", "gamecube", "keyboard" };
		private static readonly string[] Paths = Array.ConvertAll(Names, n => Folder + n);

		/// <summary>How many pictures there are (one per family).</summary>
		public static int Count => Names.Length;

		/// <summary>The picture's file name without ".png"; a family the mod does not know draws the generic one.</summary>
		public static string Name(ControllerFamily family) => (uint)family < (uint)Names.Length ? Names[(int)family] : Names[0];

		/// <summary>The picture's asset path for ModContent.Request ("MeleeTerraria/Assets/UI/Controllers/xbox").</summary>
		public static string AssetPath(ControllerFamily family) => (uint)family < (uint)Paths.Length ? Paths[(int)family] : Paths[0];

		/// <summary>
		/// The largest WHOLE scale (1, 2, 3 ...) at which a <paramref name="pw"/> x <paramref name="ph"/> picture fits an
		/// <paramref name="areaW"/> x <paramref name="areaH"/> box: every picture pixel is a square of whole screen pixels, so the pixel art stays
		/// crisp. A box smaller than the picture itself (a very small window) gets the fraction that fits, so the picture never spills over the
		/// words around it. 0: nothing to draw.
		/// </summary>
		public static float FitScale(int pw, int ph, float areaW, float areaH)
		{
			if (pw <= 0 || ph <= 0 || !(areaW > 0f) || !(areaH > 0f))
				return 0f;
			float fit = Math.Min(areaW / pw, areaH / ph);
			return fit >= 1f ? MathF.Floor(fit + 1e-4f) : fit; // fit-integer
		}

		/// <summary>The top left corner of a picture centred on (<paramref name="cx"/>, <paramref name="cy"/>), on whole pixels (its pixels stay on the screen's grid).</summary>
		public static (float X, float Y) TopLeft(float cx, float cy, int pw, int ph, float scale)
			=> (MathF.Round(cx - pw * scale * 0.5f), MathF.Round(cy - ph * scale * 0.5f)); // picture-grid
	}

	/// <summary>
	/// controller-pictures: the pictures by family, each one loaded at most ONCE: the first time a card asks for it (on the thread that draws),
	/// never again, a picture that failed included (its cards keep the stand-in). Terraria-free: the mod gives it the loader (ModContent), the
	/// tests a counting one.
	/// </summary>
	public sealed class ControllerPictureCache<T> where T : class
	{
		private readonly Func<ControllerFamily, T> _load;
		private readonly T[] _pictures = new T[ControllerPictures.Count];
		private readonly bool[] _tried = new bool[ControllerPictures.Count];

		public ControllerPictureCache(Func<ControllerFamily, T> load) => _load = load;

		/// <summary>How many times the loader ran.</summary>
		public int Loads { get; private set; }

		/// <summary>The last loader failure (an exception's message), or null.</summary>
		public string LastError { get; private set; }

		/// <summary>The family's picture, loaded the first time it is asked for; null when it did not load (never asked again).</summary>
		public T Get(ControllerFamily family)
		{
			int i = (int)family;
			if ((uint)i >= (uint)_pictures.Length)
				i = (int)ControllerFamily.Generic;
			if (_tried[i]) // load-once
				return _pictures[i];
			_tried[i] = true;
			Loads++;
			try
			{
				_pictures[i] = _load?.Invoke((ControllerFamily)i);
			}
			catch (Exception e)
			{
				_pictures[i] = null;
				LastError = e.Message;
			}
			return _pictures[i];
		}
	}

	/// <summary>
	/// A controller's picture on the Controllers screen: the shipped pixel art (<see cref="ControllerPictures"/>, made for Terrasmash by the
	/// project author) when the canvas has it, at the largest whole scale that fits its box, centred, POINT sampled; otherwise the stand-in
	/// below, drawn with the canvas's own shapes (the first, provisional pictures: kept for a canvas without textures and for a picture that
	/// did not load). The stand-in's shapes are this mod's own; its face buttons are Kenney's tiles of each family (Input Prompts Pixel, CC0,
	/// the same ones the hints use). Xbox: dark body, offset sticks, coloured A B X Y. PlayStation: white DualSense-like body, symmetric sticks,
	/// touchpad, the four symbols. Switch: dark Pro Controller, the printed letters. GameCube: indigo body, the big green A, red B, kidney X / Y,
	/// yellow C-stick. Generic: grey, unlabelled. Keyboard: Kenney's keyboard tile. Terraria-free.
	/// </summary>
	public static class ControllerArt
	{
		private struct Palette
		{
			public CssColor Body, Edge, Grip, Stick, StickTop, Dpad, Accent;
		}

		private static Palette Colors(ControllerFamily f) => f switch
		{
			ControllerFamily.Xbox => new Palette { Body = new(52, 54, 60), Edge = new(14, 14, 18), Grip = new(42, 44, 50), Stick = new(26, 26, 30), StickTop = new(70, 72, 80), Dpad = new(30, 30, 34), Accent = new(16, 124, 16) },
			ControllerFamily.PlayStation => new Palette { Body = new(236, 236, 242), Edge = new(40, 40, 52), Grip = new(226, 226, 234), Stick = new(30, 30, 36), StickTop = new(60, 60, 70), Dpad = new(40, 40, 48), Accent = new(40, 110, 255) },
			ControllerFamily.Switch => new Palette { Body = new(48, 48, 52), Edge = new(12, 12, 14), Grip = new(150, 152, 164), Stick = new(30, 30, 34), StickTop = new(66, 66, 72), Dpad = new(28, 28, 30), Accent = new(230, 230, 236) },
			ControllerFamily.GameCube => new Palette { Body = new(92, 82, 178), Edge = new(30, 24, 70), Grip = new(84, 74, 166), Stick = new(150, 150, 160), StickTop = new(196, 196, 204), Dpad = new(160, 160, 170), Accent = new(250, 214, 40) },
			_ => new Palette { Body = new(112, 116, 128), Edge = new(30, 32, 40), Grip = new(98, 102, 114), Stick = new(36, 36, 42), StickTop = new(80, 82, 92), Dpad = new(44, 44, 50), Accent = new(200, 204, 214) },
		};

		/// <summary>
		/// Draws a <paramref name="family"/> controller centred on (<paramref name="cx"/>, <paramref name="cy"/>) pixels in an
		/// <paramref name="areaW"/> x <paramref name="areaH"/> box: its picture when the canvas has it, at the largest whole scale that fits
		/// (<see cref="ControllerPictures.FitScale"/>); the stand-in otherwise, <paramref name="areaW"/> times <paramref name="grow"/> wide. A lit
		/// card grows (<paramref name="grow"/>), but its picture keeps the scale of the card's own size: a scale that jumped with the highlight
		/// would double the picture for as long as a stick is held.
		/// </summary>
		public static void Draw(ICssCanvas c, ControllerFamily family, float cx, float cy, float areaW, float areaH, int alpha = 255, float grow = 1f)
		{
			if (c is IControllerPictureCanvas pictures && pictures.PictureSize(family, out int pw, out int ph))
			{
				float k = ControllerPictures.FitScale(pw, ph, areaW, areaH); // fit-own-size
				if (k > 0f)
				{
					var (x, y) = ControllerPictures.TopLeft(cx, cy, pw, ph, k);
					if (pictures.DrawPicture(family, x, y, k, alpha)) // picture-first
						return;
				}
			}
			DrawShapes(c, family, cx, cy, areaW * grow, alpha);
		}

		/// <summary>The stand-in: a <paramref name="family"/> controller drawn with shapes, centred on (<paramref name="cx"/>, <paramref name="cy"/>) pixels, <paramref name="w"/> pixels wide.</summary>
		public static void DrawShapes(ICssCanvas c, ControllerFamily family, float cx, float cy, float w, int alpha = 255)
		{
			if (family == ControllerFamily.Keyboard)
			{
				DrawKeyboard(c, cx, cy, w * 0.8f, alpha);   // the keyboard's stand-in was always drawn at 0.8 of a controller's width
				return;
			}
			Palette p = Colors(family);
			CssColor A(CssColor col) => new(col.R, col.G, col.B, col.A * alpha / 255);
			float u = w;   // one unit = the picture's width; +Y down below

			// the body: two lobes, a bridge between them and the grips, an outline pass first
			bool ps = family == ControllerFamily.PlayStation, gc = family == ControllerFamily.GameCube;
			float lobeX = gc ? 0.27f : 0.28f, lobeY = -0.06f, lobeR = gc ? 0.17f : 0.18f;
			float gripX0 = 0.27f, gripY0 = 0.0f, gripX1 = ps ? 0.36f : 0.35f, gripY1 = ps ? 0.30f : 0.26f, gripT = gc ? 0.20f : 0.22f, gripR = gc ? 0.10f : 0.11f;
			float o = Math.Max(1.5f, u * 0.012f);
			for (int pass = 0; pass < 2; pass++)
			{
				float e = pass == 0 ? o : 0f;
				CssColor body = A(pass == 0 ? p.Edge : p.Body), grip = A(pass == 0 ? p.Edge : p.Grip);
				for (int side = -1; side <= 1; side += 2)
				{
					float sgn = side;
					c.Line(cx + sgn * gripX0 * u, cy + gripY0 * u, cx + sgn * gripX1 * u, cy + gripY1 * u, gripT * u + 2 * e, grip);
					c.Circle(cx + sgn * gripX1 * u, cy + gripY1 * u, gripR * u + e, grip);
					c.Circle(cx + sgn * lobeX * u, cy + lobeY * u, lobeR * u + e, body);
				}
				c.Rect(cx - lobeX * u, cy + (lobeY - lobeR) * u - e, 2 * lobeX * u, (lobeR * 2f - 0.04f) * u + 2 * e, body);
				c.Rect(cx - 0.20f * u - e, cy - 0.02f * u, 0.40f * u + 2 * e, 0.16f * u + e, body);
			}
			// shoulder buttons along the top
			for (int side = -1; side <= 1; side += 2)
			{
				float sgn = side;
				c.Line(cx + sgn * 0.36f * u, cy - 0.215f * u, cx + sgn * 0.17f * u, cy - 0.235f * u, 0.045f * u, A(gc && sgn > 0 ? new CssColor(120, 70, 200) : p.Edge));
			}

			switch (family)
			{
				case ControllerFamily.Xbox:
					Stick(c, cx - 0.27f * u, cy - 0.06f * u, u, p, alpha);
					Dpad(c, cx - 0.12f * u, cy + 0.08f * u, u * 0.9f, p, alpha);
					Stick(c, cx + 0.12f * u, cy + 0.08f * u, u, p, alpha);
					Faces(c, PromptFamily.Xbox, cx + 0.27f * u, cy - 0.06f * u, u, alpha);
					c.Circle(cx, cy - 0.15f * u, 0.045f * u, A(new CssColor(200, 200, 210)));
					c.Circle(cx, cy - 0.15f * u, 0.032f * u, A(p.Accent));
					c.Circle(cx - 0.07f * u, cy - 0.06f * u, 0.017f * u, A(new CssColor(150, 150, 160)));
					c.Circle(cx + 0.07f * u, cy - 0.06f * u, 0.017f * u, A(new CssColor(150, 150, 160)));
					break;
				case ControllerFamily.PlayStation:
					Dpad(c, cx - 0.27f * u, cy - 0.06f * u, u * 0.95f, p, alpha);
					Faces(c, PromptFamily.PlayStation, cx + 0.27f * u, cy - 0.06f * u, u, alpha);
					// the touchpad and its light bar, the black centre, the two sticks below
					c.Rect(cx - 0.135f * u, cy - 0.20f * u, 0.27f * u, 0.135f * u, A(new CssColor(30, 30, 38)));
					c.Rect(cx - 0.125f * u, cy - 0.19f * u, 0.25f * u, 0.115f * u, A(new CssColor(214, 214, 224)));
					c.Line(cx - 0.145f * u, cy - 0.19f * u, cx - 0.145f * u, cy - 0.075f * u, 0.012f * u, A(p.Accent));
					c.Line(cx + 0.145f * u, cy - 0.19f * u, cx + 0.145f * u, cy - 0.075f * u, 0.012f * u, A(p.Accent));
					c.Rect(cx - 0.20f * u, cy + 0.0f * u, 0.40f * u, 0.15f * u, A(new CssColor(34, 34, 42)));
					Stick(c, cx - 0.11f * u, cy + 0.08f * u, u, p, alpha);
					Stick(c, cx + 0.11f * u, cy + 0.08f * u, u, p, alpha);
					c.Circle(cx, cy + 0.035f * u, 0.022f * u, A(new CssColor(200, 200, 210)));
					break;
				case ControllerFamily.Switch:
					Stick(c, cx - 0.27f * u, cy - 0.06f * u, u, p, alpha);
					Dpad(c, cx - 0.12f * u, cy + 0.08f * u, u * 0.9f, p, alpha);
					Stick(c, cx + 0.12f * u, cy + 0.08f * u, u, p, alpha);
					Faces(c, PromptFamily.Switch, cx + 0.27f * u, cy - 0.06f * u, u, alpha);
					c.Circle(cx + 0.07f * u, cy - 0.07f * u, 0.026f * u, A(new CssColor(150, 150, 160)));   // home
					c.Rect(cx - 0.095f * u, cy - 0.095f * u, 0.045f * u, 0.045f * u, A(new CssColor(110, 110, 120)));   // capture
					c.Line(cx - 0.12f * u, cy - 0.16f * u, cx - 0.08f * u, cy - 0.16f * u, 0.012f * u, A(p.Accent));   // minus
					c.Line(cx + 0.08f * u, cy - 0.16f * u, cx + 0.12f * u, cy - 0.16f * u, 0.012f * u, A(p.Accent));   // plus
					c.Line(cx + 0.10f * u, cy - 0.18f * u, cx + 0.10f * u, cy - 0.14f * u, 0.012f * u, A(p.Accent));
					break;
				case ControllerFamily.GameCube:
					Stick(c, cx - 0.27f * u, cy - 0.06f * u, u, p, alpha);
					Dpad(c, cx - 0.14f * u, cy + 0.10f * u, u * 0.7f, p, alpha);
					// the C-stick, yellow
					c.Circle(cx + 0.13f * u, cy + 0.10f * u, 0.07f * u, A(new CssColor(40, 34, 90)));
					c.Circle(cx + 0.13f * u, cy + 0.10f * u, 0.045f * u, A(p.Accent));
					GameCubeFaces(c, cx + 0.27f * u, cy - 0.06f * u, u, alpha);
					c.Circle(cx, cy - 0.05f * u, 0.022f * u, A(new CssColor(200, 200, 210)));   // start
					break;
				default:
					Dpad(c, cx - 0.27f * u, cy - 0.06f * u, u * 0.95f, p, alpha);
					Stick(c, cx - 0.11f * u, cy + 0.08f * u, u, p, alpha);
					Stick(c, cx + 0.11f * u, cy + 0.08f * u, u, p, alpha);
					for (int b = 0; b < 4; b++)
					{
						float dx = FaceDx[b] * 0.07f, dy = FaceDy[b] * 0.07f;
						c.Circle(cx + (0.27f + dx) * u, cy + (-0.06f + dy) * u, 0.036f * u, A(p.Edge));
						c.Circle(cx + (0.27f + dx) * u, cy + (-0.06f + dy) * u, 0.028f * u, A(p.Accent));
					}
					break;
			}
		}

		private static void Stick(ICssCanvas c, float x, float y, float u, Palette p, int alpha)
		{
			c.Circle(x, y, 0.075f * u, new CssColor(p.Edge.R, p.Edge.G, p.Edge.B, alpha));
			c.Circle(x, y, 0.062f * u, new CssColor(p.Stick.R, p.Stick.G, p.Stick.B, alpha));
			c.Circle(x, y - 0.006f * u, 0.045f * u, new CssColor(p.StickTop.R, p.StickTop.G, p.StickTop.B, alpha));
		}

		private static void Dpad(ICssCanvas c, float x, float y, float u, Palette p, int alpha)
		{
			float a = 0.055f * u, t = 0.034f * u;
			var edge = new CssColor(p.Edge.R, p.Edge.G, p.Edge.B, alpha);
			var fill = new CssColor(p.Dpad.R, p.Dpad.G, p.Dpad.B, alpha);
			c.Rect(x - a - 1, y - t * 0.5f - 1, 2 * a + 2, t + 2, edge);
			c.Rect(x - t * 0.5f - 1, y - a - 1, t + 2, 2 * a + 2, edge);
			c.Rect(x - a, y - t * 0.5f, 2 * a, t, fill);
			c.Rect(x - t * 0.5f, y - a, t, 2 * a, fill);
		}

		// the face buttons: bottom (Xbox A's place), right, left, top; their keys and plain colours, made once
		private static readonly float[] FaceDx = { 0f, 1f, -1f, 0f }, FaceDy = { 1f, 0f, 0f, -1f };
		private static readonly PromptKey[] FaceKey = { PromptKey.PadA, PromptKey.PadB, PromptKey.PadX, PromptKey.PadY };
		private static readonly CssColor[] PlainPlayStation = { new(60, 120, 230), new(220, 50, 60), new(220, 110, 190), new(40, 170, 120) };
		private static readonly CssColor[] PlainSwitch = { new(70, 70, 76), new(70, 70, 76), new(70, 70, 76), new(70, 70, 76) };
		private static readonly CssColor[] PlainXbox = { new(70, 180, 60), new(220, 50, 50), new(50, 110, 230), new(240, 200, 30) };

		/// <summary>The four face buttons as the family's own Kenney tiles (bottom = Xbox A's place); plain circles without pictures.</summary>
		private static void Faces(ICssCanvas c, PromptFamily family, float x, float y, float u, int alpha)
		{
			float d = 0.074f * u, size = 0.088f * u;
			CssColor[] plain = family == PromptFamily.PlayStation ? PlainPlayStation : family == PromptFamily.Switch ? PlainSwitch : PlainXbox;
			var icons = c as IPromptIconCanvas;
			for (int i = 0; i < FaceKey.Length; i++)
			{
				PromptKey key = FaceKey[i];
				float dx = FaceDx[i] * d, dy = FaceDy[i] * d;
				if (icons != null && PromptAtlas.TryGet(family, key, out PromptIcon icon) && icons.DrawIcon(icon, x + dx - size * 0.5f, y + dy - size * 0.5f, size, alpha))
					continue;
				c.Circle(x + dx, y + dy, size * 0.48f, new CssColor(20, 20, 24, alpha));
				c.Circle(x + dx, y + dy, size * 0.40f, new CssColor(plain[i].R, plain[i].G, plain[i].B, alpha));
			}
		}

		/// <summary>The GameCube's own face: the big green A, the red B down left, the kidney X right and Y on top (Kenney's GameCube tiles).</summary>
		private static void GameCubeFaces(ICssCanvas c, float x, float y, float u, int alpha)
		{
			var icons = c as IPromptIconCanvas;
			void Tile(PromptKey key, float dx, float dy, float size, CssColor plain)
			{
				if (icons != null && PromptAtlas.TryGet(PromptFamily.GameCube, key, out PromptIcon icon)
				    && icons.DrawIcon(icon, x + dx * u - size * u * 0.5f, y + dy * u - size * u * 0.5f, size * u, alpha))
					return;
				c.Circle(x + dx * u, y + dy * u, size * u * 0.48f, new CssColor(20, 20, 24, alpha));
				c.Circle(x + dx * u, y + dy * u, size * u * 0.40f, new CssColor(plain.R, plain.G, plain.B, alpha));
			}
			Tile(PromptKey.PadA, 0f, 0f, 0.11f, new CssColor(40, 190, 90));
			Tile(PromptKey.PadX, -0.085f, 0.055f, 0.07f, new CssColor(220, 50, 50));    // the red B, down left (Xbox X's place on this layout)
			Tile(PromptKey.PadB, 0.09f, -0.02f, 0.07f, new CssColor(200, 200, 210));    // X, right
			Tile(PromptKey.PadY, -0.01f, -0.09f, 0.07f, new CssColor(200, 200, 210));   // Y, top
		}

		/// <summary>P1's keyboard: Kenney's keyboard tile (22, 20), a plain one without pictures.</summary>
		private static void DrawKeyboard(ICssCanvas c, float cx, float cy, float w, int alpha)
		{
			float h = w * 0.5f;
			if (c is IPromptIconCanvas icons && icons.DrawIcon(KeyboardIcon, cx - h * 0.5f, cy - h * 0.5f, h, alpha))
				return;
			c.Rect(cx - w * 0.4f, cy - h * 0.3f, w * 0.8f, h * 0.6f, new CssColor(40, 42, 52, alpha));
			c.Rect(cx - w * 0.38f, cy - h * 0.27f, w * 0.76f, h * 0.54f, new CssColor(220, 222, 232, alpha));
			for (int row = 0; row < 3; row++)
				for (int col = 0; col < 8; col++)
					c.Rect(cx - w * 0.35f + col * w * 0.088f, cy - h * 0.22f + row * h * 0.16f, w * 0.07f, h * 0.12f, new CssColor(120, 124, 140, alpha));
		}

		/// <summary>Kenney's keyboard picture in the tilemap the mod embeds (column 22, row 20).</summary>
		public static readonly PromptIcon KeyboardIcon = new(22, 20);
	}
}
