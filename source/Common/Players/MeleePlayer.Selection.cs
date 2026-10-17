// SPDX-License-Identifier: GPL-3.0-or-later
using Microsoft.Xna.Framework;
using MeleeTerraria.Common.Combat;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Fighters;
using MeleeTerraria.Common.Input;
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

		public bool SelectTerrarian()
		{
			if (Common.Modes.MatchEnvironmentSystem.LocalMatchWanted(out _)
			    || Common.UI.Css.CssMatchStart.ScreenOpen || StageSelectSystem.IsOpen)
				return false;
			bool companions = EngineDriver.HasCompanions;
			if (companions && !EngineDriver.DetachLocal()) return false;
			TerrarianSelected = true;
			MeleeModeActive = false;
			if (!companions)
			{
				EngineDriver.ReleaseFighter();
				TerrasmashSystem.ReleaseForTerrarian();
				Common.UI.Css.CssSystem.ReleaseForTerrarian();
				Common.Modes.MeleeModes.ResetForWorld();
			}
			else TerrasmashSystem.ReleaseLocalForTerrarian();
			MeleeCursorSystem.Release();
			HotbarInputMask.Restore();
			if (!companions) HitBridge.Reset();
			else HitBridge.Victims.Brains[0].Reset();
			ResetFighterState();
			Player.velocity = Vector2.Zero;
			Player.fallStart = (int)(Player.position.Y / 16f);
			// Terraria rewrites movement, equipment and draw slots on its next update.
			// No inventory, difficulty, dead flag, or character-file state is modified.
			return true;
		}

		public void SelectMeleeFighter(MeleeRoster.Entry entry)
		{
			bool returning = TerrarianSelected;
			bool companions = returning && EngineDriver.CompanionsOnly;
			if (companions && !EngineDriver.RejoinLocal(Player, entry.Css)) return;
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
	}
}
