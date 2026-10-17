// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.ModLoader;
using Terraria.UI;
using MeleeTerraria.Common.Camera;
using MeleeTerraria.Common.Configs;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Rendering;
using MeleeTerraria.Common.UI.Css;

namespace MeleeTerraria.Common.UI.Hud
{
	/// <summary>
	/// N10: Melee's player tag over each fighter (ifnametag.c: "P1".."P4" or "CP" with the arrow under it), in place of the
	/// T-shaped stand-in FighterDrawLayer used to draw.
	///  - WHO: the fighters FighterDrawLayer gives a tag, by its own unchanged rules (every fighter while two or more are in the
	///    match, none on a dead or asleep one), through <see cref="Request"/> during the world draw.
	///  - WHAT: frame <see cref="HudSystem.PlayerTagFrameOfSlot"/> (un_802FC9B4: the slot's PORT, team and slot type, as the HUD
	///    reads them) of the user's own IfAll ScInfPnm model (<see cref="PlayerTagModel"/>): P1 red, P2 blue, P3 yellow, P4
	///    green, a CPU the grey "CP". Each frame is drawn once per resolution into a texture (PlayerTagModel.Bake).
	///  - WHERE: fn_802FCC44: the fighter's position + its name tag height (the user's Pl??.dat) - 2.5 units, through this
	///    draw's world matrix (ViewportContract); the model at 10 pixels per unit of a 480-line screen (NameTag_Create in
	///    nametag_CObjDesc's 640 x 480 orthographic camera), i.e. the game area's height / 48, whatever the camera's zoom; cut
	///    at the game area's edge (never on the bars), so a fighter off screen (the magnifier's) shows no tag.
	/// Drawn in its own interface layer under the magnifier and the Melee HUD, in port order (Melee creates and draws the tags
	/// P1 first). Hidden with Terraria's interface (Main.hideUI: Melee's ifAll_IsHUDHidden) and while the select screen is up.
	/// If the model cannot be read from the user's files, <see cref="Request"/> says so and FighterDrawLayer draws its old
	/// stand-in; any failure later turns the tags off (stand-ins again) with one line in client.log.
	/// </summary>
	public sealed class PlayerTagSystem : ModSystem
	{
		public const string LayerName = "MeleeTerraria: Player Tags";
		private const int MaxSlots = 4;

		private struct Wanted
		{
			public bool On, Dummy;
			public float X, Y;
			public int FighterKind;
		}

		private static readonly Wanted[] Tags = new Wanted[MaxSlots];
		private static readonly List<Texture2D> Graveyard = new();
		/// <summary>N10 R2: heights and pictures, looked up by int with no allocation once warm (PlayerTagCache); null while the
		/// model of <see cref="_modelDir"/> is not readable (remembered: no new attempt until the files folder changes).</summary>
		private static PlayerTagCache<Texture2D> _cache;
		private static string _modelDir;
		private static GameInterfaceLayer _layer;
		private static bool _hooked, _broken, _loggedFirst;

		// Made once (no capture): the cache calls them only when it makes or drops a picture.
		private static readonly Func<PlayerTagModel.Picture, Texture2D> Upload = p =>
		{
			var t = new Texture2D(Main.instance.GraphicsDevice, p.W, p.H);
			t.SetData(p.Rgba);
			return t;
		};
		private static readonly Action<Texture2D> Drop = t => Graveyard.Add(t);

		private static void Log(string m) => ModContent.GetInstance<MeleeTerraria>()?.Logger.Info("[player tags] " + m);

		public override void PostSetupContent()
		{
			if (Main.dedServ)
				return;
			Main.OnPreDraw += OnPreDraw;
			_hooked = true;
		}

		public override void Unload()
		{
			if (_hooked)
				Main.OnPreDraw -= OnPreDraw;
			_hooked = false;
			_cache?.DropAll(Drop);
			var dead = new List<Texture2D>(Graveyard);
			Graveyard.Clear();
			Array.Clear(Tags);
			_cache = null;
			_modelDir = null;
			_layer = null;
			if (dead.Count > 0)
				Main.QueueMainThreadAction(() =>
				{
					foreach (Texture2D t in dead)
					{
						HudAssets.Unbind(t);
						t.Dispose();
					}
				});
		}

		public override void PostUpdateEverything()
		{
			// Pictures replaced during a draw are freed here, out of the draw (HudAssets.Unbind: FNA3D may still have one bound).
			if (Graveyard.Count == 0)
				return;
			foreach (Texture2D t in Graveyard)
			{
				HudAssets.Unbind(t);
				t.Dispose();
			}
			Graveyard.Clear();
		}

		/// <summary>A request lives from this draw's world (FighterDrawLayer) to this draw's interface layer.</summary>
		private static void OnPreDraw(GameTime gameTime) => Array.Clear(Tags);

		private static string FilesDir()
		{
			var ec = ModContent.GetInstance<EngineConfig>();
			return global::MeleeTerraria.Common.Configs.TerrasmashLocations.Files(ec?.MeleeFilesDir);
		}

		private static bool EnsureModel()
		{
			string files = FilesDir();
			if (_modelDir == files)
				return _cache != null;   // read once per files folder: a refused file is not read again every frame
			_modelDir = files;
			_cache?.DropAll(Drop);
			_cache = null;
			PlayerTagModel model = PlayerTagModel.TryLoad(files, out string why);
			if (model != null)
				_cache = new PlayerTagCache<Texture2D>(model, files, FighterRenderer.CodeByFighterKind);
			Log(model != null ? "tag model: " + model.Summary
			                  : $"the player tag model ({PlayerTagModel.SymbolName} in {MagnifierModel.FileName}) is not readable in {files} ({why}): the old stand-in markers are drawn");
			return _cache != null;
		}

		/// <summary>
		/// From FighterDrawLayer, during the world draw: engine slot <paramref name="slot"/> gets Melee's tag this frame, at the
		/// fighter's position in <paramref name="st"/>; <paramref name="dummy"/>: a CPU dummy of the creation. False when the tag
		/// cannot be drawn (no model in the user's files, or the tags failed): the caller then draws its stand-in marker.
		/// </summary>
		public static bool Request(int slot, in MtbFighterState st, bool dummy)
		{
			if (_broken || Main.dedServ || slot < 0 || slot >= MaxSlots)
				return false;
			try
			{
				if (!EnsureModel())
					return false;
			}
			catch (Exception e)
			{
				_broken = true;
				Log("the player tags failed and are off until the mod reloads (stand-ins drawn): " + e);
				return false;
			}
			if (float.IsFinite(st.PosX) && float.IsFinite(st.PosY))
				Tags[slot] = new Wanted { On = true, Dummy = dummy, X = st.PosX, Y = st.PosY, FighterKind = st.FighterKind };
			return true;
		}

		public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
		{
			// One layer object for the whole session, re-activated every frame: CssSystem.ModifyInterfaceLayers turns every layer off
			// while the Melee mode menu or the select screen is up (and ResultsSystem on its results screen).
			_layer ??= new LegacyGameInterfaceLayer(LayerName, DrawLayer, InterfaceScaleType.None);
			_layer.Active = true;
			int index = layers.FindIndex(l => l.Name == MagnifierSystem.LayerName);
			if (index < 0) index = layers.FindIndex(l => l.Name == "MeleeTerraria: Percent HUD");
			if (index < 0) index = layers.FindIndex(l => l.Name == "Vanilla: Mouse Text");
			if (index >= 0)
				layers.Insert(index, _layer);
			else
				layers.Add(_layer);
		}

		private static bool DrawLayer()
		{
			try
			{
				bool any = false;
				foreach (Wanted w in Tags)
					any |= w.On;
				if (!any || _broken || _cache == null || Main.gameMenu || Main.hideUI || CssMatchStart.ScreenOpen)
					return true;
				PresentationParameters pp = Main.instance.GraphicsDevice.PresentationParameters;
				int bw = pp.BackBufferWidth > 0 ? pp.BackBufferWidth : Main.screenWidth;
				int bh = pp.BackBufferHeight > 0 ? pp.BackBufferHeight : Main.screenHeight;
				HudView view = HudSystem.View(bw, bh);
				float ppu = PlayerTagMath.PxPerUnit(view.H);
				if (!(ppu >= 1f && ppu <= PlayerTagModel.MaxPxPerUnit))
					return true;
				var area = new Rectangle((int)Math.Round(view.X), (int)Math.Round(view.Y), (int)Math.Round(view.W), (int)Math.Round(view.H));
				// Melee makes the tags in player order (NameTag_Create(0..3)) on one link: a higher port is drawn over a lower one.
				for (int port = 0; port < MaxSlots; port++)
					for (int slot = 0; slot < MaxSlots; slot++)
						if (Tags[slot].On && HudSystem.PortOf(slot) == port)
							DrawTag(slot, Tags[slot], ppu, area);
			}
			catch (Exception e)
			{
				_broken = true;
				Log("the player tags failed and are off until the mod reloads (stand-ins drawn): " + e);
			}
			finally
			{
				Array.Clear(Tags);
			}
			return true;
		}

		/// <summary>One tag. N10 R2: once the fighter's height and the label's picture are in <see cref="_cache"/>, nothing here
		/// allocates (no string, no lookup key built from one).</summary>
		private static void DrawTag(int slot, in Wanted w, float ppu, Rectangle area)
		{
			if (!_cache.TryHeight(w.FighterKind, out float height, out string report))
			{
				if (report != null)
					Log(report);
				return;
			}
			Vector2 world = EngineDriver.UnitsToWorld(w.X, PlayerTagMath.AnchorY(w.Y, height));
			ViewportContract c = ViewportContract.Current;
			double px, py;
			if (ViewportContract.Published && c.Valid)
				c.WorldToScreen(world.X, world.Y, out px, out py);
			else
			{
				Vector2 screen = Vector2.Transform(world - Main.screenPosition, Main.GameViewMatrix.TransformationMatrix);
				px = screen.X;
				py = screen.Y;
			}
			float frame = HudSystem.PlayerTagFrameOfSlot(slot, w.Dummy);
			if (!_cache.TryPicture(frame, ppu, Upload, Drop, out PlayerTagCache<Texture2D>.Picture pic, out report, CssConfig.Get?.MinimalPlayerIndicators == true))
			{
				if (report != null)
					Log(report);
				return;
			}
			if (pic.Image.IsDisposed)
				return;
			// texel for texel (the picture was drawn at this resolution); the part outside the game area is cut off
			if (!PlayerTagMath.Place(px, py, pic.OriginX, pic.OriginY, pic.W, pic.H, area.X, area.Y, area.Width, area.Height,
				    out int dx, out int dy, out int sx, out int sy, out int cw, out int ch))
				return;
			Main.spriteBatch.Draw(pic.Image, new Rectangle(dx, dy, cw, ch), new Rectangle(sx, sy, cw, ch), Color.White);
			if (!_loggedFirst)
			{
				_loggedFirst = true;
				Log($"first tag: slot {slot} (port P{HudSystem.PortOf(slot) + 1}, fighter kind {w.FighterKind}, name tag height {height}), frame {frame}, " +
				    $"{ppu:F2} px per unit, picture {pic.W}x{pic.H}, root at ({px:F1}, {py:F1}) in {area}");
			}
		}
	}
}
