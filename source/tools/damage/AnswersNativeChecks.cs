// SPDX-License-Identifier: GPL-3.0-or-later
using MeleeTerraria.Common.Combat;
using MeleeTerraria.Common.Engine;

// Task ans-grab, row 108, on the real engine (synthetic test, no game). Not part of the mod (tools/** is removed from its build):
// run_answers_native.py copies it next to a private copy of native-patch/harness/DeflectSeamTest and calls AnswerChecks after the
// harness's own checks. What DeflectBridge sends for Ness: the absorb notice with DeflectPolicy.AbsorbCounts(8) (= 0: Melee's reaction,
// no damage-based heal) and one fixed heal (DeflectPolicy.MagnetHealHp / MagnetHealPercent) through mtb_queue_heal with the Kirby source
// type and the PSI Magnet's own receipt key (high byte 3), as HealMagnet builds it. Whatever the absorbed damage (1 or 40 %), Ness
// heals exactly 25 HP under stamina rules or 10 % under percent rules, once per projectile.
namespace DeflectSeamTest;

static partial class Program
{
	static void AnswerChecks(Session s)
	{
		foreach (bool stamina in new[] { false, true })
		foreach (float incoming in new[] { 1f, 40f })
		{
			s.BeforeCreate = api => { var match = new Native.Match { Size = 32, MatchKind = 1, Stocks = 1, RulesMode = stamina ? 1 : 0, StartHp = 150, EndPolicy = 1 }; return api.SetMatch(ref match); };
			s.Begin(CssNess, -1, 0f, 0f);
			s.BeforeCreate = null;
			Hit(s, 0, 60f, 10f, 5f, HiContact, baseKb: 0, growth: 0);
			for (int i = 0; i < 90; i++) s.Step(default, default);
			UntilFlag(s, 0, DeflectNative.FlagAbsorb, _ => DownB);
			var st = s.Api.S(0); var hp = s.Api.Match(0); var hs = s.Api.Heal(0);
			int rc = Notify(s, Deflect(s, 0, DeflectNative.KindAbsorb, incoming, st.PosX - 6f, st.PosY + 6f, 2f,
				counts: DeflectPolicy.AbsorbCounts(8)));
			var q = new Native.HealRequest { Size = 48, Version = 1, Generation = hs.Generation, Frame = hs.Frame,
				Slot = 0, Life = hs.Life, SourceLo = 123, SourceHi = 3u << 24, SourceType = 1,
				AmountStamina = DeflectPolicy.MagnetHealHp, AmountPercent = DeflectPolicy.MagnetHealPercent };
			int heal = s.Api.QueueHeal(ref q), duplicate = s.Api.QueueHeal(ref q);
			for (int i = 0; i < 40; i++) s.Step(DownB, default);
			var after = s.Api.S(0); var hpAfter = s.Api.Match(0);
			Check($"row 108: a fixed heal, once, whatever was absorbed ({incoming} %), {(stamina ? "stamina: +25 HP" : "percent: -10 %")}",
				rc == 0 && heal == 1 && duplicate == 3
				&& (stamina ? hpAfter.HpLeft == hp.HpLeft + 25 : Math.Abs(after.Percent - (st.Percent - 10)) < 0.01f)
				&& s.Api.DS(0).AbsorbedCounted == 0,
				$"notify {rc}, heal {heal}, duplicate {duplicate}, percent {st.Percent}->{after.Percent}, HP {hp.HpLeft}->{hpAfter.HpLeft}");
		}
	}
}
