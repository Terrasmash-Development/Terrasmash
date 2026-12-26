// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using Terraria;
using Terraria.GameInput;
using Terraria.ModLoader;
using Terraria.UI;
using MeleeTerraria.Common.Players;

namespace MeleeTerraria.Common.Input
{
	/// <summary>
	/// Always-on, throttled "[cursor]" diagnostic (2026-10-23). The user: when the player switches to the Terrarian and plays with a controller, a second cursor
	/// mark stays frozen where the mouse was; the cause is not proven (INVESTIGACION_SOL_DOBLE_CURSOR_20261023: vanilla's Main.DrawCursor can draw two marks,
	/// Cursors[17] at Main.mouseX / Y and Cursors[13] at the smart pointer, when Smart Cursor is on with a controller). This only reads: a tiny interface layer
	/// is inserted just before "Vanilla: Cursor", so it sees the state the cursor is drawn with, and <see cref="CursorDiagPolicy"/> decides when a line is due
	/// (only while the local player is the Terrarian and the last input is a controller). Nothing about the cursor, the mouse or Smart Cursor is changed.
	/// No per-frame allocation: one cached layer and delegate, one reused snapshot, no strings until a line is written.
	/// </summary>
	public class CursorDiagSystem : ModSystem
	{
		private const string CursorLayer = "Vanilla: Cursor";
		private static readonly CursorDiagPolicy Policy = new();
		private static readonly Stopwatch Clock = Stopwatch.StartNew();
		private static CursorSnapshot _snap;
		private static LegacyGameInterfaceLayer _layer;
		private static string[] _modeNames;
		private static Mod _mod;
		private static bool _failed;

		public override void Load()
		{
			if (Main.dedServ)
				return;
			_mod = Mod;
			_modeNames = Enum.GetNames(typeof(InputMode));
			_layer = new LegacyGameInterfaceLayer("MeleeTerraria: Cursor diagnostics", Sample, InterfaceScaleType.UI);
			_failed = false;
		}

		public override void Unload()
		{
			_layer = null;
			_modeNames = null;
			_mod = null;
			Policy.Reset();
		}

		public override void OnWorldUnload() => Policy.Reset();

		public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
		{
			if (_layer == null || _failed || Main.gameMenu)
				return;
			for (int i = 0; i < layers.Count; i++)
				if (layers[i].Name == CursorLayer)
				{
					layers.Insert(i, _layer);
					return;
				}
		}

		private static bool Sample()
		{
			try
			{
				Player p = Main.LocalPlayer;
				if (p == null || !p.active)
					return true;
				_snap.Terrarian = p.TryGetModPlayer(out MeleePlayer mp) && mp.TerrarianSelected;
				_snap.UsingGamepad = PlayerInput.UsingGamepad;
				_snap.UsingGamepadUI = PlayerInput.UsingGamepadUI;
				int mode = (int)PlayerInput.CurrentInputMode;
				_snap.Mode = _modeNames != null && mode >= 0 && mode < _modeNames.Length ? _modeNames[mode] : "mode#" + mode;
				_snap.SmartCursorUsed = Main.SmartCursorIsUsed;
				_snap.SmartWantMouse = Main.SmartCursorWanted_Mouse;
				_snap.SmartWantPad = Main.SmartCursorWanted_GamePad;
				_snap.ShowGamepadCursor = PlayerInput.SettingsForUI.ShowGamepadCursor;
				_snap.MouseX = Main.mouseX;
				_snap.MouseY = Main.mouseY;
				_snap.InputMouseX = PlayerInput.MouseX;
				_snap.InputMouseY = PlayerInput.MouseY;
				_snap.RawMouseX = PlayerInput.MouseInfo.X;
				_snap.RawMouseY = PlayerInput.MouseInfo.Y;
				var smart = PlayerInput.smartSelectPointer.GetPointerPosition();
				_snap.SmartX = smart.X;
				_snap.SmartY = smart.Y;
				_snap.Zoom = Main.GameZoomTarget;
				_snap.UiScale = Main.UIScale;
				_snap.ScreenW = Main.screenWidth;
				_snap.ScreenH = Main.screenHeight;
				_snap.Inventory = Main.playerInventory;
				_snap.FancyUi = Main.inFancyUI;
				_snap.OptionsWindow = Main.ingameOptionsWindow;
				CursorDiagPolicy.Reason reason = Policy.Step(in _snap, Clock.ElapsedMilliseconds);
				if (reason != CursorDiagPolicy.Reason.None)
					_mod?.Logger.Info(CursorDiagFormat.Line(in _snap, reason, Main.GameUpdateCount));
			}
			catch (Exception ex)
			{
				_failed = true;
				_mod?.Logger.Warn("[cursor] the cursor diagnostic failed and is off for this session: " + ex.Message);
			}
			return true;
		}
	}
}
