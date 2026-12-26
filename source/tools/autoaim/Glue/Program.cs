// SPDX-License-Identifier: GPL-3.0-or-later
using MeleeTerraria.Common.Combat;
using MeleeTerraria.Common.Configs;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.Modes;
using MeleeTerraria.Common.UI.Hud;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.ModLoader;
using Terraria.UI;

int checks = 0, failures = 0;
void Check(bool ok, string name) { checks++; if (!ok) { failures++; Console.WriteLine("FAIL " + name); } }
int Identity(int slot) => ((AutoAimTargeting[])typeof(AutoAimSystem).GetField("Ports", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static).GetValue(null))[HudSystem.PortOf(slot)].Target;
void ClearPads() { for (int i = 0; i < 4; i++) MeleeGamepads.Pads[i].Buttons = 0; Main.keyState = new(); }
// R21 review L1: a deterministic host clock, one 60 Hz update (16 ms) per Tick; a pause is the clock moving without a Tick.
long clock = 0;
AutoAimSystem.Clock = () => clock;
var system = new AutoAimSystem(); system.Load();
// ANS R3: a game tick is UpdateUI (paused or not) then, on the ticks the players update, Prepare.
void Tick() { clock += 16; system.UpdateUI(null); AutoAimSystem.Prepare(EngineDriver.Session); }
var s = EngineDriver.Session = new EngineSession { State = new State { Exists = 1, Facing = 1, CharKind = 8 } };
for (int slot = 1; slot < 4; slot++) s.OtherStates[slot] = s.State;
Main.npc[0] = new NPC { active = true, type = 1, position = new(1200, 800) };
Main.npc[1] = new NPC { active = true, type = 1, position = new(1400, 600) };
Main.npc[2] = new NPC { active = false, type = 1, position = new(900, 990), boss = true };
Main.npc[3] = new NPC { active = true, type = 1, position = new(1001, 500), friendly = true };
Main.npc[4] = new NPC { active = true, type = 1, position = new(4000, 800), boss = true };
Collision.Blocked.Add(1400);
// g46: the product default is ON. These checks are an explicit OFF (every port turned off): normal aim, not the assist mode.
Main.LocalPlayer.GetModPlayer<AutoAimAssistPlayer>().LoadData(new Terraria.ModLoader.IO.TagCompound { ["autoAimAssistOffPorts"] = 0xF });
// R21: the toggle acts on its release (a tap); every toggle press below is released before its check.
for (int slot = 0; slot < 4; slot++) MeleeGamepads.Pads[slot].Buttons = GamepadButtons.DPadDown;
Tick(); ClearPads(); Tick();
for (int slot = 0; slot < 4; slot++) Check(NativeAutoAim.Targets[slot].Enabled && NativeAutoAim.Targets[slot].X == (1208 - 1000) / 3.5f
    && NativeAutoAim.Targets[slot].Y == (1000 - 808) / 3.5f, "per-fighter LOS and axes P" + slot);
Check(Collision.Rays == 12, "rear fallback needs LOS too; out-of-range NPCs do not raycast");
var layers = new List<GameInterfaceLayer>(); system.ModifyInterfaceLayers(layers);
((LegacyGameInterfaceLayer)layers[0]).Draw();
// autoaim-self: the only texts are the four taps' notices under the feet ("Pn Auto Aim ON"); the markers themselves draw no name labels.
Check(Utils.Labels.Count(l => !l.Text.EndsWith(" Auto Aim ON")) == 0, "compact markers draw no name labels");
Check(Utils.Labels.Select(l => l.Text).OrderBy(t => t).SequenceEqual(new[] { "P1 Auto Aim ON", "P2 Auto Aim ON", "P3 Auto Aim ON", "P4 Auto Aim ON" }),
    "autoaim-self each port's tap shows its 'Pn Auto Aim ON' notice");
Utils.Labels.Clear();
// U20: Terraria's lock-on (3 arrows x fill/outline frames of LockOn_Cursor) per port; 10 frames reach the full vanilla fade-in.
Main.GlobalTimeWrappedHourly = 0.25f;
for (int frame = 0; frame < 10; frame++) { Main.spriteBatch.Lines.Clear(); ((LegacyGameInterfaceLayer)layers[0]).Draw(); }
Check(Main.spriteBatch.Lines.Count == 24 && Main.spriteBatch.Lines.All(l => l.Texture == Terraria.GameContent.TextureAssets.LockOnCursor.Value),
    "four lock-on markers on same NPC");
Color[] tints = { new(250, 60, 55), new(25, 75, 240), Main.OurFavoriteColor, new(55, 230, 70) };
float pulse = 0.94f + (float)Math.Sin(Main.GlobalTimeWrappedHourly * MathHelper.TwoPi) * 0.06f;
for (int port = 0; port < 4; port++)
{
    Color fill = tints[port]; fill.A = 220; fill *= pulse;
    Check(Main.spriteBatch.Lines.Count(l => l.Rect.Y == 0 && l.Color.R == fill.R && l.Color.G == fill.G && l.Color.B == fill.B && l.Color.A == fill.A) == 3,
        "exact port tint P" + (port + 1));
}
Main.GameViewMatrix.Zoom = new(0.25f, 0.25f); Main.spriteBatch.Lines.Clear(); ((LegacyGameInterfaceLayer)layers[0]).Draw();
Check(Main.spriteBatch.Lines.Count == 24, "markers remain distinct at multiplayer zoom");
Main.GameViewMatrix.Zoom = new(1, 1);
ClearPads(); Tick();
var markerConfig = ModContent.GetInstance<EngineConfig>(); markerConfig.ShowAutoAimMarker = false;
Main.spriteBatch.Lines.Clear(); ((LegacyGameInterfaceLayer)layers[0]).Draw(); Tick();
Check(Main.spriteBatch.Lines.Count == 0 && NativeAutoAim.Targets.All(t => t.Enabled), "marker OFF preserves aiming");
markerConfig.ShowAutoAimMarker = true;
foreach (string guard in new[] { "facing", "range/offscreen", "LOS", "NaN", "invulnerable" })
{
    s.State.Facing = guard == "facing" ? -1 : 1;
    Main.npc[0].position = guard == "range/offscreen" ? new(5000, 800) : guard == "NaN" ? new(float.NaN, 800) : new(1200, 800);
    Main.npc[0].dontTakeDamage = guard == "invulnerable";
    if (guard == "LOS") Collision.Blocked.Add(1200);
    Tick();
    Check(Identity(0) == 0 && !NativeAutoAim.Targets[0].Enabled, "retained identity with guarded native aim: " + guard);
    Check(float.IsFinite(NativeAutoAim.Targets[0].X) && float.IsFinite(NativeAutoAim.Targets[0].Y), "finite disabled native vector: " + guard);
    s.State.Facing = 1; Main.npc[0].position = new(1200, 800); Main.npc[0].dontTakeDamage = false; Collision.Blocked.Remove(1200); Tick();
    Check(Identity(0) == 0 && NativeAutoAim.Targets[0].Enabled, "same identity resumes: " + guard);
}
// OnSpawn is executed even when the NPC object, type and index are all reused between ticks.
ulong previousGeneration = Main.npc[0].GetGlobalNPC<AutoAimNpcIdentity>().Generation;
Main.npc[0].GetGlobalNPC<AutoAimNpcIdentity>().OnSpawn(Main.npc[0], null); Tick();
Check(previousGeneration != Main.npc[0].GetGlobalNPC<AutoAimNpcIdentity>().Generation, "real spawn serial advances");
// The recycled entity is new: it never inherits the lock, but it may win the succession by policy.
Check(Enumerable.Range(0, 4).All(i => Identity(i) == 0 && NativeAutoAim.Targets[i].Enabled
    && NativeAutoAim.Targets[i].X == (1208 - 1000) / 3.5f), "recycle succeeds by policy, no inheritance");
ClearPads(); Tick();
for (int slot = 0; slot < 4; slot++) MeleeGamepads.Pads[slot].Buttons = GamepadButtons.DPadRight;
Tick(); Check(Enumerable.Range(0, 4).All(i => Identity(i) == 1 && !NativeAutoAim.Targets[i].Enabled), "D-pad cycles to blocked target without emission");
ClearPads(); Tick();
for (int slot = 0; slot < 4; slot++) MeleeGamepads.Pads[slot].Buttons = GamepadButtons.DPadLeft;
Tick();
ClearPads(); Tick();
Main.npc[0] = new NPC { active = true, type = 1, position = new(1200, 800) }; Tick();
Check(Enumerable.Range(0, 4).All(i => Identity(i) == 0 && NativeAutoAim.Targets[i].Enabled),
    "replacement object at same index succeeds by policy, never inherits");
EngineConfig.Enabled = false; Main.spriteBatch.Lines.Clear(); ((LegacyGameInterfaceLayer)layers[0]).Draw();
Check(Main.spriteBatch.Lines.Count == 0, "engine disabled shows no stale target marker"); EngineConfig.Enabled = true;
s.Ready = false; Main.spriteBatch.Lines.Clear(); ((LegacyGameInterfaceLayer)layers[0]).Draw(); Check(Main.spriteBatch.Lines.Count == 0, "stopped session shows no marker"); s.Ready = true;
ClearPads(); Tick(); Main.npc[1].boss = true; Collision.Blocked.Clear(); Tick();
Check(NativeAutoAim.Targets.All(t => t.X == (1208 - 1000) / 3.5f), "lock holds: the boss appearing later does not steal the target");
MeleeGamepads.Pads[2].Buttons = GamepadButtons.DPadLeft; Tick();
Check(NativeAutoAim.Targets[2].X == (1408 - 1000) / 3.5f && NativeAutoAim.Targets[1].X == (1208 - 1000) / 3.5f, "cycle left wraps to the far end; other ports keep their lock");
ClearPads(); Tick();
var cfg = ModContent.GetInstance<EngineConfig>(); cfg.AutoAimToggleButton = GamepadButtons.Back;
MeleeGamepads.Pads[1].Buttons = GamepadButtons.Back; Tick(); ClearPads(); Tick();
Check(!NativeAutoAim.Targets[1].Enabled && NativeAutoAim.Targets[0].Enabled, "controller rebinding independent slot/port permutation");
ClearPads(); Tick();
KeybindLoader.Binds["MeleeAutoAim"].Assigned = new() { "F1" };
KeybindLoader.Binds["MeleeAimLeft"].Assigned = new() { "F2" };
KeybindLoader.Binds["MeleeAimRight"].Assigned = new() { "F3" };
Main.keyState = new(Keys.O); Tick(); ClearPads(); Tick(); Check(NativeAutoAim.Targets[0].Enabled, "rebound keyboard does not fall back to O");
Main.keyState = new(Keys.F1); Tick(); ClearPads(); Tick(); Check(!NativeAutoAim.Targets[0].Enabled, "keyboard toggle rebound");
ClearPads(); Tick(); Main.keyState = new(Keys.F1); Tick(); ClearPads(); Tick(); Check(NativeAutoAim.Targets[0].Enabled, "keyboard toggle re-enabled");
ClearPads(); Tick(); Main.keyState = new(Keys.F2); Tick(); Check(NativeAutoAim.Targets[0].X == (1208 - 1000) / 3.5f, "keyboard cycle left rebound");
ClearPads(); Tick(); Main.keyState = new(Keys.F3); Tick(); Check(NativeAutoAim.Targets[0].X == (1408 - 1000) / 3.5f, "keyboard cycle right rebound");
Main.drawingPlayerChat = true; ClearPads(); Tick(); Main.keyState = new(Keys.F1); Tick(); ClearPads(); Tick(); Check(NativeAutoAim.Targets[0].Enabled, "typing does not toggle"); Main.drawingPlayerChat = false;
Main.hasFocus = false; ClearPads(); Tick(); MeleeGamepads.Pads[0].Buttons = GamepadButtons.Back; Tick(); ClearPads(); Tick(); Check(NativeAutoAim.Targets[0].Enabled, "unfocused pad ignored"); Main.hasFocus = true;
s.LocalDetached = true; ClearPads(); Tick(); Check(!NativeAutoAim.Targets[0].Enabled && NativeAutoAim.Targets[2].Enabled, "vanilla Terrarian ignored, companions keep aim");
Main.npc[0].active = false; Tick(); Check(NativeAutoAim.Targets[2].X == (1408 - 1000) / 3.5f, "dead target invalidated");
Main.npc[1].dontTakeDamage = true; Tick(); Check(!NativeAutoAim.Targets[2].Enabled, "invulnerable enemy rejected");
Main.npc[1].dontTakeDamage = false; Main.npc[1].immortal = true; Tick(); Check(!NativeAutoAim.Targets[2].Enabled, "immortal enemy rejected");
Main.npc[1].immortal = false; Main.npc[1].chaseable = false; Tick(); Check(!NativeAutoAim.Targets[2].Enabled, "unchaseable enemy rejected");
Main.npc[1].chaseable = true; Main.npc[1].townNPC = true; Tick(); Check(!NativeAutoAim.Targets[2].Enabled, "town NPC rejected");
Main.npc[2].active = true; Main.npc[1].townNPC = false; Main.npc[1].life = 0; Tick(); Check(Identity(2) == 2 && !NativeAutoAim.Targets[2].Enabled, "death of the lock succeeds to the rear fallback boss");
Main.npc[1].life = 100; Tick();
ClearPads(); Tick(); MeleeGamepads.Pads[2].Buttons = GamepadButtons.DPadRight; Tick();
Check(NativeAutoAim.Targets[2].Enabled && NativeAutoAim.Targets[2].X == (1408 - 1000) / 3.5f,
    "D-pad cycles from the succession lock to the visible pool");
s.OtherStates[2].Exists = 0; Tick(); Check(!NativeAutoAim.Targets[2].Enabled, "missing fighter clears its native target");
// Normal aim remembers a rear acquisition without allowing native rear emission.
ModContent.GetInstance<EngineConfig>().AutoAimToggleButton = GamepadButtons.DPadDown;
Main.npc[1].active = false; Main.npc[2].active = false;
Main.npc[5] = new NPC { active = true, type = 1, position = new(1300, 700) };
Main.npc[6] = new NPC { active = true, type = 1, position = new(1500, 700) };
var rear = new EngineSession { State = new State { Exists = 1, Facing = -1, CharKind = 8 } };
for (int slot = 1; slot < 4; slot++) rear.OtherStates[slot] = rear.State;
EngineDriver.Session = rear; ClearPads(); Tick();
MeleeGamepads.Pads[0].Buttons = GamepadButtons.DPadDown; Tick(); ClearPads(); Tick();
Check(Identity(0) == 5 && !NativeAutoAim.Targets[0].Enabled,
    "all-behind fallback marks without rear emission in normal aim");
ClearPads(); Tick();
EngineDriver.Session = s; s.State.Facing = 1; ClearPads(); Tick();
for (int type = 10; type <= 28; type++) Check(AutoAimNpcPriority.Get(new NPC { type = type }) == 2, "named miniboss " + type);
Check(AutoAimNpcPriority.Get(new NPC { type = 1, boss = true }) == 3, "boss priority");
Check(AutoAimNpcPriority.Get(new NPC { type = 1, BossHead = 4 }) == 2, "modded miniboss indicator");
Check(AutoAimNpcPriority.Get(new NPC { type = 1 }) == 0, "regular enemy priority");
MatchEnvironmentSystem.TimeFrozen = true; Tick(); Check(NativeAutoAim.Targets.All(t => !t.Enabled), "original paused world clears every native aim");
Main.spriteBatch.Lines.Clear(); ((LegacyGameInterfaceLayer)layers[0]).Draw(); Check(Main.spriteBatch.Lines.Count == 0, "original world draws no markers");
MatchEnvironmentSystem.TimeFrozen = false; system.OnWorldUnload();
Check(NativeAutoAim.Targets.All(t => !t.Enabled), "world unload leaves no live target");

// G18: Look.Hidden and Look.Egg drop every port, leave native aim off, and never paint a ring or start a fade.
// Look.Normal (grab, star) and Look.Buried keep the ring. Release restores Normal and a tap can mark again.
bool GoneFade()
{
    var gone = (Array)typeof(AutoAimSystem).GetField("Gone", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static).GetValue(null);
    for (int g = 0; g < gone.Length; g++)
    {
        object entry = gone.GetValue(g);
        if ((float)entry.GetType().GetField("Fade").GetValue(entry) > 0f) return true;
    }
    return false;
}
void Paint() { Main.spriteBatch.Lines.Clear(); ((LegacyGameInterfaceLayer)layers[0]).Draw(); }
void Arm(bool second)
{
    system.OnWorldUnload();
    MatchEnvironmentSystem.TimeFrozen = false;
    EngineConfig.Enabled = true;
    var marker = ModContent.GetInstance<EngineConfig>();
    marker.ShowAutoAimMarker = true;
    marker.AutoAimToggleButton = GamepadButtons.DPadDown;
    marker.AutoAimLeftButton = GamepadButtons.DPadLeft;
    marker.AutoAimRightButton = GamepadButtons.DPadRight;
    Main.hasFocus = true; Main.gameMenu = false; Main.hideUI = false;
    Main.drawingPlayerChat = Main.editSign = Main.editChest = Main.blockInput = false;
    Main.screenPosition = Vector2.Zero; Main.GameViewMatrix.Zoom = new(1, 1);
    Main.screenWidth = 1920; Main.screenHeight = 1080;
    MeleeGamepads.LastPollFocused = true;
    MeleeControls.ControllersDirect = true;
    Collision.Blocked.Clear();
    ClearPads();
    for (int i = 0; i < Main.maxNPCs; i++) Main.npc[i] = new NPC { whoAmI = i };
    Main.npc[0] = new NPC { whoAmI = 0, active = true, type = 1, position = new(1200, 800), life = 100, lifeMax = 100 };
    if (second) Main.npc[1] = new NPC { whoAmI = 1, active = true, type = 1, position = new(1400, 600), life = 100, lifeMax = 100 };
    var session = EngineDriver.Session = new EngineSession { State = new State { Exists = 1, Facing = 1, CharKind = 8 }, Ready = true, HasFighter = true };
    for (int slot = 1; slot < 4; slot++) session.OtherStates[slot] = session.State;
    Tick(); // a neutral sample clears the suspend OnWorldUnload leaves on the ports
    for (int slot = 0; slot < 4; slot++) MeleeGamepads.Pads[slot].Buttons = GamepadButtons.DPadDown;
    Tick(); ClearPads(); Tick();
}
void Keep(NpcGrabLease.Look look, string name)
{
    Arm(false);
    Main.npc[0].GetGlobalNPC<NpcGrabLease>().View = look;
    Tick(); Paint();
    Check(Main.spriteBatch.Lines.Count == 24, "G18 " + name + ": the ring stays");
    Check(Enumerable.Range(0, 4).All(i => Identity(i) == 0 && NativeAutoAim.Targets[i].Enabled), "G18 " + name + ": every port keeps the lock and aims");
}
void Drop(NpcGrabLease.Look look, string name)
{
    Arm(false);
    for (int frame = 0; frame < 10; frame++) Paint();
    Check(Main.spriteBatch.Lines.Count == 24, "G18 " + name + " setup: four rings");
    var npc = Main.npc[0];
    var lease = npc.GetGlobalNPC<NpcGrabLease>();
    lease.View = look;
    Paint();
    Check(Main.spriteBatch.Lines.Count == 0, "G18 " + name + ": draw paints no ring");
    Check(!GoneFade(), "G18 " + name + ": draw does not start a fade");
    Tick();
    Check(Enumerable.Range(0, 4).All(i => Identity(i) == -1), "G18 " + name + ": every port releases");
    Check(NativeAutoAim.Targets.All(t => !t.Enabled), "G18 " + name + ": native aim is off");
    Check(!GoneFade(), "G18 " + name + ": the drop does not start a fade");
    Paint();
    Check(Main.spriteBatch.Lines.Count == 0, "G18 " + name + ": nothing is painted after the drop");
    lease.Release(npc);
    Check(lease.View == NpcGrabLease.Look.Normal, "G18 " + name + ": Release restores Normal");
    for (int slot = 0; slot < 4; slot++) MeleeGamepads.Pads[slot].Buttons = GamepadButtons.DPadDown;
    Tick(); ClearPads(); Tick();
    Check(Enumerable.Range(0, 4).All(i => Identity(i) == 0 && NativeAutoAim.Targets[i].Enabled), "G18 " + name + ": after Release a tap marks every port");
}
Keep(NpcGrabLease.Look.Normal, "Look.Normal");
Keep(NpcGrabLease.Look.Buried, "Look.Buried");
Drop(NpcGrabLease.Look.Hidden, "Look.Hidden");
Drop(NpcGrabLease.Look.Egg, "Look.Egg");
Arm(true);
for (int frame = 0; frame < 10; frame++) Paint();
for (int slot = 0; slot < 4; slot++) MeleeGamepads.Pads[slot].Buttons = GamepadButtons.DPadRight;
Tick(); ClearPads();
Check(Enumerable.Range(0, 4).All(i => Identity(i) == 1) && GoneFade(), "G18 cycling off starts a fade on the old enemy");
Main.npc[0].GetGlobalNPC<NpcGrabLease>().View = NpcGrabLease.Look.Hidden;
Paint();
Check(!GoneFade() && Main.spriteBatch.Lines.Count == 24, "G18 a swallowed enemy's fade is cut; the other lock stays painted");
// Hotfix: tML does not attach per-entity globals to empty/raw NPC slots.
int warnings = 0;
AutoAimSystem.Warn = _ => warnings++;
Main.npc[1].MissingGrabLease = true;
Tick();
Check(warnings == 0 && NativeAutoAim.Targets.Any(t => t.Enabled), "active NPC without grab lease is treated as not swallowed");
Main.npc[1].MissingGrabLease = false;
Main.npc[199] = new NPC { MissingGlobals = true };
Tick();
Check(warnings == 0 && NativeAutoAim.Targets.Any(t => t.Enabled), "inactive NPC without globals does not interrupt aiming");
Main.npc[199].active = true;
Tick();
Check(warnings == 0 && Enumerable.Range(0, 4).All(i => Identity(i) != 199), "foreign raw NPC without identity is not lockable");
// Exercise a locked/fading slot losing its globals before Draw/Prepare.
Main.npc[1].MissingGlobals = true;
Paint(); Tick();
Check(warnings == 0, "lost target globals do not throw in marker rendering or Prepare");
Main.npc[1].MissingGlobals = false;
// Fault injection after normal native targets have been published: subsequent gameplay caller continues.
var savedClock = AutoAimSystem.Clock;
AutoAimSystem.Clock = () => throw new InvalidOperationException("injected optional subsystem failure");
Tick(); Tick();
Check(warnings == 1 && NativeAutoAim.Targets.All(t => !t.Enabled) && NativeArticleTurn.On.All(on => !on),
    "optional failure returns, clears all native aim/turn targets, logs once and skips subsequent ticks");
int retries = 0;
AutoAimSystem.Clock = () => { retries++; return savedClock(); };
Tick(); Check(warnings == 1, "same session remains disabled without repeated warnings");
EngineDriver.Session.Spawns++; Tick();
Check(warnings == 1 && retries == 1, "new fighter spawn retries autoaim successfully");
AutoAimSystem.Clock = savedClock;
// g46: default ON, the off-ports key, and the legacy ON-mask. The rows above stay on the explicit OFF loaded at the start.
bool OnPorts(int mask)
{
    for (int port = 0; port < 4; port++)
        if (AutoAimAssistPlayer.IsOn(port) != ((mask >> port & 1) != 0)) return false;
    return true;
}
void Legacy(int value)
{
    var who = new Player();
    who.GetModPlayer<AutoAimAssistPlayer>().LoadData(new Terraria.ModLoader.IO.TagCompound { ["autoAimAssistPorts"] = value });
    Main.LocalPlayer = who;
}
var seeded = Main.LocalPlayer;
var fresh = new Player(); Main.LocalPlayer = fresh;
Check(OnPorts(0xF), "g46 a new character is ON for P1-P4");
var freshTag = new Terraria.ModLoader.IO.TagCompound(); fresh.GetModPlayer<AutoAimAssistPlayer>().SaveData(freshTag);
Check(freshTag.Count == 0, "g46 all four ON writes nothing");
Check(AutoAimAssistPlayer.Toggle(1, out bool p2Off) && !p2Off && OnPorts(0b1101), "g46 the toggle turns that port OFF and leaves the others ON");
var oneOff = new Terraria.ModLoader.IO.TagCompound(); fresh.GetModPlayer<AutoAimAssistPlayer>().SaveData(oneOff);
Check(oneOff.Count == 1 && oneOff.ContainsKey("autoAimAssistOffPorts") && !oneOff.ContainsKey("autoAimAssistPorts") && (int)oneOff["autoAimAssistOffPorts"] == 0b0010,
    "g46 an explicit OFF is the off-ports key only");
var reloaded = new Player(); reloaded.GetModPlayer<AutoAimAssistPlayer>().LoadData(oneOff); Main.LocalPlayer = reloaded;
Check(OnPorts(0b1101), "g46 that OFF reloads");
var allOffWho = new Player(); allOffWho.GetModPlayer<AutoAimAssistPlayer>().LoadData(new Terraria.ModLoader.IO.TagCompound { ["autoAimAssistOffPorts"] = 0xF });
var allOffTag = new Terraria.ModLoader.IO.TagCompound(); allOffWho.GetModPlayer<AutoAimAssistPlayer>().SaveData(allOffTag);
Check(allOffTag.Count == 1 && (int)allOffTag["autoAimAssistOffPorts"] == 0xF, "g46 all four explicitly OFF is written as 0xF");
Main.LocalPlayer = allOffWho;
Check(OnPorts(0), "g46 0xF off-ports loads as every port OFF");
var blank = new Player(); blank.GetModPlayer<AutoAimAssistPlayer>().LoadData(new Terraria.ModLoader.IO.TagCompound()); Main.LocalPlayer = blank;
Check(OnPorts(0xF), "g46 a save with no aim key (never chose) is ON for every port");
Legacy(0b1010); Check(OnPorts(0b1010), "g46 a legacy save keeps its meaning: set bits are ON (P2 and P4)");
var migrated = new Terraria.ModLoader.IO.TagCompound(); Main.LocalPlayer.GetModPlayer<AutoAimAssistPlayer>().SaveData(migrated);
Check(migrated.Count == 1 && (int)migrated["autoAimAssistOffPorts"] == 0b0101 && !migrated.ContainsKey("autoAimAssistPorts"),
    "g46 resaving a legacy choice writes the off-ports of the same ports and drops the old key");
Legacy(0); Check(OnPorts(0), "g46 a legacy key present as 0 stays all OFF");
Legacy(0xFF); Check(OnPorts(0xF), "g46 a legacy value keeps only the four port bits (0xFF is all ON)");
var masked = new Player();
masked.GetModPlayer<AutoAimAssistPlayer>().LoadData(new Terraria.ModLoader.IO.TagCompound { ["autoAimAssistPorts"] = 0xF5 });
Main.LocalPlayer = masked;
Check(OnPorts(0x5), "g46 legacy 0xF5 keeps the low nibble (P1 and P3 ON)");
var high = new Player();
high.GetModPlayer<AutoAimAssistPlayer>().LoadData(new Terraria.ModLoader.IO.TagCompound { ["autoAimAssistOffPorts"] = 0xF0 });
Main.LocalPlayer = high;
Check(OnPorts(0xF), "g46 an off-ports value keeps only the four port bits (0xF0 is none OFF)");
var both = new Player();
both.GetModPlayer<AutoAimAssistPlayer>().LoadData(new Terraria.ModLoader.IO.TagCompound { ["autoAimAssistOffPorts"] = 0xF, ["autoAimAssistPorts"] = 0xF });
Main.LocalPlayer = both;
Check(OnPorts(0), "g46 when both keys are present the off-ports key wins (all OFF, not the legacy all ON)");
var plain = new Player(); Main.LocalPlayer = plain;
LocalParticipantRegistry.LocalIsEphemeral = true;
Check(!AutoAimAssistPlayer.IsOn(0) && !AutoAimAssistPlayer.Toggle(1, out bool flipped) && !flipped, "g46 no real local player (ephemeral): IsOn is false and Toggle changes nothing");
LocalParticipantRegistry.LocalIsEphemeral = false;
Check(OnPorts(0xF), "g46 an ephemeral hold does not change the character's ON default");
Main.LocalPlayer = null;
Check(!AutoAimAssistPlayer.IsOn(0) && !AutoAimAssistPlayer.IsOn(3) && !AutoAimAssistPlayer.Toggle(2, out bool nullOn) && !nullOn, "g46 Local null: IsOn is false and Toggle changes nothing");
Main.LocalPlayer = seeded;
LocalParticipantRegistry.LocalIsEphemeral = false;
system.OnWorldUnload();
Console.WriteLine($"Executed {checks} production-glue checks; 4 ports, permuted slots, LOS, keyboard/pad rebinding, markers, vanilla handover, paused world");
Console.WriteLine($"{checks - failures}/{checks} PASS; {failures} FAIL");
Console.WriteLine(failures == 0 ? "TEST PASS" : "TEST FAIL");
return failures == 0 ? 0 : 1;
