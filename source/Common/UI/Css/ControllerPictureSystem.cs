// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.ModLoader;
using MeleeTerraria.Common.Input;

namespace MeleeTerraria.Common.UI.Css
{
	/// <summary>
	/// controller-pictures: the Controllers screen's controller pictures (Assets/UI/Controllers/*.png: 128 x 88 pixel art made for Terrasmash by
	/// the project author, shipped in the mod). Each one is requested from ModContent ONCE (<see cref="ControllerPictureCache{T}"/>), the first
	/// time a card draws it: the screen draws on the main thread, so it loads there, immediately, and never again per frame. A missing or damaged
	/// picture is logged once and its cards keep the stand-in shapes (ControllerArt). The canvas gets them through
	/// <see cref="CssSpriteBatchCanvas.ControllerPictureSource"/>; a dedicated server loads nothing.
	/// </summary>
	public sealed class ControllerPictureSystem : ModSystem
	{
		private static ControllerPictureCache<Texture2D> _cache;
		private static readonly Source PictureSource = new();

		public override void Load()
		{
			if (Main.dedServ)
				return;
			_cache = new ControllerPictureCache<Texture2D>(LoadPicture);
			CssSpriteBatchCanvas.ControllerPictureSource = PictureSource; // pictures-source
		}

		public override void Unload()
		{
			CssSpriteBatchCanvas.ControllerPictureSource = null;
			_cache = null;   // the textures are the mod's assets: tModLoader disposes them with the mod
		}

		private static Texture2D LoadPicture(ControllerFamily family)
		{
			try
			{
				Texture2D t = ModContent.Request<Texture2D>(ControllerPictures.AssetPath(family), AssetRequestMode.ImmediateLoad).Value;
				if (t == null || t.Width <= 0 || t.Height <= 0)
					throw new InvalidOperationException("the texture is empty");
				return t;
			}
			catch (Exception e)
			{
				ModContent.GetInstance<MeleeTerraria>()?.Logger.Warn("[controller-pictures] " + ControllerPictures.Name(family)
					+ ".png did not load, its cards keep the drawn stand-in: " + e.Message);
				return null;
			}
		}

		private sealed class Source : IControllerPictureSource
		{
			public Texture2D Get(ControllerFamily family) => _cache?.Get(family);
		}
	}
}
