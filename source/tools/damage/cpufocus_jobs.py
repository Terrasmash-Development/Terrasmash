# SPDX-License-Identifier: GPL-3.0-or-later
"""cpu-focus phase A (2026-10-23): the CPU ports of Terrasmash (the Experimental option "CPUs vs enemies"), the per-CPU focus on a Terraria enemy and
the projectile aim of a CPU. Jobs and negative controls in their own file, so a merge of other tasks' lists cannot collide with them.
Suites: cpufocus (pure rules, director, aim decision, the glue read as text), cpuai (the gate), css (the screen), terrarian-css (the real plan builder),
autoaim/CpuAim (the real AutoAimSystem over a synthetic Terraria). Each control puts one rule back and its suite must fail."""
from pathlib import Path

# The glue no suite compiles (it names Terraria), read as text by the cpufocus suite: file, then the text each control breaks.
WIRING = [
    "Common/Terrasmash/TerrasmashMatch.cs",
    "Common/UI/Css/CssHost.cs",
    "Common/Engine/CpuDummies.cs",
]
WIRING_CONTROLS = [
    ("cpufocus-wire-property", WIRING[0], "?.TerrasmashCpuEnemies == true;", "?.TerrasmashCpuEnemies != false;"),
    ("cpufocus-wire-capture", WIRING[0], "CpuEnemySession.Capture(CpuEnemiesOption, Mode", "CpuEnemySession.Capture(false, Mode"),
    ("cpufocus-wire-clear", WIRING[0], "plan.TerrasmashCpus &= CpuEnemiesOption;", "plan.TerrasmashCpus &= true;"),
    ("cpufocus-wire-screen", WIRING[1], "TerrasmashCpus = TerrasmashSystem.CpuEnemiesOption", "TerrasmashCpus = false"),
    ("cpufocus-wire-level", WIRING[2], "CpuNative.Available, plan.TerrasmashCpus);", "CpuNative.Available);"),
    ("cpufocus-wire-chat", WIRING[2], "TerrasmashSystem.Plan?.TerrasmashCpus == true)", "false)"),
]


def jobs(key_common=None, work=None, mod=None):
    originals = [str(Path(mod) / w) for w in WIRING] if mod is not None else []
    result = [
        ("cpufocus-new", "cpufocus", originals, 0),
        # autoaim-cpuaim: the REAL AutoAimSystem (autoaim/Glue stubs) with the CPU glue; the project folder is copied by run_private with the rest of autoaim
        ("autoaim-cpuaim", "autoaim/CpuAim/CpuAim", [], 0),
    ]
    if work is not None and mod is not None:
        for name, relative, before, after in WIRING_CONTROLS:
            source = (Path(mod) / relative).read_text()
            if before not in source:
                raise RuntimeError("Wiring control no longer matches: " + name)
            folder = Path(work) / "cpufocus-wiring" / name
            folder.mkdir(parents=True, exist_ok=True)
            args = list(originals)
            mutant = folder / Path(relative).name
            mutant.write_text(source.replace(before, after))
            args[WIRING.index(relative)] = str(mutant)
            result.append((name + "-control", "cpufocus", args, 1))
    return result


def mutations():
    focus = "Common/Combat/CpuEnemyFocus.cs"
    glue = "Common/Combat/AutoAimSystem.CpuFocus.cs"
    aim = "Common/Combat/AutoAimSystem.cs"
    gate = "Common/Engine/CpuAiGate.cs"
    modes = "Common/Terrasmash/TerrasmashModes.cs"
    plan = "Common/Terrasmash/TerrasmashMatchPlan.cs"
    session = "Common/UI/Css/CssSession.cs"
    start = "Common/UI/Css/CssStart.cs"
    cpuaim = "autoaim/CpuAim/CpuAim"
    active = "=> sessionOpen && singlePlayer && cpuRole && fighterActs; // cpu-focus-active"
    order = "catA != catB ? catA > catB : d2A != d2B ? d2A < d2B : idA < idB"
    return [
        # --- the pure rules (suite cpufocus): the gate
        ("cpufocus-active-option", "cpufocus", focus, active, "=> singlePlayer && cpuRole && fighterActs; // cpu-focus-active"),
        ("cpufocus-active-multi", "cpufocus", focus, active, "=> sessionOpen && cpuRole && fighterActs; // cpu-focus-active"),
        ("cpufocus-active-role", "cpufocus", focus, active, "=> sessionOpen && singlePlayer && fighterActs; // cpu-focus-active"),
        ("cpufocus-active-ko", "cpufocus", focus, active, "=> sessionOpen && singlePlayer && cpuRole; // cpu-focus-active"),
        ("cpufocus-acts-ko", "cpufocus", focus, "exists != 0 && actionState > LastBodylessAction;", "exists != 0 && actionState >= 0;"),
        ("cpufocus-kind-all", "cpufocus", focus, "charKind == FoxCss || charKind == FalcoCss; // cpu-focus-kind", "true; // cpu-focus-kind"),
        ("cpufocus-kind-fox", "cpufocus", focus, "charKind == FoxCss || charKind == FalcoCss; // cpu-focus-kind", "charKind == FoxCss; // cpu-focus-kind"),
        # --- the aim decision
        ("cpufocus-aim-fighter", "cpufocus", focus, "if (r.Target == FocusTargetKind.Fighter) return AimVerdict.FighterTarget;", ""),
        ("cpufocus-aim-npc", "cpufocus", focus, "if (r.Target != FocusTargetKind.Npc) return AimVerdict.NoFocus;", ""),
        ("cpufocus-aim-los", "cpufocus", focus, "if (!r.LineClear) return AimVerdict.LineBlocked;", ""),
        ("cpufocus-aim-front", "cpufocus", focus, "if (r.DeltaX * r.Facing < 0f) return AimVerdict.Behind;", ""),
        ("cpufocus-aim-finite", "cpufocus", focus,
         "if (!float.IsFinite(r.AimX) || !float.IsFinite(r.AimY) || !float.IsFinite(r.DeltaX) || !float.IsFinite(r.Facing)) return AimVerdict.NotFinite;", ""),
        # --- the director: choose
        ("cpufocus-pick-priority", "cpufocus", focus, order, "d2A != d2B ? d2A < d2B : idA < idB"),
        ("cpufocus-pick-farthest", "cpufocus", focus, order, "catA != catB ? catA > catB : d2A != d2B ? d2A > d2B : idA < idB"),
        ("cpufocus-pick-id", "cpufocus", focus, order, "catA != catB ? catA > catB : d2A != d2B ? d2A < d2B : idA > idB"),
        ("cpufocus-pick-range", "cpufocus", focus, "if (!CpuFocusRules.Within(dx, dy, CpuFocusRules.AcquirePx)) continue;", "if (!CpuFocusRules.Within(dx, dy, CpuFocusRules.ReleasePx)) continue;"),
        ("cpufocus-pick-sight", "cpufocus", focus, "if (world.LineClear(_cId[member], fromX, fromY))", "if (true)"),
        ("cpufocus-pick-cap", "cpufocus", focus, "public const int MaxProbes = 6;", "public const int MaxProbes = 150;"),
        ("cpufocus-pick-stagger", "cpufocus", focus, "long phase = (step + slot) % CpuFocusRules.ReviewEvery;", "long phase = step % CpuFocusRules.ReviewEvery;"),
        # --- the rotating start, the worm counted once (review finding 1)
        ("cpufocus-walk-resume", "cpufocus", focus, "bool hasOrigin = _cursorSet[slot];", "bool hasOrigin = false;"),
        ("cpufocus-walk-wrap", "cpufocus", focus, "if (hasOrigin && !wrapped) { wrapped = true; hasAfter = false; continue; }", ""),
        ("cpufocus-walk-budget", "cpufocus", focus, "_visits[visit]++;\n\t\t\t\tbudget--;", "_visits[visit]++;"),
        ("cpufocus-walk-life", "cpufocus", focus, "Release(slot, FocusEnd.NewLife);\n\t\t\t\t_cursorSet[slot] = false;", "Release(slot, FocusEnd.NewLife);"),
        ("cpufocus-walk-inactive", "cpufocus", focus, "Release(slot, FocusEnd.Inactive);\n\t\t\t\t_cursorSet[slot] = false;", "Release(slot, FocusEnd.Inactive);"),
        ("cpufocus-group-once", "cpufocus", focus, "int g = (uint)n.Group < Capacity ? n.Group : id;", "int g = id;"),
        ("cpufocus-group-rotate", "cpufocus", focus, "int k = _visits[visit] % members;", "int k = 0;"),
        ("cpufocus-group-switch", "cpufocus", focus, "if (best.Group == cur.Group && _clear[slot]) return;", ""),
        # --- keep and switch
        ("cpufocus-keep-time", "cpufocus", focus, "else if (_held[slot] >= CpuFocusRules.KeepSteps) Reconsider(slot, fromX, fromY, world);", "else Reconsider(slot, fromX, fromY, world);"),
        ("cpufocus-keep-count", "cpufocus", focus, "_held[slot]++;", ""),
        ("cpufocus-switch-ratio", "cpufocus", focus,
         "bestD2 <= curD2 * (CpuFocusRules.SwitchRatio * CpuFocusRules.SwitchRatio);", "bestD2 < curD2;"),
        ("cpufocus-switch-higher", "cpufocus", focus, "bool higher = best.Category > cur.Category;", "bool higher = false;"),
        ("cpufocus-switch-lower", "cpufocus", focus, "bool higher = best.Category > cur.Category;", "bool higher = best.Category != cur.Category;"),
        # --- the article guard (review finding 2)
        ("cpufocus-aim-laser-only", "cpufocus", focus, "if (!r.OnlyLaser) return AimVerdict.OtherArticle;", ""),
        ("cpufocus-laser-kind", "cpufocus", focus, "itemKind == ItemKindFoxLaser || itemKind == ItemKindFalcoLaser; // cpu-focus-laser-kind", "itemKind == ItemKindFoxLaser; // cpu-focus-laser-kind"),
        ("cpufocus-guard-held", "cpufocus", focus, "if (!view.Held(i) || CpuFocusRules.IsLaserKind(view.Kind(i))) continue; // cpu-focus-guard-held",
         "if (CpuFocusRules.IsLaserKind(view.Kind(i))) continue; // cpu-focus-guard-held"),
        ("cpufocus-guard-owner", "cpufocus", focus, "if (holder != slot && holder != UnknownHolder) continue; // cpu-focus-guard-owner",
         "if (holder < 0 && holder != UnknownHolder) continue; // cpu-focus-guard-owner"),
        ("cpufocus-guard-unknown-holder", "cpufocus", focus, "if (holder != slot && holder != UnknownHolder) continue; // cpu-focus-guard-owner",
         "if (holder != slot) continue; // cpu-focus-guard-owner"),
        ("cpufocus-guard-laser", "cpufocus", focus, "if (!view.Held(i) || CpuFocusRules.IsLaserKind(view.Kind(i))) continue; // cpu-focus-guard-held",
         "if (!view.Held(i)) continue; // cpu-focus-guard-held"),
        ("cpufocus-guard-prune", "cpufocus", focus, "else _uid[at + t] = _uid[at + --_count[slot]];", "else t++;"),
        ("cpufocus-guard-unknown", "cpufocus", focus, "_unknown[slot] = !view.Complete;", "_unknown[slot] = false;"),
        ("cpufocus-guard-keep-unknown", "cpufocus", focus, "if (view.Complete)\n\t\t\t{", "if (true)\n\t\t\t{"),
        ("cpufocus-guard-overflow", "cpufocus", focus, "if (_count[slot] == PerSlot) _overflow[slot] = true;", "if (_count[slot] == PerSlot) { }"),
        ("cpufocus-guard-clear", "cpufocus", focus, "_count[slot] == 0 && !_overflow[slot] && !_unknown[slot]; // cpu-focus-guard-clear", "_count[slot] == 0; // cpu-focus-guard-clear"),
        ("cpufocus-guard-reset", "cpufocus", focus, "Array.Clear(_count);\n\t\t\tArray.Clear(_overflow);", "Array.Clear(_overflow);"),
        # --- drop
        ("cpufocus-drop-dead", "cpufocus", focus, "if (!n.Eligible) { Release(slot, FocusEnd.Invalid); return; }", ""),
        ("cpufocus-drop-recycled", "cpufocus", focus, "if (n.Generation != _generation[slot]) { Release(slot, FocusEnd.Recycled); return; }", ""),
        ("cpufocus-drop-range", "cpufocus", focus,
         "if (!CpuFocusRules.Within(n.X - fromX, n.Y - fromY, CpuFocusRules.ReleasePx))", "if (!CpuFocusRules.Within(n.X - fromX, n.Y - fromY, CpuFocusRules.AcquirePx))"),
        ("cpufocus-drop-sight-now", "cpufocus", focus, "else if (++_outOfSight[slot] > CpuFocusRules.LosGraceSteps)", "else if (++_outOfSight[slot] > 0)"),
        ("cpufocus-drop-sight-never", "cpufocus", focus, "else if (++_outOfSight[slot] > CpuFocusRules.LosGraceSteps)", "else if (++_outOfSight[slot] > 1000000)"),
        ("cpufocus-drop-sight-ignored", "cpufocus", focus, "bool clear = world.LineClear(id, fromX, fromY);", "bool clear = true;"),
        ("cpufocus-drop-inactive", "cpufocus", focus, "Release(slot, FocusEnd.Inactive);", ""),
        ("cpufocus-drop-life", "cpufocus", focus, "Release(slot, FocusEnd.NewLife);", ""),
        ("cpufocus-drop-finite", "cpufocus", focus, "if (!float.IsFinite(fromX) || !float.IsFinite(fromY))", "if (false)"),
        # --- the real AutoAimSystem with the CPU glue (suite autoaim-cpuaim)
        ("cpufocus-glue-open", cpuaim, glue, "bool sessionOpen = CpuEnemySession.Open;", "bool sessionOpen = true;"),
        ("cpufocus-glue-acts", cpuaim, glue, "bool acts = CpuFocusRules.Acts(state.Exists, state.ActionState);", "bool acts = true;"),
        ("cpufocus-glue-citizen", cpuaim, glue, "&& n != null && !Citizen(n) && !CritterOrDummy(n);", "&& n != null && !CritterOrDummy(n);"),
        ("cpufocus-glue-critter", cpuaim, glue, "&& n != null && !Citizen(n) && !CritterOrDummy(n);", "&& n != null && !Citizen(n);"),
        ("cpufocus-glue-swallowed", cpuaim, glue, "f.Valid && f.Alive && !f.Suppressed && ", "f.Valid && f.Alive && "),
        ("cpufocus-glue-sight", cpuaim, glue,
         "return n != null && n.active && Collision.CanHitLine(new Vector2(fromX, fromY), 1, 1, n.position, n.width, n.height);", "return n != null && n.active;"),
        ("cpufocus-glue-decide", cpuaim, glue, "if (CpuProjectileAim.Decide(in request) != AimVerdict.Aim) return false;", ""),
        ("cpufocus-glue-kind", cpuaim, glue, "CharKind = state.CharKind,", "CharKind = CpuFocusRules.FoxCss,"),
        ("cpufocus-glue-lazy-field", cpuaim, glue, "private static CpuFocusState _cpu;", "private static CpuFocusState _cpu = new CpuFocusState();"),
        ("cpufocus-glue-lazy-gate", cpuaim, glue, "if (!active && (cpu == null || !cpu.Focus.Has(slot))) return false;", ""),
        ("cpufocus-glue-guard", cpuaim, glue, "OnlyLaser = cpu.Guard.IsClear(slot),", "OnlyLaser = true,"),
        ("cpufocus-glue-observe", cpuaim, glue, "cpu.Guard.Observe(slot, cpu.Items);", ""),
        ("cpufocus-glue-observe-kind", cpuaim, glue, "bool laserFighter = active && CpuFocusRules.AimsProjectile(state.CharKind);", "bool laserFighter = false;"),
        ("cpufocus-glue-items-whole", cpuaim, glue, "public bool Complete => S != null && S.ItemCount < S.Items.Length;", "public bool Complete => true;"),
        ("cpufocus-glue-guard-reset", cpuaim, glue, "Guard.Reset();", ""),
        ("cpufocus-glue-holder", cpuaim, glue, "return NativeItems.HolderOf(S.Items[i].Uid, CpuArticleGuard.UnknownHolder);", "return owner;"),
        ("cpufocus-glue-holder-unknown", cpuaim, glue, "return NativeItems.HolderOf(S.Items[i].Uid, CpuArticleGuard.UnknownHolder);", "return NativeItems.HolderOf(S.Items[i].Uid, -1);"),
        ("cpufocus-glue-dummy", cpuaim, glue, "=> n.type == NPCID.TargetDummy || Flag(", "=> Flag("),
        ("cpufocus-glue-critter-set", cpuaim, glue, "Flag(NPCID.Sets.CountsAsCritter, n.type) || n.CountsAsACritter;", "n.CountsAsACritter;"),
        ("cpufocus-glue-critter-flag", cpuaim, glue, "Flag(NPCID.Sets.CountsAsCritter, n.type) || n.CountsAsACritter;", "Flag(NPCID.Sets.CountsAsCritter, n.type);"),
        ("cpufocus-glue-group", cpuaim, glue, "int group = n != null && n.realLife >= 0 && n.realLife < Count ? n.realLife : id;", "int group = id;"),
        ("cpufocus-glue-facing", cpuaim, glue, "Facing = state.Facing < 0 ? -1f : 1f,", "Facing = 1f,"),
        ("cpufocus-glue-delta", cpuaim, glue, "DeltaX = point.X - centre.X,", "DeltaX = 0f,"),
        ("cpufocus-glue-y-axis", cpuaim, glue,
         "float y = (s.Mesh.OriginPxY - point.Y) / MeleeUnits.ToPixels;", "float y = (point.Y - s.Mesh.OriginPxY) / MeleeUnits.ToPixels;"),
        ("cpufocus-glue-x-axis", cpuaim, glue,
         "float x = (point.X - s.Mesh.OriginPxX) / MeleeUnits.ToPixels;", "float x = (s.Mesh.OriginPxX - point.X) / MeleeUnits.ToPixels;"),
        ("cpufocus-glue-step", cpuaim, aim, "            _cpuFocusStep++;\n", ""),
        ("cpufocus-glue-writer", cpuaim, aim, "NativeAutoAim.Set(slot, cpuAim, cpuX, cpuY);", "NativeAutoAim.Set(slot, false);"),
        ("cpufocus-glue-publish", cpuaim, aim,
         "bool cpuAim = PublishCpuAim(s, slot, in state, world, count, out float cpuX, out float cpuY);", "bool cpuAim = false; float cpuX = 0f, cpuY = 0f;"),
        ("cpufocus-glue-turn", cpuaim, aim,
         "NativeArticleTurn.Set(slot, false);\n                    HintUpdates[port] = AimHintUpdates[port] = 0;\n                    continue;",
         "NativeArticleTurn.Set(slot, cpuAim);\n                    HintUpdates[port] = AimHintUpdates[port] = 0;\n                    continue;"),
        # --- the gate and the plan (suite cpuai)
        ("cpufocus-ai-option", "cpuai", gate, "=> exportAvailable && terrasmashCpus && mode == TerrasmashMode.Terrasmash; // cpu-focus-gate",
         "=> exportAvailable && mode == TerrasmashMode.Terrasmash; // cpu-focus-gate"),
        ("cpufocus-ai-export", "cpuai", gate, "=> exportAvailable && terrasmashCpus && mode == TerrasmashMode.Terrasmash; // cpu-focus-gate",
         "=> terrasmashCpus && mode == TerrasmashMode.Terrasmash; // cpu-focus-gate"),
        ("cpufocus-ai-mode", "cpuai", gate, "=> exportAvailable && terrasmashCpus && mode == TerrasmashMode.Terrasmash; // cpu-focus-gate",
         "=> exportAvailable && terrasmashCpus; // cpu-focus-gate"),
        ("cpufocus-ai-port", "cpuai", gate, "=> VersusAi(mode, exportAvailable) || TerrasmashAi(mode, exportAvailable, terrasmashCpus);", "=> VersusAi(mode, exportAvailable);"),
        ("cpufocus-ai-level", "cpuai", gate, "if (human || !PortAi(mode, exportAvailable, terrasmashCpus))", "if (human || !VersusAi(mode, exportAvailable))"),
        ("cpufocus-ai-chat", "cpuai", gate, "if (mode == TerrasmashMode.Terrasmash && !terrasmashCpus)", "if (mode == TerrasmashMode.Terrasmash)"),
        ("cpufocus-ai-chat-line", "cpuai", gate, "if (PortAi(mode, exportAvailable, terrasmashCpus))\n\t\t\t\treturn", "if (VersusAi(mode, exportAvailable))\n\t\t\t\treturn"),
        ("cpufocus-select-option", "cpuai", modes, "AllowsCpuSelect(m) || (terrasmashCpus && m == TerrasmashMode.Terrasmash); // cpu-focus-select",
         "AllowsCpuSelect(m) || m == TerrasmashMode.Terrasmash; // cpu-focus-select"),
        ("cpufocus-select-never", "cpuai", modes, "AllowsCpuSelect(m) || (terrasmashCpus && m == TerrasmashMode.Terrasmash); // cpu-focus-select",
         "AllowsCpuSelect(m); // cpu-focus-select"),
        ("cpufocus-plan-ignores-option", "cpuai", plan, "if (Port0IsTerrarian ? TerrarianPvp && Kinds[0] == PortKind.Human : TerrasmashCpus) return; // cpu-focus-plan", "if (!Port0IsTerrarian) return; // cpu-focus-plan"),
        ("cpufocus-plan-keeps-terrarian", "cpuai", plan, "if (Port0IsTerrarian ? TerrarianPvp && Kinds[0] == PortKind.Human : TerrasmashCpus) return; // cpu-focus-plan", "if (TerrasmashCpus) return; // cpu-focus-plan"),
        ("cpufocus-plan-never-keeps", "cpuai", plan, "if (Port0IsTerrarian ? TerrarianPvp && Kinds[0] == PortKind.Human : TerrasmashCpus) return; // cpu-focus-plan", ""),
        ("cpufocus-plan-write", "cpuai", plan, '["terrasmashCpus"] = TerrasmashCpus,', '["terrasmashCpus"] = false,'),
        ("cpufocus-plan-read", "cpuai", plan, "p.TerrasmashCpus = Convert.ToBoolean(tcp);", "p.TerrasmashCpus = false;"),
        # --- the screen (suite css)
        ("cpufocus-css-needs-export", "css", session, "public bool TerrasmashCpusOpen => (TerrasmashCpus && CpuSupported) || DuelCpu;", "public bool TerrasmashCpusOpen => TerrasmashCpus;"),
        ("cpufocus-css-needs-option", "css", session, "public bool TerrasmashCpusOpen => (TerrasmashCpus && CpuSupported) || DuelCpu;", "public bool TerrasmashCpusOpen => CpuSupported;"),
        ("cpufocus-css-brain", "css", session, "=> DuelCpu || CpuAiGate.PortAi(Rules, CpuSupported, TerrasmashCpus); // cpu-focus-brain", "=> CpuAiGate.VersusAi(Rules, CpuSupported); // cpu-focus-brain"),
        ("cpufocus-css-terrarian", "css", session,
         "TerrasmashCpusOpen && Ports[0].Kind == PortKind.Human && Ports[0].HasFighter && TerrarianPick.IsCell(Ports[0].Cell)) // cpu-focus-terrarian",
         "false) // cpu-focus-terrarian"),
        ("cpufocus-css-cycle", "css", session,
         "PortKind next = NextKind(old, canBeHuman, TerrasmashModes.AllowsCpuSelect(Rules, TerrasmashCpusOpen));",
         "PortKind next = NextKind(old, canBeHuman, TerrasmashModes.AllowsCpuSelect(Rules));"),
        ("cpufocus-css-engine-notice", "css", session, "Say(CpuNeedsEngineNotice); // cpu-focus-engine-notice", "{ } // cpu-focus-engine-notice"),
        ("cpufocus-css-hint", "css", session, "Say(DuelCpu ? \"Terrarian PvP - CPU level 1 to 9\" : TerrasmashCpuHint); // cpu-focus-team-hint", "{ } // cpu-focus-team-hint"),
        ("cpufocus-css-hint-mode", "css", session, "else if (next == PortKind.Cpu && Rules == TerrasmashMode.Terrasmash && TerrasmashCpusOpen)", "else if (next == PortKind.Cpu && TerrasmashCpusOpen)"),
        ("cpufocus-css-carried", "css", session,
         "if (!TerrasmashModes.AllowsCpuSelect(Rules, TerrasmashCpusOpen) && (want == PortKind.Cpu || door.Kind == PortKind.Cpu))",
         "if (!TerrasmashModes.AllowsCpuSelect(Rules) && (want == PortKind.Cpu || door.Kind == PortKind.Cpu))"),
        # --- the real plan builder (suite terrarian-css)
        ("cpufocus-start-never", "terrarian-css", start,
         "plan.TerrasmashCpus = s.TerrasmashCpus && s.CpuSupported && s.Rules == Terrasmash.TerrasmashMode.Terrasmash;", "plan.TerrasmashCpus = false;"),
        ("cpufocus-start-any-mode", "terrarian-css", start,
         "plan.TerrasmashCpus = s.TerrasmashCpus && s.CpuSupported && s.Rules == Terrasmash.TerrasmashMode.Terrasmash;", "plan.TerrasmashCpus = s.TerrasmashCpusOpen;"),
        ("cpufocus-start-no-export", "terrarian-css", start,
         "plan.TerrasmashCpus = s.TerrasmashCpus && s.CpuSupported && s.Rules == Terrasmash.TerrasmashMode.Terrasmash;",
         "plan.TerrasmashCpus = s.TerrasmashCpus && s.Rules == Terrasmash.TerrasmashMode.Terrasmash;"),
        ("cpufocus-start-list", "terrarian-css", start,
         "if (p.Kind == PortKind.Cpu && !Terrasmash.TerrasmashModes.AllowsCpuSelect(s.Rules, s.TerrasmashCpusOpen))",
         "if (p.Kind == PortKind.Cpu && !Terrasmash.TerrasmashModes.AllowsCpuSelect(s.Rules))"),
    ]
