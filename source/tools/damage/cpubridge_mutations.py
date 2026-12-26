# SPDX-License-Identifier: GPL-3.0-or-later
"""cpubridge: each control puts one rule of the option (or one effect of the hit bridge) back to something else, in the REAL files the game
runs. The cpubridge suite must fail every one: the OFF journal stops being the base's, or an ON check stops holding."""


def mutations():
    c = "Common/Combat/"
    policy = c + "CpuEnemyPolicy.cs"
    host = c + "InteractionPolicyHost.cs"
    rules = c + "InteractionPolicy.cs"
    bridge = c + "HitBridge.cs"
    dummies = c + "HitBridgeDummies.cs"
    feedback = c + "ContactFeedback.cs"
    return [
        # ---- the session gate: OFF means off in all three ways
        ("cpubridge-off-open", "cpubridge", policy,
         "public static bool Open => Captured && Terrasmash;", "public static bool Open => true;"),
        ("cpubridge-off-false", "cpubridge", policy,
         "public static bool Open => Captured && Terrasmash;", "public static bool Open => Terrasmash;"),
        ("cpubridge-off-mode", "cpubridge", policy,
         "public static bool Open => Captured && Terrasmash;", "public static bool Open => Captured;"),
        # ---- direction A: what a CPU's capsule may do
        ("cpubridge-deal-open", "cpubridge", policy,
         "public static bool MayDeal(bool legacyHuman, bool combatStrike) => legacyHuman || combatStrike; // cpu-enemies-deal",
         "public static bool MayDeal(bool legacyHuman, bool combatStrike) => true || combatStrike; // cpu-enemies-deal"),
        ("cpubridge-grab-open", "cpubridge", policy,
         "public static bool MayGrab(bool legacyHuman) => legacyHuman; // cpu-enemies-grab",
         "public static bool MayGrab(bool legacyHuman) => true; // cpu-enemies-grab"),
        ("cpubridge-strike-gate", "cpubridge", bridge,
         "if (!gate.Deal) return;", "if (false) return;"),
        ("cpubridge-grab-gate", "cpubridge", bridge,
         "if (gate.Grab)", "if (true)"),
        ("cpubridge-bury-human", "cpubridge", bridge,
         "&& (h.OwnerSlot == 0 || s.IsHuman(h.OwnerSlot))", "&& true"),
        ("cpubridge-citizens", "cpubridge", c + "HitBridge.Gates.cs",
         "=> CpuEnemyPolicy.NotACombatTarget(friendly, dontTakeDamage, immortal, townNpc, actsLikeTown, townPet, townSlime, townChild);",
         "=> false;"),
        ("cpubridge-meets-npcs", "cpubridge", host,
         "=> FighterAndNpc(RoleOf(s, slot), op, Permissions(s, slot)).Allowed;", "=> FighterAndNpc(RoleOf(s, slot), op).Allowed;"),
        # ---- the curve and the effects of a strike, and the engine's contact confirm
        ("cpubridge-damage-pve", "cpubridge", bridge,
         "int damage = NpcDamageProfile.NormalizedDamage(npc, h.Damage, cfg, gate.Pve);", "int damage = NpcDamageProfile.NormalizedDamage(npc, h.Damage, cfg, true);"),
        ("cpubridge-effects-pve", "cpubridge", bridge,
         "NpcHitEffects.Apply(npc, h.Element, itemKind, human: pve);", "NpcHitEffects.Apply(npc, h.Element, itemKind, human: true);"),
        ("cpubridge-pve-flag", "cpubridge", c + "HumanBalance.cs",
         "if (!cpuCombat || session == null)", "if (session == null)"),
        ("cpubridge-balance-cpu", "cpubridge", host,
         "public static bool CpuBalance(EngineSession s, int slot) => Permissions(s, slot).Balance;",
         "public static bool CpuBalance(EngineSession s, int slot) => Permissions(s, slot).Balance || slot > 0;"),
        ("cpubridge-confirm-report", "cpubridge", bridge,
         "int? seam = ContactFeedback.Active(cfg.EnableContactFeedback, Log)", "int? seam = false && ContactFeedback.Active(cfg.EnableContactFeedback, Log)"),
        ("cpubridge-mask-cpu", "cpubridge", feedback,
         "&& StrikeConfirm(s, slot);", "&& true;"),
        ("cpubridge-mask-human", "cpubridge", feedback,
         "if (StrikeConfirm == null) // cpu-enemies-mask", "if (StrikeConfirm == null || true) // cpu-enemies-mask"),
        ("cpubridge-confirm-never", "cpubridge", feedback,
         "if (!combatSlot || ownerSlot <= 0 || ownerSlot >= MaxSlots) // cpu-enemies-confirm", "if (true || ownerSlot <= 0 || ownerSlot >= MaxSlots) // cpu-enemies-confirm"),
        # ---- articles
        ("cpubridge-gap-off", "cpubridge", rules,
         "return Reject(Reason.CpuAndNpc); // cpu-enemies-gap-off", "return Reject(Reason.UnknownOrigin); // cpu-enemies-gap-off"),
        ("cpubridge-item-allow", "cpubridge", rules,
         "if (!perm.AllowsFighterNpc(Operation.Item))", "if (false)"),
        ("cpubridge-item-released", "cpubridge", rules,
         "return Allow(Reason.CpuCombat); // cpu-enemies-item", "return Reject(Reason.CpuAndNpc); // cpu-enemies-item"),
        ("cpubridge-balance-host", "cpubridge", host,
         "return CpuEnemyPolicy.PermissionForLastOwner(CpuEnemySession.Open, lastSlot, lastRole, RoleOf(s, lastSlot)).Balance; // cpu-enemies-balance-host",
         "return false; // cpu-enemies-balance-host"),
        ("cpubridge-balance", "cpubridge", c + "HumanBalance.cs",
         "return true; // cpu-enemies-balance", "return false; // cpu-enemies-balance"),
        ("cpubridge-last-owner-role", "cpubridge", policy,
         "slot >= InteractionPolicy.MaxSlots || observed != live)", "slot >= InteractionPolicy.MaxSlots)"),
        # ---- direction B: what Terraria does to a CPU
        ("cpubridge-incoming-npc", "cpubridge", rules,
         "if (fighter == Role.Cpu && origin == Origin.Npc && perm.AllowsIncoming(op))", "if (fighter == Role.Cpu && origin == Origin.Npc)"),
        ("cpubridge-body-open", "cpubridge", policy,
         "public static bool BodyMeets(bool human, bool combatContact) => human || combatContact; // cpu-enemies-body",
         "public static bool BodyMeets(bool human, bool combatContact) => true || combatContact; // cpu-enemies-body"),
        ("cpubridge-npc-body", "cpubridge", host,
         "=> s != null && CpuEnemyPolicy.BodyMeets(slot == 0 || s.IsHuman(slot), Permissions(s, slot).AllowsFighterNpc(Operation.Contact));",
         "=> s != null && CpuEnemyPolicy.BodyMeets(true, Permissions(s, slot).AllowsFighterNpc(Operation.Contact));"),
        ("cpubridge-contact-closed", "cpubridge", c + "HitBridgeDummies.Gates.cs",
         "return body && meets && from;", "return body && meets && from && s.IsHuman(slot);"),
        ("cpubridge-projectile-meets", "cpubridge", host,
         "Verdict v = TerrariaOnFighter(origin, RoleOf(s, slot), Operation.Projectile, Permissions(s, slot));",
         "Verdict v = TerrariaOnFighter(origin, RoleOf(s, slot), Operation.Projectile);"),
        ("cpubridge-may-offer", "cpubridge", host,
         "Verdict v = TerrariaOnFighter(origin, RoleOf(EngineDriver.Session, slot), op, Permissions(EngineDriver.Session, slot));",
         "Verdict v = TerrariaOnFighter(origin, RoleOf(EngineDriver.Session, slot), op);"),
        ("cpubridge-brain-window", "cpubridge", bridge,
         "b.ProtectsAllSources = cfg.AnyTerrariaDamageGrantsInvulnerability && PveVictim(slot, s);",
         "b.ProtectsAllSources = cfg.AnyTerrariaDamageGrantsInvulnerability && (PveVictim(slot, s) || slot > 0);"),
        ("cpubridge-shield-read", "cpubridge", bridge,
         "if (s == null || (!duel && !PveVictim(slot, s)))", "if (s == null)"),
        # ---- the draws and the engine's seams the game really makes
        ("cpubridge-roll-contact", "cpubridge", dummies,
         "int damage = Main.DamageVar(npc.damage * mult, 0f);", "int damage = (int)(npc.damage * mult);"),
        ("cpubridge-roll-projectile", "cpubridge", dummies,
         "int damage = Main.DamageVar(proj.damage, 0f) * 2;", "int damage = proj.damage * 2;"),
        ("cpubridge-roll-tiles", "cpubridge", dummies,
         "int damage = Main.DamageVar(raw, 0f);", "int damage = raw;"),
        ("cpubridge-dying-offer", "cpubridge", c + "HitBridgeDyingProjectile.cs",
         "HitBridgeDummies.OfferDying(projectile); // hb-dying", "{ } // hb-dying"),
    ]
