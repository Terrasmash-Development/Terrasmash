using System.Reflection;
using MeleeTerraria.Common.Combat;

namespace MeleeTerraria.Common.Moves
{
	/// <summary>
	/// Mario's attacks. The table is MarioMoves.g.cs, written by tools/gen_moves.py.
	/// Absent file: an empty list, and the C# fallback stays off.
	/// </summary>
	public static class MarioMoves
	{
		public static readonly MeleeMove[] All;
		public static float ModelHeight { get; private set; }

		static MarioMoves()
		{
			All = System.Array.Empty<MeleeMove>();
			var data = GeneratedTables.Find("MeleeTerraria.Common.Moves.MarioMovesData");
			if (data == null)
			{
				GeneratedTables.Missing("MarioMoves");
				return;
			}
			var all = data.GetField("All");
			if (all?.GetValue(null) is MeleeMove[] moves)
				All = moves;
			FieldInfo height = data.GetField("ModelHeight");
			if (height != null)
				ModelHeight = (float)height.GetRawConstantValue();
		}
	}
}
