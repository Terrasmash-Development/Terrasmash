// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using MeleeTerraria.Common.Input;

namespace MeleeTerraria.Common.UI.Css
{
	internal sealed class ControllerMappingPanel : IDisposable
	{
		private const int PageSize = 7;
		private readonly List<ControllerSetupDevice> _devices = new();
		private ControllerSetupReader _reader;
		private ControllerMappingWizard _wizard;
		private int _page;
		private bool _wasClick, _wasRightClick;
		private string _status;
		private long _refreshAt;
		private float _pointerX, _pointerY;

		internal bool Open { get; private set; }

		internal bool Step(in ControllersInput input)
		{
			bool click = input.Focus && input.Click && !_wasClick;
			bool rightClick = input.Focus && input.RightClick && !_wasRightClick;
			_wasClick = input.Click;
			_wasRightClick = input.RightClick;
			if (input.Focus)
			{
				_pointerX = input.PointerX;
				_pointerY = input.PointerY;
			}
			if (!Open)
			{
				RefreshDevices();
				if (!click || !On(input, 22, 16, 12f))
					return false;
				Open = true;
				return true;
			}
			if (!input.Focus)
				return true;
			if (rightClick || (click && On(input, 23, -13, 7f)))
			{
				Back();
				return true;
			}
			if (_reader != null)
			{
				if (!_reader.Read())
				{
					EndCapture("Controller disconnected.");
					_refreshAt = 0;
					RefreshDevices();
					return true;
				}
				if (_wizard == null)
				{
					if (click && On(input, 0, -5, 7f))
						_wizard = new ControllerMappingWizard(_reader.State, _reader.Device.MayflashGameCube);
					return true;
				}
				if (click && !_wizard.Release && ControllerProfile.Optional(_wizard.Step) && On(input, 0, -13, 7f))
					_wizard.Skip();
				else
					_wizard.Observe(_reader.State);
				if (_wizard.Complete)
				{
					try
					{
						ControllerProfiles.Active.Save(_reader.Device.Model, _wizard.Profile);
						EndCapture("Mapping saved.");
					}
					catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or InvalidOperationException)
					{
						EndCapture("Could not save the mapping. Previous mappings are still active.");
					}
					_refreshAt = 0;
				}
				return true;
			}
			RefreshDevices();
			if (!click)
				return true;
			if (On(input, -22, -13, 8f))
				_page = Math.Max(0, _page - 1);
			if (On(input, 0, -13, 7f) && (_page + 1) * PageSize < _devices.Count)
				_page++;
			for (int row = 0; row < PageSize && _page * PageSize + row < _devices.Count; row++)
				if (On(input, 0, RowY(row), 27f, 1.4f))
				{
					ControllerSetupDevice device = _devices[_page * PageSize + row];
					_reader = new ControllerSetupReader(device, () => MeleeGamepads.DeviceAt(device.Id));
					_status = null;
					break;
				}
			return true;
		}

		internal bool Back()
		{
			if (!Open)
				return false;
			if (_reader != null)
				EndCapture(null);
			else
			{
				Open = false;
				_status = null;
			}
			return true;
		}

		public void Dispose()
		{
			EndCapture(null);
			Open = _wasClick = _wasRightClick = false;
			_refreshAt = 0;
			_page = 0;
		}

		private void EndCapture(string status)
		{
			_reader?.Dispose();
			_reader = null;
			_wizard = null;
			_status = status;
		}

		private void RefreshDevices()
		{
			long now = Environment.TickCount64;
			if (now < _refreshAt)
				return;
			_refreshAt = now + 250;
			_devices.Clear();
			try
			{
				ControllerSetupDevice.ListSdl(_devices);
			}
			catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
			{
				_status ??= "SDL controller setup is unavailable.";
			}
			for (int i = 0; i < MeleeGamepads.PrimaryPads; i++)
			{
				if (MeleeGamepads.RouteOf(i) != GamepadRoute.XInput)
					continue;
				string model = ControllerSetupDevice.XInputModel(i);
				if (model != null)
					_devices.Add(new ControllerSetupDevice(i, model, $"XInput controller {i + 1}", false, true, MeleeGamepads.DeviceAt(i)));
			}
			_devices.Sort(static (a, b) => b.NeedsMapping.CompareTo(a.NeedsMapping));
			_page = Math.Min(_page, Math.Max(0, (_devices.Count - 1) / PageSize));
		}

		internal void Draw(ICssCanvas canvas, CssView view)
		{
			var v = new ControllersView(view);
			canvas.Clip(view.X, view.Y, view.Width, view.Height);
			if (!Open)
			{
				Button("Configure controllers", 22, 16, 24);
				int unseen = _devices.FindIndex(static device => device.NeedsMapping);
				if (unseen >= 0)
					Text(_devices[unseen].Name + " needs setup", 20f, 13.2f, 0.9f, CssColor.White, 27f);
				if (WinUsbGameCubeSource.Notice is string adapter)
					Text(adapter, 0, -15.3f, 1f, CssColor.White);
			}
			else
			{
				// the whole view: the screen underneath (its controls line, P1's hand, which does not move while this is open) is covered
				canvas.Gradient(view.X, view.Y, view.Width, view.Height, new CssColor(8, 12, 34), new CssColor(24, 30, 74));
				Text("Configure controllers", 0, 12, 1.6f, CssColor.White);
				if (_reader == null)
				{
					if (_devices.Count == 0)
						Text("Connect a controller to configure it.", 0, 1, 1.15f, CssColor.White);
					for (int row = 0; row < PageSize && _page * PageSize + row < _devices.Count; row++)
					{
						var device = _devices[_page * PageSize + row];
						string action = device.NeedsMapping ? "Set up" : "Remap";
						Button($"{device.Name}  ·  {action}", 0, RowY(row), 54);
					}
					if (_page > 0)
						Button("Previous", -22, -13, 16);
					if ((_page + 1) * PageSize < _devices.Count)
						Button("Next", 0, -13, 14);
				}
				else
				{
					Text(_reader.Device.Name, 0, 7, 1.3f, CssColor.White);
					if (_wizard == null)
					{
						Text("Release all buttons and leave both sticks centered.", 0, 1, 1.1f, CssColor.White);
						Button("Begin", 0, -5, 14);
					}
					else
					{
						string prompt = _wizard.Release ? "Release the control" : _wizard.Prompt;
						Text(prompt, 0, 1, 1.35f, CssColor.White);
						if (!_wizard.Release && ControllerProfile.Optional(_wizard.Step))
							Button("Skip", 0, -13, 14);
					}
				}
				if (_status != null)
					Text(_status, 0, -10.35f, 1f, CssColor.White);   // between the seventh row (down to -10.2) and the buttons (from -11.6)
				Button(_reader == null ? "Back / Esc" : "Cancel / Esc", 23, -13, 14);
				// the mouse's hand, last: Terraria's cursor is off on this screen
				var (hx, hy) = v.ToScreen(_pointerX, _pointerY);
				MenuHandPicture.Draw(canvas, hx, hy, v.Scale * ControllersLayout.CssToMenu * CssGeometry.DepthScale(CssGeometry.HandZ));
			}
			canvas.Unclip();

			// a long device name is made smaller until it fits
			void Text(string label, float x, float y, float size, CssColor color, float maxWidth = 52f)
			{
				var (px, py) = v.ToScreen(x, y);
				float line = Math.Max(10f, v.Scale * size), wide = canvas.TextWidth(label, line);
				if (wide > v.Scale * maxWidth)
					line *= v.Scale * maxWidth / wide;
				CssPrompt.Text(canvas, label, px, py, line, color, 0.5f, true, v.Scale * maxWidth);
			}
			void Button(string label, float x, float y, float width)
			{
				var (px, py, pw, ph) = v.ToScreen(new CssBox(x - width * 0.5f, x + width * 0.5f, y + 1.25f, y - 1.25f));
				canvas.Rect(px, py, pw, ph, new CssColor(47, 57, 100));
				Text(label, x, y + 0.55f, 1.05f, CssColor.White, width - 1f);   // centred in its button
			}
		}

		private static float RowY(int row) => 8f - row * 2.8f;
		private static bool On(in ControllersInput input, float x, float y, float halfWidth, float halfHeight = 1.6f)
			=> Math.Abs(input.PointerX - x) <= halfWidth && Math.Abs(input.PointerY - y) <= halfHeight;
	}
}
