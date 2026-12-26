// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameInput;
using Terraria.ID;
using Terraria.ModLoader;
using MeleeTerraria.Common.Camera;
using MeleeTerraria.Common.Configs;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Modes;
using MeleeTerraria.Common.Players;
using MeleeTerraria.Common.Systems;
using MeleeTerraria.Common.Terrasmash;
using MeleeTerraria.Common.UI.Results;

namespace MeleeTerraria.Common.Debug
{
	/// <summary>
	/// Teaser debug keys. Both modes start off and nothing is written to a config file. F5 toggles blast-zone
	/// KOs. F6 spawns one Enchanted Sword to the right of the local player. Neither key sends a packet.
	/// </summary>
	public class TeaserDebug : ModSystem
	{
		public const string BlastBindName = "DebugBlastZones";
		public const string SwordsmanBindName = "DebugSwordsman";
		public static readonly Keys BlastKeyDefault = Keys.F5;
		public static readonly Keys SwordsmanKeyDefault = Keys.F6;

		/// <summary>
		/// Positive NPC type spawned by F6. <see cref="NPCID.EnchantedSword"/>, the flying sword. Change this and
		/// rebuild; a negative id is a net id and is refused. Not saved, and not reset when the world unloads.
		/// </summary>
		public static int SwordsmanNpcType = NPCID.EnchantedSword;

		/// <summary>True while blast-zone KOs are suppressed. Starts false. Reset when the world unloads.</summary>
		public static bool BlastZonesOff;

		public static ModKeybind BlastKey;
		public static ModKeybind SwordsmanKey;

		private delegate int orig_SetStagePoints(MeleeModesNative.MtbStagePoint[] pts, int n);
		private delegate int hook_SetStagePoints(orig_SetStagePoints orig, MeleeModesNative.MtbStagePoint[] pts, int n);
		private delegate void orig_KO(MeleePlayer self, string side);
		private delegate void hook_KO(orig_KO orig, MeleePlayer self, string side);
		private delegate bool orig_CameraKo(EngineSession s, int slot, uint frame, out string refused);
		private delegate bool hook_CameraKo(orig_CameraKo orig, EngineSession s, int slot, uint frame, out string refused);

		private static hook_SetStagePoints SetStagePointsDetour => SetStagePointsHook;
		private static hook_KO KODetour => KOHook;
		private static hook_CameraKo CameraKoDetour => CameraKoHook;

		public override void Load()
		{
			BlastKey = KeybindLoader.RegisterKeybind(Mod, BlastBindName, BlastKeyDefault);
			SwordsmanKey = KeybindLoader.RegisterKeybind(Mod, SwordsmanBindName, SwordsmanKeyDefault);
			BlastZonesOff = TeaserDebugRules.BlastZonesOffDefault;
			if (Main.dedServ)
				return;
			TryHook("SetStagePoints", typeof(MeleeModesNative).GetMethod(nameof(MeleeModesNative.SetStagePoints),
				new[] { typeof(MeleeModesNative.MtbStagePoint[]), typeof(int) }), SetStagePointsDetour);
			TryHook("KO", typeof(MeleePlayer).GetMethod(nameof(MeleePlayer.KO), new[] { typeof(string) }), KODetour);
			TryHook("CameraKo", typeof(CameraKoSeam).GetMethod(nameof(CameraKoSeam.Request), new[]
			{
				typeof(EngineSession), typeof(int), typeof(uint), typeof(string).MakeByRefType(),
			}), CameraKoDetour);
		}

		public override void Unload()
		{
			BlastKey = null;
			SwordsmanKey = null;
			BlastZonesOff = TeaserDebugRules.BlastZonesOffDefault;
		}

		public override void OnWorldUnload() => BlastZonesOff = TeaserDebugRules.BlastZonesOffDefault;

		public override void PostUpdateInput()
		{
			if (Main.dedServ || !Main.hasFocus || TerrariaLockout.Typing)
				return;
			if (JustPressed(BlastKey, BlastKeyDefault))
				ToggleBlastZones();
			if (JustPressed(SwordsmanKey, SwordsmanKeyDefault))
				SpawnSwordsman();
		}

		private void TryHook(string name, MethodInfo method, Delegate hook)
		{
			try
			{
				if (method == null)
					throw new MissingMethodException(name);
				MonoModHooks.Add(method, hook);
			}
			catch (Exception e)
			{
				Mod.Logger.Warn("[teaser] " + name + " detour was not installed: " + e.Message);
			}
		}

		private static bool JustPressed(ModKeybind key, Keys fallback)
		{
			if (key == null)
				return false;
			bool pressed = key.JustPressed;
			// A profile saved before this key existed has no binding: the default key still works.
			if (key.GetAssignedKeys(InputMode.Keyboard).Count == 0)
				pressed |= Main.keyState.IsKeyDown(fallback) && !Main.oldKeyState.IsKeyDown(fallback);
			return pressed;
		}

		private static void ToggleBlastZones()
		{
			BlastZonesOff = !BlastZonesOff;
			// The native table is only accepted between init and create. A carried re-creation (not a fresh
			// life) makes this tick's creation send the points again, and the detour sees the flag above.
			if (TeaserDebugRules.ShouldRecreateForBlast(MeleeModes.AnchorActive, MeleeModes.HasSlot0, EngineConfig.Enabled))
				MeleeModes.KnockOutBossRushLocal();
			Main.NewText(BlastZonesOff ? "Blast zones: OFF (debug)" : "Blast zones: ON (debug)",
				BlastZonesOff ? new Color(255, 180, 80) : new Color(180, 180, 180));
		}

		private static void SpawnSwordsman()
		{
			if (Main.netMode != NetmodeID.SinglePlayer)
			{
				Main.NewText("Enchanted Sword: single player only (debug)", new Color(255, 160, 160));
				return;
			}
			if (MenuOrPaused())
			{
				Main.NewText("Enchanted Sword: paused or a menu is open (debug)", new Color(255, 160, 160));
				return;
			}
			Player player = Main.LocalPlayer;
			if (player == null || !player.active)
				return;
			int id = SwordsmanNpcType;
			if (id <= 0)
			{
				Main.NewText("Enchanted Sword: NPC type must be a positive id (debug)", new Color(255, 160, 160));
				return;
			}
			// The sword flies, so it is not stood on a tile. Same 20 m to the right, centred on the player's height.
			int centerX = TeaserDebugRules.SpawnPixelX(player.Center.X, TeaserDebugRules.SpawnMeters);
			int who = NPC.NewNPC(new EntitySource_Misc("teaser-swordsman"), centerX, (int)player.Center.Y, id);
			if (who < 0 || who >= Main.maxNPCs)
			{
				Main.NewText("Enchanted Sword: no free NPC slot (debug)", new Color(255, 160, 160));
				return;
			}
			NPC n = Main.npc[who];
			if (n == null || !n.active)
			{
				Main.NewText("Enchanted Sword: NPC " + id + " did not stay active (debug)", new Color(255, 160, 160));
				return;
			}
			float top = TeaserDebugRules.FlyerTopY(player.Center.Y, n.height);
			int face = TeaserDebugRules.FacePlayer(spawnedToTheRight: true);
			n.position = new Vector2(centerX - n.width * 0.5f, top);
			n.velocity = Vector2.Zero;
			n.direction = face;
			n.spriteDirection = face;
			n.target = player.whoAmI;
			if (NPC.activeTime > 0 && n.timeLeft < NPC.activeTime)
				n.timeLeft = NPC.activeTime;
			Main.NewText("Enchanted Sword: NPC " + id + " (debug)", new Color(255, 220, 120));
		}

		private static bool MenuOrPaused()
			=> Main.gameMenu || Main.gamePaused || Main.ingameOptionsWindow || Main.inFancyUI
			   || CharacterSelectSystem.IsOpen || StageSelectSystem.IsOpen || SelectScreenLink.IsOpen
			   || ResultsSystem.Active;

		/// <summary>
		/// The engine receives a copy. The array the caller keeps (MeleeModes.AppliedPoints) stays the file points,
		/// so the camera cap and the magnifier still read the real stage.
		/// </summary>
		private static int SetStagePointsHook(orig_SetStagePoints orig, MeleeModesNative.MtbStagePoint[] pts, int n)
		{
			if (!BlastZonesOff || pts == null || n <= 0)
				return orig(pts, n);
			var copy = new MeleeModesNative.MtbStagePoint[pts.Length];
			Array.Copy(pts, copy, pts.Length);
			int limit = n < copy.Length ? n : copy.Length;
			for (int i = 0; i < limit; i++)
			{
				float x = copy[i].X, y = copy[i].Y;
				TeaserDebugRules.ApplyBlast(true, copy[i].Id, ref x, ref y);
				copy[i].X = x;
				copy[i].Y = y;
			}
			return orig(copy, n);
		}

		private static void KOHook(orig_KO orig, MeleePlayer self, string side)
		{
			if (TeaserDebugRules.SuppressesBlastKo(BlastZonesOff, side))
				return;
			orig(self, side);
		}

		private static bool CameraKoHook(orig_CameraKo orig, EngineSession s, int slot, uint frame, out string refused)
		{
			if (TeaserDebugRules.SuppressesCameraLimitKo(BlastZonesOff))
			{
				refused = "blast zones off (debug)";
				return false;
			}
			return orig(s, slot, frame, out refused);
		}
	}
}
