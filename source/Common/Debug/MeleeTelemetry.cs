// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO;
using System.Text;
using Terraria;
using Terraria.ModLoader;
using MeleeTerraria.Common.Players;

namespace MeleeTerraria.Common.Debug
{
	/// <summary>
	/// The in-game observation bridge. Writes the fighter's live state to a JSON file
	/// the agent can read, so verification comes from the running game instead of
	/// guessing at screenshots. The game is the oracle; a screenshot is just a picture.
	/// </summary>
	public class MeleeTelemetry : ModSystem
	{
		/// <summary>Written every TickInterval frames while Melee mode is on.</summary>
		public static string Path => System.IO.Path.Combine(Main.SavePath, "melee_state.json");

		private const int TickInterval = 10;   // 6 times a second
		private int _tick;

		public override void PostUpdatePlayers()
		{
			if (Main.dedServ || Main.gameMenu) return;
			if (++_tick < TickInterval) return;
			_tick = 0;

			Player p = Main.LocalPlayer;
			if (p == null || !p.active) return;
			var mp = p.GetModPlayer<MeleePlayer>();

			var sb = new StringBuilder();
			sb.Append('{');
			sb.Append($"\"time\":{Main.GameUpdateCount},");
			sb.Append($"\"meleeMode\":{mp.MeleeModeActive.ToString().ToLower()},");
			sb.Append($"\"fighter\":\"{mp.SelectedFighterName}\",");
			sb.Append($"\"percent\":{mp.Percent:F1},");
			sb.Append($"\"stocks\":{mp.Stocks},");
			sb.Append($"\"hitstun\":{mp.HitstunFrames},");
			sb.Append($"\"hitlag\":{mp.HitlagFrames},");
			sb.Append($"\"launched\":{mp.IsLaunched.ToString().ToLower()},");
			sb.Append($"\"moveState\":\"{mp.Movement.State}\",");
			sb.Append($"\"stateFrames\":{mp.Movement.StateFrames},");
			sb.Append($"\"vx\":{mp.Movement.VX:F3},");
			sb.Append($"\"vy\":{mp.Movement.VY:F3},");
			sb.Append($"\"jumpsUsed\":{mp.Movement.JumpsUsed},");
			sb.Append($"\"fastFalling\":{mp.Movement.FastFalling.ToString().ToLower()},");
			sb.Append($"\"landingLag\":{mp.Movement.LandingLagFrames},");
			sb.Append($"\"lcancelWindow\":{mp.LCancelWindow},");
			sb.Append($"\"attack\":\"{(mp.Attack.Active ? mp.Attack.Current.Name : "none")}\",");
			sb.Append($"\"attackFrame\":{mp.Attack.Frame},");
			sb.Append($"\"liveHitboxes\":{mp.Attack.LiveThisFrame.Count},");
			sb.Append($"\"clip\":\"{mp.AnimClipName}\",");
			sb.Append($"\"animFrame\":{mp.AnimFrame},");
			sb.Append($"\"facing\":{mp.Movement.Facing},");
			sb.Append($"\"posX\":{p.position.X:F1},\"posY\":{p.position.Y:F1}");
			sb.Append('}');

			try { File.WriteAllText(Path, sb.ToString()); } catch { }
		}
	}

	/// <summary>Chat command so a human can poke the same state, and for scripted tests.</summary>
	public class MeleeCommand : ModCommand
	{
		public override CommandType Type => CommandType.Chat;
		public override string Command => "melee";
		public override string Usage =>
			"/melee [state|hurt|percent|move|hitboxes|arena|blastzones|stocks <n>|limit <n>|ko]";
		public override string Description => "Inspect or drive the Melee state, for testing.";

		public override void Action(CommandCaller caller, string input, string[] args)
		{
			var mp = caller.Player.GetModPlayer<MeleePlayer>();
			if (args.Length == 0 || args[0] == "state")
			{
				caller.Reply($"{mp.SelectedFighterName}  {mp.Percent:F0}%  stocks {mp.Stocks}  " +
				             $"{mp.Movement.State}  atk={(mp.Attack.Active ? mp.Attack.Current.Name : "-")}  " +
				             $"clip={mp.AnimClipName}  edge={Combat.BlastZone.Danger(caller.Player.Center):P0}");
				return;
			}
			switch (args[0])
			{
				case "percent" when args.Length > 1 && float.TryParse(args[1], out float v):
					mp.Percent = v; caller.Reply($"percent = {v}"); break;
				case "hurt" when args.Length > 1 && float.TryParse(args[1], out float d):
					mp.Percent += d; caller.Reply($"+{d}% -> {mp.Percent}"); break;
				case "move" when args.Length > 1:
				{
					var mv = Moves.MoveRegistry.Get(mp.SelectedFighterName, args[1]);
					if (mv == null) { caller.Reply($"no such move: {args[1]}"); break; }
					mp.Attack.Begin(mv);
					caller.Reply($"{mv.Name}: {mv.Hitboxes.Length} hitboxes, first at frame {mv.StartupFrame}");
					break;
				}
				case "hitboxes":
					LabSystem.ShowHitboxes = !LabSystem.ShowHitboxes;
					caller.Reply("hitbox overlay " + (LabSystem.ShowHitboxes ? "on" : "off"));
					break;
				case "arena" when args.Length > 3
				                  && float.TryParse(args[1], out float w)
				                  && float.TryParse(args[2], out float dn)
				                  && float.TryParse(args[3], out float up):
					Combat.BlastZone.HalfWidth = w;
					Combat.BlastZone.Below = dn;
					Combat.BlastZone.Above = up;
					Combat.BlastZone.PlaceAt(caller.Player.Center);
					caller.Reply($"arena {w} wide, {dn} below, {up} above (Melee units)");
					break;
				case "arena":
					Combat.BlastZone.PlaceAt(caller.Player.Center);
					caller.Reply($"arena recentered: {Combat.BlastZone.HalfWidth} wide, " +
					             $"{Combat.BlastZone.Below} below, {Combat.BlastZone.Above} above");
					break;
				case "blastzones":
					Combat.BlastZone.Enabled = !Combat.BlastZone.Enabled;
					if (Combat.BlastZone.Enabled) Combat.BlastZone.PlaceAt(caller.Player.Center);
					caller.Reply("blast zones " + (Combat.BlastZone.Enabled ? "on" : "off"));
					break;
				case "stocks" when args.Length > 1 && int.TryParse(args[1], out int st):
					MeleePlayer.InfiniteStocks = st <= 0;
					if (st > 0) mp.Stocks = st;
					caller.Reply(st <= 0 ? "infinite stocks" : $"stocks = {st}");
					break;
				case "limit" when args.Length > 1 && float.TryParse(args[1], out float lim):
					MeleePlayer.KOPercent = lim;
					caller.Reply($"KO at {lim}%" + (lim <= 0 ? " (disabled)" : ""));
					break;
				case "ko":
					mp.KO("command");
					break;
				default: caller.Reply(Usage); break;
			}
		}
	}
}
