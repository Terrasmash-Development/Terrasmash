// SPDX-License-Identifier: GPL-3.0-or-later
using Microsoft.Xna.Framework;
using Terraria.ID;
using MeleeTerraria.Common.Combat;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Fighters;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.Multiplayer;
using MeleeTerraria.Common.Rendering;
using MeleeTerraria.Common.Systems;
using MeleeTerraria.Common.Terrasmash;

namespace MeleeTerraria.Common.Players
{
	public partial class MeleePlayer
	{
		// Selection is independent of temporary movement ownership or the last stock.
		// Never use MeleeModeActive as permission to delete a hardcore fighter's save.
		public bool TerrarianSelected;

		/// <summary>The Terrarian of this visit only (multiplayer, or an engine that could not start): the saved choice stays the fighter.</summary>
		private TerrarianVisit _visit;

		/// <summary>The multiplayer line is owed: it waits for the first tick in the world.</summary>
		private bool _tellMultiplayer;

		/// <summary>One chat line: why the player's fighter is not here (he cannot see it otherwise).</summary>
		private static void TellVisit(string why) => Terraria.Main.NewText(why, TerrarianVisit.NoticeColor);

		/// <summary>
		/// The Melee engine could not start in this world (no DLL, no Melee files): the player is the Terrarian while it lasts. Without this
		/// the lockout of a fighter stayed on with no fighter: no inventory, no items, no map. False while a match or a screen is on (the
		/// match ends by its own rules first); then it is asked again next tick.
		/// </summary>
		private bool StandInForTheEngine()
		{
			string why = EngineDriver.GiveUpReason;
			if (!SelectTerrarian())
				return false;
			_visit.Begin();
			TellVisit(TerrarianVisit.EngineNotice(why));
			return true;
		}

		public bool SelectTerrarian()
		{
			if (Common.Modes.MatchEnvironmentSystem.LocalMatchWanted(out _)
			    || Common.UI.Css.CssMatchStart.ScreenOpen || StageSelectSystem.IsOpen)
				return false;
			bool companions = EngineDriver.HasCompanions;
			if (companions && !EngineDriver.DetachLocal()) return false;
			bool wasFighter = !TerrarianSelected;
			if (EngineDriver.FightersPlayHere) _visit.Chosen(); // tv-chosen
			TerrarianSelected = true;
			MeleeModeActive = false;
			if (!companions)
			{
				EngineDriver.ReleaseFighter();
				TerrasmashSystem.ReleaseForTerrarian();
				Common.UI.Css.CssSystem.ReleaseForTerrarian();
				Common.Modes.MeleeModes.ResetForWorld();
			}
			else
			{
				TerrasmashSystem.ReleaseLocalForTerrarian();
				// S20-H1: the Terrarian keeps P1's controller. Only from a fighter: picked again, the Terrarian keeps the one he has.
				if (wasFighter) // tp1-panel-again
					LocalPads.LinkPanelTerrarian(MeleeMatchSetup.Current, TerrasmashSystem.Plan); // tp1-panel-link
			}
			MeleeCursorSystem.Release();
			HotbarInputMask.Restore();
			if (!companions) HitBridge.Reset();
			else HitBridge.Victims.ResetSlot(0);
			ResetFighterState();
			Player.velocity = Vector2.Zero;
			Player.fallStart = (int)(Player.position.Y / 16f);
			// Terraria rewrites movement, equipment and draw slots on its next update.
			// No inventory, difficulty, dead flag, or character-file state is modified.
			return true;
		}

		/// <summary>
		/// terrarian-p1: the character screen's Start made P1 the Terrarian (TerrarianStart published it: the plan is begun and, with
		/// partners, they exist and slot 0 is out). Unlike <see cref="SelectTerrarian"/> this keeps the match the screen just started,
		/// the screen itself and the world's mode. Alone, the engine session goes (nothing of it plays). Only the C# side of P1 changes
		/// here; it cannot fail.
		/// </summary>
		internal void BecomeCssTerrarian(bool partners)
		{
			if (!partners)
			{
				EngineDriver.ReleaseFighter();
				Common.Modes.MeleeModes.ReleaseLocal();
			}
			TerrasmashSystem.ReleaseLocalForTerrarian();
			_visit.Chosen();
			TerrarianSelected = true;
			MeleeModeActive = false;
			MeleeControls.ReleaseController();
			MeleeCursorSystem.Release();
			HotbarInputMask.Restore();
			if (!partners) HitBridge.Reset();
			else HitBridge.Victims.ResetSlot(0);
			ResetFighterState();
			Player.velocity = Vector2.Zero;
			Player.fallStart = (int)(Player.position.Y / 16f);
		}

		// S20-H2, the one rule for a pick that comes back from the Terrarian. A fighter taken while Terraria still holds the body
		// (HostOwnsMovement) does not appear, and nothing steps the partners until it is free. What the game itself lets go of safely
		// is let go at the pick (LetGoForPick); what it cannot (below) makes the pick wait while partners would stand still.

		/// <summary>Death, Shimmer (the player is passing through tiles) and the Wall of Flesh's tongue (the boss's own mechanic).</summary>
		private bool HostKeepsTheBody =>
			Player.dead // fp-dead
			|| Player.shimmering || Player.HasBuff(BuffID.Shimmer) // fp-shimmer
			|| Player.tongued || Player.HasBuff(BuffID.TheTongue); // fp-tongue

		/// <summary>True while a fighter cannot be picked yet: the screens say so, and SelectMeleeFighter does nothing.</summary>
		public bool PickWaits => TerrarianSelected && EngineDriver.CompanionsOnly && HostKeepsTheBody;

		/// <summary>The releases Terraria uses itself (a teleport, getting up); each does nothing when there is nothing to let go.</summary>
		private void LetGoForPick()
		{
			Player.mount.Dismount(Player); // fp-dismount
			Player.RemoveAllGrapplingHooks(); // fp-hooks
			Player.pulley = false; // fp-rope
			Player.sleeping.StopSleeping(Player); // fp-bed
			Player.sitting.SitUp(Player); // fp-chair
		}

		public void SelectMeleeFighter(MeleeRoster.Entry entry)
		{
			if (!EngineDriver.FightersPlayHere) return; // tv-pick
			if (PickWaits) return; // fp-wait
			bool returning = TerrarianSelected;
			if (returning) LetGoForPick();
			bool companions = returning && EngineDriver.CompanionsOnly;
			if (companions && !EngineDriver.RejoinLocal(Player, entry.Css)) return;
			_visit.Chosen();
			TerrarianSelected = false;
			EngineFighter = entry.Name;
			MeleeModeActive = true;
			Percent = 0f;
			Stocks = 4;
			if (returning)
			{
				ResetFighterState();
				if (!companions)
				{
					EngineDriver.ReleaseFighter();
					Common.Modes.MeleeModes.NoteNewLife();
				}
				BlastZone.PlaceAt(Player.Center);
			}
			EngineDriver.SelectFighter(entry.Css);
		}

		private void ResetFighterState()
		{
			Percent = 0f;
			Stocks = 4;
			HitstunFrames = HitlagFrames = LCancelWindow = _techWindow = 0;
			Tumbling = JustKOd = _chargingSmash = _atkHeld = _spcHeld = false;
			TumbleRotation = SmashCharge = _lastHitDamage = _animTime = 0f;
			HitlagOffset = Vector2.Zero;
			_jabStage = _jabWindow = AnimFrame = 0;
			_wasGrounded = true;
			AnimClipName = _lastClip = MeleeAnimMap.Idle;
			Launch.Clear();
			Movement.Release();
			Attack.Cancel();
			Defense.Reset();
			Grab.Release();
			Water.Exit();
			Input.Reset();
		}

		/// <summary>
		/// Ready holds the Terrarian's buttons the way the countdown holds a fighter: no move, no item, no new attack.
		/// Called from SetControls, after Terraria copies the pad in. Velocity is cleared later, in PostUpdateRunSpeeds.
		/// Existing projectiles are left alone (their damage until GO is a later phase). Not the full match lockout.
		/// </summary>
		private void HoldTerrarianDuringReady()
		{
			Player.controlLeft = false;
			Player.controlRight = false;
			Player.controlUp = false;
			Player.controlDown = false;
			Player.controlJump = false;
			Player.controlUseItem = false;
			Player.controlUseTile = false;
			Player.controlThrow = false;
			Player.controlHook = false;
			Player.controlMount = false;
			Player.controlQuickHeal = false;
			Player.controlQuickMana = false;
		}
	}
}
