// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.ModLoader;
using Terraria.UI;
using MeleeTerraria.Common.Camera;
using MeleeTerraria.Common.Modes;
using MeleeTerraria.Common.Multiplayer;

namespace MeleeTerraria.Common.UI
{
	/// <summary>
	/// agent:g6-camera-viewport (R08, correction R2): nothing of the world-space interface is drawn over the black bars. Terraria's own
	/// InterfaceScaleType.Game layers (Vanilla: Entity Health Bars, MP Player Names, Emote Bubbles, Entity Markers, Smart Cursor
	/// Targets, Gamepad Lock On, Town NPC House Banners, Laser Ruler, Ruler, Tile Grid Option, Wire Selection, Sign Tile Bubble; read
	/// from the layer list at run time, so other mods' Game layers present then are included too) and this mod's own world-space
	/// marker layer are wrapped in <see cref="ScissoredLayer"/>. While Melee's camera owns the view and the game area leaves bars
	/// (ModesSystem.BarsWanted) each of them draws with the device's scissor rectangle set to the viewport contract's scissor and,
	/// through the detour of FNA's SpriteBatch.Begin (<see cref="ViewportClip"/>, installed here with MonoModHooks.Add), a
	/// scissor-enabled rasterizer for every batch it begins; the rest of the time they draw exactly as before.
	/// This system lives in the namespace MeleeTerraria.Common.UI so that its ModifyInterfaceLayers runs LAST among this mod's
	/// systems (Mod.Autoload orders systems by Type.FullName; "Common.UI.V..." sorts after "Common.Combat.AutoAimSystem",
	/// "Common.Modes...", "Common.Terrasmash..." and "Common.UI.Results..."), after every layer of this mod is inserted. Layers that
	/// mods loaded AFTER this one insert are not wrapped (a known limit, in the report).
	/// The bars layer ("MeleeTerraria: Arena 16:9 bars", ModesSystem) stays at index 0, under every interface layer; the UI-scale
	/// layers (hotbar, inventory, map, menus) are not clipped: they are not world space.
	/// </summary>
	public sealed class ViewportClipSystem : ModSystem
	{
		/// <summary>This mod's own layers drawn in world space with InterfaceScaleType.None (clipped by name).</summary>
		private static readonly string[] OwnWorldLayers = { "MeleeTerraria: Auto Aim" };

		private static int _wrapped;
		private static bool _hooked, _hookFailed;

		/// <summary>How many layers were wrapped at the last ModifyInterfaceLayers (diagnostics).</summary>
		public static int WrappedLayers => _wrapped;

		/// <summary>True when the SpriteBatch.Begin detour is installed (the clip can take effect).</summary>
		public static bool Hooked => _hooked;

		public override void Load()
		{
			if (Main.dedServ)
				return;
			try
			{
				System.Reflection.MethodInfo begin = ViewportClip.BeginMethod;
				if (begin == null)
					throw new MissingMethodException("SpriteBatch.Begin with 7 arguments not found");
				MonoModHooks.Add(begin, ViewportClip.Hook);
				_hooked = true;
			}
			catch (Exception e)
			{
				_hookFailed = true;
				Mod.Logger.Warn("[viewport] the SpriteBatch.Begin detour for the game-area clip could not be installed; the world-space interface is not clipped to the game area: " + e.Message);
			}
		}

		public override void Unload()
		{
			// tModLoader removes the hooks a mod added through MonoModHooks when the mod unloads.
			_hooked = false;
			ViewportClip.Active = false;
		}

		public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
		{
			_wrapped = 0;
			if (!_hooked)
				return;   // without the detour the wrapper would clip nothing: leave the layers alone
			for (int i = 0; i < layers.Count; i++)
			{
				GameInterfaceLayer l = layers[i];
				if (l == null || l is ScissoredLayer)
					continue;
				bool world = l.ScaleType == InterfaceScaleType.Game;
				if (!world && l.Name != null && Array.IndexOf(OwnWorldLayers, l.Name) >= 0)
					world = true;
				if (!world)
					continue;
				layers[i] = new ScissoredLayer(l);
				_wrapped++;
			}
		}

		/// <summary>True when the game-area clip applies to this draw, with the scissor rectangle (backbuffer pixels).</summary>
		internal static bool ClipWanted(out Rectangle scissor)
		{
			scissor = default;
			if (_hookFailed || !ModesSystem.BarsWanted() || !ViewportContract.Published)
				return false;
			ViewportContract c = ViewportContract.Current;
			if (!c.Valid)
				return false;
			PixelRect s = c.Scissor;
			if (s.Width <= 0 || s.Height <= 0)
				return false;
			scissor = new Rectangle(s.X, s.Y, s.Width, s.Height);
			return true;
		}
	}

	/// <summary>
	/// A world-space interface layer drawn inside the game area (see <see cref="ViewportClipSystem"/>). Keeps the wrapped layer's name
	/// (mods that look layers up by name find this one; its Active flag is the one the layer manager reads) and draws the wrapped
	/// layer through its own Draw (its own zoom, matrix and SpriteBatch), with the device scissor set and <see cref="ViewportClip.Active"/>
	/// on while it draws, so every batch it begins (nested ones included) gets a scissor-enabled rasterizer. Any failure of the clip
	/// itself leaves the wrapped layer drawn unclipped.
	/// </summary>
	internal sealed class ScissoredLayer : GameInterfaceLayer
	{
		private readonly GameInterfaceLayer _inner;
		private static bool _broken;

		public ScissoredLayer(GameInterfaceLayer inner) : base(inner.Name, InterfaceScaleType.None)
		{
			_inner = inner;
		}

		/// <summary>The layer drawn inside (diagnostics).</summary>
		public GameInterfaceLayer Inner => _inner;

		protected override bool DrawSelf()
		{
			if (!_inner.Active)
				return true;
			SpriteBatch sb = Main.spriteBatch;
			// GameInterfaceLayer.Draw began this layer's batch (Begin(sortMode, null, null, null, null, null, identity)); the wrapped
			// layer begins its own in its Draw. A manager that did not begin one (End throws) is left alone: nothing is re-begun.
			bool ended = false;
			try { sb.End(); ended = true; }
			catch (Exception) { /* no batch to end */ }
			Rectangle scissor = default;
			bool clip = !_broken && ViewportClipSystem.ClipWanted(out scissor);
			GraphicsDevice gd = Main.instance.GraphicsDevice;
			Rectangle prevScissor = gd.ScissorRectangle;
			bool result = true;
			bool clipped = false;
			try
			{
				if (clip)
				{
					try
					{
						gd.ScissorRectangle = scissor;
						ViewportClip.Active = true;
						clipped = true;
					}
					catch (Exception e)
					{
						// Never take the interface down for the clip: the layer draws unclipped from now on, once in client.log.
						_broken = true;
						ViewportClip.Active = false;
						try { gd.ScissorRectangle = prevScissor; } catch (Exception) { /* leave it */ }
						ModContent.GetInstance<MeleeTerraria>()?.Logger.Warn("[viewport] the game-area clip of the world-space interface failed and is off until the mod reloads: " + e.Message);
					}
				}
				result = _inner.Draw();
			}
			finally
			{
				if (clipped)
				{
					ViewportClip.Active = false;
					try { gd.ScissorRectangle = prevScissor; } catch (Exception) { /* leave it */ }
				}
				// Back to what GameInterfaceLayer.Draw began for this (None) layer, the same arguments, so its End matches.
				if (ended)
					sb.Begin(SpriteSortMode.Deferred, null, null, null, null, null, Matrix.Identity);
			}
			return result;
		}
	}
}
