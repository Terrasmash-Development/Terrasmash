// SPDX-License-Identifier: GPL-3.0-or-later
using Microsoft.Xna.Framework;
using System;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Physics;

namespace MeleeTerraria.Common.Combat
{
    /// <summary>
    /// cpu-focus phase A: the CPU side of Auto Aim. A declared CPU of Terrasmash (the Experimental option captured on, single player) keeps an
    /// automatic focus on one Terraria enemy (<see cref="CpuFocusDirector"/>) and, while its fighter is Fox or Falco, the engine's article aim
    /// (mtb_set_article_aim, the export the player's Auto Aim uses) gets that enemy's position. The engine turns the laser once, when it is born.
    /// This runs from the same Prepare as the human ports, the single writer of the article aim of every slot: a CPU never goes through the
    /// human marker, buttons or saved mode, and a human port never reads the CPU focus. The focus does not steer the CPU's movement: that
    /// needs the native target / lure hooks the shipped DLL does not have (phase B).
    /// With the option off (or any other mode, or multiplayer) nothing of this is allocated: everything lives in <see cref="_cpu"/>, which
    /// is created the first time the gate opens.
    /// </summary>
    public sealed partial class AutoAimSystem
    {
        // Null until a CPU of an open session first passes the gate. Nothing in this file allocates before that (review: the OFF contract).
        private static CpuFocusState _cpu;
        private static long _cpuFocusStep;

        private sealed class CpuFocusState
        {
            public readonly CpuFocusDirector Focus = new();
            public readonly CpuArticleGuard Guard = new();
            public readonly CpuFocusNpcs Npcs = new();
            public readonly CpuItems Items = new();
            // What client.log last heard about each slot's focus (one line per change, never per step).
            public readonly int[] LoggedNpc = { -1, -1, -1, -1 };
            public readonly ulong[] LoggedGeneration = new ulong[4];

            public void Clear()
            {
                Focus.Clear();
                Guard.Reset();
                Array.Fill(LoggedNpc, -1);
                Array.Clear(LoggedGeneration);
            }
        }

        /// <summary>True once any CPU focus object exists. It stays false for a session that never opens the gate (the OFF contract's test reads it).</summary>
        internal static bool CpuFocusAllocated => _cpu != null;

        // A new session, creation or world: every CPU focus is gone and the log starts over. A session that never allocated has nothing to clear.
        private static void ClearCpuFocus() => _cpu?.Clear();

        // One client.log line when a CPU takes an enemy, and one when it lets go (with the reason): enough to see the focus without a marker.
        private static void NoteCpuFocus(CpuFocusState cpu, int slot, bool has)
        {
            int id = has ? cpu.Focus.NpcOf(slot) : -1;
            ulong generation = has ? cpu.Focus.GenerationOf(slot) : 0;
            if (cpu.LoggedNpc[slot] == id && cpu.LoggedGeneration[slot] == generation) return;
            var log = ModContent.GetInstance<MeleeTerraria>()?.Logger;
            if (cpu.LoggedNpc[slot] >= 0) log?.Info($"[cpufocus] slot {slot}: focus on NPC {cpu.LoggedNpc[slot]} ended ({cpu.Focus.LastEnd(slot)})");
            if (has) log?.Info($"[cpufocus] slot {slot}: focus on NPC {id} (type {Main.npc[id].type})");
            cpu.LoggedNpc[slot] = id;
            cpu.LoggedGeneration[slot] = generation;
        }

        /// <summary>The enemy a CPU slot has focused now (index, spawn serial, tile line of sight). False when it holds none.</summary>
        public static bool TryGetCpuFocus(int slot, out int npc, out ulong generation, out bool lineClear)
        {
            CpuFocusState cpu = _cpu;
            if (cpu == null) { npc = -1; generation = 0; lineClear = false; return false; }
            return cpu.Focus.TryGet(slot, out npc, out generation, out lineClear);
        }

        /// <summary>The director's view of Terraria's NPC list: this step's facts (the same ones the human ports use) plus the bridge's citizen exclusion.</summary>
        private sealed class CpuFocusNpcs : ICpuFocusWorld
        {
            public int Count;
            public int NpcCount => Count;

            public FocusNpc Npc(int id)
            {
                if (id < 0 || id >= Count) return default;
                AimCandidate f = Facts[id];
                NPC n = Main.npc[id];
                // Valid: active, not friendly, not a town NPC, chaseable. Then the bridge's own untouchable / citizen list, so a CPU is never
                // offered an enemy the hit bridge would refuse; nothing hidden inside a swallower or in an egg; no critter and no target dummy,
                // whatever CanBeChasedBy says about them.
                bool eligible = f.Valid && f.Alive && !f.Suppressed && f.Generation != 0 && n != null && !Citizen(n) && !CritterOrDummy(n);
                // A segment of a worm belongs to its root's group (the shared-life pool): the root itself may be untouchable and stays out.
                int group = n != null && n.realLife >= 0 && n.realLife < Count ? n.realLife : id;
                return new FocusNpc(id, f.Generation, f.X, f.Y, f.Priority, eligible, group);
            }

            public bool LineClear(int id, float fromX, float fromY)
            {
                NPC n = Main.npc[id];
                return n != null && n.active && Collision.CanHitLine(new Vector2(fromX, fromY), 1, 1, n.position, n.width, n.height);
            }
        }

        /// <summary>The engine's article list as the article guard reads it (the item snapshot of the last step).</summary>
        private sealed class CpuItems : ICpuItemView
        {
            public EngineSession S;
            public int Count => S == null ? 0 : Math.Clamp(S.ItemCount, 0, S.Items.Length);
            // A full list may have lost articles (the host copies a fixed number of them): nothing can be ruled out then.
            public bool Complete => S != null && S.ItemCount < S.Items.Length;
            public uint Uid(int i) => S.Items[i].Uid;
            // An article a fighter owns is aimed with that fighter's slot (the engine's rule); one with no fighter owner, with the slot of the
            // fighter that holds it, which the optional item export names.
            public int HolderSlot(int i)
            {
                int owner = S.Items[i].OwnerSlot;
                if (owner >= 0 || S.Items[i].Held == 0) return owner;
                return NativeItems.HolderOf(S.Items[i].Uid, CpuArticleGuard.UnknownHolder);
            }
            public int Kind(int i) => S.Items[i].Kind;
            public bool Held(int i) => S.Items[i].Held != 0;
        }

        private static bool Flag(bool[] flags, int type) => flags != null && (uint)type < (uint)flags.Length && flags[type];

        // The citizen / untouchable exclusion of the hit bridge (CpuEnemyPolicy.NotACombatTarget, shared with HitBridge.Hittable).
        private static bool Citizen(NPC n)
        {
            int t = n.type;
            return CpuEnemyPolicy.NotACombatTarget(n.friendly, n.dontTakeDamage, n.immortal, n.townNPC,
                Flag(NPCID.Sets.ActsLikeTownNPC, t), Flag(NPCID.Sets.IsTownPet, t), Flag(NPCID.Sets.IsTownSlime, t), Flag(NPCID.Sets.IsTownChild, t));
        }

        // Critters and target dummies are not enemies. CanBeChasedBy already refuses the ones with 5 life or less and the dummy, but a modded
        // critter can report more life, so the focus asks the critter sets itself (the same test the match cleanup and the heart drops use).
        private static bool CritterOrDummy(NPC n)
            => n.type == NPCID.TargetDummy || Flag(NPCID.Sets.CountsAsCritter, n.type) || n.CountsAsACritter;

        /// <summary>
        /// One CPU slot, one step, after the human ports' facts are built. Steps the slot's focus and, when the aim is allowed, gives the enemy's
        /// position in Melee units (Y up). With the gate closed (option off, another mode, multiplayer, not a CPU, KO) it holds no focus and
        /// returns false without touching anything else: the caller then sends the zero aim exactly as before, and a session that never
        /// opened the gate allocates nothing here. (internal: the OFF contract's test measures this call.)
        /// </summary>
        internal static bool PublishCpuAim(EngineSession s, int slot, in MtbFighterState state, bool world, int count, out float aimX, out float aimY)
        {
            aimX = aimY = 0f;
            bool sessionOpen = CpuEnemySession.Open;
            bool cpuRole = InteractionPolicy.RoleOf(slot, s.HasOther(slot), s.IsHuman(slot), s.IsDummy(slot)) == InteractionPolicy.Role.Cpu;
            bool single = Main.netMode == NetmodeID.SinglePlayer;
            bool acts = CpuFocusRules.Acts(state.Exists, state.ActionState);
            bool active = world && CpuFocusRules.Active(sessionOpen, single, cpuRole, acts);
            CpuFocusState cpu = _cpu;
            if (!active && (cpu == null || !cpu.Focus.Has(slot))) return false; // gate closed and nothing started: no object, no line of sight
            cpu ??= _cpu = new CpuFocusState();
            Vector2 centre = EngineDriver.UnitsToWorld(state.PosX, state.PosY + 6f);
            cpu.Npcs.Count = count;
            bool has = cpu.Focus.Step(slot, _cpuFocusStep, s.Spawns, active, centre.X, centre.Y, cpu.Npcs);
            // Which articles a Fox or Falco has held is noted on every step it could aim, with or without an enemy, so that a pick-up is seen
            // before a focus exists (any other fighter never reaches the article rule: CpuProjectileAim refuses it as Unsupported first).
            bool laserFighter = active && CpuFocusRules.AimsProjectile(state.CharKind);
            if (laserFighter)
            {
                cpu.Items.S = s;
                cpu.Guard.Observe(slot, cpu.Items);
            }
            NoteCpuFocus(cpu, slot, has);
            if (!has) return false;
            NPC npc = Main.npc[cpu.Focus.NpcOf(slot)];
            Vector2 point = npc.Center;
            float x = (point.X - s.Mesh.OriginPxX) / MeleeUnits.ToPixels;
            float y = (s.Mesh.OriginPxY - point.Y) / MeleeUnits.ToPixels;
            var request = new CpuAimRequest
            {
                SessionOpen = sessionOpen, SinglePlayer = single, CpuRole = cpuRole, FighterActs = acts, CharKind = state.CharKind,
                Target = FocusTargetKind.Npc, OnlyLaser = cpu.Guard.IsClear(slot), LineClear = cpu.Focus.LineClearOf(slot),
                DeltaX = point.X - centre.X, Facing = state.Facing < 0 ? -1f : 1f, AimX = x, AimY = y,
            };
            if (CpuProjectileAim.Decide(in request) != AimVerdict.Aim) return false;
            aimX = x;
            aimY = y;
            return true;
        }
    }
}
