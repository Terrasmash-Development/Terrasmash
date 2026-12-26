// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.Map;
using Terraria.ModLoader;
using Terraria.UI;
using MeleeTerraria.Common.Configs;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.Modes;
using MeleeTerraria.Common.Multiplayer;
using MeleeTerraria.Common.UI.Css;
using MeleeTerraria.Common.UI.Prompts;

namespace MeleeTerraria.Common.Terrasmash
{
	/// <summary>
	/// Melee's stage select, with the Terraria map in it (docs/TERRASMASH_MODES.md): opens after the character select's
	/// Start in the original modes (STOCK, TIME, STAMINA; never in Terrasmash), the world paused, every vanilla layer
	/// (the pointer included) hidden. The ring cursor (Melee's SelectCursor picture when tools/sss_convert has made it
	/// from the user's MnSlMap; a drawn ring otherwise) picks the arena anchor; Final Destination is built there when
	/// the toggle is on and the spot passes the space rule. Confirm hands the plan on to the match start; Back returns
	/// to the character select. The map texture is built when the screen opens from the world and the player's own map:
	/// everything above the surface, and below it only what the player has revealed, down to
	/// <see cref="ExploredDepthRows"/> rows under the surface line.
	/// </summary>
	public class StageSelectSystem : ModSystem
	{
		/// <summary>NOT a time limit any more (review g9 R1 finding 3): the closing waits for the release with focus, however
		/// long. Kept for code that names it.</summary>
		public const int MaxReleaseWaitFrames = 300;
		/// <summary>Rows below the surface line the map texture covers (explored caves deeper than this are not shown).</summary>
		public const int ExploredDepthRows = 300;

		private static Mod _mod;
		private static StageSelectSession _session;
		private static TerrasmashMatchPlan _plan;
		private static Action<TerrasmashMatchPlan> _onConfirm;
		private static Action _onCancel;
		private static bool _closing;
		private static int _closingFrames;
		private static Texture2D _map;
		private static int _mapRows;
		private static CssAssets _assets;
		private static StageCanvas _canvas;
		private static ulong _pollFlip;
		private static int _lastWheel;
		private static bool _wheelKnown;
		private static string _lastMessage;

		public static bool IsOpen => _session != null;

		public override void Load()
		{
			_mod = Mod;
			if (Main.dedServ)
				return;
			On_Main.CanPauseGame += PauseWhileOpen;
			On_Main.DoUpdate_Enter_ToggleChat += NoChatWhileOpen;
			On_Player.ToggleInv += EscapeIsBack;
		}

		public override void Unload()
		{
			if (!Main.dedServ)
			{
				On_Main.CanPauseGame -= PauseWhileOpen;
				On_Main.DoUpdate_Enter_ToggleChat -= NoChatWhileOpen;
				On_Player.ToggleInv -= EscapeIsBack;
			}
			Close();
			CssAssets a = _assets;
			StageCanvas c = _canvas;
			_assets = null;
			_canvas = null;
			if (a != null || c != null)
				Main.QueueMainThreadAction(() => { a?.Dispose(); c?.Dispose(); });
			_mod = null;
		}

		public override void OnWorldUnload() => Close();

		private static void Log(string s) => _mod?.Logger.Info("[stage-select] " + s);

		/// <summary>
		/// Opens for a plan whose mode has an anchor. False when it cannot (not single player, no world, already open).
		/// <paramref name="startTile"/>: where the ring starts (R13, key G's flow: the anchor tile under the feet), else the
		/// player's centre; <paramref name="createFd"/>: the toggle's start, else TerrasmashConfig's default.
		/// </summary>
		public static bool Open(TerrasmashMatchPlan plan, Action<TerrasmashMatchPlan> onConfirm, Action onCancel,
		                        (int X, int Y)? startTile = null, bool? createFd = null)
		{
			if (Main.dedServ || Main.gameMenu || Main.netMode != NetmodeID.SinglePlayer || IsOpen || plan == null)
				return false;
			if (TerrasmashModes.Arena(plan.Mode) != ArenaKind.MapAnchor)
				return false;
			Player p = Main.LocalPlayer;
			if (p == null || !p.active)
				return false;
			_plan = plan;
			_onConfirm = onConfirm;
			_onCancel = onCancel;
			_closing = false;
			_closingFrames = 0;
			_lastMessage = null;
			var world = new TerrasmashWorld();
			int startX = startTile?.X ?? (int)(p.Center.X / 16f), startY = startTile?.Y ?? (int)(p.Center.Y / 16f);
			// A Final Destination of a match in progress goes when this one is confirmed: its tiles do not block the check.
			// big-battlefield: X cycles Big Battlefield, Final Destination and the terrain; the screen starts on Big Battlefield
			// (TerrasmashConfig.BigBattlefieldByDefault, on by default) when a stage is to be built (CreateFinalDestinationByDefault).
			_session = new StageSelectSession(FinalDestinationWorld.ForNewMatch(world), Stages(), DefaultStageIndex(), plan.Mode, startX, startY,
				createFd ?? TerrasmashConfig.Get?.CreateFinalDestinationByDefault ?? true);
			_assets ??= new CssAssets(global::MeleeTerraria.Common.Configs.TerrasmashLocations.StageSelect(TerrasmashConfig.Get?.StageSelectFolder));
			_assets.BeginLoad();
			_assets.TryComplete(Main.graphics.GraphicsDevice);
			BuildMapTexture(world);
			try { MeleeGamepads.Hold(); } catch (Exception) { }
			if (Main.drawingPlayerChat)
				Main.drawingPlayerChat = false;
			_wheelKnown = false;
			Log($"opened: {plan}; map {world.Width}x{_mapRows} of {world.Height} rows (surface {world.Surface:0}); shape {FinalDestinationWorld.FinalDestinationStage.Source}; " +
			    $"ring at tile ({startX}, {startY}){(startTile.HasValue ? " (key G's anchor)" : "")}, stage {_session.StageName}");
			return true;
		}

		/// <summary>big-battlefield: the stages X cycles before the terrain: Big Battlefield, then Final Destination.</summary>
		private static FinalDestinationShape[] Stages() => new[] { FinalDestinationWorld.BigBattlefieldStage, FinalDestinationWorld.FinalDestinationStage };

		/// <summary>big-battlefield: THE default stage: Big Battlefield (index 0) unless TerrasmashConfig.BigBattlefieldByDefault is off (Final Destination).</summary>
		private static int DefaultStageIndex() => TerrasmashConfig.Get?.BigBattlefieldByDefault == false ? 1 : 0;

		/// <summary>The screen again on the same spot, stage, toggle and zoom (a refusal at the commit keeps the player's choice).</summary>
		private static StageSelectSession Again(IArenaWorld world, StageSelectSession s, TerrasmashMatchPlan plan)
			=> new(world, s.Stages, s.StageIndex, plan.Mode, s.AnchorX, s.AnchorY, s.CreateFd) { Zoom = s.Zoom, Day = s.Day, BackHint = s.BackHint };

		private static void Close()
		{
			if (_session == null && _map == null)
				return;
			_session = null;
			_plan = null;
			_onConfirm = null;
			_onCancel = null;
			_closing = false;
			try { MeleeGamepads.Unhold(); } catch (Exception) { }
			Texture2D m = _map;
			_map = null;
			if (m != null)
				Main.QueueMainThreadAction(() => m.Dispose());
		}

		/// <summary>
		/// One pixel per tile: rows above the surface take every tile's own map colour (MapHelper.CreateMapTile: seen or not),
		/// rows at or below it only what the player's map has revealed (Main.Map), black otherwise.
		/// </summary>
		private static void BuildMapTexture(TerrasmashWorld world)
		{
			int w = world.Width;
			int surface = (int)Math.Ceiling(world.Surface);
			_mapRows = Math.Min(world.Height, surface + ExploredDepthRows);
			var px = new Color[w * _mapRows];
			for (int y = 0; y < _mapRows; y++)
			for (int x = 0; x < w; x++)
			{
				Color c;
				if (y < surface)
				{
					MapTile t = Main.Map.IsRevealed(x, y) ? Main.Map[x, y] : MapHelper.CreateMapTile(x, y, 255);
					c = MapHelper.GetMapTileXnaColor(ref t);
				}
				else if (Main.Map.IsRevealed(x, y))
				{
					MapTile t = Main.Map[x, y];
					c = MapHelper.GetMapTileXnaColor(ref t);
				}
				else
					c = Color.Black;
				px[y * w + x] = c;
			}
			_map?.Dispose();
			_map = new Texture2D(Main.graphics.GraphicsDevice, w, _mapRows, false, SurfaceFormat.Color);
			_map.SetData(px);
		}

		// ---------------------------------------------------------------- per frame

		public override void UpdateUI(GameTime gameTime)
		{
			if (Main.dedServ || _session == null)
				return;
			if (Main.gameMenu)
			{
				Close();
				return;
			}
			_assets?.TryComplete(Main.graphics.GraphicsDevice);
			CssView v = View();
			var (mx, my, mw, mh) = StageSelectPainter.MapWindow(v);
			_session.ViewX = mx; _session.ViewY = my; _session.ViewW = mw; _session.ViewH = mh;
			StageInput input = ReadInput();
			PadReleaseMask.WhileOpen();
			if (_closing)
			{
				if (!input.Focus || !MeleeGamepads.LastPollFocused)
					return;
				_closingFrames++;
				if (!AnyHeld(input))
					Finish();
				return;
			}
			_session.Step(input);
			foreach (int s in _session.MenuSounds)
				PlayMenuSound(s);
			string msg = _session.Verdict.Message(_session.CreateFd, _session.Shape.DisplayName);
			if (msg != _lastMessage)
			{
				_lastMessage = msg;
				Log($"ring at tile ({_session.AnchorX}, {_session.AnchorY}), stage {_session.StageName}: {msg}");
			}
			if (_session.Finished)
			{
				_closing = true;
				_closingFrames = 0;
			}
		}

		/// <summary>Every button that closed the screen is up: the plan goes on, or back to the character select.</summary>
		private static void Finish()
		{
			StageSelectSession s = _session;
			TerrasmashMatchPlan plan = _plan;
			Action<TerrasmashMatchPlan> onConfirm = _onConfirm;
			Action onCancel = _onCancel;
			bool confirmed = s.Confirmed;
			if (confirmed)
			{
				// agent:match-env: no original match while a boss fight is on or the Moon Lord is coming (the paused world
				// never cuts a fight short nor pulls a boss into the arena): stay on the screen, nothing built. g59: the
				// reason is the red warning on the map, not a chat line.
				string refusal = Modes.MatchEnvironmentSystem.StartRefusal();
				if (StageBossWarning.BlocksStart(refusal))
				{
					Log("start refused: " + refusal);
					PlayMenuSound(3);   // the menu error sound (3), the same one an invalid spot already uses
					_closing = false;
					_closingFrames = 0;
					_session = Again(FinalDestinationWorld.ForNewMatch(new TerrasmashWorld()), s, plan);
					return;
				}
				if (!s.CreateFd)
				{
					// U18: the terrain's space rule again at the commit, on the world as it is now (the ring's verdict was taken
					// when it moved there); a refusal keeps the screen open and says why, like Final Destination's.
					AnchorCheck now = FinalDestinationPlacement.Check(FinalDestinationWorld.ForNewMatch(new TerrasmashWorld()), s.AnchorX, s.AnchorY, false, FinalDestinationWorld.FinalDestinationStage);
					if (!now.Ok)
					{
						string msg = now.Message(false);
						Log("the arena cannot go here now: " + msg);
						Main.NewText("The arena cannot go here: " + msg, new Color(255, 170, 120));
						PlayMenuSound(3);
						_closing = false;
						_closingFrames = 0;
						_session = Again(FinalDestinationWorld.ForNewMatch(new TerrasmashWorld()), s, plan);
						return;
					}
					Log($"terrain arena: {now.Space?.FloorCells} cells of ground, blast zones reachable {ArenaSpace.Names(now.Space?.Reachable ?? ArenaSpace.Side.None)}");
				}
				plan.AnchorTileX = s.AnchorX;
				plan.AnchorTileY = s.AnchorY;
				plan.CreateFd = s.CreateFd;
				// big-battlefield: the stage built (the terrain plays Final Destination's points)
				FinalDestinationShape stage = s.CreateFd ? s.Shape : FinalDestinationWorld.FinalDestinationStage;
				plan.Stage = stage.Stage;
				// g63: day (noon) or night (midnight). Written onto the live clock only after the real one is saved.
				// Boss Rush does not set it: NightRules already pins midnight, and the screen hides the choice.
				plan.StageDay = s.Day;
				plan.StageTimeSet = StageTimeOfDay.Offers(plan.Mode);
				// The Terrarian's Stock in progress ends before the new arena: P1 gets his place and health back first. Left on, its own watch
				// would take the new match for an interrupted one and end it on the next tick. Another Terrarian Stock takes it over (Start).
				if (TerrarianStock.Active && !(plan.Port0IsTerrarian && plan.Mode == TerrasmashMode.Stock))
					TerrasmashSystem.EndMatch("a new match replaces the Terrarian's");
				// A new arena replaces the match in progress: its Final Destination goes first (play-test round M4: a
				// standing FD used to refuse the new one with "a Final Destination is already standing").
				if (FinalDestinationWorld.Current != null)
					FinalDestinationWorld.RemoveIfPlaced("a new match replaces the one in progress");
				if (plan.CreateFd && !FinalDestinationWorld.Place(plan.AnchorTileX, plan.AnchorTileY, stage, out string why))
				{
					// The world changed under the ring (a tile fell, a liquid flowed): stay on the screen and say so.
					string title = FinalDestinationShape.TitleOf(stage.Stage);
					Log(title + " could not be built: " + why);
					Main.NewText(title + " could not be built here: " + why, new Color(255, 170, 120));
					_closing = false;
					_closingFrames = 0;
					_session = Again(new TerrasmashWorld(), s, plan);
					return;
				}
				var (ax, ay) = FinalDestinationShape.AnchorPixel(plan.AnchorTileX, plan.AnchorTileY);
				if (plan.Port0IsTerrarian && plan.Mode == TerrasmashMode.Stock) TerrarianStock.BeforeMove();
				MeleeModes.PlaceAnchor(new Vector2(ax, ay), plan.Stage);
				MoveLocalPlayerToSpawn(stage, ax, ay);
				Log($"confirmed: {plan}; anchor px ({ax}, {ay})");
			}
			else
				Log("back to the character select");
			PadReleaseMask.Arm();   // as the pause menu's: a fight action still held is not the fighter's
			Close();
			if (confirmed)
				onConfirm?.Invoke(plan);
			else
				onCancel?.Invoke();
		}

		/// <summary>
		/// The local player goes to Final Destination's P1 spawn point (-60, 10) of the anchor; the engine creates the fighter there.
		/// big-battlefield: the stage's P1 spawn point (Big Battlefield: (-40, 47.375), the middle left platform).
		/// </summary>
		private static void MoveLocalPlayerToSpawn(FinalDestinationShape stage, float anchorPxX, float anchorPxY)
		{
			Player p = Main.LocalPlayer;
			if (p == null)
				return;
			var (sx, sy) = stage.Spawns[0];
			// Terrain builds no deck, so y = 10 above the anchor tile can sit inside a hill. The creation uses the same point.
			if (FinalDestinationWorld.Current == null)
				sy = SpawnHeight.TerrainY(new TerrasmashWorld(), anchorPxX, anchorPxY, sx, sy);
			float fx = anchorPxX + sx * Physics.MeleeUnits.ToPixels, fy = anchorPxY - sy * Physics.MeleeUnits.ToPixels;
			p.RemoveAllGrapplingHooks();
			p.position = new Vector2(fx - p.width * 0.5f, fy - p.height);
			p.velocity = Vector2.Zero;
			p.fallStart = (int)(p.position.Y / 16f);
			p.immune = true;
			p.immuneTime = 90;
		}

		/// <summary>agent:ans-camera (row 24): 4:3 only in the 4:3 modes (a 4:3 screen, or Camera > Aspect ratio 4:3), 16:9 otherwise,
		/// exactly as before (MeleeCameraSystem.MenuViewport). Melee's frame (x -32.4..32.4) fits the 4:3 view's +-38.4 units.
		/// Round 2 (answer 118): the stage select of a Boss Rush plan (its own mode: the match has not begun yet) is always 16:9.</summary>
		private static CssView View()
		{
			PresentationParameters pp = Main.graphics.GraphicsDevice.PresentationParameters;
			PixelRect r = global::MeleeTerraria.Common.Camera.MeleeCameraSystem.MenuViewport(pp.BackBufferWidth, pp.BackBufferHeight,
				_plan != null ? global::MeleeTerraria.Common.Camera.ViewportMath.ForcesWidescreen(_plan.Mode) : (bool?)null);
			if (r.Width > 0 && r.Height > 0)
				return new CssView(r.X, r.Y, r.Width, r.Height);
			return CssView.ForBackbuffer(pp.BackBufferWidth, pp.BackBufferHeight);
		}

		private static StageInput ReadInput()
		{
			KeyboardState k = Keyboard.GetState();
			MouseState m = Mouse.GetState();
			bool focus = Main.hasFocus;
			var input = new StageInput { Focus = focus };
			if (!focus)
				return input;
			// Arrows and WASD are the coarse stick. They are not free, so the one-tile step is the D-pad only.
			input.StickX = (k.IsKeyDown(Keys.Right) || k.IsKeyDown(Keys.D) ? 1f : 0f) - (k.IsKeyDown(Keys.Left) || k.IsKeyDown(Keys.A) ? 1f : 0f);
			input.StickY = (k.IsKeyDown(Keys.Up) || k.IsKeyDown(Keys.W) ? 1f : 0f) - (k.IsKeyDown(Keys.Down) || k.IsKeyDown(Keys.S) ? 1f : 0f);
			input.Confirm = k.IsKeyDown(Keys.X) || k.IsKeyDown(Keys.Space) || k.IsKeyDown(Keys.Enter) || m.LeftButton == ButtonState.Pressed;
			input.Cancel = k.IsKeyDown(Keys.Z) || k.IsKeyDown(Keys.Back) || m.RightButton == ButtonState.Pressed;
			input.ToggleFd = k.IsKeyDown(Keys.F);
			bool keyTime = k.IsKeyDown(Keys.V);
			input.ZoomIn = k.IsKeyDown(Keys.PageUp);
			input.ZoomOut = k.IsKeyDown(Keys.PageDown);
			if (_wheelKnown)
				input.Wheel = (m.ScrollWheelValue - _lastWheel) / 120;
			_lastWheel = m.ScrollWheelValue;
			_wheelKnown = true;
			var (px, py) = (m.X, m.Y);
			if (px != _mouseX || py != _mouseY)
			{
				input.PointerMoved = _mouseKnown;
				input.PointerX = px;
				input.PointerY = py;
			}
			_mouseX = px; _mouseY = py; _mouseKnown = true;

			// Controllers: every connected one moves the ring (any player may pick the stage, as in Melee's VS).
			_pollFlip ^= 1;
			MeleeGamepads.Poll(CssHost.PollKeyBase + 2 + _pollFlip);
			ButtonMap map = MenuPad.Map();   // menu-ab: the hint's map; each controller reads its own printed letters below
			// g63 / rv-stage-select: physical Xbox X is the time of day, stripped before the layout maps it (StagePadFold).
			// Where that X was the only Back, Back is the spare button and the hint names it. Where that X was Melee's X
			// (the Xbox layout), the cycle moves to a free face and MenuButtonHints names it. The right stick zooms.
			// The D-pad steps one tile. Aim does not see it here: MeleePlayer returns before the engine reads the pad.
			bool physicalX = false;
			bool offerTime = StageTimeOfDay.Offers(_session.Mode);
			_session.BackHint = StagePadFold.BackHint(offerTime, map);
			for (int i = 0; i < MeleeGamepads.MaxPads; i++)
			{
				if (!MeleeGamepads.IsConnected(i))
					continue;
				StagePadFold.Result fold = StagePadFold.Read(MeleeGamepads.Get(i).Unmapped(), MenuPad.MapForPad(i), offerTime);
				physicalX |= fold.PhysicalX;
				if (Math.Abs(fold.StickX) > Math.Abs(input.StickX)) input.StickX = fold.StickX;
				if (Math.Abs(fold.StickY) > Math.Abs(input.StickY)) input.StickY = fold.StickY;
				if (Math.Abs(fold.ZoomStick) > Math.Abs(input.ZoomStick)) input.ZoomStick = fold.ZoomStick;
				if (fold.NudgeX != 0) input.NudgeX = fold.NudgeX;
				if (fold.NudgeY != 0) input.NudgeY = fold.NudgeY;
				input.Confirm |= fold.Confirm;
				input.Cancel |= fold.Cancel;
				input.ToggleFd |= fold.ToggleFd;
				input.ZoomIn |= fold.ZoomIn;
				input.ZoomOut |= fold.ZoomOut;
			}
			input.ToggleTime = StageTimeOfDay.Button(keyTime, physicalX);
			return input;
		}

		private static int _mouseX, _mouseY;
		private static bool _mouseKnown;

		private static bool AnyHeld(in StageInput i) => i.Confirm || i.Cancel || i.ToggleFd;

		private static void PlayMenuSound(int which)
		{
			ICssSoundSink sink = CssMatchStart.Sound;
			if (sink != null)
			{
				try { sink.PlayMenuSound(which); return; }
				catch (Exception e) { Log($"menu sound {which} failed in the audio piece: {e.Message}"); }
			}
			SoundEngine.PlaySound(which switch { 0 => SoundID.MenuClose, 1 => SoundID.MenuOpen, _ => SoundID.MenuTick });
		}

		// ---------------------------------------------------------------- drawing

		public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
		{
			if (Main.dedServ || _session == null)
				return;
			foreach (GameInterfaceLayer layer in layers)
				layer.Active = false;
			layers.Add(new LegacyGameInterfaceLayer("MeleeTerraria: Stage Select", DrawScreen, InterfaceScaleType.None));
		}

		private static bool DrawScreen()
		{
			StageSelectSession s = _session;
			if (s == null)
				return true;
			try
			{
				_canvas ??= new StageCanvas(new CssSpriteBatchCanvas(Main.spriteBatch, Main.graphics.GraphicsDevice, _assets, new CssTerrariaFont()));
				_canvas.MapTexture = _map;
				PresentationParameters pp = Main.graphics.GraphicsDevice.PresentationParameters;
				s.Buttons = MenuPad.Map();   // menu-ab
				// g59: live for as long as the fight blocks the start, gone the frame it ends. Same sentence as the old chat line.
				s.BossWarning = StageBossWarning.ScreenLine(Modes.MatchEnvironmentSystem.StartRefusal());
				StageSelectPainter.Draw(_canvas, s, View(), pp.BackBufferWidth, pp.BackBufferHeight);
				UI.Prompts.MenuHandSystem.DrawOver();   // controllers-screen: the mouse hand, last
			}
			catch (Exception e)
			{
				Log("drawing failed: " + e);
				_canvas?.Unclip();
			}
			return true;
		}

		// ---------------------------------------------------------------- detours (only while the screen is up)

		private static bool PauseWhileOpen(On_Main.orig_CanPauseGame orig) => orig() || (IsOpen && Main.netMode == NetmodeID.SinglePlayer);

		private static void NoChatWhileOpen(On_Main.orig_DoUpdate_Enter_ToggleChat orig)
		{
			if (!IsOpen) { orig(); return; }
			Main.chatRelease = false;
		}

		private static void EscapeIsBack(On_Player.orig_ToggleInv orig, Player self)
		{
			if (!IsOpen) { orig(self); return; }
			if (_closing)
				return;
			_session.Leave();
			foreach (int snd in _session.MenuSounds)
				PlayMenuSound(snd);
			_closing = true;
			_closingFrames = 0;
		}
	}

	/// <summary>The stage select's canvas: the CSS sprite-batch canvas plus the map texture.</summary>
	public sealed class StageCanvas : IStageCanvas, IPromptIconCanvas, IDisposable
	{
		private readonly CssSpriteBatchCanvas _inner;
		public Texture2D MapTexture;
		/// <summary>Same scissor the map clip began with, so the point-sampled map stays inside the window.</summary>
		private static readonly RasterizerState MapScissor = new() { CullMode = CullMode.None, ScissorTestEnable = true };

		public StageCanvas(CssSpriteBatchCanvas inner) => _inner = inner;

		public void Map(float x, float y, float w, float h, float tx0, float ty0, float tx1, float ty1)
		{
			Texture2D t = MapTexture;
			if (t == null || t.IsDisposed)
				return;
			// Same tile-to-screen as the ring, the outline and the blast box (StageMapPicture). A fractional view draws
			// the whole texel at that tile, not at the window edge.
			StageMapPicture.Placement p = StageMapPicture.Place(x, y, w, h, tx0, ty0, tx1, ty1, t.Width, t.Height);
			if (!p.Visible)
				return;
			var src = new Rectangle(p.SrcX, p.SrcY, p.SrcW, p.SrcH);
			var pos = new Vector2(p.X, p.Y);
			// One pixel a tile. Point sampling keeps that pixel a crisp square while the right stick zooms through fractions.
			// The batch was begun for the map clip (linear, scissor on). Put that back for the outlines and the ring.
			SpriteBatch sb = Main.spriteBatch;
			sb.End();
			sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None, MapScissor, null, Matrix.Identity);
			try
			{
				sb.Draw(t, pos, src, Color.White, 0f, Vector2.Zero, new Vector2(p.ScaleX, p.ScaleY), SpriteEffects.None, 0f);
			}
			finally
			{
				sb.End();
				sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp, DepthStencilState.None, MapScissor, null, Matrix.Identity);
			}
		}

		public void Rect(float x, float y, float w, float h, CssColor c) => _inner.Rect(x, y, w, h, c);
		public void Gradient(float x, float y, float w, float h, CssColor top, CssColor bottom) => _inner.Gradient(x, y, w, h, top, bottom);
		public void Circle(float cx, float cy, float r, CssColor c) => _inner.Circle(cx, cy, r, c);
		public void Ring(float cx, float cy, float r, float thickness, CssColor c) => _inner.Ring(cx, cy, r, thickness, c);
		public void Line(float x0, float y0, float x1, float y1, float thickness, CssColor c) => _inner.Line(x0, y0, x1, y1, thickness, c);
		public void Text(string s, float x, float y, float sizePx, CssColor c, float align, bool outline) => _inner.Text(s, x, y, sizePx, c, align, outline);
		public float TextWidth(string s, float sizePx) => _inner.TextWidth(s, sizePx);
		public bool DrawIcon(PromptIcon icon, float x, float y, float height, int alpha) => _inner.DrawIcon(icon, x, y, height, alpha);
		public bool Image(string key, float x, float y, float w, float h, CssColor tint) => _inner.Image(key, x, y, w, h, tint);
		public void Clip(float x, float y, float w, float h) => _inner.Clip(x, y, w, h);
		public void Unclip() => _inner.Unclip();
		public void Dispose() => _inner.Dispose();
	}

}
