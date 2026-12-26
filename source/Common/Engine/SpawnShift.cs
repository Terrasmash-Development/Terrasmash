// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.Engine
{
	/// <summary>
	/// The offset fighter.c applies at creation: cur_pos.x = spawn.x + facing * ftCommon_800804EC
	/// (Fighter_UnkInitReset_80067C98, fp-&gt;x40 * scale). Ice Climbers' Popo (CharacterKind 14, the value
	/// <c>mtb_set_slot</c> takes) is 5 units; every other kind is 0 until a creation has measured one.
	/// ExactFeet (placing or removing the anchor) subtracts it, so the position read after creation is the
	/// feet that were asked for. A match start, a KO, Boss Rush, entry, a fighter change and a resync send
	/// the point unchanged: normal spawns keep the offset.
	/// </summary>
	public static class SpawnShift
	{
		/// <summary>MeleeRoster's Css for Ice Climbers. The engine's CharacterKind, not FighterKind 10.</summary>
		public const int PopoCharKind = 14;

		/// <summary>Units Popo is created in front of the point, along his facing. 5 * 3.5 px = 17.5 px.</summary>
		public const float PopoUnits = 5f;

		/// <summary>The sign the creation multiplies the offset by. Left is -1, anything else is +1.</summary>
		public static float Sign(float facing) => facing < 0f ? -1f : 1f;

		/// <summary>
		/// Units to subtract along the facing. A finite measured value wins (EngineSession learns it from the
		/// position it read). Otherwise Popo is <see cref="PopoUnits"/> and every other kind is 0.
		/// </summary>
		public static float Units(int charKind, float learned)
		{
			if (float.IsFinite(learned))
				return learned;
			return charKind == PopoCharKind ? PopoUnits : 0f; // popo-shift
		}

		/// <summary>
		/// The x to pass to <c>mtb_set_slot</c>. ExactFeet asks behind the facing by the offset, so the
		/// fighter stands on <paramref name="wantX"/>. Every other site returns <paramref name="wantX"/>.
		/// </summary>
		public static float RequestX(bool exactFeet, float wantX, float facing, float shift)
			=> exactFeet ? wantX - Sign(facing) * shift : wantX; // popo-exact

		/// <summary>True when the x read after an ExactFeet creation is the feet that were asked for.</summary>
		public static bool OnFeet(float readX, float wantX, float tolerance = 0.05f)
			=> float.IsFinite(readX) && float.IsFinite(wantX) && MathF.Abs(readX - wantX) <= tolerance;
	}
}
