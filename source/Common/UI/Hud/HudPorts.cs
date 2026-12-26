// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Multiplayer;

namespace MeleeTerraria.Common.UI.Hud
{
	/// <summary>
	/// Engine slot -> Melee port, the ONE map the HUD and the magnifier use (docs/HUD_CONTROLS.md, "Arreglos tras la
	/// verificacion"; docs/VERIFY_hud_magnifier.md 1.5). Melee draws per PORT: the panel's place (ifAll_802F343C's joint of
	/// player i), its colour (gm_80160854(slot, team, is_teams, Player_GetPlayerSlotType)), the stock icon's costume
	/// (Player_GetCostumeId) and the magnifier's colour (ifMagnify_GetPlayerColor). The engine numbers its fighters by SLOT,
	/// and the two differ: slot 0 is always the local human (EngineSession) and a CPU dummy on P1 takes the local human's port
	/// number (CpuDummyRules.SlotOfPort). The map is built from the same rules the creation used (CpuDummyRules.LocalPort,
	/// SlotOfPort, PortOfSlot) over the plan, with the creation's own record of each dummy's port (CpuDummies.PortOfSlot)
	/// first. Terraria-free, but SlotType/TagFrame also need IMeleeMatchSetup, HudMath and PlayerTagModel (+ MagnifierModel)
	/// in a synthetic host.
	/// </summary>
	public static class HudPorts
	{
		public const int Count = 4;

		/// <summary>
		/// The Melee port (0..3) of every engine slot 0..3. <paramref name="cpu"/> / <paramref name="charKinds"/>: the plan by port
		/// (null = no plan: the local human is P1); <paramref name="recorded"/>[slot]: the port the creation gave a dummy in that
		/// slot (-1 = none; null = no record). Slot 0 is the local human's port; slots 1..3 take the record, else the plan's rule;
		/// a slot nothing names (the lab rival, an empty slot) keeps its own number when that port is free, else the lowest free
		/// port. The result is always a permutation of 0..3, so two panels never share a place or a colour.
		/// </summary>
		public static int[] PortOfSlot(bool[] cpu, int[] charKinds, int[] recorded, bool port0HoldsTheMatch = false)
		{
			var port = new[] { -1, -1, -1, -1 };
			var used = new bool[Count];
			bool plan = cpu != null && charKinds != null && cpu.Length >= Count && charKinds.Length >= Count;
			int local = plan ? CpuDummyRules.LocalPort(cpu, charKinds, port0HoldsTheMatch) : -1;
			int[] byPlan = local >= 0 ? CpuDummyRules.PortOfSlot(CpuDummyRules.SlotOfPort(cpu, charKinds, local), local) : null;
			Take(port, used, 0, local >= 0 ? local : 0);
			for (int s = 1; s < Count; s++)
			{
				int want = recorded != null && s < recorded.Length && recorded[s] >= 0 ? recorded[s] : byPlan != null ? byPlan[s] : -1;
				if (want >= 0 && want < Count && !used[want])
					Take(port, used, s, want);
			}
			for (int s = 1; s < Count; s++)
			{
				if (port[s] >= 0)
					continue;
				int p = !used[s] ? s : Array.IndexOf(used, false);
				Take(port, used, s, p);
			}
			return port;
		}

		private static void Take(int[] port, bool[] used, int slot, int p)
		{
			port[slot] = p;
			used[p] = true;
		}

		/// <summary>The engine slot of a port in a map from <see cref="PortOfSlot"/> (its inverse), or -1.</summary>
		public static int SlotOfPort(int[] portOfSlot, int port) => portOfSlot == null ? -1 : Array.IndexOf(portOfSlot, port);

		/// <summary>"0->P2, 1->P1, 2->P3, 3->P4" (logs).</summary>
		public static string Describe(int[] portOfSlot)
		{
			if (portOfSlot == null)
				return "none";
			var parts = new string[portOfSlot.Length];
			for (int s = 0; s < portOfSlot.Length; s++)
				parts[s] = $"{s}->P{portOfSlot[s] + 1}";
			return string.Join(", ", parts);
		}

		/// <summary>
		/// The costume the HUD shows: the one the fighter's model gets (fighter.c, Fighter_80068354 line 728: a costume_id at or
		/// past the fighter's CostumeListsForeachCharacter[kind].numCostumes plays costume 0; the u8 makes a negative one large).
		/// The renderer does the same (CssCostume.FileSuffix: "Nr" out of range), so the icon and the model never disagree and an
		/// out-of-range index never reaches gm_80168B34's base + costume * 30 (another fighter's icon).
		/// </summary>
		public static int ShownCostume(int costume, int numCostumes) => costume >= 0 && costume < numCostumes ? costume : 0;

		/// <summary>CSS CharacterKinds that are the same fighter for a costume (Zelda 18 and Sheik 19 share one door and its index).</summary>
		public static bool SameFighter(int a, int b) => a >= 0 && (a == b || (a == 18 || a == 19) && (b == 18 || b == 19));

		/// <summary>Player_GetPlayerSlotType of a PORT: CPU when the published match setup says so. N10 R3: read through
		/// IMeleeMatchSetup.KindOf, not the Ports copy (a new array on every read), as HUD and tags ask every frame.</summary>
		public static int SlotType(IMeleeMatchSetup setup, int port)
			=> setup != null && setup.KindOf(port) == PortKind.Cpu ? HudMath.SlotCpu : HudMath.SlotHuman;

		/// <summary>N10: un_802FC9B4's frame of the player tag model for a PORT, its team and slot type (a CPU dummy of the
		/// creation is a CPU as well). What HudSystem.PlayerTagFrameOfSlot gives every tag, every frame: no allocation.</summary>
		public static float TagFrame(int port, bool dummy, IMeleeMatchSetup setup, bool teams, int team)
			=> PlayerTagMath.Frame(port, team, teams, dummy || SlotType(setup, port) != HudMath.SlotHuman);
	}
}
