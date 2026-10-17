// SPDX-License-Identifier: GPL-3.0-or-later
using static MeleeTerraria.Common.Combat.InteractionPolicy;

static class CombatPolicyTests
{
    public static void Run(Action<bool, string> check)
    {
        foreach (Role role in Enum.GetValues<Role>())
            check(MayBreakWorld(role) == (role == Role.Human), "row 12 world cutting: " + role);
        var items = new ItemProvenance();
        object session = new();
        void See(int slot, Role role, bool complete = true)
        {
            items.Begin(session, 1); items.Observe(7, 48, slot, role); items.EndObserve(complete);
        }
        bool Allowed(int slot, Role role) => items.MayStrikeNpc(7, slot, role, true).Allowed;
        See(1, Role.Cpu);
        check(!Allowed(1, Role.Cpu), "row 13 CPU article cannot strike NPC");
        check(Allowed(0, Role.Human), "row 13 current human capsule overrides previous CPU snapshot");
        See(0, Role.Human);
        check(Allowed(0, Role.Human), "row 13 human reflects/catches CPU article");
        See(-1, Role.Unknown);
        check(Allowed(-1, Role.Unknown), "row 13 released human article retains human responsibility");
        See(1, Role.Cpu);
        check(!Allowed(1, Role.Cpu), "row 13 CPU catches human article");
        See(-1, Role.Unknown);
        check(!Allowed(-1, Role.Unknown), "row 13 released CPU article remains blocked");
        items.Begin(session, 1); items.EndObserve(false);
        check(!Allowed(-1, Role.Unknown), "unread ownerless history remains blocked");
        See(2, Role.Human);
        check(Allowed(2, Role.Human) && !items.HasGap(7), "explicit human ownership resolves an unread gap");
        items.Begin(session, 1); items.EndObserve(false);
        check(!Allowed(-1, Role.Unknown), "new unread gap cannot prove ownerless article is human");
        for (int i = 0; i < 4; i++) { items.Begin(session, 1); items.EndObserve(false); }
        check(items.Count == 1, "incomplete reads never expire live item history");
        for (int i = 0; i < 3; i++) { items.Begin(session, 1); items.EndObserve(true); }
        check(items.Count == 0, "three complete absent reads expire item history");
        items.Begin(session, 1); items.EndObserve(false);
        See(0, Role.Human);
        See(-1, Role.Unknown);
        check(Allowed(-1, Role.Unknown), "first human observation after a gap proves the released article human");
        foreach (Spawn spawn in Enum.GetValues<Spawn>())
        {
            Origin origin = SpawnOrigin(spawn);
            check(TerrariaOnFighter(origin, Role.Cpu, Operation.Projectile).Allowed ==
                (spawn == Spawn.Tile || spawn == Spawn.WorldEvent), "row 15 CPU source " + spawn);
            check(TerrariaOnFighter(origin, Role.Human, Operation.Projectile).Allowed, "row 15 human source " + spawn);
        }
        check(SpawnOrigin(Spawn.Projectile, Origin.Environment) == Origin.Environment, "event child keeps environment provenance");
        check(SpawnOrigin(Spawn.Projectile, Origin.Npc, true) == Origin.Npc, "NPC child/trap never becomes event environment");
    }
}
