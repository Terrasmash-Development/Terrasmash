# SPDX-License-Identifier: GPL-3.0-or-later
"""nana-hits (fix-1225-z): Terraria's enemies and projectiles hurt the Ice Climbers' second fighter.

NanaHitTests.cs drives the real hit bridge over cpubridge's Terraria substitutes. Without a DLL: the rules, over a scripted engine, with one
control per rule in the real files. With --engine-dll the same bridge plays on a real melee_core.dll (one that takes the hits, or an older one:
the test asks the DLL which it is). With --old-dll, an older DLL must pass its own expectations and fail those of the new one.
"""


def jobs(engine_dll, old_dll, files):
    out = [("nanahits-new", "nanahits", [], 0)]
    if engine_dll:
        out.append(("nanahits-engine", "nanahits", ["engine", str(engine_dll.resolve()), str(files.resolve())], 0))
    if old_dll:
        old = ["engine", str(old_dll.resolve()), str(files.resolve())]
        out.append(("nanahits-engine-old", "nanahits", old, 0))
        out.append(("nanahits-engine-old-control", "nanahits", old + ["new"], 1))
    return out


def mutations():
    c = "Common/Combat/"
    dummies, bridge, victims, logic = c + "HitBridgeDummies.cs", c + "HitBridge.cs", c + "HitBridgeVictims.cs", c + "HitBridgeLogic.cs"
    host = c + "InteractionPolicyHost.cs"
    return [
        ("nanahits-no-body", "nanahits", dummies, "bool can = HitBridgeVictimNative.HasPartnerHits;", "bool can = false;"),
        ("nanahits-old-dll-asked", "nanahits", dummies, "bool can = HitBridgeVictimNative.HasPartnerHits;", "bool can = true;"),
        ("nanahits-held", "nanahits", dummies, " || PartnerHeld(slot))", ")"),
        ("nanahits-enemy-held", "nanahits", dummies, "&& !NpcGrab.IsHeld(npc.whoAmI) && !NpcBury", "&& !NpcBury"),
        ("nanahits-enemy-buried", "nanahits", dummies, "&& !NpcGrab.IsHeld(npc.whoAmI) && !NpcBury.IsBuried(npc.whoAmI);", "&& !NpcGrab.IsHeld(npc.whoAmI);"),
        ("nanahits-asleep", "nanahits", dummies, " || DummyBody.Bodyless(in st) || PartnerHeld(slot)", " || PartnerHeld(slot)"),
        ("nanahits-any-fighter", "nanahits", dummies, "s.IsPlanned(slot) && s.OtherStates[slot].FighterKind == NativeNana.FighterKindPopo", "s.IsPlanned(slot)"),
        ("nanahits-identity", "nanahits", dummies, "Player published = HitVictimSet.IsPartner(victim) ? null : LocalParticipantRegistry.IdentityForSlot(victim);",
         "Player published = LocalParticipantRegistry.IdentityForSlot(HitVictimSet.SlotOf(victim));"),
        ("nanahits-sub-main", "nanahits", logic, "VictimSub = r.VictimSub == 1 ? 1 : 0,", "VictimSub = 0,"),
        ("nanahits-popo-shield", "nanahits", bridge, "ShieldRaisedOn(victim, duel);", "ShieldRaised(slot);"),
        ("nanahits-shared-brain", "nanahits", bridge, "HitTickBrain brain = _victims.Brains[victim];", "HitTickBrain brain = _victims.Brains[slot];"),
        ("nanahits-discard", "nanahits", bridge, "_victims.Brains[HitVictimSet.PartnerOf(slot)].DiscardCandidates();", "{ }"),
        ("nanahits-reset-slot", "nanahits", victims, "Brains[PartnerOf(slot)].Reset();", "{ }"),
        ("nanahits-local-human", "nanahits", host, "CpuEnemyPolicy.BodyMeets(slot == 0 || s.IsHuman(slot),", "CpuEnemyPolicy.BodyMeets(s.IsHuman(slot),"),
        ("nanahits-refusal", "nanahits", "Common/Engine/Native.HitBridge.cs", "h.VictimSub > (HitBridgeNative.PartnerAvailable ? 1 : 0)", "h.VictimSub > 1"),
    ]
