// SPDX-License-Identifier: GPL-3.0-or-later
namespace MeleeTerraria.Common.Rendering
{
	/// <summary>
	/// Near-view draw order for classified item meshes. The body and unclassified meshes stay on the view's rig.
	/// Classified meshes are omitted from that pass and drawn once afterwards with UnlitTint 1 and the Melee fixed rig,
	/// still inside the same DrawView, camera, render target and depth buffer. SaveDevice runs before any draw.
	/// One finally calls RestoreDevice exactly once, including a throw in the body or in an unclassified near draw,
	/// and including lights off or no classified mesh. Far items are not a second pass: their only DrawView uses the Melee rig.
	/// UnlitTint multiplies the mesh diffuse. It does not replace author albedo and it does not redraw additive layers twice.
	/// </summary>
	public interface IEmissiveFrame
	{
		int NearCount { get; }
		bool LightsOn { get; }
		bool NearIsEmissive(int index);
		void DrawBody(bool translucent);
		void DrawNear(int index, bool translucent);
		void SetUnlitTint(float r, float g, float b);
		void SaveDevice();
		void ApplyMeleeFixedRig();
		void RestoreDevice();
	}

	public static class EmissiveDrawPlan
	{
		public static void Draw(IEmissiveFrame frame)
		{
			// SaveDevice only reads. If it throws, no draw in this method has run, so there is nothing to restore.
			frame.SaveDevice();
			try
			{
				bool boost = frame.LightsOn;
				int n = frame.NearCount;
				frame.DrawBody(false);
				for (int i = 0; i < n; i++)
				{
					if (!boost || !frame.NearIsEmissive(i))
						frame.DrawNear(i, false);
				}
				frame.DrawBody(true);
				for (int i = 0; i < n; i++)
				{
					if (!boost || !frame.NearIsEmissive(i))
						frame.DrawNear(i, true);
				}
				if (!boost)
					return;
				bool any = false;
				for (int i = 0; i < n; i++)
				{
					if (frame.NearIsEmissive(i)) { any = true; break; }
				}
				if (!any)
					return;
				frame.SetUnlitTint(1f, 1f, 1f);
				frame.ApplyMeleeFixedRig();
				for (int i = 0; i < n; i++)
				{
					if (frame.NearIsEmissive(i))
						frame.DrawNear(i, false);
				}
				for (int i = 0; i < n; i++)
				{
					if (frame.NearIsEmissive(i))
						frame.DrawNear(i, true);
				}
			}
			finally
			{
				frame.RestoreDevice();
			}
		}
	}
}
