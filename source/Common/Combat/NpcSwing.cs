// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// Gives Terraria enemies a Smash-shaped attack instead of a damaging body.
	///
	/// THE PROBLEM. In Smash, touching an opponent does nothing at all: damage comes
	/// only from a hitbox that is live on specific frames of a specific move, and the
	/// frames around it are what make the game readable -- you see the swing start, and
	/// you punish the recovery. Terraria does the opposite: an enemy's whole body is a
	/// permanent hitbox, so walking into a zombie hurts on the first frame of contact
	/// and keeps hurting. There is no window to attack into and none to grab into, which
	/// is exactly what made grabbing impossible to use.
	///
	/// THE SHAPE. Each enemy now runs a swing with real phases:
	///
	///     Idle -> Startup (telegraph, no hitbox) -> Active (hitbox) -> Recovery -> Idle
	///
	/// Only the Active phase can damage the fighter. Startup is the frames to react in;
	/// Recovery is the punish window, the one where a grab lands.
	///
	/// THE NUMBERS come from Mario's own moveset, measured out of his subaction scripts,
	/// rather than being chosen to feel right:
	///
	///   | phase    | frames | where it comes from                                  |
	///   |----------|--------|------------------------------------------------------|
	///   | Startup  |   12   | the SLOWEST startup in his grounded moveset (FSmash) |
	///   | Active   |    5   | the median active window of those ten moves          |
	///   | Recovery |   26   | median FAF minus median startup minus median active  |
	///
	/// The slowest startup is deliberate: the median is 5 frames, which is a jab, and a
	/// jab is not something a player can see coming. A heavy attack's windup is, and a
	/// player trained on Melee reads that rhythm already.
	///
	/// This is a port decision, not Melee behaviour -- Melee has no Terraria enemies to
	/// give a moveset to. It is listed in PARITY.md as such.
	/// </summary>
	public static class NpcSwing
	{
		public const int StartupFrames = 12;
		public const int ActiveFrames = 5;
		public const int RecoveryFrames = 26;

		/// <summary>
		/// How close the fighter has to be, in pixels beyond the two bodies touching,
		/// for an enemy to begin winding up. Slightly more than contact so the telegraph
		/// starts before the enemy is already inside you.
		/// </summary>
		public const float EngageMargin = 24f;

		public enum Phase { Idle, Startup, Active, Recovery }

		private static readonly Phase[] _phase = new Phase[Main.maxNPCs + 1];
		private static readonly int[] _frame = new int[Main.maxNPCs + 1];
		// R20: enemies that crossed the fighter between two ticks (FastContact.SweepCrosses) and whose swing is Active because of it.
		private static readonly bool[] _swept = new bool[Main.maxNPCs + 1];

		public static Phase PhaseOf(int whoAmI)
			=> whoAmI >= 0 && whoAmI < _phase.Length ? _phase[whoAmI] : Phase.Idle;

		/// <summary>
		/// Whether Terraria's contact damage may reach the fighter from this enemy. While the hit bridge owns the player
		/// (single player, native engine, melee mode) the only phase in which an enemy's body can hurt the fighter is Active:
		/// the bridge turns that contact into one Melee hit. B3 of the second review: when the bridge is NOT the owner
		/// (multiplayer, the engine off, a melee_core.dll without the bridge, Terraria moving the player) nothing translates
		/// the contact, so the window must not hide it: Terraria's contact is left as in vanilla.
		/// </summary>
		public static bool CanHurt(int whoAmI)
			=> !HitBridgeLogic.ContactBlocked(HitBridge.Owns(Main.LocalPlayer), PhaseOf(whoAmI) == Phase.Active);

		/// <summary>R20: this enemy crossed the fighter during the last tick without overlapping it at either sample (see FastContactNpc).</summary>
		public static bool SweptNow(int whoAmI)
			=> whoAmI >= 0 && whoAmI < _swept.Length && _swept[whoAmI];

		public static void Reset(int whoAmI)
		{
			if (whoAmI < 0 || whoAmI >= _phase.Length) return;
			_phase[whoAmI] = Phase.Idle;
			_frame[whoAmI] = 0;
			_swept[whoAmI] = false;
		}

		public static void ResetAll()
		{
			Array.Clear(_phase, 0, _phase.Length);
			Array.Clear(_frame, 0, _frame.Length);
			Array.Clear(_swept, 0, _swept.Length);
		}

		/// <summary>
		/// One frame of one enemy's swing. Called for every active hostile NPC while a
		/// fighter is in play.
		/// </summary>
		public static void Step(NPC npc, Player fighter)
		{
			int i = npc.whoAmI;
			if (i < 0 || i >= _phase.Length) return;

			// R20: an enemy too fast for the wind-up to be read (it crosses the engage zone in fewer than StartupFrames frames: a dashing
			// boss) swings at once, and one that crossed the fighter between two ticks swings now. Everything else runs the original
			// machine: with the switch off, or no step to judge (first tick, teleport, worm segment), both stay false.
			bool charging = false, swept = false;
			HitBridgeConfig cfg = HitBridgeConfig.Instance;
			if (cfg != null && cfg.FastEnemiesHurtOnContact && NpcMotion.TryStep(npc, out Vector2 step))
			{
				charging = FastContact.Charges(step.X, step.Y, npc.position.X, npc.position.Y, npc.width, npc.height,
					fighter.position.X, fighter.position.Y, fighter.width, fighter.height);
				// The fighter is taken as STATIC at its place at the end of this tick while the enemy moves from last tick's place to this
				// one. That is Terraria's own order (the fighter moves in Player.Update, the enemy after it), so the error is the fighter's
				// move in one tick, and it only matters for a crossing faster than both bodies' sizes per tick (L2 of the review).
				swept = FastContact.SweepCrosses(npc.position.X - step.X, npc.position.Y - step.Y, npc.position.X, npc.position.Y,
					npc.width, npc.height, fighter.position.X, fighter.position.Y, fighter.width, fighter.height);
				// Bosses and minibosses only (the complaint is about dashing bosses): an ordinary fast enemy keeps the original rule.
				if ((charging || swept) && !IncomingHitReactions.BossOrMiniboss(npc))
					charging = swept = false;
			}

			// Startup: walking out of range cancels the windup, which is what makes spacing mean something. A held enemy never swings
			// (the caller resets it). A damage-immune enemy does not START a swing. Recovery: the punish window runs to the end even if
			// the fighter leaves. (SwingRule.Advance, shared with DummySwing: the original transitions when charging and swept are false.)
			int phase = (int)_phase[i], frame = _frame[i];
			Phase before = _phase[i];
			// A contact shot is the attack. Solar Flare dies inside 20 px, Solar Goop lives 5 frames, and the Burning Sphere
			// crosses the 24 px margin in five frames: all shorter than a wind-up that can still be touching when it ends.
			bool instant = DeflectPolicy.ContactShot(DeflectFacts.IsProjectileNpc(npc), npc.type);
			SwingRule.Advance(ref phase, ref frame, InRange(npc, fighter), !npc.dontTakeDamage, charging, swept, instant);
			_phase[i] = (Phase)phase;
			_frame[i] = frame;
			_swept[i] = swept && _phase[i] == Phase.Active;
			if (cfg != null && cfg.LogHits && (charging || swept) && before != Phase.Active && _phase[i] == Phase.Active)
				ModContent.GetInstance<MeleeTerraria>()?.Logger.Info($"[hit bridge] R20: {npc.TypeName} #{i} " +
					$"{(swept ? "crossed the fighter between two ticks" : "is charging")}: its swing is Active now (before: {before})");
		}

		private static bool InRange(NPC npc, Player fighter)
		{
			float dx = Math.Abs(npc.Center.X - fighter.Center.X)
			           - (npc.width + fighter.width) * 0.5f;
			float dy = Math.Abs(npc.Center.Y - fighter.Center.Y)
			           - (npc.height + fighter.height) * 0.5f;
			return dx <= EngageMargin && dy <= EngageMargin;
		}
	}

	/// <summary>
	/// Steps every hostile enemy's swing once a frame, and only while a fighter is
	/// actually in play -- outside match mode Terraria keeps its own rules untouched.
	/// </summary>
	public class NpcSwingSystem : ModSystem
	{
		public override void PostUpdateNPCs()
		{
			Player p = Main.LocalPlayer;
			if (p == null || !p.active)
			{
				NpcSwing.ResetAll();
				return;
			}

			var mp = p.GetModPlayer<Players.MeleePlayer>();
			if (!mp.MeleeModeActive)
			{
				NpcSwing.ResetAll();
				return;
			}

			NpcMotion.Update();   // R20: where every enemy stood at the end of this and the last tick
			for (int i = 0; i < Main.maxNPCs; i++)
			{
				NPC npc = Main.npc[i];
				if (!npc.active || npc.friendly || npc.damage <= 0)
				{
					NpcSwing.Reset(i);
					continue;
				}

				// A grabbed enemy is frozen in the fighter's hand and does not swing.
				if (mp.Grab.Target == i)
				{
					NpcSwing.Reset(i);
					continue;
				}

				NpcSwing.Step(npc, p);
			}
		}
	}
}
