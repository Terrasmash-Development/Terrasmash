// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework.Graphics;
using Newtonsoft.Json.Linq;
using Terraria;
using Terraria.ModLoader;
using MeleeTerraria.Common.Configs;
using MeleeTerraria.Common.Input;

namespace MeleeTerraria.Common.Multiplayer
{
	/// <summary>
	/// Part 1 of docs/MULTIPLAYER_CAMERA_BLASTZONES.md: the 16:9 step at world entry, then <see cref="IMeleeMatchSetup"/>.
	///
	/// Order (design, "Decisiones"): resolution, port interface, select screen (another task), and only then the arena's
	/// DLL work. It runs in the world's FIRST <see cref="PreUpdatePlayers"/>, on the game thread, before any player
	/// updates in that tick (so before EngineDriver's first PreUpdate). Nothing here loads or calls the DLL.
	///
	/// How the resolution changes (IL of tModLoader 2026.08 read on this machine, docs section "Implementación"):
	///  - Main.SetDisplayMode(w, h, fullscreen) is what Main.SetResolution and the options menu call. It applies at once
	///    (GraphicsDeviceManager.ApplyChanges), rebuilds Terraria's targets, fires Main.OnResolutionChanged and writes
	///    PendingResolutionWidth/Height = the new size. It does NOT save config.json. PendingResolution* alone is only the
	///    options menu's pending choice: writing it changes nothing.
	///  - Main.SaveSettings writes DisplayWidth/DisplayHeight from graphics.PreferredBackBufferWidth/Height, Fullscreen,
	///    WindowMaximized and WindowBorderless. The options menu calls it when it closes, and QuitGame calls it. So while
	///    the temporary 16:9 size is in force, a detour hands SaveSettings the user's own size for that one call: the
	///    temporary resolution never reaches config.json, however the session ends (even closing the game in a world).
	///  - At world exit (PreSaveAndQuit, and OnWorldUnload as a fallback, both queued to the game thread with
	///    Main.QueueMainThreadAction) the user's size goes back with SetDisplayMode, then config.json is compared with
	///    the text read at entry: unchanged, or changed only in other settings, is logged; if its resolution keys were
	///    not the user's (it should not happen) Main.SaveSettings writes them again from the restored backbuffer.
	///  - If the user picks another resolution during the session (the options menu, a window drag), the size at exit is
	///    no longer the one this system set: it is kept, and SaveSettings saves it as theirs.
	///
	/// N9 of the verification: the setup is published only when the backbuffer really has the new size (checked each
	/// tick, up to <see cref="MaxWaitTicks"/>; past that the real size is published, with a warning).
	/// </summary>
	public class WidescreenSystem : ModSystem
	{
		public const int MaxWaitTicks = 120;

		private enum Phase { Idle, Waiting, Published }

		private struct Snapshot
		{
			public int PreferredW, PreferredH, ScreenW, ScreenH, BackBufferW, BackBufferH;
			public bool Fullscreen, Borderless, Maximized;

			public override string ToString()
				=> $"preferred {PreferredW}x{PreferredH}, backbuffer {BackBufferW}x{BackBufferH}, screen {ScreenW}x{ScreenH}, " +
				   $"fullscreen {Fullscreen}, borderless {Borderless}, maximized {Maximized}";
		}

		private static readonly string[] ResolutionKeys = { "DisplayWidth", "DisplayHeight", "Fullscreen", "WindowMaximized", "WindowBorderless" };

		private static Phase _phase;
		private static Snapshot _snap;
		private static bool _switched;
		private static int _targetW, _targetH, _appliedW, _appliedH, _waited;
		private static string _configPath, _configText;

		public override void Load()
		{
			MeleeMatchSetup.Log = m => Mod.Logger.Info(m);
			if (Main.dedServ)
				return;
			On_Main.SaveSettings += SaveTheUsersResolution;
		}

		public override void Unload()
		{
			On_Main.SaveSettings -= SaveTheUsersResolution;
			if (_switched && !Main.dedServ)
				Main.QueueMainThreadAction(LeaveWorld);
			MeleeMatchSetup.Withdraw();
			MeleeMatchSetup.Log = null;
		}

		public override void PreUpdatePlayers()
		{
			if (Main.dedServ || Main.gameMenu)
				return;
			if (_phase == Phase.Idle)
				Begin();
			// The ports follow the controllers that connect and disconnect (MeleeMatchSetup.Refresh, H1).
			if (MeleeMatchSetup.Current is MeleeMatchSetup setup)
			{
				MeleeGamepads.Poll(Main.GameUpdateCount);
				setup.Refresh(MeleeGamepads.ConnectedMask);
			}
		}

		public override void PostUpdateEverything()
		{
			if (_phase == Phase.Waiting)
				CheckApplied();
		}

		public override void PreSaveAndQuit()
		{
			if (!Main.dedServ)
				Main.QueueMainThreadAction(LeaveWorld);
		}

		public override void OnWorldUnload()
		{
			if (!Main.dedServ)
				Main.QueueMainThreadAction(LeaveWorld);
		}

		// ---------------------------------------------------------------- entry

		private void Begin()
		{
			_switched = false;
			_waited = 0;
			_snap = Take();
			_configPath = Path.Combine(Main.SavePath, "config.json");
			_configText = ReadText(_configPath);

			var cfg = ModContent.GetInstance<EngineConfig>();
			bool wanted = cfg?.AutoWidescreen16x9 ?? true;
			bool enabled = WidescreenMath.AutoApplies(wanted, Main.netMode);
			if (wanted && !enabled)
				Mod.Logger.Info("[16:9] an online world: the resolution is left alone (Auto Widescreen 16x9 does not apply)");
			// agent:g6-camera-viewport (D01, correction R2): with the 4:3 game area chosen (Camera > Aspect ratio) the resolution is
			// never switched to 16:9; the 4:3 area is cut from the user's own backbuffer. Whether this option should default to off
			// is the user's call (the report asks); its default is unchanged here.
			// agent:ans-camera (rows 22 and 38, "4:3 manda"): a 4:3 resolution plays 4:3 by itself (ViewportMath.EffectiveAspect), so it
			// is never switched either.
			var camera = ModContent.GetInstance<global::MeleeTerraria.Common.Camera.CameraConfig>();
			var played = global::MeleeTerraria.Common.Camera.ViewportMath.EffectiveAspect(_snap.BackBufferW, _snap.BackBufferH,
				camera?.Aspect ?? global::MeleeTerraria.Common.Camera.ViewportAspect.Widescreen16x9);
			if (enabled && played == global::MeleeTerraria.Common.Camera.ViewportAspect.Standard4x3)
			{
				enabled = false;
				Mod.Logger.Info(camera?.Aspect == global::MeleeTerraria.Common.Camera.ViewportAspect.Standard4x3
					? "[16:9] the Camera > Aspect ratio option is 4:3: the resolution is left alone (Auto Widescreen 16x9 does not apply)"
					: $"[16:9] the resolution {_snap.BackBufferW}x{_snap.BackBufferH} is 4:3, which plays 4:3: it is left alone (Auto Widescreen 16x9 does not apply)");
			}
			DisplayKind kind = _snap.Fullscreen ? DisplayKind.Fullscreen
			                   : _snap.Borderless || _snap.Maximized ? DisplayKind.Borderless : DisplayKind.Windowed;
			DisplayMode desktop = Main.instance?.GraphicsDevice?.Adapter?.CurrentDisplayMode
			                      ?? GraphicsAdapter.DefaultAdapter.CurrentDisplayMode;
			var state = new DisplayState(_snap.BackBufferW, _snap.BackBufferH, kind, desktop?.Width ?? 0, desktop?.Height ?? 0);
			var modes = new List<(int W, int H)>();
			for (int i = 0; i < Main.numDisplayModes && i < Main.displayWidth.Length && i < Main.displayHeight.Length; i++)
				modes.Add((Main.displayWidth[i], Main.displayHeight[i]));
			WidescreenPlan plan = WidescreenMath.Plan(state, modes, enabled);
			Mod.Logger.Info($"[16:9] world entry: {state}; {_snap}; {modes.Count} display modes; config.json " +
			                $"{(_configText == null ? "not readable" : $"{_configText.Length} chars")}; plan: {plan}");

			if (!plan.Change)
			{
				Publish(_snap.BackBufferW, _snap.BackBufferH);
				return;
			}
			_targetW = plan.Width;
			_targetH = plan.Height;
			// Before the call (verification H3): SetDisplayMode sets PreferredBackBuffer* and then runs InitTargets,
			// whose catch calls Main.SaveSettings; with these already set, the SaveSettings detour hands it the user's
			// size even inside the call. After the call they take the size really applied (SetDisplayMode can clamp).
			_appliedW = _targetW;
			_appliedH = _targetH;
			_switched = true;
			try
			{
				Main.SetDisplayMode(_targetW, _targetH, _snap.Fullscreen);
			}
			catch (Exception e)
			{
				Mod.Logger.Warn($"[16:9] SetDisplayMode({_targetW}, {_targetH}) failed ({e.GetType().Name}: {e.Message}); " +
				                "the user's size is put back when the world closes");
			}
			_appliedW = Main.graphics.PreferredBackBufferWidth;
			_appliedH = Main.graphics.PreferredBackBufferHeight;
			_phase = Phase.Waiting;
			CheckApplied();
		}

		private void CheckApplied()
		{
			var (w, h) = CurrentBackBuffer();
			bool done = w == _targetW && h == _targetH && Main.screenWidth == _targetW && Main.screenHeight == _targetH;
			if (!done && ++_waited <= MaxWaitTicks)
				return;
			if (!done)
				Mod.Logger.Warn($"[16:9] after {MaxWaitTicks} ticks the backbuffer is {w}x{h} (screen {Main.screenWidth}x{Main.screenHeight}), " +
				                $"not the {_targetW}x{_targetH} asked for; publishing the real size");
			else
				Mod.Logger.Info($"[16:9] switched to {w}x{h} after {_waited} tick(s); yours ({_snap.PreferredW}x{_snap.PreferredH}) comes back when you leave the world");
			Publish(w, h);
		}

		private void Publish(int w, int h)
		{
			_appliedW = Main.graphics.PreferredBackBufferWidth;
			_appliedH = Main.graphics.PreferredBackBufferHeight;
			_phase = Phase.Published;
			MeleeGamepads.Poll(Main.GameUpdateCount);
			MeleeMatchSetup.Publish(new MeleeMatchSetup(w, h, _switched, MeleeGamepads.ConnectedMask, MeleeControls.CurrentButtonMap));
		}

		// ---------------------------------------------------------------- exit

		private static bool TemporaryInForce()
			=> _switched && Main.graphics != null
			   && Main.graphics.PreferredBackBufferWidth == _appliedW && Main.graphics.PreferredBackBufferHeight == _appliedH
			   && Main.graphics.IsFullScreen == _snap.Fullscreen;

		/// <summary>On the game thread. Idempotent: the second call (PreSaveAndQuit then OnWorldUnload) does nothing.</summary>
		private static void LeaveWorld()
		{
			var log = ModContent.GetInstance<MeleeTerraria>()?.Logger;
			MeleeMatchSetup.Withdraw();
			MeleeGamepads.ClearHolds();
			if (_phase == Phase.Idle)
				return;
			_phase = Phase.Idle;
			if (!_switched)
				return;
			_switched = false;
			if (Main.graphics.PreferredBackBufferWidth != _appliedW || Main.graphics.PreferredBackBufferHeight != _appliedH
			    || Main.graphics.IsFullScreen != _snap.Fullscreen)
			{
				log?.Info($"[16:9] the resolution was changed during the session ({Main.graphics.PreferredBackBufferWidth}x" +
				          $"{Main.graphics.PreferredBackBufferHeight}, fullscreen {Main.graphics.IsFullScreen}); it is yours now and stays");
			}
			else
			{
				try
				{
					Main.SetDisplayMode(_snap.PreferredW, _snap.PreferredH, _snap.Fullscreen);
					Main.screenMaximized = _snap.Maximized;
					var (w, h) = CurrentBackBuffer();
					log?.Info($"[16:9] restored your resolution: {w}x{h} (asked {_snap.PreferredW}x{_snap.PreferredH}, fullscreen {_snap.Fullscreen})");
				}
				catch (Exception e)
				{
					log?.Warn($"[16:9] restoring {_snap.PreferredW}x{_snap.PreferredH} failed ({e.GetType().Name}: {e.Message})");
				}
			}
			CheckConfig(log);
		}

		private static void CheckConfig(log4net.ILog log)
		{
			string now = ReadText(_configPath);
			if (_configText == null || now == null)
			{
				log?.Info("[16:9] config.json could not be read at entry or exit; not compared");
				return;
			}
			if (now == _configText)
			{
				log?.Info("[16:9] config.json is byte for byte the one read at world entry");
				return;
			}
			try
			{
				JObject before = JObject.Parse(_configText), after = JObject.Parse(now);
				var differ = new List<string>();
				foreach (string k in ResolutionKeys)
					if (!JToken.DeepEquals(before[k], after[k]))
						differ.Add($"{k} {before[k]} -> {after[k]}");
				if (differ.Count == 0)
				{
					log?.Info("[16:9] config.json was saved during the session (other settings); its resolution keys are still yours");
					return;
				}
				log?.Warn($"[16:9] config.json resolution keys changed during the session ({string.Join(", ", differ)}); saving the restored ones");
				Main.SaveSettings();
			}
			catch (Exception e)
			{
				log?.Warn($"[16:9] config.json changed during the session and could not be compared ({e.GetType().Name}: {e.Message})");
			}
		}

		/// <summary>While the temporary size is in force, SaveSettings writes the user's own size, then everything is put back.</summary>
		private static bool SaveTheUsersResolution(On_Main.orig_SaveSettings orig)
		{
			if (!TemporaryInForce())
				return orig();
			var g = Main.graphics;
			int w = g.PreferredBackBufferWidth, h = g.PreferredBackBufferHeight;
			bool maximized = Main.screenMaximized;
			g.PreferredBackBufferWidth = _snap.PreferredW;
			g.PreferredBackBufferHeight = _snap.PreferredH;
			Main.screenMaximized = _snap.Maximized;
			try
			{
				return orig();
			}
			finally
			{
				g.PreferredBackBufferWidth = w;
				g.PreferredBackBufferHeight = h;
				Main.screenMaximized = maximized;
			}
		}

		// ---------------------------------------------------------------- helpers

		private static Snapshot Take()
		{
			var g = Main.graphics;
			var (bw, bh) = CurrentBackBuffer();
			return new Snapshot
			{
				PreferredW = g.PreferredBackBufferWidth,
				PreferredH = g.PreferredBackBufferHeight,
				BackBufferW = bw,
				BackBufferH = bh,
				ScreenW = Main.screenWidth,
				ScreenH = Main.screenHeight,
				Fullscreen = g.IsFullScreen,
				Borderless = Main.screenBorderless,
				Maximized = Main.screenMaximized,
			};
		}

		private static (int W, int H) CurrentBackBuffer()
		{
			PresentationParameters pp = Main.instance?.GraphicsDevice?.PresentationParameters;
			return pp != null ? (pp.BackBufferWidth, pp.BackBufferHeight) : (Main.screenWidth, Main.screenHeight);
		}

		private static string ReadText(string path)
		{
			try
			{
				return path != null && File.Exists(path) ? File.ReadAllText(path) : null;
			}
			catch (Exception)
			{
				return null;
			}
		}
	}
}
