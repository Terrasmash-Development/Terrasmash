// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Generic;
using Terraria;
using Terraria.DataStructures;
using Terraria.ModLoader;
using MeleeTerraria.Common.DrawLayers;

namespace MeleeTerraria.Common.Rendering
{
	/// <summary>
	/// "No Terraria effects for now" (the user): no potion or buff shows on the fighter. R14 (the user): the Terrarian's
	/// wings "and surely other accessories" showed around the fighter after switching from the Terrarian.
	///
	/// FighterDrawLayer already ignores everything Terraria puts in the PlayerDrawSet (it draws with its own colour and
	/// shader 0: no invisibility/stealth alpha, no immune blink, no debuff tint, no dye; afterimages are skipped). What it
	/// cannot stop are the other player layers: the buff overlays (ice block, cobweb, sparks, ice barrier, beetles, solar
	/// shield, Forbidden ring), the body (MeleePlayer.FrameEffects blanks it, but Frozen, Stoned and Webbed stop Terraria
	/// from framing the player and the plain body was drawn over the fighter, lab pass 2), and every piece of equipment
	/// the Terrarian wears: wings, capes, balloons,
	/// shields, gloves, necklaces, face and waist accessories, shoes, backpacks, tails, the held item, vanity and dyes,
	/// and the layers other mods add for their own wings and accessories. So while the fighter is drawn
	/// (FighterRenderer.ShowsFighter, the same condition as FighterDrawLayer) EVERY registered player layer is hidden
	/// except FighterDrawLayer itself, which draws the fighter, its effects, items, shields and the other slots. Hidden
	/// layers also skip their children (PlayerDrawLayer.DrawWithTransformationAndChildren), and tModLoader resets every
	/// layer to visible before each player draw (PlayerDrawLayerLoader.GetDrawLayers), so the hide lasts one draw: when the
	/// fighter is not shown (the Terrarian is picked again, a mount, a hook, the engine unavailable...) the Terraria player
	/// is drawn exactly as it is.
	/// Drawing only: no item, equipment slot, buff, flag or timer of the player is changed (gameplay, flight and physics
	/// are left as they are).
	/// </summary>
	public class FighterBuffVisuals : ModPlayer
	{
		private static bool _logged;

		public override void HideDrawLayers(PlayerDrawSet drawInfo)
		{
			// Only the player object the world draws. ShowsFighter caches its answer per whoAmI, and a Player that is not
			// in Main.player (the select panel's Terrarian head, a First Fractal clone) has whoAmI 0 like the local player:
			// it is a picture of the Terrarian and must keep its layers.
			if (Main.player[Player.whoAmI] != Player || !FighterRenderer.ShowsFighter(Player))
				return;
			PlayerDrawLayer fighter = ModContent.GetInstance<FighterDrawLayer>();
			IReadOnlyList<PlayerDrawLayer> layers = PlayerDrawLayerLoader.Layers;
			for (int i = 0; i < layers.Count; i++)
				if (layers[i] != fighter)
					layers[i].Hide();
			if (_logged)
				return;
			_logged = true;
			var modded = new List<string>();
			for (int i = 0; i < layers.Count; i++)
				if (layers[i] != fighter && layers[i].Mod != null)
					modded.Add(layers[i].FullName);
			Mod.Logger.Info($"[3d] player layers hidden over the fighter: all {layers.Count - 1} registered except FighterDrawLayer " +
			                $"({layers.Count - 1 - modded.Count} vanilla; modded: {(modded.Count == 0 ? "none" : string.Join(", ", modded))})");
		}

		public override void Unload() => _logged = false;
	}
}
