// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using MeleeTerraria.Common.Multiplayer;

namespace MeleeTerraria.Common.Camera
{
	/// <summary>
	/// The aspect of the game area (decision D01 of INSTRUCCIONES_FUTUROS_AGENTES_TERRASMASH_20261014_V3.md, R02 / R22): 16:9 by
	/// default (Melee's widescreen, the camera's view widened to it), or the new 4:3. Neither changes the user's resolution: the
	/// game area is the largest centred rectangle of that aspect in the backbuffer, black bars around it with the arena anchor.
	/// agent:ans-camera (user's answer, row 22): a 4:3 backbuffer (800x600, 1024x768...) always plays 4:3, whatever the option
	/// says (<see cref="ViewportMath.EffectiveAspect"/>); round 2 (answer 118): except Boss Rush, which always plays 16:9. The native camera's own aspect (73/60, mode 0) is NOT 4:3 and is never
	/// aliased to it.
	/// </summary>
	public enum ViewportAspect
	{
		Widescreen16x9 = 0,
		Standard4x3 = 1,
	}

	/// <summary>
	/// agent:g6-camera-viewport (task g6, V3 "Paquete B"): the ONE per-frame viewport contract every consumer shares: the scene
	/// (Main.screenPosition and the world zoom MeleeCameraSystem writes), the effects, the off-screen magnifier, the HUD, the
	/// black bars, the scissor of Terraria's own world-space interface (health bars, names, markers) and the visibility rectangle
	/// the engine is told (HostVisibility). Immutable; a new one is published per draw by MeleeCameraSystem (the asked camera at
	/// PrepareFrame, then the same frame refined once Terraria's world clamp and the sub-pixel fraction are known: <see cref="Final"/>).
	/// Content rect, scissor, UI scale, origin, frame, spawn and epoch never differ between the two.
	/// Pixels are backbuffer pixels (no UI-scale multiplication); world coordinates are Terraria world pixels (Y down).
	/// THIS FILE IS TERRARIA-FREE (the synthetic tests compile it).
	/// </summary>
	public readonly struct ViewportContract
	{
		/// <summary>Bumps on every discontinuity: a resize, an aspect or UI-scale change, a creation, a teleport, a respawn, the
		/// arena anchor placed or removed (key G). Consumers that keep state across frames (the camera-limit arbiter) reset on it.</summary>
		public readonly uint Epoch;
		/// <summary>EngineSession.Spawns of the camera this frame shows; -1 without an engine camera.</summary>
		public readonly int Spawn;
		/// <summary>The engine frame of the camera snapshot (steps since the creation); 0 without one.</summary>
		public readonly uint Frame;
		/// <summary>The collision origin the engine's units are relative to (CollisionMesh.OriginPx), world pixels.</summary>
		public readonly int OriginPxX, OriginPxY;
		/// <summary>The real backbuffer (GraphicsDevice.PresentationParameters).</summary>
		public readonly int BackBufferWidth, BackBufferHeight;
		/// <summary>Main.screenWidth / Height at the world draw (what the world matrix zooms about).</summary>
		public readonly int ScreenWidth, ScreenHeight;
		/// <summary>The game area: the largest centred rectangle of <see cref="Aspect"/> in the backbuffer.</summary>
		public readonly PixelRect Content;
		public readonly ViewportAspect Aspect;
		/// <summary>Main.UIScale (informative: the contract never multiplies by it).</summary>
		public readonly float UiScale;
		/// <summary>Melee's camera owns this draw's view (the bars are drawn, the world-space HUD is clipped).</summary>
		public readonly bool Active;
		/// <summary>The transform below is the final one of the draw (after Terraria's ClampScreenPositionToWorld).</summary>
		public readonly bool Final;
		/// <summary>The world matrix of the draw: screen = (world - ScreenX - SubPixelX) * Zoom - ScreenWidth / 2 * (Zoom - 1).
		/// ScreenX / Y are the WHOLE-pixel Main.screenPosition, SubPixel the fraction the world matrix adds back (CameraRig.SubPixel).</summary>
		public readonly double Zoom, ScreenX, ScreenY, SubPixelX, SubPixelY;
		/// <summary>Reverse gravity (SpriteViewMatrix.Effects FlipVertically): the world matrix mirrors y about the screen's middle
		/// (y' = ScreenHeight - y) after the zoom; the zoom and the flip both centre on the middle, so the transform is that mirror.</summary>
		public readonly bool FlipY;
		/// <summary>The arena anchor is placed (key G, a match started from the select screen).</summary>
		public readonly bool Anchored;
		/// <summary>Terrasmash's shared Melee camera uses the content picture without an arena anchor (g52). Not the camera-limit
		/// KO option and not the number of humans.</summary>
		public readonly bool CropToContent;

		public ViewportContract(uint epoch, int spawn, uint frame, int originPxX, int originPxY, int backBufferWidth, int backBufferHeight,
			int screenWidth, int screenHeight, PixelRect content, ViewportAspect aspect, float uiScale, bool active, bool final,
			double zoom, double screenX, double screenY, double subPixelX, double subPixelY, bool flipY = false, bool anchored = false, bool cropToContent = false)
		{
			Epoch = epoch; Spawn = spawn; Frame = frame; OriginPxX = originPxX; OriginPxY = originPxY;
			BackBufferWidth = backBufferWidth; BackBufferHeight = backBufferHeight; ScreenWidth = screenWidth; ScreenHeight = screenHeight;
			Content = content; Aspect = aspect; UiScale = uiScale; Active = active; Final = final;
			Zoom = zoom; ScreenX = screenX; ScreenY = screenY; SubPixelX = subPixelX; SubPixelY = subPixelY; FlipY = flipY; Anchored = anchored; CropToContent = cropToContent;
		}

		/// <summary>The physical scissor: the content rectangle clamped to the backbuffer.</summary>
		public PixelRect Scissor => ViewportMath.Clamp(Content, BackBufferWidth, BackBufferHeight);

		/// <summary>True when the content rectangle leaves bars (letterbox or pillarbox) on the backbuffer.</summary>
		public bool HasBars => Content.X > 0 || Content.Y > 0 || Content.X + Content.Width < BackBufferWidth || Content.Y + Content.Height < BackBufferHeight;

		/// <summary>Draw bars when the picture leaves a margin. The anchor draws them only while Melee's camera owns this draw.
		/// Terrasmash's shared frame keeps them on a draw where that camera is briefly inactive (the frame after entry, a KO,
		/// a respawn).</summary>
		public bool Bars => HasBars && ((Active && Anchored) || CropToContent);

		/// <summary>agent:ans-camera (row 23): what the player actually sees, backbuffer pixels: the game area when the bars are drawn,
		/// else the whole backbuffer. The magnifier's edge, the camera-limit KO's picture and the engine's host view use it.</summary>
		public PixelRect Visible => Bars ? Content : new PixelRect(0, 0, Math.Max(0, BackBufferWidth), Math.Max(0, BackBufferHeight));

		/// <summary>True when the transform can be used (sizes and a finite positive zoom).</summary>
		public bool Valid => BackBufferWidth > 0 && BackBufferHeight > 0 && ScreenWidth > 0 && ScreenHeight > 0 && Content.Width > 0 && Content.Height > 0
		                     && Zoom > 0 && double.IsFinite(Zoom) && double.IsFinite(ScreenX) && double.IsFinite(ScreenY);

		public double ContentCenterX => Content.X + Content.Width * 0.5;
		public double ContentCenterY => Content.Y + Content.Height * 0.5;

		/// <summary>World pixel -> backbuffer pixel with this draw's world matrix.</summary>
		public void WorldToScreen(double worldX, double worldY, out double px, out double py)
		{
			px = ViewportMath.ToScreen(worldX, ScreenX, SubPixelX, Zoom, ScreenWidth);
			py = ViewportMath.ToScreen(worldY, ScreenY, SubPixelY, Zoom, ScreenHeight);
			if (FlipY) py = ScreenHeight - py;
		}

		/// <summary>Backbuffer pixel -> world pixel (the inverse of <see cref="WorldToScreen"/>).</summary>
		public void ScreenToWorld(double px, double py, out double worldX, out double worldY)
		{
			if (FlipY) py = ScreenHeight - py;
			worldX = ViewportMath.ToWorld(px, ScreenX, SubPixelX, Zoom, ScreenWidth);
			worldY = ViewportMath.ToWorld(py, ScreenY, SubPixelY, Zoom, ScreenHeight);
		}

		/// <summary>True when the backbuffer pixel lies inside the content rectangle.</summary>
		public bool Contains(double px, double py)
			=> px >= Content.X && px < Content.X + Content.Width && py >= Content.Y && py < Content.Y + Content.Height;

		/// <summary>The content rectangle in world pixels (its corners through the inverse transform; top &lt; bottom whatever the flip).</summary>
		public void ContentWorldRect(out double left, out double top, out double right, out double bottom)
			=> WorldRect(Content, out left, out top, out right, out bottom);

		/// <summary>The content rectangle in Melee units (Y up) about the contract's origin: left &lt; right, bottom &lt; top.</summary>
		public void ContentUnits(out float left, out float right, out float bottom, out float top)
			=> Units(Content, out left, out right, out bottom, out top);

		/// <summary>agent:ans-camera (row 23): <see cref="Visible"/> in world pixels (top &lt; bottom whatever the flip).</summary>
		public void VisibleWorldRect(out double left, out double top, out double right, out double bottom)
			=> WorldRect(Visible, out left, out top, out right, out bottom);

		/// <summary>agent:ans-camera (row 23): <see cref="Visible"/> in Melee units (Y up) about the contract's origin.</summary>
		public void VisibleUnits(out float left, out float right, out float bottom, out float top)
			=> Units(Visible, out left, out right, out bottom, out top);

		private void WorldRect(PixelRect r, out double left, out double top, out double right, out double bottom)
		{
			ScreenToWorld(r.X, r.Y, out left, out double y0);
			ScreenToWorld(r.X + r.Width, r.Y + r.Height, out right, out double y1);
			top = Math.Min(y0, y1);
			bottom = Math.Max(y0, y1);
		}

		private void Units(PixelRect r, out float left, out float right, out float bottom, out float top)
		{
			WorldRect(r, out double l, out double t, out double rr, out double b);
			left = (float)((l - OriginPxX) / CameraRig.PxPerUnit);
			right = (float)((rr - OriginPxX) / CameraRig.PxPerUnit);
			bottom = (float)((OriginPxY - b) / CameraRig.PxPerUnit);
			top = (float)((OriginPxY - t) / CameraRig.PxPerUnit);
		}

		/// <summary>The same frame with the final transform (after Terraria's world clamp): nothing else changes.</summary>
		public ViewportContract WithFinalTransform(double zoom, double screenX, double screenY, double subPixelX, double subPixelY, bool flipY)
			=> new(Epoch, Spawn, Frame, OriginPxX, OriginPxY, BackBufferWidth, BackBufferHeight, ScreenWidth, ScreenHeight, Content, Aspect, UiScale,
			       Active, true, zoom, screenX, screenY, subPixelX, subPixelY, flipY, Anchored, CropToContent);

		public override string ToString()
			=> $"epoch {Epoch} spawn {Spawn} frame {Frame} origin ({OriginPxX},{OriginPxY}); backbuffer {BackBufferWidth}x{BackBufferHeight}, " +
			   $"content {Content} ({Aspect}), ui {UiScale:0.##}; {(Active ? "Melee" : "Terraria")} camera zoom {Zoom:F3} screen ({ScreenX:F1},{ScreenY:F1}) " +
			   $"sub ({SubPixelX:F3},{SubPixelY:F3}){(Final ? " final" : "")}{(Anchored ? " anchored" : "")}";

		// ---------------------------------------------------------------- the published frame

		/// <summary>The contract of the current draw (MeleeCameraSystem publishes it; default before the first draw).</summary>
		public static ViewportContract Current { get; private set; }

		/// <summary>True once a draw published a contract this world (reset by MeleeCameraSystem with its state).</summary>
		public static bool Published { get; private set; }

		internal static void Publish(in ViewportContract c)
		{
			Current = c;
			Published = true;
		}

		internal static void Clear()
		{
			Current = default;
			Published = false;
		}
	}

	/// <summary>The arithmetic of the contract (Terraria-free; the synthetic tests run it).</summary>
	public static class ViewportMath
	{
		public const double Aspect4x3 = 4.0 / 3.0;

		/// <summary>The width/height ratio an aspect option asks for.</summary>
		public static double AspectOf(ViewportAspect a) => a == ViewportAspect.Standard4x3 ? Aspect4x3 : WidescreenMath.Aspect16x9;

		/// <summary>|w/h - aspect| / aspect, as WidescreenMath.AspectError does for 16:9.</summary>
		public static double AspectError(int w, int h, double aspect)
			=> w > 0 && h > 0 ? Math.Abs((double)w / h - aspect) / aspect : double.PositiveInfinity;

		/// <summary>agent:ans-camera (row 22): a 4:3 backbuffer within WidescreenMath.Tolerance (640x480, 800x600, 1024x768, 1600x1200...).</summary>
		public static bool Is4By3(int w, int h) => AspectError(w, h, Aspect4x3) <= WidescreenMath.Tolerance;

		/// <summary>
		/// agent:ans-camera (user's answer, row 22): the aspect actually played. A 4:3 backbuffer always plays 4:3 (it fills the screen,
		/// no bars, and AutoWidescreen16x9 leaves the resolution alone: row 38, "4:3 manda"); any other backbuffer plays the Camera >
		/// Aspect ratio option (16:9 by default).
		/// Round 2 (answer 118, the user: "Forcemos 16:9 en modo boss rush aún con resolución 4:3, pero ojo, solo con este modo"):
		/// <paramref name="forceWidescreen"/> (Boss Rush, MeleeCameraSystem.BossRushWidescreen) plays 16:9 on ANY backbuffer, a 4:3
		/// one (a 16:9 band with bars above and below) and the 4:3 option included; the resolution itself is never touched.
		/// </summary>
		public static ViewportAspect EffectiveAspect(int w, int h, ViewportAspect configured, bool forceWidescreen = false)
			=> forceWidescreen ? ViewportAspect.Widescreen16x9 : Is4By3(w, h) ? ViewportAspect.Standard4x3 : configured;

		/// <summary>g52: the aspect a back buffer plays. Boss Rush (<paramref name="bossRushWidescreen"/>) and the shared Terrasmash
		/// frame force 16:9; every other draw keeps <see cref="EffectiveAspect"/> (row 22).</summary>
		public static ViewportAspect AspectFor(int backW, int backH, ViewportAspect configured, bool bossRushWidescreen, bool sharedFrame)
			=> EffectiveAspect(backW, backH, configured, bossRushWidescreen || sharedFrame);

		/// <summary>Round 2 (answer 118, "solo con este modo"): the one mode that plays 16:9 on any screen, Boss Rush. Every other mode
		/// keeps row 22.</summary>
		public static bool ForcesWidescreen(global::MeleeTerraria.Common.Terrasmash.TerrasmashMode mode)
			=> mode == global::MeleeTerraria.Common.Terrasmash.TerrasmashMode.BossRush;

		/// <summary>
		/// agent:ans-camera (row 24): the rectangle of Melee's full-screen menus (character select, stage select, results, the match
		/// start and end signs): 4:3 only in the 4:3 modes (a 4:3 screen, or the 4:3 option), 16:9 everywhere else; the same game
		/// area as <see cref="ContentRect"/> of the effective aspect, so 16:9 is exactly WidescreenMath.Viewport16x9 as before.
		/// Round 2 (answer 118): <paramref name="forceWidescreen"/> = a Boss Rush screen (its character select, stage select and match
		/// start), 16:9 on any backbuffer.
		/// </summary>
		public static PixelRect MenuRect(int w, int h, ViewportAspect configured, bool forceWidescreen = false)
			=> ContentRect(w, h, EffectiveAspect(w, h, configured, forceWidescreen));

		/// <summary>
		/// The game area: the largest centred rectangle of the aspect in a w x h backbuffer; all of it when the backbuffer already has
		/// that aspect (WidescreenMath.Tolerance, so 1366x768 is 16:9 and 1024x768 / 800x600 are 4:3). 800x600 + 16:9 = 800x450 with
		/// 75 px above and below; 800x600 + 4:3 = the whole screen; 1920x1080 + 4:3 = 1440x1080 with 240 px at each side.
		/// </summary>
		public static PixelRect ContentRect(int w, int h, ViewportAspect a)
		{
			double aspect = AspectOf(a);
			if (w <= 0 || h <= 0)
				return new PixelRect(0, 0, Math.Max(0, w), Math.Max(0, h));
			if (AspectError(w, h, aspect) <= WidescreenMath.Tolerance)
				return new PixelRect(0, 0, w, h);
			if ((double)w / h > aspect)
			{
				int vw = (int)Math.Round(h * aspect);
				return new PixelRect((w - vw) / 2, 0, vw, h);
			}
			int vh = (int)Math.Round(w / aspect);
			return new PixelRect(0, (h - vh) / 2, w, vh);
		}

		/// <summary>
		/// g52: whether this draw paints bars. The published contract wins. While <see cref="WidescreenSystem"/> is waiting for a
		/// resolution change, the backbuffer and <c>Main.screenWidth</c> can disagree for up to <see cref="WidescreenSystem.MaxWaitTicks"/>
		/// ticks; the interface batch is in screen pixels, so a screen that still leaves a margin around the requested frame paints
		/// bars too. <paramref name="frameRequested"/> is the anchor, the shared Terrasmash frame, or the camera-limit backstop.
		/// </summary>
		public static bool BarsOnScreen(bool contractBars, int screenW, int screenH, PixelRect screenContent, bool frameRequested)
		{
			if (contractBars)
				return true;
			if (!frameRequested || screenW <= 0 || screenH <= 0)
				return false;
			return screenContent.X > 0 || screenContent.Y > 0 || screenContent.X + screenContent.Width < screenW || screenContent.Y + screenContent.Height < screenH;
		}

		/// <summary>
		/// g52b: whether this draw paints bars. The anchor and the camera-limit flag ask for the screen margin only when no
		/// contract is published, the contract's camera is active, or <paramref name="screenW"/>/<paramref name="screenH"/> differ
		/// from the contract back buffer (the WidescreenSystem wait). The shared Terrasmash frame and <paramref name="cropToContent"/>
		/// still ask while that camera is inactive. <paramref name="contractBars"/> is <see cref="ViewportContract.Bars"/> and counts
		/// only once a contract is published.
		/// </summary>
		public static bool BarsWanted(bool published, bool contractBars, bool contractActive, int backW, int backH,
			bool anchorActive, bool cameraLimitActive, bool sharedFrame, bool cropToContent,
			int screenW, int screenH, PixelRect screenContent)
		{
			bool placed = anchorActive || cameraLimitActive;
			bool ask = !published || contractActive || screenW != backW || screenH != backH;
			bool frame = (placed && ask) || sharedFrame || (published && cropToContent);
			return BarsOnScreen(published && contractBars, screenW, screenH, screenContent, frame);
		}

		/// <summary>The rectangle clamped to [0, w) x [0, h) (a scissor rectangle must lie inside the render target).</summary>
		public static PixelRect Clamp(PixelRect r, int w, int h)
		{
			int x0 = Math.Clamp(r.X, 0, Math.Max(0, w)), y0 = Math.Clamp(r.Y, 0, Math.Max(0, h));
			int x1 = Math.Clamp(r.X + r.Width, 0, Math.Max(0, w)), y1 = Math.Clamp(r.Y + r.Height, 0, Math.Max(0, h));
			return new PixelRect(x0, y0, Math.Max(0, x1 - x0), Math.Max(0, y1 - y0));
		}

		/// <summary>Terraria's world matrix on one axis (zoom about the screen centre, the sub-pixel fraction): CameraRig.ToScreen.</summary>
		public static double ToScreen(double world, double screenInt, double subPixel, double zoom, int screenSize)
			=> CameraRig.ToScreen(world, screenInt, subPixel, zoom, screenSize);

		/// <summary>The inverse of <see cref="ToScreen"/>.</summary>
		public static double ToWorld(double pixel, double screenInt, double subPixel, double zoom, int screenSize)
			=> (pixel + screenSize * 0.5 * (zoom - 1.0)) / zoom + screenInt + subPixel;
	}
}
