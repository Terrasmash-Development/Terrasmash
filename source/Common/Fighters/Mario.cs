using System.Collections.Generic;
using System.Reflection;
using MeleeTerraria.Common.Combat;
using MeleeTerraria.Common.Physics;

namespace MeleeTerraria.Common.Fighters
{
	/// <summary>
	/// Mario. The attribute numbers live in Mario.g.cs (MarioData.Create), produced from his PlMr.dat.
	/// Any other fighter is the same class with its own generated file. Absent file: zeros, and the C# fallback stays off.
	/// </summary>
	public class Mario : Fighter
	{
		public override string InternalName => "Mario";
		public override string DisplayName => "Mario";

		private static readonly FighterAttributes _attr = LoadAttributes();

		static FighterAttributes LoadAttributes()
		{
			var data = GeneratedTables.Find("MeleeTerraria.Common.Fighters.MarioData");
			MethodInfo create = data?.GetMethod("Create", BindingFlags.Public | BindingFlags.Static);
			if (create?.Invoke(null, null) is FighterAttributes made)
				return made;
			GeneratedTables.Missing("Mario");
			return new FighterAttributes();
		}

		public override FighterAttributes Attributes => _attr;

		/// <summary>The sheets rendered from his own model. See tools/gen_clips.py.</summary>
		public override IReadOnlyDictionary<string, AnimClip> Clips => MarioClips.All;

		/// <summary>Rest-pose model height in Melee units, for the sprite-to-hitbox scale check.</summary>
		public static float ModelHeight => Moves.MarioMoves.ModelHeight;

		public override float Weight     => _attr.Weight;
		public override float FallSpeed  => _attr.TerminalVelocity;
		public override float RunSpeed   => _attr.InitialRunSpeed;
		public override float JumpForce  => _attr.InitialVerticalJumpVelocity;
		public override int   AirJumps   => _attr.AirJumps;
	}
}
