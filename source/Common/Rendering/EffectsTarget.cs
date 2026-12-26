// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.Rendering
{
	/// <summary>
	/// One layer's effects render target through its life (pure; tools/damage EffectsTargetTests): created at the size
	/// EffectsTargetSize asks for, made smaller when nothing has needed its size for a while, released when nothing is drawn
	/// in it (the menu, a minimized window, no effects on screen) and, when the video memory does not give one, asked again
	/// smaller: the effects come out coarser, and go on. Times are milliseconds of any steady clock.
	/// </summary>
	public sealed class EffectsTarget<T> where T : class, IDisposable
	{
		/// <summary>Not drawn in for this long: released.</summary>
		public const long IdleMs = 4000;
		/// <summary>
		/// Bigger than anything drawn in it needed for this long: made again at the size that was needed. Not at once, or a big hit
		/// among small ones would make a target of tens of MiB every time.
		/// </summary>
		public const long ShrinkMs = 2000;
		/// <summary>After a refused allocation, how long the smaller limit holds before the full size is tried again.</summary>
		public const long RetryMs = 30000;
		/// <summary>The smallest limit tried. Refused too: this layer is not drawn until <see cref="RetryMs"/> later.</summary>
		public const int MinLimit = 256;

		private readonly Func<T, bool> _lost;
		private long _usedAt, _windowAt, _refusedAt;
		private int _peakW, _peakH, _limit;
		private string _refusal;

		/// <param name="lost">The target was disposed by somebody else (its graphics device went away).</param>
		public EffectsTarget(Func<T, bool> lost) => _lost = lost;

		public T Rt { get; private set; }
		public int Width { get; private set; }
		public int Height { get; private set; }

		/// <summary>Why the last allocation was refused, once: read it and it is gone.</summary>
		public string TakeRefusal()
		{
			string s = _refusal;
			_refusal = null;
			return s;
		}

		/// <summary>
		/// A target for a box of half size hw x hh at <paramref name="density"/>, times <paramref name="scale"/> (EffectsTargetSize.Fit).
		/// False: no memory for even a small one; nothing of this layer is drawn now.
		/// </summary>
		public bool Prepare<TDevice>(TDevice device, float hw, float hh, float density, int max, long now, Func<TDevice, int, int, T> make, out float scale)
		{
			if (_limit > 0 && now - _refusedAt >= RetryMs)
				_limit = 0;
			int limit = _limit > 0 ? Math.Min(_limit, max) : max;
			scale = 1f;
			while (limit >= MinLimit)
			{
				int w, h;
				(w, h, scale) = EffectsTargetSize.Fit(hw, hh, density, limit);
				if (Suits(w, h, now))
				{
					_usedAt = now;
					return true;
				}
				int rw = EffectsTargetSize.Allocate(Math.Max(w, _peakW), limit), rh = EffectsTargetSize.Allocate(Math.Max(h, _peakH), limit);
				Release();
				try
				{
					Rt = make(device, rw, rh);
					(Width, Height, _peakW, _peakH, _windowAt, _usedAt) = (rw, rh, w, h, now, now);
					return true;
				}
				catch (Exception e)
				{
					_refusal = $"{rw}x{rh}: {e.Message}";
					limit = Math.Max(rw, rh) / 2;
					_limit = Math.Max(1, limit);
					_refusedAt = now;
				}
			}
			return false;
		}

		/// <summary>The target there is holds w x h, and is not much bigger than what has been needed lately.</summary>
		private bool Suits(int w, int h, long now)
		{
			if (Rt == null || _lost(Rt) || Width < w || Height < h)
			{
				_peakW = _peakH = 0;   // the size of now, not of what it held before
				return false;
			}
			_peakW = Math.Max(_peakW, w);
			_peakH = Math.Max(_peakH, h);
			if (now - _windowAt < ShrinkMs)
				return true;
			int pw = EffectsTargetSize.Allocate(_peakW, Width), ph = EffectsTargetSize.Allocate(_peakH, Height);
			if ((long)pw * ph * 4 < (long)Width * Height * 3)
				return false;
			(_peakW, _peakH, _windowAt) = (w, h, now);
			return true;
		}

		/// <summary>Called every tick, drawn or not: a target nothing uses any more is given back.</summary>
		public void ReleaseIdle(long now)
		{
			if (Rt != null && now - _usedAt >= IdleMs)
				Release();
		}

		public void Release()
		{
			Rt?.Dispose();
			Rt = null;
			Width = Height = _peakW = _peakH = 0;
		}
	}
}
