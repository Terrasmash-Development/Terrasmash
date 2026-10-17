// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.Camera
{
	/// <summary>
	/// Who may submit Terraria pieces to the native boss camera. Terraria-free.
	/// <see cref="Query.Source"/> is recorded and never read: <see cref="CameraSource.Melee"/> is also the exploration camera.
	/// Exploration rejects the frame even when world-combat flags are set as well.
	/// An explicit arena admits with a second local human (as before) or, agent:g6-camera-viewport (U10), with a Terraria boss
	/// alive: with the arena anchor the camera follows an active boss whatever the player count. World combat admits a single
	/// player when a Terraria boss is alive.
	/// </summary>
	public static class BossCameraMembership
	{
		public struct Query
		{
			public bool Blocked;
			public bool ExplicitArena;
			public bool SecondLocalHuman;
			public bool Following;
			public bool WorldCombat;
			public bool TerrariaBossAlive;
			public bool Exploration;
			public CameraSource Source;
		}

		/// <summary>The flags the production host is allowed to derive. Source is copied and then ignored.</summary>
		public struct Production
		{
			public bool NativeBossEnabled;
			public bool UseMeleeCamera;
			public bool FighterReady;
			public bool ExplicitArena;
			public bool SecondLocalHuman;
			public bool Following;
			public bool TerrariaBossAlive;
			public CameraSource Source;
		}

		public static Query FromProduction(in Production p)
		{
			bool world = p.NativeBossEnabled && p.UseMeleeCamera && p.FighterReady
				&& !p.ExplicitArena && p.Following && p.TerrariaBossAlive;
			bool exploration = !p.ExplicitArena && !(p.Following && p.TerrariaBossAlive);
			return new Query
			{
				Blocked = !p.NativeBossEnabled || !p.UseMeleeCamera || !p.FighterReady,
				ExplicitArena = p.ExplicitArena,
				SecondLocalHuman = p.SecondLocalHuman,
				Following = p.Following,
				WorldCombat = world,
				TerrariaBossAlive = p.TerrariaBossAlive,
				Exploration = exploration,
				Source = p.Source,
			};
		}

		public static bool Admit(in Query q)
		{
			if (q.Blocked || q.Exploration)
				return false;
			if (q.ExplicitArena && !q.Following && (q.SecondLocalHuman || q.TerrariaBossAlive))
				return true;
			if (q.WorldCombat && q.TerrariaBossAlive)
				return true;
			return false;
		}
	}
}
