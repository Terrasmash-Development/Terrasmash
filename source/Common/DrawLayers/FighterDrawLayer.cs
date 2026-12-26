// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent;
using ReLogic.Content;
using Terraria.ModLoader;
using MeleeTerraria.Common.Combat;
using MeleeTerraria.Common.Configs;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Fighters;
using MeleeTerraria.Common.Physics;
using MeleeTerraria.Common.Players;
using MeleeTerraria.Common.Rendering;
using MeleeTerraria.Common.UI.Hud;

namespace MeleeTerraria.Common.DrawLayers
{
	/// <summary>
	/// Draws the fighter in place of the vanilla player body. The vanilla body is hidden
	/// separately -- see FighterAppearanceSystem.
	///
	/// THE 3D MODEL IS THE ONLY FIGHTER RENDERER (the user: "everything is tested in 3D"; docs/FIGHTERS_3D.md).
	/// The fighter is the render target FighterRenderer drew at Main.OnPreDraw from the native engine's pose.
	/// When the 3D fighter cannot be shown at all (multiplayer, the native engine off or given up, no model, the
	/// renderer failed, the pose keeps failing: FighterRenderer.ShowsFighter is false) this layer is hidden and the
	/// player is drawn as the normal Terraria player (MeleePlayer.FrameEffects and FighterBuffVisuals stop hiding
	/// it), with one chat notice saying why. A frame without a view in between (a re-creation) re-draws the last
	/// view for up to FighterRenderer.HoldFrames frames. The old 2D sprite-sheet path (one PNG sheet per action,
	/// Mario's sheets standing in for every fighter) and the fireball sprite are kept in this file but compiled out
	/// (#if LEGACY_SPRITE_SHEETS); Mario's fireball (item kind 48) is a 3D article like every other item.
	///
	/// OWN LIGHT, NEVER drawInfo's COLOUR: the fighter is never drawn with drawInfo.colorArmorBody. That
	/// colour carries Terraria's tile lighting AND every potion and buff (invisibility and stealth alpha,
	/// the immune blink, debuff tints); DrawData.shader stays 0, so no dye either ("no Terraria effects",
	/// the user). The light comes from EngineConfig.Lighting (RENDERER_3D.md, lighting section),
	/// baked into the 3D view by FighterRenderer. The vanilla buff overlays are hidden by FighterBuffVisuals.
	///
	/// With the native engine this layer also draws the rival in slot 1 (lab only), the 3D items that flew
	/// away from their owner (own render targets), the port markers and the shield bubble of every fighter in
	/// a Guard* action state.
	/// </summary>
	public partial class FighterDrawLayer : PlayerDrawLayer
	{
		private static bool _visLogged;
		private static bool _modelLogged;

		// The stand-in port marker and the stand-in shield (FighterDrawLayer.StandInShield.cs)
		// use combat.json colours when available, otherwise a host-owned neutral colour.
		private static readonly Color StandInMarker = new Color(180, 180, 180);

#if LEGACY_SPRITE_SHEETS
		// ---- the fireball sprite: Blender render of article 0 of the user's PlMr.dat (see MARIO_COMPLETE.md).
		private const string FireballPath = "MeleeTerraria/Assets/Fighters/Mario/items/Fireball";
		// pixel of the model origin in the 55 x 55 render (bbox centre (0.764, -0.911) u, 15.794 u across)
		private static readonly Vector2 FireballOrigin = new(24.8f, 24.3f);
		private static bool _warned, _drewLogged, _itemWarned;
#endif

		public override Position GetDefaultPosition()
			=> new Between(PlayerDrawLayers.Torso, PlayerDrawLayers.Head);

		public override bool GetDefaultVisibility(PlayerDrawSet drawInfo)
		{
			// Hidden when the 3D fighter cannot be shown: then the vanilla layers draw the Terraria player.
			bool on = FighterRenderer.ShowsFighter(drawInfo.drawPlayer);
			if (!_visLogged)
			{
				_visLogged = true;
				ModContent.GetInstance<MeleeTerraria>()?.Logger.Info(
					$"FighterDrawLayer visibility first asked: MeleeModeActive={on}");
			}
			return on;
		}

		protected override void Draw(ref PlayerDrawSet drawInfo)
		{
			// Draw runs once per afterimage copy. Without this the sprite ghosts.
			if (drawInfo.shadow != 0f)
				return;

			Player player = drawInfo.drawPlayer;
			var mp = player.GetModPlayer<MeleePlayer>();
			if (!mp.MeleeModeActive || !FighterRenderer.ShowsFighter(player))
				return;

			Fighter fighter = mp.Fighter;
			bool engine = EngineConfig.Enabled && EngineDriver.Active(player);

			var pos = new Vector2(
				(int)(player.position.X - Main.screenPosition.X + player.width * 0.5f
				      + mp.HitlagOffset.X),
				(int)(player.position.Y - Main.screenPosition.Y + player.height
				      + player.gfxOffY + mp.HitlagOffset.Y));

			// Melee's effects behind the fighters (agent:w1-effects: EffectsRenderer, z < 0), before any fighter is added.
			if (engine) EffectsRenderer.DrawLayer(ref drawInfo, 0);

			// The 3D view of slot 0; in a short gap (a re-creation, the undrawn Entry frames of a new fighter) the last one,
			// where it was; never a sprite sheet. An Empty view outside Entry is Melee hiding the fighter (Sheik's vanish...).
			bool entering = engine && FighterRenderer.EngineEntering(player);
			if (engine && FighterRenderer.TryGetFighterView(0, out RenderView v0) && !(v0.Empty && entering))
				DrawModelView(ref drawInfo, v0);
			else
			{
				if (!entering) FighterRenderer.ReportNoView(0, player);
				if (FighterRenderer.TryGetHeldFighterView(0, out RenderView h0))
					DrawModelView(ref drawInfo, h0, held: true);
			}

			if (!engine)
				return;
			CombatDiscData.Ensure(TerrasmashLocations.DataRoot());
			if (CombatDiscData.Missing)
				FirstRunNotice.ShowSetup(CombatDiscData.MissingPath);
			EngineSession s = EngineDriver.Session;
			if (s == null)
				return;

			// Slots 1..3: the lab rival and the CPU dummies (docs/TERRASMASH_MODES.md "CPU de entrenamiento"), with a port marker each
			// (grey for a CPU dummy; none while a dummy is dead or asleep, ActionState 0..11, past a blast zone).
			// N10: the marker is Melee's own player tag (PlayerTagSystem, drawn in the interface from the user's IfAll); the old
			// T-shaped marker below is only the stand-in for when that model cannot be read.
			bool others = false;
			for (int slot = 1; slot < MeleeCore.MaxSlots; slot++)
			{
				if (!s.HasOther(slot))
					continue;
				others = true;
				MtbFighterState r = s.OtherStates[slot];
				if (FighterRenderer.TryGetFighterView(slot, out RenderView v1))
					DrawModelView(ref drawInfo, v1);
				else
				{
					FighterRenderer.ReportNoView(slot, player);
					if (FighterRenderer.TryGetHeldFighterView(slot, out RenderView h1))
						DrawModelView(ref drawInfo, h1, held: true);
				}
				bool dummy = s.IsDummy(slot);
				// agent:fable-p2: no marker on a dead local human either. N10 R2: the same for every slot (dummy, local human,
				// the lab rival) and for slot 0 below: Melee's fn_802FCC44 hides a player out of the match.
				if (DeadOrAsleep(r.ActionState))
					continue;
				if (PlayerTagSystem.Request(slot, r, dummy))
					continue;
				Vector2 rp = EngineDriver.UnitsToWorld(r.PosX, r.PosY) - Main.screenPosition;
				DrawPortMarker(ref drawInfo, new Vector2((int)rp.X, (int)rp.Y), fighter, slot, dummy ? CpuDummies.CpuMarkerColor : null);
			}
			if (others && !DeadOrAsleep(s.State.ActionState) && !PlayerTagSystem.Request(0, s.State, false))
				DrawPortMarker(ref drawInfo, pos, fighter, 0);

			// Items with a model that flew away from their owner (Link's boomerang, arrows, bombs, Mario's fireball...):
			// own RT each. The ones near their owner are inside the owner's view.
			for (int i = 0; i < FighterRenderer.ItemViewCount; i++)
				DrawModelView(ref drawInfo, FighterRenderer.ItemView(i));

			DrawStandInShields(ref drawInfo, s, pos);   // only while Melee's own shield effect cannot be drawn
			// Melee's effects in front of the fighters (agent:w1-effects: EffectsRenderer, z >= 0), last.
			EffectsRenderer.DrawLayer(ref drawInfo, 1);
		}

#if LEGACY_SPRITE_SHEETS
		// RETIRED (compiled out): the 2D sprite-sheet fighter. Kept for reference only; nothing calls it. To bring it back
		// for a debugging session, define LEGACY_SPRITE_SHEETS and call it where FighterRenderer.ReportNoView is called.
		private static void DrawFighterSheet(ref PlayerDrawSet drawInfo, Fighter fighter, string clipName, int animFrame,
		                                     Vector2 pos, int direction, float rotation, bool logFirst, int slot)
		{
			string path = fighter.SheetPath(clipName);
			if (!ModContent.HasAsset(path))
			{
				// Say so once. A sprite that silently does not draw looks exactly like a
				// mod that is not running, and that cost a testing round.
				if (!_warned)
				{
					_warned = true;
					Main.NewText("MeleeTerraria: missing sheet " + path, new Color(255, 120, 120));
					ModContent.GetInstance<MeleeTerraria>()?.Logger.Warn("sheet not found: " + path);
				}
				return;
			}

			// ImmediateLoad, deliberately: the async default returns a 1x1 placeholder, which gives one
			// cell and a 1x1 source rectangle -- the fighter draws as a single pixel.
			var asset = ModContent.Request<Texture2D>(path, AssetRequestMode.ImmediateLoad);
			if (!asset.IsLoaded)
				return;
			Texture2D tex = asset.Value;
			if (tex.Height < fighter.FrameHeight)
				return;

			// The sheet's real cell count comes from the texture, not from a constant.
			int cells = Math.Max(1, tex.Height / fighter.FrameHeight);
			int frame = animFrame % cells;
			Rectangle src = tex.Frame(1, cells, 0, frame);

			// Anchor at the feet so the sprite stands on the hitbox floor whatever the cell height is.
			var origin = new Vector2(src.Width / 2f, src.Height - fighter.FootPadding);

			// The sheets face left, so facing RIGHT is the one that needs flipping.
			bool flip = fighter.SheetFacesLeft ? direction == 1 : direction == -1;
			SpriteEffects fx = flip ? SpriteEffects.FlipHorizontally : SpriteEffects.None;

			if (logFirst && !_drewLogged)
			{
				_drewLogged = true;
				ModContent.GetInstance<MeleeTerraria>()?.Logger.Info(
					$"FighterDrawLayer drawing {path} cells={cells} frame={frame} src={src} (own light, Color.White)");
			}

			// Never drawInfo's colour (no buff, no blink): white in Melee mode, the world's light otherwise (class notes).
			float halfH = (src.Height - fighter.FootPadding) * 0.5f;
			Color tint = FighterRenderer.SheetTint(slot, pos + Main.screenPosition - new Vector2(0f, halfH), src.Width * 0.25f, halfH);
			drawInfo.DrawDataCache.Add(new DrawData(tex, pos, src, tint, rotation, origin, 1f, fx));
		}
#endif

		/// <summary>
		/// One render target of FighterRenderer: centred on its own centre (Melee units, engine position), at scale
		/// 1/zoom so one RT texel is one screen pixel (the RT was drawn at 3.5 px per unit x zoom). Color.White: the
		/// lights are already in the RT (FighterRenderer: Melee's rig, plus Terraria's world light per EngineConfig.Lighting);
		/// drawInfo's colour (tile light, buffs, blink) is never applied on top.
		/// </summary>
		private static void DrawModelView(ref PlayerDrawSet drawInfo, RenderView v, bool held = false)
		{
			// A held view is drawn from its last real image even if this frame's snapshot was Empty.
			if (v == null || (v.Empty && !held) || v.Rt == null || v.Rt.IsDisposed)
				return;
			Vector2 p = v.World - Main.screenPosition;   // where the view was drawn (a held view stays there)
			if (!_modelLogged)
			{
				_modelLogged = true;
				ModContent.GetInstance<MeleeTerraria>()?.Logger.Info(
					$"FighterDrawLayer drawing the 3D model ({v.Tag}): RT {v.Rt.Width}x{v.Rt.Height}, scale {v.DrawScale:F3}, {v.Meshes} meshes");
			}
			drawInfo.DrawDataCache.Add(new DrawData(v.Rt, p, null, Color.White, 0f, new Vector2(v.Rt.Width * 0.5f, v.Rt.Height * 0.5f), v.DrawScale, SpriteEffects.None));
		}

		/// <summary>N10 R2: ActionState 0..10 (Dead*) or 11 (Sleep), past a blast zone or out of the match: no tag, no marker.</summary>
		private static bool DeadOrAsleep(int actionState) => actionState >= 0 && actionState <= 11;

		/// <summary>Melee's player tag colour, as a small marker over the head (only when two fighters are on screen). N10: only the
		/// stand-in for PlayerTagSystem's real tag, when the user's IfAll cannot give it.</summary>
		private static void DrawPortMarker(ref PlayerDrawSet drawInfo, Vector2 feet, Fighter fighter, int port, Color? colour = null)
		{
			Texture2D px = TextureAssets.MagicPixel.Value;
			Color col = MarkerColour(port, colour);
			float top = feet.Y - fighter.FrameHeight + fighter.FootPadding - 6f;
			drawInfo.DrawDataCache.Add(new DrawData(px, new Vector2(feet.X - 5f, top - 6f), new Rectangle(0, 0, 1, 1), col, 0f, Vector2.Zero, new Vector2(10f, 4f), SpriteEffects.None));
			drawInfo.DrawDataCache.Add(new DrawData(px, new Vector2(feet.X - 2f, top - 2f), new Rectangle(0, 0, 1, 1), col, 0f, Vector2.Zero, new Vector2(4f, 4f), SpriteEffects.None));
		}

#if LEGACY_SPRITE_SHEETS
		// RETIRED (compiled out): the 2D fireball sprite (a Blender render of PlMr.dat article 0). The fireball is now
		// drawn by FighterRenderer from the same article in 3D (pose of item kind 48 -> PlMr_art0.mtbm).
		private static void DrawItems(ref PlayerDrawSet drawInfo, EngineSession s)
		{
			if (s.ItemCount <= 0)
				return;
			if (!ModContent.HasAsset(FireballPath))
			{
				if (!_itemWarned)
				{
					_itemWarned = true;
					ModContent.GetInstance<MeleeTerraria>()?.Logger.Warn("item sprite not found: " + FireballPath);
				}
				return;
			}
			Texture2D tex = ModContent.Request<Texture2D>(FireballPath, AssetRequestMode.ImmediateLoad).Value;
			for (int i = 0; i < s.ItemCount; i++)
			{
				MtbItemState it = s.Items[i];
				if (it.Kind != MeleeCore.ItemKindMarioFireball || !float.IsFinite(it.PosX) || !float.IsFinite(it.PosY))
					continue;
				Vector2 p = EngineDriver.UnitsToWorld(it.PosX, it.PosY) - Main.screenPosition;
				float scale = float.IsFinite(it.Scale) && it.Scale > 0f ? it.Scale : 1f;   // ip->scl; the render is 3.5 px per model unit
				SpriteEffects fx = it.Facing < 0f ? SpriteEffects.FlipHorizontally : SpriteEffects.None;
				Vector2 origin = it.Facing < 0f ? new Vector2(tex.Width - FireballOrigin.X, FireballOrigin.Y) : FireballOrigin;
				drawInfo.DrawDataCache.Add(new DrawData(tex, new Vector2((int)p.X, (int)p.Y), null, Color.White, 0f, origin, scale, fx));
			}
		}
#endif

		/// <summary>Neutral when combat.json has no colour for this port. A caller-supplied colour (a CPU dummy) wins.</summary>
		private static Color MarkerColour(int port, Color? colour)
		{
			if (colour.HasValue)
				return colour.Value;
			if (CombatDiscData.TryPort(port, out byte r, out byte g, out byte b))
				return new Color(r, g, b);
			return StandInMarker;
		}

	}
}
