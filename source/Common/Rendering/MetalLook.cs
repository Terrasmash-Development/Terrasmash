// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Microsoft.Xna.Framework;
using MeleeTerraria.Common.Engine;

namespace MeleeTerraria.Common.Rendering
{
	/// <summary>
	/// g23: a metal fighter (MTB_PH_METAL). Melee hides mesh group 0 and shows group 2. The metal DObjs are not in
	/// Pl??Nr.dat (model_index -1; they come from ft_data-&gt;x5C), so this renderer cannot draw that material. It keeps the
	/// last non-metal meshes and the caller tints them. A metal frame is never remembered, and an empty frame cannot
	/// wipe the memory. Terraria-free (the game project and the kbcopy host both compile it).
	/// </summary>
	public static class MetalLook
	{
		/// <summary>MTB_PH_METAL, the same bit as KirbyCopyModels.PoseMetal.</summary>
		public const uint Flag = KirbyCopyModels.PoseMetal;

		/// <summary>Cool silver gray. Chosen here: the metal material is not in the .mtbm. [inferred]</summary>
		public static readonly Vector3 Tint = new(0.72f, 0.76f, 0.82f);

		/// <summary>Last non-metal mesh set of one body, per slot. A different body (a costume change) does not match.</summary>
		public sealed class Memory
		{
			public const int Slots = 4;
			private readonly bool[][] _vis = new bool[Slots][];
			private readonly MtbmModel[] _body = new MtbmModel[Slots];

			/// <summary>Stores vis when it shows a mesh. An empty frame is ignored, so it cannot become the next metal body.</summary>
			public void Remember(int slot, MtbmModel body, bool[] vis)
			{
				if ((uint)slot >= Slots || body == null || vis == null) return;
				int n = body.Meshes.Length, shown = 0;
				for (int i = 0; i < n && i < vis.Length; i++)
					if (vis[i]) shown++;
				if (shown == 0) return;
				bool[] m = _vis[slot];
				if (m == null || m.Length != n) _vis[slot] = m = new bool[n];
				Array.Clear(m, 0, n);
				Array.Copy(vis, m, Math.Min(n, vis.Length));
				_body[slot] = body;
			}

			/// <summary>Writes the remembered meshes into vis (cleared first). False when this slot has none for this body.</summary>
			public bool Restore(int slot, MtbmModel body, bool[] vis)
			{
				if ((uint)slot >= Slots || body == null || vis == null || !ReferenceEquals(_body[slot], body) || _vis[slot] == null) return false;
				int n = Math.Min(body.Meshes.Length, vis.Length);
				Array.Clear(vis, 0, n);
				Array.Copy(_vis[slot], vis, n);
				for (int i = 0; i < n; i++)
					if (vis[i]) return true;
				return false;
			}

			public void Clear()
			{
				Array.Clear(_vis, 0, Slots);
				Array.Clear(_body, 0, Slots);
			}
		}

		/// <summary>True when this frame should be tinted. A non-metal frame with meshes is remembered and returns false.
		/// A metal frame that already has meshes returns true and is not remembered. A metal frame with nothing visible
		/// restores the last non-metal meshes into vis.</summary>
		public static bool Apply(Memory mem, int slot, MtbmModel body, uint drawFlags, bool[] vis)
		{
			bool metal = (drawFlags & Flag) != 0;
			int shown = Shown(body, vis);
			if (!metal)
			{
				if (shown > 0 && mem != null) mem.Remember(slot, body, vis);
				return false;
			}
			if (shown > 0) return true;
			if (mem == null) return false;
			return mem.Restore(slot, body, vis);
		}

		/// <summary>Cold start: metal before any normal frame was remembered. Marks every non-metal, non-inserted DObj's
		/// mesh, even the ones Melee hid (group 0). METAL DObjs stay skipped (model_index -1, not in the body file).
		/// Returns how many meshes were newly marked. Group 1 (low poly) is not distinguishable from group 0 here, so a
		/// cold start can draw both until a normal frame is remembered. That set is not stored.</summary>
		public static int UnhideBody(byte[] pose, MtbmModel body, bool[] vis)
		{
			if (pose == null || body == null || vis == null || pose.Length < 44) return 0;
			int hs = BitConverter.ToInt32(pose, 8), nj = BitConverter.ToInt32(pose, 36), nd = BitConverter.ToInt32(pose, 40);
			if (hs < 0 || nj < 0 || nd < 0) return 0;
			long dob = (long)hs + (long)nj * MeleeCore.PoseJointSize;
			int marked = 0;
			for (int d = 0; d < nd; d++)
			{
				long o = dob + (long)d * MeleeCore.PoseDObjSize;
				if (o < 0 || o + 16 > pose.Length) break;
				int oi = (int)o;
				int mi = BitConverter.ToInt32(pose, oi + 4);
				uint fl = BitConverter.ToUInt32(pose, oi + 12);
				if ((fl & (MeleeCore.PdMetal | MeleeCore.PdInserted)) != 0) continue;
				if (mi < 0 || mi >= body.Meshes.Length || mi >= vis.Length) continue;
				if (body.Meshes[mi].SkinMode == 2) continue;
				if (!vis[mi]) { vis[mi] = true; marked++; }
			}
			return marked;
		}

		private static int Shown(MtbmModel body, bool[] vis)
		{
			if (body == null || vis == null) return 0;
			int n = Math.Min(body.Meshes.Length, vis.Length), c = 0;
			for (int i = 0; i < n; i++)
				if (vis[i]) c++;
			return c;
		}
	}
}
