// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using Terraria;
using Terraria.ModLoader;

namespace MeleeTerraria.Common.Rendering
{
	/// <summary>
	/// R14 correction 2 (the user: "apagamos esa luz siendo luchador"): while the local player is drawn as the Melee fighter,
	/// the light the Terrarian's own gear gives off is off; it is back the first tick the Terrarian is shown again.
	///
	/// Already off before this, by TerrariaLockout (attempt 3): Player.ApplyEquipFunctional, GrantArmorBenefits and
	/// UpdateArmorSets do not run for the locked-out player, so no accessory, armor piece or set bonus lights anything
	/// (Magiluminescence, the Jellyfish Necklace and Diving Gear, modded UpdateAccessory / UpdateEquip / UpdateArmorSet), and
	/// with wingsLogic left at 0 the wings' own lights (Player.PlayerFrame wings 27, Player.WingFrame wings 28) stay off too.
	/// What still lit the world around the fighter, and is closed here:
	///  - Player.UpdateArmorLights: the glow of the worn helmet, shirt and greaves (the Mining Helmet...): skipped;
	///  - Player.ItemCheck_EmitHeldItemLight: the held torch, glowstick... and its flame dust (a hidden held item, like the
	///    wings, R14): skipped;
	///  - light submitted from inside Player.ItemCheck (modded held items, ItemLoader.HoldItem), Player.ApplyEquipVanity
	///    (vanity accessories, ItemLoader.UpdateVanity) and Player.PlayerFrame (visible accessories and vanity sets of every
	///    mod, FrameEffects): those methods run as always, only their Lighting.AddLight calls for this player are dropped (a
	///    gate at the start of Lighting's two AddLight overloads that hand the light to the engine).
	/// Light only: no item, equipment slot, buff, stat, flag or movement is changed. The decision is the last ShowsFighter
	/// answer (FighterRenderer.ShownLately, never a new one). The mod's own lights (MeleeCharacterLightSystem,
	/// MeleeProjectileLightSystem, both in PostUpdateEverything) and every projectile, NPC, dust and tile light are outside
	/// these scopes and untouched. Hooks are removed on unload.
	/// </summary>
	public sealed class TerrarianLightGate : ModSystem
	{
		/// <summary>True only inside a gated scope of the fighter's own update: Lighting.AddLight then returns at once.</summary>
		private static bool _off;

		public override void Load()
		{
			if (Main.dedServ)
				return;
			IL_Lighting.AddLight_int_int_float_float_float += GateAddLight;
			IL_Lighting.AddLight_int_int_int_float += GateAddLight;
			On_Player.UpdateArmorLights += UpdateArmorLights;
			On_Player.ItemCheck_EmitHeldItemLight += EmitHeldItemLight;
			On_Player.ItemCheck += ItemCheck;
			On_Player.ApplyEquipVanity_Item += ApplyEquipVanity;
			On_Player.PlayerFrame += PlayerFrame;
		}

		public override void Unload()
		{
			if (Main.dedServ)
				return;
			IL_Lighting.AddLight_int_int_float_float_float -= GateAddLight;
			IL_Lighting.AddLight_int_int_int_float -= GateAddLight;
			On_Player.UpdateArmorLights -= UpdateArmorLights;
			On_Player.ItemCheck_EmitHeldItemLight -= EmitHeldItemLight;
			On_Player.ItemCheck -= ItemCheck;
			On_Player.ApplyEquipVanity_Item -= ApplyEquipVanity;
			On_Player.PlayerFrame -= PlayerFrame;
			_off = false;
		}

		/// <summary>The local player, the real one in Main.player (not a clone or a preview), shown as the fighter.</summary>
		internal static bool LightOff(Player p)
			=> p != null && p.whoAmI == Main.myPlayer && ReferenceEquals(Main.player[p.whoAmI], p) && FighterRenderer.ShownLately(p);

		/// <summary>Prepends "if (gate) return;" to an AddLight overload.</summary>
		private static void GateAddLight(ILContext il)
		{
			var c = new ILCursor(il);
			ILLabel go = c.DefineLabel();
			c.EmitDelegate<Func<bool>>(() => _off);
			c.Emit(OpCodes.Brfalse, go);
			c.Emit(OpCodes.Ret);
			c.MarkLabel(go);
		}

		private static void UpdateArmorLights(On_Player.orig_UpdateArmorLights orig, Player self)
		{
			if (LightOff(self))
				return;
			orig(self);
		}

		private static void EmitHeldItemLight(On_Player.orig_ItemCheck_EmitHeldItemLight orig, Player self, Item sItem)
		{
			if (LightOff(self))
				return;
			orig(self, sItem);
		}

		private static void ItemCheck(On_Player.orig_ItemCheck orig, Player self)
		{
			if (!LightOff(self))
			{
				orig(self);
				return;
			}
			bool was = _off;
			_off = true;
			try { orig(self); }
			finally { _off = was; }
		}

		private static void ApplyEquipVanity(On_Player.orig_ApplyEquipVanity_Item orig, Player self, Item currentItem)
		{
			if (!LightOff(self))
			{
				orig(self, currentItem);
				return;
			}
			bool was = _off;
			_off = true;
			try { orig(self, currentItem); }
			finally { _off = was; }
		}

		private static void PlayerFrame(On_Player.orig_PlayerFrame orig, Player self)
		{
			if (!LightOff(self))
			{
				orig(self);
				return;
			}
			bool was = _off;
			_off = true;
			try { orig(self); }
			finally { _off = was; }
		}
	}
}
