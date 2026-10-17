// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using MeleeTerraria.Common.Fighters;
using MeleeTerraria.Common.Moves;
using MeleeTerraria.Common.Physics;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// Grabbing a Terraria enemy and throwing it, the way Smash does.
	///
	/// Melee's own grab is fighter against fighter, and this host has no second fighter,
	/// so the grab reaches for an NPC instead. The four throws keep their real data --
	/// Mario's back throw is 12% at 45 degrees with base knockback 80, straight out of his
	/// subaction script -- and everything that makes a grab a grab is kept: the victim is
	/// held still, you can pummel it, and it escapes on its own if you take too long.
	///
	/// What is NOT Melee's and is a decision for this port:
	///   - which enemies can be grabbed at all
	///   - the three-second escape timer
	///   - throws hitting an NPC twice as hard as a normal move
	/// All three are in PARITY.md.
	/// </summary>
	public class GrabState
	{
		/// <summary>Index into Main.npc, or -1 when nothing is held.</summary>
		public int Target = -1;

		/// <summary>Frames the enemy has been held.</summary>
		public int HeldFrames;

		/// <summary>Pummels landed this grab. Melee lets go after enough of them.</summary>
		public int Pummels;

		/// <summary>The throw currently playing, or null.</summary>
		public MeleeAction Throw;
		public int ThrowFrame;

		public bool Holding => Target >= 0 && Throw == null;
		public bool Throwing => Throw != null;
		public bool Active => Target >= 0 || Throw != null;

		/// <summary>
		/// How long an enemy stays held before it shakes free. Three seconds.
		/// Melee's mash-out scales with the victim's percent; a Terraria NPC has no
		/// percent to scale with, so this is a flat timer.
		/// </summary>
		public const int EscapeFrames = 180;

		/// <summary>
		/// Throws hit an NPC twice as hard as an ordinary move. A thrown enemy should
		/// clearly go further than a smashed one, and Terraria enemies are heavy.
		/// </summary>
		public const float ThrowKnockbackMultiplier = 2f;

		/// <summary>
		/// The biggest thing a fighter can pick up, as a multiple of its own height.
		/// Two, so Bowser-sized is still fair game and anything bigger is not.
		/// </summary>
		public const float MaxTargetScale = 2f;

		/// <summary>
		/// Enemies you do not get to pick up: on fire, covered in spikes, or not really
		/// a body at all. Terraria has no "is spiky" flag, so this is a list, and it is
		/// meant to be added to rather than to be complete.
		/// </summary>
		private static readonly int[] Ungrabbable =
		{
			NPCID.Hellbat, NPCID.LavaSlime, NPCID.FireImp, NPCID.BurningSphere,
			NPCID.Lavabat, NPCID.MeteorHead, NPCID.Spazmatism, NPCID.Retinazer,
			NPCID.BlazingWheel, NPCID.SpikeBall, NPCID.CursedSkull, NPCID.CursedHammer,
			NPCID.FlyingSnake, NPCID.Clinger,
			NPCID.Poltergeist, NPCID.DungeonSpirit, NPCID.Ghost, NPCID.Wraith,
		};

		/// <summary>Can this fighter pick that enemy up?</summary>
		public static bool CanGrab(NPC npc, float fighterHeightPixels)
		{
			if (npc == null || !npc.active || npc.friendly) return false;
			if (npc.boss || npc.immortal || npc.dontTakeDamage) return false;
			if (npc.realLife >= 0) return false;              // a segment of a worm
			if (Array.IndexOf(Ungrabbable, npc.type) >= 0) return false;

			// Size: anything up to twice the fighter in either direction.
			float limit = fighterHeightPixels * MaxTargetScale;
			return npc.width <= limit && npc.height <= limit;
		}

		/// <summary>Nearest grabbable enemy inside the grab's own reach.</summary>
		public static int FindTarget(Player player, float reachPixels, float fighterHeight)
		{
			int best = -1;
			float bestDist = float.MaxValue;
			Vector2 origin = player.Center + new Vector2(player.direction * reachPixels * 0.5f, 0f);

			for (int i = 0; i < Main.maxNPCs; i++)
			{
				NPC npc = Main.npc[i];
				if (!CanGrab(npc, fighterHeight)) continue;

				float d = Vector2.Distance(npc.Center, origin);
				if (d > reachPixels + npc.width * 0.5f) continue;
				if (d < bestDist) { bestDist = d; best = i; }
			}
			return best;
		}

		public void Grab(int npcIndex)
		{
			Target = (uint)npcIndex < (uint)Main.npc.Length ? npcIndex : -1;
			HeldFrames = 0;
			Pummels = 0;
			Throw = null;
			ThrowFrame = 0;
		}

		/// <summary>
		/// Holds the enemy in place beside the fighter. Melee pins the victim to the
		/// grabber's hand; here it is pinned in front, frozen, and its own AI is stopped
		/// so it cannot walk out of the grab.
		/// </summary>
		public bool UpdateHold(Player player, float reachPixels)
		{
			if (Target < 0) return false;
			if (Target >= Main.npc.Length) { Release(); return false; }

			NPC npc = Main.npc[Target];
			if (!npc.active || npc.life <= 0)
			{
				Release();
				return false;
			}

			HeldFrames++;

			// Frozen: no velocity, no AI, no gravity.
			npc.velocity = Vector2.Zero;
			npc.Center = player.Center + new Vector2(player.direction * reachPixels, -4f);
			npc.netUpdate = true;

			if (HeldFrames >= EscapeFrames)
			{
				Release();
				return false;
			}
			return true;
		}

		/// <summary>Runs the throw, and launches the enemy on the throw's own frame.</summary>
		public void BeginThrow(MeleeAction throwAction)
		{
			Throw = throwAction;
			ThrowFrame = 0;
		}

		/// <summary>
		/// One frame of the throw. Returns true while it is still running.
		/// The launch happens on the frame the script's Throw event sits on.
		/// </summary>
		public bool UpdateThrow(Player player, Fighter fighter)
		{
			if (Throw == null) return false;
			if (Target >= Main.npc.Length) { Release(); return false; }

			foreach (ThrowData t in Throw.Throws)
			{
				if (t.Frame != ThrowFrame) continue;
				Launch(player, fighter, t);
			}

			ThrowFrame++;
			if (ThrowFrame >= Throw.Total)
			{
				Throw = null;
				Release();
				return false;
			}
			return true;
		}

		private void Launch(Player player, Fighter fighter, ThrowData t)
		{
			if (Target < 0) return;
			if (Target >= Main.npc.Length) { Release(); return; }
			NPC npc = Main.npc[Target];
			if (!npc.active) { Release(); return; }

			// Back throw sends them the other way; the rest go where you are facing.
			int dir = Throw.Name == "ThrowBack" ? -player.direction : player.direction;

			NpcDamageProfile.Strike(npc, t.Damage, dir);
			NpcMeleeLaunch.Apply(npc, t.Damage, t.Angle == 361 ? 45 : (int)t.Angle,
				t.BaseKnockback, t.KnockbackGrowth, 0f, dir);
			npc.netUpdate = true;
		}

		/// <summary>A pummel: a free hit on a held enemy, no knockback.</summary>
		public void Pummel(Player player, MeleeAction pummel)
		{
			if (Target < 0 || pummel == null || pummel.Hitboxes.Length == 0) return;
			if (Target >= Main.npc.Length) { Release(); return; }
			NPC npc = Main.npc[Target];
			if (!npc.active) { Release(); return; }

			Pummels++;
			float damage = pummel.Hitboxes[0].Damage;
			NpcDamageProfile.Strike(npc, damage, player.direction);
			npc.velocity = Vector2.Zero;
		}

		public void Release()
		{
			Target = -1;
			HeldFrames = 0;
			Pummels = 0;
			Throw = null;
			ThrowFrame = 0;
		}
	}
}
