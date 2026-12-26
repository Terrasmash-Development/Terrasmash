// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Reflection;
using Microsoft.Xna.Framework;
using MonoMod.RuntimeDetour;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using MeleeTerraria.Common.Configs;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.Physics;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// Wires the participant registry to the engine and the world (agent:kimi-p2p4). Synchronization runs at the
	/// frame boundaries (after each engine step and before NPC/projectile updates), so identities, eligibility
	/// and counts are one immutable snapshot per frame. The gate is explicit: config flag ON, single player, in
	/// world, the engine owns the local fighter, and the readers installed fail-closed. CPU dummies are never
	/// published: the roster is the connected human ports only. Wall of Flesh commands use the same living participant identities and one native step.
	/// </summary>
	public sealed class LocalParticipantSystem : ModSystem
	{
		private static readonly DummyBody[] Bodies = { new(), new(), new(), new() };
		private static readonly MtbHurtbox[] Capsules = new MtbHurtbox[DummyBody.MaxCapsules];
		
		private static Hook _respawn, _respawnEx;
		private delegate int RespawnTrampoline(int slot, float x, float y, float facing);
		private delegate int RespawnExTrampoline(int slot, int which, float x, float y, float facing);
		private delegate int RespawnHook(RespawnTrampoline orig, int slot, float x, float y, float facing);
		private delegate int RespawnExHook(RespawnExTrampoline orig, int slot, int which, float x, float y, float facing);
		/// <summary>How many times the real RespawnPercent wrapper was entered. A negative native code still counts.</summary>
		public static int EngineRespawnObservations { get; private set; }

		/// <summary>The flag stays off unless every other gate is open. Single player only. The flag is the config's request or, U01,
		/// a living Wall of Flesh with the native bridge (<see cref="WallOfFleshFight"/>).</summary>
		public static bool GateOpen(bool consumersReady, bool gameMenu, int netMode, bool engineReady, bool flag)
			=> consumersReady && !gameMenu && netMode == NetmodeID.SinglePlayer && engineReady && flag;

		/// <summary>Set when the managed respawn wrappers could not be detoured. Life tokens then rely on the sampled sync only.</summary>
		public static string RespawnHookFailure { get; private set; }

		public static void InstallRespawnHooks()
		{
			if (_respawn != null || _respawnEx != null) return;
			try
			{
				var flags = BindingFlags.Public | BindingFlags.Static;
				var respawn = typeof(MeleeModesNative).GetMethod(nameof(MeleeModesNative.RespawnPercent), flags);
				var respawnEx = typeof(MeleeModesNative).GetMethod(nameof(MeleeModesNative.RespawnPercentEx), flags);
				if (respawn == null || respawnEx == null)
					throw new MissingMethodException("RespawnPercent or RespawnPercentEx is missing");
				_respawn = new Hook(respawn, (RespawnHook)OnRespawn);
				_respawnEx = new Hook(respawnEx, (RespawnExHook)OnRespawnEx);
			}
			catch (Exception error)
			{
				RemoveRespawnHooks();
				RespawnHookFailure = error.GetType().Name + ": " + error.Message;
			}
		}

		public static void RemoveRespawnHooks()
		{
			_respawn?.Dispose();
			_respawnEx?.Dispose();
			_respawn = _respawnEx = null;
		}

		private static int OnRespawn(RespawnTrampoline orig, int slot, float x, float y, float facing)
		{
			EngineRespawnObservations++;
			int rc = orig(slot, x, y, facing);
			if (rc >= 0) LocalParticipantRegistry.NotifyEngineRespawn(slot);
			return rc;
		}

		private static int OnRespawnEx(RespawnExTrampoline orig, int slot, int which, float x, float y, float facing)
		{
			EngineRespawnObservations++;
			int rc = orig(slot, which, x, y, facing);
			if (rc >= 0 && which == 0) LocalParticipantRegistry.NotifyEngineRespawn(slot);
			return rc;
		}

		public override void Load()
		{
			LocalParticipantConsumers.Install();
			LocalParticipantConsumers.InstallCountAdapters();
			LocalParticipantIdentities.Install();
			LocalParticipantIdentities.CanRouteHit = () => HitBridge.Owns(Main.LocalPlayer) || HitBridge.OwnsCompanions(Main.LocalPlayer);
			InstallRespawnHooks();
			EngineDriver.AfterStep += AfterStep;
			if (!LocalParticipantConsumers.Ready)
				ModContent.GetInstance<MeleeTerraria>()?.Logger.Warn(
					$"[participants] target consumers disabled (fail-closed): {LocalParticipantConsumers.Failure}");
		}

		public override void Unload()
		{
			EngineDriver.AfterStep -= AfterStep;
			RemoveRespawnHooks();
			LocalParticipantIdentities.Remove();
			LocalParticipantConsumers.Remove();
			LocalParticipantRegistry.Reset(true);
		}

		public override void OnWorldLoad() => LocalParticipantRegistry.Reset(true);
		public override void OnWorldUnload() => LocalParticipantRegistry.Reset(true);
		public override void PreUpdateNPCs() { Synchronize(); LocalParticipantRegistry.ValidateRetainedTargets(); }
		public override void PreUpdateProjectiles() => Synchronize();
		private static void AfterStep(Player player, EngineSession session) { Synchronize(); Common.Audio.MeleeLifeUpAudio.AfterStep(); }
        public override void PostUpdateNPCs()
        {
            Synchronize();
            if(!LocalParticipantRegistry.Enabled) return;
            for(int slot=0;slot<4;slot++) {
                Player p=slot==0?Main.LocalPlayer:LocalParticipantRegistry.IdentityForSlot(slot);
                if(LocalParticipantRegistry.CommandSlot(p)!=slot) { NpcTargetWorldState.Clear(p); continue; }
                NpcTargetWorldState.Update(p); NpcTargetWorldState.OfferContact(p);
            }
        }
        public static void PrepareWorldStep(EngineSession session)
        {
            if(!ReferenceEquals(session,EngineDriver.Session)) return;
            Synchronize();
            if(!LocalParticipantRegistry.Enabled || !NpcTargetWofNative.Available) return;
            for(int slot=0;slot<4;slot++) {
                Player p=slot==0?Main.LocalPlayer:LocalParticipantRegistry.IdentityForSlot(slot);
                if(LocalParticipantRegistry.CommandSlot(p)!=slot) { NpcTargetWorldState.Clear(p); continue; }
                if(!NpcTargetWorldState.Prepare(p,session.State.Frame,out var command))continue;
                int rc=NpcTargetWofNative.Queue(in command);
                if(rc<0) { NpcTargetWofLifecycle.NoteRejected(slot); continue; }
                if(command.DeathReason==11 || command.DeathReason==12) NpcTargetWofLifecycle.NoteDeath(slot,command.Frame);
            }
        }

		/// <summary>U01: a Wall of Flesh is alive and melee_core.dll has the WOF bridge (mtb_queue_wof).</summary>
		public static bool WallOfFleshFight()
		{
			int index = Main.wofNPCIndex;
			return index >= 0 && index < Main.maxNPCs && Main.npc[index].active && Main.npc[index].type == NPCID.WallofFlesh
				&& NpcTargetWofNative.Available;
		}

		private static void Synchronize()
		{
			var session = EngineDriver.Session;
			Player local = Main.LocalPlayer;
			HitBridgePlayer.PrepareNativeTongue(local);
			bool engineReady = session?.Mesh != null && (HitBridge.Owns(local) || HitBridge.OwnsCompanions(local));
			// U01: the Wall of Flesh bridge (PrepareWorldStep) needs the registry's identities, so a living Wall turns it on too.
			bool flag = ExperimentalConfig.Instance?.ExperimentalExtraFighterTargeting == true || WallOfFleshFight();
			bool enabled = GateOpen(LocalParticipantConsumers.Ready, Main.gameMenu, Main.netMode, engineReady, flag);
			LocalParticipantRegistry.Begin(session, session?.Spawns ?? 0, enabled);
			if (!enabled) return;

			// P1 eligibility comes from the authoritative fighter state; the real Player object is never written.
			bool p1Eliminated = false, p1StaminaDead = false;
			int p1Stocks = -1;
			if (MeleeModesNative.ReadSlotMatch(0, out var p1Match) >= 0)
			{
				p1Eliminated = p1Match.PlayerState == MeleeModesNative.StateEliminated;
				p1Stocks = p1Match.StocksLeft; p1StaminaDead=p1Match.StaminaDead!=0;
			}
			bool p1Alive = !p1Eliminated && !p1StaminaDead && (session.LocalDetached || !DummyBody.Bodyless(in session.State));
			LocalParticipantRegistry.SetLocalParticipation(!p1Eliminated, p1Alive);
			LocalParticipantRegistry.NoteLocalStocks(p1Stocks);


			for (int slot = 1; slot < 4; slot++)
			{
				// R29 (InteractionPolicy): only a fighter enemies may target is published, i.e. a declared human, never a CPU dummy.
				bool human = InteractionPolicyHost.MeetsNpcs(session, slot, InteractionPolicy.Operation.Target);
				int controller = LocalPads.ControllerOfSlot(slot);
				bool connected = controller >= 0 && MeleeGamepads.IsConnected(controller);
				ref var state = ref session.OtherStates[slot];
				bool alive = !DummyBody.Bodyless(in state);
				bool staminaDead = false, eliminated = false;
				int hp = 100, hpMax = 100, stocksLeft = -1;
				if (MeleeModesNative.ReadSlotMatch(slot, out var match) >= 0)
				{
					staminaDead = match.StaminaDead != 0;
					eliminated = match.PlayerState == MeleeModesNative.StateEliminated;
					stocksLeft = match.StocksLeft;
					if (match.HpMax > 0) { hp = match.HpLeft; hpMax = match.HpMax; }
				}
				int n = alive && HitBridgeVictimNative.HasHurtboxes ? HitBridgeVictimNative.ReadHurtboxes(slot, Capsules) : 0;
				var body = Bodies[slot];
				body.Set(slot, in state, session.Mesh.OriginPxX, session.Mesh.OriginPxY, Capsules, Math.Max(0, n));
				body.BoxInt(out int x, out int y, out int width, out int height);
				LocalParticipantRegistry.Update(slot, human, connected, alive, staminaDead, spectator: false, eliminated,
					controller, new Vector2(x, y), width, height,
					new Vector2(state.SelfVelX + state.KbVelX, -state.SelfVelY - state.KbVelY) * MeleeUnits.ToPixels,
					state.Facing < 0 ? -1 : 1, hp, hpMax, stocksLeft);
			}
			LocalParticipantRegistry.Commit();
			LocalParticipantRegistry.RetireEndedEncounters();
		}
	}
}
