// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using MonoMod.RuntimeDetour;
using Terraria;
using Terraria.DataStructures;
using Terraria.IO;
using Terraria.ModLoader.IO;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// Host-interaction barriers for the owned ephemeral identities (agent:kimi-p2p4). A private identity is a
	/// targeting identity only: it never runs Player.Update (no host physics, DOT, inventory or equipment), never
	/// takes host HP damage (a Terraria hit becomes a Melee hit offered to that victim slot's arbiter), never
	/// dies host-side (KillMe blocked) and never receives buffs or a save. Melee keeps sole authority over
	/// physics, HP, KO and respawn; the real P1 object is never written.
	/// </summary>
	public static class LocalParticipantIdentities
	{
		/// <summary>Set by LocalParticipantSystem: the hit bridge owns the local fighter (routing is meaningful).</summary>
		public static Func<bool> CanRouteHit { get; set; }
		/// <summary>Times an ephemeral identity was kept out of a save or serialize callback.</summary>
		public static int SaveExclusions { get; private set; }
		/// <summary>Draw no longer flips active. Avatar hiding is EphemeralAvatarGate. Kept at 0 for older diagnostics.</summary>
		public static int LastUiHidden { get; private set; }
		private static Hook _saveData;

		public static void Install()
		{
			Remove();
			On_Player.Update += SkipUpdate;
			On_Player.Hurt_PlayerDeathReason_int_int_refHurtInfo_bool_bool_int_bool_float_float_float += InterceptHurt;
			On_Player.KillMe += BlockKillMe;
			On_Player.AddBuff += BlockAddBuff;
			On_Player.SavePlayer += SkipSave;
			On_Player.InternalSavePlayerFile += SkipInternalSave;
			On_Player.Serialize += SkipSerialize;
			On_Player.SavePlayerFile_Vanilla += SkipVanillaFile;
			On_Player.SavePlayerFile_Write += SkipWriteFile;
			// PlayerIO is internal to tModLoader. Resolve it by name so the mod does not need InternalsVisibleTo.
			var playerIo = typeof(Player).Assembly.GetType("Terraria.ModLoader.IO.PlayerIO");
			var saveData = playerIo?.GetMethod("SaveData", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
			if (saveData != null)
				_saveData = new Hook(saveData, (SaveDataHook)SkipPlayerIoSaveData);
			EphemeralAvatarGate.Install();
		}

		public static void Remove()
		{
			EphemeralAvatarGate.Remove();
			On_Player.Update -= SkipUpdate;
			On_Player.Hurt_PlayerDeathReason_int_int_refHurtInfo_bool_bool_int_bool_float_float_float -= InterceptHurt;
			On_Player.KillMe -= BlockKillMe;
			On_Player.AddBuff -= BlockAddBuff;
			On_Player.SavePlayer -= SkipSave;
			On_Player.InternalSavePlayerFile -= SkipInternalSave;
			On_Player.Serialize -= SkipSerialize;
			On_Player.SavePlayerFile_Vanilla -= SkipVanillaFile;
			On_Player.SavePlayerFile_Write -= SkipWriteFile;
			_saveData?.Dispose();
			_saveData = null;
			LastUiHidden = 0;
			CanRouteHit = null;
		}

		/// <summary>Identities never run the host's player update: no second physics/HP/DOT authority exists.</summary>
		private static void SkipUpdate(On_Player.orig_Update orig, Player self, int i)
		{
			if (LocalParticipantRegistry.IsEphemeral(self)) return;
			orig(self, i);
		}

		/// <summary>A Terraria hit on an identity is offered to the Melee arbiter of its victim slot; host HP stays untouched.</summary>
		private static double InterceptHurt(On_Player.orig_Hurt_PlayerDeathReason_int_int_refHurtInfo_bool_bool_int_bool_float_float_float orig,
			Player self, PlayerDeathReason source, int damage, int direction, out Player.HurtInfo info,
			bool pvp, bool quiet, int cooldown, bool dodgeable, float armorPenetration, float scalingArmorPenetration, float knockback)
		{
			if (!LocalParticipantRegistry.IsEphemeral(self))
				return orig(self, source, damage, direction, out info, pvp, quiet, cooldown, dodgeable,
					armorPenetration, scalingArmorPenetration, knockback);
			info = default;
			int slot = LocalParticipantRegistry.SlotOf(self);
			if (slot > 0 && !pvp && CanRouteHit?.Invoke() == true)
				HitBridge.OnHurtAttempt(self, source, cooldown, damage, direction, knockback, slot);
			// Geometry capsules (HitBridgeDummies) and this explicit Hurt share one victim arbiter and source
			// identity, so a contact cannot be applied twice; the caller keeps its Hurt == 0.
			return 0;
		}

		private static void BlockKillMe(On_Player.orig_KillMe orig, Player self, PlayerDeathReason damageSource, double dmg, int hitDirection, bool pvp)
		{
			if (LocalParticipantRegistry.IsEphemeral(self)) return;
			orig(self, damageSource, dmg, hitDirection, pvp);
		}

		private static void BlockAddBuff(On_Player.orig_AddBuff orig, Player self, int type, int time, bool quiet, bool foodHack)
		{
			if (LocalParticipantRegistry.IsEphemeral(self)) return;
			orig(self, type, time, quiet, foodHack);
		}

		/// <summary>An identity is never persisted: no ghost actor in saves, maps or mod data.</summary>
		private static void SkipSave(On_Player.orig_SavePlayer orig, PlayerFileData file, bool skipMapSave)
		{
			if (ExcludedSave(file)) return;
			orig(file, skipMapSave);
		}

		private static void SkipInternalSave(On_Player.orig_InternalSavePlayerFile orig, PlayerFileData file)
		{
			if (ExcludedSave(file)) return;
			orig(file);
		}

		private static void SkipSerialize(On_Player.orig_Serialize orig, PlayerFileData file, Player player, BinaryWriter writer)
		{
			bool fileExcluded = ExcludedSave(file);
			bool playerExcluded = player != null && LocalParticipantRegistry.IsEphemeral(player);
			if (playerExcluded && !fileExcluded) SaveExclusions++;
			if (fileExcluded || playerExcluded) return;
			orig(file, player, writer);
		}

		private static byte[] SkipVanillaFile(On_Player.orig_SavePlayerFile_Vanilla orig, PlayerFileData file)
		{
			if (ExcludedSave(file)) return Array.Empty<byte>();
			return orig(file);
		}

		private static void SkipWriteFile(On_Player.orig_SavePlayerFile_Write orig, PlayerFileData file, byte[] plrData, TagCompound tplrData)
		{
			if (ExcludedSave(file)) return;
			orig(file, plrData, tplrData);
		}

		private delegate TagCompound SaveDataTrampoline(Player player);
		private delegate TagCompound SaveDataHook(SaveDataTrampoline orig, Player player);

		/// <summary>PlayerIO.SaveData is the mod-data half of the save. An identity has no player file.</summary>
		private static TagCompound SkipPlayerIoSaveData(SaveDataTrampoline orig, Player player)
		{
			if (player != null && LocalParticipantRegistry.IsEphemeral(player))
			{
				SaveExclusions++;
				return new TagCompound();
			}
			return orig(player);
		}

		private static bool ExcludedSave(PlayerFileData file)
		{
			if (file == null || !LocalParticipantRegistry.IsEphemeral(file.Player)) return false;
			SaveExclusions++;
			return true;
		}

	}
}
