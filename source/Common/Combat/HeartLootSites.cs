// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// Which Item.NewItem calls of vanilla's heart loot methods MeleeHeartDropSystem may replace, read from the method's own code. It used to be
	/// allowed on one exact tModLoader.dll (its module id), so the monthly update (2026.08 to 2026.10) turned Melee's hearts off although
	/// neither method had changed. Now the shape decides: every heart the method makes must be a call this file recognizes.
	/// THIS FILE IS TERRARIA-FREE (tools/damage/heartsites runs it on the installed tModLoader.dll).
	/// </summary>
	internal static class HeartLootSites
	{
		/// <summary>The one overload the replacement delegate has the signature of. Another overload would unbalance the stack.</summary>
		internal const string NewItem = "System.Int32 Terraria.Item::NewItem(Terraria.DataStructures.IEntitySource,System.Int32,System.Int32,System.Int32,System.Int32," +
			"System.Int32,System.Int32,System.Boolean,System.Int32,System.Boolean,System.Boolean)";

		/// <summary>Hearts each method makes since 2026.08. Fewer means some moved where this file cannot see them: they would drop next to the mod's.</summary>
		internal const int CommonHearts = 1, SpecialHearts = 11;

		/// <summary>
		/// A call to that overload whose item type is the heart and whose result nobody uses: the type, five constant arguments (so no jump lands
		/// between them and the call), the call, a pop.
		/// </summary>
		internal static bool IsHeartCall(Instruction call)
		{
			if (call == null || call.OpCode != OpCodes.Call || call.Operand is not MethodReference method || method.FullName != NewItem)
				return false;
			if (call.Next?.OpCode != OpCodes.Pop)
				return false;
			Instruction type = call.Previous;
			for (int i = 0; i < 5; i++)
			{
				if (type == null || !type.OpCode.Name.StartsWith("ldc.i4", StringComparison.Ordinal))
					return false;
				type = type.Previous;
			}
			return IsHeart(type);
		}

		/// <summary>True when the method makes at least the hearts it is known for and each heart constant in it belongs to a recognized call.</summary>
		internal static bool Supported(IEnumerable<Instruction> body, int known, out int sites, out int constants)
		{
			sites = constants = 0;
			foreach (Instruction instruction in body)
			{
				if (IsHeart(instruction)) constants++;
				if (IsHeartCall(instruction)) sites++;
			}
			return sites >= known && sites == constants;
		}

		private static bool IsHeart(Instruction i)
			=> i != null && (i.OpCode == OpCodes.Ldc_I4_S && i.Operand is sbyte small && small == HostileHeartPolicy.HeartItemId
			              || i.OpCode == OpCodes.Ldc_I4 && i.Operand is int wide && wide == HostileHeartPolicy.HeartItemId);
	}
}
