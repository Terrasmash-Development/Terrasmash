// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// The single registry of local human participants (P1 plus the P2..P4 local humans) for NPC targeting and
	/// participation counts. One immutable snapshot per synchronization; consumers read the snapshot, never the
	/// mutable records. Main.player is never replaced and the real P1 object is never written: the registry only
	/// lends private, owned, ephemeral Player identities at unused host indices so vanilla selectors and readers
	/// can resolve the extra humans, and adapts eligibility reads so a native engine KO of P1 (whose real
	/// Player stays active and not dead) removes P1 from targeting until the engine respawns it.
	///
	/// Handle = (sessionEpoch, participantEpoch, lifeEpoch, engineSlot, humanPort). A retired or superseded
	/// handle is rejected even if the host index and object still match. The engine owns physics, HP, KO and
	/// respawn; this table owns identity, participation and count semantics only (docs: NPC participant contract,
	/// agent:kimi-p2p4).
	/// </summary>
	public static class LocalParticipantRegistry
	{
		/// <summary>Opaque participant identity. Equal handles mean the same connected life of the same human.</summary>
		public readonly struct Handle : IEquatable<Handle>
		{
			public readonly int SessionEpoch, ParticipantEpoch, LifeEpoch, EngineSlot, HumanPort;
			public Handle(int sessionEpoch, int participantEpoch, int lifeEpoch, int engineSlot, int humanPort)
			{
				SessionEpoch = sessionEpoch; ParticipantEpoch = participantEpoch; LifeEpoch = lifeEpoch;
				EngineSlot = engineSlot; HumanPort = humanPort;
			}
			public bool Equals(Handle o) => SessionEpoch == o.SessionEpoch && ParticipantEpoch == o.ParticipantEpoch &&
				LifeEpoch == o.LifeEpoch && EngineSlot == o.EngineSlot && HumanPort == o.HumanPort;
			public override bool Equals(object o) => o is Handle h && Equals(h);
			public override int GetHashCode() => HashCode.Combine(SessionEpoch, ParticipantEpoch, LifeEpoch, EngineSlot, HumanPort);
			public override string ToString() => $"s{SessionEpoch}.p{ParticipantEpoch}.l{LifeEpoch}.slot{EngineSlot}.port{HumanPort}";
		}

		/// <summary>Per-slot mutable record. Read only through the predicates and the frame snapshot.</summary>
		private struct SlotRecord
		{
			public bool Human, Connected, Alive, StaminaDead, Spectator, Eliminated, Instantiated;
			public int ControllerPort, Index;
			public uint LifeEpoch, ParticipantEpoch;
			public Vector2 Position, Velocity;
			public int Width, Height, Direction, Hp, HpMax, StocksLeft;
		}

		private sealed class Identity
		{
			public int Slot;
			public int Generation;
		}

		private static readonly ConditionalWeakTable<Player, Identity> Identities = new();
		private static readonly Player[] Fighters = new Player[4];
		private static readonly SlotRecord[] Records = new SlotRecord[4];
		private static Player[] _table, _host, _reservedHost;
		private static bool[] _reserved;
		private static readonly List<int> Leases = new();
		private static object _sessionTag;
		private static int _creation, _sessionEpoch, _eventEpoch, _p1Stocks = -1;
		private static bool _localEligible = true, _localParticipant = true;

		/// <summary>True while the registry serves identities this frame (gate decided by LocalParticipantSystem).</summary>
		public static bool Enabled { get; private set; }
		/// <summary>Connected human participants of the current snapshot (P1 included). This is the difficulty/participation count.</summary>
		public static int ParticipantCount { get; private set; }
		/// <summary>Participants whose body is alive and targetable right now (AI/despawn count). Never above ParticipantCount.</summary>
		public static int LiveCount { get; private set; }
		/// <summary>Monotonic event counter; LifeCreated/LifeEnded/retire ordering is observable through it.</summary>
		public static int EventEpoch => _eventEpoch;
		/// <summary>Read-only event log (newest last, capped) for diagnostics and probes.</summary>
		public static readonly List<string> EventLog = new();

		private static void Note(string what)
		{
			_eventEpoch++;
			EventLog.Add($"{_eventEpoch}:{what}");
			if (EventLog.Count > 200) EventLog.RemoveRange(0, EventLog.Count - 200);
		}

		/// <summary>Native engine KO is a targeting-eligibility transition, never a write to the real local Player.</summary>
		public static bool LocalEligible => _localEligible;
		/// <summary>P1 stays in the difficulty cohort through a temporary KO and leaves it when eliminated.</summary>
		public static bool LocalParticipant => _localParticipant;

		public static void SetLocalEligibility(bool eligible) => SetLocalParticipation(_localParticipant, eligible);

		/// <summary>P1 cohort membership and liveness. Elimination drops the cohort entry; a temporary KO does not.</summary>
		public static void SetLocalParticipation(bool participant, bool eligible)
		{
			if (!Enabled)
			{
				_localParticipant = participant;
				_localEligible = eligible;
				return;
			}
			if (_localParticipant && !participant)
			{
				_localParticipant = false;
				if (_localEligible)
				{
					_localEligible = false;
					Records[0].LifeEpoch++;
					InvalidateTargetsOf(Main.myPlayer);
					HitBridge.DiscardPendingVictim(0);
				}
				Note("P1 left the cohort (eliminated)");
				return;
			}
			if (!_localParticipant && participant)
			{
				_localParticipant = true;
				Records[0].ParticipantEpoch++;
				Note("P1 rejoined the cohort");
			}
			if (_localEligible && !eligible)
			{
				Records[0].LifeEpoch++;
				InvalidateTargetsOf(Main.myPlayer);
				HitBridge.DiscardPendingVictim(0);
				Note("P1 life ended (engine KO): targets invalidated");
			}
			else if (!_localEligible && eligible)
			{
				Records[0].LifeEpoch++;
				Note("P1 life created (engine respawn)");
			}
			_localEligible = eligible;
		}

		/// <summary>A stock loss the sync did not observe as a dead body still ends that life.</summary>
		public static void NoteLocalStocks(int stocksLeft)
		{
			if (Enabled && _localEligible && _p1Stocks > 0 && stocksLeft >= 0 && stocksLeft < _p1Stocks)
			{
				Records[0].LifeEpoch++;
				InvalidateTargetsOf(Main.myPlayer);
				HitBridge.DiscardPendingVictim(0);
				Note("P1 stock lost without a dead sample");
			}
			_p1Stocks = stocksLeft;
		}

		/// <summary>
		/// RespawnPercent returned success without a sampled KO. The previous life ends immediately so a queued hit
		/// cannot land on the body that comes back in the same dispatch.
		/// </summary>
		public static void NotifyEngineRespawn(int slot)
		{
			if (!Enabled || slot < 0 || slot > 3) return;
			if (slot == 0)
			{
				if (!_localEligible) return;
				_localEligible = false;
				Records[0].LifeEpoch++;
				InvalidateTargetsOf(Main.myPlayer);
				HitBridge.DiscardPendingVictim(0);
				Note("P1 respawn without a KO sample");
				return;
			}
			ref var r = ref Records[slot];
			if (!r.Alive) return;
			r.LifeEpoch++;
			r.Alive = false;
			Tombstone(slot, ref r);
			HitBridge.DiscardPendingVictim(slot);
			Note($"slot{slot} respawn without a KO sample");
		}

		/// <summary>
		/// hotfix-bossrush (item 1; R2, review R1 finding 1): the NPC whose AI runs now when a running Boss Rush owns it. Set and given
		/// back around the whole NPC.AI call in a try/finally (BossRushSystem's On_NPC.AI detour: exceptions and nested AIs included),
		/// cleared again after the NPC update and on reset. Only that NPC's own reads keep seeing P1 through P1's native KO, so the
		/// boss never takes its "target dead" branch (BossRush.KoTargetRule); every other reader (another NPC, a projectile, a static
		/// selector) keeps the KO view.
		/// </summary>
		public static readonly BossRush.AiReaderContext OwnedBossAi = new();

		/// <summary>Adapts an active/dead field read inside a rewritten consumer: reports the local Player as dead
		/// during a native engine KO while its real fields stay active/not-dead (host identity intact).</summary>
		public static bool ReadEligibility(Entity entity, bool original, bool deadField) => ReadEligibility(entity, original, deadField, null);

		/// <summary>The same read by an NPC (<paramref name="reader"/>): the owned boss whose AI runs keeps the real fields (R2).</summary>
		public static bool ReadEligibility(Entity entity, bool original, bool deadField, NPC reader)
			=> BossRush.KoTargetRule.HidesLocal(Enabled, _localEligible, OwnedBossAi.Exempts(reader)) && ReferenceEquals(entity, Main.LocalPlayer) ? deadField : original;

		/// <summary>
		/// True when <paramref name="index"/> is a human this hostile selector may chase.
		/// A native KO leaves the real local Player active and not dead; that object is not a target.
		/// 255 and any other empty slot are not targets. Feature-off callers should not consult this.
		/// </summary>
		public static bool IsHostileTargetIndex(int index) => IsHostileTargetIndex(index, null);

		/// <summary>The same question asked for an NPC's own target (<paramref name="reader"/>): the owned boss whose AI runs keeps P1 through its KO (R2).</summary>
		public static bool IsHostileTargetIndex(int index, NPC reader)
		{
			if (!Enabled || (uint)index >= (uint)Main.maxPlayers) return false;
			Player[] table = TargetPlayers();
			if (table == null || (uint)index >= (uint)table.Length) return false;
			Player player = table[index];
			if (player == null || !player.active || player.dead) return false;
			if (ReferenceEquals(player, Main.LocalPlayer)) return BossRush.KoTargetRule.LocalIsTarget(_localParticipant, _localEligible, OwnedBossAi.Exempts(reader));
			if (!Identities.TryGetValue(player, out var id) || (uint)id.Slot >= (uint)Records.Length) return false;
			ref var record = ref Records[id.Slot];
			return record.Alive && record.Connected && !record.Spectator && !record.Eliminated
				&& ReferenceEquals(Fighters[id.Slot], player);
		}

		public static bool IsRealLocal(Player player) => player != null && ReferenceEquals(player, Main.LocalPlayer) && !IsEphemeral(player);
        public static int CommandSlot(Player player) => IsRealLocal(player) ? (Enabled && LocalEligible ? 0 : -1) : SlotOf(player);
        public static bool IsEphemeral(Player player) => player != null && Identities.TryGetValue(player, out _);

		public static Player IdentityForSlot(int slot) => slot > 0 && slot < Fighters.Length ? Fighters[slot] : null;

		public static Handle HandleOfSlot(int slot)
		{
			if (slot < 0 || slot >= Records.Length) return default;
			ref var r = ref Records[slot];
			return new Handle(_sessionEpoch, (int)r.ParticipantEpoch, (int)r.LifeEpoch, slot, r.ControllerPort);
		}

		/// <summary>Validates that <paramref name="player"/> is a currently owned, live identity. Foreign claims,
		/// superseded generations, tombstones and host writes all fail closed (-1).</summary>
		public static int SlotOf(Player player)
		{
			if (!Enabled || Main.netMode != NetmodeID.SinglePlayer || player == null || !Identities.TryGetValue(player, out var id) ||
				id.Generation != _sessionEpoch || !ReferenceEquals(Fighters[id.Slot], player) ||
				!Records[id.Slot].Alive || !Records[id.Slot].Connected || Records[id.Slot].Spectator || Records[id.Slot].Eliminated)
				return -1;
			int index = player.whoAmI;
			if (index == Main.myPlayer || (uint)index >= (uint)Main.maxPlayers || _host == null ||
				!ReferenceEquals(_host, Main.player) || !ReferenceEquals(_host[index], player))
				return -1;
			return id.Slot;
		}

		/// <summary>False for a retired, KO'd, reconnected or respawned life, even when the Player object was reused.</summary>
		public static bool IsCurrent(Handle handle)
		{
			if (!Enabled || handle.SessionEpoch != _sessionEpoch || (uint)handle.EngineSlot >= (uint)Records.Length)
				return false;
			ref var r = ref Records[handle.EngineSlot];
			if (handle.ParticipantEpoch != (int)r.ParticipantEpoch || handle.LifeEpoch != (int)r.LifeEpoch)
				return false;
			if (handle.EngineSlot == 0)
				return _localParticipant && _localEligible;
			return r.Alive && r.Connected && !r.Spectator && !r.Eliminated &&
				Fighters[handle.EngineSlot] != null && ReferenceEquals(_host?[r.Index], Fighters[handle.EngineSlot]);
		}

		/// <summary>The player table vanilla target readers see: host objects plus owned identities at their leases.</summary>
		public static Player[] TargetPlayers()
		{
			if (!Enabled || Main.netMode != NetmodeID.SinglePlayer || Main.gameMenu || !ReferenceEquals(_host, Main.player)) return Main.player;
			_table[Main.myPlayer] = _host[Main.myPlayer];
			foreach (int i in Leases)
			{
				Player mine = null;
				for (int slot = 1; slot < Fighters.Length; slot++)
					if (Fighters[slot] != null && Fighters[slot].whoAmI == i) mine = Fighters[slot];
				if (mine != null && !ReferenceEquals(_host[i], mine))
				{
					for (int slot = 1; slot < Fighters.Length; slot++)
						if (ReferenceEquals(Fighters[slot], mine)) Retire(slot, "foreign claim");
				}
				_table[i] = _host[i];
			}
			return _table;
		}

		/// <summary>Explicit resolver for cooperating consumers; an opaque target index is not an engine slot.</summary>
		public static Player Resolve(int index)
		{
			var players = TargetPlayers();
			return (uint)index < (uint)players.Length ? players[index] : null;
		}

		public static void Begin(object sessionTag, int creation, bool enabled)
		{
			if (!enabled || sessionTag == null || Main.netMode != NetmodeID.SinglePlayer || Main.gameMenu) { Reset(false); return; }
			if (!ReferenceEquals(_host, Main.player))
			{
				Reset(true);
				_host = Main.player;
				_table = (Player[])_host.Clone();
				_reserved = new bool[_host.Length];
				_reservedHost = new Player[_host.Length];
			}
			if (!ReferenceEquals(_sessionTag, sessionTag) || _creation != creation || !Enabled)
			{
				Reset(false);
				_sessionTag = sessionTag; _creation = creation; _sessionEpoch++;
				Note("session epoch " + _sessionEpoch);
			}
			Enabled = true;
			for (int i = 0; i < _table.Length; i++) if (!_reserved[i]) _table[i] = _host[i];
		}

		/// <summary>
		/// Publishes one human slot for this synchronization. Eliminated and spectator humans are retired, not
		/// tombstoned (out of participation and counts). A temporary KO keeps the lease but marks the identity
		/// dead and raises a life epoch, so every retained reference to the old life fails validation. The engine
		/// (caller) decides alive/stamina from the authoritative fighter state.
		/// </summary>
		public static void Update(int slot, bool human, bool connected, bool alive, bool staminaDead, bool spectator,
			bool eliminated, int controllerPort, Vector2 position, int width, int height, Vector2 velocity,
			int direction, int hp, int hpMax, int stocksLeft = -1)
		{
			if (!Enabled || slot < 1 || slot > 3) return;
			ref var r = ref Records[slot];
			bool finite = float.IsFinite(position.X) && float.IsFinite(position.Y) && float.IsFinite(velocity.X) && float.IsFinite(velocity.Y);
			if (!human || !connected || !finite || spectator || eliminated)
			{
				if (r.Connected || r.Instantiated) Retire(slot, !human || !connected ? "disconnect/cpu" : "spectator/eliminated");
				r.Human = human; r.Connected = connected;
				return;
			}
			TargetPlayers();
			r.Human = true; r.Connected = true; r.ControllerPort = controllerPort;
			bool wasAlive = r.Alive, wasOut = !r.Instantiated;
			r.Instantiated = true; r.StaminaDead = staminaDead; r.Spectator = false; r.Eliminated = false;
			bool nowAlive = alive && !staminaDead;
			if (wasOut)
			{
				r.LifeEpoch++; r.ParticipantEpoch++;
				Note($"slot{slot} participant epoch {_sessionEpoch}.{r.ParticipantEpoch} (latejoin/creation)");
			}
			if (wasAlive && !nowAlive)
			{
				r.LifeEpoch++;
				HitBridge.DiscardPendingVictim(slot);
				Note($"slot{slot} life ended (lifeEpoch {r.LifeEpoch})");
				Tombstone(slot, ref r);
			}
			else if (!wasAlive && nowAlive)
			{
				r.LifeEpoch++;
				Note($"slot{slot} life created (lifeEpoch {r.LifeEpoch})");
			}
			else if (wasAlive && nowAlive && r.StocksLeft > 0 && stocksLeft >= 0 && stocksLeft < r.StocksLeft)
			{
				r.LifeEpoch++;
				HitBridge.DiscardPendingVictim(slot);
				if (Fighters[slot] != null) InvalidateTargetsOf(Fighters[slot].whoAmI);
				Note($"slot{slot} stock lost without a dead sample (lifeEpoch {r.LifeEpoch})");
			}
			if (stocksLeft >= 0) r.StocksLeft = stocksLeft;
			r.Alive = nowAlive;
			if (!nowAlive) return;
			Player p = Fighters[slot];
			if (p == null)
			{
				int index = -1;
				// A retired lease is never reused within a world: delayed projectile AI may retain the old index.
				for (int i = Math.Min(Main.maxPlayers, _host.Length) - 1; i >= 0; i--)
					if (i != Main.myPlayer && !_reserved[i] && (_host[i] == null || !_host[i].active)) { index = i; break; }
				if (index < 0) { Note($"slot{slot} no free host index (capacity exhausted)"); Retire(slot, "capacity"); return; }
				p = new Player { whoAmI = index, name = "Local fighter " + (slot + 1), active = false };
				// g16c: this object is Main.player[index] and the CanBeHit argument. SetupPlayer once, MeleeModeActive left false.
				HitBridgeDummies.ArmForHooks(p);
				Identities.Add(p, new Identity { Slot = slot, Generation = _sessionEpoch });
				_reserved[index] = true; _reservedHost[index] = _host[index];
				Leases.Add(index);
				_host[index] = _table[index] = Fighters[slot] = p;
				Note($"slot{slot} identity at host index {index}");
			}
			r.Index = p.whoAmI;
			r.Position = position; r.Velocity = velocity; r.Width = width; r.Height = height; r.Direction = direction;
			r.Hp = hp; r.HpMax = hpMax;
			p.oldPosition = p.position; p.position = position;
			p.width = Math.Max(1, width); p.height = Math.Max(1, height); p.velocity = velocity;
			p.direction = direction < 0 ? -1 : 1;
			p.statLifeMax = p.statLifeMax2 = Math.Max(1, hpMax);
			p.statLife = Math.Clamp(hp, 1, p.statLifeMax2);
			p.dead = false; p.ghost = false; p.active = true;
			// The lease stays active and visible to AI. EphemeralAvatarGate skips the vanilla draw.
			// invis must stay false: DrawPlayerFull clears it and draws the full Terrarian when it is true.
			p.invis = false;
			p.name = "";
		}

		private static void Tombstone(int slot, ref SlotRecord r)
		{
			Player p = Fighters[slot];
			if (p != null)
			{
				p.active = false; p.dead = true; p.statLife = 0;
				InvalidateTargetsOf(p.whoAmI);
			}
		}

		private static void InvalidateTargetsOf(int index)
		{
			for (int i = 0; i < Main.maxNPCs; i++)
			{
				NPC npc = Main.npc[i];
				if (npc != null && npc.active && !npc.friendly && !npc.townNPC && npc.target == index) npc.target = 255;
			}
		}

		/// <summary>Drops the identity lease. Tombstones stay in the table (dead) until the world ends; the index
		/// is never reused within the world, so stale references resolve to a dead identity, never a stranger.</summary>
		public static void Retire(int slot, string why)
		{
			if (slot < 1 || slot >= Fighters.Length) return;
			ref var r = ref Records[slot];
			HitBridge.DiscardPendingVictim(slot);
			Player p = Fighters[slot];
			if (p != null)
			{
				p.active = false; p.dead = true; p.statLife = 0;
				InvalidateTargetsOf(p.whoAmI);
				r.LifeEpoch++;
				Note($"slot{slot} retired ({why})");
			}
			Fighters[slot] = null;
			r.Connected = false; r.Alive = false; r.Instantiated = false;
			r.ParticipantEpoch++;
		}

		/// <summary>Revalidates every retained hostile target each frame boundary. A target pointing at a tombstone,
		/// a superseded lease or a foreign claim is cleared to 255; vanilla AI then reselects on its own rules.</summary>
		public static void ValidateRetainedTargets()
		{
			if (!Enabled) return;
			TargetPlayers();
			for (int i = 0; i < Main.maxNPCs; i++)
			{
				NPC npc = Main.npc[i];
				if (npc == null || !npc.active || npc.friendly || npc.townNPC || npc.target < 0) continue;
				int t = npc.target;
				if (t == Main.myPlayer)
				{
					if (!_localEligible) npc.target = 255;
					continue;
				}
				Player shown = Resolve(t);
				// A dead or missing slot is never a current life. The lease index is not reused, and a
				// restored vanilla object at a retired index must not keep the old target either.
				if (shown == null || !shown.active || shown.dead)
				{
					npc.target = 255;
					continue;
				}
				if (Identities.TryGetValue(shown, out var id))
				{
					ref var r = ref Records[id.Slot];
					if (!r.Alive || !ReferenceEquals(Fighters[id.Slot], shown)) npc.target = 255;
				}
			}
		}

		/// <summary>Recomputes the frame snapshot counts. KO keeps participation; eliminated/spectator do not.</summary>
		public static void Commit()
		{
			// P1 is a connected participant by definition; only its liveness follows the engine KO eligibility.
			int participants = _localParticipant ? 1 : 0, live = _localParticipant && _localEligible ? 1 : 0;
			for (int slot = 1; slot < 4; slot++)
			{
				ref var r = ref Records[slot];
				if (r.Human && r.Connected && !r.Spectator && !r.Eliminated && r.Instantiated)
				{
					participants++;
					if (r.Alive) live++;
				}
			}
			ParticipantCount = Enabled ? participants : 0;
			LiveCount = Enabled ? live : 0;
		}

		/// <summary>Read-only per-slot view of the current snapshot for cooperating systems (healing, UI, diagnostics).</summary>
		public readonly struct SlotView
		{
			public readonly int Slot, ControllerPort, HostIndex;
			public readonly Handle Identity;
			public readonly bool Participant, Live;
			public readonly Vector2 Position;
			public readonly int Hp, HpMax;
			public static SlotView Capture(int slot) => new SlotView(slot);

			private SlotView(int slot)
			{
				ref var r = ref Records[slot];
				Slot = slot; ControllerPort = r.ControllerPort; HostIndex = r.Index;
				Identity = new Handle(_sessionEpoch, (int)r.ParticipantEpoch, (int)r.LifeEpoch, slot, r.ControllerPort);
				if (slot == 0)
				{
					Participant = Enabled && _localParticipant; Live = Participant && _localEligible;
					Position = Main.LocalPlayer?.position ?? default; Hp = Main.LocalPlayer?.statLife ?? 0; HpMax = Main.LocalPlayer?.statLifeMax2 ?? 0;
					return;
				}
				Participant = r.Human && r.Connected && !r.Spectator && !r.Eliminated && r.Instantiated;
				Live = Participant && r.Alive;
				Position = r.Position; Hp = r.Hp; HpMax = r.HpMax;
			}
		}

		public static SlotView[] Snapshot()
		{
			var views = new SlotView[4];
			for (int slot = 0; slot < 4; slot++) views[slot] = SlotView.Capture(slot);
			return views;
		}

		/// <summary>
		/// One difficulty encounter. The cohort is the connected human count (temporary KO included), not
		/// <see cref="LiveCount"/>. It freezes at the first <c>ScaleStats</c> of this NPC instance and generation.
		/// A later join does not call <c>ScaleStats</c>, so the boss is not healed or rescaled. A new instance in
		/// the same <c>whoAmI</c>, or the same instance after this generation is retired, is a new encounter.
		/// </summary>
		private sealed class Encounter
		{
			public NPC Npc;
			public int Generation;
			public int Cohort;
			public bool SawActive;
		}

		private static readonly Dictionary<int, Encounter> Encounters = new();
		private static int _nextEncounterGeneration = 1;

		/// <summary>The generation of the active encounter on this NPC, or 0 when it has none.</summary>
		public static int EncounterGeneration(NPC npc)
			=> npc != null && Encounters.TryGetValue(npc.whoAmI, out Encounter enc) && ReferenceEquals(enc.Npc, npc) ? enc.Generation : 0;

		/// <summary>
		/// Freezes <see cref="ParticipantCount"/> for this NPC's current encounter. The same instance keeps that
		/// count. A different instance at the same index starts a new generation at the count of this call.
		/// </summary>
		public static int RecordEncounterCohort(NPC npc)
		{
			if (!Enabled || npc == null) return NPC.GetActivePlayerCount();
			int index = npc.whoAmI;
			if (Encounters.TryGetValue(index, out Encounter enc) && enc.Npc != null && ReferenceEquals(enc.Npc, npc))
				return enc.Cohort;
			if (enc != null)
				Note($"encounter index {index} retired generation {enc.Generation} (replaced)");
			int cohort = ParticipantCount;
			int generation = _nextEncounterGeneration++;
			Encounters[index] = new Encounter { Npc = npc, Generation = generation, Cohort = cohort };
			Note($"encounter index {index} generation {generation} cohort {cohort}");
			return cohort;
		}

		/// <summary>Drops the encounter when its NPC has died, despawned after being active, or an active stranger occupies the index.</summary>
		public static void RetireEndedEncounters()
		{
			if (Encounters.Count == 0) return;
			var drop = new List<int>();
			foreach (var pair in Encounters)
			{
				Encounter enc = pair.Value;
				NPC npc = enc.Npc;
				if (npc == null) { drop.Add(pair.Key); continue; }
				if (npc.active) enc.SawActive = true;
				bool dead = npc.life <= 0;
				bool despawned = enc.SawActive && !npc.active;
				bool replaced = false;
				if (Main.npc != null && pair.Key >= 0 && pair.Key < Main.maxNPCs)
				{
					NPC slot = Main.npc[pair.Key];
					replaced = slot != null && slot.active && !ReferenceEquals(slot, npc);
				}
				if (dead || despawned || replaced) drop.Add(pair.Key);
			}
			foreach (int index in drop)
			{
				if (Encounters.TryGetValue(index, out Encounter enc))
					Note($"encounter index {index} retired generation {enc.Generation} (ended)");
				Encounters.Remove(index);
			}
		}

		/// <summary>SetDefaults recycles the NPC object into a new encounter before vanilla scales it.</summary>
		public static void RetireEncounterForReset(NPC npc)
		{
			if (npc == null || !Encounters.TryGetValue(npc.whoAmI, out Encounter enc) || !ReferenceEquals(enc.Npc, npc))
				return;
			Note($"encounter index {npc.whoAmI} retired generation {enc.Generation} (setdefaults)");
			Encounters.Remove(npc.whoAmI);
		}

		public static bool TryGetCohort(int npcIndex, out int cohort)
		{
			cohort = 0;
			return Encounters.TryGetValue(npcIndex, out Encounter enc) && (cohort = enc.Cohort) >= 0;
		}

		public static void Reset(bool worldEnded)
		{
            NpcTargetWorldState.Reset(); NpcTargetWofLifecycle.Clear();
			for (int slot = 1; slot < Fighters.Length; slot++) Retire(slot, "reset");
			RestorePublished();
			Enabled = false; _sessionTag = null; _localEligible = true; _localParticipant = true; _p1Stocks = -1;
			OwnedBossAi.Clear();
			ParticipantCount = 0; LiveCount = 0;
			Encounters.Clear();
			Array.Clear(Records, 0, Records.Length);
			if (worldEnded)
			{
				_table = _host = _reservedHost = null; _reserved = null; Leases.Clear();
				Identities.Clear();
				Note("world ended: leases released");
			}
		}

		/// <summary>Puts the pre-lease host object back. The index stays reserved until the world ends.</summary>
		private static void RestorePublished()
		{
			if (_host == null || _reserved == null || _reservedHost == null) return;
			for (int i = 0; i < _reserved.Length && i < _host.Length; i++)
			{
				if (_reserved[i] && IsEphemeral(_host[i]))
					_host[i] = _reservedHost[i];
				if (_table != null && i < _table.Length)
					_table[i] = _host[i];
			}
		}
	}
}
