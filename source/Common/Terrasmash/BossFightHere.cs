// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using MeleeTerraria.Common.BossRush;

namespace MeleeTerraria.Common.Terrasmash
{
	/// <summary>What the pause menu's "Start boss fight here" does.</summary>
	public enum BossHereKind
	{
		/// <summary>
		/// Terrasmash (user rules, 2026-10-22: "si es Terrasmash no ocupa poner final destination, solo spawnear el enemigo" and
		/// "que los bosses se spawneen como normalmente lo hace Terraria, y sin cambiar background, ni tiempo de dia ni ninguna pantalla de
		/// seleccion de personaje, tal cual solo spawnear el enemigo ahi"): the chosen bosses appear the way Terraria summons them
		/// (NPC.SpawnOnPlayer for every one: the Golem at its Lihzahrd altar and Duke Fishron at the player's bobber, where Terraria puts them;
		/// when their place is missing they are skipped and the player is told, SummonNeeds). No Final Destination, no
		/// anchor, no Boss Rush run, no plan, no character or stage screen, no change of the background or the time of day. The match stays a
		/// Terrasmash match, so the cheats and the fast anchor stay available.
		/// </summary>
		SpawnOnly,
		/// <summary>
		/// Melee's original modes (Stock, Time, Stamina) and a real Boss Rush: a Boss Rush run starts on the arena that is up (Grok review:
		/// never on a floor that was just removed), with the match's players, after nobody is left without a floor.
		/// </summary>
		KeepArenaRun,
	}

	/// <summary>
	/// The Terraria-free rules of "Start boss fight here" (the hosts are CssSystem.EndMenu, BossRush/BossHere and TerrasmashSystem): which
	/// kind it is in a mode, what is spawned for a choice, where a spawn near the player goes, and which spawned bosses get the home
	/// environment (<see cref="PauseBossGroups"/>, Cheats > Respect boss biome/time enrage).
	/// </summary>
	public static class BossFightHere
	{
		/// <summary>The most bosses one spawn may summon at once (the picker refuses more: the default choice is every boss).</summary>
		public const int MaxSpawnAtOnce = 6;

		/// <summary>Terrasmash only spawns; every other mode runs a Boss Rush on the arena in place.</summary>
		public static BossHereKind KindFor(TerrasmashMode mode) => TerrasmashModes.TerrasmashOnlyAllowed(mode) ? BossHereKind.SpawnOnly : BossHereKind.KeepArenaRun;

		/// <summary>
		/// One summon: the NPC type, always through Terraria's own path (NPC.SpawnOnPlayer), and what that path needs near the player first
		/// (<see cref="SummonNeed"/>: the Golem's altar, Duke Fishron's bobber).
		/// </summary>
		public readonly struct SpawnRequest
		{
			public readonly int Type;
			public readonly SummonNeed Need;
			public readonly string StageId;

			public SpawnRequest(int type, SummonNeed need, string stageId)
			{
				Type = type; Need = need; StageId = stageId;
			}

			public override string ToString() => $"{StageId}: SpawnOnPlayer({Type}){(Need == SummonNeed.None ? "" : " [needs " + Need + "]")}";
		}

		/// <summary>The words for "Start boss fight here" in multiplayer, where it stays off (the pause menu and Melee's screens are single player only).</summary>
		public const string MultiplayerRefusal =
			"single player only: in multiplayer the server makes the boss, and this mod has no message to ask it (vanilla's NPC.SpawnOnPlayer does nothing on a client)";

		/// <summary>
		/// The one line for client.log (never the chat: the project's no-chat rule) with what a spawn could not do: the bosses that were
		/// skipped and why, and the enrages the option cannot hide; null when everything chosen appeared and nothing was left unhidden.
		/// </summary>
		public static string Notice(IReadOnlyList<(string Name, string Why)> notSummoned)
		{
			if (notSummoned == null || notSummoned.Count == 0)
				return null;
			var parts = new List<string>();
			foreach (var (name, why) in notSummoned)
				parts.Add($"{name} {why}");
			return "Boss fight here: " + string.Join("; ", parts) + ".";
		}

		/// <summary>The summons of the chosen stages, in roster order, stage by stage (the Twins are two summons of one stage).</summary>
		public static List<SpawnRequest> Requests(IEnumerable<BossStage> stages)
		{
			var list = new List<SpawnRequest>();
			if (stages == null)
				return list;
			foreach (BossStage s in stages)
				if (s != null && s.Available)
					foreach (int type in s.Summon)
						list.Add(new SpawnRequest(type, SummonNeeds.Of(type), s.Id));
			return list;
		}

		/// <summary>The stages of a choice that a spawn would summon (the Terraria ones the rules allow, then the chosen mod bosses).</summary>
		public static List<BossStage> StagesOf(BossRushPlan run) => run?.Stages() ?? new List<BossStage>();

		/// <summary>
		/// A run in place ends the fight in progress only when somebody can take part in the next one (Grok review: the old order tore the
		/// fight down and then found nobody to hand over).
		/// </summary>
		public static bool MayEndFight(int participants) => participants > 0;

		/// <summary>
		/// What the Boss Rush's long floor (the extension of Final Destination, ArenaFloor) does when its match ends. A match that ends for
		/// good takes it away at once (the anchor goes with it). A restart on the arena (the pause menu's Start boss fight here, Sol review of
		/// round 2, finding 3) keeps the players where they stand, so the floor is only ASKED to go: it goes the moment no fighter stands on
		/// the extension (BossRushFloorWorld.Tick, ArenaFloor.CanRemove), and the next run's first stage that needs the ground keeps it.
		/// </summary>
		public static FloorEnd FloorAtMatchEnd(bool keepArena) => keepArena ? FloorEnd.WhenFree : FloorEnd.Now;
	}

	/// <summary>When the Boss Rush's long floor leaves at the end of a match (<see cref="BossFightHere.FloorAtMatchEnd"/>).</summary>
	public enum FloorEnd
	{
		/// <summary>Removed in the same call (the match is over for good).</summary>
		Now,
		/// <summary>Removed as soon as no fighter stands on the extension (a restart on the same arena).</summary>
		WhenFree,
	}

	/// <summary>
	/// The bosses a pause-menu spawn summoned, by IDENTITY (Terraria-free; Sol review of round 2, finding 2: the first version kept the NPC TYPES
	/// of a stage, so a natural boss of the same type was shown the same lie, a second one kept a dead group alive, and a summon that made
	/// nothing still registered a group for five seconds). The host (BossRush/BossHere) opens a window around Terraria's own summon call
	/// (<see cref="BeginSummon"/> .. <see cref="EndSummon"/>); an NPC made inside it with the boss-spawn source, of a type the stage summons, is
	/// one of the group, and so is anything a member's own AI makes later (its parent is a member: hands, segments, servants). Nothing else is:
	/// not a boss of the same type that was there before or comes later, not a refused summon. While a member is alive the boss fights as at
	/// home (BossEnvironment's lies) unless Cheats > Respect boss biome/time enrage is on, only in Terrasmash. A group is dropped the moment
	/// none of its CORES (by the core's type NOW: a worm segment may change type) is on, and a member that is gone stops counting.
	/// </summary>
	public sealed class PauseBossGroups
	{
		private sealed class Group
		{
			public string Id;
			public int[] Cores, Summon;
			public readonly HashSet<int> Members = new();
		}

		private readonly List<Group> _groups = new();
		private readonly Dictionary<int, Group> _byMember = new();
		private Group _window;

		/// <summary>Live groups.</summary>
		public int Count => _groups.Count;

		/// <summary>The host is inside Terraria's summon call of a stage.</summary>
		public bool WindowOpen => _window != null;

		/// <summary>NPCs counted as members of a live group (or of the window's).</summary>
		public int MemberCount => _byMember.Count;

		public bool IsMember(int instance) => _byMember.ContainsKey(instance);

		/// <summary>The host is about to call Terraria's summon for this stage: the NPCs of the call that carry the boss-spawn source are its bosses.</summary>
		public void BeginSummon(BossStage stage)
		{
			DiscardWindow();
			if (stage == null)
				return;
			_window = new Group { Id = stage.Id, Cores = (int[])stage.Cores.Clone(), Summon = (int[])stage.Summon.Clone() };
		}

		/// <summary>
		/// The summon call returned (or threw): the window closes. The group is kept only when the call made something; a refused or failed
		/// summon leaves nothing behind. Returns how many NPCs the call made (0: nothing appeared).
		/// </summary>
		public int EndSummon()
		{
			Group g = _window;
			_window = null;
			if (g == null)
				return 0;
			if (g.Members.Count == 0)
				return 0;
			_groups.Add(g);
			return g.Members.Count;
		}

		private void DiscardWindow()
		{
			if (_window == null)
				return;
			foreach (int m in _window.Members)
				_byMember.Remove(m);
			_window = null;
		}

		/// <summary>
		/// An NPC was just made (GlobalNPC.OnSpawn). <paramref name="bossSpawnSource"/>: its source is Terraria's boss-spawn source (what
		/// NPC.SpawnOnPlayer and NPC.SpawnBoss pass); <paramref name="parentInstance"/>: the instance of the NPC whose AI made it, or -1.
		/// Returns whether it was taken into a group.
		/// </summary>
		public bool NoteSpawn(int instance, int npcType, bool bossSpawnSource, int parentInstance)
		{
			if (_byMember.ContainsKey(instance))
				return true;
			Group g = null;
			if (bossSpawnSource && _window != null && Array.IndexOf(_window.Summon, npcType) >= 0)
				g = _window;
			else if (parentInstance >= 0 && _byMember.TryGetValue(parentInstance, out Group parentGroup))
				g = parentGroup;
			if (g == null)
				return false;
			g.Members.Add(instance);
			_byMember[instance] = g;
			return true;
		}

		/// <summary>This very NPC is a boss of a live pause-menu spawn and the lie is wanted: not respected, and the mode allows the cheats' rule.</summary>
		public bool Applies(int instance, bool respectEnrage, TerrasmashMode mode)
			=> _byMember.Count != 0 && !respectEnrage && TerrasmashModes.TerrasmashOnlyAllowed(mode) && _byMember.ContainsKey(instance);

		/// <summary>
		/// Forgets what is gone and drops the groups with no live core. <paramref name="typeIfOn"/> answers, for a member's instance, the NPC type
		/// it has NOW when that very NPC is still on, else -1. Returns how many groups were dropped.
		/// </summary>
		public int Prune(Func<int, int> typeIfOn)
		{
			int dropped = 0;
			var gone = new List<int>();
			for (int i = _groups.Count - 1; i >= 0; i--)
			{
				Group g = _groups[i];
				bool coreOn = false;
				gone.Clear();
				foreach (int m in g.Members)
				{
					int type = typeIfOn(m);
					if (type < 0)
						gone.Add(m);
					else if (Array.IndexOf(g.Cores, type) >= 0)
						coreOn = true;
				}
				if (!coreOn)
				{
					foreach (int m in g.Members)
						_byMember.Remove(m);
					_groups.RemoveAt(i);
					dropped++;
					continue;
				}
				foreach (int m in gone)
				{
					g.Members.Remove(m);
					_byMember.Remove(m);
				}
			}
			return dropped;
		}

		public void Clear()
		{
			_groups.Clear();
			_byMember.Clear();
			_window = null;
		}
	}
}
