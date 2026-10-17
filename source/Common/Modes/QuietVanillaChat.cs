// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Chat;
using Terraria.Localization;
using Terraria.ModLoader;
using MeleeTerraria.Common.Players;
using MeleeTerraria.Common.Terrasmash;

namespace MeleeTerraria.Common.Modes
{
	/// <summary>
	/// Vanilla gameplay chat while a Melee fighter is selected or a mod match is on (STOCK, TIME, STAMINA, BOSS RUSH, the key-G arena).
	/// A selected Terrarian outside those matches keeps every vanilla line.
	///
	/// Player death text is printed inside Player.KillMe only after PlayerLoader.PreKill returns true
	/// (tModLoader decompile product-builds/ans-bossrush/decomp/out_Player_all.txt:33875 returns, :34044-34051
	/// the death text at colour 225, 25, 25, and ChatHelper.BroadcastChatMessage of the same colour).
	/// TerrasmashPlayer.PreKill already returns false for a selected Melee fighter, so that line is not reached.
	/// This detour is the backstop for a KillMe that does run (the Terrarian during a match, a custom reason).
	/// Changing PlayerDeathReason and still returning false cannot hide the line: the print is after the return.
	/// Returning true would run DropItems and, in hardcore, KillMeForGood.
	///
	/// Boss and event lines have no hook that skips them. NPC.SpawnOnPlayer / SpawnBoss / NewNPC and Main's invasion
	/// warnings call the byte overload with 175, 75 and a default blue of 255, or with 50, 255, 130
	/// (product-builds/ans-grab/decomp/out_NPC_all.txt:89811, :90390, :83686; out_Main_all.txt:7888, :80937, :81775).
	/// Old One's Army waves use 175, 55, 255 and a lost army uses 255, 0, 0 (out_DD2Event_all.txt:1974-1976).
	/// The bartender's "cannot spawn here" line is 255, 255, 0 (out_DD2Event_all.txt:507-514) and is not in this list.
	/// A boss defeat uses the Color overload, and that overload calls the byte overload
	/// (out_Main_all.txt:81162-81168), so one detour sees both. The mod's own errors use other colours and pass through.
	/// The detour is the same HookGen the rest of this mod uses (On_Main, On_NPC). tModLoader.xml documents
	/// the byte overload of Main.NewText as the local chat line and ChatHelper.BroadcastChatMessage as the server one.
	/// </summary>
	public class QuietVanillaChat : ModSystem
	{
		private static readonly HashSet<string> Logged = new();

		public override void Load()
		{
			On_Main.NewText_string_byte_byte_byte += NewTextDetour;
			On_ChatHelper.BroadcastChatMessage += BroadcastDetour;
		}

		public override void Unload()
		{
			On_Main.NewText_string_byte_byte_byte -= NewTextDetour;
			On_ChatHelper.BroadcastChatMessage -= BroadcastDetour;
			Logged.Clear();
		}

		public override void OnWorldUnload() => Logged.Clear();

		/// <summary>A Melee fighter is selected, or a mod match (including the key-G arena) is on.</summary>
		public static bool Active()
		{
			if (Main.gameMenu)
				return false;
			if (TerrasmashSystem.Mode != TerrasmashMode.Terrasmash || MeleeModes.AnchorActive)
				return true;
			if (Main.dedServ)
				return MatchEnvironmentSystem.PauseWorld;
			Player p = Main.LocalPlayer;
			return p != null && p.active && p.TryGetModPlayer(out MeleePlayer mp) && !mp.TerrarianSelected;
		}

		/// <summary>Vanilla death red, boss purple, Old One's Army wave purple and loss red, and event green. Other colours, including this mod's errors, stay.</summary>
		public static bool Announcement(byte r, byte g, byte b)
			=> (r == 225 && g == 25 && b == 25)
			   || (r == 175 && g == 75 && b == 255)
			   || (r == 175 && g == 55 && b == 255)
			   || (r == 50 && g == 255 && b == 130)
			   || (r == 255 && g == 0 && b == 0);

		private static void Note(string text)
		{
			if (string.IsNullOrEmpty(text) || !Logged.Add(text))
				return;
			ModContent.GetInstance<MeleeTerraria>()?.Logger.Info("[quiet] vanilla chat hidden: " + text);
		}

		private static void NewTextDetour(On_Main.orig_NewText_string_byte_byte_byte orig, string newText, byte r, byte g, byte b)
		{
			if (Active() && Announcement(r, g, b))
			{
				Note(newText);
				return;
			}
			orig(newText, r, g, b);
		}

		private static void BroadcastDetour(On_ChatHelper.orig_BroadcastChatMessage orig, NetworkText text, Color color, int excludedPlayer)
		{
			if (Active() && Announcement(color.R, color.G, color.B))
			{
				Note(text?.ToString());
				return;
			}
			orig(text, color, excludedPlayer);
		}
	}
}
