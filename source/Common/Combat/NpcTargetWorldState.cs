// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Runtime.CompilerServices;
using MeleeTerraria.Common.Physics;
using Terraria.DataStructures;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>Private body state and next-step WOF commands. Host HP and Player.Update are never used.</summary>
	public static class NpcTargetWorldState
	{
		private sealed class State { public LocalParticipantRegistry.Handle Life; public NPC Wall; public bool Gross; public int TongueTime; public uint Frame; public bool Prepared; public ulong ContactTick; public bool ContactOffered; }
		private static readonly ConditionalWeakTable<Player, State> States = new();
		public static bool TongueRequested(Player p)
		{
			if (p == null || !States.TryGetValue(p, out var s) || !s.Gross || s.Wall == null || !s.Wall.active || !p.active || p.dead || p.ghost) return false;
			NPC wall = s.Wall;
			return p.position.Y < Main.UnderworldLayer * 16 ||
				(wall.direction < 0 ? p.Center.X > wall.Center.X + 40 : p.Center.X < wall.Center.X - 40);
		}
		public static void Update(Player p)
		{
			bool realLocal = LocalParticipantRegistry.IsRealLocal(p);
			if (!realLocal && !LocalParticipantRegistry.IsEphemeral(p)) return;
			int index = Main.wofNPCIndex;
			NPC wall = (uint)index < (uint)Main.npc.Length ? Main.npc[index] : null;
			if (!p.active || p.dead || p.ghost || wall == null || !wall.active || wall.type != NPCID.WallofFlesh ||
				Main.maxTilesY <= 250 || !float.IsFinite(wall.position.X)) { Clear(p); return; }
			State s = States.GetValue(p, _ => new State());
            int slot=LocalParticipantRegistry.CommandSlot(p);
            if(slot<0) { Clear(p); return; }
            var life=LocalParticipantRegistry.HandleOfSlot(slot);
            if(!s.Life.Equals(life)) { s.Wall=null; s.Gross=false; s.TongueTime=0; s.Prepared=false; s.ContactOffered=false; s.Life=life; }
			if (!ReferenceEquals(s.Wall, wall)) { s.Wall = wall; s.Gross = false; s.TongueTime = 0; s.Prepared = false; s.ContactOffered = false; }
			float boundary = wall.position.X + 40 - (wall.direction > 0 ? 96 : 0);
			// WOFTongue adds Horrified here; UpdateBuffs keeps it while this WOF exists.
			if (p.position.Y > (Main.maxTilesY - 250) * 16 &&
				p.position.X > boundary - 1920 && p.position.X < boundary + 1920) s.Gross = true;
			// Vanilla owns gross/tongued on the real local Player. The engine position is the authority.
			if (!realLocal) p.gross = s.Gross;
		}
        /// <summary>Previous Tongue buff drives motion; current body geometry requests the next buff.</summary>
        public static bool Prepare(Player p, uint frame, out NpcTargetWofCommand command)
        {
            command = default;
            int slot = LocalParticipantRegistry.CommandSlot(p);
            bool realLocal = LocalParticipantRegistry.IsRealLocal(p);
            Update(p);
            if (slot < 0 || !States.TryGetValue(p, out var s) || !s.Gross ||
                (s.Prepared && s.Frame == frame)) return false;
            s.Prepared = true; s.Frame = frame;
            NPC wall = s.Wall;
            bool moving = s.TongueTime > 0;
            Vector2 delta = Vector2.Zero;
            if (moving)
            {
                Vector2 target = wall.Center + new Vector2(wall.direction * 200, 0);
                delta = target - p.Center;
                float distance = (float)Math.Sqrt(delta.X * delta.X + delta.Y * delta.Y);
                float speed = Main.expertMode ? MathHelper.Lerp(11, 22, Math.Min(1, wall.velocity.Length() / 5)) : 11;
                if (distance > speed) delta *= speed / distance;
                else s.TongueTime = 0;
            }
            Vector2 center = p.Center + delta;
            uint reason = moving && s.TongueTime > 0
                ? Vector2.Distance(center, wall.Center) > 3000 ? 11u
                  : wall.position.X < 608 || wall.position.X > (Main.maxTilesX - 38) * 16 ? 12u : 0u
                : 0u;
            if (s.TongueTime > 0) s.TongueTime--;
            bool request = p.position.Y + delta.Y < Main.UnderworldLayer * 16 ||
                (wall.direction < 0 ? center.X > wall.Center.X + 40 : center.X < wall.Center.X - 40);
            if (request) s.TongueTime = 10;
            if (!realLocal) p.tongued = s.TongueTime > 0;
            if (!moving) return false;
            command = new NpcTargetWofCommand { Size = 32, Slot = slot, Frame = frame, Flags = 1,
                Dx = delta.X / MeleeUnits.ToPixels, Dy = -delta.Y / MeleeUnits.ToPixels, DeathReason = reason };
            return true;
        }
        /// <summary>The special WOF strip shares the same NPC source ID and per-victim arbiter as capsule contact.</summary>
        public static void OfferContact(Player p)
        {
            int slot = LocalParticipantRegistry.CommandSlot(p);
            if (slot < 0 || !States.TryGetValue(p, out var s) || !s.Gross ||
                (s.ContactOffered && s.ContactTick == Main.GameUpdateCount)) return;
            s.ContactOffered = true; s.ContactTick = Main.GameUpdateCount;
            NPC wall = s.Wall;
            if (wall == null || !wall.active) return;
            float boundary = wall.position.X + 40 - (wall.direction > 0 ? 96 : 0);
            if (p.position.X + p.width > boundary && p.position.X < boundary + 140)
                HitBridge.OnHurtAttempt(p, PlayerDeathReason.ByNPC(wall.whoAmI), -1,
                    wall.GetAttackDamage_ScaledByStrength(50), wall.direction, 4.5f, slot);
        }
		public static void Reset() => States.Clear();

		/// <summary>
		/// U01: what Terraria's death (UpdateDead) would have cleared, after the mod's own respawn of the real local player: the Wall
		/// of Flesh's The Tongue and Horrified. The mod never lets the player die, so they survived the respawn: The Tongue never
		/// ends by itself while the Wall lives (UpdateBuffs refreshes it), and far from the Wall WOFTongue kills again
		/// (KillMe, reason 11), which PreKill turned into another respawn, every tick (the infinite respawn of U01).
		/// </summary>
		public static void ForgetVanillaTongue(Player p)
		{
			if (p == null)
				return;
			p.ClearBuff(BuffID.TheTongue);
			p.ClearBuff(BuffID.Horrified);
			p.tongued = false;
			p.gross = false;
		}
        public static void Clear(Player p)
		{
			if (p == null) return;
			bool realLocal = LocalParticipantRegistry.IsRealLocal(p);
			if (!realLocal && !LocalParticipantRegistry.IsEphemeral(p)) return;
			States.Remove(p);
			if (!realLocal) { p.gross = false; p.tongued = false; }
		}
	}
}
