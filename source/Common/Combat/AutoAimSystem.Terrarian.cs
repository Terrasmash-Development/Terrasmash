// SPDX-License-Identifier: GPL-3.0-or-later
using Microsoft.Xna.Framework;
using Terraria;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Physics;

namespace MeleeTerraria.Common.Combat
{
	public sealed partial class AutoAimSystem
	{
		// Runs after Prepare has cleared stale aim or selected an NPC. Keep a locked
		// world target. A player never becomes an index into the NPC candidate array.
		internal static void PrepareTerrarian(EngineSession s, Player p)
		{
			if (!TerrarianDuel.Active || s.Mesh == null || !NativeAutoAim.Available ||
				(_failedSession == s && _failedSpawns == s.Spawns)) return;
			for (int slot = 1; slot < 4; slot++)
			{
				if (!s.IsHuman(slot) || !TerrarianDuel.Allows(p, s, slot, targeting: true)) continue;
				int port = s.OtherSpec(slot).Port;
				if (Ports[port].Target >= 0 || !AutoAimAssistPlayer.IsOn(port)) continue;
				AimAtPlayer(s, slot, p);
			}
		}

		internal static bool AimAtPlayer(EngineSession s, int slot, Player p)
		{
			var st = s.OtherStates[slot];
			if (!NativeAutoAim.Available || DummyBody.Bodyless(in st)) return false;
			Vector2 centre = EngineDriver.UnitsToWorld(st.PosX, st.PosY + 6f);
			Vector2 target = p.Center;
			if ((target.X - centre.X) * st.Facing < 0 || !OnScreen(target, out _) ||
				Vector2.DistanceSquared(centre, target) > AutoAimTargeting.Range * AutoAimTargeting.Range ||
				!Collision.CanHitLine(centre, 1, 1, p.position, p.width, p.height)) return false;
			return NativeAutoAim.Set(slot, true, (target.X - s.Mesh.OriginPxX) / MeleeUnits.ToPixels,
				(s.Mesh.OriginPxY - target.Y) / MeleeUnits.ToPixels) >= 0;
		}
	}
}
