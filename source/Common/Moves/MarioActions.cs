using MeleeTerraria.Common.Combat;

namespace MeleeTerraria.Common.Moves
{
	/// <summary>
	/// Mario's non-attack actions. The table is MarioActions.g.cs, written by tools/gen_actions.py.
	/// Absent file: an empty list, and the C# fallback stays off.
	/// </summary>
	public static class MarioActions
	{
		public static readonly MeleeAction[] All;

		static MarioActions()
		{
			All = System.Array.Empty<MeleeAction>();
			var data = GeneratedTables.Find("MeleeTerraria.Common.Moves.MarioActionsData");
			if (data == null)
			{
				GeneratedTables.Missing("MarioActions");
				return;
			}
			if (data.GetField("All")?.GetValue(null) is MeleeAction[] actions)
				All = actions;
		}
	}
}
