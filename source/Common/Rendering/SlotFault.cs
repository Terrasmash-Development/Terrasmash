// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Microsoft.Xna.Framework.Graphics;

namespace MeleeTerraria.Common.Rendering
{
	/// <summary>
	/// g23: one slot's model threw. That slot waits (30 frames, then twice as long, capped at 240) and the others keep
	/// drawing. A dead device is not this path. Terraria-free: FighterRenderer calls it, and the kbcopy host mutates it.
	/// </summary>
	public static class SlotFault
	{
		public const int FaultFirst = 30, FaultMax = 240;

		public struct Fault
		{
			public long Until;
			public int Wait;
			public string Model;
		}

		/// <summary>True while this slot must not enter RenderFighter. A bad index is not a back-off (the caller draws nothing).</summary>
		public static bool InBackoff(Fault[] _fault, int slot, long frame)
		{
			if (_fault == null || (uint)slot >= (uint)_fault.Length) return false;
			return _fault[slot].Until > frame;
		}

		public static void Clear(Fault[] _fault, int slot)
		{
			_fault[slot].Until = 0;
			_fault[slot].Wait = 0;
			_fault[slot].Model = null;
		}

		/// <summary>
		/// The slot's model threw and the device is alive. Arms the back-off and builds the warn key (drawfail{slot}:{model}).
		/// Does not set _failed: the other slots keep drawing. FighterRenderer logs the key once and holds the real image.
		/// </summary>
		public static void Arm(Fault[] _fault, int slot, long _frame, ref string _drawingModel, ref bool _failed, Exception e, out string warnKey, out string warnMessage)
		{
			// _failed stays false here. The kbcopy mutant assigns it on the HoldSlot line: that one slot then stops the others.
			_ = _failed;
			int wait = _fault[slot].Wait <= 0 ? FaultFirst : Math.Min(_fault[slot].Wait * 2, FaultMax);
			_fault[slot].Wait = wait;
			_fault[slot].Until = _frame + wait;
			string model = string.IsNullOrEmpty(_drawingModel) ? "slot " + slot : _drawingModel;
			_fault[slot].Model = model;
			warnKey = null;
			warnMessage = null;
			WarnOnce("drawfail" + slot + ":" + model, $"slot {slot} ({model}) failed to draw ({e.GetType().Name}: {e.Message}); keeps its last view or the fallback, retried after {wait} frames", ref warnKey, ref warnMessage);
			HoldSlot(slot); // this slot only; the others keep drawing
		}

		/// <summary>The device cannot draw again until the mod reloads. Anything else, including an ordinary
		/// InvalidOperationException, is a slot fault. Walks InnerException. deviceDisposed is GraphicsDevice.IsDisposed.</summary>
		public static bool DeviceDead(Exception e, bool deviceDisposed)
		{
			for (Exception x = e; x != null; x = x.InnerException)
			{
				if (x is DeviceLostException || x is DeviceNotResetException) return true;
				if (x is ObjectDisposedException && deviceDisposed) return true;
				string name = x.GetType().Name;
				if (name.Contains("DeviceLost") || name.Contains("DeviceRemoved") || name.Contains("DeviceNotReset")) return true;
				string m = x.Message ?? "";
				if (m.IndexOf("DXGI_ERROR_DEVICE_REMOVED", StringComparison.OrdinalIgnoreCase) >= 0
				    || m.IndexOf("DXGI_ERROR_DEVICE_RESET", StringComparison.OrdinalIgnoreCase) >= 0
				    || m.IndexOf("DXGI_ERROR_DEVICE_HUNG", StringComparison.OrdinalIgnoreCase) >= 0
				    || m.IndexOf("device was removed", StringComparison.OrdinalIgnoreCase) >= 0
				    || m.IndexOf("device removed", StringComparison.OrdinalIgnoreCase) >= 0
				    || m.IndexOf("device lost", StringComparison.OrdinalIgnoreCase) >= 0)
					return true;
			}
			return false;
		}

		// The key FighterRenderer.WarnOnce logs. A second failure of the same slot and model repeats it, so the log stays one line.
		private static void WarnOnce(string key, string message, ref string warnKey, ref string warnMessage)
		{
			warnKey = key;
			warnMessage = message;
		}

		// Anchor for the negative control. FighterRenderer.HoldSlot keeps the image; this call is what the mutant prefixes with _failed = true.
		private static void HoldSlot(int slot)
		{
			_ = slot;
		}
	}
}
