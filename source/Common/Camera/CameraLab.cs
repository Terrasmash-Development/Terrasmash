// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Players;
using MeleeTerraria.Common.Rendering;

namespace MeleeTerraria.Common.Camera
{
	/// <summary>
	/// LAB ONLY: MELEE_LAB_HOST="...,300:grapple,420:ungrapple" (the same variable CharacterSelectSystem reads for mount,
	/// dismount and teleport, which ignores these two names). "grapple" fires a Grappling Hook straight up from the player the
	/// way the world can force one (Projectile.NewProjectile, not the hook key the lockout blocks); "ungrapple" removes every
	/// hook. While hooked, MeleePlayer.HostOwnsMovement is true: the Terraria player and Terraria's camera are shown, and the
	/// fighter is created again at the feet after the release (docs/VERIFY_fighters_3d.md T.1; docs/RENDER_BUGS.md). With
	/// MELEE_LAB_SHOTS, captures 1, 4 and 40 ticks after each event; one log line 30 ticks after it says what happened.
	/// Needs MELEE_LAB=1 and MELEE_LAB_ROOT pointing at the lab folder, like every lab switch: never the user's game.
	/// </summary>
	public sealed class CameraLab : ModSystem
	{
		private static List<(int Frame, string Name)> _events;
		private static string _shots;
		private static int _tick;
		private static bool _checked, _armed;

		public override void OnWorldLoad() => _tick = 0;

		private bool Armed()
		{
			if (_checked)
				return _armed;
			_checked = true;
			string host = Environment.GetEnvironmentVariable("MELEE_LAB_HOST");
			bool lab = string.Equals(Environment.GetEnvironmentVariable("MELEE_LAB"), "1", StringComparison.Ordinal);
			try { lab &= global::MeleeTerraria.Common.Debug.LabPaths.IsLabSaveDir(Path.GetFullPath(Main.SavePath)); }
			catch { lab = false; }
			_events = new List<(int, string)>();
			if (lab && !string.IsNullOrWhiteSpace(host))
				foreach (string part in host.Split(',', StringSplitOptions.RemoveEmptyEntries))
				{
					string[] kv = part.Split(':');
					string name = kv.Length == 2 ? kv[1].Trim().ToUpperInvariant() : null;
					if ((name == "GRAPPLE" || name == "UNGRAPPLE") && int.TryParse(kv[0], NumberStyles.None, CultureInfo.InvariantCulture, out int f))
						_events.Add((f, name));
				}
			_armed = _events.Count > 0;
			string shots = Environment.GetEnvironmentVariable("MELEE_LAB_SHOTS");
			_shots = !string.IsNullOrWhiteSpace(shots) && Path.IsPathRooted(shots) ? shots : null;
			if (_armed)
				Mod.Logger.Info($"[lab] camera host moves: {string.Join(", ", _events.ConvertAll(e => e.Frame + ":" + e.Name))}; captures {_shots ?? "none"}");
			return _armed;
		}

		public override void PreUpdatePlayers()
		{
			if (Main.dedServ || Main.gameMenu || !Armed())
				return;
			Player p = Main.LocalPlayer;
			if (p == null || !p.active)
				return;
			int tick = _tick + 1;   // the tick about to run (PostUpdatePlayers counts it), as CharacterSelectSystem does
			foreach (var (frame, what) in _events)
			{
				if (tick != frame) continue;
				if (what == "GRAPPLE")
					Projectile.NewProjectile(p.GetSource_FromThis(), p.Center, new Vector2(0f, -16f), ProjectileID.Hook, 0, 0f, p.whoAmI);
				else
					p.RemoveAllGrapplingHooks();
				Mod.Logger.Info($"[lab] host move at frame {tick}: {what} (grappling[0] {p.grappling[0]}, position {p.position})");
			}
		}

		public override void PostUpdatePlayers()
		{
			if (Main.dedServ || Main.gameMenu || !Armed())
				return;
			_tick++;
			Player p = Main.LocalPlayer;
			foreach (var (frame, what) in _events)
			{
				string tag = "cam_" + what.ToLowerInvariant() + "_" + frame;
				if (_shots != null && (_tick == frame || _tick == frame + 3 || _tick == frame + 39))
					FighterRenderer.RequestCapture(_shots, $"{tag}_{_tick - frame + 1}");
				if (_tick == frame + 30 && p != null)
				{
					var mp = p.GetModPlayer<MeleePlayer>();
					Mod.Logger.Info($"[lab] {what} +30: grappling[0] {p.grappling[0]}, HostOwnsMovement {mp.HostOwnsMovement}, " +
					                $"engine active {EngineDriver.Active(p)}, Terraria owns: {FighterRenderer.TerrariaOwns(p) ?? "no"}, " +
					                $"camera {MeleeCameraSystem.Frame}");
				}
			}
		}
	}
}
