using System.Collections.Generic;
using MeleeTerraria.Common.Combat;

namespace MeleeTerraria.Common.Fighters
{
	/// <summary>
	/// Mario's animation clips. The table is MarioClips.g.cs, written by tools/gen_clips.py.
	/// Absent file: an empty dictionary, and the C# fallback stays off.
	/// </summary>
	public static class MarioClips
	{
		public static readonly Dictionary<string, AnimClip> All;

		static MarioClips()
		{
			All = new Dictionary<string, AnimClip>();
			var data = GeneratedTables.Find("MeleeTerraria.Common.Fighters.MarioClipsData");
			if (data == null)
			{
				GeneratedTables.Missing("MarioClips");
				return;
			}
			if (data.GetField("All")?.GetValue(null) is Dictionary<string, AnimClip> clips)
				All = clips;
		}
	}
}
