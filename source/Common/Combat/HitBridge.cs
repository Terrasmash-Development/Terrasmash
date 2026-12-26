// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Physics;
using MeleeTerraria.Common.Players;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// The hit bridge between the native Melee engine and Terraria (docs/HIT_BRIDGE.md: the design in sections 3-4 of it
	/// and of HIT_BRIDGE_v2.md, the implementation in its last section). Only for the local player in single player while
	/// the engine owns the fighter (<see cref="Owns"/>).
	///
	/// Direction A, Melee -> Terraria (<see cref="AfterEngineStep"/>, once per engine step): the live hit capsules of the
	/// fighter and of its items are read from the DLL (pure reads), each swept capsule (previous -> current position, Melee's
	/// effective radius) is tested against every enemy's rectangle, and an enemy is struck ONCE per activation of a hit
	/// group -- Melee's own rule (one victim list per group, cleared when the group activates). One StrikeNPC through the
	/// enemy's HitModifiers, followed by the Melee launch through NpcMeleeLaunch.
	///
	/// Direction B, Terraria -> Melee (<see cref="OnHurtAttempt"/>, from HitBridgePlayer.ImmuneTo): the Terraria hit is
	/// turned into a Melee hit (the damage through HitBridgeConfig's curve) and OFFERED to the tick's arbiter
	/// (<see cref="HitTickBrain"/>); <see cref="FlushTick"/>, at the end of the Terraria tick, queues exactly ONE of the
	/// tick's hits with mtb_apply_hit (the one with the most knockback, then the most damage). The engine applies it
	/// inside its next step as the game applies an item hit (percent, knockback, hitstun, hitlag). Terraria's own damage,
	/// dodges and debuffs never reach the fighter. While the bridge owns the player, contact keeps the enemy's swing window
	/// (NpcSwing, via MeleePlayer; without an owner the contact is Terraria's); each swing hits once, a projectile hits on
	/// impact once, and a hit the engine rejects (shield, intangibility, full log) does not spend its swing or projectile.
	///
	/// CPU dummies (agent:bridge-dummies, docs/HIT_BRIDGE.md "Puente para los munecos de CPU"): engine slots 1..3 are not
	/// Terraria players, so Terraria never hurts them; HitBridgeDummies finds the enemies, projectiles and tiles that touch a
	/// dummy's Melee body and offers them here with VictimSlot = its slot. Every victim has its own arbiter (HitVictimSet);
	/// direction A also reads the hit capsules of slots 1..3.
	///
	/// R29 (InteractionPolicy, wired by InteractionPolicyHost): a CPU fighter and a Terraria enemy never interact, unless this
	/// Terrasmash session captured TerrasmashCpuEnemies (ExperimentalConfig, "3. Experimental"). That capture opens strike, item, contact, projectile and status both
	/// ways. Grabs, detection capsules and defense stay on the human rule, and so do targeting, healing and loot.
	/// </summary>
	public static partial class HitBridge
	{
		static HitBridge()
		{
			// Strike confirms for an authorized CPU. A closed session makes this false, so the contact mask stays the human one.
			// Detection, grabs and defense do not read it (they keep the human rule).
			InstallStrikeConfirm();
		}

		/// <summary>Melee units -> pixels (MeleeUnits.ToPixels), the same factor the drawing and the collision use.</summary>
		private const float Px = MeleeUnits.ToPixels;

		private static readonly MtbHitbox[] _hb = new MtbHitbox[64];
		private static bool _warned;
		private static string _offReason;

		// Direction A: the enemies each activation already hit. Key: owner kind, owner id (slot or item uid), group, activation.
		private readonly struct ActKey : IEquatable<ActKey>
		{
			public readonly int Kind;
			public readonly uint Id, Group, Activation;
			public ActKey(int kind, uint id, uint group, uint activation) { Kind = kind; Id = id; Group = group; Activation = activation; }
			public bool Equals(ActKey o) => Kind == o.Kind && Id == o.Id && Group == o.Group && Activation == o.Activation;
			public override bool Equals(object o) => o is ActKey k && Equals(k);
			public override int GetHashCode() => HashCode.Combine(Kind, Id, Group, Activation);
		}

		private sealed class ActHits
		{
			public readonly HashSet<int> Npcs = new();
			public uint PlayerLife;
			public uint LastSeenStep;
		}

		private static readonly Dictionary<ActKey, ActHits> _acts = new();
		private static readonly List<ActKey> _stale = new();
		private static uint _steps;
		/// <summary>The engine frame of the step whose hitboxes strike now (EngineSession.State.Frame = the trace's "ef"): in the A
		/// log line, so a lab analyzer can match each strike to the enemy's life on that exact row (fire run, finding 2).</summary>
		private static uint _stepFrame;

		// Direction B: one hit per Terraria tick (the arbiter), and one per enemy swing, per projectile instance, per spike window
		// (the arbiter's spent memory, which only a hit that landed fills). One arbiter per victim slot (agent:bridge-dummies).
		private static readonly HitVictimSet _victims = new(Main.maxNPCs + 1) { CounteredOf = CounteredOfVictim };   // d2d-reflect: Fate.Countered
		private static readonly HitTickBrain.ApplyHitFn _apply = HitEffectSources.Apply;
		private static readonly HitVictimSet.StatsFn _readStats = ReadStatsFor;
		private static readonly HitTickBrain.FlushResult[] _results = new HitTickBrain.FlushResult[HitVictimSet.Victims];
		private static readonly HitTickBrain.Fate[] _fates = new HitTickBrain.Fate[HitVictimSet.Victims];
		private static readonly Predicate<(int WhoAmI, uint Serial, int Penetrate)> _projectileGone = ProjectileGone;
		private static uint _seq;
		private static EngineSession _protectionSession;
		private static int _protectionSpawn;

		/// <summary>Terraria's knockback argument of Player.Hurt for the contacts, projectiles and tiles: the 9-argument overload
		/// passes 4.5 (tModLoader IL), so the arbiter's knockback for a dummy's hazards is the same.</summary>
		public const float TerrariaDefaultKnockback = 4.5f;

		// Counters for the log line.
		public static int Strikes, Queued, Refused;
		/// <summary>R19: Terraria hits not offered because the victim's shield was up (all of them, environment included).</summary>
		public static int ShieldBlocked;
		private static uint _shieldLogFrame;
		/// <summary>The local fighter's arbiter (slot 0): offered / queued / superseded / fates, for the log line and the bench.</summary>
		public static HitTickBrain Brain => _victims.Brains[0];
		/// <summary>Every victim's arbiter (0 = the local fighter, 1..3 = CPU dummies, 4..7 = the slots' Nanas).</summary>
		public static HitVictimSet Victims => _victims;
		private static MtbHitStats _lastStats;
		private static uint _lastStatsLogStep;

		/// <summary>True when the bridge is off for this DLL (and why); null while it was never tried.</summary>
		public static string OffReason => _offReason;

		/// <summary>True while the bridge owns this player's combat: local, single player, the engine owns the fighter.</summary>
		public static bool Owns(Player p, bool ignoreTongue = false)
		{
			if (p == null || !HitBridgeLogic.CanOwnHere(p.whoAmI == Main.myPlayer, Main.netMode == NetmodeID.SinglePlayer, p.dead))
				return false;
			var cfg = HitBridgeConfig.Instance;
			if (cfg == null || !cfg.EnableHitBridge || !EngineDriver.Active(p) || !Ready())
				return false;
			var mp = p.GetModPlayer<MeleePlayer>();
			return mp.MeleeModeActive && !(ignoreTongue ? mp.HostOwnsMovementExceptTongue : mp.HostOwnsMovement);
		}

		internal static bool OwnsCompanions(Player p)
			=> p != null && p.whoAmI == Main.myPlayer && Main.netMode == NetmodeID.SinglePlayer
			   && EngineDriver.CompanionsOnly && HitBridgeConfig.Instance?.EnableHitBridge == true && Ready();

		/// <summary>Binds the DLL's exports once; a DLL without them switches the bridge off with ONE log line.</summary>
		private static bool Ready()
		{
			if (HitBridgeNative.Available)
				return true;
			if (!MeleeCore.IsLoaded)
				return false;
			if (HitBridgeNative.TryBind())
			{
				_offReason = null;
				Log($"[hit bridge] on: {MeleeCore.LoadedPath} has the MTB v2.6 hit-bridge exports");
				return true;
			}
			_offReason = HitBridgeNative.Why;
			if (!_warned)
			{
				_warned = true;
				Log($"[hit bridge] off: {_offReason}. Melee attacks do not hit Terraria enemies and Terraria hits keep the old " +
				    "C# behaviour until a v2.6 melee_core.dll is installed.");
			}
			return false;
		}

		/// <summary>A new world or a mod reload: forget every per-world table (the DLL binding stays).</summary>
		public static void Reset()
		{
			_acts.Clear();
			NpcDamageProfile.Reset();
			_victims.Reset();
			_protectionSession = null;
			HitBridgeDummies.Reset();
			ContactFeedback.Reset();
			InteractionPolicyHost.Reset();
			NpcSwallow.Reset();   // d2c-swallow: before NpcGrab's (they borrow its phantom)
			NpcBury.Reset();
			TerrarianGrab.Cancel();
			NpcGrab.Reset();
			DeflectBridge.Reset();   // d2d-reflect: the bubbles and the engine's counter flag
			Strikes = Queued = Refused = ShieldBlocked = 0;
			_lastStats = default;
			_itemDirThreshold = -1f;
		}

		/// <summary>The counters of victim index <paramref name="victim"/> (MTB v2.22; a partner's: v2.50 r4), or the engine's global ones below 0.</summary>
		private static int ReadStatsFor(int victim, out MtbHitStats st)
			=> victim < 0 ? HitBridgeNative.ReadStats(out st)
				: HitVictimSet.IsPartner(victim) ? HitBridgeVictimNative.ReadPartnerStats(HitVictimSet.SlotOf(victim), out st)
				: HitBridgeVictimNative.ReadStatsSlot(victim, out st);

		/// <summary>The engine counts the counters of the main fighters only, and Nana has none of her own.</summary>
		private static uint CounteredOfVictim(int victim) => HitVictimSet.IsPartner(victim) ? 0u : DeflectBridge.CounteredOf(victim);

		private static string NameOf(int victim)
			=> HitVictimSet.IsPartner(victim) ? $"slot {HitVictimSet.SlotOf(victim)}'s Nana" : $"slot {victim}";

		/// <summary>True when the DLL gives each victim's counters (all victims can have a hit in the same step).</summary>
		private static bool PerSlot => HitBridgeVictimNative.HasSlotStats;

		/// <summary>
		/// The recovery window (R10) and who shares it. The local fighter (slot 0) and the local humans P2-P4 (<see cref="EngineSession.IsHuman"/>)
		/// answer to every Terraria source with ONE timer, NpcHitInvulnerabilityFrames; a CPU dummy keeps the original rule (R29: nothing
		/// new for a CPU fighter from Terraria's side).
		/// </summary>
		private static void ConfigureBrain(int victim, EngineSession s, HitBridgeConfig cfg)
		{
			int slot = HitVictimSet.SlotOf(victim);
			HitTickBrain b = _victims.Brains[victim];
			b.NpcHitInvulnerabilityFrames = cfg.NpcHitInvulnerabilityFrames;
			b.ProtectsAllSources = cfg.AnyTerrariaDamageGrantsInvulnerability && PveVictim(slot, s);
		}

		private static bool IsHumanVictim(int slot, EngineSession s) => slot == 0 || (s != null && s.IsHuman(slot));

		/// <summary>Humans, and an authorized CPU, share the human recovery window and shield read. Cheats stay on <see cref="IsHumanVictim"/>.</summary>
		private static bool PveVictim(int slot, EngineSession s)
			=> IsHumanVictim(slot, s) || InteractionPolicyHost.Permissions(s, slot).AllowsIncoming(InteractionPolicy.Operation.Contact);

		/// <summary>
		/// pause-menu task (General - Cheats &gt; Immune To Everything): a human victim (the local fighter, a local human P2-P4) takes
		/// nothing from Terraria. CPU fighters never get it (R29). Hits between Melee fighters are the engine's and are not touched.
		/// Works only in Terrasmash (user rule 2026-10-22): Melee's original modes ignore the option. This is the one gate: the hit
		/// bridge and the lava both ask here.
		/// </summary>
		internal static bool CheatImmune(int slot) => Configs.CheatsConfig.Immune
			&& global::MeleeTerraria.Common.Terrasmash.TerrasmashModes.TerrasmashOnlyAllowed(global::MeleeTerraria.Common.Terrasmash.TerrasmashSystem.Mode)
			&& IsHumanVictim(slot, EngineDriver.Session);

		/// <summary>
		/// R19: is this victim's shield bubble up right now (after the last engine step; the same flag the engine tests when it drains the
		/// next one)? Only for the local fighter and the local humans: a CPU fighter is never read (R29), so it keeps the engine's rule.
		/// </summary>
		internal static bool ShieldRaised(int slot) => Raised(slot, false);

		/// <summary>True while no attack of the Terrarian can reach this slot's fighter, now and <paramref name="ahead"/> frames later: after a
		/// hit on his body or on his shield.</summary>
		internal static bool Recovering(EngineSession s, int slot, uint ahead)
		{
			uint frame = s.State.Frame + ahead;
			HitTickBrain b = _victims.Brains[slot];
			return b.IsNpcProtected(frame) || b.IsShieldWindow(frame);
		}
		private static bool Raised(int slot, bool duel)
		{
			EngineSession s = EngineDriver.Session;
			if (s == null || (!duel && !PveVictim(slot, s)))
				return false;
			if (slot == 0)
				return s.HasFighter && !s.LocalDetached
				       && ShieldRule.IsRaised(s.State.Exists != 0, s.State.FighterKind, s.State.ActionState, s.State.ShieldHealth);
			MtbFighterState st = s.OtherStates[slot];
			return ShieldRule.IsRaised(st.Exists != 0, st.FighterKind, st.ActionState, st.ShieldHealth);
		}

		/// <summary>nana-hits: the same for one victim index; a partner's shield is her own, never Popo's.</summary>
		private static bool ShieldRaisedOn(int victim, bool duel)
		{
			int slot = HitVictimSet.SlotOf(victim);
			if (!HitVictimSet.IsPartner(victim))
				return Raised(slot, duel);
			return (duel || PveVictim(slot, EngineDriver.Session)) && NativeNana.ReadStateSub(slot, NativeNana.SubPartner, out MtbFighterState st) == 0
			       && ShieldRule.IsRaised(st.Exists != 0, st.FighterKind, st.ActionState, st.ShieldHealth);
		}

		// ================================================================ direction A

		/// <summary>From EngineDriver.AfterStep (the event after every engine step).</summary>
		public static void AfterEngineStep(Player p, EngineSession s)
		{
			if ((!Owns(p) && !OwnsCompanions(p)) || s?.Mesh == null)
			{
				_victims.AbortInflight();   // a hit in flight never landed on a player the bridge lost (nor on its dummies)
				foreach (HitTickBrain b in _victims.Brains) b.ClearNpcProtection();
				HitBridgeLava.Disown();   // and the engine keeps no lava from the last owned step
				NpcSwallow.Disown();   // d2c-swallow: a swallowed / egged / buried enemy comes out where it is
				NpcBury.Disown();
				TerrarianGrab.Cancel();
				NpcGrab.Disown();   // R16: a held enemy is let go, the phantom parked, no bodies
				DeflectBridge.Disown();   // d2d-reflect: nothing is reflected or absorbed for a player the bridge lost
				return;
			}
			_steps++;
			if (_protectionSession != s || _protectionSpawn != s.Spawns)
			{
				foreach (HitTickBrain b in _victims.Brains) b.ClearNpcProtection();
				_protectionSession = s;
				_protectionSpawn = s.Spawns;
			}
			_stepFrame = s.State.Frame;
			var cfg = HitBridgeConfig.Instance;
			for (int v = 0; v < HitVictimSet.Victims; v++) ConfigureBrain(v, s, cfg);
			bool contactSeam = ContactFeedback.Active(cfg.EnableContactFeedback, Log);
			if (contactSeam)
				ContactFeedback.SyncSlots(s, Log);   // D2a: human slots, plus an authorized CPU when this session captured combat (R29)
			DeflectBridge.AfterEngineStep(s, cfg, Log, slotsSynced: contactSeam);   // d2d-reflect (MTB v2.47): the human fighters' bubbles, the counter flag
			ResolveInFlight(cfg);
			NpcDamageProfile.Snapshot();
			HitBridgeLava.AfterEngineStep(p, s, cfg);   // Brinstar's acid: the lava around the fighter, for the next step
			NpcGrab.AfterEngineStep(p, s, cfg, Log);   // R16 / R28 (task d2b-grabs): the held enemies follow the engine; the body block
			NpcSwallow.AfterEngineStep(p, s, cfg, Log);   // R15 / U05 / U08 (task d2c-swallow): the swallowed enemies follow the phantom
			NpcBury.AfterEngineStep(s, cfg, Log);         // U12 (task d2c-swallow): the buried enemy follows the phantom

			TerrarianGrab.Step(p, s);
			int n = s.LocalDetached ? 0 : HitBridgeNative.ReadHitboxes(0, _hb);
			if (n < 0)
				LogOnce($"mtb_read_hitboxes: {HitBridgeNative.Describe(n)}");
			for (int i = 0; i < n && i < _hb.Length; i++)
				TryStrike(p, s, in _hb[i], cfg);

			// agent:bridge-dummies: the hit capsules of slots 1..3 strike enemies by the same rule (one victim list per owner slot,
			// group and activation). R29: a human fighter's, and a CPU's when this session captured combat. A closed session does
			// not read a CPU dummy or the lab rival, so nothing of theirs is struck, launched or logged.
			for (int slot = 1; slot < MeleeCore.MaxSlots; slot++)
			{
				if (!s.HasOther(slot)) continue;
				bool npcs = InteractionPolicyHost.MeetsNpcs(s, slot, InteractionPolicy.Operation.Strike);
				bool duel = TerrarianDuel.Allows(p, s, slot);
				if (!npcs && !duel)
					continue;
				n = HitBridgeNative.ReadHitboxes(slot, _hb);
				for (int i = 0; i < n && i < _hb.Length; i++)
				{
					if (duel) TryStrikePlayer(p, s, in _hb[i]);
					if (npcs && !TerrarianGrab.Owns(slot)) TryStrike(p, s, in _hb[i], cfg);
				}
			}

			n = HitBridgeNative.ReadItemHitboxes(HitBridgeNative.AllItems, _hb);
			if (n < 0)
				LogOnce($"mtb_read_item_hitboxes: {HitBridgeNative.Describe(n)}");
			InteractionPolicyHost.ObserveItems(s);   // R29/D12: every owner each item had, so a reflect or catch keeps its provenance
			for (int i = 0; i < n && i < _hb.Length; i++)
			{
				// N7: every item that hits fighters, owned by any slot or by none (ownerless: slot -1, keyed by its uid);
				// R29: never one a CPU (or the lab rival) owned at any time, nor an untraced one while such a fighter is in the match
				if (HitBridgeLogic.ItemMayStrike(in _hb[i]) && TerrarianDuel.Allows(p, s, _hb[i].OwnerSlot))
					TryStrikePlayer(p, s, in _hb[i]);
				if (HitBridgeLogic.ItemMayStrike(in _hb[i]) && InteractionPolicyHost.ItemMayStrike(s, in _hb[i]))
					TryStrike(p, s, in _hb[i], cfg);
			}

			// Activations that ended (not seen for two steps) free their victim sets.
			_stale.Clear();
			foreach (var kv in _acts)
				if (_steps - kv.Value.LastSeenStep > 2)
					_stale.Add(kv.Key);
			foreach (var k in _stale)
				_acts.Remove(k);

			if (cfg.LogHits && _steps - _lastStatsLogStep >= 600)
				LogStats();
		}

		private static void TryStrike(Player p, EngineSession s, in MtbHitbox h, HitBridgeConfig cfg)
		{
			// R29: body and item capsules owned by a CPU never interact with NPCs, unless this Terrasmash session captured the option.
			// Grabs and detection stay on the old human rule (legacy): a CPU's catch capsule does not open a grab.
			// Deal, grab, detection and the PvE curve are DecideStrike's; a confusion catch still falls through to damage below.
			CapsuleGate gate = DecideStrike(s, in h);
			if (!gate.Deal) return;
			bool known = TryOwnerMotion(s, h.OwnerSlot, out int fighter, out int motion);
			bool confusion = known && NpcStunHits.IsConfusion(h.OwnerKind, fighter, motion, h.Element);
			bool statusOnly = confusion || NpcStunHits.IsSleep(h.Element);
			// R16 (task d2b-grabs): a fighter's catch capsule (a grab, a command grab) meeting an eligible enemy asks the engine to
			// catch the phantom victim there (NpcGrab); Mewtwo's side-B keeps its status effect (confusion) instead.
			// v2.45 (task d2e-native): the grab seam serves the MAIN fighter only, so Nana's catch capsule (HbSub) asks for no phantom
			// (the drain would match it against Popo's action and activation); her damaging capsules strike below like Popo's.
			// native-v249 (row 91, MTB v2.49: MTB_GRAB_FLAG_SUB): with a v2.49 DLL her catch capsule is her own grab (NpcGrab, sub 1).
			if (h.OwnerKind == HitBridgeNative.OwnerFighter && (h.Flags & HitBridgeNative.HbCatch) != 0 && !confusion
			    && ((h.Flags & HitBridgeNative.HbSub) == 0 || GrabSeamNative.PoolAvailable))
			{
				if (gate.Grab)
					NpcGrab.TryCatch(p, s, in h, cfg, Hittable, Log);
				return;
			}
			// Bench finding BRIDGE_MISS 3 (task d2e-native, MTB v2.45): a DETECTION capsule (Inert, damage 0: Captain Falcon's and
			// Ganondorf's side-B start, Peach's bomber) touching an eligible enemy is reported to the engine (mtb_notify_contact with
			// MTB_CONTACT_DETECT); the engine takes the branch it takes for a fighter victim (the uppercut 349 -> 350, the explosion
			// 360 -> 359) and the follow-up damage reaches the enemy through this bridge as usual. Detection stays human (R29).
			if (h.OwnerKind == HitBridgeNative.OwnerFighter && (h.Flags & HitBridgeNative.HbInert) != 0 && (h.Flags & (HitBridgeNative.HbSub | HitBridgeNative.HbThrown)) == 0)
			{
				if (gate.Detect)
					TryDetect(p, s, in h, cfg);
				return;
			}
			// Bench finding BRIDGE_MISS 1: hit_grabbed_victim_only capsules (HbGrabOnly) hit anyone while the fighter holds nobody
			// (ftcoll.c:1473: Luigi's side-B, Kirby's dash attack and nair, Pikachu's and Pichu's side-B...); only while it holds a
			// victim (an enemy through NpcGrab, or a fighter) are they for that victim alone, which Hittable already excludes.
			uint skip = HitBridgeNative.HbInert;
			// v2.45 round 2 (review R1): Popo's hold is Popo's (Melee reads the attacker's OWN victim_gobj); Nana's grab-only capsules are
			// never narrowed by it (the grab seam serves the main fighter only, so Nana holds nobody here).
			// native-v249 (row 91): with a v2.49 DLL Nana holds her own enemy: her grab-only capsules follow HER hold
			if (NpcGrab.HoldsVictimSub(h.OwnerSlot, (h.Flags & HitBridgeNative.HbSub) != 0 ? 1 : 0)) skip |= HitBridgeNative.HbGrabOnly;
			if (statusOnly) skip |= HitBridgeNative.HbThrown;
			if (!confusion) skip |= HitBridgeNative.HbCatch;
			if ((h.Flags & HitBridgeNative.HbFighters) == 0 || (h.Flags & skip) != 0 || (!statusOnly && !(h.Damage > 0f)))
				return;
			// N12: independent scales; 0 for one group must not disable the others.
			if (!statusOnly && !NpcDamageProfile.AnyDamageScale(cfg))
				return;
			bool suppressLaunch = MewtwoDisableLaunchFor(s, in h);
			int itemKind = h.Element == NpcHitEffects.ElementFire ? ItemKindOf(s, in h) : -1;   // Luigi's green fireball (R26)
			var key = ActKeyOf(in h);
			if (!_acts.TryGetValue(key, out ActHits hits))
				_acts[key] = hits = new ActHits();
			hits.LastSeenStep = _steps;

			Vector2 a = EngineDriver.UnitsToWorld(h.PrevX, h.PrevY);
			Vector2 b = EngineDriver.UnitsToWorld(h.PosX, h.PosY);
			float r = h.Radius * Px;
			float minX = Math.Min(a.X, b.X) - r, maxX = Math.Max(a.X, b.X) + r;
			float minY = Math.Min(a.Y, b.Y) - r, maxY = Math.Max(a.Y, b.Y) + r;

			for (int i = 0; i < Main.maxNPCs; i++)
			{
				NPC npc = Main.npc[i];
				if (!npc.active || npc.life <= 0 || hits.Npcs.Contains(NpcDamageProfile.VictimKey(npc)) || !Hittable(p, npc))
					continue;
				Rectangle rect = npc.getRect();
				if (rect.Right < minX || rect.Left > maxX || rect.Bottom < minY || rect.Top > maxY)
					continue;
				// Melee's ground/air rule of the hitbox (x40_b3 / x40_b2); "on the ground" = no vertical speed (substitution).
				bool grounded = npc.velocity.Y == 0f;
				if ((h.Flags & (grounded ? HitBridgeNative.HbGrounded : HitBridgeNative.HbAerial)) == 0)
					continue;
				if (SegRectDist2(a, b, rect) > r * r)
					continue;
				if (statusOnly)
				{
					NpcHitEffects.Apply(npc, h.Element, confusion: confusion, npcPercent: cfg.NpcReferencePercent);   // U14: sleep timer
					hits.Npcs.Add(NpcDamageProfile.VictimKey(npc));
					continue;
				}
				int damage = NpcDamageProfile.NormalizedDamage(npc, h.Damage, cfg, gate.Pve);
				if (damage < 1) continue;
				int victimKey = NpcDamageProfile.VictimKey(npc);
				Strike(p, s, npc, in h, b, cfg, damage, suppressLaunch, itemKind, gate.Pve);
				hits.Npcs.Add(victimKey);   // Shared-health worms consume one hit for the whole enemy, even if the root died.
			}
		}

		/// <summary>
		/// One victim set per owner, hit group and activation (the engine's own rule). The thrown hitbox uses bank 8; v2.45: a
		/// sub-fighter's (Nana's) capsule keeps its own sets (bank +16), since her activations are counted apart from Popo's.
		/// </summary>
		private static ActKey ActKeyOf(in MtbHitbox h)
		{
			uint group = (h.Flags & HitBridgeNative.HbThrown) != 0 ? 8u : h.Group & 7u;
			if ((h.Flags & HitBridgeNative.HbSub) != 0) group |= 16u;
			return new ActKey(h.OwnerKind, HitBridgeLogic.OwnerKeyId(in h), group, h.Activation);
		}

		/// <summary>
		/// v2.45 (task d2e-native): a detection capsule over an eligible enemy -> ContactFeedback.ReportDetect, once per enemy and
		/// activation (the same victim sets as the strikes). The same geometry and ground/air rule as a strike; no damage, no launch,
		/// no effect here: Melee's own follow-up (the uppercut, the explosion) does the hitting through the normal path.
		/// </summary>
		private static void TryDetect(Player p, EngineSession s, in MtbHitbox h, HitBridgeConfig cfg)
		{
			if (!ContactFeedback.Active(cfg.EnableContactFeedback, Log) || !ContactSeamNative.DetectAvailable)
				return;
			if (!ContactFeedback.MayDetect(h.OwnerKind, h.OwnerSlot, h.Flags, ContactFeedback.HumanMask(s), ContactSeamNative.DetectAvailable))
				return;
			var key = ActKeyOf(in h);
			if (!_acts.TryGetValue(key, out ActHits hits))
				_acts[key] = hits = new ActHits();
			hits.LastSeenStep = _steps;

			Vector2 a = EngineDriver.UnitsToWorld(h.PrevX, h.PrevY);
			Vector2 b = EngineDriver.UnitsToWorld(h.PosX, h.PosY);
			float r = h.Radius * Px;
			float minX = Math.Min(a.X, b.X) - r, maxX = Math.Max(a.X, b.X) + r;
			float minY = Math.Min(a.Y, b.Y) - r, maxY = Math.Max(a.Y, b.Y) + r;
			int? ownerAction = TryOwnerMotion(s, h.OwnerSlot, out _, out int action) ? action : null;

			for (int i = 0; i < Main.maxNPCs; i++)
			{
				NPC npc = Main.npc[i];
				if (!npc.active || npc.life <= 0 || hits.Npcs.Contains(NpcDamageProfile.VictimKey(npc)) || !Hittable(p, npc))
					continue;
				Rectangle rect = npc.getRect();
				if (rect.Right < minX || rect.Left > maxX || rect.Bottom < minY || rect.Top > maxY)
					continue;
				bool grounded = npc.velocity.Y == 0f;
				if ((h.Flags & (grounded ? HitBridgeNative.HbGrounded : HitBridgeNative.HbAerial)) == 0)
					continue;
				if (SegRectDist2(a, b, rect) > r * r)
					continue;
				hits.Npcs.Add(NpcDamageProfile.VictimKey(npc));
				int? rc = ContactFeedback.ReportDetect(s, in h, s.State.Frame, ownerAction, ContactSeamNative.VictimNpc, npc.whoAmI, ElementalNpcIdentity.GetSerial(npc));
				if (rc is int code && code < 0)
					LogOnce($"mtb_notify_contact (detection): {ContactSeamNative.Describe(code)}");
				if (cfg.LogHits)
					Log($"[hit bridge] A: slot {h.OwnerSlot} detection capsule {h.Index} (group {h.Group}, activation {h.Activation}) -> {npc.TypeName} #{npc.whoAmI}: " +
					    $"{(rc is int c2 ? (c2 == 0 ? "contact queued" : c2 == ContactSeamNative.Duplicate ? "duplicate" : ContactSeamNative.Describe(c2)) : "not reported")}, frame {_stepFrame}");
			}
		}

		/// <summary>
		/// d2c-swallow: a capsule the bridge did not read from a planned slot (the star Kirby spits: the phantom's damage capsule, given
		/// Kirby's slot and an activation of its own) strikes the enemies by the same rules as any of Kirby's capsules.
		/// </summary>
		internal static void StrikeWith(Player p, EngineSession s, in MtbHitbox h, HitBridgeConfig cfg) => TryStrike(p, s, in h, cfg);

		/// <summary>Enemies, bosses and trap targets; never friendly, town or untouchable NPCs (design section 3.6), never a held enemy (R16).</summary>
		internal static bool Hittable(Player p, NPC npc)
		{
			int t = npc.type;
			if (Excluded(npc.friendly, npc.dontTakeDamage, npc.immortal, npc.townNPC,
				NpcDamageProfile.TypeFlag(NPCID.Sets.ActsLikeTownNPC, t), NpcDamageProfile.TypeFlag(NPCID.Sets.IsTownPet, t),
				NpcDamageProfile.TypeFlag(NPCID.Sets.IsTownSlime, t), NpcDamageProfile.TypeFlag(NPCID.Sets.IsTownChild, t)))
				return false;
			if (NpcGrab.IsHeld(npc.whoAmI))
				return false;   // the engine hits the phantom instead; NpcGrab mirrors that damage (no double hit)
			var mp = p.GetModPlayer<MeleePlayer>();
			return mp.Grab.Target != npc.whoAmI;
		}

		private static void Strike(Player p, EngineSession s, NPC npc, in MtbHitbox h, Vector2 hitPos, HitBridgeConfig cfg, int damage, bool suppressLaunch, int itemKind, bool pve)
		{
			// U06: Melee launches away from the ATTACKER'S BODY (or along a fast item), not away from the capsule, which in a
			// dash attack has often passed the enemy's centre by the time the host sees the contact (NpcLaunchDirection).
			int angle = h.KbAngle;
			int dir = LaunchDirection(s, in h, npc, hitPos, ref angle);
			// Vanilla knockback caps strong hits and loses the hitbox's angle. Apply the real launch after damage.
			float kb = 0f;
			NPC.HitModifiers mods = npc.GetIncomingStrikeModifiers(DamageClass.Default, dir);
			mods.DefenseEffectiveness *= 0f;
			NPC.HitInfo info = mods.ToHitInfo(damage, false, kb, damageVariation: false);
			// Damage already accounts for this enemy's scaled max health. Defense and damage-reduction modifiers must
			// not distort move ratios (including legacy saved ApplyNpcDefense settings).
			info.Damage = damage;
			// No Terraria floating damage number for a Melee fighter's hit (user request U03); StrikeNPC skips only its
			// CombatText.NewText -- the life, the health bar, the knockback, the sounds and the log below are unchanged.
			info.HideCombatText = true;
			npc.StrikeNPC(info);
			// Mewtwo Disable (item kind 110, or that fighter's down-special body) does not write NPC velocity.
			// Every other capsule still launches. Damage and element effects always run.
			// U12 (task d2c-swallow): a buried enemy is dug out only by a strong hit (Melee's tumble threshold); a grounded enemy hit by a
			// human's HitElement_Ground capsule (Donkey Kong's side-B) is buried by the engine instead of launched (NpcBury). The bury
			// seam serves the MAIN fighter only, like the grab seam (integration with v2.45: never a sub-fighter's HbSub capsule).
			bool buried = NpcBury.IsBuried(npc.whoAmI) && !NpcBury.HitWhileBuried(npc, h.NpcKb, cfg, Log);
			if (!buried && !suppressLaunch && npc.life > 0
			    && (h.OwnerSlot == 0 || s.IsHuman(h.OwnerSlot))
			    && SwallowPolicy.BuryTrigger(h.Element, npc.velocity.Y == 0f, h.OwnerKind == HitBridgeNative.OwnerFighter && (h.Flags & HitBridgeNative.HbSub) == 0)
			    && TryOwnerMotion(s, h.OwnerSlot, out _, out int buryMotion) && NpcBury.TryBegin(s, npc, in h, buryMotion, angle, dir, cfg, Log))
				buried = true;
			if (!suppressLaunch && !buried)
				NpcMeleeLaunch.Apply(npc, h.Damage, angle, h.BaseKb, h.KbGrowth, h.SetKb, dir);
			NpcHitEffects.Apply(npc, h.Element, itemKind, human: pve);   // a boss's burn converts like this hit (same curve as the damage above)
			Strikes++;
			ItemsNpcNote.AfterStrike(in h, npc, hitPos);   // agent:peach-items: the item's own reaction (MTB v2.20)
			// D2a (task d2-contact-u06): the engine learns that this capsule connected and runs the attacker's own on-hit logic
			// (hitlag, Link's down-air bounce) inside its next step. Humans, and an authorized CPU (strike confirm only).
			// Items are not reported yet. Detection stays on the human mask inside TryDetect.
			int? seam = ContactFeedback.Active(cfg.EnableContactFeedback, Log)
				? ContactFeedback.Report(s, in h, s.State.Frame, TryOwnerMotion(s, h.OwnerSlot, out _, out int ownerAction) ? ownerAction : null,
				                         ContactSeamNative.VictimNpc, npc.whoAmI, ElementalNpcIdentity.GetSerial(npc))
				: null;
			if (seam is int rc && rc < 0)
				LogOnce($"mtb_notify_contact: {ContactSeamNative.Describe(rc)}");
			if (cfg.LogHits)
				Log($"[hit bridge] A: {(h.OwnerKind == HitBridgeNative.OwnerItem ? $"item {h.ItemUid}" : $"slot {h.OwnerSlot}")} capsule {h.Index} " +
				    $"(group {h.Group}, activation {h.Activation}, {h.Damage:0.##} %, kb {h.NpcKb:0.#}) -> {npc.TypeName} #{npc.whoAmI}: " +
				    $"{info.Damage} damage, knockback {info.Knockback:0.##}, dir {dir}, angle {angle}, frame {_stepFrame}" +
				    (suppressLaunch ? ", npc-launch suppressed" : "") +
				    (seam is int c ? $", contact {(c == 0 ? "queued" : c == ContactSeamNative.Duplicate ? "duplicate" : ContactSeamNative.Describe(c))}" : ""));
		}

		/// <summary>
		/// Melee's launch direction for this strike (NpcLaunchDirection, from ftColl_8007A06C): away from the owner fighter's
		/// body, or by the item's position / motion, or (angle 362) from the hit point towards the enemy, which also sets the
		/// angle. When the owner's state is not readable (detached, gone) the capsule's own position stands in, as before.
		/// </summary>
		private static int LaunchDirection(EngineSession s, in MtbHitbox h, NPC npc, Vector2 hitPos, ref int angle)
		{
			if (h.KbAngle == NpcLaunchDirection.AutolinkAngle)
			{
				// Terraria's Y grows downwards; Melee's grows upwards: flip both Y's so the angle keeps its sign.
				var (d, a) = NpcLaunchDirection.Autolink(hitPos.X, -hitPos.Y, npc.Center.X, -npc.Center.Y);
				angle = a;
				return d;
			}
			if (h.OwnerKind == HitBridgeNative.OwnerItem)
			{
				if (s != null && TryItem(s, h.ItemUid, out MtbItemState it))
					return NpcLaunchDirection.FromItem(EngineDriver.UnitsToWorld(it.PosX, it.PosY).X, it.VelX, ItemDirThreshold(), npc.Center.X);
			}
			else if (s != null && TryOwnerPosition(s, h.OwnerSlot, out float ux, out float uy, (h.Flags & HitBridgeNative.HbSub) != 0))
				return NpcLaunchDirection.FromFighter(EngineDriver.UnitsToWorld(ux, uy).X, npc.Center.X);
			return npc.Center.X >= hitPos.X ? 1 : -1;
		}

		/// <summary>The owner fighter's position; v2.45 round 2 (review R1): a sub capsule's (Nana's) is HER body, read from the engine.</summary>
		private static bool TryOwnerPosition(EngineSession s, int slot, out float ux, out float uy, bool sub = false)
		{
			ux = uy = 0f;
			if (sub)
			{
				if (NativeNana.ReadStateSub(slot, NativeNana.SubPartner, out MtbFighterState nana) < 0 || nana.Exists == 0)
					return false;
				ux = nana.PosX; uy = nana.PosY;
				return true;
			}
			if (slot == 0)
			{
				if (!s.HasFighter || s.LocalDetached)
					return false;
				ux = s.State.PosX; uy = s.State.PosY;
				return true;
			}
			if (!s.HasOther(slot))
				return false;
			ux = s.OtherStates[slot].PosX; uy = s.OtherStates[slot].PosY;
			return true;
		}

		private static bool TryItem(EngineSession s, uint uid, out MtbItemState item)
		{
			int n = Math.Clamp(s.ItemCount, 0, s.Items.Length);
			for (int i = 0; i < n; i++)
			{
				if (s.Items[i].Uid == uid)
				{
					item = s.Items[i];
					return true;
				}
			}
			item = default;
			return false;
		}

		private static float _itemDirThreshold = -1f;

		/// <summary>it_804D6D28->x78 (MtbHitStats.ItemDirThreshold), read once; 0 when the DLL cannot say (every item then uses the positions).</summary>
		private static float ItemDirThreshold()
		{
			if (_itemDirThreshold < 0f)
				_itemDirThreshold = HitBridgeNative.ReadStats(out MtbHitStats st) == 0 && st.ItemDirThreshold > 0f ? st.ItemDirThreshold : 0f;
			return _itemDirThreshold;
		}

		/// <summary>
		/// Same-step item snapshot for an item capsule. A uid that is absent, or present twice with different kinds, fails open.
		/// Body capsules use the slot's last finite fighter kind and action, and only when that slot exists.
		/// </summary>
		private static bool MewtwoDisableLaunchFor(EngineSession s, in MtbHitbox h)
		{
			if (s == null)
				return false;
			int itemKind = 0;
			var lookup = MewtwoDisableNpcLaunch.KindLookup.Missing;
			if (h.OwnerKind == MewtwoDisableNpcLaunch.OwnerItem)
			{
				int n = s.ItemCount;
				if (n < 0)
					n = 0;
				if (n > s.Items.Length)
					n = s.Items.Length;
				if (n == 0)
					lookup = MewtwoDisableNpcLaunch.TryResolveKind(h.ItemUid, ReadOnlySpan<MewtwoDisableNpcLaunch.ItemKindRow>.Empty, out itemKind);
				else
				{
					Span<MewtwoDisableNpcLaunch.ItemKindRow> rows = stackalloc MewtwoDisableNpcLaunch.ItemKindRow[n];
					for (int i = 0; i < n; i++)
						rows[i] = new MewtwoDisableNpcLaunch.ItemKindRow(s.Items[i].Uid, s.Items[i].Kind);
					lookup = MewtwoDisableNpcLaunch.TryResolveKind(h.ItemUid, rows, out itemKind);
				}
			}
			bool known = TryOwnerMotion(s, h.OwnerSlot, out int fighterKind, out int actionState);
			return MewtwoDisableNpcLaunch.Suppress(h.OwnerKind, lookup, itemKind, known, fighterKind, actionState);
		}

		/// <summary>
		/// ItemKind behind an item capsule, from the same-step item snapshot (matched by uid, like <see cref="MewtwoDisableLaunchFor"/>).
		/// -1 for a fighter capsule, for a uid that is absent, or for one stored twice with different kinds: the hit then keeps
		/// the plain effect of its element.
		/// </summary>
		private static int ItemKindOf(EngineSession s, in MtbHitbox h)
		{
			if (s == null || h.OwnerKind != HitBridgeNative.OwnerItem)
				return -1;
			int n = s.ItemCount;
			if (n > s.Items.Length)
				n = s.Items.Length;
			if (n <= 0)
				return -1;
			Span<MewtwoDisableNpcLaunch.ItemKindRow> rows = stackalloc MewtwoDisableNpcLaunch.ItemKindRow[n];
			for (int i = 0; i < n; i++)
				rows[i] = new MewtwoDisableNpcLaunch.ItemKindRow(s.Items[i].Uid, s.Items[i].Kind);
			return MewtwoDisableNpcLaunch.TryResolveKind(h.ItemUid, rows, out int kind) == MewtwoDisableNpcLaunch.KindLookup.Found ? kind : -1;
		}

		private static bool TryOwnerMotion(EngineSession s, int slot, out int fighterKind, out int actionState)
		{
			fighterKind = 0;
			actionState = 0;
			if (s == null || slot < 0 || slot >= MeleeCore.MaxSlots)
				return false;
			if (slot == 0)
			{
				if (!s.HasFighter)
					return false;
				fighterKind = s.State.FighterKind;
				actionState = s.State.ActionState;
				return true;
			}
			if (!s.HasOther(slot))
				return false;
			fighterKind = s.OtherStates[slot].FighterKind;
			actionState = s.OtherStates[slot].ActionState;
			return true;
		}

		/// <summary>Squared distance between the segment a-b and the rectangle (0 when they touch).</summary>
		internal static float SegRectDist2(Vector2 a, Vector2 b, Rectangle r)
		{
			if (r.Contains((int)a.X, (int)a.Y) || r.Contains((int)b.X, (int)b.Y))
				return 0f;
			Vector2 c0 = new(r.Left, r.Top), c1 = new(r.Right, r.Top), c2 = new(r.Right, r.Bottom), c3 = new(r.Left, r.Bottom);
			if (SegmentsCross(a, b, c0, c1) || SegmentsCross(a, b, c1, c2) || SegmentsCross(a, b, c2, c3) || SegmentsCross(a, b, c3, c0))
				return 0f;
			float d = Math.Min(PointRectDist2(a, r), PointRectDist2(b, r));
			d = Math.Min(d, PointSegDist2(c0, a, b));
			d = Math.Min(d, PointSegDist2(c1, a, b));
			d = Math.Min(d, PointSegDist2(c2, a, b));
			return Math.Min(d, PointSegDist2(c3, a, b));
		}

		private static float PointRectDist2(Vector2 p, Rectangle r)
		{
			float dx = Math.Max(Math.Max(r.Left - p.X, 0f), p.X - r.Right);
			float dy = Math.Max(Math.Max(r.Top - p.Y, 0f), p.Y - r.Bottom);
			return dx * dx + dy * dy;
		}

		private static float PointSegDist2(Vector2 p, Vector2 a, Vector2 b)
		{
			Vector2 ab = b - a;
			float len2 = ab.LengthSquared();
			float t = len2 > 0f ? Math.Clamp(Vector2.Dot(p - a, ab) / len2, 0f, 1f) : 0f;
			return Vector2.DistanceSquared(p, a + ab * t);
		}

		private static bool SegmentsCross(Vector2 p1, Vector2 p2, Vector2 q1, Vector2 q2)
		{
			float Cross(Vector2 o, Vector2 u, Vector2 v) => (u.X - o.X) * (v.Y - o.Y) - (u.Y - o.Y) * (v.X - o.X);
			float d1 = Cross(q1, q2, p1), d2 = Cross(q1, q2, p2), d3 = Cross(p1, p2, q1), d4 = Cross(p1, p2, q2);
			return ((d1 > 0f && d2 < 0f) || (d1 < 0f && d2 > 0f)) && ((d3 > 0f && d4 < 0f) || (d3 < 0f && d4 > 0f));
		}

		// ================================================================ direction B

		/// <summary>One tick of the enemies' swings: an enemy out of its Active phase may hit again on its next swing.</summary>
		public static void PostUpdateNpcs()
		{
			HitTickBrain local = _victims.Brains[0];
			for (int i = 0; i < Main.maxNPCs; i++)
				if (!Main.npc[i].active || NpcSwing.PhaseOf(i) != NpcSwing.Phase.Active)
					local.ClearNpcSpent(i);
			// the CPU dummies' own swings (one per enemy and dummy) clear their brains the same way
			HitBridgeDummies.PostUpdateNpcs(Main.LocalPlayer);
			// projectile instances that are gone, for every victim
			foreach (HitTickBrain b in _victims.Brains)
				b.ForgetProjectiles(_projectileGone);
		}

		private static bool ProjectileGone((int WhoAmI, uint Serial, int Penetrate) k)
			=> k.WhoAmI < 0 || k.WhoAmI >= Main.maxProjectiles || !Main.projectile[k.WhoAmI].active
			   || Main.projectile[k.WhoAmI].GetGlobalProjectile<HitBridgeProjectile>().Serial != k.Serial;

		/// <summary>
		/// From HitBridgePlayer.ImmuneTo, for a player the bridge owns: Terraria was about to hurt the fighter. The pending
		/// capture (HitBridgeSystem's Player.Hurt detour) carries the damage and the knockback; the source decides the rule.
		/// The hit is only OFFERED to the tick's arbiter here (B2: <see cref="FlushTick"/> queues one hit per tick, and a
		/// source is spent only when its hit lands). The caller returns true whatever this does, so Terraria's damage,
		/// dodges and debuffs never apply. <paramref name="victimSlot"/> is 0 for the local fighter and the engine slot
		/// (1..3) for a published local-human identity (agent:kimi-p2p4); the default keeps every existing caller intact.
		/// </summary>
		public static void OnHurtAttempt(Player p, PlayerDeathReason src, int cooldownCounter, int damage, int hitDirection, float knockback, int victimSlot = 0)
		{
			var cfg = HitBridgeConfig.Instance;
			EngineSession s = EngineDriver.Session;
			if (s?.Mesh == null || damage <= 0)
				return;
			Vector2 srcPos, srcVel;
			uint flags;
			int kind, index = -1;
			uint gen = 0;
			HitSourceId id;
			uint frame = s.State.Frame;   // the next step's index (mtb.h: apply_frame)
			int window = Math.Max(1, cfg.SpikeWindowFrames);
			src.TryGetCausingEntity(out Entity ent);
			float percent = cfg.Percent(damage, balanceEnemyHit: HumanBalance.Pve(s, victimSlot, InteractionPolicyHost.CpuBalance(s, victimSlot)) && (ent is NPC || ent is Projectile));
			int angle = cfg.IncomingAngle, growth = cfg.IncomingKnockbackGrowth, baseKb = cfg.IncomingBaseKnockback;
			uint element = 0;
			if (ent is NPC npc)
			{
				id = HitSourceId.Npc(npc.whoAmI); gen=ElementalNpcIdentity.GetSerial(npc);
				srcPos = npc.Center; srcVel = npc.velocity; flags = HitBridgeNative.HiContact; kind = HitBridgeLogic.KindNpc; index = npc.whoAmI;
				// R20: an enemy that crossed the fighter between two ticks is already on the far side; the hit comes from where its charge
				// started, so it pushes the way the charge went (Terraria's own direction would send the fighter back where the boss came from).
				if (victimSlot == 0 && NpcSwing.SweptNow(npc.whoAmI) && NpcMotion.TryLastStep(npc, out Vector2 charge))
				{
					srcPos -= charge;
					hitDirection = charge.X < 0f ? -1 : 1;
				}
			}
			else if (ent is Projectile proj)
			{
				uint serial = proj.GetGlobalProjectile<HitBridgeProjectile>().Serial;
				// boss-hits-debuffs-team: a stream or a listed beam re-hits at HitTickBrain.ContinuousRehitFrames. A ball whose old positions
				// reached outside its box (DD2BetsyFireball) does not. A mod beam does only when ModLineHit says the hit was a line.
				Rectangle damageBox = HitBridgeDummies.DamageHitbox(proj);
				Rectangle fighter = p.getRect();
				bool lineHit = HitBridgeDummies.ModLineHit(proj, damageBox, fighter, !damageBox.Intersects(fighter));
				bool continuous = HitBridgeLogic.IsContinuous(proj.penetrate, proj.aiStyle, proj.type, lineHit);
				id = HitSourceId.Projectile(proj.whoAmI, serial, proj.penetrate, continuous);
				srcPos = proj.Center; srcVel = proj.velocity; flags = HitBridgeNative.HiProjectile; kind = HitBridgeLogic.KindProjectile;
				index = proj.whoAmI; gen = serial;

			}
			else if (cooldownCounter == ImmunityCooldownID.Lava)
			{
				// Brinstar's acid (docs/LAVA_BRINSTAR.md). With an MTB v2.16 DLL the engine applies it itself, every frame, from the
				// lava rectangles HitBridgeLava sends: nothing to queue here (Terraria's damage and On Fire! are still blocked by
				// HitBridgePlayer). Without it: the same values through the queue, one hit per 30 frames (the shield then absorbs it).
				if (!cfg.LavaAsHit || HitBridgeLava.Native)
					return;
				id = HitSourceId.Lava();
				srcPos = p.Bottom; srcVel = Vector2.Zero; flags = HitBridgeNative.HiEnvironment; kind = HitBridgeLogic.KindEnvironment;
				percent = BrinstarAcid.Damage;
				angle = BrinstarAcid.KbAngle; growth = (int)BrinstarAcid.KbGrowth; baseKb = (int)BrinstarAcid.BaseKb; element = BrinstarAcid.Element;
				window = BrinstarAcid.RehitFrames;
			}
			else if (cooldownCounter == ImmunityCooldownID.TileContactDamage)
			{
				id = HitSourceId.Tiles();
				srcPos = p.Bottom + new Vector2(0f, 8f); srcVel = Vector2.Zero; flags = HitBridgeNative.HiEnvironment; kind = HitBridgeLogic.KindEnvironment;
			}
			else
			{
				return;   // falls, drowning and the rest: Melee has its own landing, and nothing else maps to a hitbox
			}
			HitBridgeLogic.HitRequest request = new HitBridgeLogic.HitRequest
			{
				ApplyFrame = frame,
				Percent = percent,
				Angle = angle,
				Growth = growth,
				BaseKb = baseKb,
				Element = element,
				Kind = kind,
				Flags = flags,
				Index = index,
				Gen = gen,
				HitDirection = hitDirection,
				OriginPxX = s.Mesh.OriginPxX,
				OriginPxY = s.Mesh.OriginPxY,
				SrcPxX = srcPos.X,
				SrcPxY = srcPos.Y,
				VelPxX = srcVel.X,
				VelPxY = srcVel.Y,
				FighterCenterPxX = p.Center.X,
			};
			if (ent is NPC incomingNpc)
			{
				bool human = HumanBalance.Pve(s, victimSlot, InteractionPolicyHost.CpuBalance(s, victimSlot));
				bool shot = DeflectPolicy.ContactShot(DeflectFacts.IsProjectileNpc(incomingNpc), incomingNpc.type);
				HitBridgeLogic.ApplyReaction(ref request, shot
					? IncomingHitReactions.ForContactShot(incomingNpc.width, incomingNpc.height, incomingNpc.scale, cfg, human)
					: IncomingHitReactions.ForNpc(incomingNpc, cfg, human));
			}
			else if (ent is Projectile incomingProjectile)
			{
				HitBridgeLogic.ApplyReaction(ref request, IncomingHitReactions.ForProjectile(incomingProjectile, damage, cfg, human: HumanBalance.Pve(s, victimSlot, InteractionPolicyHost.CpuBalance(s, victimSlot))));
				DeerclopsIceLaunch.Stamp(incomingProjectile.type, ref request);
			}
			bool offered = OfferTo(victimSlot, id, request, knockback, damage, window, cfg);
			// d2d-reflect (log only): the class of a projectile that reached the fighter (DeflectBridge takes the ones a bubble meets first).
			if (offered && cfg.LogHits)
			{
				if (ent is Projectile shot)
					Log($"[hit bridge] B: deflect class of {shot.Name} (projectile type {shot.type}): {DeflectPolicy.Describe(DeflectFacts.Classify(shot))} (it reached the fighter: no bubble took it)");
				else if (ent is NPC orb && DeflectFacts.IsProjectileNpc(orb))
					Log($"[hit bridge] B: deflect class of {orb.TypeName} (projectile NPC type {orb.type}): {DeflectPolicy.Describe(DeflectFacts.Classify(orb))} (it reached the fighter: no bubble took it)");
			}
		}

		/// <summary>
		/// Offers one Terraria hit to one victim's arbiter (0 = the local fighter, 1..3 = a CPU dummy): skipped
		/// when its source is spent for that victim, else built (VictimSlot = slot, a new sequence number) and offered. True when
		/// it was offered. HitBridgeDummies calls it for the dummies with the same rules as <see cref="OnHurtAttempt"/>.
		/// nana-hits: <paramref name="victim"/> is a <see cref="HitVictimSet"/> index; a slot's Nana (4..7) has her own arbiter and shield, and
		/// the role, the cheat and the permissions of her slot.
		/// </summary>
		public static bool OfferTo(int victim, HitSourceId id, HitBridgeLogic.HitRequest req, float knockback, int damage, int window,
		                           HitBridgeConfig cfg)
		{
			if ((uint)victim >= (uint)HitVictimSet.Victims)
				return false;
			int slot = HitVictimSet.SlotOf(victim);
			// pause-menu (Cheats > Immune To Everything): not offered, so not spent and no recovery window either; the source stays
			// harmless for as long as the cheat is on.
			if (CheatImmune(slot))
				return false;
			// R19: while the victim's shield is up NOTHING from Terraria reaches it, whatever the source (enemy, projectile vanilla or
			// modded, trap, tile, lava fallback): the native shield only stops what Melee's own rule says (a hazard is never shielded,
			// a small bubble leaves the head and feet out, Link's passive shield is frontal). Not offered means not spent: the same swing,
			// projectile or spike can still hit once the shield is down, and no recovery window starts (nothing was received).
			// native-v249 (row 18, MTB v2.49): with the shield up, an enemy's contact or a projectile is offered as a SHIELD-ONLY hit: the
			// engine records it on the raised Guard shield (Melee's shield damage and shieldstun, once) or drops it, never damage; then
			// the brain's 1 s shield window offers nothing more (HitTickBrain.ShieldWindowFrames: one registered attack however many
			// enemies). Tiles and lava, and any hit with a DLL before v2.49, stay blocked here as before.
			bool duel = id.Kind == HitBridgeLogic.KindTerrarian;
			bool shieldUp = (duel || cfg.ShieldBlocksTerrariaDamage) && ShieldRaisedOn(victim, duel);
			if (shieldUp && !(HitBridgeNative.ShieldOnlyAvailable && HitBridgeLogic.ShieldTakesHit(id.Kind)))
			{
				ShieldBlocked++;
				if (cfg.LogHits && unchecked(req.ApplyFrame - _shieldLogFrame) >= 60u)   // one line per second at most
				{
					_shieldLogFrame = req.ApplyFrame;
					Log($"[hit bridge] B: shield up, {id} not offered{(victim == 0 ? "" : $" to {NameOf(victim)}")} ({ShieldBlocked} blocked so far)");
				}
				return false;
			}
			HitTickBrain brain = _victims.Brains[victim];
			ConfigureBrain(victim, EngineDriver.Session, cfg);
			if (brain.IsSpent(id, req.ApplyFrame, window))
				return false;   // this swing / projectile / spike window already hit this victim
			// R29/D12 (InteractionPolicy), before anything is offered, spent, queued or sampled: a CPU fighter takes the
			// environment only (an enemy's contact, its or a Terrarian's projectile and an untraced one never reach it).
			if (duel ? !TerrarianDuel.Allows(Main.LocalPlayer, EngineDriver.Session, slot) : !InteractionPolicyHost.MayOffer(slot, in id))
				return false;
			req.VictimSlot = slot;
			req.VictimSub = HitVictimSet.IsPartner(victim) ? NativeNana.SubPartner : NativeNana.SubMain;
			req.Seq = ++_seq;
			if (shieldUp)
				req.Flags |= HitBridgeNative.HiShieldOnly;
			MtbIncomingHit hit = HitBridgeLogic.BuildIncomingHit(in req);
			if (!(hit.Damage > 0f))
				return false;
			bool offered = brain.Offer(id, in hit, knockback, damage, req.ApplyFrame, window);
			if (shieldUp && !offered)
			{
				ShieldBlocked++;   // inside the shield window (or spent): blocked without a cost
				if (cfg.LogHits && unchecked(req.ApplyFrame - _shieldLogFrame) >= 60u)
				{
					_shieldLogFrame = req.ApplyFrame;
					Log($"[hit bridge] B: shield up, {id} blocked inside the 1 s shield window{(victim == 0 ? "" : $" of {NameOf(victim)}")} ({ShieldBlocked} blocked so far)");
				}
			}
			if (offered && cfg.LogHits)
				Log($"[hit bridge] B: offered {id}{(victim == 0 ? "" : $" to {NameOf(victim)}")}: {damage} damage -> {hit.Damage:0.##} %, knockback {knockback:0.##}" +
					(req.Flinchless ? " (flinchless)" : "") + (shieldUp ? " (shield up: Melee's shield damage and shieldstun only)" : ""));
			return offered;
		}

		/// <summary>Drops hits queued for one victim before they can land on a later life of that slot.</summary>
		public static void DiscardPendingVictim(int slot)
		{
			if ((uint)slot >= (uint)HitVictimSet.Slots)
				return;
			_victims.Brains[slot].DiscardCandidates();
			_victims.Brains[HitVictimSet.PartnerOf(slot)].DiscardCandidates();
		}

		/// <summary>How many hits are queued for that victim this tick. -1 when the slot is outside the arbiter.</summary>
		public static int PendingCandidates(int slot)
			=> (uint)slot < (uint)HitVictimSet.Slots ? _victims.Brains[slot].CandidateCount : -1;

		/// <summary>
		/// From HitBridgeSystem.PostUpdateEverything: the Terraria tick is over, every Hurt of it was offered. Queues the ONE
		/// hit of the tick (B2); the engine drains it inside its next step.
		/// </summary>
		public static void FlushTick()
		{
			Player p = Main.LocalPlayer;
			EngineSession s = EngineDriver.Session;
			bool owns = (Owns(p) || OwnsCompanions(p)) && s?.Mesh != null;
			if (owns)
				HitBridgeDummies.OfferTick(p, s);   // the dummies' hazards of this tick (agent:bridge-dummies)
			if (_victims.CandidateCount == 0)
				return;
			if (!owns)
			{
				_victims.DiscardCandidates();
				return;
			}
			var cfg = HitBridgeConfig.Instance;
			uint frame = s.State.Frame;
			_victims.Flush(frame, _apply, _readStats, PerSlot, _results);
			for (int v = 0; v < HitVictimSet.Victims; v++)
			{
				HitTickBrain.FlushResult r = _results[v];
				if (!r.HadCandidates)
					continue;
				if (r.Queued)
					Queued++;
				else if (!r.Busy)
				{
					Refused++;
					// -61 is one code for many fields. One counter per field, so the next reason is not hidden behind a single LogOnce.
					if (r.Rc == HitBridgeNative.E_HIT)
					{
						string line = HitRefusalLog.Note(in r.Hit, r.NextFrame);
						if (line != null)
							Log("[hit bridge] " + line);
					}
					else
						LogOnce($"mtb_apply_hit: {HitBridgeNative.Describe(r.Rc)}");
				}
				if (cfg.LogHits)
				{
					string what = r.Queued ? $"queued for step {frame}" : r.Busy ? "dropped (a hit is still in flight)" : HitBridgeNative.Describe(r.Rc);
					Log($"[hit bridge] B: tick with {r.Candidates} hit(s){(v == 0 ? "" : $" for {NameOf(v)}")}: {r.Winner} (knockback {r.WinnerKnockback:0.##}, " +
					    $"{r.WinnerDamage} damage) {what}" + (r.Superseded > 0 ? $"; {r.Superseded} other(s) of the tick lost the arbitration" : ""));
				}
			}
		}

		/// <summary>After an engine step: did each hit in flight land? A rejected one (shield, intangible...) gives its source back
		/// (and, D-coord-hit-arbiter (1), the sources that lost to it in its tick).</summary>
		private static void ResolveInFlight(HitBridgeConfig cfg)
		{
			if (!_victims.AnyInFlight)
				return;
			_victims.Resolve(_readStats, PerSlot, _fates, _stepFrame);
			ResolvePlayerAttacks();
			if (!cfg.LogHits)
				return;
			for (int v = 0; v < HitVictimSet.Victims; v++)
			{
				HitTickBrain.Fate fate = _fates[v];
				if (fate != HitTickBrain.Fate.None && fate != HitTickBrain.Fate.Pending)
					Log($"[hit bridge] B: the engine's verdict on the queued hit{(v == 0 ? "" : $" for {NameOf(v)}")}: {fate}" +
					    (fate == HitTickBrain.Fate.Applied ? "" : fate == HitTickBrain.Fate.Countered ? " -- a counter answered it: spent, no invulnerability"
					     : fate == HitTickBrain.Fate.ShieldHit ? " -- Melee's shield damage and shieldstun on the raised shield: spent, 1 s shield window" : " -- its swing / projectile can hit again"));
			}
		}

		// ================================================================ log

		private static readonly HashSet<string> _onceKeys = new();

		private static void LogOnce(string what)
		{
			if (_onceKeys.Add(what))
				Log("[hit bridge] " + what + " (logged once)");
		}

		private static void LogStats()
		{
			_lastStatsLogStep = _steps;
			if (HitBridgeNative.ReadStats(out MtbHitStats st) != 0)
				return;
			if (st.Queued == _lastStats.Queued && st.Refused == _lastStats.Refused && Strikes == 0)
				return;
			_lastStats = st;
			HitTickBrain b0 = _victims.Brains[0];
			Log($"[hit bridge] strikes {Strikes}; blocked by a raised shield before the engine {ShieldBlocked}; engine: queued {st.Queued}, applied {st.Applied}, shielded {st.Shielded}, " +
			    $"intangible {st.Intangible}, invincible {st.Invincible}, log full {st.LogFull}, expired {st.Expired}, refused {st.Refused}; " +
			    $"arbiter: offered {b0.Offered}, queued {b0.Queued}, lost the arbitration {b0.Superseded}, queue refused {b0.QueueRefused}, busy {b0.Busy}, " +
			    $"losers given back {b0.LosersReturned}");
			for (int v = 1; v < HitVictimSet.Victims; v++)
			{
				HitTickBrain b = _victims.Brains[v];
				if (b.Offered > 0)
					Log($"[hit bridge] {NameOf(v)}{(HitVictimSet.IsPartner(v) ? "" : " (CPU dummy)")}: offered {b.Offered}, queued {b.Queued}, applied {b.FateCount[(int)HitTickBrain.Fate.Applied]}, " +
					    $"shielded {b.FateCount[(int)HitTickBrain.Fate.Shielded]}, lost the arbitration {b.Superseded}, busy {b.Busy}; " +
					    $"{(PerSlot ? "per-victim engine counters" : $"one hit in flight for the whole engine (held back {_victims.HeldBack})")}");
			}
		}

		private static void Log(string msg) => ModContent.GetInstance<MeleeTerraria>()?.Logger.Info(msg);
	}

	/// <summary>A serial per projectile instance: a recycled whoAmI is a new projectile for the one-hit rule.</summary>
	public class HitBridgeProjectile : GlobalProjectile
	{
		private static uint _next;

		public override bool InstancePerEntity => true;

		public uint Serial;

		/// <summary>d2d-reflect: the life it was born with (a reflect leaves it half, as Melee's half-life timer), taken at its FIRST AI so
		/// that the shooter's own adjustment after NewProjectile counts (review R1), and the slots whose reflect / absorb bubble already took
		/// it (bit = slot: Melee's victim list, one meeting per fighter).</summary>
		public int SpawnTimeLeft;
		public int DeflectedBy;
		private bool _lifeTaken;

		/// <summary>d2d-reflect: a human fighter reflected it, so it is now the local player's and friendly by Melee's reflect, not a Terraria
		/// tool: TerrariaLockout.IsLockedOutTool lets it hit NPCs (review R1 finding 1).</summary>
		public bool Reflected;

		/// <summary>Row 101: the Melee percent the reflected projectile carries (DeflectPolicy.ReflectedPercent) and the reflecting slot.</summary>
		public float ReflectedPercent;
		public int ReflectedSlot;

		/// <summary>The slot that sent a shot of the Terrarian back at him in PvP; 0: none.</summary>
		public int ReturnedBy;

		/// <summary>Row 101: a reflected projectile never hits a held enemy and never one the conversion gives 0 damage (as the bridge's own hits).</summary>
		public override bool? CanHitNPC(Projectile projectile, NPC target)
		{
			if (!Reflected) return null;
			if (NpcGrab.IsHeld(target.whoAmI) || NpcDamageProfile.NormalizedDamage(target, ReflectedPercent,
			    HitBridgeConfig.Instance, HumanBalance.Applies(EngineDriver.Session, ReflectedSlot)) <= 0) return false;
			return null;
		}

		/// <summary>Row 101: its damage is a fighter hit's (the normal fighter-to-NPC conversion of its Melee percent, enemy defense not applied,
		/// no critical, no floating number: U03), not the Terraria damage it would have done to the player.</summary>
		public override void ModifyHitNPC(Projectile projectile, NPC target, ref NPC.HitModifiers modifiers)
		{
			if (!Reflected) return;
			int damage = NpcDamageProfile.NormalizedDamage(target, ReflectedPercent, HitBridgeConfig.Instance,
			    HumanBalance.Applies(EngineDriver.Session, ReflectedSlot));
			modifiers.ModifyHitInfo += (ref NPC.HitInfo hit) =>
			{
				hit.Damage = damage;
				hit.Crit = false;
				hit.HideCombatText = true;
			};
		}

		/// <summary>True for a projectile a human fighter reflected (see <see cref="Reflected"/>).</summary>
		public static bool IsReflected(Projectile proj) => proj.TryGetGlobalProjectile(out HitBridgeProjectile g) && g.Reflected;

		public int SourceNpcType = -1, SourceRootType = -1;
		public bool SourceBossOrMiniboss;

		/// <summary>R29/D12: where it was born (an enemy, a Terrarian, the world's tiles, or Unknown), never rewritten by an owner change.</summary>
		public InteractionPolicy.Origin Origin;

		/// <summary>d2d-reflect: after its AI and before Terraria moves it and checks it against the player, a hostile projectile may meet a
		/// human fighter's reflect or absorb bubble (DeflectBridge; returns at once while no bubble is up).</summary>
		public override void PostAI(Projectile projectile)
		{
			if (!_lifeTaken)
			{
				_lifeTaken = true;
				SpawnTimeLeft = projectile.timeLeft;
			}
			DeflectBridge.ProjectilePostAI(projectile, this);
			HitBridgeDummies.PlayerShot(projectile, this);
		}

		internal static uint LastSerial => _next;

		public override void OnSpawn(Projectile projectile, IEntitySource source)
		{
			Serial = ++_next;
			SpawnTimeLeft = projectile.timeLeft;   // until its first AI (PostAI) takes the real one
			_lifeTaken = false;
			DeflectedBy = 0;
			Reflected = false;
			ReflectedPercent = 0f; ReflectedSlot = -1; ReturnedBy = 0;
			InteractionPolicy.Spawn spawn = InteractionSpawn.Of(source, out Projectile parentProjectile);
			Origin = parentProjectile == null ? InteractionPolicy.SpawnOrigin(spawn)
				: InteractionPolicy.SpawnOrigin(spawn, parentProjectile.TryGetGlobalProjectile<HitBridgeProjectile>(out var parentOrigin) ? parentOrigin.Origin : InteractionPolicy.Origin.Unknown, parentProjectile.trap);
			SourceNpcType = SourceRootType = -1; SourceBossOrMiniboss = false;
			if (source is EntitySource_Parent parent)
			{
				if (parent.Entity is NPC npc)
				{
					SourceNpcType = npc.type;
					SourceRootType = NpcDamageProfile.Root(npc).type;
					SourceBossOrMiniboss = IncomingHitReactions.BossOrMiniboss(npc);
				}
				else if (parent.Entity is Projectile previous && previous.TryGetGlobalProjectile<HitBridgeProjectile>(out var origin))
				{
					SourceNpcType = origin.SourceNpcType; SourceRootType = origin.SourceRootType;
					SourceBossOrMiniboss = origin.SourceBossOrMiniboss;
				}
			}
		}
	}
}
