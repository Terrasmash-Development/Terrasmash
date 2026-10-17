// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.ModLoader;
using MeleeTerraria.Common.Moves;
using MeleeTerraria.Common.Players;

namespace MeleeTerraria.Common.Debug
{
	/// <summary>
	/// Debug-only host tweaks and overlays, switched on by the MELEE_LAB environment
	/// variable so a normal player never gets them.
	///
	/// The reason this exists at all: a hitbox you cannot see is a hitbox you cannot check.
	/// Melee's own hitboxes are generous -- Mario's forward smash reaches 14 world units on
	/// a model 12 units tall -- so the extracted numbers look wrong until you draw them and
	/// look. Building the diagnostic before trusting the data is the whole point.
	/// </summary>
	public class LabSystem : ModSystem
	{
		/// <summary>True when the mod is running inside the automated test lab.</summary>
		public static bool LabMode { get; private set; }

		/// <summary>
		/// The game window is in the background, and the keyboard belongs to whatever is
		/// in front of it. Real input is ignored while this is set; the lab script still
		/// drives the fighter, because it never touches the keyboard at all.
		/// </summary>
		public static bool WindowUnfocused { get; private set; }

		/// <summary>Should the fighter read the real keyboard and pad this frame?</summary>
		public static bool AcceptsRealInput => !(LabMode && WindowUnfocused);

		/// <summary>
		/// Draw the hitbox circles and the blast zone. OFF by default even in lab mode:
		/// a player who is just playing sees stray yellow rings around every attack and
		/// reasonably reports it as a graphical bug. Turn it on with MELEE_HITBOX=1 or
		/// the /melee hitboxes command.
		/// </summary>
		public static bool ShowHitboxes { get; set; }

		public override void OnModLoad()
		{
			LabMode = string.Equals(
				Environment.GetEnvironmentVariable("MELEE_LAB"), "1", StringComparison.Ordinal);
			ShowHitboxes = string.Equals(
				Environment.GetEnvironmentVariable("MELEE_HITBOX"), "1", StringComparison.Ordinal);

			// Say so in the log. Whether the environment variable actually reached the
			// game through Steam's launcher is exactly the kind of thing to verify
			// rather than assume.
			Mod.Logger.Info(LabMode
				? "MELEE_LAB=1: full speed unfocused, hitbox overlay on"
				: "lab mode off");
		}

		public override void PostUpdateEverything()
		{
			if (!LabMode || Main.dedServ || Main.instance == null)
				return;

			// Terraria sleeps between frames when its window is not focused, which skews
			// every frame-timed measurement. Re-asserted each tick because the game's own
			// settings code writes this field too.
			if (Main.instance.InactiveSleepTime != TimeSpan.Zero)
				Main.instance.InactiveSleepTime = TimeSpan.Zero;

			// Keep the world running even when the window is behind something else, so a
			// test is not silently measuring a half-asleep game.
			//
			// But remember that the window really IS in the background, because forcing
			// hasFocus also makes Terraria act on whatever the keyboard is doing -- and
			// if the person is playing something else, that is THEIR keyboard. The
			// fighter's input is gated on this below: unfocused and unscripted means
			// neutral, never whatever key another game is holding down.
			WindowUnfocused = !Main.instance.IsActive;
			Main.hasFocus = true;
			Main.autoPause = false;
		}

		public override void PostDrawTiles()
		{
			if (!ShowHitboxes || Main.dedServ)
				return;

			Player player = Main.LocalPlayer;
			if (player == null || !player.active)
				return;

			var mp = player.GetModPlayer<MeleePlayer>();
			if (!mp.MeleeModeActive)
				return;

			Texture2D px = TextureAssets.MagicPixel.Value;
			Main.spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.NonPremultiplied,
				SamplerState.PointClamp, DepthStencilState.None, RasterizerState.CullNone,
				null, Main.GameViewMatrix.TransformationMatrix);

			if (Combat.BlastZone.Placed)
			{
				Rectangle b = Combat.BlastZone.Bounds;
				float danger = Combat.BlastZone.Danger(player.Center);
				var edge = Color.Lerp(new Color(80, 160, 255, 70),
				                      new Color(255, 80, 80, 140), danger);
				DrawRect(px, b, edge);
			}

			if (!mp.Attack.Active)
			{
				Main.spriteBatch.End();
				return;
			}

			foreach (Hitbox hb in mp.Attack.LiveThisFrame)
			{
				Vector2 center = AttackState.HitboxCenter(player, hb);
				float r = Physics.MeleeUnits.Px(hb.Size);
				Color c = hb.Damage >= 10f ? new Color(255, 60, 60, 90)
				                           : new Color(255, 200, 60, 90);
				DrawCircle(px, center - Main.screenPosition, r, c);
			}

			Main.spriteBatch.End();
		}

		/// <summary>Outline of the arena, in world space.</summary>
		private static void DrawRect(Texture2D px, Rectangle r, Color color)
		{
			Vector2 o = Main.screenPosition;
			void Line(float x, float y, float w, float h)
				=> Main.spriteBatch.Draw(px, new Rectangle(
					(int)(x - o.X), (int)(y - o.Y), (int)w, (int)h), color);

			Line(r.Left, r.Top, r.Width, 3f);
			Line(r.Left, r.Bottom - 3, r.Width, 3f);
			Line(r.Left, r.Top, 3f, r.Height);
			Line(r.Right - 3, r.Top, 3f, r.Height);
		}

		/// <summary>Cheap ring of 1px quads. Good enough to judge reach and height.</summary>
		private static void DrawCircle(Texture2D px, Vector2 center, float radius, Color color)
		{
			const int Segments = 24;
			for (int i = 0; i < Segments; i++)
			{
				float a0 = MathHelper.TwoPi * i / Segments;
				float a1 = MathHelper.TwoPi * (i + 1) / Segments;
				Vector2 p0 = center + new Vector2(MathF.Cos(a0), MathF.Sin(a0)) * radius;
				Vector2 p1 = center + new Vector2(MathF.Cos(a1), MathF.Sin(a1)) * radius;
				Vector2 d = p1 - p0;
				Main.spriteBatch.Draw(px, p0, null, color, d.ToRotation(),
					Vector2.Zero, new Vector2(d.Length(), 2f), SpriteEffects.None, 0f);
			}
		}
	}
}
