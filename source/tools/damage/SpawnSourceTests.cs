// SPDX-License-Identifier: GPL-3.0-or-later
using System.Reflection;
using System.Runtime.CompilerServices;
using MeleeTerraria.Common.Combat;
using static MeleeTerraria.Common.Combat.InteractionPolicy;
using Terraria;
using Terraria.DataStructures;

static class SpawnSourceTests
{
    static int Main()
    {
        const string root = "C:/Program Files (x86)/Steam/steamapps/common/tModLoader/";
        AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
        {
            string name = new AssemblyName(e.Name).Name;
            if (name == "tModLoader") return Assembly.LoadFrom(root + "tModLoader.dll");
            string path = Directory.EnumerateFiles(root + "Libraries", name + ".dll", SearchOption.AllDirectories).FirstOrDefault();
            return path == null ? null : Assembly.LoadFrom(path);
        };
        return Run();
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    static int Run()
    {
        int checks = 0, failed = 0;
        void Check(IEntitySource source, Spawn expected, string name)
        {
            checks++;
            if (InteractionSpawn.Of(source, out _) != expected) { failed++; Console.WriteLine("FAIL " + name); }
        }
        var npc = (NPC)RuntimeHelpers.GetUninitializedObject(typeof(NPC));
        var projectile = (Projectile)RuntimeHelpers.GetUninitializedObject(typeof(Projectile));
        var player = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
        Check(new EntitySource_WorldEvent(), Spawn.WorldEvent, "world event environment");
        Check(new EntitySource_OldOnesArmy(), Spawn.WorldEvent, "Old Ones Army world controller environment");
        Check(new EntitySource_Parent(npc), Spawn.Npc, "NPC parent stays NPC even during invasion");
        Check(new EntitySource_Parent(npc, "WorldEvent"), Spawn.Npc, "context string cannot launder an NPC attack");
        Check(new EntitySource_Parent(projectile), Spawn.Projectile, "child keeps parent's provenance");
        Check(new EntitySource_Parent(player), Spawn.Terrarian, "player source unchanged");
        Check(new EntitySource_Wiring(10, 20), Spawn.Tile, "wiring unchanged");
        Check(new EntitySource_Misc("WorldEvent"), Spawn.Other, "misc event-like text remains unknown");
        Check(null, Spawn.None, "null remains unknown");
        Console.WriteLine($"SOURCE TESTS {checks - failed}/{checks}, failures {failed}");
        return failed == 0 ? 0 : 1;
    }
}
