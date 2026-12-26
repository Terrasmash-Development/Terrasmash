// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using ReLogic.Content;
using ReLogic.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.ModLoader;
using MeleeTerraria.Common.Configs;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.Multiplayer;
using MeleeTerraria.Common.UI.Css;

namespace MeleeTerraria.Common.UI.Prompts
{
	/// <summary>
	/// Button icons in the game: loads Kenney's Input Prompts Pixel tilemap (CC0, shipped in the mod as Assets/UI/InputPrompts/tilemap_packed.png) through
	/// ModContent, builds each picture once as its own small texture (so a picture never bleeds into its neighbour tile), decides the family when a prompt
	/// is about to be drawn, at most twice a second, and at once when the controller in use changes (<see cref="PromptStyle.Touch"/>: the Button icons option, else the controller in use) and draws hint lines with pictures where Terraria's own text draws them
	/// (<see cref="DrawBorder"/>). The screens that draw on the CSS canvas get theirs through <see cref="CssSpriteBatchCanvas.PromptTextures"/>.
	/// A missing or damaged tilemap, the option Off, a dedicated server: the family stays None and every hint is the text it always was.
	/// </summary>
	public sealed class InputPrompts : ModSystem
	{
		private const int Side = 16;

		private static Texture2D _atlas;
		private static Color[] _pixels;
		private static bool _failed, _logged;
		private static int _nameMask = -1;
		private static GamepadRoute _nameRoute;
		private static readonly string[] Names = new string[MeleeGamepads.MaxPads];
		private static readonly InputDeviceTracker Tracker = new();
		private static readonly GamepadSample[] PadFrame = new GamepadSample[MeleeGamepads.MaxPads];
		private static readonly PromptSampleClock _sampleClock = new PromptSampleClock();
		private static readonly PromptUiFrames _uiFrames = new PromptUiFrames();
		private static bool _promptDraw;
		private static uint _sampledFrame;
		private static bool _haveSample;
		private static int _p1Pad = -2;
		private static PromptDevice _p1Device = PromptDevice.Both;
		private static KeyboardState _kb;
		private static readonly Dictionary<(PromptIcon, int), Texture2D> Cache = new();
		private static readonly TextureSource Source = new();
		private static readonly BorderSurface Border = new();

		public override void Load()
		{
			if (Main.dedServ)
				return;
			Main.OnPreDraw += BeginPromptDraw;
			Main.OnPostDraw += EndPromptDraw;
			CssSpriteBatchCanvas.PromptTextures = Source;
			PromptStyle.Refresh = Refresh;
			PromptStyle.Sample = Sample;
		}

		public override void Unload()
		{
			CssSpriteBatchCanvas.PromptTextures = null;
			PromptStyle.Refresh = null;
			PromptStyle.Sample = null;
			PromptStyle.Family = PromptFamily.None;
			PromptStyle.PadFamily = PromptFamily.Xbox;
			PromptStyle.Device = PromptDevice.Both;
			Tracker.Reset();
			if (!Main.dedServ)
			{
				Main.OnPreDraw -= BeginPromptDraw;
				Main.OnPostDraw -= EndPromptDraw;
				Main.QueueMainThreadAction(DisposeAll);
			}
		}

		/// <summary>A draw that threw before OnPostDraw must not keep the next tick inside the draw. UpdateUI runs on a pause too.</summary>
		public override void UpdateUI(GameTime gameTime)
		{
			if (!_promptDraw)
				return;
			_uiFrames.Close();
			_promptDraw = false;
		}

		private static void BeginPromptDraw(GameTime gameTime) => _promptDraw = true;

		private static void EndPromptDraw(GameTime gameTime)
		{
			_uiFrames.Close();
			_promptDraw = false;
		}

		private static void DisposeAll()
		{
			foreach (Texture2D t in Cache.Values)
				if (t != null && !t.IsDisposed)
					t.Dispose();
			Cache.Clear();
			_pixels = null;
			_atlas = null;
		}

		/// <summary>Asks one key of the look taken for this frame. A method, not a delegate: a delegate would be an allocation of its own.</summary>
		private static bool IsDown(int key) => _kb.IsKeyDown((Keys)key);

		/// <summary>
		/// One look at the inputs, shared by every reader and drawer of this frame (menu-ab2): the pressed keys are written into one reused buffer.
		/// The frame id is the UI frame (<see cref="PromptUiFrames"/>), the same for this tick's update and its draw, including while the world is paused.
		/// The first press of the other device switches it at once; held buttons, sticks at rest and drift do not count. A window without focus is nobody's input.
		/// </summary>
		public static void Sample()
		{
			if (Main.dedServ)
				return;
			try
			{
				uint frame = _sampleClock.At(_promptDraw ? _uiFrames.Draw() : _uiFrames.Update());
				if (_haveSample && frame == _sampledFrame)
					return;
				_kb = Keyboard.GetState();
				MouseState m = Mouse.GetState();
				if (PromptKeyScan.Begin(frame))
				{
					for (int key = 1; key <= PromptKeyScan.MaxKey; key++)
						if (IsDown(key))
							PromptKeyScan.Add(key);
				}
				PromptKeyScan.Keys(out int[] codes, out int count);
				var keys = new KeyboardMouseFrame
				{
					Keys = codes, KeyCount = count, MouseX = m.X, MouseY = m.Y, Wheel = m.ScrollWheelValue,
					Left = m.LeftButton == ButtonState.Pressed, Right = m.RightButton == ButtonState.Pressed, Middle = m.MiddleButton == ButtonState.Pressed,
				};
				for (int i = 0; i < PadFrame.Length; i++)
					PadFrame[i] = MeleeGamepads.IsConnected(i) ? MeleeGamepads.Get(i).Unmapped() : default;
				PublishAssignments();
				if (Main.hasFocus)
					Tracker.Step(keys, PadFrame);
				// controllers-screen (the user's rule): the prompts follow P1 ONLY, its controller or its keyboard and mouse. Another player's
				// controller, of whatever kind, never changes the buttons the screens show (a hand's own tooltip on the select screen and a
				// pause menu another port opened keep their owner's: MenuPad.ContextOfPort, PauseMenuSystem.OwnerContext).
				PromptDevice p1Device = Tracker.ForPort(0); // p1-only-device
				int p1Pad = Tracker.AssignedPad(0);
				if (p1Pad != _p1Pad || p1Device != _p1Device)
				{
					_p1Pad = p1Pad;
					_p1Device = p1Device;
					PromptStyle.Invalidate();   // P1's controller changed: its family is asked at once
				}
				PromptStyle.Device = p1Device;
				_sampledFrame = frame;
				_haveSample = true;
			}
			catch (Exception e)
			{
				Warn("the input watcher failed: " + e.Message);
			}
		}

		/// <summary>The pad each port actually reads, before the look, so a pad's activity belongs to that port.</summary>
		private static void PublishAssignments()
		{
			if (CssSystem.IsOpen && CssSystem.Session != null)
			{
				CssSession session = CssSystem.Session;
				if (session == null)
					return;
				int n = Math.Min(session.Ports.Length, InputDeviceTracker.PortCount);
				for (int i = 0; i < n; i++)
				{
					CssPort port = session.Ports[i];
					if (port != null)
						Tracker.Assign(i, port.PadIndex);
				}
				return;
			}
			IMeleeMatchSetup setup = MeleeMatchSetup.Current;
			int preferred = MeleeControls.PreferredControllerIndex;
			if (preferred < 0)
				preferred = MeleeControls.LastControllerIndex;
			Tracker.Assign(0, MeleeMatchSetup.ResolveLocalPad(setup, preferred));
			if (setup == null)
				return;
			for (int i = 1; i < InputDeviceTracker.PortCount; i++)
				Tracker.Assign(i, setup.PadOf(i));
		}

		/// <summary>The controller used last, for the menus' hints (-1: none).</summary>
		public static int LastPad => Tracker.LastPad;

		/// <summary>The device a port's prompts speak for (port 0 shares the keyboard and the mouse; the others have their own pad).</summary>
		public static PromptDevice DeviceOfPort(int port) => Tracker.ForPort(port);

		/// <summary>The device of <paramref name="port"/> once its controller is <paramref name="pad"/> (-1: that port has no pad).</summary>
		public static PromptDevice DeviceOfPort(int port, int pad)
		{
			Tracker.Assign(port, pad);
			return Tracker.ForPort(port);
		}

		private static void Refresh()
		{
			try
			{
				ButtonIconChoice choice = ModContent.GetInstance<ControlsConfig>()?.ButtonIcons ?? ButtonIconChoice.Auto;
				// The menus' buttons follow P1's controller whatever the pictures do: Off only takes the pictures away. controllers-screen: P1's,
				// never the controller used last (with mixed controllers the pictures would change at every press of another player).
				int index = Tracker.AssignedPad(0); // p1-only-family
				if (!MeleeGamepads.IsConnected(index))
					index = -1;   // P1 without a controller: the letters every hint already uses (Xbox), never another player's controller
				PromptStyle.PadFamily = FamilyOfPad(index, choice == ButtonIconChoice.Off ? ButtonIconChoice.Auto : choice);
				PromptStyle.Family = choice == ButtonIconChoice.Off || !EnsureAtlas() ? PromptFamily.None : PromptStyle.PadFamily;
			}
			catch (Exception e)
			{
				PromptStyle.Family = PromptFamily.None;
				Warn("button icons off: " + e.Message);
			}
		}

		/// <summary>The family of the controller at <paramref name="pad"/> (the option's pick when it is not Auto; Xbox when none or on the XInput route).</summary>
		public static PromptFamily FamilyOfPad(int pad, ButtonIconChoice choice)
		{
			// present, not only playing: the Controllers screen reads the printed letters of a controller that holds no slot yet; each index has its own API
			bool connected = pad >= 0 && MeleeGamepads.IsPresent(pad);
			bool xinput = MeleeGamepads.RouteOf(pad) == GamepadRoute.XInput;
			// O16-H1: the controller's identity says the family; FNA's GUID only when the identity is unknown
			return PromptDeviceFamilies.Choose(choice, connected, xinput, MeleeGamepads.IdentityOf(pad), connected && !xinput ? NameOf(pad) : null);
		}

		/// <summary>The family a prompt for <paramref name="pad"/> draws (the option decides the pictures: None when Off or the tilemap is missing).</summary>
		public static PromptFamily PictureFamilyOfPad(int pad)
		{
			ButtonIconChoice choice = ModContent.GetInstance<ControlsConfig>()?.ButtonIcons ?? ButtonIconChoice.Auto;
			if (choice == ButtonIconChoice.Off || !EnsureAtlas())
				return PromptFamily.None;
			return FamilyOfPad(pad, choice);
		}

		/// <summary>FNA's GUID of the controller at <paramref name="index"/>, vendor and product inside (asked again only when the set of controllers or the route changed).</summary>
		private static string NameOf(int index)
		{
			if (index < 0 || index >= Names.Length)
				return null;
			int mask = MeleeGamepads.PresentMask;
			GamepadRoute route = MeleeGamepads.Route;
			if (mask != _nameMask || route != _nameRoute)
			{
				_nameMask = mask;
				_nameRoute = route;
				Array.Clear(Names);
			}
			if (Names[index] != null)
				return Names[index];
			try
			{
				Names[index] = GamePad.GetGUIDEXT((PlayerIndex)MeleeGamepads.FnaIndexOf(index)) ?? "";   // the extras are SDL's own devices: FNA's index is index - 4
			}
			catch (Exception)
			{
				Names[index] = "";
			}
			return Names[index];
		}

		private static void Warn(string message)
		{
			if (_logged)
				return;
			_logged = true;
			ModContent.GetInstance<MeleeTerraria>()?.Logger.Warn("[button-icons] " + message);
		}

		/// <summary>Loads the tilemap once. False (and never retried) when it is missing or not 544 x 384.</summary>
		private static bool EnsureAtlas()
		{
			if (_pixels != null && _atlas != null && !_atlas.IsDisposed)
				return true;
			if (_failed)
				return false;
			try
			{
				Texture2D t = ModContent.Request<Texture2D>(PromptAtlas.AssetPath, AssetRequestMode.ImmediateLoad).Value;
				if (t == null || t.Width != PromptAtlas.Width || t.Height != PromptAtlas.Height)
					throw new InvalidOperationException("the tilemap is not " + PromptAtlas.Width + " x " + PromptAtlas.Height);
				var px = new Color[t.Width * t.Height];
				t.GetData(px);
				_atlas = t;
				_pixels = px;
				return true;
			}
			catch (Exception e)
			{
				_failed = true;
				Warn("the tilemap did not load, the hints keep their words: " + e.Message);
				return false;
			}
		}

		/// <summary>One picture as a texture of its own, <paramref name="scale"/> times as big (pixels replicated), a second tile laid over the first when the icon has one.</summary>
		private static Texture2D Build(PromptIcon icon, int scale)
		{
			int w = icon.Cols * Side * scale, h = icon.Rows * Side * scale;
			var data = new Color[w * h];
			int atlasW = PromptAtlas.Width;
			for (int y = 0; y < h; y++)
				for (int x = 0; x < w; x++)
				{
					int sx = x / scale, sy = y / scale;
					Color c = _pixels[(icon.Row * Side + sy) * atlasW + icon.Col * Side + sx];
					if (icon.HasOverlay)
					{
						Color o = _pixels[(icon.OverRow * Side + sy) * atlasW + icon.OverCol * Side + sx];
						// The tilemap's alpha is only ever 0 or 255 and its transparent texels are black (ButtonIconTests reads the file), so laying the
						// overlay over the base is the same whether the pixels came premultiplied or not: a texel is the overlay's, the base's, or the mix below.
						if (o.A == 255)
							c = o;
						else if (o.A != 0)
						{
							int inv = 255 - o.A;   // premultiplied blend, for any partly transparent texel a future tilemap might have
							c = new Color(o.R + c.R * inv / 255, o.G + c.G * inv / 255, o.B + c.B * inv / 255, o.A + c.A * inv / 255);
						}
					}
					data[y * w + x] = c;
				}
			var t = new Texture2D(Main.graphics.GraphicsDevice, w, h);
			t.SetData(data);
			return t;
		}

		private sealed class TextureSource : IPromptTextureSource
		{
			public Texture2D Get(PromptIcon icon, int scale)
			{
				if (_pixels == null && !EnsureAtlas())
					return null;
				var key = (icon, scale);
				if (Cache.TryGetValue(key, out Texture2D t) && t != null && !t.IsDisposed)
					return t;
				t = Build(icon, scale);
				Cache[key] = t;
				return t;
			}
		}

		// ------------------------------------------------------------------ Terraria's own text

		/// <summary>The text surface of <see cref="Utils.DrawBorderString"/>: Mouse Text with its black border, pictures from the same tilemap.</summary>
		private sealed class BorderSurface : IPromptSurface
		{
			public SpriteBatch Batch;
			public DynamicSpriteFont Font;

			public bool CanDrawIcons => PromptStyle.Active && Batch != null;

			public float TextWidth(string s, float size) => Font.MeasureString(s).X * (size / Math.Max(1, Font.LineSpacing));

			public void Text(string s, float x, float y, float size, int r, int g, int b, int a, bool outline)
				=> Utils.DrawBorderString(Batch, s, new Vector2(x, y), new Color(r, g, b, a), size / Math.Max(1, Font.LineSpacing), 0f, 0f);

			public bool Icon(PromptIcon icon, float x, float y, float height, int alpha)
			{
				if (Batch == null || height < 4f || alpha <= 0)
					return false;
				Texture2D t = Source.Get(icon, Math.Clamp((int)Math.Ceiling(height / (Side * icon.Rows)), 1, 4));
				if (t == null || t.IsDisposed)
					return false;
				float w = height * icon.Aspect;
				Batch.Draw(t, new Vector2(MathF.Round(x), MathF.Round(y)), null, Color.White * (Math.Min(255, alpha) / 255f), 0f, Vector2.Zero,
					new Vector2(w / t.Width, height / t.Height), SpriteEffects.None, 0f);
				return true;
			}
		}

		/// <summary>The size <see cref="DrawBorder"/> gives a line: Terraria's own measure when no picture applies, the pictures counted when they do.</summary>
		public static Vector2 MeasureBorder(string text, float scale, float maxWidth = 0f)
		{
			PromptStyle.Touch();
			DynamicSpriteFont font = FontAssets.MouseText.Value;
			Vector2 plain = font.MeasureString(text) * scale;
			if (!PromptStyle.Active)
				return plain;
			Border.Batch = Main.spriteBatch;
			Border.Font = font;
			float size = font.LineSpacing * scale;
			bool pictures = PromptText.Measure(Border, text, size, maxWidth, null, out float lineSize, out float width);
			Border.Batch = null;
			return pictures ? new Vector2(width, plain.Y * lineSize / Math.Max(1f, size)) : plain;
		}

		/// <summary>
		/// <see cref="Utils.DrawBorderString"/> for a hint line: a control the line names is its picture when it has one (same anchors: 0.5 centres).
		/// <paramref name="maxWidth"/> above 0 shrinks the line to fit. Exactly the old call when no picture applies.
		/// <paramref name="zoom"/> is 1 for screen-space callers (pause, the anchor, CSS, Controllers, the HUD). A world prompt passes the
		/// Game-layer zoom so the icon is rounded in on-screen pixels; the line's scale is still the caller's.
		/// </summary>
		public static void DrawBorder(SpriteBatch sb, string text, Vector2 pos, Color color, float scale, float anchorX, float anchorY, float maxWidth = 0f, PromptContext? ctx = null, float zoom = 1f)
		{
			PromptStyle.Touch();
			DynamicSpriteFont font = FontAssets.MouseText.Value;
			Border.Batch = sb;
			Border.Font = font;
			try
			{
				float size = font.LineSpacing * scale;
				// menu-ab: a line with pictures is drawn bigger (PromptText.Boost) and shrunk to fit maxWidth; a line without is exactly the old call.
				// A context draws that port's family even when the global one is still the previous controller's.
				bool pictures = ctx.HasValue ? ctx.Value.Family != PromptFamily.None : PromptStyle.Active;
				if (!pictures || !PromptText.Measure(Border, text, size, maxWidth, ctx, out _, out float width, zoom))
				{
					Utils.DrawBorderString(sb, text, pos, color, scale, anchorX, anchorY);
					return;
				}
				float height = font.MeasureString(text).Y * scale;
				PromptText.Draw(Border, text, pos.X - width * anchorX, pos.Y - height * anchorY, size, color.R, color.G, color.B, color.A, 0f, true, maxWidth, ctx, zoom);
			}
			finally
			{
				Border.Batch = null;
			}
		}
	}
}
