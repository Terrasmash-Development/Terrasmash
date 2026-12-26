// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Modes;
using MeleeTerraria.Common.Physics;
using MeleeTerraria.Common.Players;
using MeleeTerraria.Common.Rendering;
using MeleeTerraria.Common.Terrasmash;

namespace MeleeTerraria.Common.Camera
{
    /// <summary>The final Terraria world view is authoritative for off-screen bubbles and damage.</summary>
    public static class HostVisibility
    {
        private static bool _saidFallback, _saidFailure;
        public static bool UsesHostView => NativeHostView.Available;
        // Called before simulation and again at the interface pass, after Terraria finalises its world matrix.
        // No UI-scale multiplication: these are backbuffer/world pixels; the bubble layer uses InterfaceScaleType.None.
        // agent:g6-camera-viewport (R02 / R08 / R22): the rectangle is the viewport contract's CONTENT rectangle (the game area,
        // 16:9 or 4:3), never the whole backbuffer: a fighter behind a black bar is off screen, with its bubble.
        // agent:ans-camera (row 23): precisely, what the player sees (ViewportContract.Visible): the game area while the anchor's bars
        // are drawn (always, with Melee's camera), the whole screen when no bar is drawn.
        public static int Publish(EngineSession s)
        {
            if (!NativeHostView.Available)
            {
                if (!_saidFallback && MeleeCore.IsLoaded)
                {
                    _saidFallback = true;
                    ModContent.GetInstance<MeleeTerraria>()?.Logger.Info("[visibility] this melee_core.dll has no MTB 2.25 host view exports: using legacy Melee off-screen bubble and damage rules");
                }
                return MeleeCore.E_UNSUPPORTED;
            }
            // Mode 2 until a picture is published. Mode 1 (Visible + body boxes) is the anchor, Terrasmash's camera-limit
            // rule, or Terrasmash's shared 16:9 frame (g52, one human and the KO option off included). The native follow
            // recentre runs only in mode 1. FollowNoOffscreen keeps ignore_offscreen set.
            var v = new NativeHostView.View { Mode = 2 };
            Player p = Main.LocalPlayer;
            bool picture = TerrasmashModes.SharedPictureMode(MeleeModes.AnchorActive, CameraLimitSystem.Active, MeleeCameraSystem.TerrasmashSharedFrame) == 1;
            if (s?.Mesh != null && p != null && p.active && (TerrarianView.Shared(p) ||
                (p.GetModPlayer<MeleePlayer>().MeleeModeActive && EngineDriver.Active(p))) && picture && !Main.gameMenu)
            {
                if (TryViewRectangle(s, ref v))
                {
                    v.Mode = 1;
                    for (int k = 0; k < 4; k++)
                        if (FighterRenderer.TryGetFighterView(k, out RenderView r) && !r.Empty && r.SessionSpawn == s.Spawns && r.HasBodyBounds)
                            v.SetBox(k, r.BodyBounds);
                }
            }
            int rc = NativeHostView.Set(ref v);
            if (rc < 0 && !_saidFailure)
            {
                _saidFailure = true;
                ModContent.GetInstance<MeleeTerraria>()?.Logger.Info($"[visibility] host view rejected ({MeleeCore.Describe(rc)}); suppressing off-screen damage until valid view data returns");
                v = new NativeHostView.View { Mode = 2 };
                NativeHostView.Set(ref v);
            }
            return rc < 0 ? 0 : rc;
        }

        /// <summary>
        /// The game area in engine units about this session's origin: the viewport contract's content rectangle through the inverse
        /// of the draw's world matrix (the last draw's final one before a step; this draw's at the interface pass). Without a contract
        /// yet (no draw since the world opened) the whole final world matrix, as before.
        /// </summary>
        public static bool TryViewRectangle(EngineSession s, ref NativeHostView.View v)
        {
            if (s?.Mesh == null)
                return false;
            ViewportContract c = ViewportContract.Current;
            if (ViewportContract.Published && c.Valid)
            {
                // agent:ans-camera (row 23): what the player sees (the game area when the anchor's bars are drawn, else the whole screen)
                c.VisibleWorldRect(out double l, out double t, out double r, out double b);
                return HostViewMath.Rectangle((float)l, (float)t, (float)r, (float)b, 0f, 0f, s.Mesh.OriginPxX, s.Mesh.OriginPxY, MeleeUnits.ToPixels, ref v);
            }
            Matrix inv = Matrix.Invert(Main.GameViewMatrix.TransformationMatrix);
            Vector2 a = Vector2.Transform(Vector2.Zero, inv);
            Vector2 z = Vector2.Transform(new Vector2(Main.screenWidth, Main.screenHeight), inv);
            return HostViewMath.Rectangle(a.X, a.Y, z.X, z.Y, Main.screenPosition.X, Main.screenPosition.Y,
                                          s.Mesh.OriginPxX, s.Mesh.OriginPxY, MeleeUnits.ToPixels, ref v);
        }
    }
}
