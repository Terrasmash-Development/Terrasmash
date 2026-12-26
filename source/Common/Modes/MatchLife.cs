// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using MeleeTerraria.Common.Engine;

namespace MeleeTerraria.Common.Modes
{
	/// <summary>
	/// The life that a re-creation keeps (docs/DAMAGE_MODES.md, "Intento 2"). A resync (Terraria moved the player) and an arena
	/// recovery (the engine's memory ran out) both create the fighters again; attempt 1 treated each as a NEW match, so the stocks
	/// were refilled, the HP went back to 150 and a KO at 0 HP came back to life. This class remembers every slot as the last engine
	/// step left it (mtb_read_slot_match + the float percent) and, before the next creation, gives it back with mtb_set_slot_carry:
	/// the DLL then writes the stocks and the percent where the game keeps them and puts the fighter in the state it was in (alive,
	/// KO at 0 HP, back on the respawn platform, eliminated, Nana asleep).
	///
	/// It never decides what a NEW match is: the caller says so (<c>newMatch</c> of <see cref="WhyFresh"/>), and the rules, the fighter
	/// and the HP / stocks options of the snapshot must be the creation's, or the life is not kept.
	/// THIS FILE IS TERRARIA-FREE (a bench compiles it with Native.Modes.cs and MeleeCore.cs).
	/// </summary>
	public sealed class MatchLife
	{
		/// <summary>The most slots the engine has (mtb.h MTB_MAX_SLOTS).</summary>
		public const int MaxSlots = 4;

		private struct SlotLife
		{
			public bool Valid;
			public MeleeModesNative.MtbSlotMatch Sm;
			public float Percent;
		}

		private readonly SlotLife[] _slots = new SlotLife[MaxSlots];
		private bool _valid;
		// What the creation that the snapshot belongs to was.
		private int _rules, _kind = -1, _hp, _stocks;

		/// <summary>True when a snapshot is held (at least one step of the current fighters has been seen).</summary>
		public bool HasLife => _valid;

		/// <summary>Slots in the snapshot.</summary>
		public int Count
		{
			get
			{
				int n = 0;
				foreach (var s in _slots)
					n += s.Valid ? 1 : 0;
				return n;
			}
		}

		public void Forget()
		{
			_valid = false;
			Array.Clear(_slots, 0, _slots.Length);
		}

		/// <summary>
		/// After every engine step: slot 0 as the caller read it, the others read here (a slot the creation does not have is skipped).
		/// <paramref name="rules"/>, <paramref name="kind"/>, <paramref name="hp"/> and <paramref name="stocks"/> describe the creation
		/// these fighters come from.
		/// </summary>
		public void Keep(in MeleeModesNative.MtbSlotMatch slot0, float percent0, int rules, int kind, int hp, int stocks)
			=> Keep(true, slot0, percent0, ReadFromEngine, rules, kind, hp, stocks);

		/// <summary>terrarian-p1: one slot 1..3 as this step left it (false: the slot has no fighter, or no life to carry).</summary>
		public delegate bool SlotReader(int slot, out MeleeModesNative.MtbSlotMatch sm, out float percent);

		/// <summary>The DLL's own read of slots 1..3 (the R16 phantom victim has no life to carry).</summary>
		private static bool ReadFromEngine(int slot, out MeleeModesNative.MtbSlotMatch sm, out float percent)
		{
			sm = default;
			percent = 0f;
			if (MeleeCore.Hidden(slot))
				return false;
			if (MeleeModesNative.ReadSlotMatch(slot, out sm) < 0 || MeleeCore.ReadStateSlot(slot, out MtbFighterState st) < 0 || st.Exists == 0)
				return false;
			percent = st.Percent;
			return true;
		}

		/// <summary>
		/// terrarian-p1 (Astra review 3, H3 and H4): slot 0 is in the snapshot only when it exists (<paramref name="hasSlot0"/>); with slot
		/// 0 taken out for the Terrarian the partners' lives are still kept, so a re-creation that must give them back can.
		/// <paramref name="read"/> reads slots 1..3 (the DLL in the game, a fake in the tests).
		/// </summary>
		public void Keep(bool hasSlot0, in MeleeModesNative.MtbSlotMatch slot0, float percent0, SlotReader read, int rules, int kind, int hp, int stocks)
		{
			_slots[0] = hasSlot0 ? new SlotLife { Valid = true, Sm = slot0, Percent = percent0 } : default;
			for (int i = 1; i < MaxSlots; i++)
				_slots[i] = read != null && read(i, out var m, out float percent) ? new SlotLife { Valid = true, Sm = m, Percent = percent } : default;
			_valid = true;
			_rules = rules;
			_kind = kind;
			_hp = hp;
			_stocks = stocks;
		}

		/// <summary>
		/// terrarian-p1: the partners' lives with slot 0 out. For the Terrarian slot 0's life goes; with <paramref name="held"/> Terraria
		/// only holds P1's body, and his stocks and damage wait for the re-creation that brings him back.
		/// </summary>
		public void KeepWithoutSlot0(int rules, int kind, int hp, int stocks, bool held = false)
		{
			SlotLife slot0 = _slots[0];
			Keep(false, default, 0f, ReadFromEngine, rules, kind, hp, stocks);
			if (held)
				_slots[0] = slot0;
		}

		/// <summary>terrarian-p1: a copy of this snapshot (a Terrarian start keeps it while it tries a creation that may fail).</summary>
		public MatchLife Copy()
		{
			var c = new MatchLife();
			c.CopyFrom(this);
			return c;
		}

		/// <summary>terrarian-p1: this snapshot becomes <paramref name="other"/> (the life from before a failed Terrarian start).</summary>
		public void CopyFrom(MatchLife other)
		{
			if (other == null)
			{
				Forget();
				return;
			}
			Array.Copy(other._slots, _slots, MaxSlots);
			_valid = other._valid;
			_rules = other._rules;
			_kind = other._kind;
			_hp = other._hp;
			_stocks = other._stocks;
		}

		/// <summary>
		/// Why the creation about to happen must NOT get the snapshot's life, or null when it must. A new match (asked for by the mode,
		/// the arena anchor, the select screen or a new Terraria life), other rules, another fighter, or another HP / stocks option are
		/// fresh lives; so is any creation when there is nothing to keep or the DLL cannot carry.
		/// </summary>
		public string WhyFresh(bool newMatch, int rules, int kind, int hp, int stocks)
		{
			if (newMatch)
				return "a new match was asked for (mode, arena anchor, select screen, or a new Terraria life)";
			if (!_valid)
				return "no earlier life to keep";
			if (_rules != rules)
				return $"the rules changed ({_rules} -> {rules})";
			if (_kind != kind)
				return $"the fighter changed ({_kind} -> {kind})";
			if (_hp != hp || _stocks != stocks)
				return "the HP or stocks option changed";
			if (!MeleeModesNative.HasSlotCarry)
				return "this melee_core.dll has no mtb_set_slot_carry (an MTB v2.11 attempt-2 DLL is needed)";
			return null;
		}

		/// <summary>What the DLL is told for one slot: the field mapping of mtb.h MtbSlotCarry from mtb_read_slot_match.</summary>
		public static MeleeModesNative.MtbSlotCarry CarryFor(in MeleeModesNative.MtbSlotMatch sm, float percent)
			=> new MeleeModesNative.MtbSlotCarry
			{
				Size = MeleeModesNative.SlotCarrySize,
				Stocks = Math.Clamp(sm.StocksLeft, 0, 99),
				State = sm.PlayerState,
				StaminaDead = sm.StaminaDead != 0 ? 1 : 0,
				Percent = Sane(percent),
				SubPercent = sm.SubExists != 0 ? Sane(sm.SubPercent) : -1f,
				SubState = sm.SubExists != 0 ? (sm.SubAsleep != 0 ? 1 : 0) : -1,
			};

		/// <summary>
		/// Between mtb_set_slot / mtb_set_match and mtb_create_fighters: gives each slot of the snapshot back (mtb_set_slot_carry).
		/// Returns how many slots the DLL accepted; <paramref name="log"/> gets one line per slot.
		/// </summary>
		public int Apply(Action<string> log)
		{
			int n = 0;
			for (int slot = 0; slot < MaxSlots; slot++)
			{
				if (!_slots[slot].Valid)
					continue;
				var c = CarryFor(_slots[slot].Sm, _slots[slot].Percent);
				int rc = MeleeModesNative.SetSlotCarry(slot, ref c);
				if (rc >= 0)
				{
					n++;
					log?.Invoke($"[modes] re-creation keeps slot {slot}'s life: {c.Stocks} stock(s), {c.Percent:F2} %, " +
					            $"{MeleeModesNative.DescribeState(c.State)}{(c.StaminaDead != 0 ? " (stamina KO)" : "")}" +
					            (c.SubState >= 0 ? $", second fighter {c.SubPercent:F2} %{(c.SubState == 1 ? " asleep" : "")}" : ""));
				}
				else if (slot == 0)
				{
					log?.Invoke($"[modes] mtb_set_slot_carry(0) refused ({MeleeModesNative.Describe(rc)}): a fresh life");
				}
			}
			return n;
		}

		private static float Sane(float percent)
			=> float.IsFinite(percent) ? Math.Clamp(percent, 0f, 999f) : 0f;

		/// <summary>
		/// Boss Rush v2.1 (Stock mode, lives regained per boss): the slot's numbers with <paramref name="add"/> stocks more, never
		/// above <paramref name="max"/>. The state is kept (an eliminated slot stays eliminated with its new stocks: the boss rush's
		/// own respawn brings it back, as in its Stamina mode). Pure: the tests prove it; <see cref="AddStocks"/> applies it to the
		/// snapshot before the carried re-creation.
		/// </summary>
		public static MeleeModesNative.MtbSlotMatch WithStocksAdded(in MeleeModesNative.MtbSlotMatch sm, int add, int max)
		{
			MeleeModesNative.MtbSlotMatch r = sm;
			int stocks = Math.Clamp(sm.StocksLeft, 0, 99);
			int target = Math.Clamp(stocks + Math.Max(0, add), 0, Math.Max(1, max));
			if (target > stocks)
				r.StocksLeft = target;
			return r;
		}

		/// <summary>
		/// br-rounds-results (Boss Rush, between two bosses): the slot's numbers for a new round. The fighter is alive again (a slot that
		/// was down, on the respawn platform or knocked out comes back), its damage is 0 (Stock: the percent; Stamina: the damage that
		/// makes the HP, so the HP is full), no stamina KO, its second fighter awake with 0, and at least one stock when it comes back.
		/// The stocks are otherwise the slot's own: the lives a boss rush gives back are the run's rule (<see cref="WithStocksAdded"/>,
		/// applied when the boss died), never added again here. Pure: the tests prove it; <see cref="ResetForNewRound"/> applies it.
		/// </summary>
		public static MeleeModesNative.MtbSlotMatch WithRoundReset(in MeleeModesNative.MtbSlotMatch sm)
		{
			MeleeModesNative.MtbSlotMatch r = sm;
			r.PlayerState = MeleeModesNative.StateAlive;
			r.StaminaDead = 0;
			r.DamageInt = 0;
			r.HpLeft = r.HpMax;
			r.StocksLeft = Math.Clamp(Math.Max(1, sm.StocksLeft), 1, 99);
			if (r.SubExists != 0)
			{
				r.SubPercent = 0f;
				r.SubAsleep = 0;
				r.SubStaminaDead = 0;
			}
			return r;
		}

		/// <summary>The slot's snapshot as it stands (false when it holds none): for the tests and the log.</summary>
		internal bool TryGet(int slot, out MeleeModesNative.MtbSlotMatch sm, out float percent)
		{
			sm = default;
			percent = 0f;
			if (slot < 0 || slot >= MaxSlots || !_slots[slot].Valid)
				return false;
			sm = _slots[slot].Sm;
			percent = _slots[slot].Percent;
			return true;
		}

		/// <summary>
		/// br-rounds-results: the snapshot for a new round (see <see cref="WithRoundReset"/>) for every slot <paramref name="comesBack"/>
		/// accepts (a slot with no life left stays as it is: eliminated). The next carried creation then gives each such fighter a fresh
		/// body on the stage with the stocks it has. Returns how many slots were reset.
		/// </summary>
		public int ResetForNewRound(Func<int, bool> comesBack)
		{
			int n = 0;
			for (int slot = 0; slot < MaxSlots; slot++)
			{
				if (!_slots[slot].Valid || (comesBack != null && !comesBack(slot)))
					continue;
				SlotLife s = _slots[slot];
				s.Sm = WithRoundReset(in s.Sm);
				s.Percent = 0f;
				_slots[slot] = s;
				n++;
			}
			return n;
		}

		/// <summary>Adds stocks to every slot of the snapshot (see <see cref="WithStocksAdded"/>); returns how many slots changed.</summary>
		public int AddStocks(int add, int max)
		{
			int n = 0;
			for (int slot = 0; slot < MaxSlots; slot++)
			{
				if (!_slots[slot].Valid)
					continue;
				var before = _slots[slot].Sm;
				var after = WithStocksAdded(in before, add, max);
				if (after.StocksLeft != before.StocksLeft)
				{
					_slots[slot].Sm = after;
					n++;
				}
			}
			return n;
		}
	}

	/// <summary>
	/// terrarian-p1 (Astra review 3, H4): one engine step with slot 0 taken out (P1 plays the Terrarian next to partners). What the
	/// partners need from the host does not depend on slot 0: under Percent rules their own KO at the threshold (the host's, as in
	/// Terrasmash's percent variant: MeleeModes.NotePlannedOverThreshold), and always their life for a re-creation that must give it
	/// back. With slot 0 a fighter the normal step does both; this is the step without it (never both on one step).
	/// </summary>
	public static class DetachedStep
	{
		public static void Run(bool percentRules, Action notePartnersOverThreshold, Action keepPartnersLife)
		{
			if (percentRules) // tp1-percent
				notePartnersOverThreshold?.Invoke();
			keepPartnersLife?.Invoke(); // tp1-keep-partners
		}
	}
}
