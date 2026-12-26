// SPDX-License-Identifier: GPL-3.0-or-later
// heldp1: Terraria and the engine driver's surroundings as stand-ins, so the REAL EngineDriver.Held.cs compiles and runs.
using Microsoft.Xna.Framework;
using MeleeTerraria.Common.Physics;

namespace Terraria
{
	public class Player
	{
		public Vector2 Feet;
	}
}

namespace MeleeTerraria.Common.Physics
{
	public static class SpawnPlacement
	{
		public enum Reason { Entry, Resync }
	}
}

namespace MeleeTerraria.Common.Input
{
	public static class MeleeCursorSystem { public static bool Active; }
}

namespace MeleeTerraria.Common.Systems
{
	public static class CharacterSelectSystem { public static bool IsOpen; }
}

namespace MeleeTerraria.Common.Terrasmash
{
	public static class StageSelectSystem { public static bool IsOpen; }
}

namespace MeleeTerraria.Common.Engine
{
	using Terraria;

	public sealed class EngineSession
	{
		public bool LocalDetached, LocalHandOverSeen, LocalHeld;
	}

	public static partial class EngineDriver
	{
		internal static EngineSession _session = new();
		internal static bool _gaveUp, Partners = true, DllCanDetach = true, Single = true;
		internal static int Detaches, Steps, Rejoins, Spawns;
		internal static Vector2 _targetFeet;
		private const float ResyncMarginPx = 48f;
		private const int WantedCharKind = 3;

		internal static void Fresh()
		{
			_session = new EngineSession();
			_gaveUp = false;
			Partners = DllCanDetach = Single = true;
			Detaches = Steps = Rejoins = Spawns = 0;
			_targetFeet = default;
		}

		private static bool Applies(Player p) => Single;
		public static bool HasCompanions => !_gaveUp && Partners;
		private static Vector2 Feet(Player p) => p.Feet;

		public static bool DetachLocal()
		{
			if (!HasCompanions || !DllCanDetach)
				return false;
			Detaches++;
			_session.LocalHeld = false;
			_session.LocalDetached = _session.LocalHandOverSeen = true;
			return true;
		}

		public static void StepCompanions(Player p)
		{
			if (HasCompanions && _session.LocalDetached && !HeldBehindUi)
				Steps++;
		}

		private static bool RejoinLocal(Player p, int kind) { Rejoins++; return true; }

		private static bool SpawnAt(Player p, string why, SpawnPlacement.Reason reason = SpawnPlacement.Reason.Entry) { Spawns++; return true; }

		internal static bool NeedsResyncNow(Player p) => NeedsResync(p);
		internal static bool ResyncNow(Player p) => Resync(p);
	}
}
