// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// The InteractionLease of a held enemy (docs/D2_CONTACT_SEAM_DESIGN.md section 5): while <see cref="NpcGrab"/> holds this NPC
	/// its AI does not run, it does not move on its own and it stands where the engine's phantom victim is. Release restores only
	/// what the lease owned (noGravity, and behindTiles while buried); life, immunity and friendliness are never touched.
	///
	/// Task d2c-swallow: the same lease serves <see cref="NpcSwallow"/> (an enemy inside Kirby or Yoshi is not drawn; one in Yoshi's
	/// egg is drawn as an egg) and <see cref="NpcBury"/> (a buried enemy is drawn sunk into the ground: behind the tiles, lowered).
	///
	/// Safety (review round 1, MEDIA 1): the hold is refreshed by its owner after every engine step; when nothing refreshes it for
	/// <see cref="SafetyTicks"/> ticks (the engine gave up, a mode change or a reset that lost the lease) the enemy frees itself.
	/// </summary>
	public class NpcGrabLease : GlobalNPC
	{
		public override bool InstancePerEntity => true;

		/// <summary>Ticks without a refresh after which a hold releases itself.</summary>
		public const uint SafetyTicks = 10;

		/// <summary>How a held enemy is drawn (task d2c-swallow).</summary>
		public enum Look : byte { Normal, Hidden, Egg, Buried }

		private bool _holding, _noGravity, _behindTiles, _ownsBehindTiles, _gfxShifted;
		private Vector2 _feet;
		private int _direction;
		private uint _lastHold;
		private Look _look;
		private float _sinkPx, _appliedSink;

		/// <summary>True while a lease holds this enemy.</summary>
		public bool Holding => _holding;

		/// <summary>How it is drawn now.</summary>
		public Look View => _holding ? _look : Look.Normal;

		/// <summary>Begins or refreshes the hold: the enemy's feet go to <paramref name="feet"/> facing <paramref name="direction"/>.</summary>
		public void Hold(NPC npc, Vector2 feet, int direction)
		{
			if (!_holding) { _noGravity = npc.noGravity; _holding = true; _look = Look.Normal; _sinkPx = 0f; }
			_feet = feet;
			_direction = direction;
			_lastHold = Main.GameUpdateCount;
			Place(npc);
		}

		/// <summary>The look of the held enemy (d2c-swallow). Buried owns behindTiles (restored on release) so the ground hides its lower half.</summary>
		public void SetLook(NPC npc, Look look, float sinkPx = 0f)
		{
			if (!_holding) return;
			if (look == Look.Buried && !_ownsBehindTiles) { _behindTiles = npc.behindTiles; _ownsBehindTiles = true; npc.behindTiles = true; }
			else if (look != Look.Buried && _ownsBehindTiles) { npc.behindTiles = _behindTiles; _ownsBehindTiles = false; }
			_look = look;
			_sinkPx = look == Look.Buried ? Math.Max(0f, sinkPx) : 0f;
		}

		/// <summary>Ends the hold (idempotent): the enemy keeps its place and gets its gravity (and its tile layer) back.</summary>
		public void Release(NPC npc)
		{
			if (!_holding) return;
			_holding = false;
			npc.noGravity = _noGravity;
			if (_ownsBehindTiles) { npc.behindTiles = _behindTiles; _ownsBehindTiles = false; }
			_look = Look.Normal;
			_sinkPx = 0f;
		}

		private bool Stale => unchecked(Main.GameUpdateCount - _lastHold) > SafetyTicks;

		private void Place(NPC npc)
		{
			npc.Bottom = _feet;
			npc.velocity = Vector2.Zero;
			npc.noGravity = true;
			if (_direction != 0)
			{
				npc.direction = _direction;
				npc.spriteDirection = _direction;
			}
		}

		public override bool PreAI(NPC npc)
		{
			if (!_holding) return true;
			if (Stale) { Release(npc); return true; }
			Place(npc);
			return false;
		}

		public override void PostAI(NPC npc)
		{
			if (_holding && !Stale) Place(npc);
		}

		public override bool PreDraw(NPC npc, SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
		{
			if (_gfxShifted) { npc.gfxOffY -= _appliedSink; _gfxShifted = false; }   // a PostDraw that never came: never accumulate
			if (!_holding) return true;
			switch (_look)
			{
				case Look.Hidden:
					return false;   // inside Kirby or Yoshi
				case Look.Egg:
					DrawEgg(npc, spriteBatch, screenPos, drawColor);
					return false;
				case Look.Buried:
					_appliedSink = _sinkPx;
					npc.gfxOffY += _appliedSink;   // lowered into the ground; behindTiles lets the ground cover it
					_gfxShifted = true;
					return true;
				default:
					return true;
			}
		}

		public override void PostDraw(NPC npc, SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
		{
			if (_gfxShifted) { npc.gfxOffY -= _appliedSink; _gfxShifted = false; }
		}

		public override bool? DrawHealthBar(NPC npc, byte hbPosition, ref float scale, ref Vector2 position)
			=> _holding && (_look == Look.Hidden || _look == Look.Egg) ? false : null;

		/// <summary>Yoshi's egg around the enemy (U05): the Lizard Egg's sprite (white with green spots) as big as the enemy.</summary>
		private static void DrawEgg(NPC npc, SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
		{
			Main.instance.LoadItem(ItemID.LizardEgg);
			Texture2D tex = TextureAssets.Item[ItemID.LizardEgg].Value;
			if (tex == null || tex.Width == 0 || tex.Height == 0) return;
			float size = Math.Max(16f, Math.Max(npc.width, npc.height) * 1.2f);
			float scale = size / Math.Max(tex.Width, tex.Height);
			Vector2 centre = npc.Bottom - screenPos - new Vector2(0f, tex.Height * scale * 0.5f);
			spriteBatch.Draw(tex, centre, null, drawColor, 0f, new Vector2(tex.Width, tex.Height) * 0.5f, scale, SpriteEffects.None, 0f);
		}
	}
}
