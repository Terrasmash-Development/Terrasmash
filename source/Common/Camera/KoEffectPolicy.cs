// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Generic;

namespace MeleeTerraria.Common.Camera
{
	/// <summary>
	/// native-v249 (row 115: "Hagamos un arreglo que sirva tanto offline como online"): when the camera-limit KO (N13, ans-camera's
	/// CameraLimitSystem.Explode) may play Melee's blast-zone explosion (mtb_spawn_ko_effect).
	///
	/// Since MTB v2.49 the explosion runs on its own random seed and its own particle lists (src/mtb_korng.c): Melee's random sequence,
	/// particles and fighters are byte for byte what they are without it (engine harness V249Test F). So it is purely cosmetic, and in
	/// a networked game each peer spawns it LOCALLY from replicated state -- the KO itself, which every peer sees (the fighter's death
	/// in the engine, the slot's life epoch) -- never from a message of its own and never touching the match: a peer that misses it, or
	/// spawns it a frame later, never diverges. With a DLL before v2.49 the explosion drew Melee's RNG while it lived (the ko-effect
	/// candidate of ans-camera only put the seed back after the spawn), so it is spawned in single player only, where nothing can
	/// diverge. One explosion per KO: <see cref="Once"/> keys it by (slot, life epoch, engine frame of the KO).
	/// THIS FILE IS TERRARIA-FREE (tools/damage/V249Tests.cs).
	///
	/// The hook in CameraLimitSystem.Explode (ans-camera's branch; for the integrator), right before KoEffectNative.Spawn:
	///   uint minor = MeleeCore.AbiV2(out MtbAbiV2 abi) >= 0 ? abi.Reserved0 : 0;
	///   if (!KoEffectPolicy.ShouldSpawn(Main.netMode != NetmodeID.SinglePlayer, minor, !Spawned.TryClaim(slot, sl.LifeEpoch, input.Frame)))
	///       return;
	/// with `private static readonly KoEffectPolicy.Once Spawned = new();` and `Spawned.Clear()` where the arbiter is reset.
	/// </summary>
	public static class KoEffectPolicy
	{
		/// <summary>The MtbAbiV2 minor whose KO explosion is isolated from Melee's RNG and particles (the native-v249 batch).</summary>
		public const uint IsolatedMinor = 49;

		/// <summary>The explosion can be spawned in a networked game: only when it cannot change the match (v2.49 and later).</summary>
		public static bool SafeOnline(uint minor) => minor >= IsolatedMinor;

		/// <summary>Spawn the explosion of this KO now? Not twice for one KO; in a networked game only with the isolated explosion.</summary>
		public static bool ShouldSpawn(bool networked, uint minor, bool alreadySpawned) => !alreadySpawned && (!networked || SafeOnline(minor));

		/// <summary>One explosion per replicated KO, keyed by what every peer knows of it: the slot, its life epoch and the KO's engine frame.</summary>
		public sealed class Once
		{
			private readonly HashSet<(int Slot, int Life, uint Frame)> _done = new();

			/// <summary>True the first time a KO is claimed (spawn it), false afterwards.</summary>
			public bool TryClaim(int slot, int lifeEpoch, uint frame)
			{
				if (_done.Count > 256)
					_done.Clear();   // KOs are seconds apart; an old key never comes back
				return _done.Add((slot, lifeEpoch, frame));
			}

			public void Clear() => _done.Clear();
		}
	}
}
