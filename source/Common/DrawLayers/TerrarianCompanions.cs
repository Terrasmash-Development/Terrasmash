// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.DataStructures;
using Terraria.ModLoader;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Configs;
using MeleeTerraria.Common.Players;
using MeleeTerraria.Common.Rendering;
using MeleeTerraria.Common.UI.Hud;

namespace MeleeTerraria.Common.DrawLayers
{
    // Companions continue even while the vanilla player is dead and has no player draw/update hook.
    public sealed class TerrarianCompanions : ModSystem
    {
        public override void PreUpdatePlayers()
        {
            if (EngineConfig.Enabled && !Main.gameMenu) EngineDriver.StepCompanions(Main.LocalPlayer);
        }
        public override void PostDrawTiles()
        {
            if (Main.dedServ || Main.gameMenu || !EngineDriver.CompanionsOnly) return;
            var draw = new PlayerDrawSet { DrawDataCache = new List<DrawData>() };
            FighterDrawLayer.DrawDetachedCompanions(ref draw);
            if (draw.DrawDataCache.Count == 0) return;
            Main.spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, Main.DefaultSamplerState,
                DepthStencilState.None, RasterizerState.CullNone, null, Main.GameViewMatrix.TransformationMatrix);
            foreach (DrawData data in draw.DrawDataCache) data.Draw(Main.spriteBatch);
            Main.spriteBatch.End();
        }
    }
    public partial class FighterDrawLayer
    {
        internal static void DrawDetachedCompanions(ref PlayerDrawSet draw)
        {
            var s = EngineDriver.Session;
            if (!EngineDriver.CompanionsOnly || s == null) return;
            var fighter = Main.LocalPlayer.GetModPlayer<MeleePlayer>().Fighter;
            EffectsRenderer.DrawLayer(ref draw, 0);
            for (int slot = 1; slot < MeleeCore.MaxSlots; slot++)
            {
                if (!s.HasOther(slot)) continue;
                if (FighterRenderer.TryGetFighterView(slot, out var view)) DrawModelView(ref draw, view);
                else if (FighterRenderer.TryGetHeldFighterView(slot, out var held)) DrawModelView(ref draw, held, held: true);
                var state = s.OtherStates[slot];
                var feet = EngineDriver.UnitsToWorld(state.PosX, state.PosY) - Main.screenPosition;
                // N10: Melee's player tag (PlayerTagSystem); the old marker only as its stand-in.
                if (state.ActionState > 11 && !PlayerTagSystem.Request(slot, state, s.IsDummy(slot))) DrawPortMarker(ref draw, feet, fighter, slot, s.IsDummy(slot) ? CpuDummies.CpuMarkerColor : null);
            }
            for (int i = 0; i < FighterRenderer.ItemViewCount; i++) DrawModelView(ref draw, FighterRenderer.ItemView(i));
            DrawStandInShields(ref draw, s, null);
            EffectsRenderer.DrawLayer(ref draw, 1);
        }
    }
}
