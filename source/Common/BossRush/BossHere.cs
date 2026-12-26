// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using MeleeTerraria.Common.Configs;
using MeleeTerraria.Common.Terrasmash;

namespace MeleeTerraria.Common.BossRush
{
	/// <summary>
	/// The pause menu's "Start boss fight here" in Terrasmash (<see cref="BossHereKind.SpawnOnly"/>): the chosen bosses are summoned the way
	/// Terraria summons them and nothing else happens (no Final Destination, no anchor, no Boss Rush run, no plan, no screen, no change of
	/// the background or the time of day; the match stays a Terrasmash match). User rules, 2026-10-22: "si es Terrasmash no ocupa poner final
	/// destination, solo spawnear el enemigo", "que los bosses se spawneen como normalmente lo hace Terraria, y sin cambiar background, ni
	/// tiempo de dia ni ninguna pantalla de seleccion de personaje, tal cual solo spawnear el enemigo ahi".
	///
	/// The path is the boss summon items' own, for EVERY boss: NPC.SpawnOnPlayer(player, type), which puts the boss where Terraria puts it
	/// (decompile 2026-10-15, ans-grab out_NPC_all.txt:89978-90322: a ring of random tiles around the player for most bosses; the Golem on
	/// the Lihzahrd altar found within 20 tiles of the player, :90004-90078; Duke Fishron at the player's own fishing bobber, 100 px below
	/// it, :90080-90105; the Moon Lord 150 px above the player, :90107). The Golem and Duke Fishron are not moved or placed by this mod (the
	/// first version put them 30 tiles aside and 25 up with NPC.SpawnBoss, which no summon item does; Sol review of round 2, finding 6):
	/// when their place is missing (no altar near, no bobber out) vanilla does nothing, so the boss is skipped and the reason goes to client.log;
	/// the picker already says under each boss what it needs and the Cheats tooltip says the rest (SummonNeeds, BossFightHere.Notice). The
	/// project has a NO-CHAT rule (the pause menu's author removed its chat lines for it): nothing of this spawn is written to the chat, not even
	/// the mod's own notices; only the error sound tells that a boss was skipped or that an enrage cannot be hidden. Single player only: NPC.SpawnOnPlayer returns at once on a multiplayer client (:89997),
	/// the mod has no message to ask the server, and the home environment below would have to run on the server (BossFightHere.MultiplayerRefusal).
	/// The vanilla "has awoken!" line is Terraria's own and follows the quiet-chat rule of the mod: while a Melee fighter is selected it is
	/// hidden (QuietVanillaChat, kept on purpose: the player prefers no vanilla chat lines; the Cheats tooltip and docs/TERRASMASH_MODES.md say so).
	///
	/// Cheats > Respect boss biome/time enrage (off by default): off, the bosses of these spawns are shown their home environment while they
	/// fight (<see cref="PauseBossGroups"/> and BossRushSystem.AiInOwnedContext: the Empress of Light by day, Duke Fishron away from the
	/// ocean, Plantera outside the jungle, the Golem outside the temple, Skeletron by day and the others of BossEnvironment's table, and
	/// the Calamity rows that are done); on, vanilla behaviour. The time of day and the background are never touched: the lie lives inside the
	/// boss's own AI call. The hour is not faked in the world: while that call runs, Main.IsItDay() and NPC.ShouldEmpressBeEnraged() answer for
	/// the night (the two detours below, TimeAsk), so the AI cannot read the real day again and put its dawn mode or its rage back in the same
	/// call (Sol review of round 2, finding 1); and when the lie needs the world's statics and a save holds them, that AI tick is held back
	/// instead of running in the real world (BossEnvironment.RunExact). Which bosses are covered, and which enrages stay (Plantera in the
	/// Underworld, Duke Fishron in the top 50 tiles), is the Cheats tooltip's list; BossEnvironment's table is its source.
	///
	/// Which NPCs get that lie is decided by IDENTITY (Sol review of round 2, finding 2): the NPCs Terraria's summon call made inside the window
	/// <see cref="Spawn"/> opens, and what their own AI makes afterwards (<see cref="BossHereNpc"/> reports every spawn). A natural boss of the
	/// same type is never shown the lie, a summon that made nothing leaves no group, and a dead group is gone at once.
	/// </summary>
	public sealed class BossHere : ModSystem
	{
		internal static readonly PauseBossGroups Groups = new();

		/// <summary>NPC.NewNPC makes a new NPC object for every spawn, so the object is the identity: its id is kept off to the side, per object.</summary>
		private sealed class InstanceBox { public int Id; }

		private static readonly ConditionalWeakTable<NPC, InstanceBox> Instances = new();
		private static readonly Dictionary<int, NPC> Members = new();   // the members of the live groups, by instance id
		private static int _nextInstance;

		private static int IdOf(NPC n) => Instances.GetValue(n, _ => new InstanceBox { Id = ++_nextInstance }).Id;

		private static bool TryIdOf(NPC n, out int id)
		{
			if (n != null && Instances.TryGetValue(n, out InstanceBox box))
			{
				id = box.Id;
				return true;
			}
			id = -1;
			return false;
		}

		public override void Load()
		{
			On_Main.IsItDay += IsItDayDetour;
			On_NPC.ShouldEmpressBeEnraged += EmpressDetour;
		}

		public override void Unload()
		{
			On_Main.IsItDay -= IsItDayDetour;
			On_NPC.ShouldEmpressBeEnraged -= EmpressDetour;
		}

		/// <summary>
		/// Main.IsItDay() (Skeletron's and Skeletron Prime's dawn mode, the flight by day of the Eye of Cthulhu, its servants, the Twins and the
		/// Destroyer) as the covered boss's own AI is told: no, while BossEnvironment's lie is in place (TimeAsk). Everywhere else it is the
		/// game's own answer. The world's clock is never written.
		/// </summary>
		private static bool IsItDayDetour(On_Main.orig_IsItDay orig) => !TimeAsk.Shown && orig();

		/// <summary>NPC.ShouldEmpressBeEnraged() (the Empress's daytime rage) as her own AI is told: no, while the lie is in place; the original is not even run then (in Remix it writes a static).</summary>
		private static bool EmpressDetour(On_NPC.orig_ShouldEmpressBeEnraged orig) => !TimeAsk.Shown && orig();

		/// <summary>
		/// BossRushSystem.AiInOwnedContext: the AI call of a boss of a live pause-menu spawn, inside its whole home environment. The AI never sees
		/// the real day or the real biome (Sol review of round 2, finding 1 and the coordinator's decision): when the lie needs the world's
		/// statics and a world save is running, the AI is held back for that tick instead of running in the real world.
		/// </summary>
		internal static void RunAtHome(NPC self, in EnvironmentLie home, Action ai)
		{
			BossRushEnvironment.Prepare(self, in home);
			if (BossEnvironment.RunExact(LiveEnvironment.Instance, in home, ai))
			{
				if (!_leakSaid && BossEnvironment.HourLeaked(in home, self.type, self.ai[1], self.ai[3]))
				{
					_leakSaid = true;
					ModContent.GetInstance<MeleeTerraria>()?.Logger.Info($"[boss here] LEAK: {self.TypeName} (#{self.whoAmI}) ended its AI call in the day mode although the hour's lie was in place (ai[1] {self.ai[1]}, ai[3] {self.ai[3]}): the detours of Main.IsItDay / NPC.ShouldEmpressBeEnraged did not take");
				}
				return;
			}
			if (Main.GameUpdateCount - _heldLogged >= 300)
			{
				_heldLogged = Main.GameUpdateCount;
				ModContent.GetInstance<MeleeTerraria>()?.Logger.Info($"[boss here] {self.TypeName} (#{self.whoAmI}): its AI is held back while the world saves, so that it never sees the real world (the lie needs the world's statics)");
			}
		}

		private static uint _heldLogged;
		private static bool _leakSaid;

		/// <summary>The enrage lie is wanted for this very NPC now (a boss of a live pause-menu spawn, the option off, Terrasmash). Cheap when there is none.</summary>
		internal static bool WantsHome(NPC n)
		{
			if (Groups.Count == 0 || n == null || !n.active || !TryIdOf(n, out int id))
				return false;
			return Groups.Applies(id, CheatsConfig.Get?.RespectBossEnrage == true, TerrasmashSystem.Mode);
		}

		/// <summary>BossHereNpc.OnSpawn: an NPC was made. Taken into a group only when it came out of the summon window or from a member's own AI.</summary>
		internal static void NoteSpawn(NPC npc, IEntitySource source)
		{
			if (npc == null || (!Groups.WindowOpen && Groups.Count == 0))
				return;
			int parent = -1;
			if (source is EntitySource_Parent p && p.Entity is NPC parentNpc)
				TryIdOf(parentNpc, out parent);
			bool bossSpawn = source is EntitySource_BossSpawn;
			if (!(bossSpawn && Groups.WindowOpen) && parent < 0)
				return;
			int id = IdOf(npc);
			if (Groups.NoteSpawn(id, npc.type, bossSpawn, parent))
				Members[id] = npc;
		}

		/// <summary>What a spawn did: a line for client.log (the bosses skipped and the enrages that cannot be hidden included). No chat line, by the project's rule.</summary>
		internal sealed class SpawnResult
		{
			public string Log;
			/// <summary>A boss was skipped, did not appear, or one of its enrages cannot be hidden: the host plays the error sound (and nothing else).</summary>
			public bool Problem;
		}

		/// <summary>Terraria's own altar test for the Golem (:90010-90037), read from the live tiles.</summary>
		private static bool AltarNear(Player p)
			=> SummonNeeds.AltarNear((int)p.Center.X / 16, (int)p.Center.Y / 16, (x, y) =>
			{
				if (!WorldGen.InWorld(x, y, 0))
					return false;
				Tile t = Main.tile[x, y];
				return t.HasTile && t.TileType == TileID.LihzahrdAltar && t.TileFrameX == SummonNeeds.AltarFrameX && t.TileFrameY == SummonNeeds.AltarFrameY;
			});

		/// <summary>Terraria's own bobber test for Duke Fishron (:90086-90092): one of the player's fishing bobbers is in the world.</summary>
		private static bool HasBobber(Player p)
		{
			for (int i = 0; i < Main.maxProjectiles; i++)
			{
				Projectile pr = Main.projectile[i];
				if (pr.active && pr.bobber && pr.owner == p.whoAmI)
					return true;
			}
			return false;
		}

		/// <summary>Why the summon of this stage would do nothing right now (null: its place is there).</summary>
		private static string Missing(BossStage stage, Player p)
		{
			SummonNeed need = SummonNeeds.Of(stage);
			bool there = need switch { SummonNeed.LihzahrdAltar => AltarNear(p), SummonNeed.FishingBobber => HasBobber(p), _ => true };
			return there ? null : SummonNeeds.Missing(need);
		}

		/// <summary>The chosen bosses appear, each through Terraria's own NPC.SpawnOnPlayer. Single player only.</summary>
		internal static SpawnResult Spawn(BossRushPlan run)
		{
			if (Main.netMode != NetmodeID.SinglePlayer)
				return new SpawnResult { Log = "nothing spawned: " + BossFightHere.MultiplayerRefusal };
			Player p = Main.LocalPlayer;
			List<BossStage> stages = BossFightHere.StagesOf(run);
			if (p == null || !p.active || p.dead)
				return new SpawnResult { Log = "nothing spawned: the player is gone or dead" };
			if (stages.Count == 0)
				return new SpawnResult { Log = "nothing spawned: no boss chosen" };
			bool respectEnrage = CheatsConfig.Get?.RespectBossEnrage == true;
			var done = new List<string>();
			var notes = new List<(string Name, string Why)>();   // what did not appear, and what this option cannot hide
			foreach (BossStage stage in stages)
			{
				string missing = Missing(stage, p);
				if (missing != null)
				{
					notes.Add((stage.Name, missing));
					done.Add($"{stage.Id}: skipped, {missing}");
					continue;
				}
				Groups.BeginSummon(stage);
				var threw = new List<string>();
				int made;
				try
				{
					foreach (BossFightHere.SpawnRequest r in BossFightHere.Requests(new[] { stage }))
					{
						try { NPC.SpawnOnPlayer(Main.myPlayer, r.Type); }   // Terraria's own summon path, for every boss
						catch (Exception e) { threw.Add($"{r.Type} threw {e.Message}"); }
					}
				}
				finally
				{
					made = Groups.EndSummon();
				}
				if (made == 0)
					notes.Add((stage.Name, "did not appear (Terraria's summon found no place for it, or one is already alive)"));
				else if (!respectEnrage)
					foreach (int core in stage.Cores)
					{
						string cannot = BossEnvironment.Uncovered(core, p.position.Y, Main.maxTilesY);   // the two enrages the lie cannot hide are said, not hidden
						if (cannot != null)
						{
							notes.Add((stage.Name, cannot));
							break;
						}
					}
				done.Add($"{stage.Id}: SpawnOnPlayer made {made} NPC(s){(made > 0 ? ", shown their home while they live" : "")}{(threw.Count > 0 ? " [" + string.Join("; ", threw) + "]" : "")}");
			}
			string notice = BossFightHere.Notice(notes);
			return new SpawnResult
			{
				Log = $"{stages.Count} boss(es) asked the way Terraria summons them, without an arena, a run or a screen: {string.Join("; ", done)}; " +
				      (respectEnrage ? "biome/time enrage respected (Cheats)" : "shown their home environment while they fight (Cheats > Respect boss biome/time enrage is off)") +
				      (notice != null ? "; " + notice : ""),
				Problem = notes.Count > 0,
			};
		}

		public override void PostUpdateNPCs()
		{
			if ((Groups.Count == 0 && Members.Count == 0) || Main.GameUpdateCount % 10 != 0)
				return;
			Groups.Prune(id => Members.TryGetValue(id, out NPC n) && n.active && n.whoAmI >= 0 && n.whoAmI < Main.maxNPCs && ReferenceEquals(Main.npc[n.whoAmI], n) ? n.type : -1);
			if (Members.Count == 0)
				return;
			var stale = new List<int>();
			foreach (int id in Members.Keys)
				if (!Groups.IsMember(id))
					stale.Add(id);
			foreach (int id in stale)
				Members.Remove(id);
		}

		public override void OnWorldLoad() => Reset();

		public override void OnWorldUnload() => Reset();

		private static void Reset()
		{
			Groups.Clear();
			Members.Clear();
		}
	}

	/// <summary>Reports every NPC spawn to <see cref="BossHere"/> (the identity of the pause menu's bosses); costs one comparison when no summon is on.</summary>
	public sealed class BossHereNpc : GlobalNPC
	{
		public override void OnSpawn(NPC npc, IEntitySource source) => BossHere.NoteSpawn(npc, source);
	}
}
