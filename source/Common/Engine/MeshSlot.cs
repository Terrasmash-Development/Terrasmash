// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.Engine
{
	/// <summary>
	/// The collision the engine holds, and the one place every replacement of it is written down (Sol review of the hole bridges, round 2: the
	/// lab analyser's oracle only knew the meshes the human log happened to print). Terraria-free and DLL-free: EngineSession keeps its Mesh in one
	/// of these, so EVERY assignment (a fighter's spawn, the streamer's reload, EngineDriver's reload, an arena recovery, a restore) writes
	/// <see cref="CollisionMesh.InstallEvent"/> with the frame it happened in, whatever the reason and whatever the cadence of the
	/// "[engine] collision (...)" line: a tile change that retires a bridge has no human line at all (WindowPlanner takes no log slot for "tiles"),
	/// and a window move within 60 ticks of the last one has none either. A mesh with the same hash as the one held is the same arrays:
	/// the same installed floors, so it is not written again.
	/// </summary>
	public sealed class MeshSlot
	{
		private readonly Func<Action<string>> _log;
		private readonly Func<uint> _frame;
		private CollisionMesh _mesh;

		/// <summary>How many events were written.</summary>
		public int Events { get; private set; }

		/// <param name="log">The log sink, asked at every event (the session's Log is assigned after its construction).</param>
		/// <param name="frame">The game's update counter, the clock of the lab's traces and logs ("f=").</param>
		public MeshSlot(Func<Action<string>> log, Func<uint> frame)
		{
			_log = log;
			_frame = frame;
		}

		/// <summary>A fresh engine (EngineSession.Spawn after its init): the next mesh is written whatever the one held before was.</summary>
		public void Forget() => _mesh = null;

		/// <summary>The mesh the engine holds now. Setting it writes the event unless it is null or the same arrays as the one held.</summary>
		public CollisionMesh Mesh
		{
			get => _mesh;
			set
			{
				CollisionMesh old = _mesh;
				_mesh = value;
				if (value == null)
					return;
				if (old != null && value.Hash != 0 && value.Hash == old.Hash)
					return;
				Events++;
				_log?.Invoke()?.Invoke(value.InstallEvent(_frame?.Invoke() ?? 0));
			}
		}
	}
}
