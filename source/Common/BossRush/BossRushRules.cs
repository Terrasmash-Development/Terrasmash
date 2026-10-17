// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using MeleeTerraria.Common.UI.Css;

namespace MeleeTerraria.Common.BossRush
{
	/// <summary>
	/// v2.1 (user request 2026-10-15): the rules the engine plays in a boss rush. Stock = Melee's stock rules on the anchor
	/// (percent damage, knockback, KO at the blast zones; the engine owns the stocks and its own respawn platform; the lives are
	/// the stocks). Stamina = Melee's Stamina rules as TerrasmashMode.Stamina applies them (gmstamina.c: HP from 150 down, KO at
	/// 0 HP; the anchor's blast zones KO too, as in Melee's Stamina Mode; the host keeps the lives and the 3 s respawn).
	/// </summary>
	public enum BossRushMode { Stock = 0, Stamina = 1 }

	/// <summary>
	/// Boss Rush's own Custom Rules (user request 2026-10-15, v2: "spawneabas con los settings de Terrasmash"): the lives
	/// (stock) of every human, at most <see cref="MaxStock"/>, 3 by default; how many lives come back after each boss
	/// defeated (<see cref="Regain"/>, 1 by default, 0 = none), never above the stock; and v2.1's <see cref="Mode"/> (Stock by
	/// default). No HP option: Melee's Stamina has one HP value, 150 (its menu offers nothing else: TerrasmashModes.StaminaHpDefault,
	/// ModesConfig.StaminaHp). Edited on the Boss Rush screen, kept with the player like Melee's Custom Rules (CssPlayer), carried
	/// by the plan (BossRushPlan). Terraria-free.
	/// </summary>
	public sealed class BossRushRules
	{
		/// <summary>Regain's "All" value: after each boss every life comes back (refill to Lives). The default (user answer 111, 2026-10-15).</summary>
		public const int RegainAll = -1;
		public const int MinStock = 1, MaxStock = 9, DefaultStock = 3, DefaultRegain = RegainAll;
		public const BossRushMode DefaultMode = BossRushMode.Stock;

		private int _stock = DefaultStock, _regain = DefaultRegain;

		/// <summary>v2.1: the engine's rules of the run (Stock by default: the user's "the one where they launch you with knockback").</summary>
		public BossRushMode Mode = DefaultMode;

		public bool Stamina => Mode == BossRushMode.Stamina;

		/// <summary>Lives per human at the start of the run (1..9).</summary>
		public int Stock
		{
			get => _stock;
			set { _stock = Math.Clamp(value, MinStock, MaxStock); if (_regain > _stock) _regain = _stock; }
		}

		/// <summary>
		/// Lives regained by every human after each boss defeated: <see cref="RegainAll"/> (refill to Lives, the default) or 0..Stock
		/// (the total never exceeds Stock). Any negative value saved means All.
		/// </summary>
		public int Regain
		{
			get => _regain;
			set => _regain = value < 0 ? RegainAll : Math.Clamp(value, 0, _stock);
		}

		public bool RegainIsAll => _regain < 0;

		/// <summary>The lives that come back after a boss, as a number (All = the stock).</summary>
		public int EffectiveRegain => RegainIsAll ? _stock : _regain;

		public static string RegainName(int regain) => regain < 0 ? "All" : regain == 0 ? "Off" : regain.ToString();

		/// <summary>The music choice (user decision G13/U16): true = the Smash song keeps playing over the bosses.</summary>
		public bool SmashMusicWins;

		/// <summary>
		/// hotfix-bossrush (items 3 and 4): the Smash song of the run when the Smash song plays (Boss Rush Rules > Smash Songs): Random,
		/// or one or several chosen songs, a song plays until it ends and then another follows (br-music-font); Final Destination only by default. The other modes keep
		/// CssConfig.SmashFightSong.
		/// </summary>
		public SongPicks Songs = new();

		/// <summary>v2: Terraria's own bosses take part (the "Terraria" section); off = a run of mod bosses only.</summary>
		public bool IncludeVanilla = true;

		public BossRushRules Clone() => new() { _stock = _stock, _regain = _regain, SmashMusicWins = SmashMusicWins, IncludeVanilla = IncludeVanilla, Mode = Mode, Songs = (Songs ?? new SongPicks()).Clone() };

		public static BossRushRules Defaults() => new();

		/// <summary>The rules of saved numbers (a player's save): out-of-range values are clamped, never refused; an unknown mode is the default.</summary>
		public static BossRushRules FromSaved(int stock, int regain, bool smashMusic, bool includeVanilla = true, int mode = (int)DefaultMode)
		{
			var r = new BossRushRules { Stock = stock };
			r.Regain = regain;
			r.SmashMusicWins = smashMusic;
			r.IncludeVanilla = includeVanilla;
			r.Mode = ModeOf(mode);
			return r;
		}

		/// <summary>hotfix-bossrush (item 4): the saved songs (CssPlayer's cssBossRushSongRandom / cssBossRushSongs); a save without them keeps the default, Final Destination only.</summary>
		public BossRushRules WithSavedSongs(bool hasSongs, bool random, string files)
		{
			Songs = new SongPicks();
			if (hasSongs)
			{
				Songs.Random = random;
				Songs.SetFiles(files);
			}
			return this;
		}

		/// <summary>A saved number as a mode: 1 = Stamina, anything else = Stock (the default).</summary>
		public static BossRushMode ModeOf(int saved) => saved == (int)BossRushMode.Stamina ? BossRushMode.Stamina : BossRushMode.Stock;

		/// <summary>The Boss Rush save layout CssPlayer writes: 1 = v2 (Regain 0..Lives, 1 by default), 2 = v2.1 (Regain All or 0..Lives, Mode).</summary>
		public const int SaveVersion = 2;

		/// <summary>
		/// The Regain a save gives back: from version 2 on, the saved value; a v2 save (no version) gets the new default, All: its
		/// Regain 1 was that build's default, never a choice its screen offered, and every other saved choice is kept.
		/// </summary>
		public static int SavedRegain(int version, bool hasRegain, int saved) => version >= 2 && hasRegain ? saved : DefaultRegain;

		public static string ModeName(BossRushMode m) => m == BossRushMode.Stamina ? "Stamina" : "Stock";

		public override string ToString() => $"{ModeName(Mode)}, lives {Stock}, regain {RegainName(Regain)} per boss, music {(SmashMusicWins ? "Smash" : "Terraria")} (Smash songs {Songs}), Terraria bosses {(IncludeVanilla ? "on" : "off")}";
	}

	/// <summary>How one engine slot reads under a mode (the raw numbers come from mtb_read_slot_match). Terraria-free.</summary>
	public readonly struct SlotStanding
	{
		/// <summary>Not standing now (KO'd, coming back, or out).</summary>
		public readonly bool Down;
		/// <summary>The engine itself brings the fighter back (Stock: Melee's own respawn after a stock loss).</summary>
		public readonly bool ComingBack;
		/// <summary>No life left as far as the engine knows (Stock: eliminated; Stamina: the one HP life gone).</summary>
		public readonly bool Out;
		public SlotStanding(bool down, bool comingBack, bool @out) { Down = down; ComingBack = comingBack; Out = @out; }
		public override string ToString() => Out ? "out" : ComingBack ? "coming back" : Down ? "down" : "standing";
	}

	/// <summary>
	/// The order of a run (user answers 110, 119 and 120, 2026-10-15; v2.2): Terraria's bosses keep their progression order; a
	/// mod boss goes by its detected progression (ModdedProgression) when one exists, else by its life against the next Terraria
	/// boss (comparable lives within <see cref="DefaultTolerancePercent"/> %, the setting ModesConfig.BossRushLifeTolerancePercent,
	/// -> a fair coin says who goes first and the other fights right after; nobody is dropped). See <see cref="Order"/>. The life
	/// of a Terraria boss is its core NPC's Classic max life (BossRushRoster, from the decompile), the same measure the mod
	/// catalog uses. One method, so the policy is easy to change. Terraria-free.
	/// </summary>
	public static class BossRushRunBuilder
	{
		public const int DefaultTolerancePercent = 25, MaxTolerancePercent = 200;

		/// <summary>Two lives are "at the same step": the higher is at most the lower x (1 + tolerance %).</summary>
		public static bool Comparable(int lifeA, int lifeB, int tolerancePercent)
		{
			int lo = Math.Min(lifeA, lifeB), hi = Math.Max(lifeA, lifeB);
			if (lo <= 0)
				return hi <= 0;
			double t = Math.Clamp(tolerancePercent, 0, MaxTolerancePercent) / 100.0;
			return hi <= lo * (1.0 + t) + 1e-9;
		}

		/// <summary>The stages from the lowest to the highest life (a stable sort: ties keep the given order).</summary>
		public static List<BossStage> ByLife(IEnumerable<BossStage> stages)
		{
			var list = new List<BossStage>();
			if (stages == null)
				return list;
			foreach (BossStage s in stages)
				if (s != null)
					list.Add(s);
			// insertion sort: stable, and the lists are short
			for (int i = 1; i < list.Count; i++)
			{
				BossStage s = list[i];
				int j = i - 1;
				while (j >= 0 && list[j].LifeMax > s.LifeMax) { list[j + 1] = list[j]; j--; }
				list[j + 1] = s;
			}
			return list;
		}

		/// <summary>One boss's place in the run and why (v2.2: logged per boss).</summary>
		public struct Placement
		{
			public BossStage Stage;
			/// <summary>The sort key on Boss Checklist's progression scale (a Terraria boss: its own; a mod boss: detected, or derived from its life).</summary>
			public float Key;
			public bool Vanilla, Detected, Coin;
			public string How;
		}

		/// <summary>
		/// v2.2 (user answers 119-120, 2026-10-15): the run's order. Terraria's bosses always keep their progression order (never
		/// re-sorted). A mod boss with a DETECTED progression (BossStage.Progression: Boss Checklist's registration or the bestiary
		/// order, see ModdedProgression) goes where that value falls among them; a value equal to a chosen Terraria boss's: Terraria
		/// first, always (v2.3, user answer 124), the mod boss right after. A mod boss WITHOUT one falls back to its life against the next
		/// Terraria boss of the ladder whose life reaches it: comparable lives (within <paramref name="tolerancePercent"/>) -> the
		/// coin says who goes first, the other right after; a lower life -> right before it; a life above every Terraria boss -> after
		/// the last one, by life. Nobody chosen is ever dropped. Terraria off: the mod bosses alone, placed on the roster's ladder
		/// the same way (the <paramref name="ladder"/>, BossRushRoster.Default by default). <paramref name="coin"/>: true = the Terraria
		/// boss first (a seeded Random in the game, the seed in the log). <paramref name="placements"/> (optional) says per boss how
		/// it was placed; <paramref name="log"/> (optional) gets one line per boss.
		/// </summary>
		public static List<BossStage> Order(IReadOnlyList<BossStage> vanilla, IReadOnlyList<BossStage> modded, bool includeVanilla,
		                                    int tolerancePercent, Func<bool> coin, List<string> log = null, List<Placement> placements = null,
		                                    IReadOnlyList<BossStage> ladder = null)
		{
			var van = new List<BossStage>();
			if (includeVanilla && vanilla != null)
				foreach (BossStage s in vanilla)
					if (s != null)
						van.Add(s);
			// the ladder: the chosen Terraria bosses, or the roster when Terraria sits out (its steps are then not played)
			IReadOnlyList<BossStage> steps = van.Count > 0 ? van : (ladder ?? BossRushRoster.Default);
			bool played = van.Count > 0;
			var mods = new List<BossStage>();
			if (modded != null)
				foreach (BossStage s in modded)
					if (s != null && s.Available)
						mods.Add(s);
			mods = ByLife(mods);
			// R2 (review R1, finding 5): the run is BUILT around each ladder step as one contiguous group, so a coin's winner and
			// loser are always adjacent (nothing else inside a group's chain). Per step i: [before: detected progressions under the
			// step's, by progression] [lower: the life fallback under the step's life, by life] [the chain: coin winners..., the
			// step, coin losers...] [equal: detected progressions equal to the step's, by life]. Competitors of one step join the
			// chain in life order: a mod boss that wins its coin goes right before everything placed so far, a loser right after
			// it; so every coin pair is adjacent to the Terraria side of the chain and never separated by a stranger.
			// R3 (review R2, finding 4): each Terraria step takes at most ONE coin pair. The mod bosses without a progression whose
			// life is comparable to a step's compete for it; only the one whose life is CLOSEST to the step's (a tie: the lower life)
			// gets the coin (winner then loser, adjacent, nothing between); the others go by life before (lower life) or after
			// (higher life) that pair, with no coin. Per step i the group is: [before: detected progressions under the step's, by
			// progression] [lower: the life fallback under the step's life] [unpaired competitors with a lower life] [the pair: winner,
			// loser] [unpaired competitors with a higher life] [equal: detected progressions equal to the step's].
			int n = steps.Count;
			var before = new List<Placement>[n + 1];
			var lower = new List<Placement>[n + 1];
			var competitors = new List<Placement>[n + 1];
			var equal = new List<Placement>[n + 1];
			for (int i = 0; i <= n; i++) { before[i] = new(); lower[i] = new(); competitors[i] = new(); equal[i] = new(); }
			foreach (BossStage m in mods)
			{
				var p = new Placement { Stage = m, Vanilla = false };
				if (m.HasProgression)
				{
					p.Detected = true;
					p.Key = m.Progression;
					int at = n;
					bool same = false;
					for (int i = 0; i < n; i++)
					{
						if (!steps[i].HasProgression) continue;
						if (Math.Abs(steps[i].Progression - m.Progression) < 1e-4f) { at = i; same = true; break; }
						if (steps[i].Progression > m.Progression) { at = i; break; }
					}
					if (same)
					{
						// v2.3 (user answer 124): an equal progression puts the Terraria boss first, always; no coin here
						p.How = $"progression {m.Progression} ({m.ProgressionSource}) = {steps[at].Name}'s: Terraria first, this one right after";
						equal[at].Add(p);
					}
					else
					{
						p.How = $"progression {m.Progression} ({m.ProgressionSource})";
						before[at].Add(p);
					}
				}
				else
				{
					// the life fallback: the first Terraria boss of the ladder (progression order) whose life reaches this one
					int at = -1;
					bool comparable = false;
					for (int i = 0; i < n; i++)
					{
						if (Comparable(steps[i].LifeMax, m.LifeMax, tolerancePercent)) { at = i; comparable = true; break; }
						if (steps[i].LifeMax >= m.LifeMax) { at = i; break; }
					}
					if (at < 0)
					{
						BossStage last = n > 0 ? steps[n - 1] : null;
						p.Key = (last != null && last.HasProgression ? last.Progression : n) + 1f;
						p.How = $"no progression; life {m.LifeMax} above every Terraria boss: after {(last != null ? last.Name : "them")}, by life";
						lower[n].Add(p);
					}
					else if (comparable)
					{
						p.Key = steps[at].HasProgression ? steps[at].Progression : at;
						competitors[at].Add(p);   // the coin is decided per step below, in life order
					}
					else
					{
						p.Key = (steps[at].HasProgression ? steps[at].Progression : at) - 0.002f;
						p.How = $"no progression; life {m.LifeMax} under {steps[at].Name}'s {steps[at].LifeMax}: right before it";
						lower[at].Add(p);
					}
				}
			}
			var run = new List<BossStage>(van.Count + mods.Count);
			void Emit(Placement p)
			{
				run.Add(p.Stage);
				placements?.Add(p);
				log?.Add($"{run.Count}. {p.Stage.Name} ({p.Stage.LifeMax} HP, key {p.Key:0.###}): {p.How}");
			}
			static int ByKeyThenLife(Placement x, Placement y) { int c = x.Key.CompareTo(y.Key); return c != 0 ? c : x.Stage.LifeMax.CompareTo(y.Stage.LifeMax); }
			for (int i = 0; i < n; i++)
			{
				before[i].Sort(ByKeyThenLife);
				foreach (Placement p in before[i]) Emit(p);
				foreach (Placement p in lower[i]) Emit(p);       // already in life order (mods is)
				// the one coin pair of this step: the competitor closest in life (a tie: the lower life, first in the life order)
				BossStage step = steps[i];
				int paired = -1;
				for (int k = 0; k < competitors[i].Count; k++)
					if (paired < 0 || Math.Abs(competitors[i][k].Stage.LifeMax - step.LifeMax) < Math.Abs(competitors[i][paired].Stage.LifeMax - step.LifeMax))
						paired = k;
				bool terrariaFirst = true;
				if (paired >= 0)
				{
					Placement p = competitors[i][paired];
					terrariaFirst = coin?.Invoke() ?? true;
					p.Coin = true;
					p.Key = (step.HasProgression ? step.Progression : i) + (terrariaFirst ? 0.001f : -0.001f);
					p.How = $"no progression; life {p.Stage.LifeMax} comparable to {step.Name}'s {step.LifeMax} and the closest of {competitors[i].Count}: the coin says {(terrariaFirst ? step.Name : p.Stage.Name)} first, the other right after";
					competitors[i][paired] = p;
				}
				for (int k = 0; k < competitors[i].Count; k++)
				{
					if (k == paired) continue;
					Placement p = competitors[i][k];
					bool after = p.Stage.LifeMax > step.LifeMax;
					p.Key = (step.HasProgression ? step.Progression : i) + (after ? 0.002f : -0.002f);
					p.How = $"no progression; life {p.Stage.LifeMax} comparable to {step.Name}'s {step.LifeMax} but not the closest: {(after ? "after" : "before")} the coin pair, no coin";
					competitors[i][k] = p;
				}
				float stepKey = step.HasProgression ? step.Progression : i;
				foreach (Placement p in competitors[i]) if (!p.Coin && p.Key < stepKey) Emit(p);   // the unpaired with a lower life: before the pair
				if (paired >= 0 && !terrariaFirst) Emit(competitors[i][paired]);
				if (played)
					Emit(new Placement { Stage = step, Key = stepKey, Vanilla = true, How = "Terraria's progression order" });
				if (paired >= 0 && terrariaFirst) Emit(competitors[i][paired]);
				foreach (Placement p in competitors[i]) if (!p.Coin && p.Key > stepKey) Emit(p);   // the unpaired with a higher life: after the pair
				foreach (Placement p in equal[i]) Emit(p);       // life order
			}
			// the tail, after the last step: detected progressions beyond it and the lives above every Terraria boss, by key then life
			var tail = new List<Placement>(before[n]);
			tail.AddRange(lower[n]);
			tail.Sort(ByKeyThenLife);
			foreach (Placement p in tail) Emit(p);
			return run;
		}
	}

	/// <summary>The lives of the run's humans, as pure arithmetic (BossRushSystem applies it by engine slot). Terraria-free.</summary>
	public static class BossRushLives
	{
		/// <summary>A boss was defeated: every human regains <paramref name="regain"/> lives (negative = All: a refill), never above <paramref name="stock"/>.</summary>
		public static int AfterBossDefeated(int lives, int stock, int regain)
			=> regain < 0 ? Math.Max(1, stock) : Math.Clamp(lives + regain, 0, Math.Max(1, stock));

		/// <summary>A KO: one life less, never below 0.</summary>
		public static int AfterKo(int lives) => Math.Max(0, lives - 1);

		/// <summary>A player with no life left who just regained some comes back (the 3 s respawn is scheduled by the caller).</summary>
		public static bool RegainRevives(int livesBefore, int livesAfter) => livesBefore == 0 && livesAfter > 0;

		/// <summary>MtbSlotMatch.PlayerState values (Native.Modes.cs): alive, dead (coming back), respawn platform, eliminated.</summary>
		public const int StateAlive = 0, StateDead = 1, StateRebirth = 2, StateEliminated = 3;

		/// <summary>
		/// v2.1: one slot's standing under the run's mode. Stamina: a KO is the stamina KO at 0 HP (gmstamina.c) or the blast zones'
		/// KO of the one stamina life (dead / eliminated); the host keeps the lives and brings the fighter back, so nothing "comes
		/// back" by itself. Stock: a stock loss puts the fighter in the engine's own dead -> respawn platform cycle (coming back), and
		/// only the last stock gone (eliminated) is out.
		/// </summary>
		public static SlotStanding Read(BossRushMode mode, int playerState, bool staminaDead, int stocksLeft)
		{
			if (mode == BossRushMode.Stamina)
			{
				bool down = staminaDead || playerState == StateEliminated || playerState == StateDead;
				return new SlotStanding(down, false, down);
			}
			bool @out = playerState == StateEliminated || (stocksLeft <= 0 && playerState == StateDead);
			bool comingBack = !@out && playerState == StateDead;
			return new SlotStanding(@out || comingBack, comingBack, @out);
		}

		/// <summary>Stock mode: the lives are the engine's stocks (never negative).</summary>
		public static int LivesFromStocks(int stocksLeft) => Math.Max(0, stocksLeft);
	}
}
