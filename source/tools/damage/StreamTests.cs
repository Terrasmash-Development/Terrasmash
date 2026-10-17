// SPDX-License-Identifier: GPL-3.0-or-later
using MeleeTerraria.Common.Combat;
using MeleeTerraria.Common.Engine;

// boss-hits-debuffs-team (user 2026-10-15: "el fuego de los gemelos tampoco hace daño y varios jefes de Calamity tampoco hacen daño"): the hit
// arbiter's rules for STREAMS and CONTINUOUS BEAMS (HitBridgeLogic.IsContinuous, HitTickBrain.ContinuousRehitFrames), compiled from the real
// HitBridgeLogic.cs, Terraria-free. Suite streams-new (run_private.py); the controls streams-* put the old rule back in the real source and
// must fail here. A synthetic test: the "engine" applies every queued hit at the next step; no game, no Terraria, no DLL.
static class StreamTests
{
	static int checks, failed;
	static void Check(bool ok, string name) { checks++; if (!ok) { failed++; Console.WriteLine("FAIL " + name); } }

	const float BodyKb = 7f, ProjectileKb = 4.5f;   // the arbiter keeps the most knockback: an enemy's body beats a flame
	static uint _serial = 1000;

	/// <summary>A new flame of the Twins' stream (a new instance each time, as the boss spits one every few ticks).</summary>
	static HitSourceId Flame(int whoAmI = 5) => HitSourceId.Projectile(whoAmI, _serial++, -1, continuous: true);

	/// <summary>
	/// One human victim over <paramref name="frames"/> frames: every frame the engine step first resolves the hit queued the frame before (applied,
	/// unless <paramref name="fate"/> says otherwise), then the tick's hits are offered and one is queued. Returns the hits that LANDED, by frame.
	/// </summary>
	static List<(uint Frame, HitSourceId Src)> Run(HitTickBrain brain, int frames, Func<uint, IEnumerable<(HitSourceId Id, float Kb)>> offers,
	                                               Func<HitSourceId, string> fate = null, uint first = 1)
	{
		var landed = new List<(uint, HitSourceId)>();
		var st = new MtbHitStats();
		HitSourceId inFlight = default;
		int Queue(ref MtbIncomingHit h) => 0;
		for (uint f = first; f < first + frames; f++)
		{
			if (brain.InFlight)
			{
				st.Queued++;
				switch (fate?.Invoke(inFlight) ?? "applied")
				{
					case "intangible": st.Intangible++; break;
					case "shield": st.Shielded++; st.ShieldRecorded++; break;
					default: st.Applied++; break;
				}
				if (brain.Resolve(st, f) == HitTickBrain.Fate.Applied)
					landed.Add((f, inFlight));
			}
			foreach (var (id, kb) in offers(f))
				brain.Offer(id, new MtbIncomingHit { Damage = 15, Flags = HitBridgeNative.HiProjectile }, kb, 60, f, 5);
			var res = brain.Flush(f, Queue, st);
			if (res.Queued)
				inFlight = res.Winner;
		}
		return landed;
	}

	static HitTickBrain Human() => new(64) { ProtectsAllSources = true, NpcHitInvulnerabilityFrames = 120 };

	static int Main()
	{
		Classifier();
		Stream();
		StreamAndBody();
		CursedFlame();
		Balls();
		Beam();
		Shield();
		Minute();
		StandIn();
		Header();
		Refusal();
		Console.WriteLine($"STREAM TESTS {checks - failed}/{checks}, failures {failed}");
		return failed == 0 ? 0 : 1;
	}

	// ---- which projectiles are streams or beams (vanilla list + a mod line hit; a ball is never one, even outside its box)
	static void Classifier()
	{
		const int Mod = HitBridgeLogic.VanillaProjectileCount;   // a mod type: at ProjectileID.Count, not a vanilla ball
		Check(HitBridgeLogic.IsContinuous(-1, 23, 101, false), "EyeFire (101: penetrate -1, aiStyle 23) is a stream, even inside its box");
		Check(HitBridgeLogic.IsContinuous(-1, 23, 188, true), "FlamesTrap (188, aiStyle 23) too");
		Check(HitBridgeLogic.IsContinuous(-1, 8, 96, false), "CursedFlameHostile (96: penetrate -1, aiStyle 8) is a stream");
		Check(!HitBridgeLogic.IsContinuous(-1, 0, Mod, false), "Calamity's IceBlast (penetrate -1, its box) is a ball");
		Check(HitBridgeLogic.IsContinuous(-1, 0, Mod, true), "Calamity's BrimstoneRay (mod id, penetrate -1, a line hit outside its 10x10 box) is a beam");
		Check(!HitBridgeLogic.IsContinuous(-1, 0, Mod + 1, false), "a mod projectile whose hit is not a line (its box, or its old positions) is a ball");
		Check(HitBridgeLogic.IsContinuous(-1, 84, 455, false), "PhantasmalDeathray (455) is a beam even when its origin box overlaps the fighter");
		Check(HitBridgeLogic.IsContinuous(-1, 84, 537, true), "StardustSoldierLaser (537, aiStyle 84) is a beam");
		Check(HitBridgeLogic.IsContinuous(-1, 136, 687, true), "DD2BetsyFlameBreath (687) is a beam");
		Check(HitBridgeLogic.IsContinuous(-1, 180, 923, false), "FairyQueenSunDance (923) is a beam even inside its anchor box");
		Check(!HitBridgeLogic.IsContinuous(-1, 1, 686, true), "DD2BetsyFireball (686, penetrate -1, aiStyle 1) is a ball even when the hit falls outside its box");
		Check(!HitBridgeLogic.IsContinuous(-1, 1, 686, false), "DD2BetsyFireball inside its box is a ball");
		Check(!HitBridgeLogic.IsContinuous(-1, 86, 464, true), "CultistBossIceMist (464) is a ring, not a beam, even outside its 60x60 box");
		Check(!HitBridgeLogic.IsContinuous(3, 1, 83, false) && !HitBridgeLogic.IsContinuous(3, 1, 100, true), "EyeLaser / DeathLaser (penetrate 3) are never continuous");
		Check(!HitBridgeLogic.IsContinuous(1, 0, Mod, false), "Calamity's IceBomb (penetrate 1) is not");
		var a = HitSourceId.Projectile(4, 9, -1);
		var b = HitSourceId.Projectile(4, 9, -1, continuous: true);
		Check(!a.Continuous && b.Continuous && !a.Equals(b) && a.Equals(HitSourceId.Projectile(4, 9, -1)), "the flag is part of the source id; a plain projectile stays as before");
		Check(b.ToString().Contains("(stream/beam)") && !a.ToString().Contains("stream"), "the log names a stream / beam: " + b);
	}

	// ---- the Twins' stream alone: more than one hit in 2 s (before: one, then 120 frames of window)
	static void Stream()
	{
		var brain = Human();
		var hits = Run(brain, 120, f => new[] { (Flame(), ProjectileKb), (Flame(), ProjectileKb) });
		Check(hits.Count > 1, $"P1 / P2 standing in the fire: {hits.Count} hits in 2 s (more than one)");
		bool spaced = true;
		for (int i = 1; i < hits.Count; i++) spaced &= hits[i].Frame - hits[i - 1].Frame >= HitTickBrain.ContinuousRehitFrames;
		Check(spaced, "every stream hit at least ContinuousRehitFrames after the last: " + string.Join(",", hits.Select(h => h.Frame)));
		Check(hits.Count <= 120 / HitTickBrain.ContinuousRehitFrames + 1, $"and never more often ({hits.Count})");
		Check(!brain.IsNpcProtected(60), "a stream hit starts no recovery window (no flash, no 2 s of immunity)");
		// the same flames as balls (the rule before this task): one hit, then the 120-frame window swallows the stream
		var before = Human();
		var old = Run(before, 120, f => new[] { (HitSourceId.Projectile(5, _serial++, -1), ProjectileKb) });
		Check(old.Count == 1, "control: the same flames without the stream rule land once in 2 s (the user's 'the fire does no damage'): " + old.Count);
		// a stream hit the engine did not apply (intangible) starts no cadence: the next flame may land at once
		var intang = Human(); int n = 0;
		var got = Run(intang, 6, f => new[] { (Flame(), ProjectileKb) }, id => n++ == 0 ? "intangible" : "applied");
		Check(got.Count > 0 && got[0].Frame == 3, "a flame refused by the engine (intangible) does not delay the next: " + string.Join(",", got.Select(h => h.Frame)));
		// a new life clears the cadence
		var life = Human();
		Run(life, 3, f => new[] { (Flame(), ProjectileKb) });
		Check(life.IsContinuousWindow(4), "the cadence runs after a stream hit");
		life.ClearNpcProtection();
		Check(!life.IsContinuousWindow(4), "ClearNpcProtection (a new life, the bridge lost the player) clears it");
		life.Reset();
		Check(!life.IsContinuousWindow(4), "Reset clears it");
	}

	// ---- the stream while the body touches: the fire lands between the body's hits; the body keeps its 120-frame window
	static void StreamAndBody()
	{
		var brain = Human();
		int npc = 0;
		// two bodies (the Twins) touching from frame 20, a new enemy id each frame so only the window can stop them; the fire throughout
		var hits = Run(brain, 240, f => f >= 20 ? new[] { (HitSourceId.Npc(npc++ % 2), BodyKb), (Flame(), ProjectileKb) } : new[] { (Flame(), ProjectileKb) });
		var bodies = hits.Where(h => h.Src.Kind == HitBridgeLogic.KindNpc).Select(h => h.Frame).ToList();
		var flames = hits.Where(h => h.Src.Continuous).Select(h => h.Frame).ToList();
		Check(bodies.Count >= 2 && bodies.Zip(bodies.Skip(1), (x, y) => y - x).All(d => d > 120), "the body's hits keep the 120-frame window: " + string.Join(",", bodies));
		Check(bodies.Count > 0 && flames.Count(f => f > bodies[0] && f <= bodies[0] + 120) > 1,
			$"the fire lands between the body's hits, not 120 frames later: {flames.Count(f => f > bodies[0] && f <= bodies[0] + 120)} flames after the body at {bodies.FirstOrDefault()}");
		Check(flames.Count > 10, "the fire keeps landing all along: " + flames.Count);
	}

	// ---- g29: the same cursed flame (96) overlapping for 180 frames. More than one hit, at least ContinuousRehitFrames apart,
	// and still offered inside the 120-frame window a body contact opens.
	static void CursedFlame()
	{
		var brain = Human();
		var flame = HitSourceId.Projectile(9, 96, -1, continuous: true);
		var hits = Run(brain, 180, f => new[] { (HitSourceId.Npc(0), BodyKb), (flame, ProjectileKb) });
		var flames = hits.Where(h => h.Src.Continuous).Select(h => h.Frame).ToList();
		var bodies = hits.Where(h => h.Src.Kind == HitBridgeLogic.KindNpc).Select(h => h.Frame).ToList();
		Check(flames.Count > 1, "CursedFlameHostile overlapping the fighter for 180 frames hits more than once: " + flames.Count);
		bool spaced = true;
		for (int i = 1; i < flames.Count; i++) spaced &= flames[i] - flames[i - 1] >= HitTickBrain.ContinuousRehitFrames;
		Check(spaced, "those hits stay at least ContinuousRehitFrames apart: " + string.Join(",", flames));
		Check(bodies.Count == 1, "the body contact lands once and opens the 120-frame window: " + string.Join(",", bodies));
		int inside = bodies.Count == 1 ? flames.Count(f => f > bodies[0] && f <= bodies[0] + 120) : 0;
		Check(inside > 1, "the flame is still offered inside that window: " + inside + " at " + string.Join(",", flames));
		Check(!brain.IsSpent(flame, 180, 120), "the overlapping cursed flame is never spent");
	}

	// ---- balls (not streams) still hit once per instance; one that lost its tick to a flame is not swallowed
	static void Balls()
	{
		var brain = Human();
		var ball = HitSourceId.Projectile(9, 77, -1);
		var hits = Run(brain, 180, f => new[] { (ball, ProjectileKb) });
		Check(hits.Count == 1, "a ball (CursedFlameHostile) overlapping the fighter for 3 s hits once: " + hits.Count);
		// a ball offered in the same tick as a stronger flame: the flame wins, the ball is NOT spent and lands at once after
		var mix = Human();
		var ball2 = HitSourceId.Projectile(10, 78, -1);
		var got = Run(mix, 6, f => f == 1 ? new[] { (Flame(), 9f), (ball2, ProjectileKb) } : f == 2 ? new[] { (ball2, ProjectileKb) } : Array.Empty<(HitSourceId, float)>());
		Check(got.Count == 2 && got[0].Src.Continuous && got[1].Src.Equals(ball2), "a ball that lost its tick to a flame lands next (never swallowed): "
			+ string.Join(",", got.Select(h => h.Frame + " " + h.Src)));
		Check(mix.IsSpent(ball2, 10, 5), "and is spent once it landed");
		// between balls the old rule stands: the loser of a tick is spent with the winner
		var two = Human();
		var x = HitSourceId.Projectile(11, 1, -1); var y = HitSourceId.Projectile(12, 2, -1);
		Run(two, 2, f => f == 1 ? new[] { (x, 5f), (y, ProjectileKb) } : Array.Empty<(HitSourceId, float)>());
		Check(two.IsSpent(x, 2, 5) && two.IsSpent(y, 2, 5) && two.IsNpcProtected(10), "two balls in one tick: the winner lands, the loser is spent, the window runs (unchanged)");
		// a ball inside the window of a body hit is still refused (R10: one recovery window for every heavy hit)
		Check(!two.Offer(HitSourceId.Projectile(13, 3, -1), new MtbIncomingHit { Damage = 15 }, ProjectileKb, 60, 30, 5), "a ball inside the 120-frame window is still refused (R10 unchanged)");
		Check(two.Offer(Flame(), new MtbIncomingHit { Damage = 15 }, ProjectileKb, 60, 30, 5), "a flame inside it is offered");
	}

	// ---- one long beam instance (Calamity's BrimstoneRay, 45 frames; a deathray): it re-hits while it touches, it is never spent
	static void Beam()
	{
		var brain = Human();
		var ray = HitSourceId.Projectile(20, 500, -1, continuous: true);
		var hits = Run(brain, 45, f => new[] { (ray, ProjectileKb) });
		Check(hits.Count >= 3 && hits.Count <= 45 / HitTickBrain.ContinuousRehitFrames + 1, "a 45-frame beam crossing the fighter hits every ContinuousRehitFrames: " + hits.Count);
		Check(!brain.IsSpent(ray, 50, 5), "the beam is never spent");
	}

	// ---- the shield window (row 18, 1 s after a hit on a raised shield) refuses streams too
	static void Shield()
	{
		var brain = Human(); int k = 0;
		Run(brain, 3, f => new[] { (Flame(), ProjectileKb) }, id => k++ == 0 ? "shield" : "applied");
		Check(brain.IsShieldWindow(10), "a flame recorded on the shield starts the 1 s shield window");
		Check(!brain.Offer(Flame(), new MtbIncomingHit { Damage = 15 }, ProjectileKb, 60, 30, 5), "no flame is offered inside it");
		Check(brain.Offer(Flame(), new MtbIncomingHit { Damage = 15 }, ProjectileKb, 60, 2 + HitTickBrain.ShieldWindowFrames + 1, 5), "after it, flames come back");
	}

	// ---- a minute in the fire with the bodies touching: bounded, never three stocks "de un tirón"
	static void Minute()
	{
		// a fresh enemy swing every frame (worst case: only the recovery window can stop the bodies) and three flames every frame
		var brain = new HitTickBrain(4000) { ProtectsAllSources = true, NpcHitInvulnerabilityFrames = 120 };
		int npc = 0;
		var hits = Run(brain, 3600, f => new[] { (HitSourceId.Npc(npc++), BodyKb), (Flame(), ProjectileKb), (Flame(), ProjectileKb), (Flame(), ProjectileKb) });
		int bodies = hits.Count(h => h.Src.Kind == HitBridgeLogic.KindNpc), flames = hits.Count(h => h.Src.Continuous);
		Console.WriteLine($"STREAM|a minute in the fire with a body swinging every frame: {bodies} body hits, {flames} flame hits");
		Check(bodies >= 3600 / 121 - 1, "a minute: the bodies still land once per window: " + bodies);
		Check(bodies <= 3600 / 120 + 1, "a minute: the bodies at most once per 120 frames: " + bodies);
		Check(flames <= 3600 / HitTickBrain.ContinuousRehitFrames + 1, "a minute: the flames at most once per ContinuousRehitFrames: " + flames);
		bool spaced = true;
		var all = hits.Select(h => h.Frame).ToList();
		for (int i = 1; i < all.Count; i++) spaced &= all[i] > all[i - 1];
		Check(spaced, "one hit per step at most (the arbiter)");
	}

	// ---- g16c: stand-in whoAmI. PlayerLoader.SetupPlayer and MeleePlayer.MeleeModeActive need a Terraria Player and the
	// mod's ModPlayer list (this project does not reference tModLoader; the 70 jobs never construct a Terraria Player).
	// The index rule does not. ArmForHooks in HitBridgeDummies is the call, checked by reading that file.
	static void StandIn()
	{
		Check(HitBridgeLogic.StandInWhoAmI(0, 255, 256) == 254, "single player: stand-in whoAmI is 254, not P1 at 0");
		Check(HitBridgeLogic.StandInWhoAmI(0, 255, 255) == 254, "a table of exactly maxPlayers still leaves 254, not 0");
		Check(HitBridgeLogic.StandInWhoAmI(254, 255, 256) == 253, "when the local player is already 254, the stand-in takes 253");
		Check(HitBridgeLogic.StandInWhoAmI(255, 255, 256) == 254, "dedicated server (myPlayer 255) gets 254, inside the table, not the dummy at 255");
		int who = HitBridgeLogic.StandInWhoAmI(0, 255, 256);
		Check(who >= 0 && who < 255 && who < 256 && who != 0, "the index is inside Main.player and is not the local player: " + who);
		Check(HitBridgeLogic.StandInWhoAmI(0, 1, 1) < 0, "one slot that is the local player has no safe index");
		Check(HitBridgeLogic.StandInWhoAmI(0, 0, 0) < 0, "an empty table has no index");
	}

	/// <summary>A BuildIncomingHit-shaped fire-family hit: header left at 0, flinchless knockback, EyeFire's source.</summary>
	static MtbIncomingHit FireFamilyHit() => new()
	{
		Damage = 4, KbAngle = 361, KbGrowth = 0, SetKb = 0, BaseKb = 0, Element = 0,
		SourceKind = HitBridgeLogic.KindProjectile, SourceIndex = 5, HurtHeight = -1,
	};

	// ---- g31: the function the bridge uses for family 2 stamps the header before the export
	static void Header()
	{
		MtbIncomingHit seen = default;
		uint seenFamily = 0;
		int Capture(in MtbIncomingHit h, uint family) { seen = h; seenFamily = family; return 0; }
		EnemyElementalHits.Export = Capture;
		MtbIncomingHit hit = FireFamilyHit();
		int rc = EnemyElementalHits.Apply(in hit, 2);
		EnemyElementalHits.Export = null;
		Check(rc == 0 && seenFamily == 2, "family 2 is handed to the elemental export");
		Check(hit.Magic == 0 && hit.Version == 0 && hit.Size == 0 && hit.UnitsId == 0, "the caller's hit stays unstamped (the parameter is in)");
		Check(HitBridgeNative.HitMagic == 0x4842544D && seen.Magic == HitBridgeNative.HitMagic, "Magic " + seen.Magic.ToString("X8"));
		Check(HitBridgeNative.HitVersion == 1 && seen.Version == HitBridgeNative.HitVersion, "Version " + seen.Version);
		Check(HitBridgeNative.IncomingSize == 96 && seen.Size == (uint)HitBridgeNative.IncomingSize, "Size " + seen.Size);
		Check(MeleeCore.UnitsId == 1 && seen.UnitsId == MeleeCore.UnitsId && seen.Reserved == 0, "Units " + seen.UnitsId + " reserved " + seen.Reserved);
		Check(seen.Damage == 4 && seen.KbAngle == 361 && seen.KbGrowth == 0 && seen.SetKb == 0 && seen.BaseKb == 0
			&& seen.Element == 0 && seen.SourceKind == 2 && seen.SourceIndex == 5 && seen.HurtHeight == -1,
			"the fire-family payload is unchanged");
	}

	// ---- g31: two -61s increment the per-reason counter and the second is logged (not swallowed by LogOnce)
	static void Refusal()
	{
		HitRefusalLog.Reset();
		var brain = new HitTickBrain(8);
		int Refuse(ref MtbIncomingHit h) => HitBridgeNative.E_HIT;
		string NoteFlush(uint frame)
		{
			Check(brain.Offer(HitSourceId.Projectile(5, 1, -1, true), FireFamilyHit(), 0, 4, frame, 5), "the flame is offered at " + frame);
			var res = brain.Flush(frame, Refuse, new MtbHitStats { Frame = frame });
			Check(res.Rc == HitBridgeNative.E_HIT && res.Hit.Damage == 4 && res.Hit.SourceIndex == 5 && res.Hit.Magic == 0 && res.NextFrame == frame,
				"Flush keeps the refused hit and the next frame");
			return HitRefusalLog.Note(in res.Hit, res.NextFrame);
		}
		string first = NoteFlush(10);
		string second = NoteFlush(11);
		Check(HitRefusalLog.Count("magic") == 2, "two -61 refusals increment the counter: " + HitRefusalLog.Count("magic"));
		Check(first != null && second != null && first.Contains("magic") && second.Contains("magic") && second.Contains("(count 2)")
			&& !first.Contains("logged once") && !second.Contains("logged once"), "the second is visible: " + second);
		string third = NoteFlush(12);
		Check(third == null && HitRefusalLog.Count("magic") == 3, "a later repeat of the same reason stays quiet");
		var angled = FireFamilyHit();
		HitBridgeNative.Stamp(ref angled);
		angled.KbAngle = 400;
		string angle = HitRefusalLog.Note(in angled, 10);
		Check(angle != null && angle.Contains("angle") && HitRefusalLog.Count("angle") == 1, "a different field is not hidden behind magic: " + angle);
		var ahead = FireFamilyHit();
		HitBridgeNative.Stamp(ref ahead);
		ahead.ApplyFrame = 20;
		string late = HitRefusalLog.Note(in ahead, 10);
		Check(late != null && late.Contains("apply_frame") && HitRefusalLog.Count("apply_frame") == 1, "apply_frame more than 4 ahead is its own reason: " + late);
		Check(HitRefusalLog.Note(in ahead, 10) != null && HitRefusalLog.Count("apply_frame") == 2, "the second apply_frame refusal is visible too");
		Check(HitRefusalLog.Note(in ahead, 10) == null, "the third apply_frame refusal stays quiet");
	}
}
