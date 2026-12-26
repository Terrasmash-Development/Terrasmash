// SPDX-License-Identifier: GPL-3.0-or-later
using MeleeTerraria.Common.Combat;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.UI.Hud;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

// cpu-focus phase A (suite autoaim-cpuaim, run_private.py): the REAL AutoAimSystem and its CPU glue (AutoAimSystem.CpuFocus.cs, the director, the aim
// decision) over a synthetic Terraria. A CPU of Terrasmash with the option captured keeps a focus on one enemy and the engine's article aim gets its
// position; everything else (option off, another mode, multiplayer, a KO, citizens, walls, a fighter that is not Fox or Falco) keeps the zero aim the
// CPU slots always had. The human ports are not touched. No game, no engine, no user profile is opened.
int checks = 0, failures = 0;
void Check(bool ok, string name) { checks++; if (!ok) { failures++; Console.WriteLine("FAIL " + name); } }
AppDomain.CurrentDomain.UnhandledException += (_, e) =>
{
    Console.WriteLine($"{checks - failures}/{checks} PASS; {failures} FAIL; then an unhandled exception: {(e.ExceptionObject as Exception)?.GetType().Name} {(e.ExceptionObject as Exception)?.Message}");
    Console.WriteLine("TEST FAIL");
    Environment.Exit(1);
};
var system = new AutoAimSystem(); system.Load();
// g46: the product default is ON (the assist mode); the human checks below run the plain tap, so every port starts explicitly OFF, as the other harnesses do.
Main.LocalPlayer.GetModPlayer<AutoAimAssistPlayer>().LoadData(new Terraria.ModLoader.IO.TagCompound { ["autoAimAssistOffPorts"] = 0xF });
long clock = 0;
AutoAimSystem.Clock = () => clock;
void Tick() { clock += 16; system.UpdateUI(null); AutoAimSystem.Prepare(EngineDriver.Session); }
void Ticks(int n) { for (int i = 0; i < n; i++) Tick(); }

const int Mario = 8, Fox = 2, Falco = 20;
// The CPU Fox in slot 1 stands at (10, 10) units: its centre (6 units above the feet) is the world point (1035, 944), facing right.
const float CentreX = 1035f, CentreY = 944f;

EngineSession Scene(bool option = true, bool terrasmash = true, int kind = Fox)
{
    system.OnWorldUnload();
    CpuEnemySession.Capture(option, terrasmash);
    Main.netMode = 0; Main.gameMenu = false; Main.hasFocus = true;
    Collision.Blocked.Clear(); Collision.Rays = 0;
    Array.Clear(NPCID.Sets.ActsLikeTownNPC); Array.Clear(NPCID.Sets.IsTownPet); Array.Clear(NPCID.Sets.IsTownSlime); Array.Clear(NPCID.Sets.IsTownChild); Array.Clear(NPCID.Sets.CountsAsCritter);
    for (int i = 0; i < 200; i++) Main.npc[i] = new NPC { whoAmI = i };
    var s = EngineDriver.Session = new EngineSession { State = new State { Exists = 1, Facing = 1, CharKind = Mario } };
    s.OtherStates[1] = new State { Exists = 1, Facing = 1, CharKind = kind, ActionState = 14, PosX = 10, PosY = 10 };
    s.Cpu[1] = true;
    return s;
}
// An enemy whose centre is at (cx, cy); the block list of the stub's Collision reads position.X, which is cx - 8.
NPC Enemy(int i, float cx, float cy, Action<NPC> more = null)
{
    var n = Main.npc[i] = new NPC { whoAmI = i, active = true, type = 1, position = new(cx - 8, cy - 8) };
    more?.Invoke(n);
    return n;
}
float AimX(float cx) => (cx - 1000f) / 3.5f;
float AimY(float cy) => (1000f - cy) / 3.5f;
bool Aims(int slot) => NativeAutoAim.Targets[slot].Enabled;
bool AimsAt(int slot, float cx, float cy) => Aims(slot) && NativeAutoAim.Targets[slot].X == AimX(cx) && NativeAutoAim.Targets[slot].Y == AimY(cy);
bool Held(int slot, out int npc) => AutoAimSystem.TryGetCpuFocus(slot, out npc, out _, out _);

// ------------------------------------------------------------------ the OFF contract: nothing is allocated until the gate opens (review finding 3)
{
    Check(!AutoAimSystem.CpuFocusAllocated, "start-up: the system is loaded and no CPU focus object exists");
    var cases = new (bool Option, bool Terrasmash, bool Multi, bool Cpu, int Action, string Name)[]
    {
        (false, true, false, true, 14, "option off"), (true, false, false, true, 14, "another mode"), (false, false, false, true, 14, "option off, another mode"),
        (true, true, true, true, 14, "multiplayer"), (true, true, false, true, 3, "a KO'd CPU in an open session"), (true, true, false, false, 14, "a human guest in an open session"),
    };
    foreach (var (option, terrasmash, multi, cpu, action, name) in cases)
    {
        var s = Scene(option, terrasmash);
        Main.netMode = multi ? 1 : 0;
        s.Cpu[1] = cpu;
        s.OtherStates[1].ActionState = action;
        Enemy(0, CentreX + 300, CentreY);
        Ticks(40);
        Check(!AutoAimSystem.CpuFocusAllocated, $"{name}: forty steps with a Fox in slot 1 and an enemy in front create no CPU focus object");
        Check(!Aims(1) && !Held(1, out _), $"{name}: and no focus or aim");
        AutoAimSystem.PublishCpuAim(s, 1, in s.OtherStates[1], true, 200, out _, out _);   // warm-up (the JIT allocates)
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 5000; i++) AutoAimSystem.PublishCpuAim(s, 1, in s.OtherStates[1], true, 200, out _, out _);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Check(allocated == 0 && !AutoAimSystem.CpuFocusAllocated, $"{name}: the CPU step allocates nothing over 5000 calls ({allocated} bytes)");
    }
    {   // the whole Prepare, option off: the CPU glue adds nothing to it
        var s = Scene(false);
        Enemy(0, CentreX + 300, CentreY);
        Ticks(50);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 400; i++) AutoAimSystem.Prepare(EngineDriver.Session);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Check(allocated == 0 && !AutoAimSystem.CpuFocusAllocated, $"option off: 400 whole Prepare steps allocate nothing ({allocated} bytes) and still no CPU focus object");
    }
    {   // clearing a session that never opened the gate is harmless
        system.OnWorldUnload();
        Check(!AutoAimSystem.CpuFocusAllocated && !AutoAimSystem.TryGetCpuFocus(1, out int none, out ulong gen, out bool clear) && none == -1 && gen == 0 && !clear,
            "a world unload and a focus read before the gate ever opened work without any object");
    }
}

// ------------------------------------------------------------------ the allowed case
{
    var s = Scene();
    Enemy(0, CentreX + 300, CentreY);
    Ticks(1);
    Check(!Aims(1) && !Held(1, out _), "before its first review the CPU holds no focus and publishes no aim");
    Ticks(24);
    Check(Held(1, out int id) && id == 0, "after a review the CPU slot holds the enemy in front of it");
    Check(AimsAt(1, CentreX + 300, CentreY), "and the engine's article aim for the CPU slot is that enemy, in Melee units, Y up: " + NativeAutoAim.Targets[1]);
    Check(!Aims(0) && !Aims(2) && !Aims(3), "no other slot aims");
    var infos = Terraria.ModLoader.ModContent.GetInstance<MeleeTerraria.MeleeTerraria>().Logger.Infos;
    Check(infos.Count(l => l.StartsWith("[cpufocus] slot 1: focus on NPC 0 (type 1)")) == 1, "client.log says once which enemy the CPU took: " + string.Join(" | ", infos.Where(l => l.StartsWith("[cpufocus]"))));
    Check(!NativeArticleTurn.On[1], "the engine's article turn stays off for a CPU");
    // the enemy moves: the aim follows it on the next step (the engine turns a laser once, when it is born; the host keeps saying where the enemy is)
    Main.npc[0].position = new(CentreX + 400 - 8, CentreY - 100 - 8);
    Ticks(1);
    Check(AimsAt(1, CentreX + 400, CentreY - 100), "the aim follows the enemy's position every step");
    Check(AutoAimSystem.TryGetCpuFocus(1, out _, out ulong gen, out bool clear) && gen != 0 && clear, "TryGetCpuFocus exposes the serial and the sight");
    Check(!AutoAimSystem.TryGetCpuFocus(0, out _, out _, out _) && !AutoAimSystem.TryGetCpuFocus(2, out _, out _, out _), "the human slot and an empty slot hold no CPU focus");
}

// ------------------------------------------------------------------ the option and the mode
foreach (var (option, terrasmash, name) in new[] { (false, true, "option off"), (true, false, "another mode"), (false, false, "option off, another mode") })
{
    var s = Scene(option, terrasmash);
    Enemy(0, CentreX + 300, CentreY);
    Ticks(40);
    Check(!Aims(1) && !Held(1, out _), "no focus and no aim: " + name);
    Check(Collision.Rays == 0, "and not one line of sight is spent on the CPU: " + name + " (" + Collision.Rays + ")");
    for (int slot = 0; slot < 4; slot++)
        Check(NativeAutoAim.Targets[slot] == (false, 0f, 0f), $"the zero aim is what every slot gets: {name}, slot {slot}");
}
{   // multiplayer
    var s = Scene();
    Enemy(0, CentreX + 300, CentreY);
    Ticks(30);
    Check(Aims(1), "control: the same scene aims in single player");
    Main.netMode = 1;
    Ticks(2);
    Check(!Aims(1) && !Held(1, out _), "a multiplayer world: the focus is released and nothing is aimed");
    Ticks(30);
    Check(!Aims(1) && !Held(1, out _), "and stays that way");
    Main.netMode = 0;
}
{   // the world is paused / not running
    var s = Scene();
    Enemy(0, CentreX + 300, CentreY);
    Ticks(30);
    MeleeTerraria.Common.Modes.MatchEnvironmentSystem.TimeFrozen = true;
    Ticks(2);
    Check(!Aims(1) && !Held(1, out _), "a frozen world (an original mode's pause): no focus, no aim");
    MeleeTerraria.Common.Modes.MatchEnvironmentSystem.TimeFrozen = false;
    Ticks(30);
    Check(Aims(1), "and it takes the enemy again when the world runs");
}

// ------------------------------------------------------------------ who aims
{   // the first slice: Fox and Falco only
    foreach (var (kind, expect, name) in new[] { (Fox, true, "Fox"), (Falco, true, "Falco"), (Mario, false, "Mario"), (6, false, "Link"), (16, false, "Samus") })
    {
        var s = Scene(kind: kind);
        Enemy(0, CentreX + 300, CentreY);
        Ticks(30);
        Check(Held(1, out _), name + " CPU keeps the focus");
        Check(Aims(1) == expect, $"{name} CPU {(expect ? "aims its laser" : "gets no aim (not a laser)")}");
    }
}
{   // a human in slot 1 (a local guest) is never given the CPU aim
    var s = Scene();
    s.Cpu[1] = false;
    Enemy(0, CentreX + 300, CentreY);
    Ticks(40);
    Check(!Held(1, out _), "a human guest holds no CPU focus (it has its own Auto Aim)");
}
{   // a slot that does not exist
    var s = Scene();
    s.OtherStates[1] = default;
    Enemy(0, CentreX + 300, CentreY);
    Ticks(40);
    Check(!Aims(1) && !Held(1, out _), "an empty slot holds nothing");
}


// ------------------------------------------------------------------ only a laser can leave the CPU's hands (review finding 2)
{   // The engine's article aim turns every compatible article that leaves a slot's hands, a thrown turnip included, and takes no article kind:
    // a CPU that has held any article that is not a laser gets no aim at all while that article exists.
    const int Turnip = 99, FoxLaser = 54, RayGun = 16;
    void Item(EngineSession s, int i, uint uid, int owner, int kind, bool held) => s.Items[i] = new MtbItemState { Uid = uid, OwnerSlot = owner, Kind = kind, Held = held ? 1 : 0 };
    foreach (int kind in new[] { Fox, Falco })
    {
        string who = kind == Fox ? "Fox" : "Falco";
        var s = Scene(kind: kind);
        Enemy(0, CentreX + 300, CentreY);
        Ticks(30);
        Check(Aims(1), $"control: a {who} CPU with empty hands aims");
        Item(s, 0, 7, 1, Turnip, true); s.ItemCount = 1;
        Ticks(1);
        Check(Held(1, out _) && !Aims(1) && NativeAutoAim.Targets[1] == (false, 0f, 0f), $"{who} picks up a turnip: the focus is kept and the aim shuts before the turnip can be thrown");
        Item(s, 0, 7, 1, Turnip, false);
        Ticks(60);
        Check(Held(1, out _) && !Aims(1), $"{who} throws it: the thrown turnip is not aimed (no aim while it exists)");
        s.ItemCount = 0;
        Ticks(1);
        Check(AimsAt(1, CentreX + 300, CentreY), $"{who}: the turnip is gone, the aim is back");
        Item(s, 0, 8, 1, FoxLaser, false); Item(s, 1, 9, 0, Turnip, true); Item(s, 2, 10, 2, Turnip, true); Item(s, 3, 11, -1, Turnip, true); s.ItemCount = 4;
        Ticks(3);
        Check(AimsAt(1, CentreX + 300, CentreY), $"{who}: its own laser in flight and other fighters' articles leave the aim open");
        Item(s, 0, 12, 1, RayGun, true); s.ItemCount = 1;
        Ticks(1);
        Check(!Aims(1), $"{who} holding a Ray Gun: no aim (any article that is not a laser)");
        s.ItemCount = 0;
        Ticks(1);
        Check(Aims(1), $"{who}: and it is open again when the gun is gone");
        Array.Clear(s.Items);   // (nothing in the copied list is a turnip: only its length says it may be missing some)
        s.ItemCount = s.Items.Length;
        Ticks(1);
        Check(!Aims(1), $"{who}: a full item list may hide a turnip, so the aim shuts");
        s.ItemCount = 0;
        Ticks(1);
        Check(Aims(1), $"{who}: and opens when the list is whole again");
    }
    {   // an article held with no fighter as its owner is aimed with the slot of the fighter that holds it: the item export names that fighter
        var s = Scene();
        Enemy(0, CentreX + 300, CentreY);
        Ticks(30);
        NativeItems.Has = true;
        NativeItems.Holder = 2;
        Item(s, 0, 7, -1, Turnip, true); s.ItemCount = 1;
        Ticks(2);
        Check(Aims(1), "an ownerless article held by slot 2 does not shut slot 1's aim");
        NativeItems.Holder = 1;
        Ticks(2);
        Check(!Aims(1), "held by slot 1 it does (the engine would turn it with slot 1's aim)");
        NativeItems.Holder = -1; s.ItemCount = 0;
        Ticks(2);
        Check(Aims(1), "control: gone, open again");
        NativeItems.Holder = -1;
        Item(s, 0, 8, -1, Turnip, true); s.ItemCount = 1;
        Ticks(2);
        Check(Aims(1), "an ownerless article that no fighter holds (the export says -1) shuts nothing");
        s.ItemCount = 0;
        Ticks(2);
        var t = Scene();
        Enemy(0, CentreX + 300, CentreY);
        Ticks(30);
        NativeItems.Has = false;
        Item(t, 0, 9, -1, Turnip, true); t.ItemCount = 1;
        Ticks(2);
        Check(!Aims(1), "an ownerless held article with no item export to name its holder shuts the aim (it may be slot 1's)");
        t.ItemCount = 0;
        NativeItems.Has = true;
        Ticks(2);
        Check(Aims(1), "and it opens when the article is gone");
    }
    {   // what the CPU held stays remembered through a KO and a rebirth
        var s = Scene();
        Enemy(0, CentreX + 300, CentreY);
        Ticks(30);
        Item(s, 0, 7, 1, Turnip, true); s.ItemCount = 1;
        Ticks(2);
        s.OtherStates[1].ActionState = 3;
        Item(s, 0, 7, 1, Turnip, false);
        Ticks(5);
        s.OtherStates[1].ActionState = 14;
        Ticks(40);
        Check(Held(1, out _) && !Aims(1), "a CPU that held a turnip before a KO is still shut out after its rebirth while the turnip exists");
        s.ItemCount = 0;
        Ticks(1);
        Check(Aims(1), "and aims again once it is gone");
    }
    {   // a new session forgets it
        var s = Scene();
        Enemy(0, CentreX + 300, CentreY);
        Ticks(30);
        Item(s, 0, 7, 1, Turnip, true); s.ItemCount = 1;
        Ticks(2);
        Check(!Aims(1), "control: shut with a turnip in hand");
        Item(s, 0, 7, 1, Turnip, false);   // the same article is listed again after the fighters are re-created
        s.Spawns++;   // a re-creation of the fighters: the engine starts over, and so does what the CPU is known to have held
        Ticks(30);
        Check(Aims(1), "a re-created session starts with empty hands");
    }
}

// ------------------------------------------------------------------ the enemy
{   // citizens and untouchables are never the focus
    var kinds = new (string Name, Action<NPC> Make)[]
    {
        ("friendly", n => n.friendly = true), ("town NPC", n => n.townNPC = true), ("does not take damage", n => n.dontTakeDamage = true),
        ("immortal", n => n.immortal = true), ("town pet", n => { n.type = 77; NPCID.Sets.IsTownPet[77] = true; }),
        ("town slime", n => { n.type = 78; NPCID.Sets.IsTownSlime[78] = true; }), ("town child", n => { n.type = 79; NPCID.Sets.IsTownChild[79] = true; }),
        ("acts like a town NPC", n => { n.type = 80; NPCID.Sets.ActsLikeTownNPC[80] = true; }), ("not chaseable", n => n.chaseable = false),
    };
    foreach (var (name, make) in kinds)
    {
        var s = Scene();
        Enemy(0, CentreX + 100, CentreY, make);
        Enemy(1, CentreX + 600, CentreY);
        Ticks(30);
        Check(Held(1, out int id) && id == 1, $"the {name} next to the CPU is skipped for the enemy behind it");
    }
}
{   // swallowed enemy
    var s = Scene();
    Enemy(0, CentreX + 100, CentreY).GetGlobalNPC<NpcGrabLease>().View = NpcGrabLease.Look.Hidden;
    Enemy(1, CentreX + 600, CentreY);
    Ticks(30);
    Check(Held(1, out int id) && id == 1, "an enemy hidden inside Kirby or Yoshi is skipped");
}
{   // critters and target dummies are never the focus, whatever CanBeChasedBy says (the harness' CanBeChasedBy accepts all of these)
    var kinds = new (string Name, Action<NPC> Make)[]
    {
        ("critter (the NPC's own flag)", n => n.CountsAsACritter = true), ("critter (the type set)", n => { n.type = 90; NPCID.Sets.CountsAsCritter[90] = true; }),
        ("target dummy", n => n.type = NPCID.TargetDummy), ("critter with 5 life", n => { n.life = 5; n.lifeMax = 5; }),
    };
    foreach (var (name, make) in kinds)
    {
        var s = Scene();
        Enemy(0, CentreX + 100, CentreY, make);
        Enemy(1, CentreX + 600, CentreY);
        Ticks(30);
        Check(Held(1, out int id) && id == 1, $"the {name} next to the CPU is skipped for the enemy behind it");
        var alone = Scene();
        Enemy(0, CentreX + 100, CentreY, make);
        Ticks(60);
        Check(!Held(1, out _) && !Aims(1), $"a {name} alone is no focus and no aim");
    }
    Array.Clear(NPCID.Sets.CountsAsCritter);
}
{   // a segmented boss whose root cannot be hurt: the segments are the targets, the worm is one candidate, the root is never one
    // root 0 (a boss, invulnerable) and segments 1..8 that share its life (realLife = 0); the segments get the root's boss priority
    void Worm(int segments, float firstX, float step, int root = 0)
    {
        Enemy(root, CentreX + 700, CentreY, n => { n.boss = true; n.dontTakeDamage = true; });
        for (int i = 1; i <= segments; i++) Enemy(root + i, firstX + (i - 1) * step, CentreY, n => n.realLife = root);
    }
    int Wall(int npc) { int x = (int)(Main.npc[npc].Center.X - 8); Collision.Blocked.Add(x); return x; }
    {
        var s = Scene();
        Worm(8, CentreX + 100, 30);
        Ticks(30);
        Check(Held(1, out int id) && id == 1 && AimsAt(1, CentreX + 100, CentreY), $"the nearest segment is the focus, never the invulnerable root: {id}");
        Check(AutoAimNpcPriority.Get(Main.npc[1]) == 3, "(the segments inherit the root's boss priority)");
    }
    {   // the worm in a wall does not hide an enemy in the open
        var s = Scene();
        Worm(20, CentreX + 100, 25);
        for (int i = 1; i <= 20; i++) Wall(i);
        Enemy(30, CentreX + 650, CentreY);
        Ticks(26);
        Check(Held(1, out int id) && id == 30 && AimsAt(1, CentreX + 650, CentreY), $"twenty walled segments count once: the enemy in the open is taken within two reviews: {id}");
    }
    {   // the nearest six segments are in a wall, the others are in the open: one is found
        var s = Scene();
        Worm(8, CentreX + 100, 30);
        for (int i = 1; i <= 6; i++) Wall(i);
        Ticks(150);
        Check(Held(1, out int id) && id >= 7 && Aims(1), $"the nearest six segments walled off, a segment in the open is found: {id}");
    }
    {   // six walled bosses and a normal enemy in the open (the review's counter-example, with real Terraria facts)
        var s = Scene();
        for (int i = 0; i < 6; i++) { Enemy(i, CentreX + 100 + i * 10, CentreY, n => n.boss = true); Wall(i); }
        Enemy(10, CentreX + 600, CentreY);
        Ticks(30);
        Check(Held(1, out int id) && id == 10 && AimsAt(1, CentreX + 600, CentreY), $"six walled bosses do not hide the seventh enemy, which is in the open: {id}");
    }
    {   // the root itself being the nearest changes nothing
        var s = Scene();
        Worm(4, CentreX + 300, 30);
        Main.npc[0].position = new(CentreX + 50 - 8, CentreY - 8);
        Ticks(30);
        Check(Held(1, out int id) && id == 1, $"an invulnerable root next to the CPU is skipped for its segments: {id}");
    }
    Collision.Blocked.Clear();
}
{   // range and priority
    var s = Scene();
    Enemy(0, CentreX + 900, CentreY);   // 900 px: out of the 800 px acquisition circle
    Ticks(30);
    Check(!Held(1, out _) && !Aims(1), "an enemy 900 px away is not taken");
    Enemy(1, CentreX + 100, CentreY);
    Enemy(2, CentreX + 700, CentreY, n => n.boss = true);
    Ticks(30);
    Check(Held(1, out int id) && id == 2 && AimsAt(1, CentreX + 700, CentreY), "a boss farther away is the focus before a nearer normal enemy");
}
{   // three CPUs, three enemies, no crossed focus
    var s = Scene();
    s.OtherStates[2] = new State { Exists = 1, Facing = 1, CharKind = Falco, ActionState = 14, PosX = 400, PosY = 10 };
    s.OtherStates[3] = new State { Exists = 1, Facing = -1, CharKind = Fox, ActionState = 14, PosX = 900, PosY = 10 };
    s.Cpu[2] = s.Cpu[3] = true;
    float c2 = 1000f + 400 * 3.5f, c3 = 1000f + 900 * 3.5f;
    Enemy(10, CentreX + 300, CentreY);
    Enemy(11, c2 + 300, CentreY);
    Enemy(12, c3 - 300, CentreY);
    Ticks(40);
    bool h1 = Held(1, out int a), h2 = Held(2, out int b), h3 = Held(3, out int c);
    Check(h1 && h2 && h3 && a == 10 && b == 11 && c == 12, $"three CPUs hold three enemies: {a} {b} {c}");
    Check(AimsAt(1, CentreX + 300, CentreY) && AimsAt(2, c2 + 300, CentreY) && AimsAt(3, c3 - 300, CentreY), "and each aims at its own: " + string.Join(" ", NativeAutoAim.Targets));
    Main.npc[11].active = false;
    Ticks(1);
    Check(Held(1, out _) && !Held(2, out _) && Held(3, out _) && Aims(1) && !Aims(2) && Aims(3), "one enemy dying frees only its CPU");
}

// ------------------------------------------------------------------ drop and keep
{   // death and a recycled index
    var s = Scene();
    Enemy(0, CentreX + 300, CentreY);
    Ticks(30);
    Check(Aims(1), "control: aiming");
    AutoAimSystem.TryGetCpuFocus(1, out _, out ulong oldGeneration, out _);
    Main.npc[0].active = false;
    Ticks(1);
    Check(!Held(1, out _) && !Aims(1), "the enemy died: the focus and the aim are gone on the same step");
    Check(Terraria.ModLoader.ModContent.GetInstance<MeleeTerraria.MeleeTerraria>().Logger.Infos.Any(l => l == "[cpufocus] slot 1: focus on NPC 0 ended (Invalid)"), "and client.log says the focus ended and why");
    Enemy(0, CentreX + 300, CentreY);   // a new object at the same index: a new spawn serial
    Ticks(1);   // (a review may fall on this very step and take the newcomer, with its own serial: that is a new enemy, not the old focus)
    Check(!AutoAimSystem.TryGetCpuFocus(1, out _, out ulong newGeneration, out _) || newGeneration != oldGeneration, "a new enemy at the same index is not the old focus");
    Ticks(24);
    Check(Held(1, out int id) && id == 0 && Aims(1), "and it is taken at the next review");
}
{   // a wall: the aim is suspended, then the focus goes
    var s = Scene();
    Enemy(0, CentreX + 300, CentreY);
    Ticks(30);
    Collision.Blocked.Add((int)(CentreX + 300 - 8));
    Ticks(1);
    Check(Held(1, out _) && !Aims(1) && NativeAutoAim.Targets[1] == (false, 0f, 0f), "behind a wall the focus is kept and the aim is the zero aim");
    Ticks(59);
    Check(Held(1, out _) && !Aims(1), "still kept after 60 steps");
    Ticks(1);
    Check(!Held(1, out _), "dropped after 61 steps out of sight");
    Collision.Blocked.Clear();
    Ticks(24);
    Check(Held(1, out _) && Aims(1), "and taken again when the wall is gone");
}
{   // a wall at the start: never taken
    var s = Scene();
    Enemy(0, CentreX + 300, CentreY);
    Collision.Blocked.Add((int)(CentreX + 300 - 8));
    Ticks(60);
    Check(!Held(1, out _) && !Aims(1), "an enemy behind a wall is not taken");
}
{   // behind the fighter: kept, not aimed (the engine's turn is not used for CPUs)
    var s = Scene();
    Enemy(0, CentreX - 300, CentreY);
    Ticks(30);
    Check(Held(1, out int id) && id == 0, "an enemy behind the CPU is still its focus");
    Check(!Aims(1) && NativeAutoAim.Targets[1] == (false, 0f, 0f) && !NativeArticleTurn.On[1], "but it is not aimed at, and the turn stays off");
    s.OtherStates[1].Facing = -1;
    Ticks(1);
    Check(AimsAt(1, CentreX - 300, CentreY), "the CPU turns round: the aim is on");
}
{   // a KO and a rebirth
    var s = Scene();
    Enemy(0, CentreX + 300, CentreY);
    Ticks(30);
    s.OtherStates[1].ActionState = 3;
    Ticks(1);
    Check(!Held(1, out _) && !Aims(1), "a KO'd CPU holds no focus and aims at nothing");
    s.OtherStates[1].ActionState = 12;
    Ticks(30);
    Check(!Held(1, out _) && !Aims(1), "on the rebirth platform too");
    s.OtherStates[1].ActionState = 14;
    Ticks(24);
    Check(Held(1, out _) && Aims(1), "back in play it takes its enemy again at a review");
}
{   // a re-created fighter
    var s = Scene();
    Enemy(0, CentreX + 300, CentreY);
    Ticks(30);
    s.Spawns++;
    Ticks(1);
    Check(!Held(1, out _) && !Aims(1), "a new creation of the fighters starts without a focus");
    Ticks(24);
    Check(Held(1, out _), "and takes one at a review");
    system.OnWorldUnload();
    Check(!Held(1, out _), "a world unload forgets every focus");
}

// ------------------------------------------------------------------ the human ports are not touched
{
    // P1 taps Down (the player's Auto Aim) with and without the option: the human target, its rays and its native aim are the same.
    (bool, float, float) Human(bool option)
    {
        var s = Scene(option);
        Main.npc[5] = new NPC { whoAmI = 5, active = true, type = 1, position = new(1250, 900) };
        for (int slot = 0; slot < 4; slot++) MeleeGamepads.Pads[slot].Buttons = 0;
        Ticks(3);   // the session change suspends the inputs; a release has to be seen before a tap counts
        MeleeGamepads.Pads[0].Buttons = GamepadButtons.DPadDown;
        Ticks(2);
        MeleeGamepads.Pads[0].Buttons = 0;
        Ticks(5);
        return NativeAutoAim.Targets[0];
    }
    var withOption = Human(true);
    var without = Human(false);
    Check(withOption == without, $"the human port aims the same with the option on or off: {withOption} / {without}");
    Check(withOption.Item1, "control: the human aim is on (the tap armed it)");
}
{   // the CPU's focus does not feed a human port and the human marker does not feed the CPU
    var s = Scene();
    Enemy(0, CentreX + 300, CentreY);
    Ticks(40);
    Check(AimsAt(1, CentreX + 300, CentreY) && !Aims(0), "the CPU aims, the unarmed human port does not");
}

Console.WriteLine($"Executed {checks} CPU focus glue checks; the real AutoAimSystem over a synthetic Terraria: option x mode x single player x role x fighter, enemies, walls, KO, three CPUs, the human ports");
Console.WriteLine($"{checks - failures}/{checks} PASS; {failures} FAIL");
Console.WriteLine(failures == 0 ? "TEST PASS" : "TEST FAIL");
return failures == 0 ? 0 : 1;
