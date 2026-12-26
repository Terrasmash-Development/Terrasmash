// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent.UI.Elements;
using Terraria.ModLoader;
using Terraria.UI;
using MeleeTerraria.Common.Configs;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Fighters;
using MeleeTerraria.Common.Players;

namespace MeleeTerraria.Common.UI
{
	/// <summary>
	/// The character select panel (default key Y, rebindable): the 26 fighters of the native engine (MeleeRoster), in Melee's order.
	/// Picking one saves it with the player (MeleePlayer.EngineFighter) and asks EngineDriver for it: the fighter is
	/// created again where the player stands, with its 3D model (the same creation the lab's MELEE_FIGHTER uses).
	/// With the native engine off only the C# Mario plays, and the panel says so. docs/FIGHTERS_3D.md section 11.
	/// </summary>
	public class CharacterSelectState : UIState
	{
		private const int Columns = 4;
		private const float ButtonW = 158f, ButtonH = 38f, Gap = 6f, Pad = 14f, TopRows = 58f;

		private static readonly Color ButtonColor = new(63, 82, 151), PickedColor = new(170, 120, 40);

		private UIPanel _root;
		private UIText _status;
		private readonly List<(UIPanel Button, string Name)> _buttons = new();

		public override void OnInitialize()
		{
			int rows = (MeleeRoster.All.Length + 1 + Columns - 1) / Columns;
			_root = new UIPanel();
			_root.Width.Set(Pad * 2 + Columns * ButtonW + (Columns - 1) * Gap, 0f);
			_root.Height.Set(TopRows + rows * (ButtonH + Gap) + 104f, 0f);
			_root.HAlign = 0.5f;
			_root.VAlign = 0.5f;
			_root.BackgroundColor = new Color(33, 43, 79) * 0.95f;
			Append(_root);

			var title = new UIText("Select your fighter", 1.1f, large: true);
			title.HAlign = 0.5f;
			title.Top.Set(10f, 0f);
			_root.Append(title);

			for (int i = 0; i < MeleeRoster.All.Length; i++)
			{
				MeleeRoster.Entry entry = MeleeRoster.All[i];
				var button = new UIPanel();
				button.Width.Set(ButtonW, 0f);
				button.Height.Set(ButtonH, 0f);
				button.Left.Set(i % Columns * (ButtonW + Gap), 0f);
				button.Top.Set(TopRows + i / Columns * (ButtonH + Gap), 0f);
				button.BackgroundColor = ButtonColor;
				button.OnLeftClick += (evt, element) => Pick(entry);

				var label = new UIText(entry.Display, 0.85f);
				label.HAlign = 0.5f;
				label.VAlign = 0.5f;
				button.Append(label);

				_root.Append(button);
				_buttons.Add((button, entry.Name));
			}

			int terrarianIndex = MeleeRoster.All.Length;
			var terrarian = new UIPanel();
			terrarian.Width.Set(ButtonW, 0f);
			terrarian.Height.Set(ButtonH, 0f);
			terrarian.Left.Set(terrarianIndex % Columns * (ButtonW + Gap), 0f);
			terrarian.Top.Set(TopRows + terrarianIndex / Columns * (ButtonH + Gap), 0f);
			terrarian.BackgroundColor = ButtonColor;
			terrarian.OnLeftClick += (evt, element) => SelectTerrarian();
			var terrarianLabel = new UIText("The Terrarian", 0.85f);
			terrarianLabel.Left.Set(30f, 0f);
			terrarianLabel.VAlign = 0.5f;
			terrarian.Append(new TerrarianHead());
			terrarian.Append(terrarianLabel);
			_root.Append(terrarian);
			_buttons.Add((terrarian, "TERRARIAN"));

			_status = new UIText("", 0.8f);
			_status.HAlign = 0.5f;
			_status.Top.Set(-78f, 1f);
			_root.Append(_status);

			var close = new UIPanel();
			close.Width.Set(120f, 0f);
			close.Height.Set(34f, 0f);
			close.HAlign = 0.5f;
			close.Top.Set(-40f, 1f);
			close.BackgroundColor = new Color(90, 40, 40);
			close.OnLeftClick += (evt, element) => Systems.CharacterSelectSystem.Close();
			var closeText = new UIText("Close");
			closeText.HAlign = 0.5f;
			closeText.VAlign = 0.5f;
			close.Append(closeText);
			_root.Append(close);
		}

		public override void OnActivate() => Refresh();

		public override void Update(GameTime gameTime)
		{
			base.Update(gameTime);
			if (_root?.ContainsPoint(Main.MouseScreen) == true)
				Main.LocalPlayer.mouseInterface = true;
		}

		/// <summary>Highlights the current pick and says what will play it.</summary>
		private void Refresh()
		{
			if (_status == null || Main.gameMenu)
				return;
			var mp = Main.LocalPlayer.GetModPlayer<MeleePlayer>();
			string current = mp.TerrarianSelected ? "TERRARIAN" : mp.EngineFighter;
			foreach (var (button, name) in _buttons)
				button.BackgroundColor = name == current ? PickedColor : ButtonColor;
			_status.SetText(!EngineDriver.FightersPlayHere ? Players.TerrarianVisit.MultiplayerNotice
				: mp.TerrarianSelected ? "The Terrarian: Terraria controls, items and inventory"
				: !EngineConfig.Enabled
				? "Melee engine is OFF (Engine Config > Use Melee Engine): only Mario plays, as the Terraria player"
				: $"Melee engine is ON: {MeleeRoster.ByName(current).Display}, in 3D");
		}

		private void Pick(MeleeRoster.Entry entry)
		{
			if (Common.Modes.MatchEnvironmentSystem.LocalMatchWanted(out _) || !EngineDriver.FightersPlayHere)
				return;
			if (Main.LocalPlayer.GetModPlayer<MeleePlayer>().PickWaits) // fp-button
			{
				_status.SetText("The Terrarian is held (down, Shimmer or tongue): pick the fighter again once free");
				return;
			}
			Select(entry);
			Systems.CharacterSelectSystem.Close();
		}

		/// <summary>
		/// The panel's pick (also used by the lab's MELEE_LAB_PICKS, CharacterSelectSystem): saved with the player and
		/// handed to the engine, which creates that fighter where the player stands on its next tick.
		/// </summary>
		public static void Select(MeleeRoster.Entry entry)
		{
			var mp = Main.LocalPlayer.GetModPlayer<MeleePlayer>();
			mp.SelectMeleeFighter(entry);
			string note = !EngineConfig.Enabled
				? " (the Melee engine is off: Engine Config > Use Melee Engine)"
				: EngineDriver.LabCharKind.HasValue ? " (the lab's MELEE_FIGHTER overrides the pick)" : "";
			ModContent.GetInstance<MeleeTerraria>()?.Logger.Info($"[select] fighter picked: {entry.Name} (character kind {entry.Css}){note}");
		}

		public static void SelectTerrarian()
		{
			if (!Main.LocalPlayer.GetModPlayer<MeleePlayer>().SelectTerrarian())
				return;
			Systems.CharacterSelectSystem.Close();
			ModContent.GetInstance<MeleeTerraria>()?.Logger.Info("[select] fighter picked: The Terrarian");
		}

		private sealed class TerrarianHead : UIElement
		{
			private Player _preview;

			public TerrarianHead()
			{
				Width.Set(28f, 0f);
				Height.Set(28f, 0f);
				VAlign = 0.5f;
				IgnoresMouseInteraction = true;
			}

			protected override void DrawSelf(SpriteBatch spriteBatch)
			{
				var box = GetDimensions();
				// Copy only appearance; never clone or change the live player's mod state.
				_preview ??= new Player();
				_preview.CopyVisuals(Main.LocalPlayer);
				_preview.head = -1;
				Main.PlayerRenderer.DrawPlayerHead(Main.Camera, _preview, new Vector2(box.X + 14f, box.Y + 14f));
			}
		}
	}
}
