// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Reflection;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using MonoMod.RuntimeDetour;
using Terraria;
using Terraria.ModLoader;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// Hides the vanilla avatar of an ephemeral Melee lease (P2-P4) by object identity.
	/// DrawPlayerFull clears invis when aggro is above stealth and then draws hair, skin, armor,
	/// hands, shadows and afterimages. Skipping that method is the hide. active, dead and invis
	/// stay gameplay flags so enemies can still chase the lease. Authentic players are different
	/// objects and keep vanilla draw. Hooks are removed on mod unload.
	/// fighter-hpbar: the lease also shows no Terraria entity health bar (HideFighterHealthBars).
	/// </summary>
	public static class EphemeralAvatarGate
	{
		public static int SkippedFull { get; private set; }
		public static int SkippedHead { get; private set; }
		public static int NameplatePatches { get; private set; }
		/// <summary>Leases shown the full life (no health bar) to Terraria's entity health-bar pass, summed over frames. A diagnostic count.</summary>
		public static int HealthBarMasks { get; private set; }
		public static int DrawHooks { get; private set; }
		public static bool Installed { get; private set; }

		private static readonly List<ILHook> IlHooks = new();
		private static readonly List<Player> MaskedPlayers = new();
		private static readonly List<int> MaskedLives = new();

		public static bool ShouldSkip(Player player) => LocalParticipantRegistry.IsEphemeral(player);

		/// <summary>Nameplates and health bars (HideFighterHealthBars) use this. It does not write active or dead.</summary>
		public static bool HideFromNameplate(Player player) => ShouldSkip(player);

		public static void Install()
		{
			Remove();
			try
			{
				HookDraw("Terraria.Graphics.Renderers.LegacyPlayerRenderer", "DrawPlayerFull", full: true);
				HookDraw("Terraria.Graphics.Renderers.LegacyPlayerRenderer", "DrawPlayerHead", full: false);
				HookDraw("Terraria.Graphics.Renderers.ReturnGatePlayerRenderer", "DrawPlayerHead", full: false);
				HookDraw("Terraria.Graphics.Renderers.MapHeadRenderer", "DrawPlayerHead", full: false);
				PatchOverlay("Terraria.GameContent.UI.LegacyMultiplayerClosePlayersOverlay");
				PatchOverlay("Terraria.GameContent.UI.NewMultiplayerClosePlayersOverlay");
				On_Main.DrawInterface_14_EntityHealthBars += HideFighterHealthBars;
				Installed = DrawHooks > 0;
				if (!Installed) throw new MissingMethodException("No vanilla player draw method was hooked");
			}
			catch (Exception)
			{
				Remove();
				throw;
			}
		}

		public static void Remove()
		{
			for (int i = 0; i < IlHooks.Count; i++) IlHooks[i].Dispose();
			IlHooks.Clear();
			On_Main.DrawInterface_14_EntityHealthBars -= HideFighterHealthBars;
			MaskedPlayers.Clear();
			MaskedLives.Clear();
			DrawHooks = 0;
			NameplatePatches = 0;
			HealthBarMasks = 0;
			SkippedFull = 0;
			SkippedHead = 0;
			Installed = false;
		}

		private static void HookDraw(string typeName, string methodName, bool full)
		{
			Type renderer = typeof(Main).Assembly.GetType(typeName);
			MethodInfo method = renderer?.GetMethod(methodName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
			if (method == null) return;
			bool capture = full;
			IlHooks.Add(new ILHook(method, il => PatchSkipDraw(il, capture)));
			DrawHooks++;
		}

		/// <summary>Instance draw methods take the Player as argument 2 (this, camera, player, ...).</summary>
		private static void PatchSkipDraw(ILContext il, bool full)
		{
			var cursor = new ILCursor(il);
			Instruction resume = cursor.Next;
			cursor.Emit(OpCodes.Ldarg_2);
			cursor.EmitDelegate<Func<Player, bool>>(player =>
			{
				if (!ShouldSkip(player)) return false;
				if (full) SkippedFull++;
				else SkippedHead++;
				return true;
			});
			cursor.Emit(OpCodes.Brfalse, resume);
			cursor.Emit(OpCodes.Ret);
		}

		/// <summary>
		/// fighter-hpbar: Main.DrawInterface_14_EntityHealthBars draws a bar under every other active player whose statLife differs from
		/// statLifeMax2, and a lease mirrors the engine's HP there (Stamina rules: 150 HP, so any hit shows the bar). For the length of that one
		/// vanilla pass a lease that would pass the test is shown its max life (FighterHealthBarRule), then its life is put back in a finally.
		/// Main thread only, like every draw; no active/dead/invis write, and NPC, boss and Terraria-player bars are not touched.
		/// </summary>
		private static void HideFighterHealthBars(On_Main.orig_DrawInterface_14_EntityHealthBars orig, Main self)
		{
			MaskedPlayers.Clear();
			MaskedLives.Clear();
			try
			{
				Player[] players = Main.player;
				for (int i = 0; i < players.Length; i++)
				{
					Player p = players[i];
					if (p == null || !p.active || p.statLife == p.statLifeMax2) continue;
					int before = p.statLife, shown = FighterHealthBarRule.ShownLife(ShouldSkip(p), before, p.statLifeMax2);
					if (shown == before) continue;
					MaskedPlayers.Add(p);
					MaskedLives.Add(before);
					p.statLife = shown;
					if (++HealthBarMasks == 1)
						ModContent.GetInstance<MeleeTerraria>()?.Logger.Info($"[participants] Terraria's health bar is hidden for the local fighter at host index {p.whoAmI} (it would show {before}/{p.statLifeMax2})");
				}
				orig(self);
			}
			finally
			{
				for (int i = 0; i < MaskedPlayers.Count; i++) MaskedPlayers[i].statLife = MaskedLives[i];
				MaskedPlayers.Clear();
				MaskedLives.Clear();
			}
		}

		private static void PatchOverlay(string typeName)
		{
			Type overlay = typeof(Main).Assembly.GetType(typeName);
			MethodInfo draw = overlay?.GetMethod("Draw", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
			if (draw == null) return;
			IlHooks.Add(new ILHook(draw, PatchNameplate));
		}

		/// <summary>
		/// Before each <c>player.active</c> branch, an ephemeral lease takes the inactive path.
		/// The Player reference is popped, so the skip target's stack matches the original branch.
		/// The active field itself is not written.
		/// </summary>
		private static void PatchNameplate(ILContext il)
		{
			var cursor = new ILCursor(il);
			while (cursor.TryGotoNext(MoveType.Before, i => i.MatchLdfld<Entity>(nameof(Entity.active))))
			{
                // ILHook normalizes branch operands to ILLabel. Adapt the read directly,
                // retaining vanilla control flow and both stack inputs without casting a label.
                cursor.Emit(OpCodes.Dup);
                cursor.Index++;
                cursor.EmitDelegate<Func<Entity, bool, bool>>((entity, active) =>
                    active && !(entity is Player p && HideFromNameplate(p)));
				NameplatePatches++;
			}
		}
	}
}
