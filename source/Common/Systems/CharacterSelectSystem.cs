// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.UI;
using MeleeTerraria.Common.Fighters;
using MeleeTerraria.Common.Players;
using MeleeTerraria.Common.UI;
using MeleeTerraria.Common.Moves;
using MeleeTerraria.Common.Rendering;

namespace MeleeTerraria.Common.Systems
{
	/// <summary>
	/// The character select panel (default key Y, rebindable): CharacterSelectState lists the native engine's 26 fighters
	/// (MeleeRoster); a pick is saved with the player and re-creates the engine's fighter with its 3D model
	/// (docs/FIGHTERS_3D.md section 11).
	/// </summary>
	public class CharacterSelectSystem : ModSystem
	{
		internal static ModKeybind ToggleSelectKey;

		/// <summary>
		/// Default keyboard key for <see cref="ToggleSelectKey"/>. Y is free in Terraria's desktop defaults and among this
		/// mod's other keys (K stays C-stick down). RegisterKeybind only supplies the default: a profile that already has
		/// a key keeps it, and Reset to default is what applies this one.
		/// </summary>
		public const string DefaultToggleKey = "Y";

		private static UserInterface _interface;
		private static CharacterSelectState _state;
		private static bool _visible;
		private static int _pendingOpenFrames = -1;
		private GameTime _lastGameTime;

		public override void Load()
		{
			ToggleSelectKey = KeybindLoader.RegisterKeybind(Mod, "ToggleFighterSelect", DefaultToggleKey);

			FighterRegistry.Clear();
			FighterRegistry.Register(new Mario());
			MoveRegistry.Register("Mario", MarioMoves.All);
			ActionRegistry.Register("Mario", MarioActions.All);
			string tables = global::MeleeTerraria.Common.Combat.GeneratedTables.ConsumeLog();
			if (tables != null)
				Mod.Logger.Warn(tables);

			if (Main.dedServ)
				return;

			_state = new CharacterSelectState();
			_state.Activate();
			_interface = new UserInterface();
		}

		public override void Unload()
		{
			ToggleSelectKey = null;
			_interface = null;
			_state = null;
			FighterRegistry.Clear();
			MoveRegistry.Clear();
			ActionRegistry.Clear();
		}

		public static void Open()
		{
			if (Common.UI.Css.CssMatchStart.ScreenOpen || Common.Terrasmash.StageSelectSystem.IsOpen)
				return;
			if (Common.Modes.MatchEnvironmentSystem.LocalMatchWanted(out _))
				return;
			// The pick will load a model: warm the OS file cache with every model now, in the background (no memory kept).
			FighterRenderer.WarmModelFiles("select panel");
			_visible = true;
			_interface?.SetState(_state);
		}

		public static void Close()
		{
			_visible = false;
			_pendingOpenFrames = -1;
			_interface?.SetState(null);
		}

		/// <summary>
		/// Opens the screen after a short delay. Called on entering a world so the panel
		/// lands once the fade-in has finished instead of popping over a black screen.
		/// </summary>
		public static void RequestOpen(int delayFrames = 45)
		{
			if (Main.dedServ)
				return;
			_pendingOpenFrames = delayFrames;
		}

		/// <summary>True while the panel is on screen.</summary>
		public static bool IsOpen => _visible;

		public static void Toggle()
		{
			if (Common.UI.Css.CssMatchStart.ScreenOpen || Common.Terrasmash.StageSelectSystem.IsOpen)
				return;
			if (Common.Modes.MatchEnvironmentSystem.LocalMatchWanted(out _))
				return;
			if (_visible) Close(); else Open();
		}

		// ---------------------------------------------------------------- LAB ONLY: picks and host moves without input
		// MELEE_LAB_PICKS="180:LINK,420:PEACH" calls the panel's own CharacterSelectState.Select at those frames after
		// entering the world (no click, no input); captures 90 frames after each pick.
		// MELEE_LAB_HOST="300:mount,480:dismount,600:teleport" makes Terraria take the player the way the game does: a
		// Unicorn mount (Mount.SetMount), its dismount, a Player.Teleport 5 tiles up. Applied in PreUpdatePlayers, before any
		// player of that tick updates (an item use happens inside the update); captures 1 and 40 ticks later.
		// With MELEE_LAB_SHOTS, a capture at frame 150 too, and "picks.done" 150 frames after the last event.
		// Needs MELEE_LAB=1 and MELEE_LAB_ROOT pointing at the lab folder, like every lab switch: never the user's game.
		private static List<(int Frame, string Name)> _labPicks, _labHost;
		private static string _labShots;
		private static int _labTick, _labEnd;
		private static bool _labChecked, _labDone;

		public override void OnWorldLoad()
		{
			Common.Engine.EngineDriver.ReleaseFighter();
			Close();
			_lastGameTime = null;
			_labTick = 0;
			_labChecked = false; // Recheck the lab gate for every world, including normal play.
			_labDone = false;
		}

		public override void OnWorldUnload()
		{
			Common.Engine.EngineDriver.ReleaseFighter();
			Close();
			_lastGameTime = null;
		}

		private bool LabArmed()
		{
			if (_labChecked)
				return !_labDone;
			_labChecked = true;
			string picks = Environment.GetEnvironmentVariable("MELEE_LAB_PICKS"), host = Environment.GetEnvironmentVariable("MELEE_LAB_HOST");
			bool lab = string.Equals(Environment.GetEnvironmentVariable("MELEE_LAB"), "1", StringComparison.Ordinal);
			try { lab &= global::MeleeTerraria.Common.Debug.LabPaths.IsLabSaveDir(Path.GetFullPath(Main.SavePath)); }
			catch { lab = false; }
			if (!lab || (string.IsNullOrWhiteSpace(picks) && string.IsNullOrWhiteSpace(host)))
			{
				_labDone = true;
				return false;
			}
			_labPicks = Parse(picks, s => MeleeRoster.IndexOfName(s) >= 0);
			_labHost = Parse(host, s => s == "MOUNT" || s == "DISMOUNT" || s == "TELEPORT");
			_labEnd = 150;
			foreach (var (f, _) in _labPicks) _labEnd = Math.Max(_labEnd, f + 150);
			foreach (var (f, _) in _labHost) _labEnd = Math.Max(_labEnd, f + 150);
			string shots = Environment.GetEnvironmentVariable("MELEE_LAB_SHOTS");
			_labShots = !string.IsNullOrWhiteSpace(shots) && Path.IsPathRooted(shots) ? shots : null;
			Mod.Logger.Info($"[lab] picks through the select panel: {string.Join(", ", _labPicks.ConvertAll(p => p.Frame + ":" + p.Name))}; " +
			                $"host moves: {string.Join(", ", _labHost.ConvertAll(p => p.Frame + ":" + p.Name))}; captures {_labShots ?? "none"}; end at frame {_labEnd}");
			return true;
		}

		private static List<(int, string)> Parse(string spec, Func<string, bool> ok)
		{
			var list = new List<(int, string)>();
			if (string.IsNullOrWhiteSpace(spec))
				return list;
			foreach (string part in spec.Split(',', StringSplitOptions.RemoveEmptyEntries))
			{
				string[] kv = part.Split(':');
				if (kv.Length == 2 && int.TryParse(kv[0], NumberStyles.None, CultureInfo.InvariantCulture, out int f) && ok(kv[1].ToUpperInvariant()))
					list.Add((f, kv[1].ToUpperInvariant()));
			}
			return list;
		}

		public override void PreUpdatePlayers()
		{
			if (Main.dedServ || Main.gameMenu || !LabArmed())
				return;
			Player p = Main.LocalPlayer;
			if (p == null || !p.active)
				return;
			int tick = _labTick + 1;                         // the tick about to run (PostUpdatePlayers counts it)
			foreach (var (frame, what) in _labHost)
			{
				if (tick != frame) continue;
				switch (what)
				{
					case "MOUNT": p.mount.SetMount(MountID.Unicorn, p); break;
					case "DISMOUNT": p.mount.Dismount(p); break;
					case "TELEPORT": p.Teleport(p.position - new Vector2(0f, 80f)); break;
				}
				Mod.Logger.Info($"[lab] host move at frame {tick}: {what} (mount active {p.mount.Active}, position {p.position})");
			}
		}

		public override void PostUpdatePlayers()
		{
			if (Main.dedServ || Main.gameMenu || !LabArmed())
				return;
			_labTick++;
			if (_labTick == 150 && _labShots != null)
				FighterRenderer.RequestCapture(_labShots, "pick0_start");
			for (int i = 0; i < _labPicks.Count; i++)
			{
				var (frame, name) = _labPicks[i];
				if (_labTick == frame)
				{
					Mod.Logger.Info($"[lab] pick {i + 1}: {name} through CharacterSelectState.Select");
					CharacterSelectState.Select(MeleeRoster.ByName(name));
				}
				if (_labShots != null && (_labTick == frame + 1 || _labTick == frame + 3))
					FighterRenderer.RequestCapture(_labShots, $"pick{i + 1}_{name.ToLowerInvariant()}_{_labTick - frame}");
				if (_labTick == frame + 90 && _labShots != null)
					FighterRenderer.RequestCapture(_labShots, $"pick{i + 1}_{name.ToLowerInvariant()}");
			}
			for (int i = 0; i < _labHost.Count; i++)
			{
				var (frame, what) = _labHost[i];
				if (_labShots == null) break;
				if (_labTick == frame) FighterRenderer.RequestCapture(_labShots, $"host{i + 1}_{what.ToLowerInvariant()}_1");
				if (_labTick == frame + 3) FighterRenderer.RequestCapture(_labShots, $"host{i + 1}_{what.ToLowerInvariant()}_4");
				if (_labTick == frame + 39) FighterRenderer.RequestCapture(_labShots, $"host{i + 1}_{what.ToLowerInvariant()}_40");
			}
			if (_labTick == _labEnd)
			{
				_labDone = true;
				if (_labShots != null)
				{
					try { File.WriteAllText(Path.Combine(_labShots, "picks.done"), $"done at frame {_labTick}"); }
					catch (Exception e) { Mod.Logger.Warn("[lab] picks.done: " + e.Message); }
				}
				Mod.Logger.Info($"[lab] picks and host moves done at frame {_labTick}");
			}
		}

		public override void UpdateUI(GameTime gameTime)
		{
			_lastGameTime = gameTime;

			if (_pendingOpenFrames >= 0)
			{
				_pendingOpenFrames--;
				if (_pendingOpenFrames < 0)
					Open();
			}

			if (_visible)
				_interface?.Update(gameTime);
		}

		public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
		{
			int index = layers.FindIndex(layer => layer.Name == "Vanilla: Mouse Text");
			if (index == -1)
				return;

			// The fighter select screen.
			layers.Insert(index, new LegacyGameInterfaceLayer(
				"MeleeTerraria: Fighter Select",
				() =>
				{
					if (_visible)
						_interface?.Draw(Main.spriteBatch, _lastGameTime);
					return true;
				},
				InterfaceScaleType.UI));

			// The percent readout, drawn with Melee's own digits.
			layers.Insert(index, new LegacyGameInterfaceLayer(
				"MeleeTerraria: Percent HUD",
				UI.MeleeHUD.Draw,
				InterfaceScaleType.None));   // integration (wave 1, docs/HUD_CONTROLS.md E-HUD-1): the HUD reads the real backbuffer
		}

		private static bool DrawPercentHUD()
		{
			Player player = Main.LocalPlayer;
			var mp = player.GetModPlayer<MeleePlayer>();
			if (!mp.MeleeModeActive)
				return true;

			// Melee's percent colour ramp: white -> yellow -> red as you get more launchable.
			float t = MathHelper.Clamp(mp.Percent / 150f, 0f, 1f);
			var color = Color.Lerp(Color.White, Color.Red, t);

			string text = $"{(int)mp.Percent}%";
			var pos = new Vector2(Main.screenWidth / 2f - 40f, Main.screenHeight - 90f);

			Utils.DrawBorderStringBig(Main.spriteBatch, text, pos, color, 1.0f);

			string info = $"{mp.Fighter.DisplayName}   Stocks {mp.Stocks}";
			Utils.DrawBorderString(Main.spriteBatch, info, pos + new Vector2(0f, 42f), Color.LightGray, 0.8f);

			if (mp.HitstunFrames > 0)
				Utils.DrawBorderString(Main.spriteBatch, $"hitstun {mp.HitstunFrames}",
					pos + new Vector2(0f, 64f), Color.Orange, 0.7f);

			return true;
		}
	}

	/// <summary>Reads the keybind. Kept separate so the UI system stays about the UI.</summary>
	public class MeleeKeybindPlayer : ModPlayer
	{
		public override void ProcessTriggers(Terraria.GameInput.TriggersSet triggersSet)
		{
			if (CharacterSelectSystem.ToggleSelectKey?.JustPressed == true)
				CharacterSelectSystem.Toggle();
		}
	}
}
