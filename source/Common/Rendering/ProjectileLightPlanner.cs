// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Generic;

namespace MeleeTerraria.Common.Rendering
{
	/// <summary>One live article, copied out of MtbItemState. The uid is in the native snapshot. This planner's memory is not.</summary>
	public struct ItemSample
	{
		public uint Uid;
		public int Kind;
		public int Msid;
		public float PosX;
		public float PosY;
	}

	/// <summary>One world light for this tick. Position is still Melee units, with the catalog's light offset already added. The host converts and tests the map.</summary>
	public struct LightRequest
	{
		public uint Uid;
		public int Kind;
		public int Msid;
		public float PosX;
		public float PosY;
		public float R, G, B;
	}

	/// <summary>One bomb-dust burst for a uid/kind/motion transition. Not repeated while that signature stays.</summary>
	public struct BurstRequest
	{
		public uint Uid;
		public int Kind;
		public int Msid;
		public float PosX;
		public float PosY;
	}

	/// <summary>
	/// One light per uid per call, and one bomb burst per observed transition into an explode row.
	/// drawPorts is accepted and ignored: callers in several viewports must not multiply records.
	/// The managed latch is not in the native snapshot. Epoch (EngineSession.Spawns) or a not-ready session clears it.
	/// A uid missing from this call drops its latch. The first time a uid is seen already inside an explode row
	/// does not burst, because the transition itself was not observed.
	/// Leaving the explode motion and entering it again, while the uid stays in the snapshot, bursts again.
	/// A uid that vanishes and comes back already exploding is a new first sight and does not burst.
	/// </summary>
	public sealed class ProjectileLightPlanner
	{
		struct Memory
		{
			public int Kind;
			public int Msid;
		}

		readonly Dictionary<uint, Memory> _memory = new();
		readonly HashSet<uint> _seen = new();
		readonly List<uint> _drop = new();
		int _epoch = int.MinValue;

		/// <summary>Non-finite or negative scale contributes nothing. Zero stays zero.</summary>
		public static float ResolveScale(float scale)
		{
			if (!float.IsFinite(scale) || scale < 0f) return 0f;
			return scale;
		}

		/// <summary>Same map test as the character light: finite, at least 16 px, and strictly inside the last tile border.</summary>
		public static bool InsideMap(float worldX, float worldY, int maxTilesX, int maxTilesY)
		{
			if (!float.IsFinite(worldX) || !float.IsFinite(worldY)) return false;
			if (worldX < 16f || worldY < 16f) return false;
			if (worldX >= (maxTilesX - 1) * 16f || worldY >= (maxTilesY - 1) * 16f) return false;
			return true;
		}

		/// <summary>Drop the latch. The next ready call treats every uid as a first sight.</summary>
		public void Clear()
		{
			_memory.Clear();
			_seen.Clear();
			_epoch = int.MinValue;
		}

		public void Observe(int epoch, bool sessionReady, IReadOnlyList<ItemSample> items, int drawPorts,
			bool lightsOn, bool dustOn, float scale, List<LightRequest> lights, List<BurstRequest> bursts)
		{
			_ = drawPorts;
			lights.Clear();
			bursts.Clear();
			if (!sessionReady)
			{
				Clear();
				return;
			}
			if (epoch != _epoch)
			{
				_memory.Clear();
				_epoch = epoch;
			}

			float resolved = ResolveScale(scale);
			_seen.Clear();
			int count = items == null ? 0 : items.Count;
			for (int i = 0; i < count; i++)
			{
				ItemSample item = items[i];
				if (!_seen.Add(item.Uid))
					continue; // duplicate uid in one snapshot: the first row wins
				if (!float.IsFinite(item.PosX) || !float.IsFinite(item.PosY))
					continue; // do not consume the transition on a bad position

				ProjectileVisual visual = ProjectileLightCatalog.Classify(item.Kind, item.Msid);
				bool known = _memory.TryGetValue(item.Uid, out Memory previous);
				if (visual.BombDust && dustOn && known && (previous.Kind != item.Kind || previous.Msid != item.Msid))
				{
					bursts.Add(new BurstRequest
					{
						Uid = item.Uid, Kind = item.Kind, Msid = item.Msid, PosX = item.PosX, PosY = item.PosY,
					});
				}
				if (visual.WorldLight && lightsOn && resolved > 0f)
				{
					lights.Add(new LightRequest
					{
						Uid = item.Uid, Kind = item.Kind, Msid = item.Msid, PosX = item.PosX, PosY = item.PosY + visual.LightOffsetY,
						R = visual.Light.R * ProjectileLightCatalog.PeakMagnitude * resolved,
						G = visual.Light.G * ProjectileLightCatalog.PeakMagnitude * resolved,
						B = visual.Light.B * ProjectileLightCatalog.PeakMagnitude * resolved,
					});
				}
				_memory[item.Uid] = new Memory { Kind = item.Kind, Msid = item.Msid };
			}

			if (_memory.Count == 0)
				return;
			_drop.Clear();
			foreach (uint uid in _memory.Keys)
			{
				if (!_seen.Contains(uid))
					_drop.Add(uid);
			}
			for (int i = 0; i < _drop.Count; i++)
				_memory.Remove(_drop[i]);
		}
	}
}
