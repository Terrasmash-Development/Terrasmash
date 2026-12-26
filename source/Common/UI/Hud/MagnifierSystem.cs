// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.ModLoader;
using Terraria.UI;
using MeleeTerraria.Common.Camera;
using MeleeTerraria.Common.Configs;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Modes;
using MeleeTerraria.Common.Multiplayer;
using MeleeTerraria.Common.Physics;
using MeleeTerraria.Common.Players;
using MeleeTerraria.Common.Rendering;
using MeleeTerraria.Common.UI.Css;

namespace MeleeTerraria.Common.UI.Hud
{
	/// <summary>
	/// Melee's off-screen magnifier in Terraria (docs/RENDER_BUGS.md "Encuadre y lupa"; ifmagnify.c): one bubble per fighter
	/// that Melee's camera has off screen, at the screen's edge, with the fighter drawn small inside and an arrow towards it.
	///  - WHEN: with MTB 2.25, the final Terraria view and visible body bounds (HostVisibility), without a delayed bit.
	///    Older DLLs retain the engine's own magnifier bit (mtb_read_camera_offscreen) of the step BEFORE the last one, for a fighter that
	///    can still be magnified after the last step (MagnifierMath.ShownBits: Melee's magnifier camera renders before the match
	///    camera, so frame N's bubble is frame N-1's off-screen test; agent:hud-fix), only while the screen shows Melee's camera
	///    (CameraSource.Melee): the arena and the original modes. Exploring, the follow mode turns the magnifier off in the
	///    engine (MTB_CAMF_NO_OFFSCREEN).
	///  - WHERE: <see cref="MagnifierMath.Place"/> on the fighter's screen_pos, through the HUD camera of the Melee HUD
	///    (the 16:9 view's height = 2 * HalfHeight units), like the percent panels.
	///  - WHAT: the "lupe" model of the user's IfAll file (<see cref="MagnifierModel"/>), the port's colour, the stage's nine
	///    magnifier colours (GrNLa.dat) blended by the camera bounds, and the fighter's image from the 3D renderer
	///    (FighterRenderer's view of that slot) in a picture of the model's texture size.
	/// The pictures are drawn in Main.OnPreDraw (subscribed after FighterRenderer's, so its views of this draw exist), the
	/// bubbles in their own interface layer under the Melee HUD (the timer is drawn over a bubble, as in Melee). Any failure
	/// turns the magnifier off until the mod reloads, with one line in client.log; it never takes the draw down.
	/// </summary>
	public sealed class MagnifierSystem : ModSystem
	{
		public const string LayerName = "MeleeTerraria: Off-screen Magnifier";
		private const int MaxSlots = 4;

		private sealed class Bubble
		{
			public bool Shown;
			public MagnifierMath.Bubble Place;
			public RenderTarget2D Picture;
			public Color Port;
			public bool WithFighter;
			public bool NativePoint;
			public float TargetX, TargetY;
		}

		private static readonly Bubble[] Bubbles = { new(), new(), new(), new() };
		private static MagnifierModel _model;
		private static string _modelDir;
		private static MagnifierColor[] _colors;
		private static string _colorsFrom;
		private static MagnifierPainter _painter;
		private static SpriteBatch _sb;
		private static bool _hooked, _broken, _stepHooked;
		/// <summary>The engine's bits after the previous step, and the bits this frame's bubbles are drawn for (OnAfterStep).</summary>
		private static int _bitsPrevStep, _bitsShown;
		private static long _shownFrames;
		private static readonly HashSet<string> Said = new();

		private static void Log(string m) => ModContent.GetInstance<MeleeTerraria>()?.Logger.Info("[magnifier] " + m);

		private static void LogOnce(string key, string m)
		{
			if (Said.Add(key)) Log(m);
		}

		public override void PostSetupContent()
		{
			if (Main.dedServ)
				return;
			// After every Load: FighterRenderer subscribed its OnPreDraw there, so this one runs after it in the same draw.
			// Render targets must be prepared before the world: rebinding a discard backbuffer in the UI erases it.
			Main.OnPreDraw += OnPreDraw;
			_hooked = true;
			// Also after every Load: MeleeCameraSystem's AfterStep (Load) has read this step's bits when this one runs.
			EngineDriver.AfterStep += OnAfterStep;
			_stepHooked = true;
		}

		/// <summary>
		/// One engine step: the bubbles of the frames until the next step are the slots off screen after the PREVIOUS step that
		/// can still be magnified now (ftLib_CanBeMagnified: not in the Dead states nor asleep), MagnifierMath.ShownBits.
		/// </summary>
		private static void OnAfterStep(Player p, EngineSession s)
		{
			try
			{
				int can = 0;
				for (int k = 0; k < MaxSlots; k++)
					if (MeleeCore.ReadStateSlot(k, out MtbFighterState st) >= 0 && st.Exists != 0 && MagnifierMath.CanBeMagnified(st.ActionState))
						can |= 1 << k;
				_bitsShown = MagnifierMath.ShownBits(_bitsPrevStep, can);
				_bitsPrevStep = MeleeCameraSystem.OffscreenBits;
			}
			catch (Exception e)
			{
				_bitsShown = _bitsPrevStep = 0;
				LogOnce("stepfail", "the magnifier's step bookkeeping failed (no bubbles this step): " + e.Message);
			}
		}

		public override void Unload()
		{
			if (_hooked)
				Main.OnPreDraw -= OnPreDraw;
			_hooked = false;
			if (_stepHooked)
				EngineDriver.AfterStep -= OnAfterStep;
			_stepHooked = false;
			_bitsPrevStep = _bitsShown = 0;
			MagnifierPainter painter = _painter;
			SpriteBatch sb = _sb;
			var pictures = new List<RenderTarget2D>();
			foreach (Bubble b in Bubbles)
			{
				if (b.Picture != null) pictures.Add(b.Picture);
				b.Picture = null;
				b.Shown = false;
			}
			_painter = null;
			_sb = null;
			_model = null;
			_modelDir = null;
			_colors = null;
			_colorsFrom = null;
			if (painter != null || sb != null || pictures.Count > 0)
				Main.QueueMainThreadAction(() =>
				{
					painter?.Dispose();
					sb?.Dispose();
					foreach (RenderTarget2D rt in pictures) rt.Dispose();
				});
		}

		public override void OnWorldLoad()
		{
			Hide();
			_bitsPrevStep = _bitsShown = 0;
		}

		public override void OnWorldUnload()
		{
			Hide();
			_bitsPrevStep = _bitsShown = 0;
		}

		private static void Hide()
		{
			foreach (Bubble b in Bubbles)
				b.Shown = false;
		}

		public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
		{
			var layer = new LegacyGameInterfaceLayer(LayerName, DrawLayer, InterfaceScaleType.None);
			int hud = layers.FindIndex(l => l.Name == "MeleeTerraria: Percent HUD");
			int index = hud >= 0 ? hud : layers.FindIndex(l => l.Name == "Vanilla: Mouse Text");
			if (index >= 0)
				layers.Insert(index, layer);
			else
				layers.Add(layer);
		}

		/// <summary>ifMagnify_IsHUDVisible: the Melee HUD is up (from "GO!", not hidden, not on the select screen).</summary>
		private static bool HudUp()
		{
			if (Main.gameMenu || Main.hideUI || !CssMatchStart.HudVisible || CssMatchStart.ScreenOpen)
				return false;
			if (HudConfig.Get?.ShowMeleeHud == false)
				return false;
			Player p = Main.LocalPlayer;
			return p != null && p.active && p.GetModPlayer<MeleePlayer>().MeleeModeActive;
		}

		// ------------------------------------------------------------------------------------------------- the pictures

		private static void OnPreDraw(GameTime gameTime)
		{
			Hide();
			if (_broken || Main.dedServ)
				return;
			try
			{
				if (!HudUp() || !EngineConfig.Enabled)
					return;
				// Prepare every eligible host fighter; the final interface view decides which pictures to show.
				int bits = HostVisibility.UsesHostView ? 0xF : _bitsShown;
				CameraFrame frame = MeleeCameraSystem.Frame;
				if (bits <= 0 || !frame.Active || (!HostVisibility.UsesHostView && frame.Source != CameraSource.Melee))
					return;
				CameraSnapshot snap = MeleeCameraSystem.StepSnapshot;
				EngineSession s = EngineDriver.Session;
				if (s == null || (!HostVisibility.UsesHostView && (!snap.Valid || snap.Spawn != s.Spawns)))
					return;
				string files = FilesDir();
				if (!EnsureModel(files))
					return;
				EnsureColors(files);
				GraphicsDevice gd = Main.instance.GraphicsDevice;
				RenderTargetBinding[] prevRt = gd.GetRenderTargets();
				BlendState pb = gd.BlendState;
				DepthStencilState pd = gd.DepthStencilState;
				RasterizerState pr = gd.RasterizerState;
				SamplerState ps = gd.SamplerStates[0];
				Viewport pv = gd.Viewport;
				Rectangle psc = gd.ScissorRectangle;
				try
				{
					_painter ??= new MagnifierPainter(gd);
					_sb ??= new SpriteBatch(gd);
					for (int k = 0; k < MaxSlots; k++)
						if ((bits & (1 << k)) != 0)
							Prepare(gd, k, snap, files);
				}
				finally
				{
					gd.SetRenderTargets(prevRt);
					gd.BlendState = pb; gd.DepthStencilState = pd; gd.RasterizerState = pr; gd.SamplerStates[0] = ps;
					gd.Viewport = pv; gd.ScissorRectangle = psc;
				}
			}
			catch (Exception e)
			{
				_broken = true;
				Hide();
				Log("the off-screen magnifier failed and is off until the mod reloads: " + e);
			}
		}

		private static string FilesDir()
		{
			var ec = ModContent.GetInstance<EngineConfig>();
			return global::MeleeTerraria.Common.Configs.TerrasmashLocations.Files(ec?.MeleeFilesDir);
		}

		private static bool EnsureModel(string files)
		{
			if (_modelDir == files)
				return _model != null;
			_modelDir = files;
			_model = MagnifierModel.TryLoad(files, out string why);
			Log(_model != null ? "bubble model: " + _model.Summary
			                   : $"the bubble model ({MagnifierModel.SymbolName} in {MagnifierModel.FileName}) is not readable in {files} ({why}): no off-screen magnifier");
			return _model != null;
		}

		private static void EnsureColors(string files)
		{
			if (_colorsFrom == files)
				return;
			_colorsFrom = files;
			byte[] rgba = StageCameraFile.TryReadMagnifierColors(Path.Combine(files, StageCameraFile.FinalDestinationFile), out string why);
			if (rgba == null)
			{
				_colors = null;
				Log($"Final Destination's magnifier colours are not readable ({why}): the pictures are erased with black");
				return;
			}
			_colors = new MagnifierColor[9];
			for (int i = 0; i < 9; i++)
				_colors[i] = new MagnifierColor(rgba[4 * i], rgba[4 * i + 1], rgba[4 * i + 2], rgba[4 * i + 3]);
			Log("Final Destination's magnifier colours: " + string.Join(" ", _colors));
		}

		/// <summary>Stage_GetCamBounds*Offset: the arena's camera points 0x95 / 0x96 (engine units), else the dummy range.</summary>
		private static MagnifierMath.CamBounds Bounds()
		{
			var pts = MeleeModes.AppliedPoints;
			if (pts != null && StageFile.TryGet(pts, 0x95, out var a) && StageFile.TryGet(pts, 0x96, out var b))
				return new MagnifierMath.CamBounds(Math.Min(a.X, b.X), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y), Math.Min(a.Y, b.Y));
			return MagnifierMath.CamBounds.Dummy;
		}

		private static void Prepare(GraphicsDevice gd, int k, in CameraSnapshot snap, string files)
		{
			MeleeCameraNative.MtbCameraState c = snap.State;
			int sx = k == 0 ? c.Screen0X : k == 1 ? c.Screen1X : k == 2 ? c.Screen2X : c.Screen3X;
			int sy = k == 0 ? c.Screen0Y : k == 1 ? c.Screen1Y : k == 2 ? c.Screen2Y : c.Screen3Y;
			float bx = k == 0 ? c.Subject0X : k == 1 ? c.Subject1X : k == 2 ? c.Subject2X : c.Subject3X;
			float by = k == 0 ? c.Subject0Y : k == 1 ? c.Subject1Y : k == 2 ? c.Subject2Y : c.Subject3Y;
			// The AABB decides visibility, not the magnifier camera's target (CmSubject.bone_pos).
			bool nativePoint = snap.Valid && snap.Spawn == EngineDriver.Session?.Spawns;
			if (HostVisibility.UsesHostView && !nativePoint && FighterRenderer.TryGetFighterView(k, out RenderView body) && body.HasBodyBounds)
			{
				bx = (body.BodyBounds.Left + body.BodyBounds.Right) * 0.5f;
				by = (body.BodyBounds.Bottom + body.BodyBounds.Top) * 0.5f;
			}
			if (!float.IsFinite(bx) || !float.IsFinite(by))
				return;
			if (MeleeCore.ReadStateSlot(k, out MtbFighterState st) < 0 || st.Exists == 0 || !MagnifierMath.CanBeMagnified(st.ActionState))
				return;
			int fk = st.FighterKind;
			string code = fk >= 0 && fk < FighterRenderer.CodeByFighterKind.Length ? FighterRenderer.CodeByFighterKind[fk] : null;
			if (code == null)
				return;
			float boxZ = FighterCameraBox.ForwardExtent(files, code, out string why);
			if (!float.IsFinite(boxZ))
			{
				LogOnce("box" + code, $"Pl{code}.dat's camera box is not readable ({why}): no magnifier for that fighter");
				return;
			}
			Bubble b = Bubbles[k];
			int w = _model.PictureWidth, h = _model.PictureHeight;
			if (b.Picture == null || b.Picture.IsDisposed || b.Picture.Width != w || b.Picture.Height != h)
			{
				b.Picture?.Dispose();
				b.Picture = new RenderTarget2D(gd, w, h, false, SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.PreserveContents);
			}
			MagnifierColor ec = _colors != null ? MagnifierMath.EraseColor(bx, by, Bounds(), _colors) ?? default : new MagnifierColor(0, 0, 0, 255);
			var erase = new Color(ec.R, ec.G, ec.B, ec.A);
			float halfX = MagnifierMath.OrthoHalf(w, boxZ), halfY = MagnifierMath.OrthoHalf(h, boxZ);
			Texture2D src = null;
			float cx = 0f, cy = 0f, density = 0f;
			if (FighterRenderer.TryGetFighterView(k, out RenderView v) && !v.Empty && v.Rt != null && !v.Rt.IsDisposed && v.DrawScale > 0f)
			{
				src = v.Rt;
				cx = v.CxU;
				cy = v.CyU;
				density = MeleeUnits.ToPixels / v.DrawScale;   // DrawView: texels per unit = 3.5 * zoom, DrawScale = 1 / zoom
			}
			_painter.RenderPicture(gd, _sb, b.Picture, erase, src, cx, cy, density, bx, by, halfX, halfY);
			b.Place = MagnifierMath.Place(sx, sy);
			b.NativePoint = nativePoint;
			b.TargetX = bx; b.TargetY = by;
			HudColor port = HudMath.PortColor(HudSystem.ColorIndexOfSlot(k));   // the slot's PORT colour (HudPorts), grey for a CPU
			b.Port = new Color(port.R, port.G, port.B);
			b.WithFighter = src != null;
			b.Shown = true;
			if (_shownFrames++ == 0)
				Log($"first bubble: slot {k} ({code}), screen ({sx}, {sy}), {b.Place}, camera box z {boxZ}, picture {w}x{h} " +
				    $"({halfX:F2} units half width), erase {ec}, fighter image {(src != null ? "from the 3D view" : "none (not drawn this frame)")}");
		}

		// ------------------------------------------------------------------------------------------------- the bubbles

		/// <summary>The bubbles are drawn opaque, one over another: those that would cover each other slide apart along the edge.</summary>
		private static void SeparateBubbles()
		{
			if (_model == null)
				return;
			Span<MagnifierMath.Bubble> places = stackalloc MagnifierMath.Bubble[MaxSlots];
			int n = 0;
			foreach (Bubble b in Bubbles)
				if (b.Shown)
					places[n++] = b.Place;
			if (n < 2)
				return;
			PresentationParameters pp = Main.instance.GraphicsDevice.PresentationParameters;
			int bw = pp.BackBufferWidth > 0 ? pp.BackBufferWidth : Main.screenWidth, bh = pp.BackBufferHeight > 0 ? pp.BackBufferHeight : Main.screenHeight;
			HudView hv = HudSystem.View(bw, bh);
			PixelRect seen = MeleeCameraSystem.VisibleRectFor(bw, bh);
			HostMagnifierMath.Separate(places.Slice(0, n), 2f * _model.DrawnRadius(), seen.X, seen.Y, seen.Width, seen.Height,
			                           hv.X, hv.Y, hv.W, hv.H, HudSystem.Layout.HalfHeight);
			n = 0;
			foreach (Bubble b in Bubbles)
				if (b.Shown)
					b.Place = places[n++];
		}

		private static bool DrawLayer()
		{
			if (_broken || Main.dedServ || !HudUp() || !EngineConfig.Enabled) { Hide(); return true; }
			// Only visibility uses the final host matrix here. Never switch render targets after the world is drawn.
			if (HostVisibility.UsesHostView)
			{
				int bits = HostVisibility.Publish(EngineDriver.Session);
				if (bits < 0) bits = 0;
				// agent:g6-camera-viewport (N13): Terrasmash with 2+ humans has no stage points, so the engine's bit is off (follow
				// mode); the host-side test of CameraLimitSystem against the same game area gives those bubbles.
				bits |= CameraLimitSystem.OffscreenBits;
				// agent:ans-camera (URGENT): the phantom victim (MeleeCore.HiddenSlot) never has a bubble
				if (MeleeCore.HiddenSlot > 0) bits &= ~(1 << MeleeCore.HiddenSlot);
				for (int k = 0; k < MaxSlots; k++)
				{
					Bubble b = Bubbles[k];
					b.Shown &= bits > 0 && (bits & (1 << k)) != 0;
					if (b.Shown)
					{
						// agent:g6-camera-viewport (R02 / R24): the bubble rides the edge of the viewport contract's game area (16:9 by
						// default, or 4:3), placed from the fighter's camera point through this draw's world matrix; never Melee's 4:3
						// placement inside a wider picture, never the bars.
						Vector2 world = EngineDriver.UnitsToWorld(b.TargetX, b.TargetY);
						ViewportContract c = ViewportContract.Current;
						double px, py;
						if (ViewportContract.Published && c.Valid)
							c.WorldToScreen(world.X, world.Y, out px, out py);
						else
						{
							Vector2 screen = Vector2.Transform(world - Main.screenPosition, Main.GameViewMatrix.TransformationMatrix);
							px = screen.X; py = screen.Y;
						}
						PresentationParameters ppv = Main.instance.GraphicsDevice.PresentationParameters;
						int vbw = ppv.BackBufferWidth > 0 ? ppv.BackBufferWidth : Main.screenWidth, vbh = ppv.BackBufferHeight > 0 ? ppv.BackBufferHeight : Main.screenHeight;
						HudView hv = HudSystem.View(vbw, vbh);
						// agent:ans-camera (row 23): the bubble rides the edge of what the player SEES (the game area with the arena
						// anchor's bars, the whole screen while exploring in Terrasmash); its size stays the HUD's (the game area's height).
						PixelRect seen = MeleeCameraSystem.VisibleRectFor(vbw, vbh);
						b.Place = HostMagnifierMath.PlaceInRect((float)px, (float)py, seen.X, seen.Y, seen.Width, seen.Height, hv.X, hv.Y, hv.W, hv.H, HudSystem.Layout.HalfHeight);
					}
				}
				SeparateBubbles();
			}
			if (_broken || _model == null || _painter == null)
				return true;
			bool any = false;
			foreach (Bubble b in Bubbles)
				any |= b.Shown;
			if (!any || !HudUp())
				return true;
			SpriteBatch sb = Main.spriteBatch;
			GraphicsDevice gd = Main.instance.GraphicsDevice;
			bool ended = false;
			try
			{
				PresentationParameters pp = gd.PresentationParameters;
				int bw = pp.BackBufferWidth > 0 ? pp.BackBufferWidth : Main.screenWidth;
				int bh = pp.BackBufferHeight > 0 ? pp.BackBufferHeight : Main.screenHeight;
				HudView view = HudSystem.View(bw, bh);
				float halfHeight = HudSystem.Layout.HalfHeight;
				sb.End();
				ended = true;
				foreach (Bubble b in Bubbles)
					if (b.Shown)
						_painter.DrawBubble(gd, _model, b.Picture, view.X, view.Y, view.W, view.H, halfHeight, b.Place.HudX, b.Place.HudY,
						                    b.Place.ArrowRadians, b.Port, bw, bh);
			}
			catch (Exception e)
			{
				_broken = true;
				Hide();
				Log("the off-screen magnifier failed and is off until the mod reloads: " + e);
			}
			finally
			{
				// Back to what the interface layer began with (InterfaceScaleType.None).
				if (ended)
					sb.Begin(SpriteSortMode.Deferred, null, null, null, null, null, Matrix.Identity);
			}
			return true;
		}
	}
}
