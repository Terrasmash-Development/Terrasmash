// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.BossRush
{
	/// <summary>
	/// A journal kept with the world's data and applied at the right moment of tModLoader's load sequence (R2 fix of review R1,
	/// finding 1). tModLoader calls, in this order (Terraria.IO.WorldFile.LoadWorld, decompiled 2026-10-15: SystemLoader.OnWorldLoad
	/// at :716, WorldIO.Load -> LoadModData -> ModSystem.LoadWorldData at :717 / WorldIO :127 / :705, SystemLoader.PostWorldLoad
	/// at :732; tModLoader.xml :23218 "OnWorldLoad: called before LoadWorldData", :23224 "PostWorldLoad: called after
	/// LoadWorldData ... all modded world data is loaded ... to modify Main.tile"): <see cref="OnWorldLoad"/> ->
	/// <see cref="Load"/> -> <see cref="PostWorldLoad"/>. So a record read by LoadWorldData can only be applied in PostWorldLoad;
	/// applying it in OnWorldLoad (the v2 code) ran before anything was read and restored nothing. The journal also never lets a
	/// record of one world survive into another: a new load drops a pending record, and so does an unload. Terraria-free.
	/// </summary>
	public sealed class WorldJournal<T> where T : class
	{
		/// <summary>The record LoadWorldData read for the world being loaded, until PostWorldLoad applies it.</summary>
		public T Pending { get; private set; }

		/// <summary>How many records were applied / dropped unapplied (a load of another world, an unload), for the log and the tests.</summary>
		public int Applied { get; private set; }
		public int Dropped { get; private set; }

		/// <summary>ModSystem.OnWorldLoad: a load begins; nothing pending may survive from an earlier world.</summary>
		public void OnWorldLoad()
		{
			if (Pending != null)
				Dropped++;
			Pending = null;
		}

		/// <summary>ModSystem.LoadWorldData: the record of this world's data (null = the world has no journal).</summary>
		public void Load(T record) => Pending = record;

		/// <summary>ModSystem.PostWorldLoad: the record to apply now (once), or null. The only place a journal is ever applied.</summary>
		public T PostWorldLoad()
		{
			T r = Pending;
			Pending = null;
			if (r != null)
				Applied++;
			return r;
		}

		/// <summary>ModSystem.OnWorldUnload (and Unload): nothing pending may leak.</summary>
		public void OnWorldUnload()
		{
			if (Pending != null)
				Dropped++;
			Pending = null;
		}
	}
}
