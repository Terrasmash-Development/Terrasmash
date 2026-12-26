// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.Camera
{
	/// <summary>Bounds in world pixels. Never count the empty local slot or a phantom.</summary>
	public struct TerrarianFraming
	{
		private double _left, _right, _top, _bottom, _px, _py;
		private bool _any, _player;

		public void Add(double x, double y, double width, double height, bool player = false)
		{
			if (!double.IsFinite(x) || !double.IsFinite(y) || !(width > 0) || !(height > 0)) return;
			if (player) { _px = x + width / 2; _py = y + height / 2; _player = true; }
			_left = _any ? Math.Min(x, _left) : x;
			_top = _any ? Math.Min(y, _top) : y;
			_right = _any ? Math.Max(x + width, _right) : x + width;
			_bottom = _any ? Math.Max(y + height, _bottom) : y + height;
			_any = true;
		}

		public CameraFrame Fit(CameraFrame f, in CameraRig.Inputs input)
		{
			if (!_any || !f.Active) return f;
			var v = input.View;
			double fit = Math.Min(v.Width / (_right - _left + 200), v.Height / (_bottom - _top + 160));
			double zoom = CameraRig.ClampZoom(Math.Min(f.Zoom, fit), input.MinZoom);
			f.CenterX = (_left + _right) / 2;
			f.CenterY = (_top + _bottom) / 2 - 12;
			// At the minimum zoom keep the playable Terraria body within reach of the mouse.
			if (_player)
			{
				double dx = Math.Max(0, v.Width / (2 * zoom) - 64);
				double dy = Math.Max(0, v.Height / (2 * zoom) - 64);
				f.CenterX = Math.Clamp(f.CenterX, _px - dx, _px + dx);
				f.CenterY = Math.Clamp(f.CenterY, _py - dy, _py + dy);
			}
			f.ZoomFitted |= zoom < f.Zoom;
			return CameraRig.WithZoom(f, zoom, input.ScreenWidth, input.ScreenHeight, v);
		}
	}
}
