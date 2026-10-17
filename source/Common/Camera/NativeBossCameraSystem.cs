// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using MeleeTerraria.Common.Combat;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.Modes;
using MeleeTerraria.Common.Multiplayer;
using MeleeTerraria.Common.Physics;
using MeleeTerraria.Common.Players;
using MeleeTerraria.Common.Systems;

namespace MeleeTerraria.Common.Camera
{
    // Host policy only. Union, extents, clamps and zoom stay in Camera_8002B3D4.
    // The original Auto timer (subjects outside 0.35-0.65, state_timer 600) does not run:
    // the bridge forces CmSubjectState_Active. CAMERA_BOSS_INTRO is a different mode and is not this camera.
    // Admission does not wait for validity 3. A wide host view can set diagnostic 6 and the next frame still submits.
    public sealed class NativeBossCameraSystem : ModSystem
    {
        private const int PieceCapacity = 256, FamilyCapacity = 64;
        private static readonly NativeBossCamera.Piece[] Pieces = new NativeBossCamera.Piece[PieceCapacity];
        private static readonly BossCameraRoster Roster = new BossCameraRoster();
        private static readonly BossCameraJournal Journal = new BossCameraJournal();
        private static EngineSession _session;
        private static int _spawn = -1;
        private static double _originX, _originY;
        private static uint _epoch, _originRevision;
        private static bool _armed;

        public override void OnWorldLoad() => Reset();
        public override void OnWorldUnload() => Reset();
        public override void Unload() => Reset();

        /// <summary>The next session is a new object whose first spawn count can match the one we already saw.</summary>
        internal static void ReleaseFighter() => Reset();

        private static void ClearNative()
        {
            if (_armed && MeleeCore.IsLoaded) NativeBossCamera.Clear();
            _armed = false;
        }

        private static void Reset()
        {
            ClearNative();
            _session = null;
            _spawn = -1;
            Roster.Clear();
            Journal.Clear();
            if (_epoch != uint.MaxValue) _epoch++;
            if (_originRevision != uint.MaxValue) _originRevision++;
        }

        private static bool SecondHuman(EngineSession s)
        {
            if (s == null) return false;
            for (int i = 1; i < MeleeCore.MaxSlots; i++)
                if (s.IsHuman(i)) return true;
            return false;
        }

        /// <summary>A Terraria boss or miniboss is alive (also R09's "boss active": TerrasmashSystem.JudgeAnchorFight).</summary>
        internal static bool BossAlive()
        {
            NpcDamageProfile.Snapshot();
            for (int i = 0; i < Main.maxNPCs; i++)
            {
                NPC n = Main.npc[i];
                if (n.active && n.life > 0 && NpcDamageProfile.IsBossOrMiniboss(n)) return true;
            }
            return false;
        }

        private static bool FighterReady(EngineSession s)
        {
            Player p = Main.LocalPlayer;
            return !Main.gameMenu && !Main.dedServ && Main.netMode == NetmodeID.SinglePlayer && !Main.gamePaused
                && !CharacterSelectSystem.IsOpen && !MeleeCursorSystem.Active
                && s?.Mesh != null && s.HasFighter
                && p != null && p.active && !p.dead
                && p.GetModPlayer<MeleePlayer>().MeleeModeActive
                && !p.GetModPlayer<MeleePlayer>().HostOwnsMovement
                && EngineDriver.Active(p);
        }

        // CameraSource is passed through and is not a reason to admit. Melee exploration uses that source too.
        private static bool Owner(EngineSession s)
        {
            CameraConfig cfg = ModContent.GetInstance<CameraConfig>();
            // agent:g6-camera-viewport (U10): the explicit arena is the camera's own arena branch (Final Destination's camera block
            // around the anchor), whatever the match setup's participant count: key G alone counts. With CameraConfig.FollowBossWithAnchor
            // (default on) that arena enables the native boss subjects even when "Native boss camera" (exploration too) is off.
            bool explicitArena = MeleeCameraSystem.Arena && !MeleeCameraSystem.Following
                && MeleeModes.AnchorActive && MeleeModes.AppliedPoints != null;
            bool anchorFollow = cfg != null && cfg.FollowBossWithAnchor && explicitArena;
            var produced = BossCameraMembership.FromProduction(new BossCameraMembership.Production
            {
                NativeBossEnabled = cfg != null && (cfg.UseNativeBossCamera || anchorFollow),
                UseMeleeCamera = cfg != null && cfg.UseMeleeCamera,
                FighterReady = FighterReady(s),
                ExplicitArena = explicitArena,
                SecondLocalHuman = SecondHuman(s),
                Following = MeleeCameraSystem.Following,
                TerrariaBossAlive = BossAlive(),
                Source = MeleeCameraSystem.Frame.Source,
            });
            return BossCameraMembership.Admit(produced);
        }

        internal static void BeforeNativeStep(EngineSession s)
        {
            if (!Owner(s)) { ClearNative(); return; }
            if (!NativeBossCamera.Available) { ClearNative(); return; }
            if (!ReferenceEquals(_session, s) || _spawn != s.Spawns)
            {
                ClearNative();
                _session = s;
                _spawn = s.Spawns;
                Roster.Clear();
                Journal.Clear();
                if (_epoch == uint.MaxValue) return;
                _epoch++;
            }
            if (_originX != s.Mesh.OriginPxX || _originY != s.Mesh.OriginPxY || _originRevision == 0)
            {
                ClearNative();
                _originX = s.Mesh.OriginPxX;
                _originY = s.Mesh.OriginPxY;
                if (_originRevision == uint.MaxValue) return;
                _originRevision++;
            }
            int count = CapturePieces();
            // agent:g6-camera-viewport: the largest view the host can show is the viewport contract's game area (16:9 or 4:3, not
            // the whole backbuffer when it has bars) at Terraria's minimum zoom.
            PixelRect area = MeleeCameraSystem.ContentRectFor(Main.screenWidth, Main.screenHeight);
            int areaW = area.Width > 0 ? area.Width : Main.screenWidth, areaH = area.Height > 0 ? area.Height : Main.screenHeight;
            var h = new NativeBossCamera.Header
            {
                Frame = s.State.Frame,
                OriginRevision = _originRevision,
                Flags = 1,
                HostTick = Main.GameUpdateCount,
                Epoch = _epoch,
                MaxViewWidth = (float)(areaW / (MeleeUnits.ToPixels * Math.Max(Main.ForcedMinimumZoom, .05f))),
                MaxViewHeight = (float)(areaH / (MeleeUnits.ToPixels * Math.Max(Main.ForcedMinimumZoom, .05f))),
            };
            if (NativeBossCamera.Set(ref h, Pieces, count) < 0) { ClearNative(); return; }
            _armed = true;
            var stored = new BossCameraJournal.Piece[count];
            for (int i = 0; i < count; i++)
            {
                stored[i] = new BossCameraJournal.Piece
                {
                    Id = Pieces[i].Id,
                    Generation = Pieces[i].Generation,
                    Left = Pieces[i].Left,
                    Bottom = Pieces[i].Bottom,
                    Right = Pieces[i].Right,
                    Top = Pieces[i].Top,
                };
            }
            Journal.Store(new BossCameraJournal.Record
            {
                Frame = h.Frame,
                Epoch = h.Epoch,
                OriginRevision = h.OriginRevision,
                Flags = h.Flags,
                HostTick = h.HostTick,
                MaxViewWidth = h.MaxViewWidth,
                MaxViewHeight = h.MaxViewHeight,
                Pieces = stored,
                Roster = Roster.Capture(),
            });
        }

        // Finite boss pieces are submitted on the first frame and after a wide viewport. Native decides who is linked.
        private static int CapturePieces()
        {
            NpcDamageProfile.Snapshot();
            var raw = new List<NativeBossCamera.Piece>(Main.maxNPCs);
            for (int i = 0; i < Main.maxNPCs; i++)
            {
                NPC n = Main.npc[i];
                if (!n.active || n.life <= 0 || !NpcDamageProfile.IsBossOrMiniboss(n)) continue;
                int key = NpcDamageProfile.VictimKey(n);
                if (n.realLife >= 0)
                {
                    if (n.realLife >= Main.maxNPCs) continue;
                    NPC root = Main.npc[n.realLife];
                    if (!root.active || root.life <= 0 || NpcDamageProfile.VictimKey(root) != key) continue;
                }
                if (key >= 0 || key == int.MinValue) continue;
                var piece = new NativeBossCamera.Piece
                {
                    Id = (uint)-key,
                    Left = (float)((n.position.X - _originX) / MeleeUnits.ToPixels),
                    Right = (float)((n.position.X + n.width - _originX) / MeleeUnits.ToPixels),
                    Bottom = (float)((_originY - n.position.Y - n.height) / MeleeUnits.ToPixels),
                    Top = (float)((_originY - n.position.Y) / MeleeUnits.ToPixels),
                };
                if (!float.IsFinite(piece.Left) || !float.IsFinite(piece.Right) || !float.IsFinite(piece.Top)
                    || !float.IsFinite(piece.Bottom) || Math.Abs(piece.Left) >= 50000 || Math.Abs(piece.Right) >= 50000
                    || Math.Abs(piece.Top) >= 50000 || Math.Abs(piece.Bottom) >= 50000) continue;
                raw.Add(piece);
            }
            raw.Sort((a, b) => a.Id.CompareTo(b.Id));
            var ids = new List<uint>();
            for (int i = 0; i < raw.Count; i++)
                if (ids.Count == 0 || ids[ids.Count - 1] != raw[i].Id) ids.Add(raw[i].Id);
            if (ids.Count > FamilyCapacity || raw.Count > PieceCapacity) return 0;
            int count = 0;
            foreach (uint id in ids)
            {
                var xs = new List<float>();
                var ys = new List<float>();
                for (int i = 0; i < raw.Count; i++)
                {
                    if (raw[i].Id != id) continue;
                    xs.Add((raw[i].Left + raw[i].Right) * 0.5f);
                    ys.Add((raw[i].Bottom + raw[i].Top) * 0.5f);
                }
                bool seen = Roster.TryGet(id, out BossCameraRoster.Member prev) && prev.Seen;
                BossCameraRoster.NearestAnchor(xs, ys, seen, prev.AnchorX, prev.AnchorY, out float ax, out float ay);
                uint generation = Roster.Observe(id, ax, ay, false);
                for (int i = 0; i < raw.Count; i++)
                {
                    if (raw[i].Id != id) continue;
                    NativeBossCamera.Piece piece = raw[i];
                    piece.Generation = generation;
                    Pieces[count++] = piece;
                }
            }
            return count;
        }

        // Restores the recorded roster and resubmits those pieces. It does not recapture Main.npc.
        internal static bool Replay(uint epoch, uint frame)
        {
            if (!Journal.Replay(epoch, frame, Roster, out BossCameraJournal.Record record)) return false;
            int n = record.Pieces == null ? 0 : record.Pieces.Length;
            if (n > PieceCapacity) return false;
            for (int i = 0; i < n; i++)
            {
                Pieces[i] = new NativeBossCamera.Piece
                {
                    Id = record.Pieces[i].Id,
                    Generation = record.Pieces[i].Generation,
                    Left = record.Pieces[i].Left,
                    Bottom = record.Pieces[i].Bottom,
                    Right = record.Pieces[i].Right,
                    Top = record.Pieces[i].Top,
                };
            }
            var header = new NativeBossCamera.Header
            {
                Frame = record.Frame,
                OriginRevision = record.OriginRevision,
                Flags = record.Flags,
                HostTick = record.HostTick,
                Epoch = record.Epoch,
                MaxViewWidth = record.MaxViewWidth,
                MaxViewHeight = record.MaxViewHeight,
            };
            return NativeBossCamera.Set(ref header, Pieces, n) >= 0;
        }
    }
}
