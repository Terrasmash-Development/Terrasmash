// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;
using MeleeTerraria.Common.Configs;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.Modes;
using MeleeTerraria.Common.Physics;
using MeleeTerraria.Common.Camera;
using MeleeTerraria.Common.Terrasmash;
using MeleeTerraria.Common.UI.Css;

namespace MeleeTerraria.Common.Engine
{
    public static partial class EngineDriver
    {
        public static bool HasCompanions => !_gaveUp && _session?.Ready == true && _session.OtherCount > 0;
        public static bool CompanionsOnly => HasCompanions && _session.LocalDetached;

        /// <summary>Melee fighters need the local engine, which only runs in single player worlds (<see cref="Applies"/>).</summary>
        public static bool FightersPlayHere => Main.netMode == Terraria.ID.NetmodeID.SinglePlayer;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int ReplaceSlotFn(int slot, int kind, float x, float y, float facing);

        /// <summary>The export that takes slot 0 out while slots 1..3 go on (MTB v2.27).</summary>
        private const string ReplaceSlotExport = "mtb_replace_slot";

        private static int ReplaceLocal(int kind, float x, float y, float facing)
        {
            if (!MeleeCore.EnterLive())
                return MeleeCore.E_STATE;
            if (!MeleeCore.IsLoaded || !MeleeCore.TryGetLoadedExport(ReplaceSlotExport, out var fn))
            {
                Log("[engine] Terrarian with local companions requires mtb_replace_slot (MTB v2.27).", chat: false);
                return MeleeCore.E_STATE;
            }
            return Marshal.GetDelegateForFunctionPointer<ReplaceSlotFn>(fn)(0, kind, x, y, facing);
        }
        public static bool DetachLocal() => DetachLocal(false);
        internal static bool DetachLocal(bool keepCamera)
        {
            if (!HasCompanions || ReplaceLocal(-1, 0f, 0f, 1f) < 0) return false;
            _session.LocalDetached = _session.LocalHandOverSeen = true;
            _session.LocalHeld = false;   // HoldLocal sets it again; any other caller is the Terrarian
            _haveTarget = _respawnRequested = false;
            _placedTick = uint.MaxValue;
            HostMovementGate.End();
            if (!keepCamera) Common.Camera.MeleeCameraSystem.ReleaseFighter();
            Common.Rendering.FighterRenderer.ReleaseLocal();
            Common.UI.Hud.HudSystem.ReleaseLocal(joined: false);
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
            _session.LocalHeld = false;
            _session.CharKind = kind;
            _selectedCharKind = kind;
            _respawnRequested = false;
            SyncLocalRespawn(p);
            // The hand-over is done: from here his life is carried like anyone's (a teleport re-creates him with his damage and stocks).
            _session.LocalHandOverSeen = false; // rj-done
            _haveTarget = true;
            Common.Rendering.FighterRenderer.ReleaseLocal();
            Common.UI.Hud.HudSystem.ReleaseLocal(joined: true);
            return true;
        }
        private static uint _companionTick = uint.MaxValue;
        public static void StepCompanions(Player p)
        {
            if (p == null || !Applies(p) || !CompanionsOnly || HeldBehindUi || Main.gameMenu || _companionTick == Main.GameUpdateCount) return;
            _companionTick = Main.GameUpdateCount;
            if (Combat.TerrarianDuel.Active && !MeleeModes.AnchorActive && MeleeCoreCollision.HasPreservingReload &&
                !InsideReloadBox(p) && Main.GameUpdateCount - _lastReloadTick >= MinTicksBetweenReloads && !Reload(p)) return;
            LocalPads.Feed(_session);
            Combat.AutoAimSystem.PrepareTerrarian(_session, p);
            Common.Camera.MeleeCameraSystem.BeforeStep(_session);
            _session.Step(default, TerrarianCpu.Pads(p, _session));
            if (!_session.Ready) { GiveUp("the engine stopped", _session.FailReason); return; }
            NoteEngineLived();
            _afterStepDispatch.Invoke(AfterStep, p, _session, message => Log(message, chat: false));
        }

        // ---------------------------------------------------------------- terrarian-p1: the character screen's Terrarian start

        /// <summary>What a Terrarian start keeps before it touches anything, to give the match that was up back if it fails.</summary>
        private sealed class TerrarianUndoState
        {
            public EngineSession.SlotsMirror Slots;
            public MatchLife Life;
            public CpuDummies.CreationRecord Record;
            public TerrasmashMatchPlan Plan;
        }

        private static TerrarianUndoState _terrarianUndo;

        /// <summary>
        /// What the engine holds before a Terrarian start (what a creation that fails must give back), and a copy of it taken now, before
        /// the prepare: the fighters' C# side (EngineSession.SaveSlots), the life snapshot (MeleeModes.SaveLife), the creation record and
        /// the published plan (Astra review 3, H3).
        /// </summary>
        internal static TerrarianStartBefore CaptureTerrarianBefore(bool terrarianSelected)
        {
            _terrarianUndo = new TerrarianUndoState
            {
                Slots = _gaveUp ? null : _session?.SaveSlots(),
                Life = MeleeModes.SaveLife(),
                Record = CpuDummies.SaveCreationRecord(),
                Plan = TerrasmashSystem.Plan,
            };
            return terrarianSelected ? (CompanionsOnly ? TerrarianStartBefore.TerrarianWithPartners : TerrarianStartBefore.TerrarianAlone)
                : _gaveUp ? TerrarianStartBefore.GaveUp : TerrarianStartBefore.Fighter;
        }

        /// <summary>The Start went through: nothing to give back any more.</summary>
        internal static void ForgetTerrarianUndo() => _terrarianUndo = null;

        /// <summary>
        /// Before anything of the match changes: can the engine create the Terrarian's partners now? Null when it can; else the
        /// screen's notice (<see cref="TerrarianStart"/>), with the detail for client.log. Loads melee_core.dll and starts a session
        /// when there is none (a fresh process with a character saved as the Terrarian has never created a fighter), and a Start after
        /// a give-up takes its one new try, as a fighter's Start does. Distinguishes "could not start" from "this DLL has no
        /// mtb_replace_slot". A refusal leaves the engine as it was (a re-entry that cannot go on gives up again).
        /// </summary>
        internal static string PrepareTerrarianPartners(Player p, out string detail)
        {
            detail = null;
            if (p == null || !Applies(p))
            {
                detail = "not the local player in single player";
                return TerrarianStart.NoticeEngineStart;
            }
            if (!EngineConfig.Enabled)
            {
                detail = "Engine Config > Use Melee Engine is off: the partners are engine fighters";
                return TerrarianStart.NoticeEngineOff;
            }
            ForgetAnotherWorld();
            // A DLL that is already loaded is asked first: a refusal then touches nothing at all (no re-entry, no new session).
            if (MeleeCore.IsLoaded && !MeleeCore.TryGetLoadedExport(ReplaceSlotExport, out _))
            {
                detail = $"{MeleeCore.LoadedPath} has no {ReplaceSlotExport} (MTB v2.27): slot 0 cannot leave while the partners play";
                return TerrarianStart.NoticeNoDetach;
            }
            bool reentered = false;
            if (_gaveUp)
            {
                ReenterAfterGiveUp();   // the Start is an explicit request: one new try (EngineDriver.PreUpdate does the same for a fighter)
                reentered = true;
            }
            EngineSession created = null;
            if (_session == null)
            {
                created = NewSession();
                if (!created.Start(DllPath(), FilesDir()))
                {
                    detail = (created.PathNotice ?? "melee_core.dll could not start") + " (" + created.FailReason + ")";
                    if (reentered)
                    {
                        _session = created;
                        GiveUp(created.PathNotice ?? "melee_core.dll could not start", created.FailReason);
                    }
                    return TerrarianStart.NoticeEngineStart;
                }
                _session = created;
                LogReady(created);
            }
            if (!_session.CanSpawn)
            {
                detail = "the engine session cannot create fighters: " + _session.FailReason;
                UndoPrepare(reentered, created, detail);
                return TerrarianStart.NoticeEngineStart;
            }
            if (!MeleeCore.TryGetLoadedExport(ReplaceSlotExport, out _))
            {
                detail = $"{MeleeCore.LoadedPath} has no {ReplaceSlotExport} (MTB v2.27): slot 0 cannot leave while the partners play";
                UndoPrepare(reentered, created, detail);
                return TerrarianStart.NoticeNoDetach;
            }
            return null;
        }

        /// <summary>A refused prepare gives back what it changed: the re-entry gives up again, a session it started goes.</summary>
        private static void UndoPrepare(bool reentered, EngineSession created, string why)
        {
            if (reentered)
            {
                GiveUp("the Terrarian's partners cannot be created", why);
                return;
            }
            if (created != null && ReferenceEquals(_session, created))
            {
                created.Shutdown();
                _session = null;
            }
        }

        /// <summary>
        /// The Terrarian's partners (the plan's P2-P4 humans, engine slots 1..3 = their own ports) are created where P1 stands, with a
        /// stand-in fighter in slot 0 that <see cref="DetachLocal"/> takes out before any step. The plan is staged for this one
        /// creation only (TerrasmashSystem.StageForCreation): nothing is published here. The life is a fresh one (a new match: a
        /// partner never carries a life an earlier creation left, MeleeModes.NoteNewLife). The mesh and the partners' places are worked
        /// out first: a failure there touches nothing. From the creation on, the DLL is initialised again, so the fighters it held
        /// before are gone whatever happens next (the caller then gives the previous state back: <see cref="DropFailedTerrarianPartners"/>).
        /// </summary>
        internal static PartnerCreation CreateTerrarianPartners(Player p, TerrasmashMatchPlan plan, out string detail)
            => CreateTerrarianPartners(p, plan, freshLife: true, EngineSession.MarioCharKind, out detail);

        /// <summary>
        /// The creation itself. <paramref name="freshLife"/> false is the rebuild of the partners of the match that was up (a failed start's
        /// undo): their places come from the session's restored C# side and their lives from the restored snapshot, with the same stand-in
        /// kind as then (<paramref name="standInKind"/>), so MatchLife.WhyFresh sees the same creation and carries every life.
        /// </summary>
        private static PartnerCreation CreateTerrarianPartners(Player p, TerrasmashMatchPlan plan, bool freshLife, int standInKind, out string detail)
        {
            detail = null;
            if (_session == null || !_session.CanSpawn || p == null)
            {
                detail = "no engine session that can create fighters";
                return PartnerCreation.NotStarted;
            }
            CpuDummies.CreationRecord record = CpuDummies.SaveCreationRecord();
            using (TerrasmashSystem.StageForCreation(plan))
            {
                Vector2 feet = Feet(p);
                int ox = (int)MathF.Round(feet.X);
                int oy = (int)MathF.Round(feet.Y / TileCollision.TilePx) * TileCollision.TilePx;
                float ux = TileCollision.PxToUnitsX((int)MathF.Round(feet.X), ox);
                float uy = TileCollision.PxToUnitsY((int)MathF.Round(feet.Y), oy) + SpawnLiftUnits;
                SlotSpec[] partners = CpuDummies.ForCreation(_session, ox, oy, "terrarian start");
                if (partners == null || partners.Length == 0)
                {
                    CpuDummies.RestoreCreationRecord(record);
                    detail = "the plan has no partner to create";
                    return PartnerCreation.NotStarted;
                }
                // Every planned partner must be in this creation before the engine is touched (a partner left out here would only be
                // found missing after the DLL had been re-initialised).
                int[] planned = TerrarianStart.PartnerSlots(plan);
                for (int port = 1; port < planned.Length; port++)
                    if (planned[port] > 0 && Array.FindIndex(partners, x => x != null && x.Slot == planned[port] && (x.Human == (plan.Kinds[port] == Multiplayer.PortKind.Human)) && x.Port == port) < 0)
                    {
                        CpuDummies.RestoreCreationRecord(record);
                        detail = $"P{port + 1} would not be in the creation (engine slot {planned[port]})";
                        return PartnerCreation.NotStarted;
                    }
                var fighters = new (int X, int Y)[partners.Length + 1];
                fighters[0] = ((int)MathF.Floor(feet.X / TileCollision.TilePx), (int)MathF.Floor(feet.Y / TileCollision.TilePx));
                for (int i = 0; i < partners.Length; i++)
                    fighters[i + 1] = ((int)MathF.Floor(TileCollision.UnitsToPxX(partners[i].X, ox) / TileCollision.TilePx),
                        (int)MathF.Floor(TileCollision.UnitsToPxY(partners[i].Y, oy) / TileCollision.TilePx));
                CollisionMesh mesh = LocalCollisionWindows.Build(fighters, TileCollisionWorld.Classify, ox, oy, out string err);
                if (mesh == null)
                {
                    CpuDummies.RestoreCreationRecord(record);
                    detail = "the terrain around the player is too complex for the engine's collision" + (string.IsNullOrEmpty(err) ? "" : " (" + err + ")");
                    return PartnerCreation.NotStarted;
                }
                // From here the DLL is initialised again (EngineSession.Spawn): the fighters it held are gone.
                MeleeCameraSystem.NoteCreation("terrarian start");
                _session.CharKind = standInKind;   // slot 0's stand-in: taken out by DetachLocal before any step
                try { FighterCreating?.Invoke(_session.CharKind); }   // the renderer also preloads the partners' models (CpuDummies.CreatingKinds)
                catch (Exception e) { ModContent.GetInstance<MeleeTerraria>()?.Logger.Warn("[engine] FighterCreating handler failed: " + e.Message); }
                // 0 here (the countdown begins when the screen closes): without the engine's start lock the partners get neutral pads
                // during Ready (CssMatchStart.InputLocked), as before mtb_set_start_lock.
                _session.StartLockFrames = CssMatchStart.ReadyStepsLeft;
                if (freshLife)
                    MeleeModes.NoteNewLife(); // tp1-fresh
                if (!_session.Spawn(mesh, ux, uy, p.direction < 0 ? -1f : 1f, null, partners))
                {
                    CpuDummies.RestoreCreationRecord(record);
                    detail = "the creation failed: " + _session.FailReason;
                    return PartnerCreation.Failed;
                }
                EngineReenter.NoteSpawn(ref _reentering, ref _reentryAttemptSpent);
                _lastReloadTick = Main.GameUpdateCount;
                MtbFighterState s = _session.State;
                _targetFeet = new Vector2(TileCollision.UnitsToPxX(s.PosX, ox), TileCollision.UnitsToPxY(s.PosY, oy));
                _haveTarget = true;
                _respawnRequested = false;
                Log($"[engine] the Terrarian's partners created (spawn {_session.Spawns}): {_session.OtherCount} of {partners.Length} " +
                    $"({string.Join<SlotSpec>("; ", partners)}); slot 0 is a stand-in until it is taken out; {mesh.Summary()}", chat: false);
                return PartnerCreation.Created;
            }
        }

        /// <summary>
        /// The planned partners the creation does not hold (bit = engine slot): a slot the DLL refused, or one holding another fighter.
        /// EngineSession.Spawn skips a refused slot without failing, so the start checks every planned one before it goes on.
        /// </summary>
        internal static int MissingTerrarianPartners(TerrasmashMatchPlan plan)
        {
            if (plan.Mode == TerrasmashMode.Stock && (!MeleeModes.AnchorActive || MeleeModes.AppliedRules != MatchRules.Smash))
                return 1;
            int missing = 0;
            int[] slots = TerrarianStart.PartnerSlots(plan);
            for (int port = 1; port < slots.Length; port++)
            {
                int slot = slots[port];
                if (slot <= 0)
                    continue;
                SlotSpec spec = _session?.OtherSpec(slot);
                if (_session == null || !_session.IsPlanned(slot) || _session.IsHuman(slot) != (plan.Kinds[port] == Multiplayer.PortKind.Human) || spec == null || spec.Port != port || spec.CharKind != plan.CharKinds[port]) // tp1-missing-check
                    missing |= 1 << slot;
            }
            return missing;
        }

        /// <summary>
        /// A Terrarian start that did not go through: TerrarianStart.Undo decides, <see cref="TerrarianUndoHost"/> does it with what
        /// <see cref="CaptureTerrarianBefore"/> kept (Astra review 3, H3). Returns what happened, for client.log.
        /// </summary>
        internal static string DropFailedTerrarianPartners(Player p, TerrarianStartBefore before, string why, bool touched)
        {
            string done = TerrarianStart.Undo(new TerrarianUndoHost(p, _terrarianUndo), before, why, touched);
            _terrarianUndo = null;
            return done;
        }

        /// <summary>The engine's side of TerrarianStart.Undo.</summary>
        private sealed class TerrarianUndoHost : ITerrarianUndoHost
        {
            private readonly Player _p;
            private readonly TerrarianUndoState _undo;

            public TerrarianUndoHost(Player p, TerrarianUndoState undo)
            {
                _p = p;
                _undo = undo;
            }

            public bool HadFighters => _undo?.Slots != null;

            public void DropAttempt()
            {
                HostMovementGate.End();
                _session?.Shutdown();
                _haveTarget = _respawnRequested = false;
                _placedTick = uint.MaxValue;
                _companionTick = uint.MaxValue;
                LocalPads.Reset();
                MeleeCameraSystem.ReleaseFighter();
                Common.Rendering.FighterRenderer.ReleaseFighter();
                Common.UI.Hud.HudSystem.ReleaseFighter();
            }

            public void PutBackBefore()
            {
                if (_undo == null)
                    return;
                _session?.RestoreSlots(_undo.Slots);
                MeleeModes.RestoreLifeForUndo(_undo.Life);
                CpuDummies.RestoreCreationRecord(_undo.Record);
            }

            /// <summary>SpawnAt as a resync does it: P1's fighter at the feet, the plan's partners where they were, the lives carried.</summary>
            /// <summary>
            /// SpawnAt as a resync does it: P1's fighter at the feet, the plan's partners where they were, the lives carried. SpawnAt also
            /// succeeds when the DLL refused a slot (EngineSession.Spawn skips it), so every participant of the match that was up is
            /// checked afterwards (Astra review 4, R4-3): the slots that did not come back as the same participant are returned.
            /// </summary>
            public int RebuildFighterMatch()
            {
                if (_session == null || !_session.CanSpawn || _p == null || !SpawnAt(_p, "terrarian start undone") || !_session.HasFighter)
                    return -1;
                return LostSinceBefore();
            }

            /// <summary>The partners next to the Terrarian (not a new match), slot 0 out; then the same check. -1: nothing came back.</summary>
            public int RebuildPartners()
            {
                TerrasmashMatchPlan published = _undo?.Plan;
                if (published == null || !TerrarianStart.IsHost(published) || !TerrarianStart.HasPartners(published) || _undo.Slots == null)
                    return -1;
                if (CreateTerrarianPartners(_p, published, freshLife: false, _undo.Slots.Slot0Kind, out _) != PartnerCreation.Created
                    || _session.OtherCount == 0 || !DetachLocal())
                    return -1;
                return LostSinceBefore();
            }

            /// <summary>The engine slots 1..3 of the saved match that do not hold the same participant now (TerrarianStart.MissingAfterRebuild).</summary>
            private int LostSinceBefore()
            {
                var before = new SlotView[MeleeCore.MaxSlots];
                var after = new SlotView[MeleeCore.MaxSlots];
                for (int slot = 1; slot < MeleeCore.MaxSlots; slot++)
                {
                    SlotSpec was = _undo.Slots.Others[slot];
                    before[slot] = was != null && _undo.Slots.Live[slot]
                        ? new SlotView(true, was.CharKind, was.Human, was.Dummy, was.Port) : default;
                    SlotSpec now = _session.OtherSpec(slot);
                    after[slot] = now != null && _session.HasOther(slot) ? new SlotView(true, now.CharKind, now.Human, now.Dummy, now.Port) : default;
                }
                int lost = TerrarianStart.MissingAfterRebuild(before, after);
                if (lost != 0)
                    Log($"[engine] the rebuild of the match that was up is partial: {TerrarianStart.Slots(lost)} did not come back", chat: false);
                return lost;
            }

            /// <summary>The published plan without the ports of those slots; the creation that exists was made for the participants left.</summary>
            public void PublishWithout(int missingSlots)
            {
                TerrasmashMatchPlan published = _undo?.Plan;
                if (published == null || _undo.Slots == null)
                    return;
                int ports = 0;
                for (int slot = 1; slot < MeleeCore.MaxSlots; slot++)
                    if ((missingSlots & (1 << slot)) != 0 && _undo.Slots.Others[slot] != null && _undo.Slots.Others[slot].Port >= 0)
                        ports |= 1 << _undo.Slots.Others[slot].Port;
                TerrasmashMatchPlan left = TerrarianStart.PlanWithout(published, ports);
                if (left == null)
                    return;
                TerrasmashSystem.Begin(left);
                CpuDummies.NoteCreatedFor(left);   // the fighters that exist were created for exactly these participants: they keep their places
                LocalPads.Links.Drop(ports);   // round 7: who did not come back holds no controller any more
            }

            public void GiveUpAgain(string why)
            {
                if (!_gaveUp)
                    GiveUp("the Terrarian's partners could not be created", why);
            }

            public void ReleaseEngine()
            {
                ReleaseFighter();
                MeleeModes.ReleaseLocal();
            }

            public void PublishTerrarianAlone()
            {
                TerrasmashMatchPlan alone = TerrarianStart.AlonePlan(_undo?.Plan);
                if (alone != null)
                    TerrasmashSystem.Begin(alone);
                LocalPads.Links.Drop(0b1110);   // round 7: no partner holds a controller any more
            }
        }
    }
}
