// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using Terraria;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.Physics;
using MeleeTerraria.Common.Camera;

namespace MeleeTerraria.Common.Engine
{
    public static partial class EngineDriver
    {
        public static bool HasCompanions => !_gaveUp && _session?.Ready == true && _session.OtherCount > 0;
        public static bool CompanionsOnly => HasCompanions && _session.LocalDetached;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int ReplaceSlotFn(int slot, int kind, float x, float y, float facing);
        private static int ReplaceLocal(int kind, float x, float y, float facing)
        {
            if (!MeleeCore.EnterLive())
                return MeleeCore.E_STATE;
            if (!MeleeCore.IsLoaded || !MeleeCore.TryGetLoadedExport("mtb_replace_slot", out var fn))
            {
                Log("[engine] Terrarian with local companions requires mtb_replace_slot (MTB v2.27).", chat: false);
                return MeleeCore.E_STATE;
            }
            return Marshal.GetDelegateForFunctionPointer<ReplaceSlotFn>(fn)(0, kind, x, y, facing);
        }
        public static bool DetachLocal()
        {
            if (!HasCompanions || ReplaceLocal(-1, 0f, 0f, 1f) < 0) return false;
            _session.LocalDetached = _session.LocalHandOverSeen = true;
            _haveTarget = _respawnRequested = false;
            _placedTick = uint.MaxValue;
            HostMovementGate.End();
            Common.Camera.MeleeCameraSystem.ReleaseFighter();
            Common.Rendering.FighterRenderer.ReleaseLocal();
            Common.UI.Hud.HudSystem.ReleaseLocal();
            return true;
        }
        public static bool RejoinLocal(Player p, int kind)
        {
            if (!HasCompanions || _session.Mesh == null) return false;
            if (!Reload(p)) return false;
            Vector2 feet = Feet(p);
            float x = TileCollision.PxToUnitsX((int)MathF.Round(feet.X), _session.Mesh.OriginPxX);
            float y = TileCollision.PxToUnitsY((int)MathF.Round(feet.Y), _session.Mesh.OriginPxY) + SpawnLiftUnits;
            try { FighterCreating?.Invoke(kind); }
            catch (Exception e) { Log("[engine] local fighter model preload failed: " + e.Message, chat: false); }
            if (ReplaceLocal(kind, x, y, p.direction < 0 ? -1f : 1f) < 0) return false;
            _session.LocalDetached = false;
            _session.CharKind = kind;
            _selectedCharKind = kind;
            _respawnRequested = false;
            SyncLocalRespawn(p);
            _haveTarget = true;
            Common.Rendering.FighterRenderer.ReleaseLocal();
            Common.UI.Hud.HudSystem.ReleaseLocal();
            return true;
        }
        private static uint _companionTick = uint.MaxValue;
        public static void StepCompanions(Player p)
        {
            if (p == null || !Applies(p) || !CompanionsOnly || Main.gameMenu || _companionTick == Main.GameUpdateCount) return;
            _companionTick = Main.GameUpdateCount;
            LocalPads.Feed(_session);
            Common.Camera.MeleeCameraSystem.BeforeStep(_session);
            _session.Step(default);
            if (!_session.Ready) { GiveUp("the engine stopped", _session.FailReason); return; }
            NoteEngineLived();
            _afterStepDispatch.Invoke(AfterStep, p, _session, message => Log(message, chat: false));
        }
    }
}
