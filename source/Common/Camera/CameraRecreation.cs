// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.Camera
{
	/// <summary>Preserves the drawn view across an engine re-creation near the same feet. Ordinary camera steps pass through.</summary>
	public sealed class CameraRecreation
	{
		public const int Ticks = 20;
		public const double MaxResyncDistance = 64.0;
		private CameraFrame _last;
		private double _feetX, _feetY;
		private int _spawn = -1, _left;
		private uint _tick;

		public void Reset() { _last = default; _spawn = -1; _left = 0; }

		public CameraFrame Update(CameraFrame f, in CameraRig.Inputs i, uint tick, bool resync = false, uint localMask = 0)
		{
			if (!f.Active || f.Source != CameraSource.Melee || !i.Snapshot.Valid)
			{
				Reset();
				return f;
			}
			bool recreated = _last.Active && _spawn != i.Snapshot.Spawn;
			if (recreated)
			{
				double dx = i.FeetX - _feetX, dy = i.FeetY - _feetY;
				// A real teleport must acquire its destination immediately. Terrain resyncs keep the local view.
				if (resync && double.IsFinite(dx) && double.IsFinite(dy) && dx * dx + dy * dy <= MaxResyncDistance * MaxResyncDistance)
				{
					_last.CenterX += dx; _last.CenterY += dy;
					_left = Ticks;
					_tick = tick;
				}
				else _left = 0;
			}
			if (_left > 0)
			{
				double x = _last.CenterX, y = _last.CenterY, z = _last.Zoom;
				while (_tick != tick && _left > 0)
				{
					_tick++; _left--;
					x += (f.CenterX - x) * CameraRig.ZoomEase.Rate;
					y += (f.CenterY - y) * CameraRig.ZoomEase.Rate;
					z += (f.Zoom - z) * CameraRig.ZoomEase.Rate;
				}
				if (_left > 0)
				{
					f.CenterX = x; f.CenterY = y;
					var subjects = i.Snapshot;
					subjects.State.OnscreenMask |= localMask;
					double fit = CameraRig.FitZoom(subjects, x, y, i.View, i.Visible, i.Bodies, i.MinZoom, out bool bossLeft, out bool overflow);
					f.BossLeftOut = bossLeft;
					f.PlayerOverflow = overflow;
					if (fit < z) { z = fit; f.ZoomFitted = true; }
					f = CameraRig.WithZoom(f, z, i.ScreenWidth, i.ScreenHeight, i.View);
				}
			}
			_last = f; _feetX = i.FeetX; _feetY = i.FeetY;
			_spawn = i.Snapshot.Spawn;
			return f;
		}
	}
}
