// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.Enums;
using Terraria.ID;
using Terraria.ModLoader;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Modes;
using MeleeTerraria.Common.Physics;

namespace MeleeTerraria.Common.Combat
{
	public sealed class WorldInteractSystem : ModSystem
	{
		private readonly record struct CutKey(int Kind, uint Owner, uint Group, uint Activation);
		private sealed class CutVisit
		{
			public readonly HashSet<(int, int)> Tiles = new();
			public uint Frame;
		}
		private static readonly Dictionary<CutKey, CutVisit> _cuts = new();
		private static readonly List<CutKey> _expired = new();
		private static readonly MtbHitbox[] _hits = new MtbHitbox[1024];
		private static readonly DummyBody[] _bodies = { new(), new(), new(), new() };
		private static readonly DummyBody _partnerBody = new();
		private static readonly List<(int Slot, MtbFighterState State)> _partners = new();
		private static readonly MtbHurtbox[] _hurt = new MtbHurtbox[DummyBody.MaxCapsules];
		private static EngineSession _session;
		private static int _spawns;
		internal static bool CheckingPickup;

		internal static bool OwnsLiveWorld(Player p) => p != null && !Main.gameMenu &&
			Main.netMode == NetmodeID.SinglePlayer && !MatchEnvironmentSystem.PauseWorld && EngineDriver.Active(p);
		internal static bool IsHeart(Item item) => item.type == ItemID.Heart || item.type == ItemID.CandyApple || item.type == ItemID.CandyCane;

		public override void Load() => EngineDriver.AfterStep += AfterStep;
		public override void Unload() { EngineDriver.AfterStep -= AfterStep; Reset(); }
		public override void OnWorldLoad() => Reset();
		public override void OnWorldUnload() => Reset();
		private static void Reset()
		{
			_cuts.Clear(); _session = null; CheckingPickup = false; MeleeHeartCollector.Reset();
			foreach (var body in _bodies) body.Clear();
			_partners.Clear();
		}

		private static void AfterStep(Player p, EngineSession s)
		{
			if ((!OwnsLiveWorld(p) && !MeleeHeartActors.WorldSession(out _)) || s?.Mesh == null) { Reset(); return; }
			if (_session != s || _spawns != s.Spawns)
			{
				Reset(); _session = s; _spawns = s.Spawns;
			}
			InteractionPolicyHost.ObserveItems(s); // Also track ownership when enemy damage is disabled.
			for (int slot = 0; slot < MeleeCore.MaxSlots; slot++)
			{
				bool present = slot == 0 || s.HasOther(slot);
				if (present && InteractionPolicy.MayBreakWorld(InteractionPolicyHost.RoleOf(s, slot)) && HitBridgeNative.TryBind())
					Cut(p, s, HitBridgeNative.ReadHitboxes(slot, _hits));
				MtbFighterState st = slot == 0 ? s.State : s.OtherStates[slot];
				var body = _bodies[slot];
				if (!present || (slot != 0 && !s.IsHuman(slot)) || DummyBody.Bodyless(in st)) { body.Clear(); continue; }
				int n = HitBridgeVictimNative.HasHurtboxes ? HitBridgeVictimNative.ReadHurtboxes(slot, _hurt) : 0;
				body.Set(slot, in st, s.Mesh.OriginPxX, s.Mesh.OriginPxY, _hurt, Math.Max(0, n));
				OpenDoors(body, in st, slot == 0 ? s.LastPad.StickX : s.OtherPads[slot].StickX);
				float stickY = slot == 0 ? s.LastPad.StickY : s.OtherPads[slot].StickY;
				if (Math.Abs(st.SelfVelY) < 0.01f && Math.Abs(stickY) >= 0.2875f) OpenTrapdoors(body, stickY);
			}
			TileCollisionStreaming.ReadPartners(s, _partners);
			foreach (var (slot, partner) in _partners)
			{
				if ((slot != 0 && !s.IsHuman(slot)) || DummyBody.Bodyless(in partner)) continue;
				_partnerBody.Set(slot, in partner, s.Mesh.OriginPxX, s.Mesh.OriginPxY, null, 0);
				// A blocked Nana has no stick to read: her facing counts while walking (15-17), dashing or running (20-22).
				// Idle, turning and braking do not, since she may face a door she is not pushing.
				float direction = partner.ActionState is >= 15 and <= 17 or >= 20 and <= 22 ? partner.Facing : 0f;
				OpenDoors(_partnerBody, in partner, direction); // door-partner
			}
			if (HitBridgeNative.Available) Cut(p, s, HitBridgeNative.ReadItemHitboxes(HitBridgeNative.AllItems, _hits));
			_expired.Clear();
			foreach (var entry in _cuts) if (s.State.Frame - entry.Value.Frame > 2) _expired.Add(entry.Key);
			foreach (var key in _expired) _cuts.Remove(key);
			CollectHearts(p, s);
		}

		private static void Cut(Player p, EngineSession s, int count)
		{
			TileCuttingContext previousContext = DelegateMethods.tilecut_0;
			bool[] previousIgnore = DelegateMethods.tileCutIgnore;
			try
			{
				DelegateMethods.tilecut_0 = TileCuttingContext.AttackMelee;
				DelegateMethods.tileCutIgnore = p.GetTileCutIgnorance(false, false);
				for (int k = 0; k < count && k < _hits.Length; k++)
				{
					MtbHitbox h = _hits[k];
					if (h.OwnerKind == HitBridgeNative.OwnerItem
						? !InteractionPolicyHost.ItemMayStrike(s, in h)
						: !InteractionPolicy.MayBreakWorld(InteractionPolicyHost.RoleOf(s, h.OwnerSlot))) continue;
					// Exported thrown capsules can stay live with zero damage outside attacks.
					// GrabOnly also occurs on damaging moves (for example Kirby's neutral aerial).
					const uint skip = HitBridgeNative.HbCatch | HitBridgeNative.HbInert;
					if (h.State == 0 || !(h.Damage > 0) || !float.IsFinite(h.Damage) ||
						(h.Flags & HitBridgeNative.HbFighters) == 0 || (h.Flags & skip) != 0 ||
						!(h.Radius > 0) || !float.IsFinite(h.Radius)) continue;
					Vector2 a = EngineDriver.UnitsToWorld(h.PrevX, h.PrevY), b = EngineDriver.UnitsToWorld(h.PosX, h.PosY);
					if (!float.IsFinite(a.X) || !float.IsFinite(a.Y) || !float.IsFinite(b.X) || !float.IsFinite(b.Y)) continue;
					// Native generations belong to a hit group, shared by all its capsules; thrown hits use bank 8.
					uint group = h.OwnerKind == HitBridgeNative.OwnerFighter && (h.Flags & HitBridgeNative.HbThrown) != 0 ? 8u : h.Group & 7u;
					if ((h.Flags & HitBridgeNative.HbSub) != 0) group |= 16u;   // v2.45: Nana's capsules keep their own visits (her activations are hers)
					var key = new CutKey(h.OwnerKind, HitBridgeLogic.OwnerKeyId(in h), group, h.Activation);
					if (!_cuts.TryGetValue(key, out var visit)) _cuts[key] = visit = new CutVisit();
					visit.Frame = s.State.Frame;
					float radius = h.Radius * MeleeUnits.ToPixels;
					int left = Math.Max(1, (int)MathF.Floor((Math.Min(a.X, b.X) - radius) / 16f));
					int right = Math.Min(Main.maxTilesX - 2, (int)MathF.Floor((Math.Max(a.X, b.X) + radius) / 16f));
					int top = Math.Max(1, (int)MathF.Floor((Math.Min(a.Y, b.Y) - radius) / 16f));
					int bottom = Math.Min(Main.maxTilesY - 2, (int)MathF.Floor((Math.Max(a.Y, b.Y) + radius) / 16f));
					// Include stationary capsules: PlotTileLine visits nothing for a zero-length line.
					for (int x = left; x <= right; x++) for (int y = top; y <= bottom; y++)
					{
						Tile tile = Main.tile[x, y];
						if (!tile.HasTile || !Main.tileCut[tile.TileType] ||
							DummyBody.SegRectDist2(a.X, a.Y, b.X, b.Y, x * 16, y * 16, (x + 1) * 16, (y + 1) * 16) > radius * radius ||
							!visit.Tiles.Add((x, y))) continue;
						bool blockDamaged = false;
						if (!TileLoader.CanKillTile(x, y, tile.TileType, ref blockDamaged)) continue;
						DelegateMethods.CutTiles(x, y);
						// The vanilla delegate checks cut immunity; KillTile supplies drops and KillTile hooks.
					}
				}
			}
			finally { DelegateMethods.tilecut_0 = previousContext; DelegateMethods.tileCutIgnore = previousIgnore; }
		}

		private static void OpenDoors(DummyBody body, in MtbFighterState st, float stickX)
		{
			float movement = st.SelfVelX + st.GroundVel;
			// Wall collision can zero velocity while the fighter keeps trying to walk.
			if (Math.Abs(movement) < 0.01f && st.ActionState >= 14 && st.ActionState <= 23 && Math.Abs(stickX) >= 0.2875f)
				movement = stickX;
			if (!body.Live) return;
			// Trapdoors are horizontal: approach from above/below, or use one at the walking edge.
			if (Math.Abs(st.SelfVelY) >= 0.01f) OpenTrapdoors(body, st.SelfVelY);
			if (Math.Abs(movement) < 0.01f || st.Airborne != 0) return;
			int direction = movement < 0 ? -1 : 1;
			// The hurtboxes give the rows, and they dip under the feet and rise over the head. Keep to the door-high band
			// standing on the floor, or the floor itself reads as a wall.
			int bottom = (int)MathF.Floor((Math.Min(body.BoxY + body.BoxH, body.FeetY) - 1) / 16f); // door-reach-feet
			int top = Math.Max((int)MathF.Floor((body.BoxY + 1) / 16f), bottom - 2);
			float reach = direction > 0 ? body.BoxX + body.BoxW + 8 : body.BoxX - 8;
			int last = (int)MathF.Floor((direction > 0 ? Math.Max(body.FeetX, reach) : Math.Min(body.FeetX, reach)) / 16f);
			// The wall stops the fighter well short of the hurtboxes' reach: start at the feet to avoid skipping one.
			int first = (int)MathF.Floor(body.FeetX / 16f); // door-reach-first
			for (int x = first; (last - x) * direction >= 0; x += direction)
			{
				bool blocked = false;
				for (int y = top; y <= bottom; y++)
				{
					if (TryOpenDoor(x, y, direction, body, false)) return;
					blocked |= BlocksDoorReach(x, y) && !(y == bottom && IsStep(x, y)); // door-reach-step
				}
				if (blocked) return;
				// Hatches just above or below the walking edge also need a clear path in their row.
				for (int y = top - 2; y <= bottom + 1; y++)
				{
					if (y >= top && y <= bottom) continue;
					int clear = first;
					while (clear != x && !BlocksDoorReach(clear, y)) clear += direction;
					if (clear != x) continue;
					// Nor through what covers it: the cells of this column between the band and the hatch, a half block included.
					int cover = y > bottom ? bottom : top;
					while (cover != y && !BlocksDoorReach(x, cover)) cover += y > bottom ? 1 : -1;
					if (cover == y && TryOpenDoor(x, y, direction, body, true)) return; // hatch-covered
				}
			}
		}

		// A half block or a floor slope in the feet row is walked up, not a wall.
		private static bool IsStep(int x, int y) =>
			TileCollisionWorld.Classify(x, y) is TileCell.HalfBlock or TileCell.SlopeDownLeft or TileCell.SlopeDownRight;

		private static bool BlocksDoorReach(int x, int y)
		{
			if (!WorldGen.InWorld(x, y, 3) || !TileCollision.IsOpen(TileCollisionWorld.Classify(x, y))) return true;
			Tile tile = Main.tile[x, y];
			return tile.HasUnactuatedTile && (tile.TileType == TileID.TrapdoorClosed ||
				tile.TileType == TileID.TallGateClosed || WorldGen.IsLockedDoor(x, y) || TileLoader.OpenDoorID(tile) >= 0);
		}

		private static void OpenTrapdoors(DummyBody body, float movementY)
		{
			if (!body.Live || Math.Abs(movementY) < 0.01f) return;
			int edgeY = (int)MathF.Floor((movementY > 0 ? body.BoxY - 8 : body.BoxY + body.BoxH + 8) / 16f);
			int left = (int)MathF.Floor(body.BoxX / 16f), right = (int)MathF.Floor((body.BoxX + body.BoxW - 1) / 16f);
			for (int x = left; x <= right; x++) TryOpenDoor(x, edgeY, 1, body, true);
		}

		private static bool TryOpenDoor(int x, int y, int direction, DummyBody body, bool trapdoorOnly)
		{
			if (!WorldGen.InWorld(x, y, 3)) return false;
			Tile tile = Main.tile[x, y];
			if (!tile.HasTile || WorldGen.IsLockedDoor(x, y)) return false;
			bool opened = false;
			if (tile.TileType == TileID.TrapdoorClosed)
			{
				bool down = y * 16 > body.BoxY + body.BoxH / 2;
				// Same direction and fallback as Player.TileInteractionsUse; opening only, never toggle shut.
				opened = WorldGen.ShiftTrapdoor(x, y, down, 1) || WorldGen.ShiftTrapdoor(x, y, !down, 1);
			}
			else if (!trapdoorOnly && tile.TileType == TileID.TallGateClosed)
				// Opening only removes collision. Do not let the host player's proxy rectangle veto it.
				opened = WorldGen.ShiftTallGate(x, y, false, true);
			else if (!trapdoorOnly && TileLoader.OpenDoorID(tile) >= 0)
				opened = DoorOpenRule.Open(direction, swing => WorldGen.OpenDoor(x, y, swing)); // door-rule
			if (opened)
			{
				// Door framing changes several tiles; refresh native collision on the next tick.
				for (int dx = -2; dx <= 2; dx++) for (int dy = -5; dy <= 5; dy++) TileCollisionStreaming.MarkDirty(x + dx, y + dy);
			}
			return opened;
		}

		private static void CollectHearts(Player p, EngineSession s)
		{
			if (MeleeHealingNative.Available) { MeleeHeartCollector.Collect(p, s); return; }
            if (!WorldInteractNative.Available) return;
			for (int i = 0; i < Main.maxItems; i++)
			{
				Item item = Main.item[i];
				if (!item.active || !IsHeart(item) || item.noGrabDelay != 0 || item.shimmerTime != 0 ||
					item.playerIndexTheItemIsReservedFor != p.whoAmI || (item.shimmered && item.velocity.Length() >= 0.2f)) continue;
				CheckingPickup = true;
				bool allowed;
				try { allowed = ItemLoader.CanPickup(item, p); }
				finally { CheckingPickup = false; }
				if (!allowed) continue;
				int nearest = -1;
				float distance = float.MaxValue;
				for (int slot = 0; slot < _bodies.Length; slot++)
				{
					var body = _bodies[slot];
					if (!body.Live || !HostileHeartPolicy.PickupByTouch(body.Touches(item.position.X, item.position.Y, item.width, item.height))) continue;
					// Read native health: the session snapshot can precede another pickup in this tick.
					if (MeleeCore.ReadStateSlot(slot, out var health) < 0 || !(health.Percent > 0) ||
						!float.IsFinite(health.Percent) || DummyBody.Bodyless(in health)) continue;
					float d = Vector2.DistanceSquared(item.Center, new Vector2(body.BoxX + body.BoxW / 2, body.BoxY + body.BoxH / 2));
					if (d < distance) { distance = d; nearest = slot; }
				}
				if (nearest < 0) continue;
				var target = _bodies[nearest];
				if (!HostileHeartPolicy.PickupByTouch(target.Touches(item.position.X, item.position.Y, item.width, item.height))) continue;
				if (!CombinedHooks.OnPickup(item, p) || WorldInteractNative.CollectHeart(nearest) <= 0) continue;
				Main.item[i] = new Item();
				SoundEngine.PlaySound(SoundID.Grab, item.Center);
				if (nearest == 0 && MeleeCore.ReadStateSlot(0, out var updated) >= 0) s.State = updated;
				else if (nearest > 0 && MeleeCore.ReadStateSlot(nearest, out updated) >= 0) s.OtherStates[nearest] = updated;
			}
		}
	}

	public sealed class MeleeHeartPickup : GlobalItem
	{
		// Native health owns hearts while the host world runs. Other items and ordinary players keep vanilla pickup.
        public override bool CanPickup(Item item, Player player)
        {
            if (!WorldInteractSystem.IsHeart(item) || WorldInteractSystem.CheckingPickup) return true;
            // The real host stays the callback argument. An ephemeral lease must not vanilla-heal itself.
            if (HeartParticipantGlue.IsRegistryBody(player)) return false;
            if (MeleeHealingNative.Available && MeleeHeartActors.WorldSession(out var session))
                return !MeleeHeartActors.HostIsNative(session, player);
            return !WorldInteractSystem.OwnsLiveWorld(player);
        }
	}
}
