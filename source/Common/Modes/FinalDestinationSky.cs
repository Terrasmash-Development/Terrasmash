// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.GameContent;
using Terraria.Graphics.Effects;
using Terraria.ModLoader;
using MeleeTerraria.Common.Terrasmash;

namespace MeleeTerraria.Common.Modes
{
	/// <summary>
	/// Final Destination's background in Terraria: a CustomSky that draws FdComposer's list (vanilla textures only) while the
	/// local player is in an original-mode match on a built Final Destination, following Melee's phase schedule from GO.
	/// Draw order (tModLoader IL, Main.DoDraw): the sky gradient (IL_1009..IL_101C), the stars (IL_107B), the sun and moon
	/// (IL_10AA) and then Main.DrawBG -&gt; Main.DrawSurfaceBG, which calls SkyManager.DrawToDepth with the full range down
	/// from float.MaxValue first (so a sky drawn there covers the sun, moon and stars, as the pillar skies do:
	/// NebulaSky.Draw IL_0000..IL_0011) and SkyManager.DrawRemainingDepth last (after the mountains and clouds). This sky
	/// draws its whole picture in both: nothing of the vanilla background shows. Clouds fade with GetCloudAlpha
	/// (SkyManager.ProcessCloudAlpha), the tile light follows the phase (OnTileColor, SkyManager.ProcessTileColor), and no
	/// new rain drops are made while it is up (Rain.MakeRain). Restored by itself: deactivating fades it out.
	/// </summary>
	public class FinalDestinationSkySystem : ModSystem
	{
		public const string SkyKey = "MeleeTerraria:FinalDestination";
		private static FinalDestinationSky _sky;

		/// <summary>LAB ONLY (MatchEnvironmentLab): a frame to show instead of the match's.</summary>
		internal static long? LabFrame;
		/// <summary>LAB ONLY: show the sky without a Final Destination.</summary>
		internal static bool LabShow;

		public static bool SkyUp => _sky != null && _sky.Shown;

		public override void Load()
		{
			if (Main.dedServ)
				return;
			_sky = new FinalDestinationSky();
			SkyManager.Instance[SkyKey] = _sky;
			On_Rain.MakeRain += NoRainOnFinalDestination;
		}

		public override void Unload()
		{
			if (!Main.dedServ)
				On_Rain.MakeRain -= NoRainOnFinalDestination;
			_sky = null;
			LabFrame = null;
			LabShow = false;
		}

		public override void OnWorldUnload()
		{
			if (_sky != null && _sky.IsActive())
				SkyManager.Instance.Deactivate(SkyKey);
			LabFrame = null;
			LabShow = false;
		}

		public override void PostUpdateEverything()
		{
			if (Main.dedServ || _sky == null)
				return;
			// Boss Rush v2 (user request): its background is Final Destination's, built or not.
			bool want = !Main.gameMenu && (LabShow || MatchEnvironmentRules.WantsFinalDestinationBackground(MatchEnvironmentSystem.LocalMatch, FinalDestinationWorld.Current != null)
				|| (MatchEnvironmentSystem.LocalMatch && BossRush.BossRushSystem.Running));
			_sky.Frame = LabFrame ?? MatchEnvironmentSystem.LocalMatchFrame;
			_sky.Seed = MatchEnvironmentSystem.LocalMatchSeed;
			if (want && !_sky.Shown)
			{
				SkyManager.Instance.Activate(SkyKey, Main.LocalPlayer?.Center ?? Vector2.Zero);
				for (int i = 0; i < Main.maxRain; i++)
					if (Main.rain[i] != null)
						Main.rain[i].active = false;
				MatchEnvironmentSystem.Log("Final Destination background on");
			}
			else if (!want && _sky.Shown)
			{
				SkyManager.Instance.Deactivate(SkyKey);
				MatchEnvironmentSystem.Log("Final Destination background off");
			}
		}

		private static void NoRainOnFinalDestination(On_Rain.orig_MakeRain orig)
		{
			if (SkyUp)
				return;
			orig();
		}
	}

	/// <summary>The sky itself (see <see cref="FinalDestinationSkySystem"/>).</summary>
	public sealed class FinalDestinationSky : CustomSky
	{
		/// <summary>Frames of the fade in and out (about a third of a second).</summary>
		public const float FadeFrames = 20f;

		private bool _shown;
		private float _opacity;
		public long Frame;
		public int Seed;
		private readonly Asset<Texture2D>[] _tex = new Asset<Texture2D>[(int)FdTex.Count];
		private readonly List<SkyOp> _ops = new();
		private long _composedFrame = long.MinValue;
		private int _composedW, _composedH;
		private bool _texFailed;

		public bool Shown => _shown;

		public override void Activate(Vector2 position, params object[] args) => _shown = true;

		public override void Deactivate(params object[] args) => _shown = false;

		public override void Reset()
		{
			_shown = false;
			_opacity = 0f;
		}

		public override bool IsActive() => _shown || _opacity > 0.001f;

		public override void Update(GameTime gameTime)
		{
			_opacity = _shown ? Math.Min(1f, _opacity + 1f / FadeFrames) : Math.Max(0f, _opacity - 1f / FadeFrames);
		}

		public override float GetCloudAlpha() => 1f - _opacity;

		public override Color OnTileColor(Color inColor)
		{
			if (_opacity <= 0f)
				return inColor;
			var look = FdSchedule.LookAt(Frame, Seed);
			var (r, g, b) = FdSchedule.TileLight(look);
			return Color.Lerp(inColor, new Color(r, g, b), _opacity);
		}

		private (int W, int H) SizeOf(FdTex t)
		{
			Texture2D tx = Get(t);
			return tx == null ? (0, 0) : (tx.Width, tx.Height);
		}

		private Texture2D Get(FdTex t)
		{
			if (t == FdTex.Pixel)
				return TextureAssets.MagicPixel.Value;
			int i = (int)t;
			if (_tex[i] == null && !_texFailed)
			{
				try
				{
					_tex[i] = Main.Assets.Request<Texture2D>(FdTextures.PathOf(t), AssetRequestMode.ImmediateLoad);
				}
				catch (Exception e)
				{
					_texFailed = true;
					MatchEnvironmentSystem.Log($"a vanilla texture of the Final Destination background could not be loaded ({FdTextures.PathOf(t)}): {e.Message}");
				}
			}
			Asset<Texture2D> a = _tex[i];
			return a != null && a.IsLoaded ? a.Value : null;
		}

		public override void Draw(SpriteBatch spriteBatch, float minDepth, float maxDepth)
		{
			// the slice behind everything (covers the sun, moon and stars) and the last one (covers mountains and clouds)
			bool back = maxDepth >= float.MaxValue && minDepth < float.MaxValue;
			bool front = minDepth <= -float.MaxValue;
			if ((!back && !front) || _opacity <= 0f)
				return;
			int w = Main.screenWidth, h = Main.screenHeight;
			if (w <= 0 || h <= 0)
				return;
			if (_composedFrame != Frame || _composedW != w || _composedH != h)
			{
				FdComposer.Compose(Frame, Seed, w, h, SizeOf, _ops);
				_composedFrame = Frame;
				_composedW = w;
				_composedH = h;
			}
			foreach (SkyOp op in _ops)
			{
				Texture2D tx = Get(op.Tex);
				if (tx == null)
					continue;
				Rectangle? src = null;
				float sw = tx.Width, sh = tx.Height, fx = 0f, fy = 0f;
				if (op.SrcW > 0f && op.SrcH > 0f)
				{
					int ix = (int)Math.Floor(op.SrcX), iy = (int)Math.Floor(op.SrcY);
					fx = op.SrcX - ix;
					fy = op.SrcY - iy;
					int iw = Math.Max(1, (int)Math.Round(op.SrcW)), ih = Math.Max(1, (int)Math.Round(op.SrcH));
					src = new Rectangle(ix, iy, iw, ih);
					sw = iw;
					sh = ih;
				}
				var scale = new Vector2(op.W / sw, op.H / sh);
				// a fractional source start moves the origin instead (a slow drift does not step a whole texel)
				var origin = new Vector2(op.OriginX * sw + fx, op.OriginY * sh + fy);
				var color = new Color(op.R * _opacity, op.G * _opacity, op.B * _opacity, op.A * _opacity);
				spriteBatch.Draw(tx, new Vector2(op.X, op.Y), src, color, op.Rotation, origin, scale, SpriteEffects.None, 0f);
			}
		}
	}
}
